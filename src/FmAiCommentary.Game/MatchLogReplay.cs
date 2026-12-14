using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal sealed record MatchLogEntry(Guid Match, long Order, double Second, string Kind, JsonElement Data, DateTimeOffset? RecordedAt,
    MatchReplayObservation Observation = null);
internal sealed record MatchLogPlayback(double Second, string Kind, string Scene, int? Signal, string Line, string Text,
    string Reason = null, bool? Counted = null, long? Cue = null);
internal sealed record MatchLogIntegrity(string Status, string Reason, string RecordedStatus, string RecordedReason,
    string[] WriteGaps, IReadOnlyList<MatchContinuityFinding> Findings);
internal sealed record MatchLogResult(MatchLogPlayback[] Playback, string[] Missing, bool Complete,
    ReplayedCallout[] Callouts = null, string CumulativeHistory = "未知");

internal sealed record ReplayedCallout(long Cue, string Candidate, bool? Expected, bool? Selected,
    bool? ExpectedBypass, bool? Bypass)
{
    public bool? Different => Expected == null || Selected == null || Bypass == null ? null :
        Expected != Selected || ExpectedBypass != Bypass;

    internal static ReplayedCallout[] Recalculate(MatchLogEntry[] entries, bool unlocatedGap)
    {
        var decisions = entries.Where(e => e.Kind == "callout" && e.Data.Long("cue").HasValue)
            .GroupBy(e => e.Data.Long("cue").Value).ToDictionary(group => group.Key, group => group.Last());
        var lastSound = new Dictionary<int, double?>();
        var pending = new Dictionary<int, long>();
        var complete = entries.Any(e => e.Kind == "match-start" && e.Data.Bool("openingObserved") == true);
        var result = new List<ReplayedCallout>();
        foreach (var entry in entries)
        {
            if (entry.Kind == "capture-gap") { complete = false; lastSound.Clear(); }
            if (entry.Data.Long("cue") is not long cue || !decisions.TryGetValue(cue, out var decision)) continue;
            var data = decision.Data;
            var id = data.Int("id");
            if (id is > 0 && entry.Kind == "audible" && entry.Data.Bool("observed") == true &&
                entry.Data.Number("nameAt") is double onset)
            {
                // An observed onset supersedes a missing or contradictory selection record.
                pending.Remove(id.Value);
                lastSound[id.Value] = onset;
            }
            else if (id is > 0 && pending.TryGetValue(id.Value, out var waiting) && waiting == cue)
            {
                if (entry.Kind == "audible" && entry.Data.Bool("observed") is bool observed)
                {
                    pending.Remove(id.Value);
                    if (observed) lastSound[id.Value] = null;
                }
                if (entry.Kind == "device-failure" || entry.Data.String("action") == "开播失败")
                    pending.Remove(id.Value);
            }
            if (entry != decision) continue;
            bool? expected = null, bypass = null;
            var candidate = data.String("candidate");
            if (!unlocatedGap && id is > 0 && candidate != null && data.Number("decisionAt") is double now &&
                data.Number("interval") is double interval && interval >= 0 && data.Bool("exceptions") is bool exceptions &&
                Enum.TryParse<CommentaryScene>(data.String("scene"), out var scene) && data.String("code") is string code)
            {
                var known = lastSound.TryGetValue(id.Value, out var heard);
                if (!pending.ContainsKey(id.Value) && (known ? heard.HasValue : complete))
                {
                    var within = known && now < heard.Value + interval;
                    bypass = within && exceptions && CalloutPolicy.IntervalException(scene, code);
                    expected = !within || bypass.Value;
                }
            }
            result.Add(new(cue, candidate, expected, data.Bool("selected"), bypass, data.Bool("bypass")));
            if (id is > 0 && data.Bool("selected") == true)
            {
                if (pending.ContainsKey(id.Value)) lastSound[id.Value] = null;
                pending[id.Value] = cue;
            }
        }
        return result.ToArray();
    }
}

internal sealed class MatchLogReplay
{
    private readonly List<MatchLogEntry> entries = new();
    private readonly Dictionary<Guid, string> statuses = new();
    private readonly Dictionary<Guid, MatchLogIntegrity> integrity = new();
    private readonly Dictionary<Guid, List<string>> writeGaps = new();
    private readonly HashSet<Guid> damagedMatches = new();
    private readonly List<MatchLogPlayback> legacy = new();
    private readonly HashSet<string> issues = new(StringComparer.Ordinal);
    private static readonly Regex Status = new(@"^比赛日志状态：(?<status>[^，]+)，场次 (?<id>[a-f0-9]{32})", RegexOptions.CultureInvariant);
    private static readonly Regex WriteGap = new(@"^(?:[^|]+ \| )?比赛日志写入缺口：场次 (?<id>[a-f0-9]{32})，(?<detail>.+)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex Legacy = new(@"播放时序：[^，]+，运行秒 (?<time>[\d.]+)，(?<kind>开播|结束|被接管)，(?<scene>[^，]+).*",
        RegexOptions.CultureInvariant);

