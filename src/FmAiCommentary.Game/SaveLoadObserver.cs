using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using FM.GamePlugin;
using FM.UI;

namespace FmAiCommentary;

internal static class SaveLoadObserver
{
    private const string Owner = "fm-ai-commentary.save-history";
    private static SaveHistorySession session;
    private static Action<string> report;
    private static bool captureHistory;
    private static (SI.Core.Record Record, string Path) selectedFile;

    internal static void Install(SaveHistorySession history, Action<string> reportLoad, bool enableHistory)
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
            report = reportLoad;
            captureHistory = enableHistory;
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
        if (enableHistory)
            InstallHistoryHooks(harmony);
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

    private static void InstallHistoryHooks(Harmony harmony)
    {
        try
        {
            var mapped = AccessTools.Method(typeof(MapFileBrowserEntryToSaveReferenceEventContext),
                nameof(MapFileBrowserEntryToSaveReferenceEventContext.FillEvent), new[] { typeof(MapFileBrowserEntryToSaveReferenceEvent) });
            if (mapped != null)
                harmony.Patch(mapped, postfix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureSelectedFile)));
        }
        catch (Exception)
        {
            // The extra file-browser source is optional on game versions whose primary load source works alone.
        }
        try
        {
            var save = AccessTools.Method(typeof(SaveGameHandlerModule), "DoSaveGame", new[] { typeof(SI.Core.Record) });
            if (save != null) harmony.Patch(save, prefix: new HarmonyMethod(typeof(SaveLoadObserver), nameof(CaptureSave)));
        }
        catch (Exception) { /* A version without this event can still use the originally loaded file. */ }
    }

    internal static void Detach()
    {
        session = null;
        report = null;
        captureHistory = false;
        selectedFile = default;
    }

    private static void CaptureSelectedFile(MapFileBrowserEntryToSaveReferenceEventContext __instance,
        MapFileBrowserEntryToSaveReferenceEvent __0)
    {
        if (session == null || !captureHistory)
            return;
        selectedFile = default;
        try
        {
            var path = SaveHistorySession.Identify(new[] { __instance?.m_filePath });
            if (path != null && __0?.SaveGameRecord is { } selected)
                selectedFile = (selected, path);
        }
        catch (Exception)
        {
            // Reading optional selection information must leave the game's own path intact.
        }
    }

    private static void CaptureLoad(SI.Core.Record __0)
    {
        if (session == null)
            return;
        // On uncertainty, wait for a world transition before abandoning the old statistics.
        var inWorld = true;
        var mappedSelection = selectedFile;
        selectedFile = default;
        try
        {
            inWorld = MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState is GameState.GameWorld or GameState.Match;
            if (!captureHistory)
            {
                session.Loading(null, inWorld);
                return;
            }
            var fieldTypes = new Dictionary<string, int>(StringComparer.Ordinal);
            var values = RecordPaths(__0, fieldTypes);
            if (__0 != null && mappedSelection.Record != null && mappedSelection.Record.Pointer == __0.Pointer &&
                values.Any(value => SaveHistorySession.MatchesSelectedFileName(value, mappedSelection.Path)))
                values.Add(mappedSelection.Path);
            var browserLocations = ReadBrowserLocations();
            var identity = SaveHistorySession.Identify(values, browserLocations);
            session.Loading(identity, inWorld);
            if (identity == null)
            {
                var shape = fieldTypes.Count == 0 ? "无字段" : string.Join("、", fieldTypes.OrderBy(item => item.Key)
                    .Select(item => $"{item.Key}×{item.Value}"));
                var names = values.Count(value => ClassifyPath(value) == "仅存档名");
                var relativePaths = values.Count(value => ClassifyPath(value) == "包含目录的相对路径");
                var absolute = values.Count(value => ClassifyPath(value) == "完整存档路径");
                var rejected = values.Count(value => ClassifyPath(value) == "其他存档路径格式");
                var probes = browserLocations.Select(directory => values.Count(value =>
                    SaveHistorySession.ResolveInDirectory(directory, value) != null)).ToArray();
                report?.Invoke($"读档入口未取得唯一标识：字段 {shape}；仅存档名 {names} 项，包含目录的相对路径 {relativePaths} 项，" +
                    $"完整存档路径 {absolute} 项，其他存档路径格式 {rejected} 项；" +
                    $"游戏最近目录匹配 {probes.ElementAtOrDefault(0)} 项，默认目录匹配 {probes.ElementAtOrDefault(1)} 项。未记录任何路径或存档名。");
            }
            else
                report?.Invoke("读档入口已核实唯一文件，等待游戏完成载入。未记录路径或存档名。");
        }
        catch (Exception error)
        {
            // A game version with a different record shape must never interrupt its load.
            session.Loading(null, inWorld);
            report?.Invoke($"读档入口无法读取字段：{error.GetType().Name}。未记录任何路径或存档名。");
        }
    }

    private static List<string> RecordPaths(SI.Core.Record record, Dictionary<string, int> fieldTypes = null)
    {
        var values = new List<string>();
        if (record != null)
        {
            foreach (var entry in record)
            {
                var value = entry.Value;
                var type = value?.DataType?.FullName ?? "空";
                if (fieldTypes != null) fieldTypes[type] = fieldTypes.TryGetValue(type, out var count) ? count + 1 : 1;
                switch (type)
                {
                    case "System.String":
                        values.Add(value.AsString());
                        break;
                    case "FM.UI.FileBrowserEntryReference":
                        if (value.Get()?.TryCast<FileBrowserEntryReference>() is { IsFile: true } selected)
                            values.Add(SaveHistorySession.FileEntryPath(selected.Path, selected.Name));
                        break;
                }
            }
        }
        if (SaveHistorySession.SplitRecordPath(values) is { } splitPath)
            values.Add(splitPath);
        return values;
    }

    private static void CaptureSave(SI.Core.Record __0)
    {
        if (session == null || !captureHistory) return;
        try { session.Saving(SaveHistorySession.Identify(RecordPaths(__0), ReadBrowserLocations())); }
        catch (Exception) { session.Saving(null); }
    }

    private static void CaptureError()
    {
        selectedFile = default;
        session?.Failed();
    }

    private static void CaptureLoadedSave(uint __0)
    {
        if (__0 == (uint)InteropEventIDs.EventFmxLoadedSaveGame)
            session?.ConfirmLoaded();
        else if (captureHistory && __0 == (uint)InteropEventIDs.EventFmxSaveGameCompleted)
            session?.Saved();
    }

    private static string[] ReadBrowserLocations()
    {
        try
        {
            return FileBrowserHandler.Exists() && FileBrowserHandler.Instance is { } browser
                ? new[] { browser.LastSavePath, browser.DefaultSavePath } : Array.Empty<string>();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    private static string ClassifyPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "空";
        if (string.Equals(value, ".fm", StringComparison.OrdinalIgnoreCase))
            return "存档扩展名";
        var absolute = Path.IsPathFullyQualified(value);
        if (string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase))
        {
            if (absolute)
                return "完整存档路径";
            if (!SaveHistorySession.IsRelativeSavePath(value))
                return "其他存档路径格式";
            return value == Path.GetFileName(value) ? "仅存档名" : "包含目录的相对路径";
        }
        return absolute ? "其他绝对位置" : "其他值";
    }
}
