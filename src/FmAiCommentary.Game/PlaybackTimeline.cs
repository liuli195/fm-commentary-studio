using System;
using System.Globalization;

namespace FmAiCommentary;

internal sealed class PlaybackTimeline
{
    private double? startedAt;
    private double? previousStartedAt;
    private double? endedAt;
    private string group;
    internal CommentaryCue Current { get; private set; }

    internal string Begin(CommentaryCue cue, double now, DateTimeOffset utc, string playbackGroup)
    {
        var startGap = previousStartedAt is double start ? (now - start).ToString("F3", CultureInfo.InvariantCulture) : "首次";
        var silence = endedAt is double end ? (now - end).ToString("F3", CultureInfo.InvariantCulture) : "首次";
        Current = cue;
        startedAt = previousStartedAt = now;
        group = playbackGroup;
        return Note(cue, now, utc, "开播", $"组 {group}，距上句开口 {startGap} 秒，距上句结束 {silence} 秒");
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

    internal string Note(CommentaryCue cue, double now, DateTimeOffset utc, string action, string detail) =>
        FormattableString.Invariant($"播放时序：{utc:O}，运行秒 {now:F3}，{action}，{cue.Scene}，{cue.Source}，比赛时刻 {cue.Clock}，{detail}");
}
