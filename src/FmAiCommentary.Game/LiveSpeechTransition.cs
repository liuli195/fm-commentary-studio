using System;

namespace FmAiCommentary;

internal enum LiveSpeechReadiness { Waiting, Ready, Expired, Unavailable, Repeated }

internal static class LiveSpeechTransition
{
    internal static LiveSpeechReadiness Inspect(LiveSpeechAudio audio, double now, Predicate<LiveLine> permitted)
    {
        if (MatchCommentary.HasExpired(audio.Cue, now))
            return LiveSpeechReadiness.Expired;
        if (audio.Response.IsFaulted || audio.Response.IsCanceled ||
            audio.Response.IsCompletedSuccessfully && !audio.Ready)
            return LiveSpeechReadiness.Unavailable;
        if (!audio.Ready)
            return LiveSpeechReadiness.Waiting;
        if (!permitted(audio.Line))
            return LiveSpeechReadiness.Repeated;
        return LiveSpeechReadiness.Ready;
    }
}
