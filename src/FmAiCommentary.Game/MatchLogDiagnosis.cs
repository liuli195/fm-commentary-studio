using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal sealed record DiagnosisEvidence(long Order, double Second, DateTimeOffset? At, int? Clock,
    long? Cue, int? Signal, string Scene, string Text, string Detail, double? NotBefore = null);
internal sealed record MatchLogFinding(string Category, string Status, string Severity, string Reason,
    DiagnosisEvidence Line, DiagnosisEvidence[] Basis, double? DelayFrom = null, double? DelayTo = null);

internal sealed class MatchLogDiagnosis
{
    private const double LateAfter = 1;
    private static readonly Regex ClauseBreak = new(@"[，。！？、；,.!?;]+", RegexOptions.CultureInvariant);
    private static readonly Regex SimpleParaphrases = new(@"^(?:这一脚|这脚|这球)?(?:打偏了|射偏了|射门偏出了|射门打偏了)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex SaveParaphrases = new(@"^(?:守门员|门将)(?:稳稳)?(?:把球抱住了|抱住了球|抱住皮球)$",
        RegexOptions.CultureInvariant);

    private sealed record Frame(MatchLogEntry Entry, MatchReplayObservation Observation, MatchLogEntry Highlight)
    {
        internal MatchReplayFrame State => Observation.Frame;
    }
    private sealed record ActionFrame(MatchReplaySignal Signal, Frame Reported);

    private readonly ILookup<long, MatchLogEntry> byCue;
    private readonly List<Frame> frames = new();
    private readonly Dictionary<int, ActionFrame> actionFrames = new();
    private readonly List<MatchLogFinding> findings = new();

    private MatchLogDiagnosis(MatchLogEntry[] entries)
    {
        byCue = entries.Where(entry => entry.Data.Long("cue").HasValue).ToLookup(entry => entry.Data.Long("cue").Value);
        var highlights = entries.Where(entry => entry.Kind == "highlight").OrderBy(entry => entry.Second).ToArray();
        var nextHighlight = 0;
        MatchLogEntry highlight = null;
        foreach (var entry in entries.Where(entry => entry.Kind == "frame"))
        {
            while (nextHighlight < highlights.Length && highlights[nextHighlight].Second <= entry.Second)
                highlight = highlights[nextHighlight++];
            var observation = entry.Data.Read<MatchReplayObservation>();
            if (observation?.Frame == null)
                continue;
            var current = new Frame(entry, observation, highlight);
            frames.Add(current);
            if (current.State.Mode != MatchMode.Replay)
                foreach (var signal in current.State.Signals ?? Array.Empty<MatchReplaySignal>())
                    actionFrames.TryAdd(signal.Index, new ActionFrame(signal, current));
        }
    }

    internal static MatchLogFinding[] Run(MatchLogEntry[] entries)
    {
        var diagnosis = new MatchLogDiagnosis(entries);
        MatchLogEntry previous = null;
        foreach (var opening in entries.Where(entry => entry.Kind == "cue" && entry.Data.String("action") == "开播"))
        {
            var cues = diagnosis.byCue[opening.Data.Long("cue") ?? -1];
            if (previous != null)
                diagnosis.CheckRepeat(previous, opening);
            diagnosis.CheckInterruption(opening, cues);
            diagnosis.CheckTimingAndFacts(opening);
            previous = opening;
        }
        return diagnosis.findings.ToArray();
    }

    private static bool IsAudible(MatchLogEntry record) => record?.Data.Bool("observed") == true;

    private MatchLogEntry Audible(MatchLogEntry opening) =>
        byCue[opening.Data.Long("cue") ?? -1].FirstOrDefault(entry => entry.Kind == "audible");

