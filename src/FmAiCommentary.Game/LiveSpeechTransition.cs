using System;

namespace FmAiCommentary;

internal enum LiveSpeechReadiness { Waiting, Ready, Deferred, Expired, Unavailable, Repeated }

internal static class LiveSpeechTransition
{
    internal static bool NeedsStatisticsRefresh(MatchStreamingBudget budget, LiveSpeechAudio waiting) =>
        budget?.CanRequest == true || waiting is { Started: false, Line.CanDeferAcrossHighlight: false };

    internal static LiveSpeechReadiness Inspect(LiveSpeechAudio audio, double now, Predicate<LiveLine> permitted,
        bool canStart = true)
    {
        if (audio.Response.IsFaulted || audio.Response.IsCanceled ||
            audio.Response.IsCompletedSuccessfully && !audio.Ready)
            return LiveSpeechReadiness.Unavailable;
        if (!canStart)
        {
            audio.Deferred = true;
            return LiveSpeechReadiness.Deferred;
        }
        if (audio.Cue.TacticalTopic == null && !audio.Deferred && MatchCommentary.HasExpired(audio.Cue, now, audio.RequestedAt))
            return LiveSpeechReadiness.Expired;
        if (!audio.Ready)
            return LiveSpeechReadiness.Waiting;
        if (!permitted(audio.Line))
            return LiveSpeechReadiness.Repeated;
        return LiveSpeechReadiness.Ready;
    }
}
