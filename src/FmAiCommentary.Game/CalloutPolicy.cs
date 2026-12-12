using System;
using System.Collections.Generic;

namespace FmAiCommentary;

internal readonly record struct CalloutActor(int Id, string Team, CalloutRole Role, int Index, string Code)
{
    internal static CalloutActor? From(MatchSignal signal, CommentaryScene scene)
    {
        if (CalloutScript.EventRole(scene) is not { } role) return null;
        if (scene is CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence && signal.Code != MatchPlayer.InterceptionEvent ||
            scene is CommentaryScene.Tackle or CommentaryScene.RunStopped && signal.Code != "EventPerfectSlideTackle") return null;
        if (scene == CommentaryScene.ShotBlockedSequence) role = CalloutRole.Defender;
        return new(signal.PlayerId, signal.Team, role, signal.Index, signal.Code);
    }
}
internal readonly record struct CalloutDecision(Guid Match, CalloutActor? Actor, Recording Name, string Reason,
    double? SinceLast = null, bool Bypass = false);

internal sealed class CalloutPolicy
{
    private Guid current;
    private readonly Dictionary<int, double> heard = new();

    internal static bool IntervalException(CommentaryScene scene, string code) =>
        MatchCommentary.IsScoredGoal(scene) || scene == CommentaryScene.GreatSave || MatchSignal.IsPenaltySave(code) ||
        code is "EventGreatSaveTippedWide" or "EventClearedOffLine" or "EventBlockedOnLine";

    internal void NameAudible(CalloutDecision decision, double now)
    {
        if (current == decision.Match && decision.Name != null && decision.Actor is { } actor)
            heard[actor.Id] = now;
    }

    internal CalloutDecision Choose(Guid match, CommentaryCue cue, RecordingSelection selection, IReadOnlyList<MatchPlayer> roster,
        Func<MatchPlayer, Recording> ready, PromptSettings.CalloutSettings settings, double now)
    {
        if (current != match)
        {
            current = match;
            heard.Clear();
        }
        if (cue.ReplayOf != null || cue.Actor is not { } actor) return new(match, null, null, "非点名事件");
        if (cue.ConflictingShooter) return new(match, actor, null, "起脚人与射门结果身份不一致");
        if (cue.ShootoutKick.HasValue && selection?.Scene == CommentaryScene.ShootoutMatchPoint)
            return new(match, actor, null, "下一罚主罚者未确认");
        if (cue.Shooter is { } shooter && actor.Role is CalloutRole.Keeper or CalloutRole.Defender &&
            shooter.Team == actor.Team)
            return new(match, actor, null, "防守方与本次射门同队");
        if (cue.Scene is CommentaryScene.BlockedShot or CommentaryScene.ShotBlockedSequence &&
            selection?.Subject == CalloutRole.Shooter)
        {
            if (cue.Shooter is not { } shot || actor.Team is not ("Home" or "Away"))
                return new(match, actor, null, "封堵未对应到对手的本次射门");
            actor = shot;
        }
        if (selection?.Subject != actor.Role) return new(match, actor, null, "正文不适用");
        if (MatchPlayer.Resolve(actor.Team, new[] { actor.Id }, roster) is not { } player)
            return new(match, actor, null, "未确认球员或播报名");
        if (ready(player) is not { } clip) return new(match, actor, null, "本场音色的名字未就绪");
        var exception = settings.关键事件例外 && IntervalException(cue.Scene, actor.Code);
        var previous = heard.TryGetValue(actor.Id, out var last);
        var within = previous && now < last + settings.间隔秒数;
        if (!exception && within)
            return new(match, actor, null, "该球员点名间隔未到", now - last);
        return new(match, actor, clip, null, previous ? now - last : null, within);
    }
}
