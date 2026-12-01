using System;
using System.IO;
using FmAiCommentary;

internal static class EventRepeatCheck
{
    internal static void Run()
    {
        foreach (var live in new[] { false, true })
        {
            var goalDetail = new MatchCommentary();
            if (Step(goalDetail, live, 1, false, null, 1,
                    new MatchSignal(1, 400, "EventGoalScored", team: "Away")).Next != null ||
                Step(goalDetail, live, 1.012, false, null, 1,
                    new MatchSignal(2, 400, "EventCounterAttackGoal", team: "Away")).Next != null)
                throw new InvalidDataException("A split confirmed goal should use its explicit counterattack once.");
            var counterGoal = Tick(goalDetail, live, 1.05, 400, away: 1).Next;
            if (counterGoal?.Scene != CommentaryScene.CounterAttackGoal ||
                live && !LiveCommentaryLines.Choose(counterGoal.LiveLine, null).Text.Contains("反击") ||
                Tick(goalDetail, live, 1.15, 400, away: 1).Next != null)
                throw new InvalidDataException("One confirmed goal must retain the explicit detail through rendering.");
            var solo = new MatchCommentary();
            Step(solo, live, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
            if (Step(solo, live, 1.02, false, null, 1,
                    new MatchSignal(2, 400, "EventGreatSoloGoal", team: "Away"),
                    new MatchSignal(3, 400, "EventCounterAttackGoal", team: "Away")).Next?.Scene != CommentaryScene.SoloRunGoal)
                throw new InvalidDataException("A counterattack tag must not replace an explicit solo goal.");
            var counterFirst = new MatchCommentary();
            if (Step(counterFirst, live, 1, false, null, 1,
                    new MatchSignal(1, 400, "EventCounterAttackGoal", team: "Away")).Next != null ||
                Step(counterFirst, live, 1.02, false, null, 1,
                    new MatchSignal(2, 400, "EventGreatSoloGoal", team: "Away")).Next?.Scene != CommentaryScene.SoloRunGoal)
                throw new InvalidDataException("A more specific solo goal must be eligible when the counterattack arrives first.");
            var rapidReplay = new MatchCommentary();
            Step(rapidReplay, live, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
            var replayCue = rapidReplay.Observe(new MatchSnapshot(400, 0, 0, MatchMode.Replay,
                Array.Empty<MatchSignal>(), liveEnabled: live), 1.02, false, _ => true).Next;
            if (replayCue?.Scene != CommentaryScene.EarlyGoalReplay)
                throw new InvalidDataException("Moving straight into replay must preserve the already confirmed goal.");
            var rapidIdle = new MatchCommentary();
            Step(rapidIdle, live, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
            var sameScoreIdle = new MatchSnapshot(401, 0, 1, MatchMode.Idle, Array.Empty<MatchSignal>(), liveEnabled: live);
            var boundaryGoal = rapidIdle.Observe(sameScoreIdle, 1.02, false, _ => true).Next;
            if (boundaryGoal?.Scene != CommentaryScene.Goal || !rapidIdle.CanCarryBoundaryGoal(sameScoreIdle, boundaryGoal, 1.6) ||
                rapidIdle.CanCarryBoundaryGoal(sameScoreIdle, boundaryGoal, 7))
                throw new InvalidDataException("A confirmed goal must survive a nearby mode change but not its own playback deadline.");
            CheckDecisionsAndDefence(live);
            OneCall(live, "EventGoalkeeperHeld", "EventSoloGoalMissed");
            OneCall(live, "EventRunPastOpponentWithPace", "EventCreateSpaceWithSkillMove");
            OneCall(live, "EventPerfectSlideTackle", "EventGoodIntercept");
            OneCall(live, "EventGoodIntercept", "EventGoodIntercept");
            OneCall(live, "EventGoodIntercept", "EventClearBall");
            var unknownShot = new MatchCommentary();
            var held = Step(unknownShot, live, 1, false, null, 0,
                new MatchSignal(1, 400, "EventGoalkeeperHeld")).Next;
            unknownShot.MarkPlaybackStarted(held, 1);
            if (Step(unknownShot, live, 1.5, true, null, 0,
                    new MatchSignal(2, 405, "EventDefaultShot"),
                    new MatchSignal(3, 406, "EventShotHitsPost")).Next?.Scene != CommentaryScene.Woodwork)
                throw new InvalidDataException("A known new shot must supersede an earlier save with unknown origin.");

            var clearerResult = new MatchCommentary();
            if (Step(clearerResult, live, 1, false, null, 0,
                    new MatchSignal(1, 400, "EventDefaultShot"),
                    new MatchSignal(2, 401, "EventBlockShot"),
                    new MatchSignal(3, 403, "EventGoalkeeperTippedWide")).Next?.Scene != CommentaryScene.TippedSave)
                throw new InvalidDataException("Before requesting audio, keep the more complete result of the same shot.");
            var skippedMoves = new System.Collections.Generic.List<string>();
            var independentMoves = new MatchCommentary(reportSkip: (_, reason) => skippedMoves.Add(reason));
            var firstDefence = Step(independentMoves, live, 1, false, null, 0,
                new MatchSignal(1, 400, "EventPerfectSlideTackle", team: "Home"),
                new MatchSignal(2, 435, "EventHeadClear", team: "Home")).Next;
            if (firstDefence == null)
                throw new InvalidDataException("The first of two independent defensive moves must be playable.");
            independentMoves.MarkPlaybackStarted(firstDefence, 1);
            var secondDefence = Step(independentMoves, live, 1.4, false, null, 0,
                new MatchSignal(3, 436, "EventInCentralDefence")).Next;
            if (MatchCommentary.RoutinePlaybackGroup(firstDefence) == "重点"
                    ? secondDefence == null
                    : secondDefence != null || !skippedMoves.Contains("开播前：日常播报间隔未到（0.400 / 18 秒）"))
                throw new InvalidDataException("Independent routine plays are spaced, rather than merged as one event.");

            foreach (var firstShotIdentified in new[] { false, true })
            {
                var sameClock = new MatchCommentary();
                var firstResult = new MatchSignal(2, 400, "EventSoloGoalMissed");
                var firstMiss = Step(sameClock, live, 1, false, null, 0, firstShotIdentified
                    ? new[] { new MatchSignal(1, 400, "EventDefaultShot"), firstResult }
                    : new[] { firstResult }).Next;
                if (firstMiss?.Scene != CommentaryScene.BigMiss)
                    throw new InvalidDataException("The first missed chance must be playable.");
                sameClock.MarkPlaybackStarted(firstMiss, 1);
                if (Step(sameClock, live, 1.5, false, null, 0,
                        new MatchSignal(3, 400, "EventDefaultShot"),
                        new MatchSignal(4, 400, "EventSoloGoalMissed")).Next?.Scene != CommentaryScene.BigMiss)
                    throw new InvalidDataException("A new shot at the same clock must keep its own outcome.");
            }

            var match = new MatchCommentary();
            var save = Step(match, live, 1, false, null, 0,
                new(1, 400, "EventDefaultShot"), new(2, 401, "EventGreatSaveNotHeld")).Next;
            if (save?.Scene != CommentaryScene.GreatSave)
                throw new InvalidDataException("The first accurate shot result must be selected.");
            var reservation = live ? save : null;
            if (!live)
                match.MarkPlaybackStarted(save, 1);
            var post = new MatchSignal(3, 403, "EventShotHitsPost");
            if (Step(match, live, 1.49, true, reservation, 0, post).Next != null)
                throw new InvalidDataException("The same shot must not start a second clip or request.");
            if (live)
                match.MarkPlaybackStarted(save, 1.50);
            if (Step(match, live, 1.54, true, null, 0, new MatchSignal(4, 403, "EventShotHitsPost")).Next != null ||
                Step(match, live, 2.4, false, null, 0, post).Next != null)
                throw new InvalidDataException("A duplicate shot result must not cut the keeper call or play later.");

            var rebound = Step(match, live, 2.5, false, null, 0,
                new(5, 405, "EventDefaultShot"), new(6, 406, "EventShotHitsPost")).Next;
            if (rebound?.Scene != CommentaryScene.Woodwork)
                throw new InvalidDataException("A separate rebound shot must still get its own confirmed outcome.");

            Step(match, live, 2.6, true, live ? rebound : null, 1,
                new MatchSignal(7, 407, "EventGoalScored", team: "Away", nativeAnyGoal: true));
            var goal = Tick(match, live, 2.65, 407, true, live ? rebound : null, 1).Next;
            if (goal is null || (live && goal.LiveLine?.Scene != LiveScene.Goal))
                throw new InvalidDataException("A confirmed goal must still overtake the previous result.");
        }
        Console.WriteLine("Same-event replay: kept one shot result while waiting and after opening; let a new shot and confirmed goal through.");
    }

    private static void CheckDecisionsAndDefence(bool live)
    {
        var review = new MatchCommentary();
        var verdict = Step(review, live, 1, false, null, 0,
            new MatchSignal(1, 400, "EventVarResultRefIsNotGoalOffside")).Next;
        if (verdict?.Scene != CommentaryScene.VarGoalOverturnedOffside)
            throw new InvalidDataException("The first review verdict must be heard.");
        review.MarkPlaybackStarted(verdict, 1);
        if (Step(review, live, 1.7, true, null, 0, new MatchSignal(2, 404, "EventGoalDisallowed"),
                new MatchSignal(3, 404, "EventRestartOffside")).Next != null ||
            Tick(review, live, 2.8, 404).Next != null ||
            Step(review, live, 3, false, null, 0,
                new MatchSignal(4, 425, "EventAssistantRefRaisesFlagForOffside")).Next?.Scene != CommentaryScene.OffsideFlag)
            throw new InvalidDataException("Only the same offside verdict may be suppressed.");
        var reversedReview = new MatchCommentary();
        var firstVerdict = Step(reversedReview, live, 1, false, null, 0, new MatchSignal(1, 400, "EventGoalDisallowed")).Next;
        reversedReview.MarkPlaybackStarted(firstVerdict, 1);
        if (Step(reversedReview, live, 2, false, null, 0,
                new MatchSignal(2, 404, "EventVarResultRefIsNotGoalOffside")).Next != null)
            throw new InvalidDataException("A later video signal must not repeat a disallowance already spoken.");

        var foul = new MatchCommentary();
        var obstruction = Step(foul, live, 1, false, null, 0,
            new MatchSignal(1, 400, "EventFoulObstruct")).Next;
        if (obstruction?.Scene != CommentaryScene.ObstructionFoul)
            throw new InvalidDataException("An obstruction should be playable.");
        foul.MarkPlaybackStarted(obstruction, 1);
        if (Step(foul, live, 1.01, true, null, 0,
                new MatchSignal(2, 400, "EventRefereeCallsPlayerOver")).Next != null ||
            Step(foul, live, 1.05, true, null, 0,
                new MatchSignal(3, 402, "EventSentOff")).Next?.Scene != CommentaryScene.RefereeRedAfterWarning)
            throw new InvalidDataException("A referee preamble cannot cut the same foul; a red card can.");
        var batchedFoul = new MatchCommentary();
        if (Step(batchedFoul, live, 1, false, null, 0,
                new MatchSignal(1, 400, "EventRefereeCallsPlayerOver"),
                new MatchSignal(2, 400, "EventFoulObstruct"),
                new MatchSignal(3, 400, "EventRestartFreekick")).Next?.Scene != CommentaryScene.FoulFreeKickSequence ||
            Tick(batchedFoul, live, 2.5, 400).Next != null)
            throw new InvalidDataException("The same batch should keep a single foul and free-kick call without the referee preamble.");

        var added = new MatchCommentary();
        Step(added, live, 4, false, null, 0, new MatchSignal(1, 22490, "EventVarPreDecisionWasItOffside"));
        if (Step(added, live, 5, false, null, 0,
                new MatchSignal(2, 22500, "EventTimeAddedOn")).Next != null)
            throw new InvalidDataException("Stoppage time must wait while the decision is under review.");
        var confirmed = Step(added, live, 5.01, false, null, 0,
            new MatchSignal(3, 22500, "EventVarResultRefIsGoal")).Next;
        if (confirmed?.Scene != CommentaryScene.VarGoalConfirmed ||
            Tick(added, live, 6.5, 22500).Next?.Scene != CommentaryScene.AddedTimeLevel)
            throw new InvalidDataException("The verdict must precede still-timely stoppage time.");
        var expiredAdded = new MatchCommentary();
        Step(expiredAdded, live, 4, false, null, 0, new MatchSignal(1, 22490, "EventVarPreDecisionWasFoulInTheBox"));
        Step(expiredAdded, live, 5, false, null, 0, new MatchSignal(2, 22500, "EventTimeAddedOn"));
        if (Tick(expiredAdded, live, 8.1, 22500).Next != null ||
            Step(expiredAdded, live, 10, false, null, 0,
                new MatchSignal(3, 22510, "EventVarResultRefIsPenalty")).Next?.Scene != CommentaryScene.VarPenaltyConfirmed ||
            Tick(expiredAdded, live, 12, 22511).Next != null)
            throw new InvalidDataException("An unresolved penalty review must hold added time until it expires.");

        var cross = new MatchCommentary();
        var pass = Step(cross, live, 1, false, null, 0, new MatchSignal(1, 399, "EventPassShortLeft")).Next;
        if (pass == null)
            throw new InvalidDataException("Test build-up needs an active clip.");
        cross.MarkPlaybackStarted(pass, 1);
        if (Step(cross, live, 1.3, true, null, 0, new MatchSignal(2, 400, "EventCrossIt")).Next != null)
            throw new InvalidDataException("The cross should be pending in the test.");
        var defended = Step(cross, live, 1.4, false, null, 0, new MatchSignal(3, 404, "EventGoodIntercept")).Next;
        var leftoverCross = Tick(cross, live, 2.5, 404).Next;
        var nextCross = Step(cross, live, 19, false, null, 0, new MatchSignal(4, 415, "EventCrossIt")).Next;
        if ((live ? defended?.Scene is not (CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence) : defended != null) ||
            leftoverCross != null ||
            nextCross?.Scene != CommentaryScene.Cross)
            throw new InvalidDataException($"Only the resolved cross must leave the queue. Scenes: {defended?.Scene}, {leftoverCross?.Scene}, {nextCross?.Scene}.");

        var interceptions = new MatchCommentary();
        var first = Step(interceptions, live, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoodIntercept", playerText: "甲")).Next;
        interceptions.MarkPlaybackStarted(first, 1);
        if (Step(interceptions, live, 2, false, null, 0,
                new MatchSignal(2, 402, "EventGoodIntercept", playerText: "甲")).Next != null ||
            Step(interceptions, live, live ? 3 : 26, false, null, 0,
                new MatchSignal(3, 441, "EventGoodIntercept", playerText: "乙")).Next?.Scene is not
                    (CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence))
            throw new InvalidDataException("Only a demonstrably separate interception may bypass the cooldown.");

        var expiredInterception = new MatchCommentary();
        var recent = Step(expiredInterception, live, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoodIntercept", playerText: "甲")).Next;
        expiredInterception.MarkPlaybackStarted(recent, 1);
        var occupiedByGoal = new CommentaryCue(CommentaryScene.Goal, "confirmed", 412, 1.5);
        if (Step(expiredInterception, live, 2, true, occupiedByGoal, 0,
                new MatchSignal(2, 441, "EventGoodIntercept", playerText: "乙")).Next != null ||
            Tick(expiredInterception, live, 6.1, 441).Next != null)
            throw new InvalidDataException("A separate but expired interception must not be played.");

        if (live)
        {
            var sameWords = new[] { new LiveLineTemplate("generic", "这个球被截下来了。", "现场解说。", default) };
            var playback = new RecentCommentary();
            playback.MarkStarted(LiveCommentaryLines.Choose(recent.LiveLine, null, sameWords).Speech);
            var anotherInterception = new LiveLineFacts(LiveScene.Interception, "乙");
            if (LiveCommentaryLines.Choose(anotherInterception, null, sameWords,
                option => !playback.WouldRepeat(option.Speech, 1.8)) != null)
                throw new InvalidDataException("A separate interception cannot replay the same audible text back to back.");
        }
    }

    private static void OneCall(bool live, string first, string second)
    {
        var match = new MatchCommentary();
        var opening = Step(match, live, 1, false, null, 0,
            new MatchSignal(1, 400, first, team: "Home")).Next;
        if (opening == null)
            throw new InvalidDataException($"Expected the first event to be playable: {first}.");
        var reservation = live && opening.LiveLine != null ? opening : null;
        if (reservation == null)
            match.MarkPlaybackStarted(opening, 1);
        var duplicate = new MatchSignal(2, 402, second, team: "Home");
        if (Step(match, live, 1.30, true, reservation, 0, duplicate).Next != null)
            throw new InvalidDataException($"The second same-group event must not overtake: {first} / {second}.");
        if (reservation != null)
            match.MarkPlaybackStarted(opening, 1.35);
        if (Step(match, live, 1.39, true, null, 0, new MatchSignal(3, 402, second, team: "Home")).Next != null ||
            Step(match, live, 2, false, null, 0, duplicate).Next != null)
            throw new InvalidDataException($"Only one call may play for the same-group sequence: {first} / {second}.");
    }

    private static CommentaryDecision Step(MatchCommentary match, bool live, double now, bool playing,
        CommentaryCue reservation, int away, params MatchSignal[] signals) =>
        match.Observe(new MatchSnapshot(signals[^1].Clock, 0, away, MatchMode.Highlights, signals, liveEnabled: live),
            now, playing, _ => true, reservation);

    private static CommentaryDecision Tick(MatchCommentary match, bool live, double now, int clock,
        bool playing = false, CommentaryCue reservation = null, int away = 0) =>
        match.Observe(new MatchSnapshot(clock, 0, away, MatchMode.Highlights, Array.Empty<MatchSignal>(), liveEnabled: live),
            now, playing, _ => true, reservation);
}
