using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal sealed class MatchFlowContext
{
    private readonly List<(CommentaryScene Scene, string Team, int Clock)> actions = new();
    private readonly Dictionary<CommentaryScene, int> lastPlayed = new();
    private readonly Dictionary<string, int> lastGoalForTeam = new();
    private int? lastAction;
    private int? lastSetPiece;
    private (int Clock, string Team)? lastGoal;

    internal void Reset()
    {
        actions.Clear();
        lastPlayed.Clear();
        lastGoalForTeam.Clear();
        lastAction = null;
        lastSetPiece = null;
        lastGoal = null;
    }

    internal void StartFrame(int clock) => lastAction ??= clock;

    internal void Pause(int clock) => lastAction = clock;

    internal void MarkHalftime(int clock)
    {
        actions.Clear();
        Pause(clock);
    }

    internal void RecordGoal(int clock, string team)
    {
        lastAction = clock;
        lastGoal = (clock, team);
        lastGoalForTeam[team] = clock;
    }

    internal IEnumerable<CommentaryScene> Observe(CommentaryScene scene, MatchSignal signal, MatchSnapshot frame)
    {
        var attack = IsAttack(scene);
        var shot = IsShot(scene);
        var setPiece = scene is CommentaryScene.CornerAwarded or CommentaryScene.CornerTaken or
            CommentaryScene.CornerAfterDefence or CommentaryScene.FreeKickAwarded or CommentaryScene.FreeKickTaken or
            CommentaryScene.FoulFreeKickSequence;
        if (attack || shot || scene is CommentaryScene.CornerAwarded or CommentaryScene.CornerTaken or
            CommentaryScene.FreeKickAwarded or CommentaryScene.FreeKickTaken or CommentaryScene.PenaltyAppeal or CommentaryScene.SittingBack)
            lastAction = signal.Clock;
        if (setPiece)
            lastSetPiece = signal.Clock;
        if (signal.Team is not ("Home" or "Away"))
            yield break;
        if (attack || shot || scene == CommentaryScene.CornerAwarded)
        {
            actions.RemoveAll(item => (long)signal.Clock - item.Clock > 800);
            var action = (scene, signal.Team, signal.Clock);
            if (actions.Contains(action))
                yield break;
            actions.Add(action);
        }
        if (lastSetPiece.HasValue && (long)signal.Clock - lastSetPiece.Value is >= 0 and <= 150)
            yield break;

        var current = actions.Where(item => (long)signal.Clock - item.Clock is >= 0 and <= 400).ToArray();
        var currentAttacks = current.Where(item => IsAttack(item.Scene)).ToArray();
        var sameTeamAttacks = currentAttacks.Where(item => item.Team == signal.Team).ToArray();
        var attackCount = sameTeamAttacks.Length;
        var shotCount = current.Count(item => item.Team == signal.Team && IsShot(item.Scene));
        var switches = 0;
        for (var index = 1; index < currentAttacks.Length; index++)
            if (currentAttacks[index].Team != currentAttacks[index - 1].Team)
                switches++;
        if (attackCount >= 6 && (long)sameTeamAttacks[^1].Clock - sameTeamAttacks[0].Clock >= 180 &&
            CanOffer(CommentaryScene.SustainedPressure, signal.Clock))
            yield return CommentaryScene.SustainedPressure;
        if (switches >= 3 && CanOffer(CommentaryScene.OpenMatch, signal.Clock))
            yield return CommentaryScene.OpenMatch;
        if (switches >= 5 && CanOffer(CommentaryScene.EndToEnd, signal.Clock))
            yield return CommentaryScene.EndToEnd;
        if (shotCount >= 3 && !(lastGoalForTeam.TryGetValue(signal.Team, out var teamGoal) &&
            (long)signal.Clock - teamGoal is >= 0 and <= 500) && CanOffer(CommentaryScene.RepeatedChances, signal.Clock))
            yield return CommentaryScene.RepeatedChances;

        var lead = signal.Team == "Home" ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
        if (signal.Clock >= 18750)
        {
            if (scene == CommentaryScene.SittingBack && lead > 0 && CanOffer(CommentaryScene.ProtectingLead, signal.Clock))
                yield return CommentaryScene.ProtectingLead;
            if (attack && lead < 0 && attackCount >= 3 && CanOffer(CommentaryScene.ChasingEqualiser, signal.Clock))
                yield return CommentaryScene.ChasingEqualiser;
            if (attackCount >= 6 && (shotCount >= 2 ||
                current.Count(item => item.Team == signal.Team && item.Scene == CommentaryScene.CornerAwarded) >= 2) &&
                CanOffer(CommentaryScene.LateSiege, signal.Clock))
                yield return CommentaryScene.LateSiege;
        }
        if (lastGoal is { } goal && goal.Team != signal.Team && (long)signal.Clock - goal.Clock is >= 0 and <= 400 &&
            attackCount >= 3 && CanOffer(CommentaryScene.ResponseAfterConceding, signal.Clock))
            yield return CommentaryScene.ResponseAfterConceding;

        var prior = DominatingSide(actions.Where(item => (long)signal.Clock - item.Clock is > 400 and <= 800 && IsAttack(item.Scene))
            .Select(item => item.Team));
        var present = DominatingSide(currentAttacks.Select(item => item.Team));
        if (prior != null && present != null && prior != present && CanOffer(CommentaryScene.MomentumShift, signal.Clock))
            yield return CommentaryScene.MomentumShift;
    }

    private bool CanOffer(CommentaryScene scene, int clock) =>
        !lastPlayed.TryGetValue(scene, out var previous) || (long)clock - previous >= 1800;

    internal void MarkPlayed(CommentaryScene scene, int clock)
    {
        lastPlayed[scene] = clock;
        if (scene == CommentaryScene.QuietSpell && lastAction < clock)
            lastAction = clock;
    }

    private static bool IsAttack(CommentaryScene scene) => scene is CommentaryScene.AttackingPressure or
        CommentaryScene.DangerousAttack or CommentaryScene.CounterAttack or CommentaryScene.RunAtPace or
        CommentaryScene.ThroughBall or CommentaryScene.CutsInside || MatchCommentary.IsCross(scene);

    private static bool IsShot(CommentaryScene scene) => MatchCommentary.IsShotAction(scene) ||
        scene is CommentaryScene.Woodwork or CommentaryScene.BlockedShot;

    private static string DominatingSide(IEnumerable<string> teams) => teams.GroupBy(team => team)
        .OrderByDescending(group => group.Count()).FirstOrDefault(group => group.Count() >= 3)?.Key;

    internal bool CanOfferQuietInterval(int clock) =>
        clock > 1000 && lastAction.HasValue && (long)clock - lastAction.Value >= 6500;
}
