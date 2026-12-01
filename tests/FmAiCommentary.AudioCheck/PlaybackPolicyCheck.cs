using System;
using System.Collections.Generic;
using System.IO;
using FmAiCommentary;

internal static class PlaybackPolicyCheck
{
    internal static void Run()
    {
        var fixedMatch = new MatchCommentary();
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
            new[] { new MatchSignal(2, 460, "EventDefaultShot") }), 2, true, _ => true).Next;
        Check(shotOverPass?.Scene == CommentaryScene.Shot && shotOverPass.LiveLine == null,
            "A fixed shot must be able to take over an ordinary pass.");
        var ordinaryIntercept = Step(fixedMatch, 3, 500, 3, "EventGoodIntercept").Next;
        Check(ordinaryIntercept == null, "A downgraded interception must respect the existing ordinary gap.");

        var reasons = new List<string>();
        var queuedTrends = new List<CommentaryScene>();
        var match = new MatchCommentary((_, reason) => reasons.Add(reason),
            reportTrendQueued: cue => queuedTrends.Add(cue.Scene));
        var busy = new CommentaryCue(CommentaryScene.Goal, "busy", 390, 0.9);
        Step(match, 1, 400, 1, "EventPressurePaysOff", busy);
        Step(match, 1.2, 401, 2, "EventSittingBack", busy);
        Check(queuedTrends.Count == 2 && queuedTrends[1] == CommentaryScene.SittingBack,
            "The log must distinguish two queued trends from a line that was never queued.");
        var pressure = Step(match, 2, 402).Next;
        Check(pressure?.Scene == CommentaryScene.SittingBack, "Expected the higher-tier tactical observation.");
        match.MarkPlaybackStarted(pressure, 2);
        Check(Step(match, 2.5, 403).Next == null && reasons.Contains("开播前：走势播报间隔未到（0.500 / 25 秒）"),
            "An already queued state-of-play line must respect its interval.");
        var clearance = Step(match, 2.6, 404, 3, "EventHeadClear").Next;
        Check(clearance?.Scene == CommentaryScene.HeadedClearance,
            "A recently started trend must not consume a routine playback opportunity.");
        match.MarkPlaybackStarted(clearance, 2.6);
        Check(Step(match, 20.59, 450, 4, "EventPassShortLeft").Next == null &&
            reasons.Contains("入队前：日常播报间隔未到（17.990 / 18 秒）") &&
            Step(match, 20.6, 451, 5, "EventPassShortLeft").Next?.Scene == CommentaryScene.LeftPass,
            "Routine passes are admitted at eighteen seconds.");
        var freshPass = Step(match, 26, 480, 6, "EventPassShortForward").Next;
        Check(freshPass?.Scene == CommentaryScene.ForwardPass, "A routine cue is available for the second direction.");
        match.MarkPlaybackStarted(freshPass, 26);
        Check(Step(match, 26.99, 490, 7, "EventSittingBack").Next == null &&
            Step(match, 27, 510, 8, "EventSittingBack").Next?.Scene == CommentaryScene.SittingBack,
            "State-of-play lines are admitted at twenty-five seconds.");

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
        foreach (var starts in new[] { false, true })
        {
            var move = new MatchCommentary();
            move.Observe(new MatchSnapshot(19341, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, 19341, "EventOneTwoPass", team: "Home") }, liveEnabled: true),
                1, false, _ => true);
            var interceptFrame = new MatchSnapshot(19342, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 19342, "EventGoodIntercept", team: "Away") }, liveEnabled: true);
            var request = move.Observe(interceptFrame, 1.25, false, _ => false).Next;
            Check(request?.LiveLine?.Scene == LiveScene.Interception, "The interception can request live audio.");
            Check(move.Observe(interceptFrame, 1.5, true, _ => false, request).Next == null,
                "The original pass must wait while its interception prepares audio.");
            if (starts)
                move.MarkPlaybackStarted(request, 1.55);
            else
                move.MarkPlaybackFailed(false);
            Check((Step(move, 1.8, 19342).Next?.Scene == CommentaryScene.OneTwoPass) == !starts,
                "Only the actual opening can consume the pass replaced by a live interception.");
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

        var unavailableResult = new MatchCommentary();
        Step(unavailableResult, 1, 8300, 1, "EventDefaultShot", busy);
        var stillPlayable = unavailableResult.Observe(new MatchSnapshot(8301, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 8301, "EventShotHitsPost") }),
            1.08, true, cue => cue.Scene == CommentaryScene.Shot, busy).Next ??
            Step(unavailableResult, 1.5, 8301).Next;
        Check(stillPlayable?.Scene == CommentaryScene.Shot,
            "An unavailable replacement must not discard a still-current shot.");

        foreach (var live in new[] { false, true })
        {
            match = new MatchCommentary();
            var shot = Step(match, 1, 8310, 1, "EventDefaultShot", live: live).Next ??
                Step(match, 1.5, 8310, live: live).Next;
            Check(shot?.Scene == CommentaryScene.Shot, "Expected a shot to start.");
            match.MarkPlaybackStarted(shot, 1.5);
            var result = Step(match, 2, 8315, 2, "EventShotHitsPost", live: live).Next;
            Check(result?.Scene == CommentaryScene.Woodwork && result.LiveLine == null,
                "After a kick, a genuinely new consequence can still play as a result-only recording.");
            var catalog = new RecordingCatalog(new Random(1));
            using var samples = new MemoryStream(new byte[16]);
            using var wav = new MemoryStream(WavePcm.WrapMono16(samples, 24000));
            var audio = WavePcm.Read(wav);
            catalog.Add(CommentaryScene.Woodwork, new Recording("retelling.wav", audio,
                text: "起脚打门，球撞上了立柱！"));
            catalog.Add(CommentaryScene.Woodwork, new Recording("wrong-crossbar.wav", audio,
                text: "横梁！这一下真可惜啊！"));
            Check(!catalog.HasRecording(result), "Retelling the kick or calling the wrong woodwork cannot stand in for the result.");
            catalog.Add(CommentaryScene.Woodwork, new Recording("result.wav", audio,
                text: "立柱！差一点啊！"));
            Check(catalog.Reserve(result)?.Clip.Name == "result.wav", "The player uses the existing verified fact-only clip.");
            var highShot = new MatchCommentary();
            var highAction = Step(highShot, 1, 8310, 1, "EventDefaultShot", live: live).Next ??
                Step(highShot, 1.5, 8310, live: live).Next;
            highShot.MarkPlaybackStarted(highAction, 1.5);
            var highResult = Step(highShot, 2, 8315, 2, "EventShotJustOver", live: live).Next;
            catalog.Add(CommentaryScene.ShotMissSequence, new Recording("full-shot.wav", audio,
                text: "起脚打门，球稍稍高出！"), "shotmisssequence/close");
            catalog.Add(CommentaryScene.ShotJustOver, new Recording("only-over.wav", audio,
                text: "哎呀，稍稍高出横梁！"));
            Check(highResult?.Scene == CommentaryScene.ShotJustOver &&
                catalog.Reserve(highResult)?.Clip.Name == "only-over.wav",
                "A dedicated result line must outrank the original compound position.");
            var rebound = match.Observe(new MatchSnapshot(8317, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(3, 8316, "EventDefaultShot"), new MatchSignal(4, 8317, "EventShotHitsPost") },
                liveEnabled: live), 3, false, _ => true).Next;
            Check(rebound?.Scene == CommentaryScene.Woodwork, "A separate rebound may still be called.");

            match = new MatchCommentary();
            Step(match, 1, 19799, 1, "EventGoalScored", live: live, away: 1);
            Step(match, 1.05, 19799, live: live, away: 1);
            Step(match, 1.2, 19803, 2, "EventVarPreDecisionWasItAGoal", live: live, away: 1);
            var verdict = Step(match, 2, 19825, 3, "EventVarResultRefIsGoal", live: live, away: 1).Next;
            Check(verdict?.Scene == CommentaryScene.VarGoalConfirmed && verdict.LiveLine == null,
                "The video verdict must play its own line without pretending there was a second kick.");
        }

        foreach (var confirmed in new[] { false, true })
        foreach (var alreadySpoken in new[] { false, true })
        {
            match = new MatchCommentary();
            Step(match, 1, 400, 1, "EventGoalScored", live: true, away: 1);
            if (alreadySpoken)
            {
                var goal = Step(match, 1.06, 400, live: true, away: 1).Next;
                Check(goal?.LiveLine?.Scene == LiveScene.Goal, "The goal must have started in this test.");
                match.MarkPlaybackStarted(goal, 1.06);
            }
            Step(match, 1.2, 404, 2, "EventVarPreDecisionWasItOffside", live: true, away: 1);
            var code = confirmed ? "EventVarResultRefIsGoal" : "EventVarResultRefIsNotGoalOffside";
            var expected = confirmed ? CommentaryScene.VarGoalConfirmed : CommentaryScene.VarGoalOverturnedOffside;
            var score = confirmed ? 1 : 0;
            var verdict = Step(match, 2, 425, 3, code, live: true, away: score).Next;
            Check(verdict?.Scene == expected && verdict.LiveLine == null, "Only the referee verdict belongs to this moment.");
            match.MarkPlaybackStarted(verdict, 2);
            var duplicate = Step(match, 2.4, 425, 4, code, live: true, away: score).Next;
            var extra = Step(match, 3, 430, live: true, away: score).Next;
            Check(duplicate == null && extra == null,
                $"Repeated referee signals may not reopen the verdict or goal ({confirmed}/{alreadySpoken}: {duplicate?.Scene}/{extra?.Scene}).");
            var restart = Step(match, 6, 480, 5, "EventKickOff", live: true, away: score).Next;
            Check(restart?.Scene == (confirmed ? CommentaryScene.RestartOneNil : (CommentaryScene?)null),
                "The subsequent restart must use the finalized score.");
        }

        match = new MatchCommentary();
        var first = Step(match, 1, 400, 1, "EventRunPastOpponentWithPace", live: true).Next;
        Check(first?.LiveLine?.Scene == LiveScene.Pace, "Expected the first highlight.");
        match.MarkPlaybackStarted(first, 1.2);
        var waiting = Step(match, 1.5, 425, 2, "EventGoodIntercept", first, live: true).Next;
        Check(waiting?.LiveLine?.Scene == LiveScene.Interception, "Expected an independent waiting highlight.");
        var laterSkill = new MatchSnapshot(460, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 460, "EventCreateSpaceWithSkillMove") }, liveEnabled: true);
        var updated = match.Observe(laterSkill, 1.6, true, _ => true, waiting, _ => true).Next;
        Check(updated == null, "Previous sound may be audible, but a still-valid waiting request must not be cancelled.");
        match.MarkPlaybackStarted(waiting, 1.7);
        updated = match.Observe(laterSkill, 1.8, true, _ => true, waiting, _ => true).Next;
        Check(updated?.LiveLine?.Scene == LiveScene.Skill, "The later highlight can prepare once the waiting request has started.");
        Check(MatchCommentary.ShouldStopLiveForMotion(MatchMode.Highlights, true, false, false, false),
            "A waiting highlight cannot carry over a game-clock jump.");

        var facts = new LiveLineFacts(LiveScene.Tackle, "马林");
        LiveLine Pick(string text) => LiveCommentaryLines.Choose(facts, null,
            new[] { new LiveLineTemplate("test", text, "", new VoiceDelivery(0, 0)) });
        Check(Pick("{球员}球居然被对手断走了！").Text == "球居然被对手断走了！" &&
            Pick("{球员}看准时机，把球断下来了！").Text == "马林看准时机，把球断下来了！",
            "A conflicting introduction falls back to the natural existing sentence.");
        var middle = new LiveLineTemplate("interception-middle", "球居然被{球员}断走了！", "惊讶。", default);
        var named = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Interception, "马林"), null, new[] { middle });
        var unnamed = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Interception), null, new[] { middle });
        Check(LiveLineLibrary.CanUse(LiveScene.Interception, middle) &&
            named?.Text == "球居然被马林断走了！" && unnamed?.Text == "球居然被断走了！" &&
            named.Id == unnamed.Id && PlaybackRepetition.SentenceKey(named.Speech) ==
                PlaybackRepetition.SentenceKey(unnamed.Speech),
            "A middle slot must work with and without a known player and count as one sentence.");
        foreach (var old in new[] { "{球员}球还在传递途中，突然被对手截住！接应队员白等了！",
            "{球员}传球走到半途就被拦下！接应队员还没拿到球，球权已经易主！",
            "{球员}这次传球没能找到接应队员，半路被截！球权就这样交出去了！" })
        {
            var line = new LiveLineTemplate("older-interception", old, "惊讶。", default);
            var safe = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Interception, "马林"), null, new[] { line });
            Check(LiveLineLibrary.CanUse(LiveScene.Interception, line) && safe?.Named == false &&
                safe.Text == old["{球员}".Length..], "An existing pass-side call must not name the player who intercepted.");
        }
        Console.WriteLine("Playback policy: checked the latest corner, repeated shot and video-review patterns, naming, and both real-time frequency gates.");
    }

    private static CommentaryDecision Step(MatchCommentary match, double time, int clock, int index = 0,
        string code = null, CommentaryCue busy = null, bool live = false, int away = 0) =>
        match.Observe(new MatchSnapshot(clock, 0, away, MatchMode.Highlights, code == null
            ? Array.Empty<MatchSignal>()
            : new[] { new MatchSignal(index, clock, code, team: code == "EventGoalScored" ? "Away" : null) },
            liveEnabled: live), time, busy != null, _ => true, busy);

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
