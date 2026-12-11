using System;
using System.Collections.Generic;
using System.Linq;
using FmAiCommentary;

internal static class GamePlayerCheck
{
    internal static void Run()
    {
        var fixture = new GameFixture("2026-11-27", 1775, 1708, 67);
        var team = Enumerable.Range(1, 46).Select(i => new MatchPlayer(i, i <= 23 ? "Home" : "Away", "同名")
            { Starter = (i - 1) % 23 < 11, Captain = (i - 1) % 23 == 0 }).Reverse().ToArray();
        var fields = new Dictionary<string, string> { ["Appearances"] = "14", ["StartingAppearances"] = "10",
            ["Goals"] = "6", ["Assists"] = "5", ["AverageRating"] = "7.88333320617676" };
        var early = new SquadSnapshot(fixture, new[] { SeasonLine.Read(7, 1775, fields), SeasonLine.Read(24, 1708, fields),
            SeasonLine.Read(6, 1708, fields), SeasonLine.Read(47, 1708, fields) });
        var live = new SquadSnapshot(fixture, Array.Empty<SeasonLine>());
        var rows = live.Select(team, early);
        if (rows.Length != 2 || rows.Single(x => x.PlayerId == 7) is not { Subs: 4, Goals: 6, Assists: 5, AverageRating: 7.88m })
            throw new Exception("Only final player and team identities can select early season totals.");
        foreach (var other in new[] { fixture with { Away = 99 }, fixture with { Competition = 99 }, fixture with { Date = "2027-11-27" } })
            if ((live with { Fixture = other }).Select(team, early).Length != 0) throw new Exception("Wrong match.");
        fields.Clear();
        fields["Goals"] = "0";
        var late = SeasonLine.Read(7, 1775, fields);
        if (late.Starts != null || late.Goals != 0 || (live with { Players = new[] { late } }).Select(team, early)
            .Single(x => x.PlayerId == 7) is not { Goals: 0, Starts: 10 }) throw new Exception("Partial and late data.");
        if (live.Select(team.Where(x => x.Id != 7).ToArray(), early).Length != 1 ||
            live.Select(team, null).Length != 0) throw new Exception("Changed or missing lineup.");
    }
}