    internal static MatchLogReplay Read(string file)
    {
        var replay = new MatchLogReplay();
        var live = MatchLogArchive.TryParseName(file, out var match, out var state) && state == "open";
        var (openedFile, isStillOpen) = OpenLog(file, live, match);
        using var initialFile = openedFile;
        var capturing = isStillOpen && MatchLogArchive.IsBeingCaptured(file, match);
        // Publication happens before the writer releases ownership. Recheck if it sealed after our open.
        using var finishedFile = isStillOpen && !capturing ? TryOpenFinished(file, match) : null;
        isStillOpen &= finishedFile == null;
        if (isStillOpen)
        {
            var lost = MatchLogArchive.ReadPendingWriteGap(file, match);
            replay.statuses[match] = lost == 0 && capturing ? "进行中" : "未完成";
            if (lost > 0)
                replay.ReadLine(MatchLogArchive.GapLine(match, lost));
        }
        foreach (var line in MatchLogArchive.ReadLogLines(finishedFile ?? initialFile, isStillOpen))
            replay.ReadLine(line);
        return replay;
    }

    private static (FileStream File, bool IsStillOpen) OpenLog(string file, bool live, Guid match)
    {
        try { return (MatchLogArchive.OpenSharedRead(file), live); }
        catch (Exception error) when (live && error is FileNotFoundException or UnauthorizedAccessException)
        {
            // The game can publish the finished archive between listing and opening the live file.
            if (TryOpenFinished(file, match) is { } finished)
                return (finished, false);
            throw;
        }
    }

    private static FileStream TryOpenFinished(string file, Guid match)
    {
        var directory = Path.GetDirectoryName(file) ?? "";
        foreach (var state in new[] { "complete", "incomplete" })
        {
            try { return MatchLogArchive.OpenSharedRead(MatchLogArchive.PathFor(directory, match, state)); }
            catch (FileNotFoundException) { }
        }
        return null;
    }

    private void ReadLine(string line)
    {
        var status = Status.Match(line);
        if (status.Success)
        {
            statuses[Guid.ParseExact(status.Groups["id"].Value, "N")] = status.Groups["status"].Value;
            return;
        }
        var marker = line.IndexOf(PlaybackLog.EvidencePrefix, StringComparison.Ordinal);
        if (marker < 0)
        {
            if (WriteGap.Match(line) is { Success: true } gap)
            {
                var id = Guid.ParseExact(gap.Groups["id"].Value, "N");
                if (!writeGaps.TryGetValue(id, out var details))
                    writeGaps.Add(id, details = new List<string>());
                details.Add(gap.Groups["detail"].Value);
            }
            var match = Legacy.Match(line);
            if (match.Success && double.TryParse(match.Groups["time"].Value, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var time))
                legacy.Add(new MatchLogPlayback(time, match.Groups["kind"].Value, match.Groups["scene"].Value, null, null, null, line));
            return;
        }
        Guid? affectedMatch = null;
        try
        {
            using var document = JsonDocument.Parse(line[(marker + PlaybackLog.EvidencePrefix.Length)..]);
            var value = document.RootElement;
            var match = value.GetProperty("match").GetGuid();
            affectedMatch = match;
            if (value.GetProperty("version").GetInt32() != 1)
            {
                damagedMatches.Add(match);
                return;
            }
            if (!value.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                damagedMatches.Add(match);
                return;
            }
            var separator = line.IndexOf(" | ", StringComparison.Ordinal);
            var recordedAt = separator > 0 && DateTimeOffset.TryParse(line[..separator], out var time) ? (DateTimeOffset?)time : null;
            var kind = value.GetProperty("kind").GetString();
            MatchReplayObservation observation = null;
            if (kind == "frame")
            {
                if (!data.TryGetProperty("frame", out var frame) || frame.ValueKind != JsonValueKind.Object ||
                    !frame.Int("clock").HasValue)
                {
                    damagedMatches.Add(match);
                    return;
                }
                observation = data.Read<MatchReplayObservation>();
                if (observation?.Frame?.Signals == null || observation.Frame.Signals.Any(signal => signal?.Code == null))
                {
                    damagedMatches.Add(match);
                    return;
                }
            }
            entries.Add(new MatchLogEntry(match, value.GetProperty("order").GetInt64(),
                value.GetProperty("second").GetDouble(), kind, data.Clone(), recordedAt, observation));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            if (affectedMatch.HasValue)
                damagedMatches.Add(affectedMatch.Value);
            else
                issues.Add("日志包含无法读取的证据行。");
        }
    }

