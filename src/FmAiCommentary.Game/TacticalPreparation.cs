using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
    private bool originalEnded;
    private CancellationTokenSource writingCancellation;
    internal Task<LiveLine> Writing { get; private set; }
    internal CommentaryCue WritingHighlight { get; private set; }
    internal LiveSpeechAudio Speech { get; private set; }

    internal bool WholeComesFirst => wholeOrder.HasValue && (Original == null || wholeOrder < highlightOrder);
    internal bool HighlightComesFirst => Original != null && !WholeComesFirst;

    internal void OfferWhole() => wholeOrder ??= ++order;
    internal void ConsumeWhole() => wholeOrder = null;

    internal void OfferHighlight(CommentaryCue cue)
    {
        var key = HighlightIdentity(cue);
        if (seen.Contains(key))
            return;
        if (Original != null && HighlightIdentity(Original) == key)
        {
            Original = cue;
            return;
        }
        ForgetHighlight();
        Original = cue;
        highlightOrder = ++order;
    }

    internal void BeginOriginal(CommentaryCue cue, string text, double expectedEnd)
    {
        if (!ReferenceEquals(Original, cue))
            return;
        seen.Add(HighlightIdentity(cue));
        OriginalText = text;
        ExpectedEnd = expectedEnd;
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

    private static (int Clock, int Index) HighlightIdentity(CommentaryCue cue) =>
        cue.ShotAttempt is { } shot ? (shot.Clock, shot.Index) : (cue.Clock, cue.SignalIndex);

    internal void Reset()
    {
        order = 0;
        wholeOrder = null;
        ForgetHighlight();
        seen.Clear();
        dispatched.Clear();
    }

        internal bool TryStartWriting(Func<CancellationToken, Task<LiveLine>> write, CommentaryCue highlight = null)
    {
        if (Writing != null || Speech != null ||
            (highlight == null ? !WholeComesFirst : !HighlightComesFirst || !ReferenceEquals(highlight, Original)))
            return false;
        writingCancellation = new CancellationTokenSource();
        WritingHighlight = highlight;
        Writing = write(writingCancellation.Token);
        return true;
    }

    internal Task<LiveLine> DiscardUnusableWholeWriting()
    {
        if (WritingHighlight != null || Writing is not { IsCompleted: true } completed ||
            completed.IsCompletedSuccessfully && completed.Result != null)
            return null;
        CancelWriting(keepHighlight: true);
        return completed;
    }

    internal void CancelWriting(bool keepHighlight)
    {
        if (!keepHighlight && WritingHighlight != null && ReferenceEquals(WritingHighlight, Original))
            ForgetHighlight();
        if (Writing is { IsCompleted: false } pending)
            _ = pending.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        else
            _ = Writing?.Exception;
        writingCancellation?.Cancel();
        writingCancellation?.Dispose();
        writingCancellation = null;
        Writing = null;
        WritingHighlight = null;
    }

    internal bool TryStartSpeech(Func<LiveSpeechAudio> prepare)
    {
        if (Writing != null || Speech != null)
            return false;
        Speech = prepare();
        return true;
    }

    internal LiveSpeechAudio DetachSpeech()
    {
        var speech = Speech;
        Speech = null;
        return speech;
    }

    internal bool CanPrepareWhole => WholeComesFirst && Writing == null && Speech == null;

    internal bool CanPrepareHighlight(MatchCommentary match, CommentaryCue current, double now) =>
        HighlightComesFirst && Writing == null && Speech == null && ReferenceEquals(Original, current) && ExpectedEnd is double end &&
        HasTimeForSpeech(end - now) && match.TacticalIntervalElapsed(end) && !match.HasTacticalHighlight(now);

    internal bool CanSendHighlight(MatchCommentary match, CommentaryCue original, double now, bool originalCanFinish) =>
        originalCanFinish && ReferenceEquals(Original, original) && ExpectedEnd is double end &&
        HasTimeForSpeech(end - now) && match.TacticalIntervalElapsed(end) && !match.HasTacticalHighlight(now);

    private static bool HasTimeForSpeech(double remaining) =>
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
            !match.HasTacticalHighlight(now) && result.Next == null &&
            !result.StopCurrent && !result.FadeCurrent;
        if (atEnd && ReferenceEquals(finishedOriginal, Original))
            ForgetHighlight();
        return result;
    }
}
