using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using FM.UI;

namespace FmAiCommentary;

internal static class SaveLoadObserver
{
    private const string Owner = "fm-ai-commentary.save-stats";
    private static SaveStatisticsSession session;
    private static Action<string> report;
    private static (SI.Core.Record Record, string Path) selectedFile;

    internal static void Install(SaveStatisticsSession statistics, Action<string> reportLoad)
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
            report = reportLoad;
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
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
    }

    internal static void Detach()
    {
        session = null;
        report = null;
        selectedFile = default;
    }

    private static void CaptureSelectedFile(MapFileBrowserEntryToSaveReferenceEventContext __instance,
        MapFileBrowserEntryToSaveReferenceEvent __0)
    {
        if (session == null)
            return;
        selectedFile = default;
        try
        {
            var path = SaveStatisticsSession.Identify(new[] { __instance?.m_filePath });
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
        var loadStarted = DateTime.UtcNow;
        var mappedSelection = selectedFile;
        selectedFile = default;
        try
        {
            inWorld = MultiplayerManager.Exists() && MultiplayerManager.Instance.GameState is GameState.GameWorld or GameState.Match;
            var values = new List<string>();
            var fieldTypes = new Dictionary<string, int>(StringComparer.Ordinal);
            if (__0 != null)
            {
                foreach (var entry in __0)
                {
                    var value = entry.Value;
                    var type = value?.DataType?.FullName ?? "空";
                    fieldTypes[type] = fieldTypes.TryGetValue(type, out var count) ? count + 1 : 1;
                    switch (type)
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
            if (__0 != null && mappedSelection.Record != null && mappedSelection.Record.Pointer == __0.Pointer &&
                values.Any(value => SaveStatisticsSession.MatchesSelectedFileName(value, mappedSelection.Path)))
                values.Add(mappedSelection.Path);
            var browserLocations = ReadBrowserLocations();
            var identity = SaveStatisticsSession.Identify(values, browserLocations);
            var browserIdentity = identity;
            if (values.Any(value => SaveStatisticsSession.IsRelativeSavePath(value) && Path.GetFileName(value) == value))
            {
                var applicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var preferences = string.IsNullOrEmpty(applicationData) ? null : Path.Combine(applicationData,
                    "Sports Interactive", "Football Manager 27", "Preferences");
                identity = SaveStatisticsSession.Identify(values, browserLocations, SaveStatisticsSession.ReadPreviousSavePaths(preferences));
            }
            if (identity != null && browserIdentity == null)
            {
                var candidate = identity;
                var previousAccess = File.GetLastAccessTimeUtc(candidate);
                session.Loading(candidate, inWorld, () => ConfirmPreferenceRead(candidate, previousAccess, loadStarted));
                report?.Invoke("游戏设置找到同名存档，等待核对本次读档确实读取了该文件。未记录路径或存档名。");
            }
            else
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
                    SaveStatisticsSession.ResolveInDirectory(directory, value) != null)).ToArray();
                report?.Invoke($"读档入口未取得唯一标识：字段 {shape}；仅存档名 {names} 项，包含目录的相对路径 {relativePaths} 项，" +
                    $"完整存档路径 {absolute} 项，其他存档路径格式 {rejected} 项；" +
                    $"游戏最近目录匹配 {probes.ElementAtOrDefault(0)} 项，默认目录匹配 {probes.ElementAtOrDefault(1)} 项。未记录任何路径或存档名。");
            }
            else if (browserIdentity != null)
                report?.Invoke("读档入口已核实唯一文件，等待游戏完成载入。未记录路径或存档名。");
        }
        catch (Exception error)
        {
            // A game version with a different record shape must never interrupt its load.
            session.Loading(null, inWorld);
            report?.Invoke($"读档入口无法读取字段：{error.GetType().Name}。未记录任何路径或存档名。");
        }
    }

    private static void CaptureError()
    {
        selectedFile = default;
        session?.Failed();
    }

    private static bool ConfirmPreferenceRead(string path, DateTime previousAccess, DateTime loadStarted)
    {
        try
        {
            var access = File.GetLastAccessTimeUtc(path);
            var current = SaveStatisticsSession.ConfirmsFileRead(previousAccess, access, loadStarted, DateTime.UtcNow);
            report?.Invoke(current ? "已确认本次载入时读取了设置中的同名文件。" :
                "未取得本次载入读取该同名文件的证据，保留本次运行统计。");
            return current;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
        var absolute = Path.IsPathFullyQualified(value);
        if (string.Equals(Path.GetExtension(value), ".fm", StringComparison.OrdinalIgnoreCase))
        {
            if (absolute)
                return "完整存档路径";
            if (!SaveStatisticsSession.IsRelativeSavePath(value))
                return "其他存档路径格式";
            return value == Path.GetFileName(value) ? "仅存档名" : "包含目录的相对路径";
        }
        return absolute ? "其他绝对位置" : "其他值";
    }
}