    internal Guid[] Matches => entries.Select(entry => entry.Match).Concat(statuses.Keys).Concat(damagedMatches).Distinct().ToArray();
    internal IReadOnlyCollection<string> Issues => issues;
    internal IReadOnlyList<MatchLogPlayback> LegacyPlayback => legacy;
    internal MatchLogIntegrity IntegrityOf(Guid match)
    {
        if (integrity.TryGetValue(match, out var known))
            return known;
        var records = Evidence(match);
        var continuity = new MatchLogContinuity();
        var sawFullTime = false;
        foreach (var record in records.Where(record => record.Kind == "frame"))
        {
            var observation = record.Observation;
            continuity.Observe(observation, record.Second);
            sawFullTime |= observation?.NativeFrame != false && observation?.Frame?.AtFullTime == true &&
                observation.Frame.Mode != MatchMode.Replay;
        }
        continuity.Finish();

        var terminal = records.LastOrDefault(record => record.Kind == "match-end");
        var recorded = statuses.GetValueOrDefault(match) ??
            (terminal?.Data.Bool("complete") switch { true => "完整", false => "未完成", _ => "完整状态未取得" });
        var recordedReason = terminal?.Data.String("reason");
        var gaps = (writeGaps.GetValueOrDefault(match) ?? Enumerable.Empty<string>())
            .Concat(records.Where(record => record.Kind == "capture-gap")
                .Select(record => record.Data.String("reason") ?? "部分比赛记录未能保存。"))
            .Distinct().ToArray();
        var damaged = damagedMatches.Contains(match);
        var reason = gaps.Length > 0 ? string.Join(" ", gaps) : damaged ? "本场有无法读取的证据记录。" :
            continuity.IncompleteReason ?? recordedReason;
        var status = recorded;
        if (damaged || gaps.Length > 0 || recorded == "完整" && continuity.IncompleteReason != null)
            status = "未完成";
        else if (recorded == "未完成" && gaps.Length == 0 && issues.Count == 0 &&
            recordedReason == MatchLogContinuity.LegacyRewind && continuity.IncompleteReason == null &&
            sawFullTime && terminal == records.LastOrDefault() && CanRecoverLegacyBounce(records, continuity.Findings))
        {
            status = "完整";
            reason = "开场和终场播报均有记录，直播时钟只短暂回摆。";
        }
        var result = new MatchLogIntegrity(status, reason, recorded, recordedReason, gaps, continuity.Findings);
        integrity.Add(match, result);
        return result;
    }

    private static bool CanRecoverLegacyBounce(MatchLogEntry[] records, IReadOnlyList<MatchContinuityFinding> findings)
    {
        if (!records.Any(record => record.Kind == "match-start" && record.Data.Bool("openingObserved") == true))
            return false;
        var rewinds = records.Where(record => record.Kind == "clock-rewind").ToArray();
        if (rewinds.Length == 0 || !rewinds.All(record => findings.Any(item => item.Kind == MatchLogContinuity.ShortBounce &&
                item.Second == record.Second && item.From == record.Data.Int("from") && item.To == record.Data.Int("to"))))
            return false;

        var open = new HashSet<long>();
        var closingFinished = false;
        foreach (var record in records.Where(record => record.Kind == "cue"))
        {
            var data = record.Data;
            if (data.Long("cue") is not long cue)
                continue;
            if (data.String("action") == "开播")
                open.Add(cue);
            else if (data.String("action") == "结束" && open.Remove(cue))
                closingFinished |= Enum.TryParse<CommentaryScene>(data.String("scene"), out var scene) &&
                    MatchClosing.IsSignoff(scene) && data.EndedNaturally();
        }
        return closingFinished && open.Count == 0;
    }
    internal MatchLogEntry[] Evidence(Guid match) => entries.Where(entry => entry.Match == match).OrderBy(entry => entry.Order).ToArray();

