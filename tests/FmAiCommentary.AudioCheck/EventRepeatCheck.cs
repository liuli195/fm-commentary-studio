using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class EventRepeatCheck
{
    internal static void Run()
    {
        CheckLiveShotResults();
        var goalDetail = new MatchCommentary();
        if (Step(goalDetail, 1, false, null, 1,
                new MatchSignal(1, 400, "EventGoalScored", team: "Away")).Next != null ||
            Step(goalDetail, 1.012, false, null, 1,
                new MatchSignal(2, 400, "EventCounterAttackGoal", team: "Away")).Next != null)
            throw new InvalidDataException("A split confirmed goal should use its explicit counterattack once.");
        var counterGoal = Tick(goalDetail, 1.05, 400, away: 1).Next;
        if (counterGoal?.Scene != CommentaryScene.CounterAttackGoal ||
            Tick(goalDetail, 1.15, 400, away: 1).Next != null)
            throw new InvalidDataException("One confirmed goal must retain the explicit detail through rendering.");
        var solo = new MatchCommentary();
        Step(solo, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
        if (Step(solo, 1.02, false, null, 1,
                new MatchSignal(2, 400, "EventGreatSoloGoal", team: "Away"),
                new MatchSignal(3, 400, "EventCounterAttackGoal", team: "Away")).Next?.Scene != CommentaryScene.SoloRunGoal)
            throw new InvalidDataException("A counterattack tag must not replace an explicit solo goal.");
        var counterFirst = new MatchCommentary();
        if (Step(counterFirst, 1, false, null, 1,
                new MatchSignal(1, 400, "EventCounterAttackGoal", team: "Away")).Next != null ||
            Step(counterFirst, 1.02, false, null, 1,
                new MatchSignal(2, 400, "EventGreatSoloGoal", team: "Away")).Next?.Scene != CommentaryScene.SoloRunGoal)
            throw new InvalidDataException("A more specific solo goal must be eligible when the counterattack arrives first.");
        var rapidReplay = new MatchCommentary();
        Step(rapidReplay, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
        var replayCue = rapidReplay.Observe(new MatchSnapshot(400, 0, 0, MatchMode.Replay,
            Array.Empty<MatchSignal>()), 1.02, false, _ => true).Next;
        if (replayCue?.Scene != CommentaryScene.EarlyGoalReplay)
            throw new InvalidDataException("Moving straight into replay must preserve the already confirmed goal.");
        var repeatedReplay = new MatchCommentary();
        Step(repeatedReplay, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
        var firstReplayFrame = new MatchSnapshot(400, 0, 1, MatchMode.Replay, Array.Empty<MatchSignal>());
        var firstReplay = repeatedReplay.Observe(firstReplayFrame, 1.02, false, _ => true).Next;
        if (firstReplay == null)
            throw new InvalidDataException("A replay can report a result not already heard live.");
        repeatedReplay.MarkPlaybackStarted(firstReplay, 1.02);
        Tick(repeatedReplay, 2, 404, away: 1);
        var nextCamera = new MatchSnapshot(402, 0, 1, MatchMode.Replay, Array.Empty<MatchSignal>());
        if (repeatedReplay.Observe(nextCamera, 3, false, _ => true).Next != null)
            throw new InvalidDataException("Reopening the replay of the same goal must not replay the commentary.");

        var repeatedOffside = new MatchCommentary();
        Step(repeatedOffside, 1, false, null, 0, new MatchSignal(1, 1000, "EventAssistantRefRaisesFlagForOffside"));
        var offsideReplay = new MatchSnapshot(1000, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
        var firstOffsideReplay = repeatedOffside.Observe(offsideReplay, 2, false, _ => true).Next;
        if (firstOffsideReplay?.Scene != CommentaryScene.OffsideReplay)
            throw new InvalidDataException("An offside replay must still have a chance to play.");
        repeatedOffside.MarkPlaybackStarted(firstOffsideReplay, 2);
        Step(repeatedOffside, 3, false, null, 0, new MatchSignal(2, 1000, "EventCloseOffsideCall"));
        if (repeatedOffside.Observe(offsideReplay, 4, false, _ => true).Next != null)
            throw new InvalidDataException("An additional notice must not change the identity of the same offside replay.");
        Step(repeatedOffside, 4.5, false, null, 0, new MatchSignal(3, 1003, "EventVarResultRefIsNotGoalOffside"));
        if (repeatedOffside.Observe(offsideReplay, 5, false, _ => true).Next != null)
            throw new InvalidDataException("A video verdict must not create another replay for the same offside.");

        var delayedOffsideReview = new MatchCommentary();
        Step(delayedOffsideReview, 1, false, null, 0, new MatchSignal(1, 1000, "EventAssistantRefRaisesFlagForOffside"));
        Step(delayedOffsideReview, 25, false, null, 0, new MatchSignal(2, 1003, "EventVarResultRefIsNotGoalOffside"));
        if (delayedOffsideReview.Observe(offsideReplay, 26, false, _ => true).Next?.Scene != CommentaryScene.OffsideReplay)
            throw new InvalidDataException("A late decision must keep a first offside replay eligible.");

        var independentOffsides = new MatchCommentary();
        Step(independentOffsides, 1, false, null, 0,
            new MatchSignal(1, 1000, "EventAssistantRefRaisesFlagForOffside", team: "Home"));
        var homeOffsideReplay = independentOffsides.Observe(offsideReplay, 2, false, _ => true).Next;
        independentOffsides.MarkPlaybackStarted(homeOffsideReplay, 2);
        Step(independentOffsides, 3, false, null, 0,
            new MatchSignal(2, 1000, "EventAssistantRefRaisesFlagForOffside", team: "Away"));
        if (independentOffsides.Observe(offsideReplay, 4, false, _ => true).Next?.Scene != CommentaryScene.OffsideReplay)
            throw new InvalidDataException("An independent offside at the same clock must keep its own replay.");

        var separatedOffsides = new MatchCommentary();
        Step(separatedOffsides, 1, false, null, 0, new MatchSignal(1, 1000, "EventAssistantRefRaisesFlagForOffside"));
        var oldOffsideReplay = separatedOffsides.Observe(offsideReplay, 2, false, _ => true).Next;
        separatedOffsides.MarkPlaybackStarted(oldOffsideReplay, 2);
        Step(separatedOffsides, 3, false, null, 0, new MatchSignal(2, 1020, "EventDefaultShot"));
        Step(separatedOffsides, 4, false, null, 0, new MatchSignal(3, 1030, "EventVarResultRefIsNotGoalOffside"));
        var newOffsideView = new MatchSnapshot(1030, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
        if (separatedOffsides.Observe(newOffsideView, 5, false, _ => true).Next?.Scene != CommentaryScene.OffsideReplay)
            throw new InvalidDataException("A new shot between offside reports separates otherwise anonymous events.");

        var rapidIdle = new MatchCommentary();
        Step(rapidIdle, 1, false, null, 1, new MatchSignal(1, 400, "EventGoalScored", team: "Away"));
        var sameScoreIdle = new MatchSnapshot(401, 0, 1, MatchMode.Idle, Array.Empty<MatchSignal>());
        var boundaryGoal = rapidIdle.Observe(sameScoreIdle, 1.02, false, _ => true).Next;
        if (boundaryGoal?.Scene != CommentaryScene.Goal || !rapidIdle.CanCarryBoundaryGoal(sameScoreIdle, boundaryGoal, 1.6) ||
            rapidIdle.CanCarryBoundaryGoal(sameScoreIdle, boundaryGoal, 7))
            throw new InvalidDataException("A confirmed goal must survive a nearby mode change but not its own playback deadline.");
        foreach (var (mode, home, away, elapsed, review, expected) in new[]
        {
            (MatchMode.Idle, 0, 1, 2.8, "", true),
            (MatchMode.Idle, 1, 1, 2.8, "", false),
            (MatchMode.Idle, 0, 0, 2.8, "", false),
            (MatchMode.Idle, 0, 1, 8d, "", false),
            (MatchMode.Idle, 0, 1, 2.8, "EventVarPreDecisionWasItAGoal", false),
            (MatchMode.Highlights, 0, 1, 2.8, "EventVarDecisionRefIsConsultingWithTheVar", false),
            (MatchMode.Idle, 0, 1, 2.8, "EventGoalDisallowed", false),
            (MatchMode.Replay, 0, 1, 2.8, "", false),
        })
        {
            var waiting = new MatchCommentary();
            var frame = new MatchSnapshot(400, 0, 1, MatchMode.Highlights,
                new[] { new MatchSignal(1, 400, "EventGoalScored", team: "Away") });
            var selected = waiting.ObserveAfterGoalDetails(frame, 1.5, false, _ => true).Next;
            if (selected?.Scene != CommentaryScene.Goal)
                throw new InvalidDataException("Expected a confirmed live goal to enter its same-sentence wait.");
            waiting.MarkPlaybackFailed(stillPlaying: false);
            waiting.DeferPlayback(selected, 2.8);
            var signals = review.Length == 0 ? Array.Empty<MatchSignal>() : new[] { new MatchSignal(2, 401, review) };
            var cut = new MatchSnapshot(401, home, away, mode, signals);
            var duringWait = waiting.Observe(cut, 2, false, _ => true).Next;
            if (duringWait?.Scene == CommentaryScene.Goal)
                throw new InvalidDataException("A waiting result must respect the existing repeat gap.");
            var afterWait = waiting.Observe(new MatchSnapshot(402, home, away, MatchMode.Idle,
                Array.Empty<MatchSignal>()), elapsed, false, _ => true).Next;
            if (ReferenceEquals(afterWait, selected) != expected)
                throw new InvalidDataException($"A confirmed goal must only resume after a valid cut: {mode} {home}:{away} {elapsed} {review}");
        }
        CheckDecisionsAndDefence();
        var unlinkedShot = new MatchCommentary();
        var unlinkedSave = Step(unlinkedShot, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoalkeeperHeld", team: "Home")).Next;
        unlinkedShot.MarkPlaybackStarted(unlinkedSave, 1);
        if (Step(unlinkedShot, 1.3, true, null, 0,
                new MatchSignal(2, 400, "EventSoloGoalMissed", team: "Home")).Next != null ||
            Tick(unlinkedShot, 2, 400).Next != null)
            throw new InvalidDataException("A miss description cannot replay a save with an unknown origin.");
        OneCall("EventRunPastOpponentWithPace", "EventCreateSpaceWithSkillMove");
        OneCall("EventPerfectSlideTackle", "EventGoodIntercept");
        OneCall("EventGoodIntercept", "EventGoodIntercept");
        OneCall("EventGoodIntercept", "EventClearBall");
        var unknownShot = new MatchCommentary();
        var held = Step(unknownShot, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoalkeeperHeld")).Next;
        unknownShot.MarkPlaybackStarted(held, 1);
        if (Step(unknownShot, 1.5, true, null, 0,
                new MatchSignal(2, 405, "EventDefaultShot"),
                new MatchSignal(3, 406, "EventShotHitsPost")).Next != null ||
            Tick(unknownShot, 2, 406).Next != null ||
            Step(unknownShot, 2.1, false, null, 0, new MatchSignal(4, 420, "EventSoloGoalMissed")).Next != null)
            throw new InvalidDataException("A rebound during a save must be dropped, including its late description.");
        if (Step(unknownShot, 2.2, false, null, 0,
                new MatchSignal(5, 421, "EventDefaultShot"),
                new MatchSignal(6, 422, "EventShotHitsPost")).Next?.Scene != CommentaryScene.Woodwork)
            throw new InvalidDataException("A fresh attempt can play immediately after the save finishes.");

        var batch = new MatchCommentary();
        var chosen = Step(batch, 1, false, null, 0,
            new MatchSignal(1, 400, "EventDefaultShot", team: "Home", playerId: 9),
            new MatchSignal(2, 401, "EventGoalkeeperHeld", team: "Away", playerId: 1),
            new MatchSignal(3, 402, "EventShotMadeSure", team: "Home", playerId: 7),
            new MatchSignal(4, 403, "EventShotHitsPost", team: "Home")).Next;
        batch.MarkPlaybackStarted(chosen, 1);
        if (Tick(batch, 2, 403).Next != null)
            throw new InvalidDataException("A second ordinary shot from the same read cannot remain queued.");

        foreach (var penalty in new[] { "EventMissedPenaltyPlaced", "EventSavesPenalty", "EventPenaltyHitsBar" })
        {
            var duringSave = new MatchCommentary();
            var opening = Step(duringSave, 1, false, null, 0,
                new MatchSignal(1, 400, "EventGoalkeeperHeld")).Next;
            duringSave.MarkPlaybackStarted(opening, 1);
            var result = Step(duringSave, 2, true, null, 0, new MatchSignal(2, 410, penalty)).Next ??
                Tick(duringSave, 2.1, 410).Next;
            if (result?.Source != penalty)
                throw new InvalidDataException($"An ordinary save must not prevent the penalty result {penalty}.");
            duringSave.MarkPlaybackStarted(result, 2.1);
            if (Step(duringSave, 3, false, null, 0,
                    new MatchSignal(3, 415, "EventGoalkeeperHeld")).Next?.Scene != CommentaryScene.HeldSave)
                throw new InvalidDataException($"An earlier ordinary save must not carry across {penalty}.");
        }

        var clearerResult = new MatchCommentary();
        if (Step(clearerResult, 1, false, null, 0,
                new MatchSignal(1, 400, "EventDefaultShot"),
                new MatchSignal(2, 401, "EventBlockShot"),
                new MatchSignal(3, 403, "EventGoalkeeperTippedWide")).Next?.Scene != CommentaryScene.TippedSave)
            throw new InvalidDataException("Before requesting audio, keep the more complete result of the same shot.");
        var skippedMoves = new System.Collections.Generic.List<string>();
        var independentMoves = new MatchCommentary(reportSkip: (_, reason) => skippedMoves.Add(reason));
        var firstDefence = Step(independentMoves, 1, false, null, 0,
            new MatchSignal(1, 400, "EventPerfectSlideTackle", team: "Home"),
            new MatchSignal(2, 435, "EventHeadClear", team: "Home")).Next;
        if (firstDefence == null)
            throw new InvalidDataException("The first of two independent defensive moves must be playable.");
        independentMoves.MarkPlaybackStarted(firstDefence, 1);
        var secondDefence = Step(independentMoves, 1.4, false, null, 0,
            new MatchSignal(3, 436, "EventInCentralDefence")).Next;
        if (MatchCommentary.RoutinePlaybackGroup(firstDefence) == "重点"
                ? secondDefence == null
                : secondDefence != null || !skippedMoves.Contains("开播前：日常播报间隔未到（0.400 / 18 秒）"))
            throw new InvalidDataException("Independent routine plays are spaced, rather than merged as one event.");

        foreach (var firstShotIdentified in new[] { false, true })
        {
            var sameClock = new MatchCommentary();
            var firstResult = new MatchSignal(2, 400, "EventSoloGoalMissed");
            var firstMiss = Step(sameClock, 1, false, null, 0, firstShotIdentified
                ? new[] { new MatchSignal(1, 400, "EventDefaultShot"), firstResult }
                : new[] { firstResult }).Next;
            if (firstMiss?.Scene != CommentaryScene.BigMiss)
                throw new InvalidDataException("The first missed chance must be playable.");
            sameClock.MarkPlaybackStarted(firstMiss, 1);
            if (Step(sameClock, 1.5, false, null, 0,
                    new MatchSignal(3, 400, "EventDefaultShot"),
                    new MatchSignal(4, 400, "EventSoloGoalMissed")).Next?.Scene != CommentaryScene.BigMiss)
                throw new InvalidDataException("A new shot at the same clock must keep its own outcome.");
        }

        var match = new MatchCommentary();
        var save = Step(match, 1, false, null, 0,
            new(1, 400, "EventDefaultShot"), new(2, 401, "EventGreatSaveNotHeld")).Next;
        if (save?.Scene != CommentaryScene.GreatSave)
            throw new InvalidDataException("The first accurate shot result must be selected.");
        match.MarkPlaybackStarted(save, 1);
        var post = new MatchSignal(3, 403, "EventShotHitsPost");
        if (Step(match, 1.49, true, null, 0, post).Next != null)
            throw new InvalidDataException("The same shot must not start a second clip or request.");
        if (Step(match, 1.54, true, null, 0, new MatchSignal(4, 403, "EventShotHitsPost")).Next != null ||
            Step(match, 2.4, false, null, 0, post).Next != null)
            throw new InvalidDataException("A duplicate shot result must not cut the keeper call or play later.");

        var sameShotGoal = new MatchCommentary();
        var goalAndPost = Step(sameShotGoal, 1, false, null, 1,
            new MatchSignal(1, 400, "EventDefaultShot"),
            new MatchSignal(2, 400, "EventShotHitsPost"),
            new MatchSignal(3, 400, "EventGoalScored", team: "Away"));
        var confirmedGoal = goalAndPost.Next ?? Tick(sameShotGoal, 1.05, 400, away: 1).Next;
        if (confirmedGoal?.Scene != CommentaryScene.ShotGoalSequence)
            throw new InvalidDataException("The confirmed goal must replace the same shot's woodwork report.");
        sameShotGoal.MarkPlaybackStarted(confirmedGoal, 1.05);
        if (Tick(sameShotGoal, 1.6, 400, away: 1).Next != null)
            throw new InvalidDataException("A single confirmed goal must not be followed by the same shot's woodwork.");

        var twoShots = new MatchCommentary();
        var scored = Step(twoShots, 1, false, null, 1,
            new MatchSignal(1, 400, "EventDefaultShot"),
            new MatchSignal(2, 400, "EventGoalScored", team: "Away"),
            new MatchSignal(3, 400, "EventDefaultShot"),
            new MatchSignal(4, 400, "EventGoalkeeperHeld"));
        var firstShotGoal = scored.Next ?? Tick(twoShots, 1.05, 400, away: 1).Next;
        if (firstShotGoal?.Scene != CommentaryScene.ShotGoalSequence)
            throw new InvalidDataException("The first shot must be announced as a goal.");
        twoShots.MarkPlaybackStarted(firstShotGoal, 1.05);
        if (Tick(twoShots, 1.6, 400, away: 1).Next?.Scene != CommentaryScene.HeldSave)
            throw new InvalidDataException("Confirming the goal must not consume the next shot's result.");

        var rebound = Step(match, 2.5, false, null, 0,
            new(5, 405, "EventDefaultShot"), new(6, 406, "EventShotHitsPost")).Next;
        if (rebound?.Scene != CommentaryScene.Woodwork)
            throw new InvalidDataException("A separate rebound shot must still get its own confirmed outcome.");

        Step(match, 2.6, true, null, 1,
            new MatchSignal(7, 407, "EventGoalScored", team: "Away", nativeAnyGoal: true));
        var goal = Tick(match, 2.65, 407, true, null, 1).Next;
        if (goal is null)
            throw new InvalidDataException("A confirmed goal must still overtake the previous result.");

        Console.WriteLine("Same-event replay: kept one shot result while waiting and after opening; let a new shot and confirmed goal through.");
    }

    private static void CheckDecisionsAndDefence()
    {
        var review = new MatchCommentary();
        var verdict = Step(review, 1, false, null, 0,
            new MatchSignal(1, 400, "EventVarResultRefIsNotGoalOffside")).Next;
        if (verdict?.Scene != CommentaryScene.VarGoalOverturnedOffside)
            throw new InvalidDataException("The first review verdict must be heard.");
        review.MarkPlaybackStarted(verdict, 1);
        if (Step(review, 1.7, true, null, 0, new MatchSignal(2, 404, "EventGoalDisallowed"),
                new MatchSignal(3, 404, "EventRestartOffside")).Next != null ||
            Tick(review, 2.8, 404).Next != null ||
            Step(review, 3, false, null, 0,
                new MatchSignal(4, 425, "EventAssistantRefRaisesFlagForOffside")).Next?.Scene != CommentaryScene.OffsideFlag)
            throw new InvalidDataException("Only the same offside verdict may be suppressed.");
        var reversedReview = new MatchCommentary();
        var firstVerdict = Step(reversedReview, 1, false, null, 0, new MatchSignal(1, 400, "EventGoalDisallowed")).Next;
        reversedReview.MarkPlaybackStarted(firstVerdict, 1);
        if (Step(reversedReview, 2, false, null, 0,
                new MatchSignal(2, 404, "EventVarResultRefIsNotGoalOffside")).Next != null)
            throw new InvalidDataException("A later video signal must not repeat a disallowance already spoken.");

        var foul = new MatchCommentary();
        var obstruction = Step(foul, 1, false, null, 0,
            new MatchSignal(1, 400, "EventFoulObstruct")).Next;
        if (obstruction?.Scene != CommentaryScene.ObstructionFoul)
            throw new InvalidDataException("An obstruction should be playable.");
        foul.MarkPlaybackStarted(obstruction, 1);
        if (Step(foul, 1.01, true, null, 0,
                new MatchSignal(2, 400, "EventRefereeCallsPlayerOver")).Next != null ||
            Step(foul, 1.05, true, null, 0,
                new MatchSignal(3, 402, "EventSentOff")).Next?.Scene != CommentaryScene.RefereeRedAfterWarning)
            throw new InvalidDataException("A referee preamble cannot cut the same foul; a red card can.");
        var batchedFoul = new MatchCommentary();
        if (Step(batchedFoul, 1, false, null, 0,
                new MatchSignal(1, 400, "EventRefereeCallsPlayerOver"),
                new MatchSignal(2, 400, "EventFoulObstruct", team: "Home"),
                new MatchSignal(3, 400, "EventRestartFreekick", team: "Away")).Next?.Scene != CommentaryScene.FoulFreeKickSequence ||
            Tick(batchedFoul, 2.5, 400).Next != null)
            throw new InvalidDataException("The same batch should keep a single foul and free-kick call without the referee preamble.");

        var throwIns = new MatchCommentary();
        throwIns.SetPlaybackIntervals(0, 0, PluginConfiguration.DefaultTacticalAnalysisInterval);
        var firstThrow = Step(throwIns, 1, false, null, 0,
            new MatchSignal(1, 400, "EventClearForThrow", team: "Home")).Next;
        if (firstThrow?.Scene != CommentaryScene.ThrowInAwarded ||
            Step(throwIns, 1.5, false, null, 0, new MatchSignal(2, 401, "EventTakeThrowIn", team: "Away"))
                .Next?.Scene != CommentaryScene.ThrowInTaken ||
            Step(throwIns, 2, false, null, 0, new MatchSignal(3, 430, "EventRestartThrowIn", team: "Home"))
                .Next?.Scene != CommentaryScene.ThrowInAwarded)
            throw new InvalidDataException("An executed throw-in must not suppress the next independent award.");

        var injuryChange = new MatchCommentary();
        injuryChange.SetPlaybackIntervals(0, 0, PluginConfiguration.DefaultTacticalAnalysisInterval);
        var replacement = Step(injuryChange, 1, false, null, 0, new MatchSignal(1, 14000,
            "EventReplacingInjuredPlayer", team: "Home", playerText: "Player")).Next;
        injuryChange.MarkPlaybackStarted(replacement, 1);
        if (Step(injuryChange, 2, false, null, 0, new MatchSignal(2, 14000,
                "EventSubstitution", team: "Home", playerText: "Player")).Next != null)
            throw new InvalidDataException("A matching generic message cannot replay a known injury substitution.");
        if (throwIns.Observe(new MatchSnapshot(430, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(4, 400, "EventRestartThrowIn", team: "Away") }),
                2.5, false, _ => true).Next != null)
            throw new InvalidDataException("A delayed award for the completed throw-in must not play again.");

        var ambiguousAward = new MatchCommentary();
        var waitingFoul = Step(ambiguousAward, 1, true, null, 0,
            new MatchSignal(1, 400, "EventFoulObstruct", team: "Home")).Next;
        if (waitingFoul != null)
            throw new InvalidDataException("The initial foul must still be pending in this example.");
        var unclearRestart = Step(ambiguousAward, 1.1, false, null, 0,
            new MatchSignal(2, 400, "EventFoulTrip", team: "Home"),
            new MatchSignal(3, 400, "EventRestartFreekick", team: "Away")).Next;
        if (unclearRestart?.Scene == CommentaryScene.FoulFreeKickSequence ||
            Tick(ambiguousAward, 2.0, 400).Next?.Scene == CommentaryScene.FoulFreeKickSequence)
            throw new InvalidDataException("A restart must not be assigned to one of multiple plausible fouls.");

        var added = new MatchCommentary();
        Step(added, 4, false, null, 0, new MatchSignal(1, 22490, "EventVarPreDecisionWasItOffside"));
        if (Step(added, 5, false, null, 0,
                new MatchSignal(2, 22500, "EventTimeAddedOn")).Next != null)
            throw new InvalidDataException("Stoppage time must wait while the decision is under review.");
        var confirmed = Step(added, 5.01, false, null, 0,
            new MatchSignal(3, 22500, "EventVarResultRefIsGoal")).Next;
        if (confirmed?.Scene != CommentaryScene.VarGoalConfirmed ||
            Tick(added, 6.5, 22500).Next?.Scene != CommentaryScene.AddedTimeLevel)
            throw new InvalidDataException("The verdict must precede still-timely stoppage time.");
        var expiredAdded = new MatchCommentary();
        Step(expiredAdded, 4, false, null, 0, new MatchSignal(1, 22490, "EventVarPreDecisionWasFoulInTheBox"));
        Step(expiredAdded, 5, false, null, 0, new MatchSignal(2, 22500, "EventTimeAddedOn"));
        if (Tick(expiredAdded, 8.1, 22500).Next != null ||
            Step(expiredAdded, 10, false, null, 0,
                new MatchSignal(3, 22510, "EventVarResultRefIsPenalty")).Next?.Scene != CommentaryScene.VarPenaltyConfirmed ||
            Tick(expiredAdded, 12, 22511).Next != null)
            throw new InvalidDataException("An unresolved penalty review must hold added time until it expires.");

        var cross = new MatchCommentary();
        var pass = Step(cross, 1, false, null, 0, new MatchSignal(1, 399, "EventPassShortLeft")).Next;
        if (pass == null)
            throw new InvalidDataException("Test build-up needs an active clip.");
        cross.MarkPlaybackStarted(pass, 1);
        if (Step(cross, 1.3, true, null, 0, new MatchSignal(2, 400, "EventCrossIt")).Next != null)
            throw new InvalidDataException("The cross should be pending in the test.");
        var defended = Step(cross, 1.4, false, null, 0, new MatchSignal(3, 404, "EventGoodIntercept")).Next;
        var leftoverCross = Tick(cross, 2.5, 404).Next;
        var nextCross = Step(cross, 19, false, null, 0, new MatchSignal(4, 415, "EventCrossIt")).Next;
        if (defended != null ||
            leftoverCross != null ||
            nextCross?.Scene != CommentaryScene.Cross)
            throw new InvalidDataException($"Only the resolved cross must leave the queue. Scenes: {defended?.Scene}, {leftoverCross?.Scene}, {nextCross?.Scene}.");

        var interceptions = new MatchCommentary();
        var first = Step(interceptions, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoodIntercept", playerText: "甲")).Next;
        interceptions.MarkPlaybackStarted(first, 1);
        if (Step(interceptions, 2, false, null, 0,
                new MatchSignal(2, 402, "EventGoodIntercept", playerText: "甲")).Next != null ||
            Step(interceptions, 26, false, null, 0,
                new MatchSignal(3, 441, "EventGoodIntercept", playerText: "乙")).Next?.Scene is not
                    (CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence))
            throw new InvalidDataException("Only a demonstrably separate interception may bypass the cooldown.");

        var expiredInterception = new MatchCommentary();
        var recent = Step(expiredInterception, 1, false, null, 0,
            new MatchSignal(1, 400, "EventGoodIntercept", playerText: "甲")).Next;
        expiredInterception.MarkPlaybackStarted(recent, 1);
        var occupiedByGoal = new CommentaryCue(CommentaryScene.Goal, "confirmed", 412, 1.5);
        if (Step(expiredInterception, 2, true, occupiedByGoal, 0,
                new MatchSignal(2, 441, "EventGoodIntercept", playerText: "乙")).Next != null ||
            Tick(expiredInterception, 6.1, 441).Next != null)
            throw new InvalidDataException("A separate but expired interception must not be played.");

    }

    private static void CheckLiveShotResults()
    {
        var failures = new List<string>();
        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        CommentaryDecision Observe(int clock, double now, bool playing, params MatchSignal[] signals) =>
            preparation.Observe(match, new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, signals),
                now, playing, _ => true, _ => true, keepTiming: true, allowTactics: true, out _);

        foreach (var shot in new[] { new MatchSignal(1002, 12746, "EventShotHopeRightFoot"),
            new MatchSignal(1002, 12745, "EventShotFromAngleHope"),
            new MatchSignal(1002, 12724, "EventShotFromAngleBanana", team: "Home", playerId: 21) })
        foreach (var together in new[] { true, false })
        {
            match.Reset();
            var held = new MatchSignal(1003, 12748, "EventGoalkeeperHeld");
            var miss = new MatchSignal(1004, 12748, "EventSoloGoalMissed");
            var first = Observe(12748, 1, false, together ? new[] { shot, held, miss } : new[] { shot, held }).Next;
            if (first?.Scene != CommentaryScene.HeldSave || first.ShotAttempt != (shot.Index, shot.Clock))
                throw new InvalidDataException($"The hold must retain the attempt from {shot.Code}.");
            match.MarkPlaybackStarted(first, 1);
            var afterSave = Observe(12748, 1.25, true, miss);
            if (afterSave.Next != null || afterSave.StopCurrent || afterSave.FadeCurrent || Observe(12748, 2, false).Next != null)
                failures.Add($"The same open-play shot must produce one result (same read: {together}).");
            if (Observe(12748, 3, false, new MatchSignal(1005, 12748, "EventDefaultShot"),
                    new MatchSignal(1006, 12748, "EventShotHitsPost")).Next?.Scene != CommentaryScene.Woodwork)
                failures.Add("A new rebound shot at the same match clock must keep its own result.");

            match.Reset();
            var setup = Observe(20227, 1, false, new MatchSignal(1645, 20227, "EventTakePenaltyForHattrick")).Next;
            if (setup?.Scene != CommentaryScene.PenaltyTaken)
                throw new InvalidDataException("The penalty run-up must remain audible.");
            match.MarkPlaybackStarted(setup, 1);
            var chance = new MatchSignal(1646, 20244, "EventSilentClearCutChance");
            var saved = new MatchSignal(1647, 20247, "EventSavesPenalty");
            var chipped = new MatchSignal(1648, 20247, "EventSavedPenaltyChipped");
            var result = Observe(20247, 4.33, true, together ? new[] { chance, saved, chipped } : new[] { chance, saved }).Next;
            if (result?.Scene != CommentaryScene.PenaltySave)
                throw new InvalidDataException("The first save must be able to take over from the penalty run-up.");
            match.MarkPlaybackStarted(result, 4.33);
            var afterPenalty = Observe(20247, 4.58, true, chipped);
            if (afterPenalty.Next != null || afterPenalty.StopCurrent || afterPenalty.FadeCurrent || Observe(20247, 5, false).Next != null)
                failures.Add($"A second description of the penalty save must not play (same read: {together}).");
            var nextSetup = Observe(20247, 6, false, new MatchSignal(1649, 20247, "EventTakePenalty")).Next;
            if (nextSetup?.Scene != CommentaryScene.PenaltyTaken)
                throw new InvalidDataException("An explicit new penalty must have its own run-up.");
            match.MarkPlaybackStarted(nextSetup, 6);
            if (Observe(20247, 7, true, new MatchSignal(1650, 20247, "EventSavesPenalty")).Next?.Scene != CommentaryScene.PenaltySave)
                failures.Add("An explicit new penalty at the same clock must get its own result.");
        }

        foreach (var together in new[] { true, false })
        {
            preparation.Reset();
            match.Reset();
            var shot = new MatchSignal(1, 3000, "EventDefaultShot");
            var miss = new MatchSignal(2, 3007, "EventShotWide");
            var kick = new MatchSignal(3, 3010, "EventRestartGoalKick");
            var first = Observe(together ? 3010 : 3007, 1, false,
                together ? new[] { shot, miss, kick } : new[] { shot, miss }).Next;
            if (first?.Scene != CommentaryScene.ShotMissSequence)
                throw new InvalidDataException("The shot wide must remain the selected result.");
            match.MarkPlaybackStarted(first, 1);
            if (Observe(3010, 1.5, false, kick).Next != null ||
                Observe(3011, 2, false, new MatchSignal(4, 3011, "EventGoalkeeperHeld")).Next?.Scene != CommentaryScene.HeldSave)
                failures.Add($"The goal kick must complete the miss without another line (same read: {together}).");
        }

        match.Reset();
        var orphanMiss = Step(match, 1, false, null, 0, new MatchSignal(299, 3010, "EventShotWide")).Next;
        match.MarkPlaybackStarted(orphanMiss, 1);
        if (Step(match, 2, false, null, 0,
                new MatchSignal(300, 3010, "EventSoloGoalMissed"),
                new MatchSignal(301, 3010, "EventMistakePlayerReprievedCaughtInPos"),
                new MatchSignal(302, 3011, "EventRestartGoalKick")).Next != null)
            failures.Add("The goal kick cannot repeat a known miss with an unknown shooter.");

        foreach (var save in new[] { new MatchSignal(2, 3004, "EventGoalkeeperParryUsingHands"),
            new MatchSignal(2, 3004, "EventGoodSaveHeld", "The goalkeeper parried the ball") })
        {
            preparation.Reset();
            match.Reset();
            var first = Observe(3004, 1, false, new MatchSignal(1, 3000, "EventDefaultShot"), save).Next;
            if (first?.Scene != CommentaryScene.ParriedSave)
                throw new InvalidDataException("The first result must be a parry.");
            match.MarkPlaybackStarted(first, 1);
            var hold = Observe(3009, 1.5, true, new MatchSignal(3, 3006, "EventGreatMove"),
                new MatchSignal(4, 3009, "EventGoalkeeperHeld"));
            if (hold.Next != null || hold.StopCurrent || hold.FadeCurrent || Observe(3010, 2, false).Next != null)
                failures.Add($"A move description cannot disconnect the hold from {save.Code}.");
        }

        foreach (var together in new[] { true, false })
        foreach (var gap in new[] { true, false })
        {
            match.Reset();
            var attempt = new MatchSignal(gap ? 1268 : 351, 3000, "EventShotFromAngleBanana", team: "Home", playerId: 21);
            var tipped = new MatchSignal(gap ? 1270 : 352, 3004, "EventGoalkeeperTippedWide", team: "Away", playerId: 11);
            var miss = new MatchSignal(tipped.Index + 1, 3014, "EventSoloGoalMissed");
            var chosen = Step(match, 1, false, null, 0,
                together ? new[] { attempt, tipped, miss } : new[] { attempt, tipped }).Next;
            if (chosen?.Scene != CommentaryScene.TippedSave || (gap ? chosen.Shooter.HasValue : chosen.Shooter?.Id != 21))
                throw new InvalidDataException("The tipped save can retain only a continuous attempt.");
            match.MarkPlaybackStarted(chosen, 1);
            if (Step(match, 2, false, null, 0, miss).Next != null)
                failures.Add("A tipped save must not replay its miss description, even without a known attempt.");
        }

        foreach (var code in new[] { "EventShotWellOverHeader", "EventShotJustWideHeader", "EventShotDeflectedHeader",
            "EventShotFromDistanceHitsPost", "EventShotDistanceHitsBar" })
        foreach (var known in new[] { true, false })
        {
            match.Reset();
            var attempt = new MatchSignal(97, 3000, "EventShotHeader", team: "Home", playerId: 21);
            var result = new MatchSignal(98, 3001, code, team: "Home", playerId: 22);
            var first = Step(match, 1, false, null, 0, known ? new[] { attempt, result } : new[] { result }).Next;
            if (first == null || (known ? first.ShotAttempt != (97, 3000) || first.Shooter?.Id != 21 :
                first.ShotAttempt.HasValue || first.Shooter.HasValue))
                failures.Add($"The result {code} cannot replace the original attempt or create a shooter.");
            else
            {
                match.MarkPlaybackStarted(first, 1);
                if (Step(match, 2, false, null, 0, new MatchSignal(99, 3014, "EventSoloGoalMissed")).Next != null)
                    failures.Add($"The later miss cannot repeat {code}.");
            }
        }

        foreach (var boundary in new[] { "gap", "EventWait", "EventPromisingPosition", "EventInRightAttack",
            "EventLooseBallInArea", "EventPickUpFreeBall" })
        {
            preparation.Reset();
            match.Reset();
            Observe(3000, 1, false, new MatchSignal(1268, 3000, "EventDefaultShot", team: "Home", playerId: 21));
            if (boundary != "gap")
                Observe(3001, 1.1, false, new MatchSignal(1269, 3001, boundary));
            var save = Observe(3002, 2, false, new MatchSignal(1270, 3002, "EventGoalkeeperTippedWide", team: "Away")).Next;
            if (save?.Scene != CommentaryScene.TippedSave || save.ShotAttempt.HasValue || save.Shooter.HasValue)
                throw new InvalidDataException($"A save across {boundary} cannot borrow the earlier shooter.");
            match.MarkPlaybackStarted(save, 2);
            if (Observe(3020, 4, false, new MatchSignal(1271, 3020, "EventSoloGoalMissed")).Next != null)
                failures.Add($"A save without an attempt still owns its subsequent miss description after {boundary}.");
        }

        foreach (var mode in new[] { MatchMode.Idle, MatchMode.Replay, MatchMode.Highlights })
        {
            match.Reset();
            var attempt = new MatchSignal(1, 3000, "EventDefaultShot", team: "Home", playerId: 21);
            Step(match, 1, false, null, 0, attempt);
            match.Observe(new MatchSnapshot(mode == MatchMode.Highlights ? 2999 : 3000, 0, 0, mode,
                Array.Empty<MatchSignal>()), 1.2, false, _ => true);
            var hold = Step(match, 2, false, null, 0, attempt, new MatchSignal(2, 3001, "EventGoalkeeperHeld")).Next;
            if (hold?.Scene != CommentaryScene.HeldSave || hold.ShotAttempt.HasValue || hold.Shooter.HasValue)
                failures.Add($"A repeated frame cannot restore the shooter after a cut or rewind through {mode}.");
        }

        foreach (var together in new[] { true, false })
        {
            match.Reset();
            var volley = new MatchSignal(341, 3000, "EventShotVolley", team: "Home", playerId: 21);
            var chance = new MatchSignal(342, 3000, "EventSilentClearCutChance");
            var post = new MatchSignal(343, 3001, "EventShotHitsPost");
            var move = new MatchSignal(344, 3002, "EventGreatMove");
            var miss = new MatchSignal(345, 3014, "EventSoloGoalMissed");
            var first = Step(match, 1, false, null, 0, together ? new[] { volley, chance, post, move, miss }
                : new[] { volley, chance, post }).Next;
            if (first?.Scene != CommentaryScene.Woodwork || first.Shooter?.Id != 21)
                throw new InvalidDataException("The volley off the post must retain its shooter.");
            match.MarkPlaybackStarted(first, 1);
            if (Step(match, 2, false, null, 0, post, move, miss).Next != null)
                failures.Add("The later miss must not repeat the volley off the post.");
        }

        match.Reset();
        var marked = Step(match, 1, false, null, 0,
            new MatchSignal(1193, 3000, "EventShotChip", playerId: 21, team: "Home"),
            new MatchSignal(1194, 3000, "EventHighlightMarker"),
            new MatchSignal(1195, 3000, "EventShotWide")).Next;
        if (marked?.Shooter?.Id != 21)
            failures.Add("A marker in the same highlight does not break an attempt.");

        foreach (var action in new[] { "EventHeaderBackToKeeper", "EventPerfectSlideTackle", "EventClearBall" })
        {
            preparation.Reset();
            match.Reset();
            var first = Observe(3002, 1, false, new MatchSignal(1, 3000, "EventDefaultShot"),
                new MatchSignal(2, 3002, "EventGoalkeeperParryUsingHands")).Next;
            match.MarkPlaybackStarted(first, 1);
            var afterAction = Observe(3008, 2, false, new MatchSignal(3, 3006, action),
                new MatchSignal(4, 3008, "EventGoalkeeperHeld")).Next;
            if (afterAction?.Scene != CommentaryScene.HeldSave || afterAction.ShotAttempt.HasValue)
                failures.Add($"The hold after {action} must not belong to the earlier shot.");
        }

        foreach (var interruption in new[] { null, "EventRestartCorner", "EventPass", "EventRunPastOpponent", "EventDefaultShot" })
        {
            preparation.Reset();
            match.Reset();
            var bar = Observe(4009, 1, false,
                new MatchSignal(1, 4000, "EventShotFromDistanceChip", team: "Home", playerId: 10),
                new MatchSignal(2, 4009, "EventShotHitsBar", team: "Home"),
                new MatchSignal(3, 4009, "EventGreatGoalDenied")).Next;
            if (bar?.Scene != CommentaryScene.Woodwork)
                throw new InvalidDataException("The crossbar must be heard first.");
            match.MarkPlaybackStarted(bar, 1);
            if (interruption != null)
                Observe(4011, 1.2, true, new MatchSignal(4, 4011, interruption, team: "Home"));
            var hold = Observe(4018, 1.5, interruption == null, new MatchSignal(interruption == null ? 4 : 5, 4018, "EventGoalkeeperHeld", team: "Away"));
            if (interruption == null)
            {
                if (hold.Next != null || hold.StopCurrent || hold.FadeCurrent || Observe(4018, 2, false).Next != null)
                    failures.Add("A keeper gathering the rebound must not interrupt the crossbar or play afterwards.");
            }
            else if (hold.Next?.Scene != CommentaryScene.HeldSave)
                failures.Add($"The hold after {interruption} must remain independent.");
        }

        preparation.Reset();
        match.Reset();
        var parried = Observe(10128, 10, false,
            new MatchSignal(802, 10124, "EventDefaultShot", team: "Home"),
            new MatchSignal(803, 10128, "EventGreatMove"),
            new MatchSignal(804, 10128, "EventGoalkeeperParryUsingHands", team: "Away")).Next;
        if (parried?.Scene != CommentaryScene.ParriedSave)
            throw new InvalidDataException("The parry should be the first fixed line.");
        match.MarkPlaybackStarted(parried, 10);
        preparation.RememberHighlightText(parried, "门将把球挡了出去。");
        var writes = 0;
        Task<LiveLine> CountWriting((CommentaryCue Cue, string OriginalText)? topic, System.Threading.CancellationToken cancellation)
        {
            writes++;
            return new TaskCompletionSource<LiveLine>().Task;
        }
        preparation.TryStartWriting(match,
            new MatchSnapshot(10128, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 10, 0, CountWriting);
        var heldAfterParry = Observe(10133, 10.75, true, new MatchSignal(805, 10133, "EventGoalkeeperHeld", team: "Away"));
        var heldAgain = Observe(10133, 10.8, true, new MatchSignal(806, 10133, "EventGoodSaveHeld", team: "Away"));
        if (heldAfterParry.Next != null || heldAfterParry.StopCurrent || heldAfterParry.FadeCurrent ||
            heldAgain.Next != null || heldAgain.StopCurrent || heldAgain.FadeCurrent ||
            !preparation.HasFollowUp || writes != 1)
            failures.Add("The same shot's ninth-slice hold must not cut the spoken parry or restart its follow-up.");
        if (Observe(10143, 12, false, new MatchSignal(807, 10134, "EventDefaultShot"),
                new MatchSignal(808, 10143, "EventGoalkeeperHeld")).Next?.Scene != CommentaryScene.HeldSave)
            failures.Add("A genuinely new shot must get a separate result at the same boundary.");

        preparation.Reset();
        match.Reset();
        var togetherAtBoundary = Observe(10133, 10, false,
            new MatchSignal(803, 10124, "EventDefaultShot"),
            new MatchSignal(804, 10128, "EventGoalkeeperParryUsingHands"),
            new MatchSignal(805, 10133, "EventGoalkeeperHeld")).Next;
        if (togetherAtBoundary?.Scene != CommentaryScene.ParriedSave)
            failures.Add("Both notifications in one read must produce one save result.");
        else
        {
            match.MarkPlaybackStarted(togetherAtBoundary, 10);
            if (Observe(10134, 10.75, true).Next != null)
                failures.Add("The single-read hold must not survive to a later opening.");
        }

        preparation.Reset();
        match.Reset();
        var saveBeforeRestart = Observe(10128, 10, false,
            new MatchSignal(803, 10124, "EventDefaultShot"),
            new MatchSignal(804, 10128, "EventGoalkeeperParryUsingHands")).Next;
        match.MarkPlaybackStarted(saveBeforeRestart, 10);
        if (Observe(10133, 10.75, false, new MatchSignal(805, 10131, "EventRestartCorner"),
                new MatchSignal(806, 10133, "EventGoalkeeperHeld")).Next?.Scene != CommentaryScene.HeldSave)
            failures.Add("A restart must break the link between the ninth-slice hold and the previous shot.");

        preparation.Reset();
        match.Reset();
        var saveBeforeCard = Observe(10128, 10, false,
            new MatchSignal(803, 10124, "EventDefaultShot"),
            new MatchSignal(804, 10128, "EventGoalkeeperParryUsingHands")).Next;
        match.MarkPlaybackStarted(saveBeforeCard, 10);
        preparation.RememberHighlightText(saveBeforeCard, "门将把球挡了出去。");
        preparation.TryStartWriting(match,
            new MatchSnapshot(10128, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 10, 0, CountWriting);
        var red = Observe(10133, 10.75, true, new MatchSignal(805, 10133, "EventSecondYellowCardForAbusingOfficial")).Next;
        if (red?.Scene != CommentaryScene.RedCard)
            failures.Add("An independent red card should take over from the save.");
        else
        {
            match.MarkPlaybackStarted(red, 10.75);
            preparation.RememberHighlightText(red, "两黄变一红。");
            if (!preparation.TryStartWriting(match,
                    new MatchSnapshot(10133, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 10.75, 0, CountWriting))
                failures.Add("An independent red card must still get its own writing opportunity.");
        }

        preparation.Reset();
        match.Reset();
        var nativeSetup = Observe(20227, 1, false,
            new MatchSignal(1645, 20227, "EventAnotherPenalty", nativePenaltyContext: true)).Next;
        match.MarkPlaybackStarted(nativeSetup, 1);
        var nativeSave = Observe(20247, 4.33, true, new MatchSignal(1647, 20247, "EventSavesPenalty")).Next;
        match.MarkPlaybackStarted(nativeSave, 4.33);
        if (Observe(20247, 4.58, true, new MatchSignal(1648, 20247, "EventSavedPenaltyChipped")).Next != null)
            failures.Add("A penalty reported by the game's native flag must also be treated as one attempt.");

        if (failures.Count > 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, failures));
        Console.WriteLine("Live shot results: checked the reported open-play shot and penalty sequences, in one read and split across reads.");
    }

    private static void OneCall(string first, string second)
    {
        var match = new MatchCommentary();
        var opening = Step(match, 1, false, null, 0,
            new MatchSignal(1, 400, first, team: "Home")).Next;
        if (opening == null)
            throw new InvalidDataException($"Expected the first event to be playable: {first}.");
        match.MarkPlaybackStarted(opening, 1);
        var duplicate = new MatchSignal(2, 402, second, team: "Home");
        if (Step(match, 1.30, true, null, 0, duplicate).Next != null)
            throw new InvalidDataException($"The second same-group event must not overtake: {first} / {second}.");
        if (Step(match, 1.39, true, null, 0, new MatchSignal(3, 402, second, team: "Home")).Next != null ||
            Step(match, 2, false, null, 0, duplicate).Next != null)
            throw new InvalidDataException($"Only one call may play for the same-group sequence: {first} / {second}.");
    }

    private static CommentaryDecision Step(MatchCommentary match, double now, bool playing,
        CommentaryCue reservation, int away, params MatchSignal[] signals) =>
        match.Observe(new MatchSnapshot(signals[^1].Clock, 0, away, MatchMode.Highlights, signals),
            now, playing, _ => true, reservation);

    private static CommentaryDecision Tick(MatchCommentary match, double now, int clock,
        bool playing = false, CommentaryCue reservation = null, int away = 0) =>
        match.Observe(new MatchSnapshot(clock, 0, away, MatchMode.Highlights, Array.Empty<MatchSignal>()),
            now, playing, _ => true, reservation);
}
