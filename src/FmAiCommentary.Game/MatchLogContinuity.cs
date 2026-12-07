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
        int Home, int Away, int? FirstEvent, int? LastEvent, bool FastForwarding, double Second)
    {
        internal bool SameMatch(View other) => !MatchId.HasValue || !other.MatchId.HasValue || MatchId == other.MatchId;

        internal bool SamePlayback(View other) => SameMatch(other) && Mode == other.Mode &&
            RawMode != null && RawMode == other.RawMode && Speed is > 0 && Speed == other.Speed;

        internal bool SameScore(View other) => Home == other.Home && Away == other.Away;

        internal bool SamePosition(View other) => Clock == other.Clock && SamePlayback(other) && SameScore(other) &&
            FirstEvent == other.FirstEvent && LastEvent == other.LastEvent;

        internal bool Resumes(View anchor) => SameMatch(anchor) && Clock >= anchor.Clock &&
            !MatchCommentary.IsPlaybackClockJump(anchor.Clock, Clock, FastForwarding || anchor.FastForwarding) &&
            !(LastEvent.HasValue && anchor.LastEvent.HasValue && LastEvent < anchor.LastEvent);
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

        int? first = null;
        int? last = null;
        foreach (var signal in frame.Signals ?? Array.Empty<MatchReplaySignal>())
            if (signal.Index >= 0)
            {
                first = first.HasValue ? Math.Min(first.Value, signal.Index) : signal.Index;
                last = last.HasValue ? Math.Max(last.Value, signal.Index) : signal.Index;
            }

        var view = new View(frame.Clock, frame.Mode, observation.RawMode, observation.Speed, frame.MatchId,
            frame.HomeGoals, frame.AwayGoals, first, last, frame.FastForwarding, second);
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
            if (!view.Resumes(anchor) && !replayReturn.HasValue)
            {
                replayReturn = view;
                return;
            }
            if (!view.Resumes(anchor))
                Add(ReplayDidNotResume, anchor, replayReturn.Value);
            replayReturn = null;
        }
        else if (lastLive is { } previous)
        {
            if (rewind is { } dip)
            {
                if (view.SamePosition(dip))
                    return;
                var normal = (long)previous.Clock - dip.Clock == 1 && previous.SamePlayback(dip) &&
                    dip.SamePlayback(view) && previous.SameScore(dip) && view.Home >= dip.Home && view.Away >= dip.Away &&
                    previous.FirstEvent.HasValue && previous.FirstEvent == dip.FirstEvent &&
                    previous.LastEvent == dip.LastEvent && view.LastEvent.HasValue && view.Resumes(previous);

                var earlierEventRepeated = previous.SameMatch(dip) && dip.SameMatch(view) &&
                    dip.LastEvent is int eventIndex && previous.LastEvent is int previousIndex &&
                    eventIndex < previousIndex && liveEvents.Contains(eventIndex) &&
                    view.Clock > dip.Clock && view.Clock < previous.Clock && view.LastEvent >= eventIndex;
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
        foreach (var signal in frame.Signals ?? Array.Empty<MatchReplaySignal>())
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

    private void Add(string kind, View from, View to) =>
        findings.Add(new MatchContinuityFinding(kind, to.Second, from.Clock, to.Clock, kind != ShortBounce));
}
