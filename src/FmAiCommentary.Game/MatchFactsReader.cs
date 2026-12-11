using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Items = Il2CppSystem.Collections.Generic.List<SI.Core.TypedValue>;
using System.Text.RegularExpressions;
using FM.Match;
using FM.UI;
using SI.Bindable;
using SI.Core;

namespace FmAiCommentary;

// Bind to the current match, never to whichever fixture the player last inspected.
internal sealed class MatchFactsReader
{
    private readonly List<(Bindings.Key Key, Bindings.ValueChangedCallback Callback)> subscriptions = new();
    private readonly Dictionary<string, string> values = new();
    private readonly Dictionary<string, Items> squads = new();
    private readonly Dictionary<(string Team, int Index), Dictionary<string, string>> people = new();
    private long fixture;
    private int generation;

    internal FixtureDisplayNames? Names =>
        Get("MatchHomeTeamName") is { } home && Get("MatchAwayTeamName") is { } away &&
        Get("Competition.Name") is { } competition ? new(home, away, competition) : null;

    private string Get(string field) => values.GetValueOrDefault(field);

    internal void Observe(MatchPlaybackController controller, long id, Il2CppSystem.Object owner)
    {
        try
        {
            if (fixture == id)
            {
                ReadSquads(controller.m_bindingSubsystem, owner);
                return;
            }
            Reset();
            var bindings = controller.m_bindingSubsystem;
            var match = controller.MatchReference;
            if (bindings == null || match == null) return;
            var source = TypedValue.Create<MatchReference>(match);
            fixture = id;
            foreach (var path in new[] { "MatchHomeTeamName", "MatchAwayTeamName", "Competition.Name", "Stadium.Name" })
                Read(path);
            foreach (var side in new[] { "HomeTeam.", "AwayTeam." })
            {
                Bind(bindings, source, side + "Players", owner, value =>
                {
                    if (value?.Get()?.TryCast<Items>() is { } players) squads[side] = players;
                });
                Read(side + "LeaguePosition");
                Read(side + "Manager.Name");
                foreach (var field in new[] { "FixtureDate", "HomeTeam.Name", "AwayTeam.Name", "Competition.Name", "HomeScore", "AwayScore" })
                    Read(side + "LastFixture." + field);
            }

            void Read(string path) => Bind(bindings, source, path, owner, value =>
            {
                values.Remove(path);
                if (value == null || value.IsNull) return;
                var text = path.EndsWith(".FixtureDate", StringComparison.Ordinal)
                    ? GameDay(value)
                    : value.AsString() ?? value.Get()?.ToString();
                if (text == null) return;
                var clean = Clean(text);
                if (clean != null && clean != "-") values[path] = clean;
            });
        }
        catch (Exception) { Reset(); }
    }

    // Expand the two team lists outside callbacks, after the engine has supplied them.
    private void ReadSquads(Bindings bindings, Il2CppSystem.Object owner)
    {
        if (bindings == null || squads.Count == 0) return;
        foreach (var (side, players) in squads.ToArray())
        {
            squads.Remove(side);
            for (var i = 0; i < players.Count; i++)
            {
                if (players[i] is not { IsNull: false } person || people.ContainsKey((side, i))) continue;
                var row = new Dictionary<string, string>();
                people.Add((side, i), row);
                foreach (var field in new[] { "UniqueId", "Name", "DateOfBirth", "SeasonStatsCombinedRow.Appearances",
                    "SeasonStatsCombinedRow.StartingAppearances", "SeasonStatsCombinedRow.Goals", "SeasonStatsCombinedRow.Assists" })
                    Bind(bindings, person, field, owner, value =>
                    {
                        row.Remove(field);
                        if (value == null || value.IsNull) return;
                        var text = field == "DateOfBirth" ? GameDay(value) : value.AsString() ?? value.Get()?.ToString();
                        if (Clean(text) is { } result) row[field] = result;
                    });
            }
        }
    }

