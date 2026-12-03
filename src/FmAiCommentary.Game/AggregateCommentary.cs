using System;

namespace FmAiCommentary;

internal readonly record struct AggregateReading((int Home, int Away) Leg, (int Home, int Away) Total)
{
    internal (int Home, int Away)? For((int Home, int Away) leg) => leg == Leg ? Total : null;

    internal bool AgreesWith(AggregateReading next) =>
        Total.Home - Leg.Home == next.Total.Home - next.Leg.Home && Total.Away - Leg.Away == next.Total.Away - next.Leg.Away;
}

internal static class AggregateCommentary
{
    internal static readonly string[] StatePositions =
    {
        "level", "home-one-goal-leading", "away-one-goal-leading", "home-two-goal-leading", "away-two-goal-leading",
        "home-decisive-advantage", "away-decisive-advantage",
    };

    internal static string Position(CommentaryScene scene, (int Home, int Away) scores, string scoringTeam = null)
    {
        var lead = scores.Home - scores.Away;
        var family = RecordingCatalog.DefaultPosition(scene);
        if (lead != 0 && scoringTeam is "Home" or "Away")
        {
            var side = scoringTeam.ToLowerInvariant();
            var trailing = scoringTeam == "Home" ? lead < 0 : lead > 0;
            if (trailing)
                return $"{family}/{side}-pulls-one-back";
            if (scene == CommentaryScene.AggregateRestart)
                return $"{family}/{side}-extends-advantage";
        }
        if (lead == 0)
            return $"{family}/level";
        var leader = lead > 0 ? "home" : "away";
        var margin = Math.Abs(lead) switch
        {
            1 => "one-goal-leading",
            2 => "two-goal-leading",
            _ => "decisive-advantage",
        };
        return $"{family}/{leader}-{margin}";
    }
}
