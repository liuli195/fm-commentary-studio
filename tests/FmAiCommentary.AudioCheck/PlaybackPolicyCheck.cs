using System;
using System.Collections.Generic;
using System.IO;
using FmAiCommentary;

internal static class PlaybackPolicyCheck
{
    internal static void Run()
    {
        var reasons = new List<string>();
        var match = new MatchCommentary((_, reason) => reasons.Add(reason));
        var busy = new CommentaryCue(CommentaryScene.Goal, "busy", 390, 0.9);
        Step(match, 1, 400, 1, "EventPressurePaysOff", busy);
        Step(match, 1.2, 401, 2, "EventSittingBack", busy);
        var pressure = Step(match, 2, 402).Next;
        Check(pressure?.Scene == CommentaryScene.AttackingPressure, "Expected queued pressure.");
        match.MarkPlaybackStarted(pressure, 2);
        Check(Step(match, 2.5, 403).Next == null && reasons.Contains("开播前：日常播报间隔未到"),
            "An already queued state-of-play line must respect its interval.");
        Check(Step(match, 10.99, 450, 3, "EventHeadClear").Next == null, "Routine clearance is spaced too.");
        Check(Step(match, 11, 460, 4, "EventPassShortLeft").Next?.Scene == CommentaryScene.LeftPass,
            "Routine passes are admitted at nine seconds.");
        Check(Step(match, 16.99, 490, 5, "EventSittingBack").Next == null &&
            Step(match, 17, 510, 6, "EventSittingBack").Next?.Scene == CommentaryScene.SittingBack,
            "State-of-play lines are admitted at fifteen seconds.");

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

        foreach (var live in new[] { false, true })
        {
            match = new MatchCommentary();
            var shot = Step(match, 1, 8310, 1, "EventDefaultShot", live: live).Next ??
                Step(match, 1.5, 8310, live: live).Next;
            Check(shot?.Scene == CommentaryScene.Shot, "Expected a shot to start.");
            match.MarkPlaybackStarted(shot, 1.5);
            Check(Step(match, 2, 8315, 2, "EventShotHitsPost", live: live).Next == null,
                "The same kick cannot be called again when its optional result arrives.");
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

        match = new MatchCommentary();
        var first = Step(match, 1, 400, 1, "EventRunPastOpponentWithPace", live: true).Next;
        Check(first?.LiveLine?.Scene == LiveScene.Pace, "Expected the first highlight.");
        match.MarkPlaybackStarted(first, 1.2);
        var waiting = Step(match, 1.5, 425, 2, "EventGoodIntercept", first, live: true).Next;
        Check(waiting?.LiveLine?.Scene == LiveScene.Interception, "Expected an independent waiting highlight.");
        var updated = match.Observe(new MatchSnapshot(460, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 460, "EventCreateSpaceWithSkillMove") }, liveEnabled: true),
            1.6, true, _ => true, waiting, _ => true, highlightIsAudible: true).Next;
        Check(updated?.LiveLine?.Scene == LiveScene.Skill, "The later clear highlight can replace the waiting request.");
        Check(MatchCommentary.ShouldStopLiveForMotion(MatchMode.Highlights, true, false, false, false),
            "A waiting highlight cannot carry over a game-clock jump.");

        var facts = new LiveLineFacts(LiveScene.Tackle, "马林");
        LiveLine Pick(string text) => LiveCommentaryLines.Choose(facts, null,
            new[] { new LiveLineTemplate("test", text, "", new VoiceDelivery(0, 0)) });
        Check(Pick("{球员}球居然被对手断走了！").Text == "球居然被对手断走了！" &&
            Pick("{球员}看准时机，把球断下来了！").Text.StartsWith("马林！", StringComparison.Ordinal),
            "A conflicting introduction falls back to the natural existing sentence.");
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