    internal SavedMatchHistory History(string date, IReadOnlyList<MatchPlayer> roster)
    {
        if (!BackgroundScope.ValidDate(date)) return null;
        var identities = new List<SavedPersonIdentity>();
        var season = new List<object>();
        foreach (var (position, row) in people)
        {
            if (!int.TryParse(row.GetValueOrDefault("UniqueId"), out var id) || id <= 0 ||
                !roster.Any(player => player.Id == id && position.Team == player.Side + "Team.")) continue;
            if (row.TryGetValue("DateOfBirth", out var born) && row.TryGetValue("Name", out var name) &&
                string.CompareOrdinal(born, date) < 0)
                identities.Add(new(id, name, born));
            int? Stat(string key) => int.TryParse(row.GetValueOrDefault("SeasonStatsCombinedRow." + key), out var n) && n >= 0 ? n : null;
            var starts = Stat("StartingAppearances");
            var appearances = Stat("Appearances");
            if (appearances > 0 && starts <= appearances)
                season.Add(new { PlayerId = id, Starts = starts, Subs = appearances - starts, Goals = Stat("Goals"), Assists = Stat("Assists") });
        }
        return new SavedMatchHistory(date, Array.Empty<SavedLeagueAppearance>(), identities.ToArray())
            { Season = JsonSerializer.SerializeToElement(season) };
    }

    private static string Clean(string text) => text == null ? null :
        FixtureDisplayNames.ReadName(Regex.Replace(text, @"\x01[^\x02]*\x02", "").Replace("\u0001", ""));

    private static string GameDay(TypedValue value)
    {
        var day = FM.GamePlugin.GameDate.ToDateTime(value.Get().Unbox<FM.GamePlugin.GameDate>());
        return SavedMatchHistory.CalendarDate(day.Year, day.Month, day.Day);
    }

    private void Bind(Bindings bindings, TypedValue source, string path, Il2CppSystem.Object owner, Action<TypedValue> apply)
    {
        var scope = generation;
        try
        {
            Bindings.ValueChangedCallback callback = (Action<Bindings.Key, TypedValue>)((_, value) =>
            {
                if (generation != scope) return;
                try { apply(value); }
                catch (Exception) { /* An unavailable optional field can be omitted. */ }
            });
            subscriptions.Add((BindingUtils.Request(bindings, source, path, owner, callback), callback));
        }
        catch (Exception) { /* Some game editions expose fewer fields. */ }
    }

    internal object Describe(string date, IReadOnlyList<MatchPlayer> roster)
    {
        object Team(string side)
        {
            var prefix = side + "LastFixture.";
            var day = Get(prefix + "FixtureDate");
            var complete = System.DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
                string.CompareOrdinal(day, date) < 0 && Get(prefix + "HomeTeam.Name") != null && Get(prefix + "AwayTeam.Name") != null &&
                int.TryParse(Get(prefix + "HomeScore"), out var home) && home >= 0 &&
                int.TryParse(Get(prefix + "AwayScore"), out var away) && away >= 0;
            return new
            {
                联赛排名 = int.TryParse(Get(side + "LeaguePosition"), out var rank) && rank > 0 ? rank : (int?)null,
                主教练 = Get(side + "Manager.Name"),
                上一场 = complete ? new
                {
                    日期 = day, 赛事 = Get(prefix + "Competition.Name"),
                    主队 = Get(prefix + "HomeTeam.Name"), 客队 = Get(prefix + "AwayTeam.Name"),
                    主队进球 = Get(prefix + "HomeScore"), 客队进球 = Get(prefix + "AwayScore"),
                } : null,
            };
        }
        return new { 本赛季各项赛事合计 = History(date, roster)?.Season, 球场 = Get("Stadium.Name"), 主队 = Team("HomeTeam."), 客队 = Team("AwayTeam.") };
    }

    internal void Reset()
    {
        generation++;
        fixture = 0;
        foreach (var entry in subscriptions)
        {
            var key = entry.Key;
            try { BindingUtils.UnbindIfValid(ref key, entry.Callback); }
            catch (Exception) { /* The match may have been unloaded. */ }
        }
        subscriptions.Clear();
        values.Clear();
        people.Clear();
        squads.Clear();
    }
}