    internal MatchLogPlayback[] Original(Guid match)
    {
        var openings = new Dictionary<long, MatchLogPlayback>();
        var playback = new List<MatchLogPlayback>();
        var evidence = Evidence(match);
        var stoppedBeforeSound = evidence.Where(item => item.Kind == "voice-result" && item.Data.Bool("stoppedBeforeSound") == true)
            .Select(item => item.Data.Long("cue")).ToHashSet();
        var fixedCues = evidence.Where(item => item.Kind == "fixed-audio").Select(item => item.Data.Long("cue")).ToHashSet();
        var heard = evidence.Where(item => item.Kind == "body-audible").Select(item => item.Data.Long("cue")).ToHashSet();
        foreach (var entry in evidence.Where(entry => entry.Kind == "cue"))
        {
            var play = new MatchLogPlayback(entry.Second, entry.Data.String("action"), entry.Data.String("scene"),
                entry.Data.Int("signalIndex"), entry.Data.String("line"), entry.Data.String("text"), entry.Data.String("detail"),
                entry.Data.Bool("counted"), entry.Data.Long("cue"));
            if (play.Cue is long cue)
            {
                if (play.Kind == "开播")
                {
                    if (stoppedBeforeSound.Contains(cue) || fixedCues.Contains(cue) && !heard.Contains(cue))
                        play = play with { Counted = false };
                    openings[cue] = play;
                    play = play with { Reason = null };
                }
                else if ((play.Kind is "结束" or "接管") && openings.TryGetValue(cue, out var started))
                    play = play with { Text = play.Text ?? started.Text, Line = play.Line ?? started.Line };
            }
            if (play.Kind is "开播" or "结束" or "接管" or "未播放" or "开播失败")
                playback.Add(play);
        }
        return playback.ToArray();
    }

    internal MatchLogResult Run(Guid match, double? routineIntervalOverride = null)
    {
        var records = Evidence(match);
        var runner = new MatchLogRuleRunner(records, routineIntervalOverride);
        foreach (var frame in records.Where(item => item.Kind == "frame"))
            runner.Step(frame);
        var result = runner.Finish();
        var missing = issues.Concat(result.Missing).Distinct().ToList();
        var integrityStatus = IntegrityOf(match);
        if (integrityStatus.Status != "完整")
            missing.Add(integrityStatus.Reason == null ? "此场尚未确认是完整日志。" : $"日志完整性：{integrityStatus.Reason}");
        // Disk loss has no event index, so even a later recorded onset may precede a missing one.
        var callouts = ReplayedCallout.Recalculate(records, writeGaps.ContainsKey(match) || damagedMatches.Contains(match));
        var histories = records.Where(entry => entry.Kind == "selection-history").ToArray();
        var known = histories.Length > 0 && histories.All(entry => entry.Data.Bool("available") != false &&
            entry.Data.TryGetProperty("history", out var history) && history.TryGetProperty("totals", out var totals) &&
            totals.ValueKind == JsonValueKind.Array);
        return new MatchLogResult(result.Playback, missing.ToArray(), missing.Count == 0, callouts, known ? "已记录" : "未知");
    }
}

internal static class MatchLogFields
{
    internal static string String(this JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    internal static int? Int(this JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result) ? result : null;
    internal static long? Long(this JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result) ? result : null;
    internal static double? Number(this JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var result) ? result : null;
    internal static bool? Bool(this JsonElement json, string key) =>
        json.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
    internal static bool EndedNaturally(this JsonElement data) => data.Bool("naturalEnd") ?? data.String("detail") == "播完";

    internal static T Read<T>(this JsonElement json) => json.Deserialize<T>(PlaybackLog.EvidenceJson);
}

internal sealed class MatchLogRuleRunner
{
    private readonly MatchCommentary match;
    private readonly TacticalPreparation tactical = new();
    private readonly TacticalCommentary observations = new();
    private readonly MatchLogWritingTape writing;
    private (string Phase, int Home, int Away, int Observations, int StatisticsRevision)? previousTacticalInput;
    private (double Time, bool Allowed)? decisionBudget;
    private bool trendQueuedThisFrame;
    private double followUpWindow = PluginConfiguration.DefaultHighlightFollowUpWindow;
    private int tacticalMax = PluginConfiguration.DefaultTacticalAnalysisMaxCharacters;
    private readonly RecentCommentary recent = new();
    private readonly PlaybackRepetition repetition = new();
    private readonly Random random;
    private readonly double? routineIntervalOverride;
    private readonly List<MatchLogPlayback> output = new();
    private readonly HashSet<string> missing = new();
    private readonly MatchLogEntry[] inputs;
    private readonly MatchLogEntry[] failures;
    private readonly record struct PlaybackKey(int? Signal, int? Clock, string Source, string Scene)
    {
        internal static PlaybackKey From(MatchLogEntry entry) => new(entry.Data.Int("signal"), entry.Data.Int("clock"),
            entry.Data.String("source"), entry.Data.String("scene"));
    }
    private readonly ILookup<PlaybackKey, MatchLogEntry> fixedAudio;
    private readonly ILookup<PlaybackKey, MatchLogEntry> calloutChoices;
    private readonly ILookup<long?, MatchLogEntry> bodyStarts;
    private readonly ILookup<long?, MatchLogEntry> audible;
    private readonly HashSet<long> conflictingNumbers;
    private readonly HashSet<long> usedEvidence = new();
    private (double? Second, Action Heard)? pendingBody;
    private RecordingCatalog recordings;
    private int inputIndex;
    private int limit = int.MaxValue;
    private int frames;
    private double observedClock;
    private double? fadeEnds;
    private (CommentaryCue Cue, string Line, string Text, double End)? playing;

