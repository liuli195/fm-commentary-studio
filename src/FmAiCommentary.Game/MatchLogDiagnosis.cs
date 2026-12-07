using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal sealed record DiagnosisEvidence(long Order, double Second, DateTimeOffset? At, int? Clock,
    long? Cue, int? Signal, string Scene, string Text, string Detail, double? NotBefore = null);
internal sealed record MatchLogDiagnosisItem(DiagnosisEvidence Line, string Status, string Severity, MatchLogFinding[] Findings);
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

    private static readonly Regex LevelParaphrases = new(@"^(?:他们)?(?:(?:把)?比分(?:被)?(?:扳平了|追平了)|(?:扳平了|追平了)比分)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex NewAction = new(@"(?:出了底线|出了边线|门将抱住|门将扑出|裁判吹停|裁判判罚|起脚射门|完成解围|换下|换上)",
        RegexOptions.CultureInvariant);
    private static readonly string[] Filler = { "啊", "唉", "哎", "哦", "哎呀", "好家伙", "真可惜", "太可惜了" };
    private static readonly string[] Topics = { "比分", "射门", "门将", "守门员", "扑救", "角球", "越位", "点球", "传中", "任意球", "黄牌", "红牌" };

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
        MatchLogEntry highlight = null;
        foreach (var entry in entries)
        {
            if (entry.Kind == "highlight")
                highlight = entry;
            if (entry.Kind != "frame")
                continue;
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

    internal static MatchLogDiagnosisItem[] Run(MatchLogEntry[] entries)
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
        return diagnosis.findings.GroupBy(finding => finding.Line.Order).Select(group =>
        {
            var categories = group.ToArray();
            var needsReview = categories.Any(finding => finding.Status == "待确认");
            var severity = needsReview ? null : new[] { "严重", "一般", "轻微" }
                .First(level => categories.Any(finding => finding.Severity == level));
            return new MatchLogDiagnosisItem(categories[0].Line, needsReview ? "待确认" : "已确认", severity, categories);
        }).ToArray();
    }

    private static bool IsAudible(MatchLogEntry record) => record?.Data.Bool("observed") == true;

    private MatchLogEntry Audible(MatchLogEntry opening) =>
        byCue[opening.Data.Long("cue") ?? -1].FirstOrDefault(entry => entry.Kind == "audible");

    private MatchLogEntry Ending(MatchLogEntry opening) => byCue[opening.Data.Long("cue") ?? -1]
        .FirstOrDefault(entry => entry.Data.String("action") == "结束" && entry.Order > opening.Order);

    private static bool FinishedNaturally(MatchLogEntry ending) =>
        ending?.Data.Bool("naturalEnd") ?? ending?.Data.String("detail") == "播完";

    private bool HeardInFull(MatchLogEntry opening, MatchLogEntry sound) =>
        IsAudible(sound) && FinishedNaturally(Ending(opening));

    private void CheckRepeat(MatchLogEntry earlier, MatchLogEntry later)
    {
        var left = earlier.Data.String("text");
        var right = later.Data.String("text");
        var firstSound = Audible(earlier);
        var nextSound = Audible(later);
        var evidence = References(earlier, firstSound, nextSound, Ending(earlier), Ending(later));
        if (left == null || right == null)
        {
            Add("重复", later, evidence, "相邻解说缺少正文。");
            return;
        }

        var first = Clauses(left);
        var next = Clauses(right);
        var earlierText = SpokenLine.TextKey(left);
        var exact = earlierText != null && earlierText == SpokenLine.TextKey(right);
        if (exact || first.Length > 0 && first.SequenceEqual(next))
        {
            var bothFinished = HeardInFull(earlier, firstSound) && HeardInFull(later, nextSound);
            Add("重复", later, evidence, bothFinished
                ? exact ? "相邻两次开口台词相同。" : "相邻台词换了说法，表达的内容相同。"
                : "相邻台词相同或同义，未核实两句都已播完。", bothFinished ? "轻微" : null);
        }
        else if (!AddsFullClause(first, next) && !AddsFullClause(next, first) &&
            (SharesUnclearWording(first, next) || Topics.Any(word => left.Contains(word, StringComparison.Ordinal) &&
                right.Contains(word, StringComparison.Ordinal))))
            Add("重复", later, evidence, "相邻台词有相同表述，是否增加了新内容需要听感判断。");
    }

    private static string[] Clauses(string text) => ClauseBreak.Split(text)
        .Select(clause => SimpleParaphrases.Replace(clause.Trim(), "射偏了"))
        .Where(clause => !Filler.Contains(clause))
        .Select(clause => SaveParaphrases.Replace(clause, "门将抱住球"))
        .Select(clause => LevelParaphrases.Replace(clause, "比分扳平了"))
        .Select(SpokenLine.TextKey).Where(key => key != null).ToArray();

    private static bool AddsFullClause(string[] earlier, string[] later) =>
        earlier.Length > 0 && later.Length > earlier.Length && later.Take(earlier.Length).SequenceEqual(earlier) &&
        later.Skip(earlier.Length).Any(clause => NewAction.IsMatch(clause));

    private static bool SharesUnclearWording(string[] earlier, string[] later) =>
        earlier.Intersect(later).Any() ||
        earlier.Any(first => later.Any(next => first.Contains(next, StringComparison.Ordinal) ||
            next.Contains(first, StringComparison.Ordinal)));

    private void CheckInterruption(MatchLogEntry opening, IEnumerable<MatchLogEntry> cues)
    {
        var ending = Ending(opening);
        var reason = ending?.Data.String("detail");
        if (FinishedNaturally(ending))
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
        {
            var newSound = Audible(replacement);
            if (!IsAudible(newSound))
                Add("异常打断", opening, evidence.Concat(References(newSound)).ToArray(),
                    "已经截停，精彩接管已启动播放器，是否实际出声仍有疑问。");
            return;
        }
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
                VisualAction(expected, mode, number, sound.Second) is not { } camera)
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
        var scoreFrames = ScoreFrames(opening, sound, action, replay ? replayEvent.Int("clock") : null);
        var score = scoreFrames.FirstOrDefault() is { } scoreFrame ? ReadScore(scoreFrame.Entry) : null;
        if (scoreFrames.Any(frame => ReadScore(frame.Entry) != score))
            score = null;
        var result = MatchLogClaims.Check(text, action?.Signal, score);
        if (result == null)
            return;
        var heard = HeardInFull(opening, sound);
        var factEvidence = evidence.Concat(References(Ending(opening))).Concat(scoreFrames.Select(frame => AsReference(frame.Entry))).DistinctBy(item => item.Order).ToArray();
        Add("解说错误", opening, factEvidence, heard ? result.Reason : $"未核实台词中的说法已经播出。{result.Reason}",
            heard && result.Conflict ? "严重" : null);
    }

    private Frame[] ScoreFrames(MatchLogEntry opening, MatchLogEntry sound, ActionFrame action, int? replayClock)
    {
        var first = sound?.Data.Number("notBefore") ?? opening.Second;
        var end = sound ?? opening;
        var eligible = frames.Where(frame => frame.Entry.Order <= end.Order && frame.Entry.Second <= end.Second).ToArray();
        var startingIndex = Array.FindLastIndex(eligible, frame => frame.Entry.Second <= first);
        if (startingIndex < 0)
            return Array.Empty<Frame>();
        var window = eligible[startingIndex..];
        return window.All(frame => IsSameScene(frame, action, replayClock)) ? window : Array.Empty<Frame>();
    }

    private static bool IsSameScene(Frame frame, ActionFrame action, int? replayClock)
    {
        if (replayClock.HasValue)
            return frame.State.Mode == MatchMode.Replay && frame.Highlight?.Data.Int("replayClock") == replayClock;
        if (frame.State.Mode == MatchMode.Replay || action == null)
            return false;
        var signal = action.Signal.Index;
        var camera = frame.Highlight?.Data;
        if (camera?.Int("start") is int from && camera?.Int("end") is int to && from >= 0 && to >= from)
            return signal >= from && signal <= to;
        return frame.State.Signals?.Any(observed => observed.Index == signal) == true;
    }

    private (Frame Before, Frame After)? VisualAction(int clock, MatchMode mode, int? signal, double beforeSound)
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
            var camera = before.Highlight.Data;
            if (mode == MatchMode.Replay)
            {
                if (camera.Int("replayClock") != clock)
                    continue;
            }
            else if (!signal.HasValue || camera.Int("start") is not int from || camera.Int("end") is not int to ||
                signal.Value < from || signal.Value > to)
                continue;
            if (!MatchCommentary.IsPlaybackClockJump(before.State.Clock, after.State.Clock, automaticAdvance: false))
                return (before, after);
        }
        return null;
    }

    private static (int Home, int Away)? ReadScore(MatchLogEntry entry) =>
        entry.Data.TryGetProperty("frame", out var frame) &&
        frame.Int("homeGoals") is int home && frame.Int("awayGoals") is int away ? (home, away) : null;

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
            Detail = $"球队 {action.Signal.Team}，球员 {action.Signal.PlayerText}".TrimEnd(),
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
        var detail = ReadScore(entry) is { } score ? $"比分 {score.Home} 比 {score.Away}" :
            data.String("detail") ?? data.String("reason") ?? data.String("action") ?? entry.Kind;
        return new DiagnosisEvidence(entry.Order, entry.Second, entry.RecordedAt, clock, data.Long("cue"),
            data.Int("signalIndex") ?? data.Int("replacementSignal"), data.String("scene") ?? data.String("mode"),
            data.String("text"), detail,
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
