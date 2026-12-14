using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TacticalPreparation
{
    private bool wholeOffered;
    private bool introductionRequested;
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
    private CommentaryCue writingDiagnostic;
    private CommentaryCue followUpDiagnostic;
    private double writingStarted;
    private (string Phase, int Home, int Away, int Clock, long HighlightRevision, int? StatisticsRevision) writingContext;

    internal bool IsWriting => writing != null;
    internal long? PendingWritingId => writingDiagnostic?.DiagnosticId;
    internal bool HasFollowUp => followUp.HasValue;
    internal double? FollowUpDeadline => followUp?.EndsAt;
    internal bool FollowUpHasNoWait => followUp is { Seconds: 0 };
    internal Action<CommentaryCue, double?, string, string> ReportDiagnostic { get; set; }
    internal LiveSpeechAudio Speech { get; private set; }

    internal bool Enabled { get; private set; } = true;

    internal void SetEnabled(bool enabled, MatchCommentary match, Action<string> endWaiting)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        if (enabled) return;

        const string reason = "智能解说已关闭";
        CancelFollowUp(reason);
        CancelWriting(reason);
        ConsumeWhole();
        ForgetHighlight(reason);
        match.DiscardTacticalAnalysis(reason);
        if (Speech is { Started: false }) endWaiting(reason);
    }

    internal void CancelIntroduction()
    {
        if (IsWriting && writingContext.Phase == "赛前") CancelWriting("正式开赛，撤下未播介绍");
    }

    internal void InvalidateIntroduction() => introductionRequested = false;

    internal void OfferWhole() => wholeOffered = Enabled;
    internal void ConsumeWhole() => wholeOffered = false;

    internal void OfferHighlight(CommentaryCue cue, MatchSnapshot frame, string phase)
    {
        if (Enabled && !seen.Contains(HighlightIdentity(cue)))
            cue.FollowUpContext = (phase, frame.HomeGoals, frame.AwayGoals);
    }

    internal void RememberHighlightText(CommentaryCue cue, string text)
    {
        if (Enabled && cue.FollowUpContext.HasValue && !seen.Contains(HighlightIdentity(cue)) && !string.IsNullOrWhiteSpace(text))
            highlight = (cue, text);
    }

    internal void ForgetHighlight(string reason = null)
    {
        if (reason != null && highlight is { } pending && ReportDiagnostic != null)
            ReportDiagnostic(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", pending.Cue.Clock, pending.Cue.QueuedAt)
                { TacticalTopic = pending.Cue }, null, "未播放", reason);
        highlight = null;
    }

    internal bool EndOriginal(CommentaryCue cue, double now, bool natural, double? completedAt = null)
    {
        if (!natural && highlight is { } pending && ReferenceEquals(pending.Cue, cue))
            ForgetHighlight("原播报未自然结束");
        if (followUp is not { } state || !ReferenceEquals(state.Original, cue))
            return false;
        if (!natural)
            CancelFollowUp("原播报未自然结束");
        else if (completedAt is double finish && now > finish + state.Seconds)
            CancelFollowUp("超过接话窗口");
        else if (state.Seconds == 0 && Speech is not { Ready: true })
            CancelFollowUp("原播报结束时声音未就绪");
        else
            followUp = (cue, state.Seconds, (completedAt ?? now) + state.Seconds);
        return true;
    }

    internal void CancelFollowUp(string reason = null)
    {
        if (followUp is { } state)
        {
            if (ReferenceEquals(state.Original, writingTopic))
                CancelWriting(reason, finishSentRequest: reason is "原播报未自然结束" or "原播报结束时声音未就绪" or
                    "没有适用的播放时机" or "超过接话窗口" or "重点播报接管");
            else if (reason != null && Speech is { Started: false } audio && ReferenceEquals(audio.Cue.TacticalTopic, state.Original))
                audio.DiagnosticCancellation = reason;
            else if (reason != null && followUpDiagnostic != null)
                ReportDiagnostic?.Invoke(followUpDiagnostic, null, "未播放", reason);
        }
        followUp = null;
        followUpDiagnostic = null;
    }

    private static (int Clock, int Index) HighlightIdentity(CommentaryCue cue) =>
        cue.ShotAttempt is { } shot ? (shot.Clock, shot.Index) : (cue.Clock, cue.SignalIndex);

    internal void Reset()
    {
        CancelWriting("比赛切换");
        ConsumeWhole();
        CancelFollowUp();
        ForgetHighlight("比赛切换");
        seen.Clear();
        dispatched.Clear();
        introductionRequested = false;
    }

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Task<LiveLine>> write,
        double? followUpSeconds = null) =>
        TryStartWriting(match, frame, now, statisticsRevision, (topic, token, _, _) => write(topic, token), followUpSeconds);

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<(CommentaryCue Cue, string OriginalText)?, CancellationToken, Func<string>, Func<bool>, Task<LiveLine>> write,
        double? followUpSeconds = null) => TryStartWriting(match, frame, now, statisticsRevision,
            (_, topic, token, explain, finish) => write(topic, token, explain, finish), followUpSeconds);

    internal bool TryStartWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<CommentaryCue, (CommentaryCue Cue, string OriginalText)?, CancellationToken, Func<string>, Func<bool>, Task<LiveLine>> write,
        double? followUpSeconds = null)
    {
        if (!Enabled) return false;
        var whole = wholeOffered;
        ConsumeWhole();
        var gate = IsWriting || Speech != null ? "已有智能解说在准备" :
            !match.TacticalIntervalElapsed(now) ? "未达到智能解说最短间隔" : null;
        var phase = gate == null ? match.TacticalPhase(frame) : null;
        if (phase == null)
        {
            ForgetHighlight(gate ?? "当前比赛阶段不适用");
            if (whole)
                ReportWholeSkipped(frame.Clock, now, gate ?? "当前比赛阶段不适用");
            return false;
        }

        if (phase == "赛前")
        {
            if (introductionRequested || !frame.PreparingLineup)
                return false;
            whole = true;
        }

        if (highlight is { } pending && (!match.FollowUpApplies(pending.Cue, frame) ||
            frame.Clock < pending.Cue.Clock || frame.Clock - pending.Cue.Clock > TacticalTeamStatistics.MaximumAge))
            ForgetHighlight("精彩镜头已过时");

        (CommentaryCue Cue, string OriginalText)? topic = null;
        if (highlight is { } selected && !string.IsNullOrWhiteSpace(selected.Text))
        {
            topic = (selected.Cue, selected.Text);
            seen.Add(HighlightIdentity(selected.Cue));
            followUp = (selected.Cue, followUpSeconds ?? PluginConfiguration.DefaultHighlightFollowUpWindow, null);
            ForgetHighlight();
            if (whole)
                ReportWholeSkipped(frame.Clock, now, "优先准备当前精彩镜头");
        }
        else if (!whole)
            return false;
        else if (!match.CanQueueTactical(now))
        {
            ReportWholeSkipped(frame.Clock, now, "当前没有适用的播报时机");
            return false;
        }

        if (phase == "赛前") introductionRequested = true;
        writingContext = (phase, frame.HomeGoals, frame.AwayGoals, topic?.Cue.Clock ?? frame.Clock,
            match.TacticalHighlightRevision, statisticsRevision);
        writingTopic = topic?.Cue;
        writingStarted = now;
        writingDiagnostic = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", writingContext.Clock, now)
        { TacticalTopic = writingTopic };
        followUpDiagnostic = writingTopic == null ? null : writingDiagnostic;
        ReportDiagnostic?.Invoke(writingDiagnostic, now, "开始写词", phase);
        var request = writingRequest = new WritingRequest();
        writing = write(writingDiagnostic, topic, request.Stop.Token, () => Volatile.Read(ref request.Reason), () => request.FinishSentRequest);
        return true;
    }

    private void ReportWholeSkipped(int clock, double now, string reason) =>
        ReportDiagnostic?.Invoke(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", clock, now), now, "未播放", reason);

    internal void AdvanceWriting(MatchCommentary match, MatchSnapshot frame, double now, int statisticsRevision,
        Func<CommentaryCue, LiveSpeechAudio> prepare, Action<Exception> reportError,
        int? maxCharacters = null)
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
        var diagnostic = writingDiagnostic;
        diagnostic.DiagnosticText = line?.Text;
        var detail = FormattableString.Invariant($"{WritingResult()}，耗时 {now - writingStarted:F3} 秒");
        ReportDiagnostic?.Invoke(diagnostic, now, line == null ? "未播放" : "写词返回", detail);
        CancelWriting();
        if (line == null)
        {
            CancelFollowUp();
            return;
        }
        if (DoubaoSpeechClient.EstimateBillableCharacters(line.Text) > (maxCharacters ?? PluginConfiguration.DefaultTacticalAnalysisMaxCharacters))
        {
            ReportDiagnostic?.Invoke(diagnostic, now, "未播放", "正文超过当前配置上限");
            CancelFollowUp();
            reportError(new InvalidDataException("智能解说正文超过当前配置上限，跳过配音。"));
            return;
        }

        var cue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", writingContext.Clock, now)
        {
            DiagnosticId = diagnostic.DiagnosticId,
            DiagnosticMatch = diagnostic.DiagnosticMatch,
            LiveLine = line,
            TacticalContext = writingContext,
            TacticalTopic = topic,
        };
        var applicable = match.TacticalContentApplies(cue, frame, statisticsRevision) && !match.TacticalLineObsolete(cue, now);
        if (applicable)
            Speech = prepare(cue);
        if (Speech == null)
        {
            ReportDiagnostic?.Invoke(cue, now, "未播放", applicable ? "台词不可配音" : "比赛资料已过时");
            CancelFollowUp();
        }
    }

    private string WritingResult() => writing switch
    {
        { IsCanceled: true } => "写词已取消",
        { IsFaulted: true } task => $"写词失败（{task.Exception.GetBaseException().GetType().Name}）",
        { IsCompletedSuccessfully: true } task => task.Result == null ? "写词留白" : "已取得台词",
        _ => "写词仍未完成",
    };

    internal void CancelWriting(string reason = null, bool finishSentRequest = false)
    {
        if (reason != null && writingDiagnostic != null)
        {
            if (writing is { IsCompletedSuccessfully: true })
                writingDiagnostic.DiagnosticText = writing.Result?.Text;
            ReportDiagnostic?.Invoke(writingDiagnostic, null, "未播放", $"{reason}，{WritingResult()}");
        }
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
        writingDiagnostic = null;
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
        if (!Enabled || dispatched.Contains(key) || !budget.TryReserve(characters))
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
            ? LiveSpeechTransition.Inspect(waiting, permitted,
                keepTiming && !playing && !snapshot.FastForwarding && snapshot.Mode != MatchMode.Replay)
            : null;
        if (followUp is { } active)
        {
            if (!keepTiming || !match.FollowUpApplies(active.Original, snapshot))
                CancelFollowUp("没有适用的播放时机");
            else if (readiness == LiveSpeechReadiness.Unavailable)
                CancelFollowUp("配音失败或未返回可播声音");
            else if (readiness == LiveSpeechReadiness.Repeated)
                CancelFollowUp("相邻同句已拦截");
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
