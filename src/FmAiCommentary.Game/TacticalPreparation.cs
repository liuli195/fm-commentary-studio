using System;
using System.Collections.Generic;

namespace FmAiCommentary;

internal sealed class TacticalPreparation
{
    private long order;
    private long? wholeOrder;
    private long highlightOrder;
    private readonly HashSet<(int Clock, int Index)> seen = new();
    private readonly HashSet<string> dispatched = new(StringComparer.Ordinal);

    internal CommentaryCue Original { get; private set; }
    internal string OriginalText { get; private set; }
    internal double? ExpectedEnd { get; private set; }
    internal long OriginalRevision { get; private set; }
    private bool originalEnded;

    internal bool WholeComesFirst => wholeOrder.HasValue && (Original == null || wholeOrder < highlightOrder);
    internal bool HighlightComesFirst => Original != null && !WholeComesFirst;

    internal void OfferWhole() => wholeOrder ??= ++order;
    internal void ConsumeWhole() => wholeOrder = null;

    internal void OfferHighlight(CommentaryCue cue)
    {
        if (!seen.Add(cue.ShotAttempt is { } attempt ? (attempt.Clock, attempt.Index) : (cue.Clock, cue.SignalIndex)))
            return;
        ForgetHighlight();
        Original = cue;
        highlightOrder = ++order;
    }

    internal void BeginOriginal(CommentaryCue cue, string text, double expectedEnd, long revision)
    {
        if (!ReferenceEquals(Original, cue))
            return;
        OriginalText = text;
        ExpectedEnd = expectedEnd;
        OriginalRevision = revision;
    }

    internal bool FinishOriginal(CommentaryCue cue, bool completed)
    {
        if (cue == null || !ReferenceEquals(Original, cue))
            return false;
        if (!completed)
        {
            ForgetHighlight();
            return false;
        }
        originalEnded = true;
        return true;
    }

    internal void ForgetHighlight()
    {
        Original = null;
        OriginalText = null;
        ExpectedEnd = null;
        originalEnded = false;
    }

    internal void Reset()
    {
        order = 0;
        wholeOrder = null;
        ForgetHighlight();
        seen.Clear();
        dispatched.Clear();
    }

    internal bool CanPrepareHighlight(MatchCommentary match, CommentaryCue current, double now, bool occupied) =>
        HighlightComesFirst && !occupied && ReferenceEquals(Original, current) && ExpectedEnd is double end &&
        HasTimeForSpeech(end - now) && match.TacticalIntervalElapsed(end);

    internal static bool HasTimeForSpeech(double remaining) =>
        remaining >= (double)LiveSpeechAudio.StartupBufferSamples / DoubaoSpeechClient.SampleRate;

    internal bool CanDispatch(SpokenLine line) => !dispatched.Contains(SpokenLine.TextKey(line.Full));
    internal bool ReserveSpeech(SpokenLine line, MatchStreamingBudget budget, int characters)
    {
        var key = SpokenLine.TextKey(line.Full);
        if (dispatched.Contains(key) || !budget.TryReserve(characters))
            return false;
        dispatched.Add(key);
        return true;
    }

    internal CommentaryDecision Observe(MatchCommentary match, MatchSnapshot snapshot, double now, bool playing,
        Func<CommentaryCue, bool> hasRecording, CommentaryCue waiting, bool highlightReady, bool keepTiming,
        bool allowTactics, out bool openHighlight)
    {
        var highlight = waiting?.AnalysisOriginal != null;
        var finishedOriginal = originalEnded ? Original : null;
        var atEnd = finishedOriginal != null;
        originalEnded = false;
        var attempt = highlight && atEnd && highlightReady && keepTiming && !playing &&
            !snapshot.FastForwarding && snapshot.Mode != MatchMode.Replay &&
            ReferenceEquals(waiting.AnalysisOriginal, Original) && match.TacticalIntervalElapsed(now);
        var reservation = !playing && keepTiming && (!highlight || attempt) ? waiting : null;
        var result = match.Observe(snapshot, now, playing, hasRecording, reservation, allowTactics);
        openHighlight = attempt && ReferenceEquals(waiting.AnalysisOriginal, Original) &&
            OriginalRevision == match.TacticalHighlightRevision && result.Next == null &&
            !result.StopCurrent && !result.FadeCurrent;
        if (atEnd && ReferenceEquals(finishedOriginal, Original))
            ForgetHighlight();
        return result;
    }
}