    internal MatchLogRuleRunner(MatchLogEntry[] entries, double? routineIntervalOverride)
    {
        this.routineIntervalOverride = routineIntervalOverride;
        var seed = entries.FirstOrDefault(entry => entry.Kind == "match-start")?.Data.Int("selectionSeed");
        if (!seed.HasValue)
            missing.Add("缺少本场选音起点。");
        random = new Random(seed ?? 0);
        inputs = entries.Where(entry => entry.Kind is "catalog" or "rules" or "selection-history" or "statistics" or "decision-budget")
            .OrderBy(entry => entry.Second).ThenBy(entry => entry.Order).ToArray();
        failures = entries.Where(entry => entry.Kind == "device-failure").ToArray();
        calloutChoices = entries.Where(entry => entry.Kind == "callout").ToLookup(PlaybackKey.From);
        fixedAudio = entries.Where(entry => entry.Kind == "fixed-audio").ToLookup(PlaybackKey.From);
        conflictingNumbers = entries.Where(e => e.Kind == "fixed-audio" && e.Data.Long("cue").HasValue)
            .GroupBy(e => e.Data.Long("cue").Value).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        audible = entries.Where(entry => entry.Kind == "audible").ToLookup(entry => entry.Data.Long("cue"));
        bodyStarts = entries.Where(entry => entry.Kind == "body-audible").ToLookup(entry => entry.Data.Long("cue"));
        if (failures.Length == 0 && entries.Any(entry => entry.Kind == "cue" &&
            entry.Data.String("action") == "开播失败" && entry.Data.String("line") != null))
            missing.Add("旧日志仅有提示播放失败的结果，缺少可独立模拟的设备失败输入。");
        writing = new MatchLogWritingTape(entries, missing);
        match = new MatchCommentary((cue, reason) => Report(cue, observedClock, "未播放", reason: reason),
            reportTrendQueued: cue =>
            {
                trendQueuedThisFrame = true;
                observations.ObserveTrend(cue);
            }, reportHighlightQueued: tactical.OfferHighlight);
        tactical.ReportDiagnostic = (cue, second, action, reason) =>
        {
            if (action == "未播放")
                Report(cue, second ?? observedClock, action, text: cue.LiveLine?.Text ?? cue.DiagnosticText, reason: reason);
        };
        if (entries.Any(entry => entry.Kind == "capture-gap"))
            missing.Add("有比赛记录因写入故障丢失。");
    }

    private void ApplyInputs(double second)
    {
        while (inputIndex < inputs.Length && inputs[inputIndex].Second <= second)
        {
            var entry = inputs[inputIndex++];
            var data = entry.Data;
            if (entry.Kind == "rules")
            {
                var rules = data.Read<MatchReplayRules>();
                match.SetPlaybackIntervals(routineIntervalOverride ?? rules.RoutineCommentaryIntervalSeconds,
                    rules.StateOfPlayIntervalSeconds, rules.TacticalAnalysisIntervalSeconds);
                limit = rules.SentencePlaysPerMatch;
                followUpWindow = rules.HighlightFollowUpWindowSeconds;
                tacticalMax = rules.TacticalAnalysisMaxCharacters;
                tactical.SetEnabled(rules.SmartCommentaryEnabled ?? true, match,
                    reason => EndInvalidSpeech(tactical.Speech, entry.Second, reason));
            }
            else if (entry.Kind == "selection-history" && data.TryGetProperty("history", out var history))
            {
                repetition.MinimumShare = data.Number("minimumShare") ?? 1;
                repetition.RestoreReplayHistory(history.Read<RepetitionState>(),
                    data.TryGetProperty("current", out var current) ? current.Read<RepetitionPlay[]>() : Array.Empty<RepetitionPlay>(),
                    data.Int("crossMatchWindow") ?? repetition.CrossMatchWindow);
                recordings?.RegisterSentenceKeys(repetition);
            }
            else if (entry.Kind == "catalog" && data.TryGetProperty("inventory", out var inventory))
            {
                recordings = RecordingCatalog.FromReplay(inventory.Read<RecordingReplayInventory>(), random);
                recordings.RegisterSentenceKeys(repetition);
            }
            else if (entry.Kind == "decision-budget" && data.Bool("canRequest") is bool allowed)
                decisionBudget = (entry.Second, allowed);
            else if (entry.Kind == "statistics")
            {
                var stats = data.Read<TacticalTeamStatistics>();
                var ratings = data.TryGetProperty("playerRatings", out var values)
                    ? values.Read<Dictionary<int, double>>() : null;
                observations.ObserveStatistics(stats with { PlayerRatings = ratings });
            }
        }
    }

