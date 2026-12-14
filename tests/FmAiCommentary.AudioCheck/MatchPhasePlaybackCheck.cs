using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FmAiCommentary;

internal static class MatchPhasePlaybackCheck
{
    internal static CommentaryCue Introduction(MatchCommentary match) => new(CommentaryScene.TacticalAnalysis, "tactics", 0, 0)
    {
        TacticalContext = ("赛前", 0, 0, 0, match.TacticalHighlightRevision, 0),
        LiveLine = new LiveLine("intro", "欢迎收看", "", default, new SpokenLine("欢迎收看"), false),
    };

    internal static void Run()
    {
        var failures = new List<string>();
        void Check(bool passed, string message)
        {
            if (!passed)
                failures.Add(message);
        }

        var early = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()) { PreparingLineup = true };
        var show = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), lineupVisible: true);
        var waitingOnly = new MatchCommentary();
        var stages = new OpeningStages();
        Check(stages.Enter(7, OpeningStage.WaitingForKickoff) && !stages.Enter(7, OpeningStage.Lineup) &&
            stages.For(8) == OpeningStage.Unknown, "Ignore late stages and isolate fixtures.");
        var waitingFrame = MatchReplayFrame.From(new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>())
            { Stage = stages.For(7), PreparingLineup = true }, true).ToSnapshot();
        var pendingIntro = Introduction(waitingOnly);
        Check(waitingOnly.Observe(waitingFrame, 1, false, _ => true, pendingIntro).Next == pendingIntro,
            "The waiting-for-kickoff stage alone must open the introduction without a screen marker.");
        stages.Enter(7, OpeningStage.Live);
        var closed = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>())
            { Stage = stages.For(7), PreparingLineup = true };
        Check(!stages.Enter(7, OpeningStage.WaitingForKickoff) && !closed.BeforeOpening &&
            !waitingOnly.CanPrepareIntroduction(closed) && !waitingOnly.TacticalContentApplies(pendingIntro, closed, 0),
            "Live playback at clock zero must permanently retire an unspoken introduction.");
        stages.Reset();
        Check(stages.Enter(7, OpeningStage.Lineup) && !stages.Enter(7, OpeningStage.Lineup) &&
            stages.Enter(7, OpeningStage.WaitingForKickoff), "A new load can show both teams and then wait.");
        stages.Enter(7, OpeningStage.Live, new IntPtr(1));
        Check(stages.For(7, new IntPtr(2)) == OpeningStage.Unknown &&
            stages.Enter(7, OpeningStage.Lineup, new IntPtr(2)), "An old controller cannot close or permit the reloaded fixture.");
        stages.Disable();
        Check(!OpeningStages.AllowsSpeech(stages.For(7)) && !stages.Enter(8, OpeningStage.Lineup),
            "A broken stage callback must also revoke existing approval.");
        var lateMatch = new MatchCommentary();
        lateMatch.Observe(early, 0, false, _ => true);
        var latePreparation = new TacticalPreparation();
        latePreparation.SetEnabled(false, lateMatch, _ => throw new Exception("No voice to stop."));
        Check(!latePreparation.TryStartWriting(lateMatch, early, 0, 0, (_, _) => throw new Exception("Intro while off")),
            "A disabled switch also covers prematch writing.");
        latePreparation.SetEnabled(true, lateMatch, _ => throw new Exception());
        var lateRoster = new[] { new MatchPlayer(42, "Home", "林海") };
        var empty = new SquadSnapshot(new GameFixture("2026-11-27", 1775, 1708, 67), Array.Empty<SeasonLine>());
        Check(new TacticalCommentary().BackgroundAtOpening(null, null, early, null, "赛前", lateRoster, null) == null &&
            empty.Select(lateRoster, null).Length == 0, "Disabled background uses no external library.");
        Check(latePreparation.TryStartWriting(lateMatch, early, 0, 0, (_, _) => System.Threading.Tasks.Task.FromResult<LiveLine>(null)),
            "Do not wait for statistics.");
        latePreparation.AdvanceWriting(lateMatch, early, 1, 0, _ => throw new Exception(), e => throw e);
        latePreparation.SetEnabled(false, lateMatch, _ => throw new Exception());
        latePreparation.SetEnabled(true, lateMatch, _ => throw new Exception());
        var received = empty with { Players = new[] { new SeasonLine(42, 1775, 14, 10, 6, 5, null) } };
        Check(received.Select(lateRoster, null).Length == 1 &&
            !latePreparation.TryStartWriting(lateMatch, early, 2, 1, (_, _) => throw new Exception("Duplicate writing")),
            "Late statistics must not trigger another introduction.");
        var probe = new MatchCommentary();
        var request = new TacticalPreparation();
        probe.Observe(early, 0, false, _ => true);
        var draft = Introduction(probe);
        Check(request.TryStartWriting(probe, early, 0, 0, (_, _, _, _) => System.Threading.Tasks.Task.FromResult(draft.LiveLine)),
            "Confirmed team sheet should start writing before lineup.");
        Check(probe.Observe(early, 1, false, _ => true, draft).Next == null &&
            probe.Observe(show, 1.5, true, _ => true).Next == null &&
            probe.Observe(waitingFrame, 2, false, _ => true, draft).Next == draft, "Wait for lineup before speaking.");
        probe.MarkPlaybackStarted(draft, 2);
        Check(!probe.TacticalIntervalElapsed(3) && probe.Observe(show, 4, false, _ => true, draft).Next == null,
            "Prematch speech must consume the smart interval and cannot repeat.");
        request.AdvanceWriting(probe, Frame(4, MatchMode.Highlights), 5, 0,
            _ => throw new Exception("Late intro reached speech"), error => throw error);
        Check(!request.IsWriting, "Kickoff must retire pending introduction.");

        var kickoff = Frame(2, MatchMode.Highlights, new MatchSignal(1, 2, "EventKickOff"));
        var fast = Frame(3, MatchMode.Idle);
        var match = new MatchCommentary();
        var preparation = new TacticalPreparation();
        CommentaryDecision Step(MatchSnapshot frame, double now, bool playing = false) =>
            preparation.Observe(match, frame, now, playing, _ => true, _ => true, keepTiming: !frame.FastForwarding, allowTactics: true, out _);
        void StartIntroduction()
        {
            match.Reset();
            var lineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), lineupVisible: true);
            match.MarkPlaybackStarted(match.Observe(lineup, 0, false, _ => true, Introduction(match)).Next, 0);
        }

        StartIntroduction();
        Check(Step(kickoff, 0.45, true).Next == null && Step(fast, 0.7, true).Next == null,
            "Kickoff must wait for the spoken introduction.");
        var afterIntro = Step(fast, 1.4).Next;
        Check(afterIntro?.Scene == CommentaryScene.Kickoff, "Kickoff must start after the introduction during fast-forward.");
        if (afterIntro != null)
            match.MarkPlaybackStarted(afterIntro, 1.4);
        Check(Step(kickoff, 3, true).Next == null && Step(fast, 8).Next == null,
            "A repeated kickoff must not open again.");

        foreach (var (wait, expected) in new[] { (0.99, (CommentaryScene?)CommentaryScene.Kickoff), (1.0, CommentaryScene.Kickoff), (1.01, null) })
        {
            StartIntroduction();
            var waiting = Step(kickoff, 0.5, true);
            Check(waiting.Next == null && !waiting.StopCurrent && !waiting.FadeCurrent &&
                Step(fast, 0.5 + wait).Next?.Scene == expected,
                "A spoken introduction may finish, and kickoff can follow only within its one-second lifetime.");
        }

        match.Reset();
        Step(kickoff, 0.45, true);
        Check(Step(fast, 1.46).Next?.Scene != CommentaryScene.Kickoff,
            "Without a spoken introduction, the opening must also expire after one second.");

        StartIntroduction();
        Step(Frame(3, MatchMode.Highlights), 1, true);
        Step(kickoff, 1.8, true);
        Check(Step(fast, 2.01).Next == null, "A later signal must not extend the clock-based opening.");
        StartIntroduction();
        Step(Frame(5, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 0.45, true);
        Check(Step(Frame(1000, MatchMode.Idle), 1.4).Next?.Scene == CommentaryScene.Kickoff,
            "A match starting directly in fast-forward can retain a fresh opening until the introduction finishes.");

        StartIntroduction();
        Check(Step(Frame(65, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 5).Next?.Scene == CommentaryScene.Kickoff,
            "A first fast-forward read after the introduction must still use the confirmed start event.");

        StartIntroduction();
        Step(kickoff, 0.45, true);
        var started = Step(Frame(3, MatchMode.Highlights), 1.4).Next;
        match.MarkPlaybackStarted(started, 1.4);
        var cut = Step(fast, 2.25, true);
        Check(cut.Next == null && !cut.FadeCurrent && !cut.StopCurrent,
            "Ordinary fast-forward must let an already spoken kickoff finish.");
        Check(!MatchCommentary.IsPlaybackClockJump(400, 1300, automaticAdvance: true) &&
            MatchCommentary.IsPlaybackClockJump(1300, 400, automaticAdvance: true) &&
            MatchCommentary.IsPlaybackClockJump(400, 650, automaticAdvance: false) &&
            !MatchCommentary.IsPlaybackClockJump(400, 649, automaticAdvance: false),
            "A forward advance during automatic fast-forward must differ from a rewind or a jump at normal speed.");
        foreach (var scene in new[] { CommentaryScene.ThrowInAwarded, CommentaryScene.PassingSequence,
            CommentaryScene.Woodwork, CommentaryScene.TacticalAnalysis, CommentaryScene.Kickoff,
            CommentaryScene.FullTimeLevel })
        {
            match.Reset();
            Step(new MatchSnapshot(400, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>())
                { Identity = (41, 2027, 10) }, 10);
            match.MarkPlaybackStarted(new CommentaryCue(scene, "test", 400, 10), 10);
            var duringFast = Step(new MatchSnapshot(1300, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>())
                { Identity = (41, 2027, 10), FastForwarding = true }, 11, playing: true);
            Check(duringFast.Next == null && !duringFast.FadeCurrent && !duringFast.StopCurrent,
                $"Automatic fast-forward cut an already spoken {scene}.");
        }

        match.Reset();
        Step(Frame(400, MatchMode.Highlights), 10);
        match.MarkPlaybackStarted(new CommentaryCue(CommentaryScene.ThrowInAwarded, "test", 400, 10), 10);
        Step(Frame(1300, MatchMode.Idle), 11, true);
        Check(Step(Frame(400, MatchMode.Replay), 12, true).FadeCurrent,
            "Entering an actual replay still ends the live fixed recording.");

        match.Reset();
        Step(Frame(400, MatchMode.Highlights), 10);
        match.MarkPlaybackStarted(new CommentaryCue(CommentaryScene.TacticalAnalysis, "test", 400, 10), 10);
        var redDuringFast = new MatchSnapshot(410, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(12, 410, "EventSecondYellowCardForAbusingOfficial") }) { FastForwarding = true };
        var redDecision = Step(redDuringFast, 11, playing: true);
        Check(redDecision.Next == null && !redDecision.FadeCurrent && !redDecision.StopCurrent,
            "A red card must not stop a sentence while fast-forward prevents the next one opening.");

        StartIntroduction();
        Step(kickoff, 0.45, true);
        match.MarkPlaybackStarted(Step(Frame(3, MatchMode.Highlights), 1.4).Next, 1.4);
        var earlyGoal = new MatchSnapshot(15, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 15, "EventGoalScored", team: "Home") });
        var goal = Step(earlyGoal, 2.5, true).Next ?? Step(earlyGoal, 2.6, true).Next;
        Check(goal?.Scene == CommentaryScene.Goal,
            "A confirmed new goal must still be able to take over the spoken kickoff.");

        match.Reset();
        Check(Step(Frame(1000, MatchMode.Idle, new MatchSignal(0, 5, "EventStartMatch")), 1).Next == null,
            "An old start signal must not announce kickoff on a late first read.");

        match.Reset();
        Step(Frame(11280, MatchMode.Idle), 20);
        Check(Step(new MatchSnapshot(11282, 2, 0, MatchMode.Highlights,
            new[] { new MatchSignal(925, 11282, "EventEntertainingHalf") }), 21).Next == null,
            "A half-time observation must stay silent.");
        var comfortableRestart = new MatchSnapshot(11368, 2, 0, MatchMode.Highlights,
            new[] { new MatchSignal(926, 11368, "EventKickOff") });
        Check(Step(comfortableRestart, 22).Next?.Scene == CommentaryScene.SecondHalfRestartComfortableLead,
            "The entertaining half report must identify the 2-0 second-half restart.");
        Check(Step(new MatchSnapshot(11369, 2, 0, MatchMode.Highlights,
            new[] { new MatchSignal(927, 11369, "EventKickOff") }), 23).Next == null,
            "The second-half restart must only play once.");

        match.Reset();
        Step(Frame(11282, MatchMode.Highlights, new MatchSignal(1, 11282, "EventEntertainingHalf")), 20);
        match.ObserveAfterGoalDetails(new MatchSnapshot(11330, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 11330, "EventGoalScored") }), 21, false, _ => true);
        Check(Step(new MatchSnapshot(11368, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 11368, "EventKickOff") }), 22).Next?.Scene == CommentaryScene.RestartOneNil,
            "A goal after the observation must keep its normal restart.");
        match.Reset();
        Step(Frame(11200, MatchMode.Highlights, new MatchSignal(1, 11200, "EventEntertainingHalf")), 20);
        Check(Step(new MatchSnapshot(11280, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 11280, "EventKickOff") }), 21).Next?.Scene == CommentaryScene.RestartOneNil,
            "An observation before half-time cannot mark the interval.");

        var control = new MatchSignal(928, 11522, "EventTeamHadBetterOfHalfWinning");
        var nextHalf = new MatchSignal(929, 11608, "EventKickOff");
        match.Reset();
        Step(Frame(11542, MatchMode.Idle), 20);
        Check(Step(new MatchSnapshot(11603, 0, 1, MatchMode.Highlights, new[] { control }), 21).Next == null,
            "A first-half control report arriving on the second-half view must not start a fixed summary.");
        Check(Step(new MatchSnapshot(11608, 0, 1, MatchMode.Highlights, new[] { nextHalf }), 21.814).Next?.Scene ==
            CommentaryScene.SecondHalfRestartOneGoal, "The unspoken control report must still identify the second-half kickoff.");

        Check(Step(new MatchSnapshot(11609, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(930, 11523, "EventHalfTimeWhistle") }), 22).Next == null,
            "The first formal interval confirmation arriving after the kickoff must stay silent.");

        var interval = Frame(11542, MatchMode.Idle, new MatchSignal(828, 11522, "EventDismalHalf"));
        var levelRestart = Frame(11608, MatchMode.Highlights, new MatchSignal(829, 11608, "EventKickOff"));
        match.Reset();
        var intervalLine = Step(interval, 30).Next;
        Check(intervalLine?.Scene == CommentaryScene.HalfTimeScoreless && intervalLine.Source == "EventDismalHalf",
            "The confirmed halftime report must start immediately during fast-forward when the player is free.");
        if (intervalLine != null)
            match.MarkPlaybackStarted(intervalLine, 30);
        var duringInterval = Step(Frame(11543, MatchMode.Idle), 31, playing: true);
        Check(duringInterval.Next == null && !duringInterval.FadeCurrent && !duringInterval.StopCurrent,
            "Fast-forward must let the confirmed halftime line finish.");
        Check(Step(levelRestart, 39).Next?.Scene == CommentaryScene.SecondHalfRestartLevel,
            "The later kickoff must use the usual second-half scene.");

        match.Reset();
        match.MarkPlaybackStarted(new CommentaryCue(CommentaryScene.TippedSave, "test", 11515, 29), 29);
        var occupied = Step(interval, 30, playing: true);
        Check(occupied.Next == null && !occupied.FadeCurrent && !occupied.StopCurrent,
            "A confirmed halftime report during fast-forward must leave a current recording alone.");
        var repeatedInterval = Frame(11543, MatchMode.Idle, new MatchSignal(830, 11523, "EventHalfTimeWhistle"));
        Check(Step(repeatedInterval, 30.5).Next == null,
            "A second report of the same interval must not revive a missed halftime opening.");
        Check(Step(levelRestart, 31).Next?.Scene == CommentaryScene.SecondHalfRestartLevel,
            "A missed halftime report must keep the kickoff and discard the stale summary.");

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

        MatchSnapshot FinalFrame(long id, bool finished, MatchMode mode, int clock = 23000, bool ceremony = false) =>
            new(clock, 3, 2, mode, ceremony ? new[] { new MatchSignal(1915, 22754, "EventWonCompetition") } :
                Array.Empty<MatchSignal>(), "Cup Final", trophyShowing: ceremony)
                { Identity = (id, 2027, 10), AtFullTime = finished };
        match.Reset();
        Step(FinalFrame(41, false, MatchMode.Highlights, 21000), 10);
        Check(Step(FinalFrame(41, false, MatchMode.Idle), 11).Next == null &&
            Step(FinalFrame(41, true, MatchMode.Replay), 12).Next == null &&
            Step(FinalFrame(42, true, MatchMode.Idle), 13).Next == null,
            "Neither an interval, replay nor a different fixture may finish this match.");
        foreach (var clock in new[] { 22504, 30010 })
        {
            var undecidedCup = new MatchSnapshot(clock, 2, 2, MatchMode.Idle, Array.Empty<MatchSignal>(), "Cup Final")
                { Identity = (41, 2027, 10), AtFullTime = true };
            Check(Step(undecidedCup, 13.5).Next == null, "A tied cup final awaiting extra time or penalties must not close.");
        }
        var ceremony = FinalFrame(41, true, MatchMode.Idle, ceremony: true);
        var score = Step(ceremony, 14).Next;
        Check(score?.Scene == CommentaryScene.FullTimeHomeOneGoalWin, "A confirmed full-time state without a whistle must announce the score before the ceremony.");
        if (score?.Scene == CommentaryScene.FullTimeHomeOneGoalWin)
        {
            match.MarkPlaybackStarted(score, 14);
            Check(Step(ceremony, 15, true).Next == null, "The ceremony must wait for the result.");
            var farewell = Step(ceremony, 18).Next;
            Check(farewell?.Scene == CommentaryScene.FullTimeCupSignoff, "The result must be followed by the farewell.");
            if (farewell != null) match.MarkPlaybackStarted(farewell, 18);
            Check(Step(ceremony, 19, true).Next == null, "The ceremony must wait for the farewell.");
            Check(Step(ceremony, 24).Next?.Scene == CommentaryScene.TrophyLift, "The queued ceremony must still be available after the farewell.");
            Check(!MatchCommentary.IsFullTime(Step(ceremony, 26).Next?.Scene), "Repeated full-time state must not repeat the result or farewell.");
        }

        foreach (var showTrophy in new[] { false, true })
        {
            match.Reset();
            var combined = new MatchSnapshot(23000, 4, 0, MatchMode.Idle, new[] {
                new MatchSignal(1900, 22999, "EventFinalWhistle"), new MatchSignal(1901, 23000, "EventWonCompetition") }
                    .Where(s => MatchSignal.ShouldRead(MatchMode.Idle, s.Code, s.Clock, false)).ToArray(),
                "Cup Final", trophyShowing: showTrophy) { FastForwarding = true };
            Check(combined.Signals.Count == 2, "The normal event filter must admit both the whistle and winner during fast-forward.");
            var realWhistle = Step(combined, 40).Next;
            Check(realWhistle?.Scene == CommentaryScene.FullTimeHomeComfortableWin && realWhistle.Source == "EventFinalWhistle",
                "A real final whistle must be heard during fast-forward even when the trophy event or ceremony arrives together.");
            if (realWhistle?.Scene == CommentaryScene.FullTimeHomeComfortableWin)
            {
                match.MarkPlaybackStarted(realWhistle, 40);
                Check(Step(combined, 46).Next?.Scene == CommentaryScene.FullTimeCupSignoff, "The native whistle also needs the separate farewell.");
            }
        }

        match.Reset();
        Step(FinalFrame(41, false, MatchMode.Highlights, 22550), 46);
        Check(match.ClosingAfterViewChange(true, 41, 41) == null &&
            match.ClosingAfterViewChange(true, 41, 42, (23100, 4, 2)) == null &&
            match.ClosingAfterViewChange(false, 41, 41, (23100, 4, 2)) == null,
            "Without a current final score or matching live fixture the missing frame must remain silent.");
        var screenOnly = match.ClosingAfterViewChange(true, 41, 41, (23100, 4, 2), trophyShowing: true);
        var screenResult = screenOnly == null ? null : Step(screenOnly, 47).Next;
        Check(screenResult?.Scene == CommentaryScene.FullTimeHomeComfortableWin,
            "The same fixture's confirmed final scoreboard must start closing without a final frame or earlier whistle.");
        if (screenResult != null)
        {
            match.MarkPlaybackStarted(screenResult, 47);
            var follow = match.ClosingAfterViewChange(true, 41, 41);
            var bye = follow == null ? null : Step(follow, 52).Next;
            Check(bye?.Scene == CommentaryScene.FullTimeCupSignoff, "A screen-only final result must continue to its farewell.");
            if (bye != null) match.MarkPlaybackStarted(bye, 52);
            var award = match.ClosingAfterViewChange(true, 41, 41, (23100, 4, 2), trophyShowing: true);
            Check(award != null && Step(award, 61).Next?.Scene == CommentaryScene.TrophyLift,
                "A continuously verified ceremony must remain available after the result and farewell even without another match frame.");
        }

        match.Reset();
        var secondLeg = new MatchSnapshot(22550, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), "Cup Knockout", aggregate: (2, 2))
            { Identity = (41, 2027, 10) };
        Step(secondLeg, 50);
        Check(match.ClosingAfterViewChange(true, 41, 41, (23100, 2, 0), (2, 2)) == null,
            "An unchanged aggregate score cannot confirm a newly scored goal.");
        var finalLeg = match.ClosingAfterViewChange(true, 41, 41, (23100, 2, 0), (3, 2));
        Check(finalLeg?.Aggregate == (3, 2) && Step(finalLeg, 51).Next?.Scene == CommentaryScene.AggregateFullTime,
            "The fresh aggregate scoreboard after a final goal must close the second leg.");
        match.Reset();
        var cached = new AggregateReading((1, 0), (2, 2));
        Step(secondLeg, 51);
        var finalGoal = new MatchSnapshot(23090, 2, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), "Cup Knockout",
            aggregate: cached.For((2, 0))) { Identity = (41, 2027, 10) };
        Step(finalGoal, 52);
        var updated = match.ClosingAfterViewChange(true, 41, 41, (23100, 2, 0), (3, 2));
        Check(cached.For((1, 0)) == (2, 2) && finalGoal.Aggregate == null && !cached.AgreesWith(new((2, 0), (2, 2))) &&
            cached.AgreesWith(new((2, 0), (3, 2))) && updated?.Aggregate == (3, 2) && Step(updated, 53).Next?.Scene == CommentaryScene.AggregateFullTime,
            "A cached 2-2 aggregate from a 1-0 frame blocked the official 3-2 result after the final 2-0 goal.");
        match.Reset();
        foreach (var tied in new[] { false, true })
        {
            match.Reset();
            var earlier = new MatchSnapshot(22550, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), "Cup Knockout",
                aggregate: (2, tied ? 3 : 2)) { Identity = (41, 2027, 10) };
            Step(earlier, 55);
            var code = tied ? "EventEndOfNinetyMinutes" : "EventFinalWhistle";
            var waiting = new MatchSnapshot(23090, 2, 0, tied ? MatchMode.Idle : MatchMode.Highlights,
                new[] { new MatchSignal(2100, 23090, code) }, "Cup Knockout")
                { Identity = (41, 2027, 10), AggregatePending = true, AtFullTime = true };
            var tooEarly = Step(waiting, 56).Next;
            Check(!MatchCommentary.IsFullTime(tooEarly?.Scene) && !match.HasFinished,
                "A whistle while the second-leg total is pending must not announce the single-leg score.");
            var stillPending = new MatchSnapshot(23091, 2, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "Cup Knockout")
                { Identity = (41, 2027, 10), AggregatePending = true, AtFullTime = true };
            Check(Step(stillPending, 56.5).Next == null && !match.HasFinished, "The only whistle must survive a second waiting poll.");
            if (tied)
            {
                var goalLine = new MatchSnapshot(23100, 2, 0, MatchMode.Idle,
                    new[] { new MatchSignal(2110, 23100, "EventHawkeyeProvesItDidNotCrossLine") }, "Cup Knockout",
                    aggregate: (3, 3)) { Identity = (41, 2027, 10) };
                Check(Step(goalLine, 56.8).Next?.Scene == CommentaryScene.DisallowedGoal,
                    "The goal-line verdict must take the first confirmed-aggregate poll.");
            }
            var confirmed = tied
                ? new MatchSnapshot(23100, 2, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "Cup Knockout",
                    aggregate: (3, 3)) { Identity = (41, 2027, 10) }
                : match.ClosingAfterViewChange(true, 41, 41, (23100, 2, 0), (3, 2));
            var next = confirmed == null ? null : Step(confirmed, 57).Next;
            Check(next?.Source == code && next.Scene == (tied ? CommentaryScene.ExtraTimeStart : CommentaryScene.AggregateFullTime),
                tied ? "After the goal-line verdict the next empty poll lost the only end-of-ninety-minutes signal." :
                    "The only native whistle must reach the official 3-2 result after the final frame disappears.");
        }
        match.Reset();
        Step(FinalFrame(41, false, MatchMode.Highlights, 29000), 52);
        var oldWhistle = new MatchSignal(1900, 22600, "EventFinalWhistle");
        var oldReplay = new MatchSnapshot(22600, 3, 2, MatchMode.Replay, new[] { oldWhistle }, "Cup Final")
            { Identity = (41, 2027, 10) };
        Check(Step(oldReplay, 53).Next == null && !match.HasFinished,
            "Revisiting an earlier whistle in a replay must not close the current live match.");
        var actualFinish = new MatchSnapshot(30200, 4, 2, MatchMode.Idle, new[] { new MatchSignal(2060, 30200, "EventFinalWhistle") },
            "Cup Final") { Identity = (41, 2027, 10) };
        Check(Step(actualFinish, 54).Next?.Scene == CommentaryScene.FullTimeHomeComfortableWin,
            "The current final whistle must still be available after leaving an old replay.");
        match.Reset();
        var replayWinner = new MatchSignal(1901, 23000, "EventWonCompetition");
        var replay = new MatchSnapshot(23000, 4, 0, MatchMode.Replay, new[] { replayWinner }
            .Where(s => MatchSignal.ShouldRead(MatchMode.Replay, s.Code, s.Clock, false)).ToArray(), "Cup Final", trophyShowing: true);
        Check(Step(replay, 48).Next == null, "The winner and trophy visual in a replay must not start a live ceremony.");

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
