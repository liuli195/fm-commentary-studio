using System;
using System.Collections.Generic;
using System.Globalization;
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
    private long fixture;
    private int generation;

    internal FixtureDisplayNames? Names =>
        Get("MatchHomeTeamName") is { } home && Get("MatchAwayTeamName") is { } away &&
        Get("Competition.Name") is { } competition ? new(home, away, competition) : null;

    private string Get(string field) => values.GetValueOrDefault(field);

    internal void Observe(MatchPlaybackController controller, long id, Il2CppSystem.Object owner)
    {
        if (fixture == id) return;
        Reset();
        try
        {
            var bindings = controller.m_bindingSubsystem;
            var match = controller.MatchReference;
            if (bindings == null || match == null) return;
            var source = TypedValue.Create<MatchReference>(match);
            fixture = id;
            foreach (var path in new[] { "MatchHomeTeamName", "MatchAwayTeamName", "Competition.Name", "Stadium.Name" })
                Read(path);
            foreach (var side in new[] { "HomeTeam.", "AwayTeam." })
            {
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
                    : value.AsString();
                if (text == null) return;
                var clean = FixtureDisplayNames.ReadName(Regex.Replace(text, @"\x01[^\x02]*\x02", "").Replace("\u0001", ""));
                if (clean != null && clean != "-") values[path] = clean;
            });
        }
        catch (Exception) { Reset(); }
    }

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

    internal object Describe(string date)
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
        return new { 球场 = Get("Stadium.Name"), 主队 = Team("HomeTeam."), 客队 = Team("AwayTeam.") };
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
    }
}
