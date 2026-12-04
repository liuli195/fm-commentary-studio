using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TacticalPreparation
{
    private bool wholeOffered;
    private (CommentaryCue Cue, string Phase, int Home, int Away, string Text)? highlight;
    private readonly HashSet<(int Clock, int Index)> seen = new();
    private (CommentaryCue Original, double Seconds, double? EndsAt)? followUp;
    private readonly HashSet<string> dispatched = new(StringComparer.Ordinal);
    private CancellationTokenSource writingCancellation;
    private Task<LiveLine> writing;
    private CommentaryCue writingTopic;
    private (string Phase, int Home, int Away, int Clock, long HighlightRevision, int? StatisticsRevision) writingContext;

    internal bool IsWriting => writing != null;
    internal bool HasFollowUp => followUp.HasValue;
    internal LiveSpeechAudio Speech { get; private set; }

    internal void OfferWhole() => wholeOffered = true;
    internal void ConsumeWhole() => wholeOffered = false;

    internal void OfferHighlight(CommentaryCue cue, MatchSnapshot frame, string phase)
    {
        var key = HighlightIdentity(cue);
        if (seen.Contains(key))
            return;
        highlight = (cue, phase, frame.HomeGoals, frame.AwayGoals, null);
    }

    internal void RememberHighlightText(CommentaryCue cue, string text)
    {
        if (highlight is { } topic && ReferenceEquals(topic.Cue, cue))
            highlight = string.IsNullOrWhiteSpace(text) ? null : (topic.Cue, topic.Phase, topic.Home, topic.Away, text);
    }

    internal void ForgetHighlight() => highlight = null;

    internal bool EndOriginal(CommentaryCue cue, double now, bool natural)
    {
        if (followUp is not { } state || !ReferenceEquals(state.Original, cue))
            return false;
        if (natural)
            followUp = (cue, state.Seconds, now + state.Seconds);
        else
            CancelFollowUp();
        return true;
    }

    internal void CancelFollowUp()
    {
        if (followUp is { } state && ReferenceEquals(state.Original, writingTopic))
            CancelWriting();
        followUp = null;
    }

    private static (int Clock, int Index) HighlightIdentity(CommentaryCue cue) =>
        cue.ShotAttempt is { } shot ? (shot.Clock, shot.Index) : (cue.Clock, cue.SignalIndex);

    internal void Reset()
    {
        CancelWriting();
        ConsumeWhole();
        CancelFollowUp();
        ForgetHighlight();
        seen.Clear();
        dispatched.Clear();
    }

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Task<LiveLine>> write,
        double followUpSeconds = PluginConfiguration.DefaultHighlightFollowUpWindow)
    {
        var whole = wholeOffered;
        ConsumeWhole();
        var started = highlight is { Text: not null };
        if (IsWriting || Speech != null || !match.TacticalIntervalElapsed(now) ||
            match.TacticalPhase(frame) is not { } phase)
        {
            if (started)
                ForgetHighlight();
            return false;
        }

        if (highlight is { } pending && (pending.Home != frame.HomeGoals ||
            pending.Away != frame.AwayGoals || pending.Phase != phase ||
            !match.TacticalTopicApplies(pending.Cue) || frame.Clock < pending.Cue.Clock || frame.Clock - pending.Cue.Clock > TacticalTeamStatistics.MaximumAge))
            ForgetHighlight();

        (CommentaryCue Cue, string OriginalText)? topic = null;
        if (highlight is { } selected && !string.IsNullOrWhiteSpace(selected.Text))
        {
            topic = (selected.Cue, selected.Text);
            seen.Add(HighlightIdentity(selected.Cue));
            followUp = (selected.Cue, followUpSeconds, null);
            ForgetHighlight();
        }
        else if (!whole || !match.CanQueueTactical(now))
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
            CancelFollowUp();
            CancelWriting();
            return;
        }
        if (!writing.IsCompleted)
            return;
        if (writing.IsFaulted)
            reportError(writing.Exception.GetBaseException());
        var line = writing.IsCompletedSuccessfully ? writing.Result : null;
        var topic = writingTopic;
        CancelWriting();
        if (line == null)
        {
            CancelFollowUp();
            return;
        }
        if (line.Text.Length > maxCharacters)
        {
            CancelFollowUp();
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
        if (Speech == null)
            CancelFollowUp();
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
        CancelFollowUp();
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

    internal CommentaryDecision Observe(MatchCommentary match, MatchSnapshot snapshot, double now, bool playing,
        Func<CommentaryCue, bool> hasRecording, Predicate<LiveLine> permitted, bool keepTiming,
        bool allowTactics, out LiveSpeechReadiness? readiness)
    {
        var followUpSpeech = Speech is { Started: false, Cue.TacticalTopic: not null };
        readiness = Speech is { Started: false } waiting
            ? LiveSpeechTransition.Inspect(waiting, now, permitted,
                keepTiming && !playing && !snapshot.FastForwarding && snapshot.Mode != MatchMode.Replay)
            : null;
        if (followUp is { } active &&
            (!keepTiming || snapshot.FastForwarding || snapshot.Mode == MatchMode.Replay ||
             snapshot.HomeGoals != writingContext.Home || snapshot.AwayGoals != writingContext.Away ||
             !match.TacticalTopicApplies(active.Original) ||
             active.EndsAt is double deadline && (now > deadline || now == deadline && readiness != LiveSpeechReadiness.Ready) ||
             readiness is LiveSpeechReadiness.Unavailable or LiveSpeechReadiness.Repeated))
            CancelFollowUp();
        if (followUpSpeech && !followUp.HasValue)
            readiness = LiveSpeechReadiness.Expired;

        var decision = match.Observe(snapshot, now, playing, hasRecording,
            readiness == LiveSpeechReadiness.Ready && (!followUpSpeech || followUp?.EndsAt.HasValue == true)
                ? Speech.Cue : null, allowTactics, followUp?.EndsAt.HasValue == true ? followUp.Value.Original : null);
        if (followUp is { } current)
        {
            var selectedFollowUp = ReferenceEquals(decision.Next?.TacticalTopic, current.Original);
            if (selectedFollowUp || decision.Next is { } next && MatchCommentary.BroadcastTier(next.Scene) == 2 ||
                !match.TacticalTopicApplies(current.Original))
            {
                CancelFollowUp();
                if (followUpSpeech && !selectedFollowUp)
                    readiness = LiveSpeechReadiness.Expired;
            }
        }
        return decision;
    }
}
