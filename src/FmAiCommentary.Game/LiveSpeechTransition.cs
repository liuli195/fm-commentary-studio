using System;

namespace FmAiCommentary;

internal enum LiveSpeechReadiness { Waiting, Ready, Expired, Unavailable, Repeated }

internal static class LiveSpeechTransition
{
    internal static bool ShouldEndForDecision(CommentaryCue current, CommentaryDecision decision, bool preparingTakeover) =>
        decision.StopCurrent || decision.FadeCurrent || decision.Next is { } next && !preparingTakeover &&
        (current.Scene != CommentaryScene.TacticalAnalysis || next.LiveLine != null);

    internal static bool CanStillStart(CommentaryCue cue, double now, LiveSpeechAudio current, int playerPosition)
    {
        var wait = current != null && MatchCommentary.IsHighlightTakeover(current.Cue, cue)
            ? current.RemainingAudioSeconds(playerPosition) : 0;
        return !MatchCommentary.HasExpired(cue, now + wait);
    }

    internal static LiveSpeechReadiness Inspect(LiveSpeechAudio audio, double now, Predicate<LiveLine> permitted,
        LiveSpeechAudio current = null, int playerPosition = 0)
    {
        if (!CanStillStart(audio.Cue, now, current, playerPosition))
            return LiveSpeechReadiness.Expired;
        if (audio.Response.IsFaulted || audio.Response.IsCanceled ||
            audio.Response.IsCompletedSuccessfully && !audio.Ready)
            return LiveSpeechReadiness.Unavailable;
        if (!audio.Ready)
            return LiveSpeechReadiness.Waiting;
        if (!permitted(audio.Line))
            return LiveSpeechReadiness.Repeated;
        // PCM carries no trustworthy word boundaries. Only a completed, actually played
        // sentence is safe; a drained network buffer or generated silence is not.
        if (current != null && MatchCommentary.IsHighlightTakeover(current.Cue, audio.Cue) &&
            !current.HasPlayedAll(playerPosition))
            return LiveSpeechReadiness.Waiting;
        return LiveSpeechReadiness.Ready;
    }
}
