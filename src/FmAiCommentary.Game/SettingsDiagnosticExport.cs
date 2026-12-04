using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.UIElements;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
    private VisualElement diagnosticOverlay;
    private string diagnosticDirectory, diagnosticFileName, diagnosticSavedPath, diagnosticError;
    private Task<string> diagnosticFolderChoice, diagnosticSave;
    private bool DiagnosticBusy => diagnosticFolderChoice != null || diagnosticSave != null;

    private void OpenDiagnosticExport()
    {
        if (diagnosticOverlay != null || DiagnosticBusy)
            return;
        diagnosticDirectory ??= DiagnosticFolderPicker.DefaultDirectory();
        diagnosticFileName = PlaybackLog.NewExportFileName();
        diagnosticSavedPath = diagnosticError = null;
        RenderDiagnosticExport();
    }

    private void CloseDiagnosticExport()
    {
        if (!DiagnosticBusy)
            RemoveDiagnosticOverlay();
    }

    private void RemoveDiagnosticOverlay()
    {
        if (diagnosticOverlay != null && !diagnosticOverlay.WasCollected)
            diagnosticOverlay.RemoveFromHierarchy();
        diagnosticOverlay = null;
        if (settingsPanel != null && !settingsPanel.WasCollected)
            settingsPanel.SetEnabled(true);
    }

    private void RenderDiagnosticExport()
    {
        RemoveDiagnosticOverlay();
        if (!panelOpen || settingsHost == null || settingsHost.WasCollected)
            return;

        var overlay = diagnosticOverlay = new VisualElement();
        overlay.style.position = Position.Absolute;
        overlay.style.top = overlay.style.bottom = overlay.style.left = overlay.style.right = 0;
        overlay.style.backgroundColor = new Color(0.02f, 0.03f, 0.04f, 0.74f);
        overlay.style.justifyContent = Justify.Center;
        overlay.style.alignItems = Align.Center;
        if (settingsFontDefinition is not null)
            overlay.style.unityFontDefinition = settingsFontDefinition;

        var card = new VisualElement();
        card.style.backgroundColor = new Color(0.095f, 0.12f, 0.13f);
        card.style.width = Length.Percent(91);
        card.style.maxWidth = 560;
        card.style.paddingLeft = card.style.paddingRight = 25;
        card.style.paddingTop = card.style.paddingBottom = 18;
        SettingsOutline(card, SettingsRule, 13);
        overlay.Add(card);

        var heading = SettingsBar(card);
        var title = SettingsLabel(diagnosticSavedPath == null ? "导出诊断日志" : "日志已保存", 40);
        title.style.fontSize = 24;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        if (diagnosticSavedPath != null)
            title.style.color = SettingsAccent;
        heading.Add(title);
        var close = AddSettingsButton(heading, "×", CloseDiagnosticExport);
        ClearThemeFrame(close);
        close.style.fontSize = 22;
        close.SetEnabled(!DiagnosticBusy);

        if (diagnosticSavedPath == null)
        {
            AddSettingsHint(card, "将当前保留的诊断记录保存为一个文件。");
            AddSettingsHint(card, "保存到");
            var destination = SettingsBar(card);
            destination.style.flexWrap = Wrap.Wrap;
            AddDiagnosticPath(destination, diagnosticDirectory);
            var choose = AddSecondaryButton(destination, "选择文件夹…", 126, ChooseDiagnosticDirectory);
            choose.SetEnabled(!DiagnosticBusy);
            AddSettingsHint(card, "文件名");
            AddDiagnosticPath(card, diagnosticFileName);
        }
        else
        {
            AddSettingsHint(card, "可以把这个文件发给维护者。");
            AddDiagnosticPath(card, diagnosticSavedPath);
        }

        if (DiagnosticBusy || diagnosticError != null)
            AddSettingsHint(card, diagnosticError ?? (diagnosticSave != null ? "正在保存诊断日志…" : "请选择文件夹。"));

        var actions = SettingsBar(card);
        actions.style.justifyContent = Justify.FlexEnd;
        actions.style.flexWrap = Wrap.Wrap;
        actions.style.marginTop = 16;
        var secondary = diagnosticSavedPath == null
            ? AddSecondaryButton(actions, "取消", 76, CloseDiagnosticExport)
            : AddSecondaryButton(actions, "打开所在文件夹", 139, OpenSavedDiagnosticDirectory);
        secondary.SetEnabled(!DiagnosticBusy);
        var primary = diagnosticSavedPath == null
            ? AddSettingsButton(actions, "保存", SaveDiagnosticExport)
            : AddSettingsButton(actions, "完成", CloseDiagnosticExport);
        StyleSettingsPrimary(primary);
        primary.style.width = 82;
        primary.style.height = 39.25f;
        primary.style.marginLeft = 8;
        primary.SetEnabled(!DiagnosticBusy);

        settingsPanel.SetEnabled(false);
        settingsHost.rootVisualElement.Add(overlay);
    }

    [HideFromIl2Cpp]
    private void AddDiagnosticPath(VisualElement parent, string value)
    {
        var field = SettingsLabel(value, 36);
        field.style.whiteSpace = WhiteSpace.Normal;
        field.style.flexGrow = 1;
        field.style.minWidth = 0;
        field.style.height = StyleKeyword.Auto;
        field.style.paddingTop = field.style.paddingBottom = 8;
        field.style.paddingLeft = field.style.paddingRight = 8;
        field.style.backgroundColor = new Color(0.067f, 0.09f, 0.098f);
        SettingsOutline(field, SettingsRule, 7);
        parent.Add(field);
    }

    [HideFromIl2Cpp]
    private static void StyleSettingsPrimary(Button button)
    {
        button.style.backgroundImage = StyleKeyword.None;
        button.style.backgroundColor = SettingsAccent;
        button.style.color = new Color(0.10f, 0.16f, 0.10f);
        SettingsOutline(button, Color.clear, 7);
        button.style.borderLeftWidth = button.style.borderRightWidth = button.style.borderTopWidth = button.style.borderBottomWidth = 0;
    }

    private void ChooseDiagnosticDirectory()
    {
        if (DiagnosticBusy)
            return;
        diagnosticError = null;
        try { diagnosticFolderChoice = DiagnosticFolderPicker.ChooseAsync(diagnosticDirectory); }
        catch (Exception) { diagnosticError = "无法打开文件夹选择窗口，可以使用当前目录保存。"; }
        RenderDiagnosticExport();
    }

    private void SaveDiagnosticExport()
    {
        if (DiagnosticBusy)
            return;
        diagnosticError = null;
        while (modelLog.TryDequeue(out var message))
            Record(message);
        diagnosticSave = playbackLog.ExportAsync(diagnosticDirectory, diagnosticFileName);
        RenderDiagnosticExport();
    }

    private void UpdateDiagnosticExport()
    {
        if (diagnosticFolderChoice is { IsCompleted: true } picked)
        {
            diagnosticFolderChoice = null;
            if (picked.IsCompletedSuccessfully)
                diagnosticDirectory = picked.Result ?? diagnosticDirectory;
            else
            {
                _ = picked.Exception;
                diagnosticError = "无法选择文件夹，可以重试，或使用当前目录保存。";
            }
            if (diagnosticOverlay != null)
                RenderDiagnosticExport();
        }

        if (diagnosticSave is not { IsCompleted: true } saved)
            return;
        diagnosticSave = null;
        if (saved.IsCompletedSuccessfully)
            diagnosticSavedPath = saved.Result;
        else
        {
            _ = saved.Exception;
            diagnosticError = "未能保存诊断日志。请检查磁盘空间或文件夹权限，也可以换一个文件夹重试。";
        }
        if (diagnosticOverlay != null)
            RenderDiagnosticExport();
    }

    private void OpenSavedDiagnosticDirectory()
    {
        try
        {
            using var explorer = Process.Start(new ProcessStartInfo(Path.GetDirectoryName(diagnosticSavedPath))
                { UseShellExecute = true });
        }
        catch (Exception)
        {
            diagnosticError = "未能打开文件夹，可以按上面的路径手动打开。";
            RenderDiagnosticExport();
        }
    }
}
