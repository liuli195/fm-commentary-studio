using System;
using FM.Match;
using HarmonyLib;

namespace FmAiCommentary;

internal static class OpeningStageObserver
{
    private static Action<MatchPlaybackController, OpeningStage> receive;
    private static readonly Harmony Hooks = new("fm-ai-commentary.opening-stages");

    internal static void Install(Action<MatchPlaybackController, OpeningStage> observe, Action<string> log)
    {
        receive = observe;
        Connect(typeof(TeamLineupState), nameof(Lineup));
        Connect(typeof(KickOffState), nameof(Waiting));
        Connect(typeof(LiveMatchPlaybackState), nameof(Live));

        void Connect(Type type, string handler)
        {
            try
            {
                Hooks.Patch(AccessTools.DeclaredMethod(type, "OnStateEnter"),
                    postfix: new HarmonyMethod(typeof(OpeningStageObserver), handler));
            }
            catch (Exception e) { log($"无法监听开场阶段 {type.Name}，{e.GetType().Name}。"); }
        }
    }

    internal static void Detach()
    {
        receive = null;
        Hooks.UnpatchSelf();
    }

    private static void Lineup(TeamLineupState __instance) => Notify(__instance, OpeningStage.Lineup);
    private static void Waiting(KickOffState __instance) => Notify(__instance, OpeningStage.WaitingForKickoff);
    private static void Live(LiveMatchPlaybackState __instance) => Notify(__instance, OpeningStage.Live);

    private static void Notify(MatchPlaybackFSMState state, OpeningStage stage)
    {
        try { receive?.Invoke(state.Controller, stage); }
        catch (Exception) { /* Never interrupt a game state transition. */ }
    }
}