    internal void Step(MatchLogEntry entry)
    {
        frames++;
        observedClock = entry.Second;
        ObserveBody(entry.Second);
        ApplyInputs(entry.Second);
        EndFailedVoice(entry.Second);
        writing.Advance(entry.Second);
        var observation = entry.Observation;
        var frame = observation.Frame.ToSnapshot();
        if (observations.Observe(frame))
        {
            tactical.CancelWriting("比赛跳转");
            tactical.CancelFollowUp("比赛跳转");
            previousTacticalInput = null;
        }
        var originalEnded = false;
        if (playing is { } old && Math.Min(old.End, fadeEnds ?? old.End) is var stopAt && stopAt <= entry.Second)
            originalEnded = End(stopAt, fadeEnds.HasValue ? PlaybackTimeline.FadeOutcome : "播完");
        var keepTiming = observation.Frame.KeepTacticalTiming;
        if (!keepTiming || frame.Mode == MatchMode.Replay)
            tactical.ForgetHighlight("进入回放或失去正常播放时机");
        if (!keepTiming)
            match.DiscardTactics(keepAnalysis: true);
        if (tactical.Speech is { } held && (held.Started
                ? !match.CanContinueTactical(held.Cue, frame, keepTiming)
                : !match.TacticalContentApplies(held.Cue, frame, observations.CurrentStatisticsRevision(frame))))
            EndInvalidSpeech(held, entry.Second, "智能解说资料已过时");
        var allowed = tactical.Enabled && (decisionBudget is { } budget && budget.Time == entry.Second
            ? budget.Allowed : observation.TacticalCanRequest);
        var deadline = tactical.FollowUpDeadline;
        trendQueuedThisFrame = false;
        var decision = tactical.Observe(match, frame, entry.Second, playing.HasValue, CanPlay,
            line => CanPrepare(line) && !recent.WouldRepeat(line.Speech, entry.Second), keepTiming,
            allowed, out var readiness, CanPrepare,
            followUpNow: originalEnded && tactical.FollowUpHasNoWait ? deadline : null);
        if (tactical.Speech is { Started: false } considered && match.TacticalLineObsolete(considered.Cue, entry.Second, decision.Next))
            EndInvalidSpeech(considered, entry.Second, "智能解说资料已过时");
        if (decision.StopCurrent || decision.FadeCurrent && playing?.Cue.LiveLine != null)
            End(entry.Second, decision.Next == null ? "比赛状态变化" : "比赛事件接管");
        else if (decision.FadeCurrent && playing.HasValue)
            fadeEnds ??= entry.Second + PlaybackTimeline.FadeSeconds;
        if (decision.Next is { LiveLine: not null } live && ReferenceEquals(tactical.Speech?.Cue, live))
            PlayLive(live, entry.Second);
        else if (decision.Next is { } cue && recordings != null)
            Play(cue, frame, entry.Second);
        if (tactical.Speech is { Started: false } waiting &&
            readiness is LiveSpeechReadiness.Unavailable or LiveSpeechReadiness.Expired or LiveSpeechReadiness.Repeated)
            EndInvalidSpeech(waiting, entry.Second, readiness.ToString());
        UpdateTactics(frame, observation, entry.Second, allowed);
    }

    private void EndInvalidSpeech(LiveSpeechAudio speech, double second, string reason)
    {
        if (speech.Started)
            End(second, reason);
        else
        {
            Report(speech.Cue, second, "未播放", text: speech.Line.Text, reason: reason);
            tactical.DetachSpeech()?.Dispose();
        }
    }

    private bool CanPrepare(LiveLine line) => repetition.SentenceCount(line.Speech) < limit &&
        DoubaoSpeechClient.EstimateBillableCharacters(line.Text) <= tacticalMax;

    private void UpdateTactics(MatchSnapshot frame, MatchReplayObservation observation, double second, bool allowed)
    {
        if (!allowed || tacticalMax == 0)
        {
            tactical.CancelFollowUp("配音设置或额度不可用");
            tactical.CancelWriting("配音设置或额度不可用");
            return;
        }
        if (!observation.Frame.KeepTacticalTiming || frame.Mode == MatchMode.Replay)
            return;
        var phase = match.TacticalPhase(frame);
        var revision = observations.CurrentStatisticsRevision(frame);
        var input = (phase, frame.HomeGoals, frame.AwayGoals, observations.ObservationCount, revision);
        if (phase != null && (input.ObservationCount > 0 || revision > 0) && previousTacticalInput != input &&
            (observations.HasNewCurrentStatistics(frame, previousTacticalInput?.StatisticsRevision) ||
             trendQueuedThisFrame || observation.TacticalOpportunity || (phase is "中场" or "加时中场" or "终场") && previousTacticalInput?.Phase != phase))
            tactical.OfferWhole();
        if (phase != null)
            previousTacticalInput = input;
        tactical.AdvanceWriting(match, frame, second, revision, cue => writing.Prepare(cue, second),
            _ => { }, maxCharacters: tacticalMax);
        tactical.TryStartWriting(match, frame, second, revision,
            (candidate, topic, _, _, _) => writing.Request(candidate, topic?.Cue, second), followUpWindow);
    }

