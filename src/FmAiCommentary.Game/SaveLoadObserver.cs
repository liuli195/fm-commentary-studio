using System;
using System.Collections.Generic;
using HarmonyLib;
using FM.UI;

namespace FmAiCommentary;

internal static class SaveLoadObserver
{
    private const string Owner = "fm-ai-commentary.save-stats";
    private static SaveStatisticsSession session;

    internal static void Install(SaveStatisticsSession statistics)
    {
        var type = typeof(LoadGameHandlerModule);
        var harmony = new Harmony(Owner);
        try
        {
            var load = AccessTools.Method(type, nameof(LoadGameHandlerModule.StartLoadingSave), new[] { typeof(SI.Core.Record) });
            var failure = AccessTools.Method(type, nameof(LoadGameHandlerModule.ShowErrorDialog), new[] { typeof(string) });
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureLoad)));
            harmony.Patch(failure, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureError)));
            session = statistics;
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
    }

    internal static void Detach() => session = null;

    private static void CaptureLoad(SI.Core.Record __0)
    {
        if (session == null)
            return;
        // On uncertainty, wait for a world transition before abandoning the old statistics.
        var inWorld = true;
        try
        {
            inWorld = MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState is GameState.GameWorld or GameState.Match;
            var values = new List<string>();
            if (__0 != null)
            {
                foreach (var entry in __0)
                {
                    var value = entry.Value;
                    switch (value?.DataType?.FullName)
                    {
                        case "System.String":
                            values.Add(value.AsString());
                            break;
                        case "FM.UI.FileBrowserEntryReference":
                            if (value.Get()?.TryCast<FileBrowserEntryReference>() is { IsFile: true } selected)
                                values.Add(SaveStatisticsSession.FileEntryPath(selected.Path, selected.Name));
                            break;
                    }
                }
            }
            session.Loading(SaveStatisticsSession.Identify(values), inWorld);
        }
        catch (Exception)
        {
            // A game version with a different record shape must never interrupt its load.
            session.Loading(null, inWorld);
        }
    }

    private static void CaptureError() => session?.Failed();
}