    private void CheckRepeat(MatchLogEntry earlier, MatchLogEntry later)
    {
        var left = earlier.Data.String("text");
        var right = later.Data.String("text");
        var firstSound = Audible(earlier);
        var nextSound = Audible(later);
        var evidence = References(earlier, firstSound, nextSound);
        if (left == null || right == null)
        {
            Add("重复", later, evidence, "相邻解说缺少正文。");
            return;
        }

        var first = Clauses(left);
        var next = Clauses(right);
        if (first.Length == 0 || next.Length == 0)
            return;
        var exact = SpokenLine.TextKey(left) == SpokenLine.TextKey(right);
        if (exact || first.SequenceEqual(next))
        {
            var bothAudible = IsAudible(firstSound) && IsAudible(nextSound);
            Add("重复", later, evidence, bothAudible
                ? exact ? "相邻两次开口台词相同。" : "相邻台词换了说法，表达的内容相同。"
                : "相邻台词相同或同义，首段有声证据不足。", bothAudible ? "轻微" : null);
        }
        else if (!AddsFullClause(first, next) && !AddsFullClause(next, first) && SharesUnclearWording(first, next))
            Add("重复", later, evidence, "相邻台词有相同表述，是否增加了新内容需要听感判断。");
    }

    private static string[] Clauses(string text) => ClauseBreak.Split(text)
        .Select(clause => SimpleParaphrases.Replace(clause.Trim(), "射偏了"))
        .Select(clause => SaveParaphrases.Replace(clause, "门将抱住球"))
        .Select(SpokenLine.TextKey).Where(key => key != null).ToArray();

    private static bool AddsFullClause(string[] earlier, string[] later) =>
        later.Length > earlier.Length && later.Take(earlier.Length).SequenceEqual(earlier);

    private static bool SharesUnclearWording(string[] earlier, string[] later) =>
        earlier.Intersect(later).Any() ||
        earlier.Any(first => later.Any(next => first.Contains(next, StringComparison.Ordinal) ||
            next.Contains(first, StringComparison.Ordinal)));

    private void CheckInterruption(MatchLogEntry opening, IEnumerable<MatchLogEntry> cues)
    {
        var ending = cues.FirstOrDefault(entry => entry.Data.String("action") == "结束");
        var reason = ending?.Data.String("detail");
        if (reason == "播完" || ending?.Data.Bool("naturalEnd") == true)
            return;
        var takeover = cues.LastOrDefault(entry => entry.Data.String("action") == "接管" &&
            entry.Order > opening.Order && (ending == null || entry.Order < ending.Order));
        var sound = Audible(opening);
        var replacement = takeover?.Data.Long("replacementCue") is long next
            ? byCue[next].FirstOrDefault(entry => entry.Order > takeover.Order && entry.Second == takeover.Second &&
                entry.Data.String("action") is "开播" or "开播失败")
            : null;
        var evidence = References(opening, sound, ending, takeover, replacement);
        if (reason == null || !IsAudible(sound))
        {
            Add("异常打断", opening, evidence, reason == null ? "缺少播完或中途停止的记录。" : "中途停止，未能核实此前是否有声。");
            return;
        }
        if (takeover?.Data.Bool("replacementHighlight") == true && replacement?.Data.String("action") == "开播")
            return;
        Add("异常打断", opening, evidence, $"解说有声后提前结束。记录原因为「{reason}」。",
            IsImportant(opening) ? "严重" : "一般");
    }

    private void CheckTimingAndFacts(MatchLogEntry opening)
    {
        var number = opening.Data.Int("signalIndex");
        var replay = opening.Data.TryGetProperty("replay", out var replayEvent) &&
            replayEvent.ValueKind == System.Text.Json.JsonValueKind.Object;
        var action = number.HasValue && actionFrames.TryGetValue(number.Value, out var frame) ? frame : null;
        var sound = Audible(opening);
        var knownScene = Reference(action);
        var evidence = References(opening, sound).Concat(knownScene).ToArray();
        if (number.HasValue || replay)
        {
            var mode = replay ? MatchMode.Replay : MatchMode.Highlights;
            var clock = replay ? replayEvent.Int("clock") : action?.Signal.Clock;
            if (clock is not int expected || !IsAudible(sound) ||
                sound.Data.Number("notBefore") is not double first || first > sound.Second ||
                VisualAction(expected, mode, sound.Second) is not { } camera)
                Add("延时", opening, evidence, "缺少相应画面动作或实际开口的可靠时间范围。");
            else
            {
                var timing = evidence.Concat(References(camera.Before.Entry, camera.After.Entry, camera.After.Highlight))
                    .DistinctBy(item => item.Order).ToArray();
                var lower = first - camera.After.Entry.Second;
                var upper = sound.Second - camera.Before.Entry.Second;
                if (lower > LateAfter)
                    Add("延时", opening, timing, "最短可能延时已超过 1 秒。", IsImportant(opening) ? "严重" : "一般", lower, upper);
                else if (upper > LateAfter)
                    Add("延时", opening, timing, "时间范围跨过 1 秒门槛。", from: lower, to: upper);
            }
        }

        var text = opening.Data.String("text");
        if (string.IsNullOrWhiteSpace(text))
        {
            Add("解说错误", opening, evidence, "缺少实际播报的台词正文。");
            return;
        }
        var result = MatchLogClaims.Check(text, action?.Signal, action?.Reported.State);
        if (result == null)
            return;
        var audible = IsAudible(sound);
        Add("解说错误", opening, evidence, audible ? result.Reason : $"没能核实听众是否听到该句。{result.Reason}",
            audible && result.Conflict ? "严重" : null);
    }

