using System;
using System.Globalization;

namespace FmAiCommentary;

internal sealed class PlaybackTimeline
{
    internal static string TakeoverOutcome(CommentaryCue cue) =>
        MatchCommentary.IsImportantHighlightTakeover(cue) ? "比赛事件接管" : InterruptedOutcome;

    internal const float FadeSeconds = 0.4f;
    internal const string InterruptedOutcome = "中断";
    internal const string VoiceStoppedOutcome = "播中停止";
    internal const string FadeOutcome = "淡出";
    private double? startedAt;
    private double? previousStartedAt;
    private double? endedAt;
    private string group;
    internal CommentaryCue Current { get; private set; }
    internal Guid Match { get; private set; } = Guid.NewGuid();
    internal void NextMatch() => Match = Guid.NewGuid();

    internal string Begin(CommentaryCue cue, double now, DateTimeOffset utc, string playbackGroup, string context = null, string recordingText = null)
    {
        var startGap = previousStartedAt is double start ? (now - start).ToString("F3", CultureInfo.InvariantCulture) : "首次";
        var silence = endedAt is double end ? (now - end).ToString("F3", CultureInfo.InvariantCulture) : "首次";
        Current = cue;
        startedAt = previousStartedAt = now;
        group = playbackGroup;
        var detail = FormattableString.Invariant($"组 {group}，距上句开口 {startGap} 秒，距上句结束 {silence} 秒，入队后 {now - cue.QueuedAt:F3} 秒");
        var text = PlaybackLog.ShareableText(cue.LiveLine?.Text ?? recordingText) ?? "未取得";
        return Note(cue, now, utc, "开播", $"{(context == null ? detail : $"{detail}，{context}")}，台词正文 {text}");
    }

    internal string End(double now, DateTimeOffset utc, string outcome)
    {
        if (Current == null)
            return null;
        var line = Note(Current, now, utc, "结束",
            FormattableString.Invariant($"组 {group}，已播 {now - startedAt:F3} 秒，结果 {outcome}"));
        Current = null;
        startedAt = null;
        endedAt = now;
        return line;
    }

    internal static string SentenceFingerprint(string text, SpokenLine recording)
    {
        var key = SpokenLine.TextKey(text) ?? recording.Full;
        return key == null ? "未取得" :
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16];
    }

    internal static void RecordWritingRejection(PlaybackLog log, Guid match, long cue, double second, string text, string reason) =>
        log.EnqueueEvidence(match, second, "writing-rejected", new { cue, text, reason });

    internal void RecordCueEvidence(PlaybackLog log, CommentaryCue cue, double now, string action, string detail,
        RecordingSelection recording = null, CommentaryCue replacement = null, int? catalog = null,
        double? audioSeconds = null, int? playerSample = null, bool? counted = null, bool? naturalEnd = null,
        string playbackText = null)
    {
        log.EnqueueEvidence(cue.DiagnosticMatch ?? Match, now, "cue", new
        {
            cue = cue.DiagnosticId, scene = cue.Scene.ToString(), cue.Clock, cue.QueuedAt,
            cue.Source, signalIndex = cue.ReplaySignalIndex,
            originalCue = cue.TacticalTopic?.DiagnosticId ?? cue.ReplacedDiagnosticId,
            replacementCue = replacement?.DiagnosticId,
            replacementSignal = replacement?.ReplaySignalIndex,
            replacementHighlight = replacement == null ? (bool?)null : MatchCommentary.IsImportantHighlightTakeover(replacement),
            shotIndex = cue.ShotAttempt?.Index, shotClock = cue.ShotAttempt?.Clock,
            cue.Team, cue.Player, replay = cue.ReplayOf, action, detail,
            text = cue.LiveLine?.Text ?? playbackText ?? recording?.Clip.Text ?? cue.DiagnosticText,
            line = cue.LiveLine?.Id ?? ReplayRecordingIdentity.For(recording?.Clip.Name),
            position = recording?.Position ?? cue.AudioPosition,
            catalog, audioSeconds, playerSample, counted, naturalEnd,
        });
    }

    internal string Note(CommentaryCue cue, double now, DateTimeOffset utc, string action, string detail)
    {
        cue.DiagnosticMatch ??= Match;
        return FormattableString.Invariant($"播放时序：{utc:O}，运行秒 {now:F3}，{action}，{cue.Scene}，{cue.Source}，比赛时刻 {cue.Clock}，{cue.DiagnosticReference}，场次 {cue.DiagnosticMatch:N}，{detail}");
    }
}