    private bool CanPlay(CommentaryCue cue) => (cue.Recordings ??= recordings)?.HasRecording(cue) == true;

    // The simulated cue has a process-local ID. Resolve the original attempt before joining its evidence.
    private MatchLogEntry Attempt(IEnumerable<MatchLogEntry> records, PlaybackKey key, double second, long? number = null)
    {
        var candidates = records.Where(e => !usedEvidence.Contains(e.Order) &&
            (!number.HasValue || e.Data.Long("cue") == number)).ToArray();
        if (candidates.Length == 0) return null;
        if (candidates.Length == 1 && (number.HasValue || candidates[0].Second == second ||
            key.Signal.HasValue && candidates[0].Data.Long("cue").HasValue)) return candidates[0];
        var exact = candidates.Where(e => e.Second == second).ToArray();
        if (exact.Length == 1) return exact[0];
        missing.Add($"事件 {key.Signal} 的播放尝试无法唯一对应。");
        return null;
    }

    private void Play(CommentaryCue cue, MatchSnapshot frame, double second)
    {
        var catalog = cue.Recordings ?? recordings;
        var key = new PlaybackKey(cue.ReplaySignalIndex, cue.Clock, cue.Source, cue.Scene.ToString());
        var replaying = frame.Mode == MatchMode.Replay || cue.ReplayOf != null;
        var choice = replaying ? null : Attempt(calloutChoices[key], key, second);
        Predicate<RecordingSelection> prefer = null;
        var eligibleRole = choice?.Data.String("eligibleRole");
        if (frame.Mode != MatchMode.Replay && Enum.TryParse<CalloutRole>(eligibleRole, out var role))
            prefer = body => body.Subject == role;
        var selection = repetition.Reserve(recent, catalog, cue, second, limit, out var rejected, out _, prefer,
            recordings, replay: true);
        if (selection == null)
        {
            if (rejected != null && frame.Mode != MatchMode.Replay && MatchCommentary.IsShotOutcome(cue.Scene))
                match.DeferPlayback(cue, Math.Max(second, recent.RepeatUntil ?? second));
            else
                Report(cue, second, "未播放", reason: rejected == null ? "未找到可用录音" : "相邻同句拦截");
            match.MarkPlaybackFailed(playing.HasValue);
            return;
        }
        var clip = selection.Clip;
        // Device failures have no original cue number. Only accept their exact attempt.
        var recordedFailure = failures.FirstOrDefault(item => PlaybackKey.From(item) == key &&
            item.Data.String("line") == clip.Name && item.Second == second && !usedEvidence.Contains(item.Order));
        if (recordedFailure != null)
        {
            if (choice?.Second == second) usedEvidence.Add(choice.Order);
            usedEvidence.Add(recordedFailure.Order);
            var reason = recordedFailure.Data.String("reason");
            Report(cue, second, "开播失败", clip.Name, clip.Text, reason);
            match.RetryFailedRecording(cue, clip.Name, catalog, second);
            match.MarkPlaybackFailed(playing.HasValue);
            return;
        }
        End(second, PlaybackTimeline.TakeoverOutcome(cue));
        var counted = frame.Mode != MatchMode.Replay || !match.HasFinished;
        if (choice != null) usedEvidence.Add(choice.Order);
        var audio = replaying
            ? Attempt(fixedAudio[key].Where(e => e.Second == second && e.Data.String("nameText") == null), key, second)
            : choice == null && calloutChoices[key].Any() ? null :
                Attempt(fixedAudio[key], key, second, choice?.Data.Long("cue"));
        if (audio == null && choice?.Data.Bool("selected") == true)
            missing.Add($"事件 {key.Signal} 缺少可确认的姓名录音。");
        if (audio != null)
        {
            usedEvidence.Add(audio.Order);
            if (audio.Data.String("line") != clip.Name)
            {
                if (audio.Data.String("nameText") != null)
                    missing.Add($"事件 {key.Signal} 模拟正文不同，不能沿用实际点名。");
                audio = null;
            }
        }
        var number = audio?.Data.Long("cue");
        var conflict = number.HasValue && conflictingNumbers.Contains(number.Value);
        if (conflict) missing.Add($"事件 {key.Signal} 的播报编号对应多条录音，无法确认发声。");
        var name = conflict ? null : audio?.Data.String("nameText");
        if (name != null && (number == null || choice?.Data.Bool("selected") == false ||
            audible[number].Any(e => e.Data.Bool("observed") == false) ||
            !audible[number].Any(e => e.Data.Bool("observed") == true && e.Data.Number("nameAt").HasValue)))
        {
            missing.Add($"事件 {key.Signal} 无法确认姓名发声。");
            // A simulated opening describes the joined clip. It does not count as observed sound.
            if (choice?.Data.Bool("selected") == false || audible[number].Any(e => e.Data.Bool("observed") == false))
                name = null;
        }
        var text = FixedPlayback.SpokenText(clip, name);
        double? bodyStart = audio == null ? second : !conflict && number != null && bodyStarts[number].FirstOrDefault() is { } start
            ? second + Math.Max(0, start.Second - audio.Second) : null;
        pendingBody = (bodyStart, () =>
        {
            catalog.MarkPlayed(selection);
            if (counted)
                repetition.Played(selection, selection.Scene ?? cue.Scene);
            recent.MarkStarted(selection, text);
            if (frame.Mode != MatchMode.Replay)
                observations.MarkFixedSpoken(cue, text);
        });
        ObserveBody(second);
        match.MarkPlaybackStarted(cue, second, selection);
        Report(cue, second, "开播", clip.Name, text, counted: counted && bodyStart.HasValue);
        tactical.RememberHighlightText(cue, text);
        if ((audio?.Data.Number("seconds") ?? (name == null ? clip.Seconds : null)) is double duration && duration >= 0)
            playing = (cue, clip.Name, text, second + duration);
        else
        {
            missing.Add($"比赛时刻 {cue.Clock} 缺少录音时长。");
            if (name != null)
                playing = (cue, clip.Name, text, double.PositiveInfinity);
        }
    }

