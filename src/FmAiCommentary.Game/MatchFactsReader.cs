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
    private IntPtr world;
    private readonly Dictionary<string, TypedValue> pending = new();
    private readonly Dictionary<string, List<(Bindings.Key Key, Bindings.ValueChangedCallback Callback)>> teamListeners = new();
    private bool changed;
    private int Id(string field) => int.TryParse(Get(field), out var n) ? n : 0;
    internal GameFixture Key(string date) => new(date, Id("HomeTeam.UniqueId"), Id("AwayTeam.UniqueId"), Id("Competition.UniqueId"));

    internal void ObserveUpcoming(Bindings bindings, Il2CppSystem.Object owner)
    {
        if (bindings == null) return;
        if (world != bindings.Pointer || changed)
        {
            Reset();
            world = bindings.Pointer;
            var source = TypedValue.Create<GameReference>(GameReference.GetInstance());
            const string team = "GameCurrentManagerClubTeam";
            foreach (var path in new[] { team, team + ".NextMatchOpponent", team + ".NextFixture" })
                Bind(bindings, source, path, owner, value =>
                {
                    if (pending.ContainsKey(path)) changed = true;
                    else pending[path] = value;
                });
            return;
        }
        foreach (var (path, source) in pending.ToArray())
        {
            if (source == null || source.IsNull) continue;
            pending[path] = null;
            if (path.EndsWith(".NextFixture", StringComparison.Ordinal))
            {
                foreach (var field in new[] { "FixtureDate", "HomeTeam.UniqueId", "AwayTeam.UniqueId", "Competition.UniqueId" })
                    Bind(bindings, source, field, owner, value =>
                    {
                        values.Remove(field);
                        if (value != null && !value.IsNull)
                            values[field] = field == "FixtureDate" ? GameDay(value) : value.AsString() ?? value.Get()?.ToString();
                    });
                continue;
            }
            Bind(bindings, source, "UniqueId", owner, value =>
            {
                values.Remove(path);
                if (value != null && !value.IsNull) values[path] = value.AsString() ?? value.Get()?.ToString();
            });
            Bind(bindings, source, "Players", owner, value => squads[path] = value?.Get()?.TryCast<Items>());
        }
        ReadSquads(bindings, owner);
    }

    internal SquadSnapshot Snapshot(string date = null)
    {
        var key = Key(date ?? Get("FixtureDate"));
        var lines = new List<SeasonLine>();
        foreach (var (position, row) in people)
        {
            if (!int.TryParse(row.GetValueOrDefault("UniqueId"), out var id) || id <= 0) continue;
            var team = position.Team switch { "HomeTeam." => key.Home, "AwayTeam." => key.Away, _ => Id(position.Team) };
            if (team > 0 && (team == key.Home || team == key.Away))
                lines.Add(SeasonLine.Read(id, team, row));
        }
        return new(key, lines.ToArray());
    }

    internal string Counts(SquadSnapshot data) =>
        $"订阅 {subscriptions.Count + teamListeners.Values.Sum(set => set.Count)} 项，回调 {responses} 次，请求失败 {requestErrors} 项，读取异常 {readErrors} 次，统计全空 {data.Players.Count(p => !p.HasData)} 人，部分缺失 {data.Players.Count(p => p.HasData && (p.Appearances == null || p.Starts == null || p.Goals == null || p.Assists == null || p.AverageRating == null))} 人，" +
        $"重复编号 {data.Players.GroupBy(p => p.PlayerId).Count(g => g.Count() > 1)} 个，" +
        $"请求 {people.Count} 人，编号返回 {data.Players.Length} 人，统计返回 {data.Players.Count(p => p.HasData)} 人" +
        (!data.Fixture.Valid ? "，比赛日期或双方及赛事编号不全" : data.Players.Length == 0 ? "，未取得匹配编号" : "");
    private int generation;
    private int requestErrors, readErrors, responses;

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
            foreach (var path in new[] { "MatchHomeTeamName", "MatchAwayTeamName", "Competition.Name", "Stadium.Name", "HomeTeam.UniqueId", "AwayTeam.UniqueId", "Competition.UniqueId" })
                Read(path);
            foreach (var side in new[] { "HomeTeam.", "AwayTeam." })
            {
                Bind(bindings, source, side + "Players", owner, value =>
                {
                    squads[side] = value?.Get()?.TryCast<Items>();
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
            if (teamListeners.Remove(side, out var old)) Release(old);
            foreach (var key in people.Keys.Where(key => key.Team == side).ToArray()) people.Remove(key);
            if (players == null) continue;
            teamListeners[side] = new();
            for (var i = 0; i < players.Count; i++)
            {
                if (players[i] is not { IsNull: false } person) continue;
                var row = new Dictionary<string, string>();
                people.Add((side, i), row);
                foreach (var field in new[] { "UniqueId", "Name", "DateOfBirth", "SeasonStatsCombinedRow.Appearances",
                    "SeasonStatsCombinedRow.StartingAppearances", "SeasonStatsCombinedRow.Goals", "SeasonStatsCombinedRow.Assists", "SeasonStatsCombinedRow.AverageRating" })
                    Bind(bindings, person, field, owner, value =>
                    {
                        var name = field.Split('.')[^1];
                        row.Remove(name);
                        if (value == null || value.IsNull) return;
                        var text = field == "DateOfBirth" ? GameDay(value) : value.AsString() ?? value.Get()?.ToString();
                        if (Clean(text) is { } result) row[name] = result;
                    }, side);
            }
        }
    }

    internal SavedMatchHistory History(string date, IReadOnlyList<MatchPlayer> roster, SquadSnapshot early)
    {
        if (!BackgroundScope.ValidDate(date)) return null;
        var identities = new List<SavedPersonIdentity>();
        var season = Snapshot(date).Select(roster, early);
        foreach (var (position, row) in people)
        {
            if (!int.TryParse(row.GetValueOrDefault("UniqueId"), out var id) || id <= 0 ||
                !roster.Any(player => player.Id == id && position.Team == player.Side + "Team.")) continue;
            if (row.TryGetValue("DateOfBirth", out var born) && row.TryGetValue("Name", out var name) &&
                string.CompareOrdinal(born, date) < 0)
                identities.Add(new(id, name, born));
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

    private void Bind(Bindings bindings, TypedValue source, string path, Il2CppSystem.Object owner, Action<TypedValue> apply, string side = null)
    {
        var scope = generation;
        try
        {
            Bindings.ValueChangedCallback callback = (Action<Bindings.Key, TypedValue>)((_, value) =>
            {
                if (generation != scope) return;
                responses++;
                try { apply(value); }
                catch (Exception) { readErrors++; }
            });
            (side == null ? subscriptions : teamListeners[side]).Add((BindingUtils.Request(bindings, source, path, owner, callback), callback));
        }
        catch (Exception) { requestErrors++; }
    }

    internal object Describe(string date, SeasonLine[] season, GameMatch[] previous)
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
        var meetings = previous?.Select(game => new { 日期 = game.Fixture.Date, 主队 = game.Names.Home, 客队 = game.Names.Away,
            赛事 = game.Names.Competition, 主队进球 = game.HomeGoals, 客队进球 = game.AwayGoals });
        return new { 已完场交锋 = meetings, 本赛季各项赛事合计 = season, 球场 = Get("Stadium.Name"), 主队 = Team("HomeTeam."), 客队 = Team("AwayTeam.") };
    }

    internal void Reset()
    {
        generation++;
        requestErrors = readErrors = responses = 0;
        fixture = 0;
        world = IntPtr.Zero;
        changed = false;
        pending.Clear();
        foreach (var listeners in teamListeners.Values) Release(listeners);
        teamListeners.Clear();
        Release(subscriptions);
        subscriptions.Clear();
        values.Clear();
        people.Clear();
        squads.Clear();
    }

    private static void Release(List<(Bindings.Key Key, Bindings.ValueChangedCallback Callback)> listeners)
    {
        foreach (var entry in listeners)
        {
            var key = entry.Key;
            try { BindingUtils.UnbindIfValid(ref key, entry.Callback); }
            catch (Exception) { /* The match may have been unloaded. */ }
        }
    }
}
