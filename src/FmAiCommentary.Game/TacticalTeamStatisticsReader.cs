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
    private MatchStateCache cache;

    internal void Reset() => cache = null;

    internal TacticalTeamStatistics Read(MatchSnapshot frame, MatchPlaybackController controller)
    {
        try
        {
            if (controller == null)
                return null;
            if (cache == null || !cache.gameObject.activeInHierarchy || cache.m_controller?.Pointer != controller.Pointer)
                cache = Resources.FindObjectsOfTypeAll<MatchStateCache>()
                    .FirstOrDefault(candidate => candidate != null && candidate.gameObject.activeInHierarchy &&
                        candidate.m_controller?.Pointer == controller.Pointer);
            if (cache?.m_bindings?.RootNode is not { } root)
                return null;

            var pairs = new Dictionary<ulong, (Dictionary<string, double> Home, Dictionary<string, double> Away)>();
            ReadPairs(root, pairs, 0);
            var best = pairs.Values
                .Where(pair => pair.Home != null && pair.Away != null && pair.Home.Count > 1 && pair.Away.Count > 1 &&
                    pair.Home.TryGetValue("控球率", out var home) && pair.Away.TryGetValue("控球率", out var away) &&
                    home <= 100 && away <= 100 && Math.Abs(home + away - 100) <= 1)
                .OrderByDescending(pair => pair.Home.Count + pair.Away.Count).FirstOrDefault();
            return best.Home == null ? null : new TacticalTeamStatistics(frame.Clock, frame.HomeGoals, frame.AwayGoals,
                best.Home, best.Away);
        }
        catch (Exception)
        {
            // Native bindings can disappear during screen and match transitions.
            return null;
        }
    }

    private static void ReadPairs(IReadOnlyNode node,
        Dictionary<ulong, (Dictionary<string, double> Home, Dictionary<string, double> Away)> pairs, int depth)
    {
        if (depth > 24)
            return;
        if (node.Name is "HomeStats" or "AwayStats")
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
                if (node.Name == "HomeStats")
                    pair.Home = values;
                else
                    pair.Away = values;
                pairs[key] = pair;
            }
            return;
        }
        for (var child = node.FirstChild; child != null; child = child.NextSibling)
            ReadPairs(child, pairs, depth + 1);
    }

    private static Dictionary<string, double> ReadValues(IReadOnlyNode node)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var child = node.FirstChild; child != null; child = child.NextSibling)
        {
            var value = child.Value;
            if (value?.DataType?.Name != "DynamicNumber" || value.IsNull || string.IsNullOrWhiteSpace(child.Name))
                continue;
            var number = value.Get<DynamicNumber>().GetDouble();
            if (double.IsFinite(number) && number >= 0)
                values[DisplayName(child.Name)] = number;
        }
        return values;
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
