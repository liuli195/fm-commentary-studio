using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TacticalPreparation
{
    private long order;
    private long? wholeOrder;
    private long highlightOrder;
    private (CommentaryCue Cue, string Phase, int Home, int Away, string Text)? highlight;
    private readonly HashSet<(int Clock, int Index)> seen = new();
    private readonly HashSet<string> dispatched = new(StringComparer.Ordinal);
    private CancellationTokenSource writingCancellation;
    private Task<LiveLine> writing;
    private CommentaryCue writingTopic;
    private (string Phase, int Home, int Away, int Clock, long HighlightRevision, int? StatisticsRevision) writingContext;

    internal bool IsWriting => writing != null;
    internal LiveSpeechAudio Speech { get; private set; }

    internal void OfferWhole() => wholeOrder ??= ++order;
    internal void ConsumeWhole() => wholeOrder = null;

    internal void OfferHighlight(CommentaryCue cue, MatchSnapshot frame, string phase)
    {
        var key = HighlightIdentity(cue);
        if (seen.Contains(key))
            return;
        if (highlight is not { } previous || HighlightIdentity(previous.Cue) != key)
            highlightOrder = ++order;
        highlight = (cue, phase, frame.HomeGoals, frame.AwayGoals, null);
    }

    internal void RememberHighlightText(CommentaryCue cue, string text)
    {
        if (highlight is { } topic && ReferenceEquals(topic.Cue, cue))
            highlight = (topic.Cue, topic.Phase, topic.Home, topic.Away, text);
    }

    internal void ForgetHighlight() => highlight = null;

    private static (int Clock, int Index) HighlightIdentity(CommentaryCue cue) =>
        cue.ShotAttempt is { } shot ? (shot.Clock, shot.Index) : (cue.Clock, cue.SignalIndex);

    internal void Reset()
    {
        CancelWriting();
        order = 0;
        wholeOrder = null;
        ForgetHighlight();
        seen.Clear();
        dispatched.Clear();
    }

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Task<LiveLine>> write)
    {
        if (IsWriting || Speech != null || !match.CanQueueTactical(now) || match.TacticalPhase(frame) is not { } phase)
            return false;

        if (highlight is { } pending && (pending.Home != frame.HomeGoals ||
            pending.Away != frame.AwayGoals || pending.Phase != phase ||
            !match.TacticalTopicApplies(pending.Cue) || frame.Clock < pending.Cue.Clock || frame.Clock - pending.Cue.Clock > TacticalTeamStatistics.MaximumAge))
            ForgetHighlight();

        (CommentaryCue Cue, string OriginalText)? topic = null;
        if (highlight is { } selected && (!wholeOrder.HasValue || highlightOrder < wholeOrder))
        {
            topic = (selected.Cue, selected.Text);
            seen.Add(HighlightIdentity(selected.Cue));
            ForgetHighlight();
        }
        else if (wholeOrder.HasValue)
            ConsumeWhole();
        else
            return false;

        writingContext = (phase, frame.HomeGoals, frame.AwayGoals, topic?.Cue.Clock ?? frame.Clock,
            match.TacticalHighlightRevision, statisticsRevision);
        writingTopic = topic?.Cue;
        writingCancellation = new CancellationTokenSource();
        writing = write(topic, writingCancellation.Token);
        return true;
    }

    internal void AdvanceWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<CommentaryCue, LiveSpeechAudio> prepare, Action<Exception> reportError,
        int maxCharacters = PluginConfiguration.DefaultTacticalAnalysisMaxCharacters)
    {
        if (writing == null)
            return;
        if (writingContext.Phase != match.TacticalContentPhase(frame) ||
            writingContext.Home != frame.HomeGoals || writingContext.Away != frame.AwayGoals ||
            !match.TacticalTopicApplies(writingTopic))
        {
            CancelWriting();
            return;
        }
        if (!writing.IsCompleted ||
            writing.IsCompletedSuccessfully && writing.Result != null && !match.CanQueueTactical(now))
            return;
        if (writing.IsFaulted)
            reportError(writing.Exception.GetBaseException());
        var line = writing.IsCompletedSuccessfully ? writing.Result : null;
        var topic = writingTopic;
        CancelWriting();
        if (line == null)
            return;
        if (DoubaoSpeechClient.EstimateBillableCharacters(line.Text) > maxCharacters)
        {
            reportError(new InvalidDataException("智能解说正文超过当前配置上限，跳过配音。"));
            return;
        }

        var cue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", writingContext.Clock, now)
        {
            LiveLine = line,
            TacticalContext = writingContext,
            TacticalTopic = topic,
        };
        if (match.TacticalContentApplies(cue, frame, statisticsRevision) &&
            !match.TacticalLineObsolete(cue, now))
            Speech = prepare(cue);
    }

    internal void CancelWriting()
    {
        if (writing is { IsCompleted: false } pending)
            _ = pending.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        else
            _ = writing?.Exception;
        writingCancellation?.Cancel();
        writingCancellation?.Dispose();
        writingCancellation = null;
        writing = null;
        writingTopic = null;
    }

    internal LiveSpeechAudio DetachSpeech()
    {
        var speech = Speech;
        Speech = null;
        return speech;
    }

    internal bool CanDispatch(SpokenLine line) => !dispatched.Contains(SpokenLine.TextKey(line.Full));

    internal bool ReserveSpeech(SpokenLine line, MatchStreamingBudget budget, int characters)
    {
        var key = SpokenLine.TextKey(line.Full);
        if (dispatched.Contains(key) || !budget.TryReserve(characters))
            return false;
        dispatched.Add(key);
        return true;
    }

    internal void ReleaseUnsentSpeech(SpokenLine line, MatchStreamingBudget budget, int characters)
    {
        if (dispatched.Remove(SpokenLine.TextKey(line.Full))) budget.Release(characters);
    }

    internal CommentaryDecision Observe(MatchCommentary match, MatchSnapshot snapshot, double now, bool playing,
        Func<CommentaryCue, bool> hasRecording, Predicate<LiveLine> permitted, bool keepTiming,
        bool allowTactics, out LiveSpeechReadiness? readiness)
    {
        readiness = Speech is { Started: false } waiting
            ? LiveSpeechTransition.Inspect(waiting, now, permitted,
                keepTiming && !playing && !snapshot.FastForwarding && snapshot.Mode != MatchMode.Replay)
            : null;
        return match.Observe(snapshot, now, playing, hasRecording,
            readiness == LiveSpeechReadiness.Ready ? Speech.Cue : null, allowTactics);
    }
}
