using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal sealed record MatchContinuityFinding(string Kind, double Second, int From, int To, bool BreaksContinuity);

internal sealed class MatchLogContinuity
{
    internal const string LegacyRewind = "比赛直播时钟倒退，记录含重复时段";
    internal const string ShortBounce = "时钟短暂回摆";
    internal const string UncertainRewind = "直播回退待确认";
    internal const string RepeatedLivePlay = "直播回退重播";
    internal const string ReplayDidNotResume = "回放后未接回直播";

    private readonly record struct View(int Clock, MatchMode Mode, string RawMode, double? Speed, long? MatchId,
        int Home, int Away, MatchReplaySignal[] Signals, int? LastEvent, bool FastForwarding, double Second)
    {
        internal bool SameMatch(View other) => !MatchId.HasValue || !other.MatchId.HasValue || MatchId == other.MatchId;

        internal bool SamePlayback(View other) => SameMatch(other) && Mode == other.Mode &&
            RawMode != null && RawMode == other.RawMode && Speed is > 0 && Speed == other.Speed;

        internal bool SameScore(View other) => Home == other.Home && Away == other.Away;

        internal bool SameEvents(View other)
        {
            if (Signals.Length != other.Signals.Length)
                return false;
            for (var i = 0; i < Signals.Length; i++)
                if ((Signals[i].Index, Signals[i].Clock, Signals[i].Code) !=
                    (other.Signals[i].Index, other.Signals[i].Clock, other.Signals[i].Code))
                    return false;
            return true;
        }

        internal bool SamePosition(View other) => Clock == other.Clock && SamePlayback(other) &&
            SameScore(other) && SameEvents(other);

        internal bool ComparableEvents(View other) => Mode == MatchMode.Highlights && other.Mode == MatchMode.Highlights &&
            !FastForwarding && !other.FastForwarding;

        private bool FollowsScore(View anchor)
        {
            var homeLost = Math.Max(0L, (long)anchor.Home - Home);
            var awayLost = Math.Max(0L, (long)anchor.Away - Away);
            if (homeLost == 0 && awayLost == 0)
                return true;
            var frameClock = Clock;
            var reversals = Signals.Where(signal => signal.Clock >= anchor.Clock && signal.Clock <= frameClock &&
                (signal.Code is "EventGoalDisallowed" or "EventIllegalGoalScored" or "EventScoredIllegalPenalty" ||
                 MatchSignal.ReviewEvent(signal.Code) == VideoReviewEvent.OffsideConfirmed ||
                 MatchSignal.IsGoalLineNoGoal(signal.Code))).DistinctBy(signal => signal.Index).ToArray();
            var home = reversals.Count(signal => signal.Team == "Home");
            var away = reversals.Count(signal => signal.Team == "Away");
            return Math.Max(0, homeLost - home) + Math.Max(0, awayLost - away) <= reversals.Length - home - away;
        }

        internal bool Resumes(View anchor) => SameMatch(anchor) && Clock >= anchor.Clock && FollowsScore(anchor) &&
            !MatchCommentary.IsPlaybackClockJump(anchor.Clock, Clock, FastForwarding || anchor.FastForwarding) &&
            !(ComparableEvents(anchor) && LastEvent.HasValue && anchor.LastEvent.HasValue && LastEvent < anchor.LastEvent);
    }

    private readonly List<MatchContinuityFinding> findings = new();
    private readonly HashSet<int> liveEvents = new();
    private View? lastLive;
    private View? rewind;
    private View? replayReturn;
    private bool inReplay;

    internal IReadOnlyList<MatchContinuityFinding> Findings => findings;
    internal string IncompleteReason => findings.FirstOrDefault(item => item.BreaksContinuity)?.Kind;

    internal void Observe(MatchReplayObservation observation, double second)
    {
        var frame = observation?.Frame;
        if (frame == null || observation.NativeFrame == false || frame.LineupVisible)
            return;

        var signals = frame.Signals ?? Array.Empty<MatchReplaySignal>();
        int? last = null;
        foreach (var signal in signals)
            if (signal.Index >= 0)
                last = last.HasValue ? Math.Max(last.Value, signal.Index) : signal.Index;

        var view = new View(frame.Clock, frame.Mode, observation.RawMode, observation.Speed, frame.MatchId,
            frame.HomeGoals, frame.AwayGoals, signals, last, frame.FastForwarding, second);
        if (frame.Mode == MatchMode.Replay)
        {
            if (rewind is { } dip && lastLive is { } before)
                Add(UncertainRewind, before, dip);
            rewind = null;
            inReplay = true;
            return;
        }

        if (lastLive is { } anchor && (inReplay || replayReturn.HasValue))
        {
            inReplay = false;
            if (IsEarlierLiveEvent(anchor, view))
                Add(RepeatedLivePlay, anchor, view);
            else if (!view.Resumes(anchor))
            {
                if (replayReturn is not { } firstReturn)
                {
                    replayReturn = view;
                    return;
                }
                if (view.SamePosition(firstReturn))
                    return;
                Add(ReplayDidNotResume, anchor, firstReturn);
            }
            replayReturn = null;
        }
        else if (lastLive is { } previous)
        {
            if (rewind is { } dip)
            {
                if (view.SamePosition(dip))
                    return;
                var normal = (long)previous.Clock - dip.Clock == 1 && previous.SamePlayback(dip) &&
                    dip.SamePlayback(view) && previous.SameScore(dip) && previous.LastEvent.HasValue &&
                    previous.SameEvents(dip) && view.LastEvent.HasValue && view.Resumes(previous);

                var earlierEventRepeated = IsEarlierLiveEvent(previous, dip) && dip.SameMatch(view) &&
                    view.Clock > dip.Clock && view.Clock < previous.Clock && view.LastEvent >= dip.LastEvent;
                Add(normal ? ShortBounce : earlierEventRepeated ? RepeatedLivePlay : UncertainRewind, previous, dip);
                rewind = null;
            }
            else if (view.Clock < previous.Clock)
            {
                rewind = view;
                return;
            }
        }

        inReplay = false;
        lastLive = view;
        foreach (var signal in signals)
            if (signal.Index >= 0)
                liveEvents.Add(signal.Index);
    }

    internal void Finish()
    {
        if (lastLive is { } anchor)
        {
            if (rewind is { } dip)
                Add(UncertainRewind, anchor, dip);
            if (inReplay || replayReturn.HasValue)
                Add(ReplayDidNotResume, anchor, replayReturn ?? anchor);
        }
        rewind = replayReturn = null;
        inReplay = false;
    }

    private bool IsEarlierLiveEvent(View from, View to) => from.SameMatch(to) && from.ComparableEvents(to) && to.Clock < from.Clock &&
        to.LastEvent is int eventIndex && from.LastEvent is int previousIndex &&
        eventIndex < previousIndex && liveEvents.Contains(eventIndex);

    private void Add(string kind, View from, View to) =>
        findings.Add(new MatchContinuityFinding(kind, to.Second, from.Clock, to.Clock, kind != ShortBounce));
}
