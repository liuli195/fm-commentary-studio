using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal sealed record MatchLogEntry(Guid Match, long Order, double Second, string Kind, JsonElement Data, DateTimeOffset? RecordedAt);
internal sealed record MatchLogPlayback(double Second, string Kind, string Scene, int? Signal, string Line, string Text,
    string Reason = null, bool? Counted = null, long? Cue = null);
internal sealed record MatchLogResult(MatchLogPlayback[] Playback, string[] Missing, bool Complete);

internal sealed class MatchLogReplay
{
    private readonly List<MatchLogEntry> entries = new();
    private readonly Dictionary<Guid, string> statuses = new();
    private readonly List<MatchLogPlayback> legacy = new();
    private readonly HashSet<string> issues = new(StringComparer.Ordinal);
    private static readonly Regex Status = new(@"^比赛日志状态：(?<status>[^，]+)，场次 (?<id>[a-f0-9]{32})", RegexOptions.CultureInvariant);
    private static readonly Regex Legacy = new(@"播放时序：[^，]+，运行秒 (?<time>[\d.]+)，(?<kind>开播|结束|被接管)，(?<scene>[^，]+).*",
        RegexOptions.CultureInvariant);

    internal static MatchLogReplay Read(string file)
    {
        var replay = new MatchLogReplay();
        foreach (var line in File.ReadLines(file))
            replay.ReadLine(line);
        return replay;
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
            var match = Legacy.Match(line);
            if (match.Success && double.TryParse(match.Groups["time"].Value, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var time))
                legacy.Add(new MatchLogPlayback(time, match.Groups["kind"].Value, match.Groups["scene"].Value, null, null, null, line));
            return;
        }
        try
        {
            using var document = JsonDocument.Parse(line[(marker + PlaybackLog.EvidencePrefix.Length)..]);
            var value = document.RootElement;
            if (value.GetProperty("version").GetInt32() != 1)
            {
                issues.Add("日志包含不支持的记录版本。");
                return;
            }
            var match = value.GetProperty("match").GetGuid();
            if (!value.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                issues.Add($"场次 {match:N} 有无法读取的证据字段。");
                return;
            }
            var separator = line.IndexOf(" | ", StringComparison.Ordinal);
            var recordedAt = separator > 0 && DateTimeOffset.TryParse(line[..separator], out var time) ? (DateTimeOffset?)time : null;
            entries.Add(new MatchLogEntry(match, value.GetProperty("order").GetInt64(),
                value.GetProperty("second").GetDouble(), value.GetProperty("kind").GetString(), data.Clone(), recordedAt));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            issues.Add("日志包含无法读取的证据行。");
        }
    }

    internal Guid[] Matches => entries.Select(entry => entry.Match).Concat(statuses.Keys).Distinct().ToArray();
    internal IReadOnlyCollection<string> Issues => issues;
    internal IReadOnlyList<MatchLogPlayback> LegacyPlayback => legacy;
    internal string StatusOf(Guid match) => statuses.GetValueOrDefault(match) ?? "完整状态未取得";
    internal MatchLogEntry[] Evidence(Guid match) => entries.Where(entry => entry.Match == match).OrderBy(entry => entry.Order).ToArray();

    internal MatchLogPlayback[] Original(Guid match) => Evidence(match).Where(entry => entry.Kind == "cue")
        .Select(entry => new MatchLogPlayback(entry.Second, entry.Data.String("action"), entry.Data.String("scene"),
            entry.Data.Int("signalIndex"), entry.Data.String("line"), entry.Data.String("text"), entry.Data.String("detail"),
            entry.Data.Bool("counted"), entry.Data.Long("cue")))
        .Where(play => play.Kind is "开播" or "结束" or "接管" or "未播放" or "开播失败").ToArray();

    internal MatchLogResult Run(Guid match)
    {
        var records = Evidence(match);
        var runner = new MatchLogRuleRunner(records);
        foreach (var frame in records.Where(item => item.Kind == "frame"))
            runner.Step(frame);
        var result = runner.Finish();
        var missing = issues.Concat(result.Missing).Distinct().ToList();
        if (StatusOf(match) != "完整")
            missing.Add("此场尚未确认是完整日志。");
        return new MatchLogResult(result.Playback, missing.ToArray(), missing.Count == 0);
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
    private double followUpWindow = PluginConfiguration.DefaultHighlightFollowUpWindow;
    private int tacticalMax = PluginConfiguration.DefaultTacticalAnalysisMaxCharacters;
    private readonly RecentCommentary recent = new();
    private readonly PlaybackRepetition repetition = new();
    private readonly Random random;
    private readonly List<MatchLogPlayback> output = new();
    private readonly HashSet<string> missing = new();
    private readonly MatchLogEntry[] inputs;
    private readonly MatchLogEntry[] failures;
    private readonly HashSet<long> failedAttempts = new();
    private RecordingCatalog recordings;
    private int inputIndex;
    private int limit = int.MaxValue;
    private int frames;
    private double observedClock;
    private (CommentaryCue Cue, string Line, string Text, double End)? playing;

    internal MatchLogRuleRunner(MatchLogEntry[] entries)
    {
        var seed = entries.FirstOrDefault(entry => entry.Kind == "match-start")?.Data.Int("selectionSeed");
        if (!seed.HasValue)
            missing.Add("缺少本场选音起点。");
        random = new Random(seed ?? 0);
        inputs = entries.Where(entry => entry.Kind is "catalog" or "rules" or "selection-history" or "statistics" or "decision-budget")
            .OrderBy(entry => entry.Second).ThenBy(entry => entry.Order).ToArray();
        failures = entries.Where(entry => entry.Kind == "cue" && entry.Data.String("action") == "开播失败" &&
            entry.Data.String("line") != null).ToArray();
        writing = new MatchLogWritingTape(entries, missing);
        match = new MatchCommentary((cue, reason) => Report(cue, observedClock, "未播放", reason: reason),
            reportTrendQueued: observations.ObserveTrend, reportHighlightQueued: tactical.OfferHighlight);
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
                match.SetPlaybackIntervals(data.Number("routineCommentaryIntervalSeconds") ?? PluginConfiguration.DefaultRoutineInterval,
                    data.Number("stateOfPlayCommentaryIntervalSeconds") ?? PluginConfiguration.DefaultStateOfPlayInterval,
                    data.Number("tacticalAnalysisIntervalSeconds") ?? PluginConfiguration.DefaultTacticalAnalysisInterval);
                limit = data.Int("sentencePlaysPerMatch") ?? limit;
                followUpWindow = data.Number("highlightFollowUpWindowSeconds") ?? followUpWindow;
                tacticalMax = data.Int("tacticalAnalysisMaxCharacters") ?? tacticalMax;
            }
            else if (entry.Kind == "selection-history" && data.TryGetProperty("history", out var history))
            {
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
        ApplyInputs(entry.Second);
        writing.Advance(entry.Second);
        var observation = entry.Data.Read<MatchReplayObservation>();
        var frame = observation.Frame.ToSnapshot();
        if (observations.Observe(frame))
        {
            tactical.CancelWriting("比赛跳转");
            tactical.CancelFollowUp("比赛跳转");
            previousTacticalInput = null;
        }
        if (playing is { } old && old.End <= entry.Second)
            End(old.End, "播完");
        if (!observation.Frame.KeepTacticalTiming || frame.Mode == MatchMode.Replay)
            tactical.ForgetHighlight("进入回放或失去正常播放时机");
        var allowed = decisionBudget is { } budget && budget.Time == entry.Second ? budget.Allowed : observation.TacticalCanRequest;
        var decision = tactical.Observe(match, frame, entry.Second, playing.HasValue, CanPlay,
            line => CanPrepare(line) && !recent.WouldRepeat(line.Speech, entry.Second), observation.Frame.KeepTacticalTiming,
            allowed, out var readiness, CanPrepare);
        if (decision.StopCurrent || decision.FadeCurrent)
            End(entry.Second, decision.Next == null ? "比赛状态变化" : "比赛事件接管");
        if (decision.Next is { LiveLine: not null } live && ReferenceEquals(tactical.Speech?.Cue, live))
            PlayLive(live, entry.Second);
        else if (decision.Next is { } cue && recordings != null)
            Play(cue, frame, entry.Second);
        if (tactical.Speech is { Started: false } waiting && readiness is LiveSpeechReadiness.Unavailable or
            LiveSpeechReadiness.Expired or LiveSpeechReadiness.Repeated)
        {
            Report(waiting.Cue, entry.Second, "未播放", text: waiting.Cue.LiveLine.Text, reason: readiness.ToString());
            tactical.DetachSpeech()?.Dispose();
        }
        UpdateTactics(frame, observation, entry.Second, allowed);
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
             observation.TacticalOpportunity || (phase is "中场" or "加时中场" or "终场") && previousTacticalInput?.Phase != phase))
            tactical.OfferWhole();
        if (phase != null)
            previousTacticalInput = input;
        tactical.AdvanceWriting(match, frame, second, revision, cue => writing.Prepare(cue, second),
            _ => { }, maxCharacters: tacticalMax);
        tactical.TryStartWriting(match, frame, second, revision,
            (candidate, topic, _, _, _) => writing.Request(candidate, topic?.Cue, second), followUpWindow);
    }

    private bool CanPlay(CommentaryCue cue) => (cue.Recordings ??= recordings)?.HasRecording(cue) == true;

    private void Play(CommentaryCue cue, MatchSnapshot frame, double second)
    {
        var catalog = cue.Recordings ?? recordings;
        var selection = repetition.Reserve(recent, catalog, cue, second, limit, out var rejected, out _);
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
        var recordedFailure = failures.FirstOrDefault(item => item.Data.Int("signalIndex") == Signal(cue) &&
            item.Data.String("line") == clip.Name && item.Second <= second && !failedAttempts.Contains(item.Order));
        if (recordedFailure != null)
        {
            failedAttempts.Add(recordedFailure.Order);
            Report(cue, second, "开播失败", clip.Name, clip.Text, recordedFailure.Data.String("detail"));
            match.RetryFailedRecording(cue, clip.Name, catalog, second);
            match.MarkPlaybackFailed(playing.HasValue);
            return;
        }
        End(second, "比赛事件接管");
        var counted = frame.Mode != MatchMode.Replay || !match.HasFinished;
        catalog.MarkPlayed(selection);
        if (counted)
            repetition.Played(selection, selection.Scene ?? cue.Scene);
        recent.MarkStarted(selection);
        match.MarkPlaybackStarted(cue, second, selection);
        Report(cue, second, "开播", clip.Name, clip.Text, counted: counted);
        tactical.RememberHighlightText(cue, clip.Text);
        if (frame.Mode != MatchMode.Replay)
            observations.MarkFixedSpoken(cue, clip.Text);
        if (clip.Seconds is double duration && duration >= 0)
            playing = (cue, clip.Name, clip.Text, second + duration);
        else
            missing.Add($"比赛时刻 {cue.Clock} 缺少录音时长。");
    }

    private void PlayLive(CommentaryCue cue, double second)
    {
        End(second, "比赛事件接管");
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
            missing.Add($"比赛时刻 {cue.Clock} 缺少智能解说时长。");
            tactical.DetachSpeech()?.Dispose();
        }
    }

    private void End(double second, string reason)
    {
        if (playing is not { } old)
            return;
        Report(old.Cue, second, "结束", old.Line, old.Text, reason);
        if (old.Cue.LiveLine != null)
            tactical.DetachSpeech()?.Dispose();
        else
            tactical.EndOriginal(old.Cue, second, natural: reason == "播完");
        recent.MarkEnded(second);
        playing = null;
    }

    private static int? Signal(CommentaryCue cue) =>
        cue.DiagnosticEventIndex ?? (cue.SignalIndex >= 0 ? cue.SignalIndex : cue.ReplayOf?.Index);

    private void Report(CommentaryCue cue, double second, string stage, string line = null, string text = null,
        string reason = null, bool? counted = null) =>
        output.Add(new MatchLogPlayback(second, stage, cue.Scene.ToString(), Signal(cue), line, text, reason, counted));

    internal MatchLogResult Finish()
    {
        if (playing is { } last)
            End(last.End, "播完");
        if (frames == 0)
            missing.Add("缺少可重跑的比赛状态。");
        if (recordings == null)
            missing.Add("缺少可重跑的录音清单。");
        return new MatchLogResult(output.ToArray(), missing.ToArray(), missing.Count == 0);
    }
}
