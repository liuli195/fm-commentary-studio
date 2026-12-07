using System;
using System.Collections.Generic;
using System.IO;
using FmAiCommentary;

internal static class PlaybackPolicyCheck
{
    internal static void Run()
    {
        CheckConfiguredIntervals();
        CheckPendingLifetimes();
        var reviewSequence = new MatchCommentary();
        foreach (var (index, questionClock, consultingClock, verdictClock, time) in new[]
        {
            (111, 1545, 1592, 1608, 1),
            (544, 7373, 7410, 7426, 10),
        })
        {
            var offsideQuestion = Step(reviewSequence, time, questionClock, index, "EventVarPreDecisionWasItOffside").Next;
            Check(offsideQuestion?.Scene == CommentaryScene.VarPreReview, "A separate review must explain the reason once.");
            reviewSequence.MarkPlaybackStarted(offsideQuestion, time);
            CommentaryDecision DuringReason(int clock, int eventIndex, string code, double at) =>
                reviewSequence.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
                    new[] { new MatchSignal(eventIndex, clock, code) }), at, true, _ => true);
            Check(DuringReason(questionClock + 2, 700 + index, "EventVarPreDecisionWasItOffside", time + 0.5).Next == null,
                "Another event number within the same review must not repeat the explanation.");
            Check(DuringReason(consultingClock, index + 1, "EventVarDecisionRefIsConsultingWithTheVar", time + 1).Next == null,
                "Replayed reviews: consulting status is silent.");
            var result = DuringReason(verdictClock, index + 2, "EventVarResultRefIsGoal", time + 2);
            Check(result.Next?.Scene == CommentaryScene.VarGoalConfirmed,
                "Replayed reviews: the confirmed ruling replaces an explanation still playing.");
            Check(Step(reviewSequence, time + 2.5, verdictClock + 3, 800 + index, "EventVarResultRefIsGoal").Next == null,
                "A repeated confirmed verdict with a different event number must stay silent.");
            Step(reviewSequence, time + 4, verdictClock + 30, 900 + index, "EventKickOff");
        }

        var silentStatus = new MatchCommentary(reportMissing: _ =>
            throw new InvalidDataException("A consultation status must never ask for a recording."));
        Check(silentStatus.Observe(new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 1000, "EventVarDecisionRefIsConsultingWithTheVar") }), 1, false, _ => false).Next == null,
            "A consultation is silent even when the library is empty.");

        foreach (var (verdict, verdictScene) in new[]
        {
            ("EventVarResultFoulNotInTheBox", CommentaryScene.VarReview),
            ("EventVarResultRefIsPenalty", CommentaryScene.VarPenaltyConfirmed),
        })
        {
            var penalty = new MatchCommentary();
            var reason = Step(penalty, 1, 1700, 1, "EventVarPreDecisionWasFoulInTheBox").Next;
            penalty.MarkPlaybackStarted(reason, 1);
            var cut = new MatchSnapshot(1724, 0, 0, MatchMode.Idle, new[] { new MatchSignal(2, 1724, verdict) });
            Check(penalty.Observe(cut, 2, true, _ => true).Next?.Scene == verdictScene,
                "A positive or negative penalty verdict must replace its explanation across the cut.");
            Check(Step(penalty, 3, 1726, 3, "EventVarPreDecisionWasFoulInTheBox").Next == null,
                "A late reason may not reopen the same resolved penalty review.");
            Check(Step(penalty, 4, 1728, 4, "EventVarPreDecisionWasItOffside").Next?.Scene == CommentaryScene.VarPreReview,
                "A nearby goal review is independent of the penalty review.");
        }

        var resultFirst = new MatchCommentary();
        Check(Step(resultFirst, 1, 1608, 113, "EventVarResultRefIsNotGoalOffside").Next?.Scene ==
            CommentaryScene.VarGoalOverturnedOffside, "An early verdict is still announced.");
        var lateReason = new MatchSnapshot(1610, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(111, 1545, "EventVarPreDecisionWasItOffside"),
            new MatchSignal(112, 1592, "EventVarDecisionRefIsConsultingWithTheVar"),
        });
        Check(resultFirst.Observe(lateReason, 2, false, _ => true).Next == null,
            "An earlier reason and consulting status arriving late must not reopen the verdict.");
        Check(resultFirst.Observe(new MatchSnapshot(1900, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(114, 1611, "EventVarPreDecisionWasItOffside") }), 4, false, _ => true).Next == null,
            "An expired highlight must not regain a review cue from an old event.");

        var successivePenalties = new MatchCommentary();
        Step(successivePenalties, 1, 1800, 1, "EventVarPreDecisionWasFoulInTheBox");
        Step(successivePenalties, 2, 1820, 2, "EventVarResultFoulNotInTheBox");
        Step(successivePenalties, 3, 1825, 3, "EventRestartFreekick");
        Step(successivePenalties, 4, 1835, 4, "EventFoulPush");
        Check(Step(successivePenalties, 5, 1840, 5, "EventVarPreDecisionWasFoulInTheBox").Next?.Scene ==
            CommentaryScene.VarPenaltyReview &&
            Step(successivePenalties, 6, 1850, 6, "EventVarResultRefIsPenalty").Next?.Scene == CommentaryScene.VarPenaltyConfirmed,
            "A fresh foul after a restart creates a different penalty review even if the match-clock gap is short.");

        var splitDecisions = new MatchCommentary();
        Step(splitDecisions, 1, 1900, 1, "EventDefaultShot");
        var consultationBeforePenalty = new MatchSnapshot(1903, 1, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(2, 1903, "EventVarDecisionRefIsConsultingWithTheVar"),
            new MatchSignal(3, 1903, "EventVarPreDecisionWasFoulInTheBox"),
            new MatchSignal(4, 1903, "EventGoalScored", team: "Home"),
        });
        Check(splitDecisions.ObserveAfterGoalDetails(consultationBeforePenalty, 2, false, _ => true).Next?.Scene ==
            CommentaryScene.ShotGoalSequence, "A known penalty consultation must not hold a separately confirmed goal.");

        var separatePlayback = new MatchCommentary();
        var activeFoul = Step(separatePlayback, 1, 1950, 1, "EventVarPreDecisionWasFoulInTheBox").Next;
        separatePlayback.MarkPlaybackStarted(activeFoul, 1);
        var differentVerdict = new MatchSnapshot(1960, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 1960, "EventVarResultRefIsGoal") });
        Check(separatePlayback.Observe(differentVerdict, 2, true, _ => true).Next == null &&
            separatePlayback.Observe(differentVerdict, 2.5, false, _ => true).Next?.Scene == CommentaryScene.VarGoalConfirmed,
            "An unrelated decision must wait for the current explanation to finish.");

        var simultaneousVerdicts = new MatchCommentary();
        Step(simultaneousVerdicts, 1, 2000, 1, "EventVarPreDecisionWasItOffside");
        Step(simultaneousVerdicts, 1.5, 2002, 2, "EventVarPreDecisionWasFoulInTheBox");
        var bothVerdicts = new MatchSnapshot(2012, 0, 0, MatchMode.Idle, new[]
        {
            new MatchSignal(3, 2010, "EventVarResultRefIsGoal"),
            new MatchSignal(4, 2011, "EventVarResultFoulNotInTheBox"),
        });
        Check(simultaneousVerdicts.Observe(bothVerdicts, 2, false, _ => true).Next?.Scene == CommentaryScene.VarGoalConfirmed &&
            simultaneousVerdicts.Observe(bothVerdicts, 2.5, false, _ => true).Next?.AudioPosition == "varreview/penalty-not-awarded",
            "Two independent results arriving in the same idle frame must each play once in their existing priority order.");

        var pendingConsultation = new MatchCommentary();
        Step(pendingConsultation, 0.7, 2990, 1, "EventVarResultRefIsNotGoalOffside");
        Step(pendingConsultation, 1, 3000, 11, "EventDefaultShot");
        var beforeScore = new MatchSnapshot(3003, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(2, 3003, "EventVarDecisionRefIsConsultingWithTheVar"),
            new MatchSignal(3, 3003, "EventGoalScored", team: "Away"),
        });
        Check(pendingConsultation.Observe(beforeScore, 1.5, false, _ => true).Next == null &&
            Step(pendingConsultation, 2, 3007, away: 1).Next == null,
            "A consultation before the goal signal must still hold the later scoreboard update.");

        var separateReads = new MatchCommentary();
        Step(separateReads, 1, 3020, 1, "EventDefaultShot");
        Check(Step(separateReads, 1.5, 3022, 2, "EventVarDecisionRefIsConsultingWithTheVar").Next == null &&
            separateReads.ObserveAfterGoalDetails(new MatchSnapshot(3025, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(3, 3024, "EventGoalScored", team: "Home") }), 2, false, _ => true).Next == null,
            "Consultation in a separate scoreless read must hold an emerging goal from the same attempt.");
        Check(separateReads.Observe(new MatchSnapshot(3033, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(4, 3033, "EventVarResultRefIsGoal") }), 3, false, _ => true).Next?.Scene ==
            CommentaryScene.VarGoalConfirmed, "The decision releases the three-read review once.");

        foreach (var intervention in new[] { "EventDefaultShot", "EventVarPreDecisionWasFoulInTheBox" })
        {
            var otherAttempt = new MatchCommentary();
            Step(otherAttempt, 1, 3040, 1, "EventDefaultShot");
            Step(otherAttempt, 1.5, 3042, 2, "EventVarDecisionRefIsConsultingWithTheVar");
            Step(otherAttempt, 1.7, 3044, 3, intervention);
            var confirmed = new MatchSnapshot(3047, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(4, 3047, "EventGoalScored", team: "Home") });
            Check(otherAttempt.ObserveAfterGoalDetails(confirmed, 2, false, _ => true).Next?.Scene ==
                CommentaryScene.ShotGoalSequence,
                "An independent shot or a clarified penalty must release an untyped consultation.");
        }

        foreach (var haveFirstKick in new[] { false, true })
        {
            var consecutiveShots = new MatchCommentary();
            Step(consecutiveShots, 1, 3050, 10, haveFirstKick ? "EventDefaultShot" : "EventGoalScored");
            Step(consecutiveShots, 1.5, 3051, 11, "EventVarDecisionRefIsConsultingWithTheVar");
            consecutiveShots.Observe(new MatchSnapshot(3052, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(12, haveFirstKick ? 3050 : 3052, "EventDefaultShot") }), 1.7, false, _ => true);
            var nextGoal = new MatchSnapshot(3054, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(13, 3054, "EventGoalScored", team: "Home") });
            Check(consecutiveShots.ObserveAfterGoalDetails(nextGoal, 2, false, _ => true).Next?.Scene ==
                CommentaryScene.ShotGoalSequence,
                $"The independent shot after consultation must announce its goal (previous kick received: {haveFirstKick}).");
        }

        var lateKick = new MatchCommentary();
        Step(lateKick, 1, 3060, 8, "EventGoalScored");
        Step(lateKick, 1.5, 3061, 9, "EventVarDecisionRefIsConsultingWithTheVar");
        var originalLateKick = new MatchSnapshot(3062, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(7, 3059, "EventDefaultShot") });
        lateKick.Observe(originalLateKick, 1.7, false, _ => true);
        Check(lateKick.ObserveAfterGoalDetails(new MatchSnapshot(3063, 0, 1, MatchMode.Highlights,
                Array.Empty<MatchSignal>()), 2, false, _ => true).Next == null,
            "The preceding kick arriving late cannot release review of its own goal.");
        Check(lateKick.Observe(new MatchSnapshot(3063, 0, 1, MatchMode.Replay,
            Array.Empty<MatchSignal>()), 2.5, false, _ => true).Next == null,
            "Replay must not confirm the unresolved last attempt.");
        Step(lateKick, 3, 3070, 10, "EventDefaultShot", away: 1);
        Check(lateKick.ObserveAfterGoalDetails(new MatchSnapshot(3074, 1, 1, MatchMode.Highlights,
                new[] { new MatchSignal(11, 3074, "EventGoalScored", team: "Home") }), 3.5, false, _ => true).Next?.Scene ==
            CommentaryScene.ShotGoalSequence, "A fresh live shot after replay releases the old consultation.");

        var backToBackVerdicts = new MatchCommentary();
        Step(backToBackVerdicts, 1, 3100, 1, "EventVarResultFoulNotInTheBox");
        Step(backToBackVerdicts, 2, 3105, 2, "EventFoulPush");
        Check(Step(backToBackVerdicts, 3, 3110, 3, "EventVarResultRefIsPenalty").Next?.Scene == CommentaryScene.VarPenaltyConfirmed,
            "A real intervening foul also separates two decisions that arrive without reason signals.");

        var longReview = new MatchCommentary();
        Step(longReview, 1, 3200, 1, "EventVarPreDecisionWasItOffside");
        Check(Step(longReview, 6, 3310, 2, "EventVarPreDecisionWasItOffside").Next == null &&
            Step(longReview, 7, 3320, 3, "EventVarResultRefIsNotGoalOffside").Next?.Scene == CommentaryScene.VarGoalOverturnedOffside,
            "The same review stays open while play remains stopped, even beyond a numeric time window.");

        foreach (var directKick in new[] { "EventShotFreeKick", "EventShotFromDistanceFreeKick", "EventShotFromAngleFreeKick" })
        {
            var shots = new MatchCommentary();
            Step(shots, 1, 410, 1, "EventDefaultShot");
            var firstSave = Step(shots, 1.5, 412, 2, "EventGoalkeeperHeld").Next;
            Check(firstSave?.ShotAttempt == (1, 410), "The save must belong to the first shot.");
            shots.MarkPlaybackStarted(firstSave, 1.5);
            Check(Step(shots, 2, 414, 3, directKick).Next == null, "The direct free kick must be silent.");
            var secondSave = Step(shots, 2.5, 416, 4, "EventGoalkeeperHeld").Next;
            Check(secondSave?.ShotAttempt == (3, 414), "A direct free kick must have its own shot result.");
        }
        foreach (var (shotClock, goalClock) in new[] { (431, 434), (3097, 3100) })
        {
            var sequence = new MatchCommentary();
            var kick = sequence.Observe(new MatchSnapshot(shotClock, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, shotClock, "EventDefaultShot") }), 1, false, _ => true);
            Check(kick.Next == null, "Replay: the kick must not speak before the result.");
            var goal = sequence.ObserveAfterGoalDetails(new MatchSnapshot(goalClock, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, goalClock, "EventGoalScored") }), 1.55, false, _ => true);
            Check(goal.Next?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence,
                "Replay: the confirmed goal must speak as the first line.");
        }

        foreach (var marker in new[] { "EventGoalScored", "EventFirstEverGoalForClub" })
        foreach (var (mode, score, signalClock, verdict, shouldSpeak) in new[]
        {
            (MatchMode.Idle, 1, 3143, "", true),
            (MatchMode.Idle, 1, 3143, "EventVarPreDecisionWasItAGoal", false),
            (MatchMode.Idle, 1, 3143, "EventGoalDisallowed", false),
            (MatchMode.Idle, 0, 3143, "", false),
            (MatchMode.Idle, 2, 3143, "", false),
            (MatchMode.Idle, 1, 3100, "", false),
            (MatchMode.Idle, 1, 3160, "", false),
            (MatchMode.Replay, 1, 3143, "", false),
        })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3140, 1, "EventDefaultShot");
            var signals = new List<MatchSignal> { new(2, signalClock, marker) };
            if (verdict.Length > 0)
                signals.Add(new MatchSignal(3, 3143, verdict));
            var boundary = new MatchSnapshot(3160, score, 0, mode, signals.ToArray());
            var result = sequence.Observe(boundary, 1.5, false, _ => true).Next;
            Check((result?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence) == shouldSpeak,
                $"First result at boundary: {mode} {score} {signalClock} {marker} {verdict}");
            if (shouldSpeak)
                Check(sequence.Observe(boundary, 2, false, _ => true).Next == null, "The boundary result plays only once.");
        }

        foreach (var (firstCode, marker, waitOnePoll, team, expected) in new[]
        {
            ("EventTakePenalty", "EventGoalScored", false, "Home", true),
            ("EventDefaultShot", "EventGoalScored", true, "Home", true),
            ("EventDefaultShot", "EventFirstEverGoalForClub", true, "Home", true),
            ("EventTakePenalty", "EventFirstEverGoalForClub", true, "Home", false),
            ("EventDefaultShot", "EventGoalScored", true, "Away", false),
        })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3140, 1, firstCode);
            if (waitOnePoll)
                sequence.Observe(new MatchSnapshot(3150, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()),
                    1.5, false, _ => true);
            var resultFrame = new MatchSnapshot(3160, 1, 0, MatchMode.Idle,
                new[] { new MatchSignal(2, 3143, marker, team: team) });
            var result = sequence.Observe(resultFrame, 1.7, false, _ => true).Next;
            Check((result?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence or CommentaryScene.PenaltyGoal) == expected,
                $"Delayed boundary result: {firstCode} {marker} {waitOnePoll} {team}");
        }

        foreach (var (firstIdle, secondIdleClock, time, expected) in new[]
        {
            ("", 3160, 1.7, true),
            ("EventGoalDisallowed", 3160, 1.7, false),
            ("EventVarResultRefIsNotGoalOffside", 3160, 1.7, false),
            ("EventVarPreDecisionWasItAGoal", 3160, 1.7, false),
            ("", 3400, 1.7, false),
            ("", 3160, 20d, false),
        })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3140, 1, "EventDefaultShot");
            var intervening = firstIdle.Length == 0 ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(2, 3144, firstIdle) };
            sequence.Observe(new MatchSnapshot(3150, 1, 0, MatchMode.Idle, intervening), 1.5, false, _ => true);
            var resultFrame = new MatchSnapshot(secondIdleClock, 1, 0, MatchMode.Idle,
                new[] { new MatchSignal(3, 3143, "EventGoalScored", team: "Home") });
            var result = sequence.Observe(resultFrame, time, false, _ => true).Next;
            Check((result?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence) == expected,
                $"A delayed event only belongs to the just-ended, valid highlight: {firstIdle} {secondIdleClock} {time}");
        }

        var wrongSide = new MatchCommentary();
        Step(wrongSide, 1, 3140, 1, "EventDefaultShot");
        var wrongScore = new MatchSnapshot(3143, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(2, 3143, "EventGoalScored", team: "Home") });
        var beforeCut = wrongSide.Observe(wrongScore, 1.5, false, _ => true).Next;
        var afterCut = wrongSide.Observe(new MatchSnapshot(3145, 0, 1, MatchMode.Idle,
            Array.Empty<MatchSignal>()), 1.52, false, _ => true).Next;
        Check(beforeCut == null && afterCut == null,
            "A rapid cut must not publish a held goal on the opposite team's score change.");

        var correctedScore = new MatchCommentary();
        Step(correctedScore, 1, 3140, 1, "EventDefaultShot");
        var provisional = new MatchSnapshot(3143, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 3143, "EventGoalScored", team: "Home") });
        Check(correctedScore.Observe(provisional, 1.5, false, _ => true).Next == null &&
            correctedScore.WaitingForGoalDetails(1.5), "The correctly attributed goal must enter the details wait.");
        var corrected = new MatchSnapshot(3145, 0, 1, MatchMode.Idle, Array.Empty<MatchSignal>());
        Check(correctedScore.Observe(corrected, 1.52, false, _ => true).Next == null,
            "A revised scoreboard must invalidate an already held goal even when the total is unchanged.");

        foreach (var mode in new[] { MatchMode.Highlights, MatchMode.Idle })
        foreach (var verdict in new[] { "EventVarResultRefIsGoal", "EventVarResultRefIsNotGoalOffside" })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3140, 1, "EventDefaultShot");
            var reviewed = new MatchSnapshot(3143, 1, 0, mode, new[]
            {
                new MatchSignal(2, 3143, "EventVarDecisionRefIsConsultingWithTheVar"),
                new MatchSignal(3, 3143, "EventGoalScored", team: "Home"),
            });
            var atReview = sequence.ObserveAfterGoalDetails(reviewed, 1.5, false, _ => true).Next;
            Check(atReview == null &&
                sequence.Observe(reviewed, 2, false, _ => true).Next == null,
                "A generic consultation at the goal waits for a verdict even if the score changed.");
            var isGoal = verdict == "EventVarResultRefIsGoal";
            var result = new MatchSnapshot(3170, isGoal ? 1 : 0, 0, MatchMode.Idle,
                new[] { new MatchSignal(4, 3160, verdict) });
            Check(sequence.Observe(result, 2.3, false, _ => true).Next?.Scene ==
                (isGoal ? CommentaryScene.VarGoalConfirmed : CommentaryScene.VarGoalOverturnedOffside),
                "Only the confirmed video verdict should follow a generic consultation.");
        }

        var fixedMatch = new MatchCommentary();
        var reentry = new MatchCommentary();
        var activeRepetition = new PlaybackRepetition();
        var oldSpeech = new SpokenLine(SpokenLine.TextKey("这球被挡住了。"));
        activeRepetition.Played("blockedshot", "blocked.wav", oldSpeech);
        activeRepetition.BeginMatch();
        activeRepetition.Played("blockedshot", "blocked.wav", oldSpeech);
        var sessionBudget = new MatchStreamingBudget(0.15m);
        Check(sessionBudget.TryReserve(50), "The first match entry must spend part of its budget.");
        var beforeReentry = new MatchSnapshot(220, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 220, "EventGoalkeeperHeld") });
        Check(reentry.Observe(beforeReentry, 1, false, _ => true).Next?.Scene == CommentaryScene.HeldSave,
            "The first entry must consume the event before minute one.");
        void ResetPresentation()
        {
            activeRepetition.BeginMatch();
            sessionBudget = new MatchStreamingBudget(0.15m);
        }
        reentry.ResetAfterExit(true, ResetPresentation);
        reentry.ResetAfterExit(null, ResetPresentation);
        Check(sessionBudget.Used == 50 && activeRepetition.SentenceCount(oldSpeech) == 1 &&
            reentry.Observe(beforeReentry, 1.5, false, _ => true).Next == null,
            "A missing view during a match or an unknown game state must not reset the entry.");
        reentry.ResetAfterExit(false, ResetPresentation);
        Check(sessionBudget.Used == 0 && activeRepetition.SentenceCount(oldSpeech) == 0 &&
            activeRepetition.CompletedMatches == 2 &&
            reentry.Observe(beforeReentry, 2, false, _ => true).Next?.Scene == CommentaryScene.HeldSave,
            "A confirmed exit before minute one must reset budget, speech counts and event history together.");

        var signoff = CommentaryScene.FullTimeSignoff;
        Check(MatchCommentary.KeepClosing(signoff, true, 41, 0) &&
            MatchCommentary.KeepClosing(CommentaryScene.FullTimeAwayOneGoalWin, true, 41, 41) &&
            !MatchCommentary.KeepClosing(signoff, false, 41, 0) &&
            !MatchCommentary.KeepClosing(signoff, true, 41, 42) &&
            !MatchCommentary.KeepClosing(CommentaryScene.Cross, true, 41, 0),
            "Only closing audio in the same match may survive a disappearing view.");
        var delivery = new MatchCommentary();
        var cross = Step(delivery, 1, 400, 1, "EventCrossIt").Next;
        Check(cross != null, "Expected cross.");
        delivery.MarkPlaybackStarted(cross, 1);
        Check(Step(delivery, 4.75, 450, 2, "EventRestartCorner").Next == null,
            "A corner after a cross must respect the ordinary interval.");
        var passOnAir = Step(fixedMatch, 1, 400, 1, "EventPassShortLeft").Next;
        Check(passOnAir?.Scene == CommentaryScene.LeftPass, "Expected a fixed ordinary pass.");
        fixedMatch.MarkPlaybackStarted(passOnAir, 1);
        var shotOverPass = fixedMatch.Observe(new MatchSnapshot(460, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 460, "EventShotHitsPost") }), 2, true, _ => true).Next;
        Check(shotOverPass?.Scene == CommentaryScene.Woodwork && shotOverPass.LiveLine == null,
            "A fixed shot result must be able to take over an ordinary pass.");
        var ordinaryIntercept = Step(fixedMatch, 3, 500, 3, "EventGoodIntercept").Next;
        Check(ordinaryIntercept == null, "A downgraded interception must respect the existing ordinary gap.");

        var reasons = new List<string>();
        var queuedTrends = new List<CommentaryScene>();
        var match = new MatchCommentary((_, reason) => reasons.Add(reason),
            reportTrendQueued: cue => queuedTrends.Add(cue.Scene));
        var busy = new CommentaryCue(CommentaryScene.Goal, "busy", 390, 0.9);
        Step(match, 1.6, 400, 1, "EventPressurePaysOff", busy);
        Step(match, 1.8, 401, 2, "EventSittingBack", busy);
        Check(queuedTrends.Count == 2 && queuedTrends[1] == CommentaryScene.SittingBack,
            "The log must distinguish two queued trends from a line that was never queued.");
        var pressure = Step(match, 2, 402).Next;
        Check(pressure?.Scene == CommentaryScene.SittingBack, "Expected the higher-tier tactical observation.");
        match.MarkPlaybackStarted(pressure, 2);
        Check(Step(match, 2.5, 403).Next == null && reasons.Contains("开播前：走势播报间隔未到（0.500 / 18 秒）"),
            "An already queued state-of-play line must respect its interval.");
        var clearance = Step(match, 2.6, 404, 3, "EventHeadClear").Next;
        Check(clearance?.Scene == CommentaryScene.HeadedClearance,
            "A recently started trend must not consume a routine playback opportunity.");
        match.MarkPlaybackStarted(clearance, 2.6);
        Check(Step(match, 19.99, 440, 7, "EventSittingBack").Next == null &&
            Step(match, 20, 441, 8, "EventSittingBack").Next?.Scene == CommentaryScene.SittingBack,
            "State-of-play lines are admitted at eighteen seconds.");
        Check(Step(match, 20.59, 450, 4, "EventPassShortLeft").Next == null &&
            reasons.Contains("入队前：日常播报间隔未到（17.990 / 18 秒）") &&
            Step(match, 20.6, 451, 5, "EventPassShortLeft").Next?.Scene == CommentaryScene.LeftPass,
            "Routine passes are admitted at eighteen seconds.");
        var freshPass = Step(match, 26, 480, 6, "EventPassShortForward").Next;
        Check(freshPass?.Scene == CommentaryScene.ForwardPass, "A routine cue is available for the second direction.");
        match.MarkPlaybackStarted(freshPass, 26);

        foreach (var missing in new[] { true, false })
        {
            match = new MatchCommentary();
            CommentaryCue ShotTrend(int index, double time, bool hasAudio, bool busyNow = false) =>
                match.Observe(new MatchSnapshot(400 + index * 40, 0, 0, MatchMode.Highlights,
                    new[] { new MatchSignal(index, 400 + index * 40, "EventDefaultShot", team: "Home") }),
                    time, busyNow, cue => hasAudio && cue.Scene == CommentaryScene.RepeatedChances, busyNow ? busy : null).Next;
            ShotTrend(1, 1, !missing);
            ShotTrend(2, 2, !missing);
            Check(ShotTrend(3, 3, !missing, busyNow: !missing) == null, "The first trend must remain unplayed.");
            var laterTrend = ShotTrend(4, 8, true);
            Check(laterTrend?.Scene == CommentaryScene.RepeatedChances && laterTrend.Clock == 560,
                "A missing or expired trend must not consume the later opportunity.");
            match.MarkPlaybackStarted(laterTrend, 8);
            Check(ShotTrend(5, 30, true) == null, "An actually played trend still uses its same-type match-clock spacing.");
        }

        foreach (var trendHasAudio in new[] { false, true })
        {
            match = new MatchCommentary();
            CommentaryCue Pass(int index, double time, string team = "Home") =>
                match.Observe(new MatchSnapshot(2000 + 12 * index, 0, 0, MatchMode.Highlights,
                    new[] { new MatchSignal(index, 2000 + 12 * index, "EventPassShortForward", team: team) }),
                    time, false, cue => trendHasAudio || cue.Scene != CommentaryScene.PassingSequence).Next;
            for (var index = 0; index < 6; index++)
            {
                Pass(index, index);
                Step(match, index + 0.5, 2000 + 12 * index);
            }
            Pass(6, 6.8);
            var sequence = Pass(7, 7);
            if (trendHasAudio)
            {
                Check(sequence?.Scene == CommentaryScene.PassingSequence, "A verified chain must select the trend.");
                match.MarkPlaybackStarted(sequence, 7);
                Check(Step(match, 7.5, 2084).Next == null, "The playing summary covers only its actual earlier passes.");
            }
            else
            {
                Check(Step(match, 7.5, 2084).Next?.Scene == CommentaryScene.ForwardPass,
                    "An unheard trend must leave its ordinary pass available.");
                Step(match, 7.6, 2084);
            }
            Check(Pass(8, 8, "Away") == null && Step(match, 8.5, 2096).Next?.Scene == CommentaryScene.ForwardPass,
                "An independent pass must not be affected by the former global silence.");
        }
        match = new MatchCommentary();
        for (var index = 0; index < 8; index++)
        {
            var clock = 2000 + index * 12;
            match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(index, clock, "EventPassShortForward", team: "Home") }),
                index, true, cue => cue.Scene == CommentaryScene.PassingSequence, busy);
        }
        Check(match.Observe(new MatchSnapshot(2086, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(8, 2086, "EventDefaultShot", team: "Home") }),
            7.5, false, cue => cue.Scene == CommentaryScene.PassingSequence).Next == null,
            "A summary must not start after an unspoken same-team shot has ended the build-up.");

        match = new MatchCommentary();
        CommentaryCue SummaryPass(int index, int clock, double time, bool isBusy = false) =>
            match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(index, clock, "EventPassShortForward", team: "Home") }),
                time, isBusy, cue => cue.Scene == CommentaryScene.PassingSequence, isBusy ? busy : null).Next;
        for (var index = 0; index < 8; index++)
            SummaryPass(index, 2000 + index * 12, index, isBusy: true);
        SummaryPass(8, 2096, 7.5, isBusy: true);
        var delayedSummary = Step(match, 8, 2096).Next;
        Check(delayedSummary?.Scene == CommentaryScene.PassingSequence, "The delayed summary should still be valid.");
        match.MarkPlaybackStarted(delayedSummary, 8);
        var nextPassClocks = new[] { 2160, 2230, 2300, 2370, 2430, 2460 };
        for (var index = 0; index < nextPassClocks.Length; index++)
            Check(SummaryPass(9 + index, nextPassClocks[index], 28 + index) == null,
                "Passes covered by the old summary cannot count towards the next summary.");
        Check(SummaryPass(15, 2480, 34)?.Scene == CommentaryScene.PassingSequence,
            "The pass received before the delayed opening still belongs to the next eight.");

        match = new MatchCommentary();
        Step(match, 1, 18303, 1, "EventRestartCorner");
        Step(match, 8, 18422, 2, "EventOneTwoPass");
        Step(match, 10, 18450, 3, "EventCrossLowNearPostFromLeftFirstTime");
        Check(Step(match, 11, 18453, 4, "EventPlayersRaceForLongBall").Next?.Scene != CommentaryScene.CornerTaken,
            "An award without delivery cannot turn later open play into a corner.");
        Step(match, 21, 18600, 5, "EventRestartCorner");
        Step(match, 22, 18608, 6, "EventTakeCorner");
        Check(Step(match, 23, 18610, 7, "EventPlayersRaceForLongBall").Next?.Scene == CommentaryScene.CornerTaken,
            "A real delivery must still be called.");
        foreach (var nextPhase in new[] { "EventRestartThrowIn", "EventPassBackToKeeper" })
        {
            match = new MatchCommentary();
            Step(match, 1, 400, 1, "EventTakeCorner");
            Step(match, 1.5, 408, 2, nextPhase);
            Check(Step(match, 2, 413, 3, "EventPlayersRaceForLongBall").Next?.Scene == CommentaryScene.LongBallChase,
                $"A new phase ({nextPhase}) must clear corner context even inside the old clock window.");
        }

        var attack = new MatchCommentary();
        var attackChoice = attack.Observe(new MatchSnapshot(700, 0, 0, MatchMode.Highlights,
            new[]
            {
                new MatchSignal(1, 700, "EventPassShortLeft", team: "Home"),
                new MatchSignal(2, 700, "EventInLeftAttack", team: "Home")
            }), 1, false, _ => true).Next;
        Check(attackChoice?.Scene == CommentaryScene.DangerousAttack &&
            Step(attack, 1.5, 700).Next == null,
            "The same attacking action must not leave a routine pass queued behind its warning.");
        foreach (var attackTeam in new[] { "Home", "Away" })
        {
            attack = new MatchCommentary();
            var firstFrame = attack.Observe(new MatchSnapshot(4473, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, 4473, "EventAttemptPassFloor", team: "Home") }), 1, false, _ => true).Next;
            var followingFrame = attack.Observe(new MatchSnapshot(4475, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 4475, "EventInLeftAttack", team: attackTeam) }), 1.25, false, _ => true).Next;
            Check(firstFrame == null && followingFrame?.Scene == CommentaryScene.DangerousAttack &&
                (Step(attack, 1.5, 4475).Next?.Scene == CommentaryScene.ShortPass) == (attackTeam == "Away"),
                "A brief wait should prevent a fragment of the same attack while keeping an unrelated pass eligible.");
        }
        foreach (var possessionChange in new[] { "EventPassShortRight", "EventPickUpFreeBall",
            "EventRunPastOpponentWithPace", "EventGoalkeeperThrowPass", "EventGoalkeeperHeld",
            "EventGoodSaveHeld", "EventGoalieCatchBall" })
        {
            attack = new MatchCommentary();
            var separateAttacks = new MatchSnapshot(702, 0, 0, MatchMode.Highlights,
                new[]
                {
                    new MatchSignal(1, 700, "EventPassShortLeft", team: "Home"),
                    new MatchSignal(2, 701, possessionChange, team: "Away"),
                    new MatchSignal(3, 702, "EventInLeftAttack", team: "Home")
                });
            var remaining = new[] { attack.Observe(separateAttacks, 1, false, _ => true).Next?.Scene,
                Step(attack, 1.5, 702).Next?.Scene, Step(attack, 1.6, 702).Next?.Scene };
            Check(Array.IndexOf(remaining, CommentaryScene.LeftPass) >= 0,
                $"The possession change {possessionChange} must prevent merging two attacks by the same team.");
        }
        foreach (var available in new[] { false, true })
        {
            var move = new MatchCommentary();
            var pass = new MatchSnapshot(19341, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, 19341, "EventOneTwoPass", team: "Home") });
            var interception = new MatchSnapshot(19342, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 19342, "EventGoodIntercept", team: "Away") });
            Check(move.Observe(pass, 1, false, _ => true).Next == null, "Allow the brief follow-up window.");
            var outcome = move.Observe(interception, 1.25, false, cue => available).Next;
            var follow = Step(move, 1.5, 19342).Next;
            Check(available ? outcome?.Scene == CommentaryScene.PassInterceptedSequence && follow == null :
                outcome == null && follow?.Scene == CommentaryScene.OneTwoPass,
                "A confirmed interception of the same pass should replace it only if it can speak.");
        }
        var separateInterception = new MatchCommentary();
        separateInterception.Observe(new MatchSnapshot(19341, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 19341, "EventOneTwoPass", team: "Home") }), 1, false, _ => true);
        var newAction = new MatchSnapshot(19343, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(2, 19342, "EventRunPastOpponentWithPace", team: "Home"),
            new MatchSignal(3, 19343, "EventGoodIntercept", team: "Away")
        });
        separateInterception.Observe(newAction, 1.25, false, cue => cue.Scene != CommentaryScene.RunAtPace);
        Check(Step(separateInterception, 1.5, 19343).Next?.Scene == CommentaryScene.OneTwoPass,
            "An independent dribble between the pass and interception must break the link.");

        // The match log records a shot at 3140, a goal milestone at 3143, then a cut.
        // It did not record the scoreboard. Exercise both a confirmed and an unchanged score.
        foreach (var confirmed in new[] { true, false })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3134);
            var kick = Step(sequence, 2, 3140, 1, "EventDefaultShot").Next;
            if (kick != null) sequence.MarkPlaybackStarted(kick, 2);
            var marker = new MatchSnapshot(3143, confirmed ? 1 : 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 3143, "EventFirstEverGoalForClub") });
            var heard = sequence.Observe(marker, 2.2, false, _ => true).Next ??
                sequence.Observe(marker, 2.8, false, _ => true).Next;
            Check((heard?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence) == confirmed,
                "A live goal milestone after a shot needs a scoreboard change to announce the result.");
        }

        foreach (var verdict in new[] { "", "EventVarResultRefIsGoal", "EventVarResultRefIsNotGoalOffside" })
        {
            var sequence = new MatchCommentary();
            Step(sequence, 1, 3134);
            Step(sequence, 2, 3140, 1, "EventDefaultShot");
            Step(sequence, 2.2, 3143, 2, "EventFirstEverGoalForClub");
            MatchSnapshot Cut(int score, params MatchSignal[] signals) =>
                new(3223, score, 0, MatchMode.Idle, signals);
            var checking = verdict.Length == 0 ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(3, 3150, "EventVarPreDecisionWasItAGoal") };
            var beforeVerdict = sequence.Observe(Cut(0, checking), 2.4, false, _ => true).Next;
            Check(beforeVerdict == null || beforeVerdict.Scene == CommentaryScene.VarPreReview, "Do not anticipate the result.");
            var decision = verdict.Length == 0 ? Array.Empty<MatchSignal>() : new[] { new MatchSignal(4, 3200, verdict) };
            var result = sequence.Observe(Cut(verdict.EndsWith("Offside") ? 0 : 1, decision), 2.8, false, _ => true).Next;
            Check(verdict switch
            {
                "" => result?.Scene is CommentaryScene.Goal or CommentaryScene.ShotGoalSequence,
                "EventVarResultRefIsGoal" => result?.Scene == CommentaryScene.VarGoalConfirmed,
                _ => result?.Scene == CommentaryScene.VarGoalOverturnedOffside
            }, "A delayed scoreboard and review verdict must survive the cut: " + verdict);
        }

        var header = new MatchCommentary();
        Check(Step(header, 1, 1500, 1, "EventShotHeader").Next == null, "The header must wait for its result.");
        var headerResult = header.Observe(new MatchSnapshot(1504, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 1504, "EventHeaderOver"), new MatchSignal(3, 1504, "EventRestartGoalKick") }),
            1.5, false, _ => true).Next;
        Check(headerResult?.Scene == CommentaryScene.ShotMissSequence && headerResult.Source == "EventHeaderOver" &&
            headerResult.AudioPosition == "shotmisssequence/high" &&
            AdaptiveSceneDescription.Describe(headerResult.Scene, headerResult.AudioPosition).Contains("高出横梁"),
            "Replay: the header over must speak before the goal kick.");
        Check(Step(new MatchCommentary(), 1, 400, 1, "EventShotMadeSure").Next == null,
            "An unknown shot event must not guess the result.");

        var missingResults = new List<CommentaryCue>();
        var withoutClips = new MatchCommentary(reportMissing: missingResults.Add);
        Check(Step(withoutClips, 1, 3140, 1, "EventDefaultShot").Next == null,
            "Silence before the outcome needs no kick recording.");
        withoutClips.Observe(new MatchSnapshot(3143, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 3143, "EventShotHitsPost") }), 2, false, _ => false);
        Check(missingResults.Exists(cue => cue.Scene == CommentaryScene.Woodwork), "Missing results use ordinary replenishment.");

        {
            match = new MatchCommentary();
            Check(Step(match, 1, 8310, 1, "EventDefaultShot").Next == null &&
                Step(match, 1.5, 8310).Next == null, "The kick alone must stay silent.");
            var result = Step(match, 2, 8315, 2, "EventShotHitsPost").Next;
            Check(result?.Scene == CommentaryScene.Woodwork, "The post is the first spoken result.");
            match.MarkPlaybackStarted(result, 2);

            var rebound = match.Observe(new MatchSnapshot(8317, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(3, 8316, "EventDefaultShot"), new MatchSignal(4, 8317, "EventShotHitsPost") }), 3, false, _ => true).Next;
            Check(rebound?.Scene == CommentaryScene.Woodwork, "A separate rebound may still be called.");

            match = new MatchCommentary();
            Step(match, 1, 19799, 1, "EventGoalScored", away: 1);
            Step(match, 1.05, 19799, away: 1);
            Step(match, 1.2, 19803, 2, "EventVarPreDecisionWasItAGoal", away: 1);
            var verdict = Step(match, 2, 19825, 3, "EventVarResultRefIsGoal", away: 1).Next;
            Check(verdict?.Scene == CommentaryScene.VarGoalConfirmed && verdict.LiveLine == null,
                "The video verdict must play its own line without pretending there was a second kick.");

        }

        foreach (var confirmed in new[] { false, true })
        foreach (var alreadySpoken in new[] { false, true })
        {
            match = new MatchCommentary();
            Step(match, 1, 400, 1, "EventGoalScored", away: 1);
            if (alreadySpoken)
            {
                var goal = Step(match, 1.06, 400, away: 1).Next;
                Check(goal?.Scene == CommentaryScene.Goal, "The goal must have started in this test.");
                Check(goal.SignalIndex == 1, "The original goal broadcast must retain the confirmed event identity.");
                match.MarkPlaybackStarted(goal, 1.06);
            }
            Step(match, 1.2, 404, 2, "EventVarPreDecisionWasItOffside", away: 1);
            var code = confirmed ? "EventVarResultRefIsGoal" : "EventVarResultRefIsNotGoalOffside";
            var expected = confirmed ? CommentaryScene.VarGoalConfirmed : CommentaryScene.VarGoalOverturnedOffside;
            var score = confirmed ? 1 : 0;
            var verdict = Step(match, 2, 425, 3, code, away: score).Next;
            Check(verdict?.Scene == expected && verdict.LiveLine == null, "Only the referee verdict belongs to this moment.");
            match.MarkPlaybackStarted(verdict, 2);
            var duplicate = Step(match, 2.4, 425, 4, code, away: score).Next;
            var extra = Step(match, 3, 430, away: score).Next;
            Check(duplicate == null && extra == null,
                $"Repeated referee signals may not reopen the verdict or goal ({confirmed}/{alreadySpoken}: {duplicate?.Scene}/{extra?.Scene}).");
            var restart = Step(match, 6, 480, 5, "EventKickOff", away: score).Next;
            Check(restart?.Scene == (confirmed ? CommentaryScene.RestartOneNil : (CommentaryScene?)null),
                "The subsequent restart must use the finalized score.");
        }

        match = new MatchCommentary();
        Console.WriteLine("Playback policy: checked the latest corner, repeated shot and video-review patterns and both real-time frequency gates.");
    }

    private static void CheckPendingLifetimes()
    {
        foreach (var (scene, seconds) in new[]
        {
            (CommentaryScene.GoalkeeperDistribution, 1.0), (CommentaryScene.ShortPass, 1.0),
            (CommentaryScene.Cross, 1.0), (CommentaryScene.PassingSequence, 1.0),
            (CommentaryScene.ThrowInTaken, 1.25), (CommentaryScene.PassRunsOutForGoalKick, 1.25),
            (CommentaryScene.GoalCelebration, 4.0),
            (CommentaryScene.GreatSave, 4.0), (CommentaryScene.PassDownLine, 1.0),
            (CommentaryScene.Kickoff, 4.0), (CommentaryScene.RecentForm, 15.0),
        })
        {
            var cue = new CommentaryCue(scene, "test", 4100, 10);
            Check(!MatchCommentary.HasExpired(cue, 10 + seconds) &&
                MatchCommentary.HasExpired(cue, 10 + seconds + 0.001),
                $"{scene} should expire only after its {seconds}-second pending lifetime.");
        }

        foreach (var scene in new[] { CommentaryScene.MatchIntroduction, CommentaryScene.FullTimeSignoff, CommentaryScene.TrophyLift })
            Check(!MatchCommentary.HasExpired(new CommentaryCue(scene, "test", 0, 10), 60),
                $"{scene} should keep its existing phase-based handling.");

        var match = new MatchCommentary();
        var distribution = new MatchSnapshot(4100, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(306, 4100, "EventGoalkeeperThrowPass", team: "Home") });
        var forward = new MatchSnapshot(4116, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(307, 4116, "EventPassShortForward", team: "Home") });
        Check(match.Observe(distribution, 10, true, _ => true).Next == null &&
            match.Observe(forward, 12.7, true, _ => true).Next == null &&
            Step(match, 13.2, 4116).Next?.Scene == CommentaryScene.ForwardPass,
            "An expired goalkeeper distribution must give way to the fresh pass after the previous line finishes.");

        foreach (var (wait, expected) in new[] { (0.9, (CommentaryScene?)CommentaryScene.PassDownLine), (1.001, null) })
        {
            var alongLine = new MatchCommentary();
            var frame = new MatchSnapshot(4100, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(308, 4100, "EventPassBallDownLine", team: "Home") });
            Check(alongLine.Observe(frame, 10, true, _ => true).Next == null &&
                Step(alongLine, 10 + wait, 4101).Next?.Scene == expected,
                "A pass down the line may open within one second, and must be dropped once it expires.");
        }
    }

    private static void CheckConfiguredIntervals()
    {
        var path = Path.GetTempFileName();
        try
        {
            var skips = new List<string>();
            var match = new MatchCommentary((_, reason) => skips.Add(reason));
            void Load(string json)
            {
                File.WriteAllText(path, json);
                var config = PluginConfiguration.Load(path);
                match.SetPlaybackIntervals(config.RoutineCommentaryIntervalSeconds, config.StateOfPlayIntervalSeconds,
                    config.TacticalAnalysisIntervalSeconds);
            }
            Load("""{"routineCommentaryIntervalSeconds":30,"stateOfPlayIntervalSeconds":45}""");
            var first = Step(match, 1, 400, 1, "EventPassShortLeft").Next;
            match.MarkPlaybackStarted(first, 1);
            Check(Step(match, 2, 450, 2, "EventShotHitsPost").Next?.Scene == CommentaryScene.Woodwork,
                "A highlight must remain available during the configured routine gap.");
            Check(Step(match, 30.99, 500, 3, "EventPassShortLeft").Next == null &&
                Step(match, 31, 501, 4, "EventPassShortLeft").Next != null, "Configured routine interval must be 30 seconds.");
            var trend = Step(match, 32, 520, 5, "EventSittingBack").Next;
            match.MarkPlaybackStarted(trend, 32);
            Check(match.CanQueueTactical(33), "A fixed trend must not postpone tactical analysis.");
            Check(Step(match, 76.99, 600, 6, "EventSittingBack").Next == null &&
                Step(match, 77, 601, 7, "EventSittingBack").Next != null, "Configured trend interval must be 45 seconds.");
            Load("""{"stateOfPlayIntervalSeconds":50.5}""");
            var routine = Step(match, 78, 640, 8, "EventPassShortLeft").Next;
            match.MarkPlaybackStarted(routine, 78);
            Check(Step(match, 95.99, 680, 9, "EventPassShortLeft").Next == null &&
                Step(match, 96, 681, 10, "EventPassShortLeft").Next != null, "A missing routine interval must restore 18 seconds.");
            Load("""{"routineCommentaryIntervalSeconds":0,"stateOfPlayIntervalSeconds":0}""");
            foreach (var json in new[] { """{"stateOfPlayIntervalSeconds":-1}""", """{"routineCommentaryIntervalSeconds":"oops"}""",
                """{"stateOfPlayIntervalSeconds":null}""", """{"routineCommentaryIntervalSeconds":1e400}""" })
            {
                try { Load(json); }
                catch (InvalidDataException) { continue; }
                throw new Exception("Invalid playback interval accepted.");
            }
            var afterReload = Step(match, 100, 730, 11, "EventPassShortForward").Next;
            Check(afterReload != null, "Expected an ordinary line after reload.");
            match.MarkPlaybackStarted(afterReload, 100);
            Check(Step(match, 102, 820, 12, "EventHeadClear").Next != null,
                "A rejected reload must preserve the zero routine interval. " + string.Join(", ", skips));
            Load("""{"schemaVersion":1}""");
            Check(match.CanQueueTactical(103), "Fixed trends and unplayed analyses must not start the tactical interval.");
        }
        finally { File.Delete(path); }
    }

    private static CommentaryDecision Step(MatchCommentary match, double time, int clock, int index = 0,
        string code = null, CommentaryCue busy = null, int away = 0) =>
        match.Observe(new MatchSnapshot(clock, 0, away, MatchMode.Highlights, code == null
            ? Array.Empty<MatchSignal>()
            : new[] { new MatchSignal(index, clock, code, team: code == "EventGoalScored" ? "Away" : null) }), time, busy != null, _ => true, busy);

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