    private (Frame Before, Frame After)? VisualAction(int clock, MatchMode mode, double beforeSound)
    {
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var after = frames[index];
            if (after.Entry.Second > beforeSound)
                continue;
            if (mode == MatchMode.Replay && after.State.Mode != MatchMode.Replay)
                return null;
            var before = frames[index - 1];
            if (before.State.Clock >= clock || after.State.Clock < clock || before.State.Mode != mode || after.State.Mode != mode)
                continue;
            if (before.State.FastForwarding || after.State.FastForwarding || before.Observation.Speed is not > 0 ||
                before.Observation.Speed != after.Observation.Speed || before.Highlight == null || before.Highlight != after.Highlight)
                continue;
            if (mode == MatchMode.Replay
                ? before.Highlight.Data.Int("replayClock") != clock
                : !before.Highlight.Data.Int("start").HasValue || !before.Highlight.Data.Int("end").HasValue)
                continue;
            if (!MatchCommentary.IsPlaybackClockJump(before.State.Clock, after.State.Clock, automaticAdvance: false))
                return (before, after);
        }
        return null;
    }

    private static DiagnosisEvidence[] Reference(ActionFrame action)
    {
        if (action == null)
            return Array.Empty<DiagnosisEvidence>();
        var context = AsReference(action.Reported.Entry) with
        {
            Clock = action.Signal.Clock,
            Signal = action.Signal.Index,
            Scene = action.Signal.Code,
            Text = action.Signal.DisplayText,
            Detail = $"比分 {action.Reported.State.HomeGoals} 比 {action.Reported.State.AwayGoals}。{action.Signal.Team} {action.Signal.PlayerText}".TrimEnd(),
        };
        return action.Reported.Highlight == null ? new[] { context } : new[] { context, AsReference(action.Reported.Highlight) };
    }

    private static DiagnosisEvidence[] References(params MatchLogEntry[] entries) =>
        entries.Where(entry => entry != null).Select(AsReference).ToArray();

    private static DiagnosisEvidence AsReference(MatchLogEntry entry)
    {
        var data = entry.Data;
        var clock = data.Int("clock");
        if (data.TryGetProperty("frame", out var rawFrame))
            clock = rawFrame.Int("clock");
        return new DiagnosisEvidence(entry.Order, entry.Second, entry.RecordedAt, clock, data.Long("cue"),
            data.Int("signalIndex") ?? data.Int("replacementSignal"), data.String("scene") ?? data.String("mode"),
            data.String("text"), data.String("detail") ?? data.String("reason") ?? data.String("action") ?? entry.Kind,
            data.Number("notBefore"));
    }

    private static bool IsImportant(MatchLogEntry opening) =>
        Enum.TryParse<CommentaryScene>(opening.Data.String("scene"), out var scene) &&
        (MatchCommentary.IsScoredGoal(scene) || scene is CommentaryScene.VarGoalConfirmed or CommentaryScene.VarGoalOverturnedOffside);

    private void Add(string category, MatchLogEntry opening, DiagnosisEvidence[] evidence, string reason,
        string severity = null, double? from = null, double? to = null) =>
        findings.Add(new MatchLogFinding(category, severity == null ? "待确认" : "已确认", severity, reason,
            AsReference(opening), evidence.Length == 0 ? References(opening) : evidence, from, to));
}
