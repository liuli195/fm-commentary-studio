using System;
using System.Collections.Generic;
using System.IO;
using FmAiCommentary;

internal static class MatchPhasePlaybackCheck
{
    internal static void Run()
    {
        var failures = new List<string>();
        void Check(bool passed, string message)
        {
            if (!passed)
                failures.Add(message);
        }

        var kickoff = Frame(2, MatchMode.Highlights, new MatchSignal(1, 2, "EventKickOff"));
        var fast = Frame(3, MatchMode.Idle);
        var match = new MatchCommentary();
        var preparation = new TacticalPreparation();
        CommentaryDecision Step(MatchSnapshot frame, double now, bool playing = false) =>
            preparation.Observe(match, frame, now, playing, _ => true, null,
                highlightReady: false, keepTiming: !frame.FastForwarding, allowTactics: true, out _);
        void StartIntroduction()
        {
            match.Reset();
            var lineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), lineupVisible: true);
            match.MarkPlaybackStarted(Step(lineup, 0).Next, 0);
        }

        StartIntroduction();
        Check(Step(kickoff, 0.45, true).Next == null && Step(fast, 0.7, true).Next == null,
            "Kickoff must wait for the spoken introduction.");
        var afterIntro = Step(fast, 2).Next;
        Check(afterIntro?.Scene == CommentaryScene.Kickoff, "Kickoff must start after the introduction during fast-forward.");
        if (afterIntro != null)
            match.MarkPlaybackStarted(afterIntro, 2);
        Check(Step(kickoff, 3, true).Next == null && Step(fast, 8).Next == null,
            "A repeated kickoff must not open again.");

        StartIntroduction();
        Step(Frame(5, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 0.45, true);
        Check(Step(Frame(1000, MatchMode.Idle), 5).Next?.Scene == CommentaryScene.Kickoff,
            "A match starting directly in fast-forward must retain the opening until the introduction finishes.");

        StartIntroduction();
        Check(Step(Frame(65, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 5).Next?.Scene == CommentaryScene.Kickoff,
            "A first fast-forward read after the introduction must still use the confirmed start event.");

        StartIntroduction();
        Step(kickoff, 0.45, true);
        var started = Step(Frame(3, MatchMode.Highlights), 2).Next;
        match.MarkPlaybackStarted(started, 2);
        var cut = Step(fast, 2.25, true);
        Check(cut.Next == null && !cut.FadeCurrent && !cut.StopCurrent,
            "Ordinary fast-forward must let an already spoken kickoff finish.");
        var earlyGoal = new MatchSnapshot(15, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 15, "EventGoalScored", team: "Home") });
        var goal = Step(earlyGoal, 2.5, true).Next ?? Step(earlyGoal, 2.6, true).Next;
        Check(goal?.Scene == CommentaryScene.Goal,
            "A confirmed new goal must still be able to take over the spoken kickoff.");

        match.Reset();
        Check(Step(Frame(1000, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 1).Next == null,
            "An old start signal must not announce kickoff on a late first read.");

        match.Reset();
        var closing = Frame(23147, MatchMode.Idle, new MatchSignal(1854, 23147, "EventFullTimePlayerDominating"));
        var result = Step(closing, 1).Next;
        Check(result?.Scene == CommentaryScene.FullTimeLevel, "The confirmed final result must start during fast-forward.");
        if (result != null)
        {
            match.MarkPlaybackStarted(result, 1);
            Check(Step(closing, 2, true).Next == null, "The signoff must wait for the spoken result.");
            Check(match.ClosingAfterViewChange(false, 41, 0) == null &&
                  match.ClosingAfterViewChange(true, 41, 42) == null,
                "A queued signoff must not carry across exit or into a new fixture.");
            var closingWithoutView = match.ClosingAfterViewChange(true, 41, 0);
            var signoff = closingWithoutView == null ? null : Step(closingWithoutView, 5).Next;
            Check(signoff?.Scene == CommentaryScene.FullTimeSignoff,
                "The signoff must follow the result when the old match view disappears.");
            if (signoff != null)
                match.MarkPlaybackStarted(signoff, 5);
            Check(Step(closing, 6).Next == null, "Duplicate final reports must not repeat the closing.");
        }

        match.Reset();
        var extraTime = new MatchSnapshot(22504, 0, 0, MatchMode.Idle,
            new[] { new MatchSignal(10, 22504, "EventEndOfNinetyMinutes") }, "Cup Final") { FastForwarding = true };
        Check(Step(extraTime, 8).Next == null, "A tied cup final awaiting extra time must not announce full time.");

        match.Reset();
        var ordinary = new MatchSnapshot(400, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 400, "EventGoalkeeperHeld") }) { FastForwarding = true };
        Check(Step(ordinary, 9).Next == null, "Ordinary highlight results must still wait during fast-forward.");

        if (failures.Count > 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, failures));
        Console.WriteLine("Match phase playback: checked first kickoff, ordinary fast-forward, and confirmed final results.");
    }

    private static MatchSnapshot Frame(int clock, MatchMode mode, params MatchSignal[] signals) =>
        new(clock, 0, 0, mode, signals) { FastForwarding = mode == MatchMode.Idle };
}
