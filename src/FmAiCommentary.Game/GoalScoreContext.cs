using System;

namespace FmAiCommentary;

internal sealed class GoalScoreContext
{
    internal const string Source = "goal-context";
    private int? lastGoalClock;

    internal void Reset() => lastGoalClock = null;

    internal CommentaryCue Describe(int clock, int beforeHome, int beforeAway, MatchSnapshot frame, double now)
    {
        var home = frame.HomeGoals;
        var away = frame.AwayGoals;
        if ((long)home + away - beforeHome - beforeAway != 1 || home < beforeHome || away < beforeAway)
            return null;
        var minute = Math.Max(1, clock / 250 + 1);
        var scene = Select(clock, minute, beforeHome, beforeAway, home, away, frame.IsDomesticLeague);
        lastGoalClock = clock;
        if (!scene.HasValue)
            return null;
        var position = scene == CommentaryScene.GoAheadGoal && minute >= 75 ? "goaheadgoal/late" : null;
        return new CommentaryCue(scene.Value, Source, clock, now, position);
    }

    internal static CommentaryCue DescribeAggregate(CommentaryCue goal, MatchSnapshot frame,
        (int Home, int Away)? previous, string scoringTeam)
    {
        if (previous is not { } before || frame.Aggregate is not { } after)
            return null;
        var home = scoringTeam == "Home";
        var expected = (before.Home + (home ? 1 : 0), before.Away + (home ? 0 : 1));
        if (after != expected || Math.Abs((long)after.Home - after.Away) > 1)
            return null;
        return new CommentaryCue(CommentaryScene.AggregateGoalContext, Source, goal.Clock, goal.QueuedAt,
            AggregateCommentary.Position(CommentaryScene.AggregateGoalContext, after, scoringTeam));
    }

    internal static bool IsImportant(CommentaryScene scene) => scene is CommentaryScene.AggregateGoalContext or
        CommentaryScene.GoAheadGoal or CommentaryScene.QuickEqualiser or CommentaryScene.EarlyEqualiser or
        CommentaryScene.MidFirstHalfEqualiser or CommentaryScene.FirstHalfEqualiser or
        CommentaryScene.SecondHalfEqualiser or CommentaryScene.LateEqualiser;

    internal static bool IsFirstHalfOnly(CommentaryScene scene) => scene is CommentaryScene.MidFirstHalfEqualiser or
        CommentaryScene.FirstHalfEqualiser or CommentaryScene.FirstHalfGoalContext or CommentaryScene.FirstHalfCommandingLead or
        CommentaryScene.FirstHalfTwoGoalLead;

    private CommentaryScene? Select(int clock, int minute, int beforeHome, int beforeAway, int home, int away, bool league)
    {
        var beforeMargin = Math.Abs(beforeHome - beforeAway);
        var margin = Math.Abs(home - away);
        if (margin == 0 && beforeMargin > 0)
        {
            if (lastGoalClock.HasValue && (long)clock - lastGoalClock.Value is > 0 and <= 1250)
                return CommentaryScene.QuickEqualiser;
            if (minute <= 15)
                return CommentaryScene.EarlyEqualiser;
            if (minute < 40)
                return CommentaryScene.MidFirstHalfEqualiser;
            if (minute <= 45)
                return CommentaryScene.FirstHalfEqualiser;
            return minute <= 74 ? CommentaryScene.SecondHalfEqualiser : CommentaryScene.LateEqualiser;
        }
        if (beforeMargin == 0 && beforeHome > 0)
            return CommentaryScene.GoAheadGoal;
        if (beforeMargin >= 2 && margin < beforeMargin)
            return margin <= 2 ? CommentaryScene.GoalPullsOneBack : null;
        if (minute >= 75 && margin >= 2)
            return CommentaryScene.LateGameOutOfReach;
        if (minute > 45 && margin >= 3)
            return CommentaryScene.AddingInsultToInjury;
        if (minute is > 15 and <= 45 && margin >= 2)
            return !league ? null : margin == 2 ? CommentaryScene.FirstHalfTwoGoalLead : CommentaryScene.FirstHalfCommandingLead;
        if (minute <= 10)
            return CommentaryScene.EarlyGoalContext;
        if (minute < 35)
            return null;
        if (minute <= 45)
            return CommentaryScene.FirstHalfGoalContext;
        return minute <= 74 ? CommentaryScene.SecondHalfGoalContext : CommentaryScene.LateGoalContext;
    }
}
