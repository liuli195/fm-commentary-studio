using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;

namespace FmAiCommentary;

internal sealed class MatchDiagnostics
{
    private readonly PlaybackLog log;
    internal Guid Match { get; }
    private readonly HashSet<string> prompts = new();
    private readonly Dictionary<string, long> repairs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IDisposable> pendingRepairs = new(StringComparer.OrdinalIgnoreCase);

    internal void Register(double now, CommentaryCue cue, string position, CalloutRole role, bool registered)
    {
        Add(now, "repair", new { cue = cue.DiagnosticId, stage = "触发", cue.Clock, position, role = role.ToString() });
        if (!registered && repairs.ContainsKey(position)) return;
        repairs[position] = cue.DiagnosticId;
        Add(now, "repair", new { cue = cue.DiagnosticId, stage = "登记", position, registered });
    }

    internal long? RepairCue(string position) => repairs.TryGetValue(position, out var cue) ? cue : null;
    internal void Repair(double now, string position, string stage, Recording clip = null, string failure = null)
    {
        if (RepairCue(position) is not long cue) return;
        // The worker finishes before the game thread publishes or rejects the recording.
        if (stage == "开始" && !pendingRepairs.ContainsKey(position))
            pendingRepairs.Add(position, log.TrackMatchActivity(Match));
        try
        {
            Add(now, "repair", new { cue, position, stage, failure, line = ReplayRecordingIdentity.For(clip?.Name),
                audio = RecordingInfo(now, clip) });
            if (stage == "完成") repairs.Remove(position);
        }
        finally
        {
            if (stage != "开始" && pendingRepairs.Remove(position, out var activity)) activity.Dispose();
        }
    }

    private readonly long openingFixture;
    private bool usageLinked;

    internal MatchDiagnostics(PlaybackLog log, Guid match, long fixture = 0, Guid? usageMatch = null) =>
        (this.log, Match, openingFixture, usageLinked) = (log, match, fixture, usageMatch.HasValue);

    internal void ObserveUsageMatch(double now, long fixture, UsageLedger ledger)
    {
        if (usageLinked || openingFixture > 0 && openingFixture != fixture ||
            ledger.MatchForFixture(fixture) is not Guid usageMatch) return;
        usageLinked = true;
        Add(now, "usage-match", new { fixture, usageMatch });
    }

    internal void Add(double now, string kind, object data) => log.EnqueueEvidence(Match, now, kind, data);
    internal void BodyUsage(double now, long cue, string stage, RecordingSelection body, PlaybackRepetition history)
    {
        var recent = history.RecentSentenceRank(body.Position, body.Clip.SpeechKey);
        Add(now, "body-usage", new
        {
            cue, stage, body.Position, line = ReplayRecordingIdentity.For(body.Clip.Name),
            plays = history.SentenceCount(body.Speech), matches = history.SentenceExposure(body.Speech),
            recent = recent == int.MaxValue ? (int?)null : recent, qualifiedOrder = history.QualifiedOrder(body.Speech),
            history.CrossMatchWindow, history.MinimumShare,
        });
    }

    internal void InventoryJob(double now, string position, bool rotation, string stage, Recording clip = null,
        string failure = null) => Add(now, "inventory-job", new
        {
            position, rotation, stage, failure, line = ReplayRecordingIdentity.For(clip?.Name),
        });

    private readonly HashSet<long> decided = new();
    internal void Skipped(double now, CommentaryCue cue, IReadOnlyList<MatchPlayer> roster, string reason)
    {
        if (cue.Actor != null && !decided.Contains(cue.DiagnosticId))
            Decision(now, cue, new(default, cue.Actor, null, reason), null, roster, null);
    }
    internal void Decision(double now, CommentaryCue cue, CalloutDecision decision, RecordingSelection body,
        IReadOnlyList<MatchPlayer> roster, PromptSettings settings, double? decisionAt = null, string candidate = null,
        CalloutRole? eligibleRole = null)
    {
        if (decision.Actor is not { } actor || cue.ReplayOf != null) return;
        decided.Add(cue.DiagnosticId);
        var player = MatchPlayer.Resolve(actor.Team, new[] { actor.Id }, roster);
        Add(now, "callout", new
        {
            cue = cue.DiagnosticId, cue.Clock, cue.Source, scene = cue.Scene.ToString(), signal = cue.ReplaySignalIndex,
            actor.Id, actor.Team, actor.Code, actor.Index, role = actor.Role.ToString(), player?.Name, player?.NameSource,
            player?.DisplayName, player?.ShirtName, shooter = cue.Shooter?.Id, shooterTeam = cue.Shooter?.Team,
            body?.Position, subject = body?.Subject?.ToString(), script = RecordingInfo(now, body?.Clip),
            nameAudio = RecordingInfo(now, decision.Name), selected = decision.Name != null, decision.Reason,
            interval = settings?.球员点名.间隔秒数, exceptions = settings?.球员点名.关键事件例外,
            decision.SinceLast, decision.Bypass, settings = settings?.Version, decisionAt, candidate, eligibleRole = eligibleRole?.ToString(),
        });
    }
    internal object RecordingInfo(double now, Recording clip)
    {
        if (clip == null) return null;
        var prompt = clip.Prompt;
        return new
        {
            line = ReplayRecordingIdentity.For(clip.Name), clip.OriginalText, clip.Text, clip.Seconds,
            settings = prompt?.Version, instruction = Prompt(now, prompt?.Instruction),
            prompt?.Delivery, prompt?.Request, prompt?.WritingRequest,
        };
    }

