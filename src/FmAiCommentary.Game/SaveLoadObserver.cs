using System;
using HarmonyLib;
using FM.GamePlugin;
using FM.UI;

namespace FmAiCommentary;

internal static class SaveLoadObserver
{
    private const string Owner = "fm-ai-commentary.save-history";
    private static SaveHistorySession session;
    internal static void Install(SaveHistorySession history)
    {
        var type = typeof(LoadGameHandlerModule);
        var harmony = new Harmony(Owner);
        try
        {
            var load = AccessTools.Method(type, nameof(LoadGameHandlerModule.StartLoadingSave), new[] { typeof(SI.Core.Record) });
            var failure = AccessTools.Method(type, nameof(LoadGameHandlerModule.ShowErrorDialog), new[] { typeof(string) });
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureLoad)));
            harmony.Patch(failure, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureError)));
            session = history;
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
        try
        {
            var receive = AccessTools.Method(typeof(GameReceiver), nameof(GameReceiver.SendEvent));
            if (receive != null)
                harmony.Patch(receive, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureLoadedSave)));
        }
        catch (Exception)
        {
            // The world transition remains available on versions with a different game event entry point.
        }
    }

    internal static void Detach() => session = null;

    private static void CaptureLoad()
    {
        var inWorld = true;
        try
        {
            inWorld = MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState is GameState.GameWorld or GameState.Match;
        }
        catch (Exception) { /* Wait for the next world transition. */ }
        session?.Loading(inWorld);
    }

    private static void CaptureError()
    {
        session?.Failed();
    }

    private static void CaptureLoadedSave(uint __0)
    {
        if (__0 == (uint)InteropEventIDs.EventFmxLoadedSaveGame)
            session?.ConfirmLoaded();
    }
}