    private void PlayLive(CommentaryCue cue, double second)
    {
        End(second, PlaybackTimeline.TakeoverOutcome(cue));
        var line = cue.LiveLine;
        tactical.Speech.Started = true;
        observations.MarkSpoken(line);
        repetition.Played("live/tactics", line.Id, line.Speech);
        recent.MarkStarted(line.Speech);
        match.MarkPlaybackStarted(cue, second);
        Report(cue, second, "开播", line.Id, line.Text, counted: true);
        if (writing.Duration(cue) is double duration && duration >= 0)
            playing = (cue, line.Id, line.Text, second + duration);
        else
        {
            missing.Add($"比赛时刻 {cue.Clock} 缺少完整的智能解说时长。");
            playing = (cue, line.Id, line.Text, double.PositiveInfinity);
        }
    }

    private void ObserveBody(double second)
    {
        if (pendingBody is { } body && body.Second <= second)
        {
            pendingBody = null;
            body.Heard();
        }
    }

    private bool End(double second, string reason)
    {
        if (playing is not { } old)
            return false;
        Report(old.Cue, second, "结束", old.Line, old.Text, reason);
        var endedOriginal = false;
        if (old.Cue.LiveLine != null)
            tactical.DetachSpeech()?.Dispose();
        else
        {
            ObserveBody(second);
            endedOriginal = tactical.EndOriginal(old.Cue, second, natural: reason == "播完" && pendingBody == null);
            pendingBody = null;
        }
        recent.MarkEnded(second);
        playing = null;
        fadeEnds = null;
        return endedOriginal && reason == "播完";
    }

    private void Report(CommentaryCue cue, double second, string stage, string line = null, string text = null,
        string reason = null, bool? counted = null) =>
        output.Add(new MatchLogPlayback(second, stage, cue.Scene.ToString(), cue.ReplaySignalIndex, line, text, reason, counted));

    private void EndFailedVoice(double through)
    {
        if (playing is { } active && active.Cue.LiveLine != null &&
            writing.FailureTime(active.Cue) is double second && second <= through && second <= active.End)
            End(second, PlaybackTimeline.VoiceStoppedOutcome);
    }

    internal MatchLogResult Finish()
    {
        EndFailedVoice(double.PositiveInfinity);
        if (playing is { } last)
        {
            if (fadeEnds.HasValue || double.IsFinite(last.End))
                End(Math.Min(last.End, fadeEnds ?? last.End), fadeEnds.HasValue ? PlaybackTimeline.FadeOutcome : "播完");
            else
                End(observedClock, "配音结束时刻未取得");
        }
        if (frames == 0)
            missing.Add("缺少可重跑的比赛状态。");
        if (recordings == null)
            missing.Add("缺少可重跑的录音清单。");
        return new MatchLogResult(output.ToArray(), missing.ToArray(), missing.Count == 0);
    }
}