    internal string Prompt(double now, string content)
    {
        if (content == null) return null;
        var version = BaseVoiceCache.VoiceKey(content);
        lock (prompts)
            if (prompts.Add(version)) Add(now, "prompt", new { version, content });
        return version;
    }

    // Keep the match and job that scheduled the work across awaits, including retries.
    private static readonly AsyncLocal<Job> active = new();
    internal static Job Current => active.Value;
    internal Job Begin(double now, long? cue = null, int? player = null, string position = null) =>
        new(this, now, cue, player, position);

    internal sealed class Job : IDisposable
    {
        private readonly Job previous = Current;
        private readonly IDisposable activity;
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private readonly double start;
        private readonly long? cue;
        private readonly int? player;
        private readonly string position;
        private readonly MatchDiagnostics owner;
        internal Job(MatchDiagnostics owner, double start, long? cue, int? player, string position)
        {
            (this.owner, this.start, this.cue, this.player, this.position) = (owner, start, cue, player, position);
            activity = owner.log.TrackMatchActivity(owner.Match);
            active.Value = this;
        }
        public void Dispose()
        {
            active.Value = previous;
            activity.Dispose();
        }
        internal double Now => start + elapsed.Elapsed.TotalSeconds;
        internal IDisposable TrackRequest() => owner.log.TrackMatchActivity(owner.Match);
        internal string Settings { get; set; }
        internal Guid? LastRequest { get; private set; }
        internal Guid? SpeechOwner { get; set; }
        internal void Request(Guid request, Guid? usageMatch, string purpose, string model, IEnumerable<string> messages,
            object parameters, int? characters = null, string text = null)
        {
            LastRequest = request;
            var versions = messages.Select(message => owner.Prompt(Now, message)).ToArray();
            owner.Add(Now, "request", new { request, usageMatch, cue, player, position, purpose, model,
                settings = Settings, versions, parameters, characters,
                estimatedVoiceYuan = characters * MatchStreamingBudget.YuanPerCharacter, text });
        }
        internal void Writing(object data) => owner.Add(Now, "writing-draft", data);
        internal void Result(Guid request, string result, int? input = null, int? output = null, int? cacheRead = null, int? cacheWrite = null) =>
            owner.Add(Now, "request-result", new { request, result, input, output, cacheRead, cacheWrite });
    }
    internal static object Report(MatchLogEntry[] entries)
    {
        var byCue = entries.Where(e => e.Data.Long("cue").HasValue).ToLookup(e => e.Data.Long("cue").Value);
        var decisions = entries.Where(e => e.Kind == "callout" && e.Data.Long("cue").HasValue)
            .GroupBy(e => e.Data.Long("cue")).Select(group => group.Last()).ToArray();
        var calls = decisions.Select(item =>
        {
            var group = byCue[item.Data.Long("cue").Value];
            var name = group.Any(e => e.Kind == "fixed-audio" && e.Data.String("nameText") != null);
            var heard = name && group.Any(e => e.Kind == "audible" && e.Data.Bool("observed") == true);
            return new
            {
                decision = item.Data, heard,
                bypassed = heard && item.Data.Bool("bypass") == true,
                skipped = heard ? null : item.Data.String("reason") ??
                    group.LastOrDefault(e => e.Order > item.Order && e.Data.String("action") == "开播失败")?.Data.String("detail") ??
                    (name ? "未观测到名字出声" : "未知"),
            };
        }).ToArray();
        var followed = byCue.Count(group => group.Any(e => e.Kind == "audible" && e.Data.Bool("observed") == true) &&
            group.Any(e => e.Kind == "cue" && e.Data.String("scene") == "TacticalAnalysis" &&
                e.Data.String("action") == "开播" && e.Data.Long("originalCue") is long original &&
                byCue[original].Any(o => o.Kind == "body-audible") &&
                byCue[original].Any(o => o.Data.String("action") == "结束" && o.Data.Bool("naturalEnd") == true)));
        var usageMatch = entries.FirstOrDefault(e => e.Kind == "match-start")?.Data.String("usageMatch") ??
            entries.FirstOrDefault(e => e.Kind == "usage-match")?.Data.String("usageMatch");
        var requests = entries.Where(e => e.Kind == "request" && usageMatch != null && e.Data.String("usageMatch") == usageMatch)
            .GroupBy(e => e.Data.String("request")).Select(g => g.First()).ToArray();
        var results = entries.Where(e => e.Kind == "request-result").ToLookup(e => e.Data.String("request"));
        var writing = requests.Where(e => e.Data.Int("characters") == null)
            .Select(e => results[e.Data.String("request")].LastOrDefault()).ToArray();
        var characters = requests.Sum(e => (long)(e.Data.Int("characters") ?? 0));
        var names = entries.Where(e => e.Kind == "name-audio").ToArray();
        var cues = entries.Where(e => e.Kind == "cue").ToArray();
        var repairEvents = entries.Where(e => e.Kind == "repair").ToArray();
        var completed = repairEvents.Where(e => e.Data.String("stage") == "完成").ToArray();
        var uses = entries.Where(e => e.Kind == "fixed-audio" && e.Data.Long("cue") is long cue &&
            byCue[cue].Any(sound => sound.Kind == "body-audible")).ToLookup(e => e.Data.String("line"));
        var firstUses = completed.Select(repair =>
        {
            var line = repair.Data.String("line");
            var first = uses[line].FirstOrDefault(e => e.Order > repair.Order);
            return new { line, originalCue = repair.Data.Long("cue"), cue = first?.Data.Long("cue"), first?.Second };
        }).Where(use => use.cue.HasValue);
        if (decisions.Length == 0 && !entries.Any(e => e.Kind is "callout-settings" or "request" or "writing-draft" or "rotation" or "body-usage" or "inventory-job"))
            return null;
        return new
        {
            eligible = calls.Length, heard = calls.Count(c => c.heard), bypassed = calls.Count(c => c.bypassed), followed,
            skipped = calls.Where(c => !c.heard).GroupBy(c => c.skipped).ToDictionary(g => g.Key, g => g.Count()),
            calls,
            queued = cues.Count(e => e.Data.String("action") == "入队"),
            started = cues.Count(e => e.Data.String("action") == "开播"),
            audible = entries.Count(e => e.Kind == "audible" && e.Data.Bool("observed") == true),
            finished = cues.Count(e => e.Data.String("action") == "结束" && e.Data.Bool("naturalEnd") == true),
            repairs = completed.Length, repairFailures = repairEvents.Count(e => e.Data.String("stage") == "失败"), firstUses,
            generated = names.Count(e => e.Data.String("result") == "新录"),
            reused = names.Count(e => e.Data.String("result") == "复用"),
            failed = names.Count(e => e.Data.String("result") == "失败"),
            usageMatch, requests = usageMatch == null ? (int?)null : requests.Length,
            characters = usageMatch == null ? (long?)null : characters,
            estimatedVoiceYuan = usageMatch == null ? (decimal?)null : characters * MatchStreamingBudget.YuanPerCharacter,
            input = usageMatch == null ? (long?)null : writing.Sum(e => (long)(e?.Data.Int("input") ?? 0)),
            output = usageMatch == null ? (long?)null : writing.Sum(e => (long)(e?.Data.Int("output") ?? 0)),
            missingUsage = usageMatch == null ? (int?)null : writing.Count(e => e?.Data.Int("input") == null || e.Data.Int("output") == null),
            details = entries.Where(e => e.Kind is "cue" or "callout" or "audible" or "fixed-audio" or "body-audible" or
                "writing-draft" or "writing-return" or "voice-result" or "callout-settings" or "prompt" or "request" or "request-result" or
                "name-audio" or "name-queued" or "repair" or "rotation" or "body-usage" or "inventory-job" or "writing-input" or "writing-rejected")
                .Select(e => new { e.Order, e.Second, e.Kind, e.Data }),
        };
    }
}
