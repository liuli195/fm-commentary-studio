using System;
using System.IO;
using FmAiCommentary;

internal static class EventRepeatCheck
{
    internal static void Run()
    {
        foreach (var live in new[] { false, true })
        {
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
            var independentMoves = new MatchCommentary();
            var firstDefence = Step(independentMoves, live, 1, false, null, 0,
                new MatchSignal(1, 400, "EventPerfectSlideTackle", team: "Home"),
                new MatchSignal(2, 435, "EventHeadClear", team: "Home")).Next;
            if (firstDefence == null)
                throw new InvalidDataException("The first of two independent defensive moves must be playable.");
            independentMoves.MarkPlaybackStarted(firstDefence, 1);
            if (Step(independentMoves, live, 1.4, false, null, 0,
                    new MatchSignal(3, 436, "EventInCentralDefence")).Next == null)
                throw new InvalidDataException("Independent defensive moves in one update must not be merged.");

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

            var goal = Step(match, live, 2.6, true, live ? rebound : null, 1,
                new MatchSignal(7, 407, "EventGoalScored", team: "Away", nativeAnyGoal: true)).Next;
            if (goal is null || (live && goal.LiveLine?.Scene != LiveScene.Goal))
                throw new InvalidDataException("A confirmed goal must still overtake the previous result.");
        }
        Console.WriteLine("Same-event replay: kept one shot result while waiting and after opening; let a new shot and confirmed goal through.");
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
}
