using System;
using System.Collections.Generic;
using System.Linq;
using FM.Match;
using FM.UI;
using SI.Bindable;
using SI.Core;
using UnityEngine;

namespace FmAiCommentary;

internal sealed class TacticalTeamStatisticsReader
{
    // The match player reference stores its ID under the native `unid` key.
    private const uint MatchPlayerIdKey = 0x756E6964;
    private MatchStateCache cache;

    internal void Reset() => cache = null;

    internal TacticalTeamStatistics Read(MatchSnapshot frame, MatchPlaybackController controller)
    {
        try
        {
            if (CacheFor(controller)?.m_bindings?.RootNode is not { } root)
                return null;

            var pairs = new Dictionary<ulong, (Dictionary<string, double> Home, Dictionary<string, double> Away)>();
            var ratings = new Dictionary<int, double?>();
            ReadBindings(root, pairs, ratings, 0);
            var best = pairs.Values
                .Where(pair => pair.Home != null && pair.Away != null && pair.Home.Count > 1 && pair.Away.Count > 1 &&
                    pair.Home.TryGetValue("控球率", out var home) && pair.Away.TryGetValue("控球率", out var away) &&
                    home <= 100 && away <= 100 && Math.Abs(home + away - 100) <= 1)
                .OrderByDescending(pair => pair.Home.Count + pair.Away.Count).FirstOrDefault();
            return best.Home == null ? null : new TacticalTeamStatistics(frame.Clock, frame.HomeGoals, frame.AwayGoals,
                best.Home, best.Away)
            {
                PlayerRatings = ratings.Where(pair => pair.Value.HasValue)
                    .ToDictionary(pair => pair.Key, pair => pair.Value.Value),
            };
        }
        catch (Exception)
        {
            // Native bindings can disappear during screen and match transitions.
            return null;
        }
    }

    private MatchStateCache CacheFor(MatchPlaybackController controller)
    {
        if (controller == null)
            return null;
        if (cache == null || !cache.gameObject.activeInHierarchy || cache.m_controller?.Pointer != controller.Pointer)
            cache = Resources.FindObjectsOfTypeAll<MatchStateCache>().FirstOrDefault(candidate =>
                candidate != null && candidate.gameObject.activeInHierarchy && candidate.m_controller?.Pointer == controller.Pointer);
        return cache;
    }

    internal string ReadFixtureScope(MatchPlaybackController controller)
    {
        try
        {
            var setup = controller?.Setup;
            var match = CacheFor(controller);
            if (setup == null || match?.m_bindings == null)
                return null;
            int TeamId(string field)
            {
                var key = match.m_matchReferenceKey;
                var buffer = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<char>(field.ToCharArray());
                var span = new Il2CppSystem.ReadOnlySpan<char>(buffer);
                var team = match.m_bindings.Get(ref key, ref span)?.Get()?.TryCast<TeamReference>();
                var id = team != null && team.TryGetValue(TeamReference.UID, out var value) ? value : 0;
                GC.KeepAlive(buffer);
                return id;
            }
            return MatchStreamingBudget.FixtureScope(setup.MatchInfo.competitionYear, setup.UniqueIds.parentCompUniqueId,
                setup.UniqueIds.subCompUniqueId, TeamId("HomeTeam"), TeamId("AwayTeam"));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void ReadBindings(IReadOnlyNode node,
        Dictionary<ulong, (Dictionary<string, double> Home, Dictionary<string, double> Away)> pairs,
        Dictionary<int, double?> ratings, int depth)
    {
        if (depth > 24)
            return;
        var name = node.Name;
        if (name is "MatchRating" && node.Parent is { } player)
            ReadPlayerRating(player.Value, node.Value, ratings);
        if (name is "HomeStats" or "AwayStats")
        {
            // The match panels bind both sides beneath the same home-team mapper.
            var parent = node.Parent;
            if (parent?.Name?.Contains("awayremapper", StringComparison.OrdinalIgnoreCase) == true ||
                parent?.Name?.StartsWith("ReMapper-IsAwayTeam", StringComparison.OrdinalIgnoreCase) == true)
                parent = parent.Parent;
            if (parent?.Name?.Contains("homeremapper", StringComparison.OrdinalIgnoreCase) == true ||
                parent?.Name?.StartsWith("ReMapper-IsHomeTeam", StringComparison.OrdinalIgnoreCase) == true)
            {
                var key = parent.Key.m_key;
                pairs.TryGetValue(key, out var pair);
                var values = ReadValues(node);
                if (name == "HomeStats")
                    pair.Home = values;
                else
                    pair.Away = values;
                pairs[key] = pair;
            }
            return;
        }
        for (var child = node.FirstChild; child != null; child = child.NextSibling)
            ReadBindings(child, pairs, ratings, depth + 1);
    }

    private static void ReadPlayerRating(TypedValue player, TypedValue value, Dictionary<int, double?> ratings)
    {
        try
        {
            if (player?.DataType?.Name != "MatchPlayerReference" || ReadNumber(value) is not double rawRating ||
                rawRating is <= 0 or > 10 ||
                player.Get()?.TryCast<MatchPlayerReference>() is not { } reference ||
                !reference.TryGetValue(MatchPlayerIdKey, out var id) || id <= 0)
                return;
            var rating = Math.Round(rawRating, 2);
            // Competing panels can briefly disagree while the game updates the same player.
            ratings[id] = ratings.TryGetValue(id, out var previous) && previous != rating ? null : rating;
        }
        catch (Exception)
        {
            // Optional ratings must not interrupt team statistics during a panel transition.
        }
    }

    private static Dictionary<string, double> ReadValues(IReadOnlyNode node)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var child = node.FirstChild; child != null; child = child.NextSibling)
        {
            if (!string.IsNullOrWhiteSpace(child.Name) && ReadNumber(child.Value) is double number)
                values[DisplayName(child.Name)] = number;
        }
        return values;
    }

    private static double? ReadNumber(TypedValue value)
    {
        if (value?.DataType?.Name != "DynamicNumber" || value.IsNull)
            return null;
        var number = value.Get<DynamicNumber>().GetDouble();
        return double.IsFinite(number) && number >= 0 ? number : null;
    }

    private static string DisplayName(string key) => key switch
    {
        "TotalPossession" => "控球率",
        "TotalShots" => "射门",
        "ShotsOnTarget" => "射正",
        "ExpectedGoals" => "预期进球",
        "PassCompleted" => "成功传球",
        "PassCompletionPercentage" => "传球成功率",
        _ => key,
    };
}
