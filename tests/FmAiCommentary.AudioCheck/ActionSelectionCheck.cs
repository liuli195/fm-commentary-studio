using System;
using System.IO;
using FmAiCommentary;

internal static class ActionSelectionCheck
{
    internal static void Run()
    {
        foreach (var lead in new[] { "EventFindsAGap", "EventPromisingPosition" })
        foreach (var shot in new[] { "EventDefaultShot", "EventShotVolley", "EventShotHalfVolley", "EventShotFromAngleHeader",
            "EventShotFromDistance", "EventShotMadeSure", "EventShotHope", "EventShotFromAngleHope",
            "EventShotFromAngleBanana", "EventShotFromAngleChip", "EventShotChip", "EventShotChipGoalie" })
        {
            var match = new MatchCommentary();
            if (Read(match, 1, false, new(1, 753, lead, team: "Home"), new(2, 753, shot, team: "Home")) != null)
                throw new InvalidDataException($"{lead} survived {shot}");
        }
        var errors = new System.Collections.Generic.List<string>();
        var missing = new MatchCommentary();
        var snapshot = new MatchSnapshot(755, 0, 0, MatchMode.Highlights, new MatchSignal[] {
            new(1, 753, "EventFindsAGap"), new(2, 755, "EventGoalkeeperHeld") });
        if (missing.Observe(snapshot, 1, false, cue => cue.Scene == CommentaryScene.FindsAGap).Next != null)
            errors.Add("missing save audio");

        foreach (var (award, taken) in new[] { ("RestartCorner", "TakeCorner"), ("RestartThrowIn", "TakeThrowIn"),
            ("RestartGoalKick", "TakeGoalKick"), ("RestartFreekick", "TakeFreeKick"), ("RestartPenalty", "TakePenalty") })
        foreach (bool together in new[] { true, false })
        {
            var match = new MatchCommentary();
            var before = new MatchSignal(1, 753, "Event" + award, team: "Home");
            var after = new MatchSignal(2, together ? 753 : 755, "Event" + taken, team: "Home");
            if (!together) Read(match, 1, true, before);
            var selected = Read(match, 1.1, false, together ? new[] { before, after } : new[] { after });
            if (selected?.Source == before.Code) errors.Add(award + (together ? " same" : " split"));
        }

        foreach (var split in new[] { "EventRestartFreekick", "EventWinsBlockTackle", "EventPassShortForward" })
        {
            var match = new MatchCommentary();
            var first = Read(match, 1, false, new(1, 751, "EventDefaultShot", team: "Home"),
                new(2, 752, "EventBlockShot", team: "Away"));
            match.MarkPlaybackStarted(first, 1);
            var next = Read(match, 1.4, true, new(3, 754, split, team: "Away"),
                new(4, 755, "EventDefaultShot", team: "Away"), new(5, 756, "EventGoalkeeperHeld", team: "Home"));
            if (next != null || Read(match, 2, false)?.Scene != CommentaryScene.HeldSave)
                errors.Add("independent shot after " + split);
        }
        var free = new MatchCommentary();
        Read(free, 1, true, new MatchSignal(1, 753, "EventFreeKickChanceCentral"));
        if (free.Observe(new MatchSnapshot(754, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 754, "EventShortFreeKick") }), 1.1, false, _ => false).Next != null)
            errors.Add("stale free kick");
        foreach (var change in new[] { "EventShortFreeKick", "EventTakeThrowInNoDest" })
        {
            var corner = new MatchCommentary();
            Read(corner, 1, true, new MatchSignal(1, 753, "EventTakeCorner"));
            corner.Observe(new MatchSnapshot(754, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(2, 754, change) }), 1.1, true, _ => false);
            if (Read(corner, 1.2, false, new MatchSignal(3, 755, "EventPlayersRaceForLongBall"))?.Scene != CommentaryScene.LongBallChase)
                errors.Add("stale corner after " + change);
        }
        var penalty = new MatchCommentary();
        var stopped = new MatchSnapshot(756, 0, 0, MatchMode.Highlights, new MatchSignal[] {
            new(1, 753, "EventRestartPenalty"), new(2, 756, "EventSavesPenalty") });
        if (penalty.Observe(stopped, 1, false, cue => cue.Scene == CommentaryScene.PenaltyAwarded).Next != null)
            errors.Add("penalty already saved");
        if (Read(new MatchCommentary(), 1, false, new(1, 753, "EventDefaultShot", team: "Home"),
            new(2, 753, "EventWinsBlockTackle", team: "Away"), new(3, 753, "EventFindsAGap", team: "Away"))?.Scene != CommentaryScene.FindsAGap)
            errors.Add("new attack at same clock");
        if (errors.Count > 0) throw new InvalidDataException(string.Join(", ", errors));
    }

    private static CommentaryCue Read(MatchCommentary match, double now, bool playing, params MatchSignal[] signals) =>
        match.Observe(new MatchSnapshot(signals.Length == 0 ? 760 : signals[^1].Clock, 0, 0, MatchMode.Highlights, signals),
            now, playing, _ => true).Next;
}
