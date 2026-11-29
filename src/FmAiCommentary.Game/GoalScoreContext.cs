using System;

namespace FmAiCommentary;

internal sealed class GoalScoreContext
{
    private const double ConfirmationDelay = 6;
    internal const double PlaybackWindow = 4;
    internal const string Source = "goal-context";
    private CommentaryCue pending;
    private int? lastContextClock;
    private bool earlyContextPublished;
    private string scoringTeam;

    internal void Reset()
    {
        ClearPending();
        lastContextClock = null;
        earlyContextPublished = false;
    }

    internal void ClearPending() => pending = null;

    internal void Confirm(int clock, int beforeHome, int beforeAway, MatchSnapshot frame, double now,
        bool videoConfirmed)
    {
        pending = null;
        var home = frame.HomeGoals;
        var away = frame.AwayGoals;
        if ((long)home + away - beforeHome - beforeAway != 1 || home < beforeHome || away < beforeAway)
            return;
        var minute = Math.Max(1, clock / 250 + 1);
        var scene = Select(clock, minute, beforeHome, beforeAway, home, away, frame.IsDomesticLeague);
        if (!scene.HasValue && frame.Aggregate is { } aggregate && aggregate.Home == aggregate.Away)
            scene = CommentaryScene.AggregateGoalContext;
        if (!scene.HasValue || (scene == CommentaryScene.EarlyGoalContext && earlyContextPublished && !frame.Aggregate.HasValue))
            return;
        scoringTeam = home > beforeHome ? "Home" : "Away";
        var position = scene == CommentaryScene.GoAheadGoal && minute >= 75 ? "goaheadgoal/late" : null;
        pending = new CommentaryCue(scene.Value, Source, clock, now + (videoConfirmed ? 0 : ConfirmationDelay), position);
    }

    internal CommentaryCue Take(double now, (int Home, int Away)? aggregate)
    {
        if (pending == null || pending.QueuedAt > now)
            return null;
        var cue = pending;
        pending = null;
        if (now - cue.QueuedAt > PlaybackWindow)
            return null;
        lastContextClock = cue.Clock;
        if (aggregate is { } score)
            return new CommentaryCue(CommentaryScene.AggregateGoalContext, Source, cue.Clock, cue.QueuedAt,
                AggregateCommentary.Position(CommentaryScene.AggregateGoalContext, score, scoringTeam));
        if (cue.Scene == CommentaryScene.AggregateGoalContext)
            return null;
        if (cue.Scene == CommentaryScene.EarlyGoalContext)
            earlyContextPublished = true;
        return cue;
    }

    internal static bool IsFirstHalfOnly(CommentaryScene scene) => scene is CommentaryScene.MidFirstHalfEqualiser or
        CommentaryScene.FirstHalfEqualiser or CommentaryScene.FirstHalfGoalContext or CommentaryScene.FirstHalfCommandingLead or
        CommentaryScene.FirstHalfTwoGoalLead;

    private CommentaryScene? Select(int clock, int minute, int beforeHome, int beforeAway, int home, int away, bool league)
    {
        var beforeMargin = Math.Abs(beforeHome - beforeAway);
        var margin = Math.Abs(home - away);
        if (margin == 0 && beforeMargin > 0)
        {
            if (lastContextClock.HasValue && (long)clock - lastContextClock.Value is > 0 and <= 1250)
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
