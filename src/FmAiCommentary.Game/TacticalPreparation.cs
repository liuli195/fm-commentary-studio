using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TacticalPreparation
{
    private bool wholeOffered;
    private (CommentaryCue Cue, string Text)? highlight;
    private readonly HashSet<(int Clock, int Index)> seen = new();
    private (CommentaryCue Original, double Seconds, double? EndsAt)? followUp;
    private readonly HashSet<string> dispatched = new(StringComparer.Ordinal);
    private sealed class WritingRequest
    {
        internal readonly CancellationTokenSource Stop = new();
        internal string Reason;
        internal bool FinishSentRequest;
    }

    private WritingRequest writingRequest;
    private Task<LiveLine> writing;
    private CommentaryCue writingTopic;
    private (string Phase, int Home, int Away, int Clock, long HighlightRevision, int? StatisticsRevision) writingContext;

    internal bool IsWriting => writing != null;
    internal bool HasFollowUp => followUp.HasValue;
    internal double? FollowUpDeadline => followUp?.EndsAt;
    internal bool FollowUpHasNoWait => followUp is { Seconds: 0 };
    internal Action<string> ReportFollowUp { get; set; }
    internal LiveSpeechAudio Speech { get; private set; }

    internal void OfferWhole() => wholeOffered = true;
    internal void ConsumeWhole() => wholeOffered = false;

    internal void OfferHighlight(CommentaryCue cue, MatchSnapshot frame, string phase)
    {
        if (!seen.Contains(HighlightIdentity(cue)))
            cue.FollowUpContext = (phase, frame.HomeGoals, frame.AwayGoals);
    }

    internal void RememberHighlightText(CommentaryCue cue, string text)
    {
        if (cue.FollowUpContext.HasValue && !seen.Contains(HighlightIdentity(cue)) && !string.IsNullOrWhiteSpace(text))
            highlight = (cue, text);
    }

    internal void ForgetHighlight() => highlight = null;

    internal bool EndOriginal(CommentaryCue cue, double now, bool natural)
    {
        if (followUp is not { } state || !ReferenceEquals(state.Original, cue))
            return false;
        if (!natural)
            CancelFollowUp("原播报未自然结束");
        else if (state.Seconds == 0 && Speech is not { Ready: true })
            CancelFollowUp("原播报结束时声音未就绪");
        else
            followUp = (cue, state.Seconds, now + state.Seconds);
        return true;
    }

    internal void CancelFollowUp(string reason = null)
    {
        if (followUp is { } state)
        {
            if (reason != null)
                ReportFollowUp?.Invoke($"精彩接话取消：{state.Original.Source}，{state.Original.Clock}，{reason}");
            if (ReferenceEquals(state.Original, writingTopic))
                CancelWriting(reason, finishSentRequest: reason is "原播报未自然结束" or "原播报结束时声音未就绪" or
                    "没有适用的播放时机" or "超过接话窗口" or "重点播报接管");
        }
        followUp = null;
    }

    private static (int Clock, int Index) HighlightIdentity(CommentaryCue cue) =>
        cue.ShotAttempt is { } shot ? (shot.Clock, shot.Index) : (cue.Clock, cue.SignalIndex);

    internal void Reset()
    {
        CancelWriting("本场解说已重置");
        ConsumeWhole();
        CancelFollowUp();
        ForgetHighlight();
        seen.Clear();
        dispatched.Clear();
    }

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Task<LiveLine>> write,
        double followUpSeconds = PluginConfiguration.DefaultHighlightFollowUpWindow) =>
        TryStartWriting(match, frame, now, statisticsRevision, (topic, token, _, _) => write(topic, token), followUpSeconds);

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Func<string>, Func<bool>, Task<LiveLine>> write,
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

        if (highlight is { } pending && (!match.FollowUpApplies(pending.Cue, frame) ||
            frame.Clock < pending.Cue.Clock || frame.Clock - pending.Cue.Clock > TacticalTeamStatistics.MaximumAge))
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
        var request = writingRequest = new WritingRequest();
        writing = write(topic, request.Stop.Token, () => Volatile.Read(ref request.Reason), () => request.FinishSentRequest);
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
            CancelFollowUp("比赛资料已过时");
            CancelWriting("比赛资料已过时");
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
        if (DoubaoSpeechClient.EstimateBillableCharacters(line.Text) > maxCharacters)
        {
            CancelFollowUp("正文超过当前配置上限");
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
            CancelFollowUp("台词不可配音或资料已过时");
    }

    internal void CancelWriting(string reason = null, bool finishSentRequest = false)
    {
        if (writing is { IsCompleted: false } pending)
            _ = pending.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        else
            _ = writing?.Exception;
        if (writingRequest is { } request)
        {
            if (reason != null) Volatile.Write(ref request.Reason, $"请求取消（{reason}）");
            request.FinishSentRequest = finishSentRequest;
            request.Stop.Cancel();
            request.Stop.Dispose();
            writingRequest = null;
        }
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

    internal void ReleaseUnsentSpeech(SpokenLine line, MatchStreamingBudget budget, int characters)
    {
        if (dispatched.Remove(SpokenLine.TextKey(line.Full))) budget.Release(characters);
    }

    internal CommentaryDecision Observe(MatchCommentary match, MatchSnapshot snapshot, double now, bool playing,
        Func<CommentaryCue, bool> hasRecording, Predicate<LiveLine> permitted, bool keepTiming,
        bool allowTactics, out LiveSpeechReadiness? readiness, Predicate<LiveLine> canPrepare = null,
        double? followUpNow = null, Action<LiveLine> onRejectedDraft = null)
    {
        var windowTime = followUpNow ?? now;
        (CommentaryCue Source, LiveLine Line)? rejectedDraft = null;
        var followUpSpeech = Speech is { Started: false, Cue.TacticalTopic: not null };
        readiness = Speech is { Started: false } waiting
            ? LiveSpeechTransition.Inspect(waiting, now, permitted,
                keepTiming && !playing && !snapshot.FastForwarding && snapshot.Mode != MatchMode.Replay)
            : null;
        if (followUp is { } active)
        {
            if (!keepTiming || !match.FollowUpApplies(active.Original, snapshot))
                CancelFollowUp("没有适用的播放时机");
            else if (readiness is LiveSpeechReadiness.Unavailable or LiveSpeechReadiness.Repeated)
                CancelFollowUp("声音不可用或台词重复");
            else if (active.EndsAt is double deadline &&
                (windowTime > deadline || windowTime == deadline && readiness != LiveSpeechReadiness.Ready))
                CancelFollowUp("超过接话窗口");
            else if (writing is { IsFaulted: true } or { IsCanceled: true })
                CancelFollowUp("写词失败或取消");
            else if (writing is { IsCompletedSuccessfully: true } completed &&
                (completed.Result == null || canPrepare?.Invoke(completed.Result) == false))
            {
                if (completed.Result != null)
                    rejectedDraft = (active.Original, completed.Result);
                CancelFollowUp(completed.Result == null ? "写词留白" : "台词不可配音");
            }
        }
        if (followUpSpeech && !followUp.HasValue)
            readiness = LiveSpeechReadiness.Expired;

        var decision = match.Observe(snapshot, now, playing, hasRecording,
            readiness == LiveSpeechReadiness.Ready && (!followUpSpeech || followUp?.EndsAt.HasValue == true)
                ? Speech.Cue : null, allowTactics, followUp?.EndsAt.HasValue == true ? followUp.Value.Original : null);
        var priorityTookOver = decision.Next is { } next && MatchCommentary.IsPriorityPlayback(next);
        if (rejectedDraft is { } rejected && !priorityTookOver && match.FollowUpApplies(rejected.Source, snapshot))
            onRejectedDraft?.Invoke(rejected.Line);
        if (followUp is { } current)
        {
            var selectedFollowUp = ReferenceEquals(decision.Next?.TacticalTopic, current.Original);
            if (selectedFollowUp || priorityTookOver || !match.FollowUpApplies(current.Original, snapshot))
            {
                CancelFollowUp(selectedFollowUp ? null : priorityTookOver ? "重点播报接管" : "比赛资料已过时");
                if (followUpSpeech && !selectedFollowUp)
                    readiness = LiveSpeechReadiness.Expired;
            }
        }
        return decision;
    }
}
