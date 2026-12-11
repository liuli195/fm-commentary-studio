using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FmAiCommentary;

internal readonly record struct GameFixture(string Date, int Home, int Away, int Competition)
{
    internal bool Valid => BackgroundScope.ValidDate(Date) && Home > 0 && Away > 0 && Away != Home && Competition > 0;
    internal int Team(string side) => side == "Home" ? Home : side == "Away" ? Away : 0;
}

internal sealed record SeasonLine(int PlayerId, int TeamId, int? Appearances, int? Starts, int? Goals, int? Assists, decimal? AverageRating)
{
    public int? Subs => Appearances - Starts;
    internal bool HasData => Appearances != null || Starts != null || Goals != null || Assists != null || AverageRating != null;

    internal static SeasonLine Read(int id, int team, IReadOnlyDictionary<string, string> row)
    {
        int? Count(string name) => int.TryParse(row.GetValueOrDefault(name), out var n) && n >= 0 ? n : null;
        var apps = Count("Appearances");
        var starts = Count("StartingAppearances");
        return new(id, team, apps, starts > apps ? null : starts, Count("Goals"), Count("Assists"),
            decimal.TryParse(row.GetValueOrDefault("AverageRating"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rating)
                && rating is > 0 and <= 10 ? Math.Round(rating, 2) : null);
    }

    internal SeasonLine Fill(SeasonLine earlier)
    {
        var apps = Appearances ?? earlier.Appearances;
        var starts = Starts ?? earlier.Starts;
        return new(PlayerId, TeamId, apps, starts > apps ? null : starts, Goals ?? earlier.Goals,
            Assists ?? earlier.Assists, AverageRating ?? earlier.AverageRating);
    }
}

internal sealed record SquadSnapshot(GameFixture Fixture, SeasonLine[] Players)
{
    internal SeasonLine[] Select(IReadOnlyList<MatchPlayer> roster, SquadSnapshot early)
    {
        if (!Fixture.Valid) return Array.Empty<SeasonLine>();
        var selected = new Dictionary<int, SeasonLine>();
        void Add(IEnumerable<SeasonLine> source)
        {
            foreach (var group in source.Where(x => x.HasData).GroupBy(x => x.PlayerId))
            {
                var line = group.First();
                if (line.PlayerId <= 0 || group.Count() != 1 ||
                    !roster.Any(p => p.Id == line.PlayerId && Fixture.Team(p.Side) == line.TeamId)) continue;
                selected[line.PlayerId] = selected.TryGetValue(line.PlayerId, out var previous) ? line.Fill(previous) : line;
            }
        }
        if (early?.Fixture == Fixture) Add(early.Players);
        Add(Players);
        return selected.Values.OrderBy(x => x.PlayerId).ToArray();
    }
}
