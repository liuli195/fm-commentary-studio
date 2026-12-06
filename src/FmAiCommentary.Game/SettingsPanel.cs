using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
    private int usageDays = 30;
    private int usageRevision;
    private DateTime usageDate;
    private float nextUsageRefresh;
    private Task<UsageTotals> usageRead;
    private const string UsageAverageNote = "场均用量 = 总用量 ÷ 比赛场数。词元是解说模型计量文字的单位。";
    private Label usagePeriod, usageWarning, usageFootnote;
    private readonly Label[] usageMissingNotes = new Label[3];
    private readonly (Label Label, UsageNumber Number)[] usageValues = new (Label, UsageNumber)[6];
    private (Label Label, UsageNumber Number) usageCacheMissed, usageCacheRead;
    private Label usageCacheRate;
    private bool retryUsage;
    private bool showMatchUsage;
    private Guid? selectedUsageMatch;
    private Task<MatchUsageHistory> matchRead;
    private MatchUsageHistory matchHistory;
    private ScrollView matchList;
    private VisualElement matchDetails;
    private Button selectedMatchButton;
    private int visibleMatches;

    private enum SettingsTab { Services, Style, Usage }
    private SettingsTab settingsTab;
    private JsonObject settingsDraft;
    private bool configFileError;
    private GenericDropdownMenu protocolMenu;
    private VisualElement voicePicker;
    private Button settingsSaveButton;
    private bool settingsServicesEdited, settingsStyleEdited;
    private JsonObject savedSettingsView;
    private VisualElement profileDialog;
    private CancellationTokenSource catalogCancellation;
    private Task<CatalogModel[]> modelCatalog;
    private Action<CatalogModel[]> showModelCatalog;
    private Task<bool> voiceSaveCheck;
    private string voiceSaveDraft;
    private Toggle rebuildVoice;
    private bool rebuildRequested;
    private VisualElement settingsBody;
    private Label settingsTitle;
    private VisualElement settingsTabs, settingsFooter;
    private ScrollView settingsScroll;
    private float settingsScrollHeight;
    private bool narrowPanel;
    private bool compactMatchList;
    private const int SingleLineInputHeight = 44;
    private static readonly Color SettingsRule = new(0.19f, 0.24f, 0.25f);
    private static readonly Color SettingsAccent = new(0.76f, 0.91f, 0.56f);
    private static readonly Color SettingsMuted = new(0.71f, 0.76f, 0.76f);
    private readonly List<(TextField Input, JsonObject Row, string Key)> settingsInputs = new();
    private readonly ModelConnectionTest[] connectionTests = new ModelConnectionTest[2];
    private readonly Button[] connectionButtons = new Button[2];
    private readonly Label[] connectionLabels = new Label[2];

    private void UpdateSettingsPanel()
    {
        UpdateDiagnosticExport();
        var keyboard = Keyboard.current;
        var settingsPressed = SettingsHotkey.Instance.WasPressed(keyboard?.f8Key.wasPressedThisFrame == true);
        if (diagnosticOverlay != null && (settingsPressed || keyboard?.escapeKey.wasPressedThisFrame == true))
        {
            CloseDiagnosticExport();
            return;
        }
        if (settingsPressed)
        {
            if (panelOpen) CloseSettingsPanel();
            else
            {
                LoadConfiguration();
                panelOpen = OpenSettingsPanel();
            }
            return;
        }
        if (!panelOpen) return;
        if (profileDialog != null && keyboard?.escapeKey.wasPressedThisFrame == true)
        {
            CloseProfileDialog();
            return;
        }
        if (protocolMenu != null || voicePicker != null)
        {
            if (keyboard?.escapeKey.wasPressedThisFrame == true)
            {
                CloseProtocolMenu(giveFocusBack: true);
                return;
            }
            if (protocolMenu != null && protocolMenu.contentContainer.panel == null) protocolMenu = null;
        }
        if (keyboard?.escapeKey.wasPressedThisFrame == true || settingsHost == null || settingsHost.WasCollected ||
            settingsPanel.WasCollected || settingsPanel.panel == null)
        {
            CloseSettingsPanel();
            return;
        }
        ReadSettingsInputs();
        UpdateModelCatalog();
        UpdateVoiceSaveCheck();
        RefreshConnections();
        if (settingsTab == SettingsTab.Usage) RefreshUsage();
        SizeSettingsPanel();
    }

    private void SizeSettingsPanel()
    {
        var hostBounds = settingsHost.rootVisualElement.worldBound;
        var hostWidth = hostBounds.width;
        var narrow = hostWidth <= 650;
        var inset = narrow ? 16f : 24f;
        var width = Math.Clamp(hostWidth - inset * 2, 0, 908);
        var maxHeight = Math.Max(0, hostBounds.height - inset * 2);
        settingsPanel.style.top = inset;
        settingsPanel.style.maxHeight = maxHeight;
        settingsPanel.style.left = (hostWidth - width) / 2;
        settingsPanel.style.width = width;
        var narrowChanged = narrowPanel != narrow;
        var matchWidthChanged = compactMatchList != (hostWidth <= 760);
        compactMatchList = hostWidth <= 760;
        if (narrowChanged)
        {
            narrowPanel = narrow;
            if (panelOpen)
            {
                if (settingsTab == SettingsTab.Usage && showMatchUsage)
                {
                    SizeSettingsChrome();
                    SizeMatchColumns();
                    if (matchHistory != null) ShowMatchDetails();
                }
                else RenderSettings();
            }
        }
        if (panelOpen && matchWidthChanged && !narrowChanged && settingsTab == SettingsTab.Usage && showMatchUsage)
            SizeMatchColumns();
        if (!panelOpen || settingsScroll == null) return;
        // Measure the content inside the viewport. The title, tabs and save row stay outside its scroll range.
        var available = maxHeight - 2;
        for (var i = 0; i < settingsPanel.childCount; i++)
        {
            var child = settingsPanel.ElementAt(i);
            if (child.Pointer != settingsScroll.Pointer && (profileDialog == null || child.Pointer != profileDialog.Pointer) &&
                (voicePicker == null || child.Pointer != voicePicker.Pointer))
                available -= child.layout.height;
        }
        var contentHeight = settingsBody.layout.height;
        if (!float.IsFinite(available) || !float.IsFinite(contentHeight) || contentHeight <= 0) return;
        var height = Math.Min(contentHeight, Math.Max(0, available));
        if (Math.Abs(height - settingsScrollHeight) < 0.5f) return;
        settingsScroll.style.height = height;
        settingsScrollHeight = height;
    }

    private bool OpenSettingsPanel()
    {
        settingsHost = Resources.FindObjectsOfTypeAll<UIDocument>()
            .Where(document => document != null && document.isActiveAndEnabled && document.rootVisualElement?.panel != null)
            .OrderByDescending(document => document.sortingOrder).FirstOrDefault();
        if (settingsHost == null) return false;
        LoadSettingsFont();
        settingsDraft = configuration == null ? null : PluginConfiguration.EditServices(configuration);
        savedSettingsView = configuration == null ? null : PluginConfiguration.EditServices(configuration);
        settingsServicesEdited = settingsStyleEdited = false;
        rebuildRequested = false;
        usageDays = 30;
        showMatchUsage = false;
        selectedUsageMatch = null;
        matchHistory = null;
        settingsTab = SettingsTab.Services;
        connectionTests[(int)ModelChoices.Text] = new(ModelChoices.Text, adaptiveWriter, speech, report: Record);
        connectionTests[(int)ModelChoices.Voice] = new(ModelChoices.Voice, adaptiveWriter, speech, report: Record);
        settingsPanel = new VisualElement();
        settingsPanel.style.position = Position.Absolute;
        SizeSettingsPanel();
        settingsPanel.style.backgroundColor = (Color)new Color32(24, 33, 35, 255);
        settingsPanel.style.borderLeftWidth = settingsPanel.style.borderRightWidth =
            settingsPanel.style.borderTopWidth = settingsPanel.style.borderBottomWidth = 1;
        settingsPanel.style.borderLeftColor = settingsPanel.style.borderRightColor =
            settingsPanel.style.borderTopColor = settingsPanel.style.borderBottomColor = SettingsRule;
        settingsPanel.style.borderTopLeftRadius = settingsPanel.style.borderTopRightRadius =
            settingsPanel.style.borderBottomLeftRadius = settingsPanel.style.borderBottomRightRadius = 12;
        settingsPanel.style.overflow = Overflow.Hidden;
        if (settingsFontDefinition is not null) settingsPanel.style.unityFontDefinition = settingsFontDefinition;
        settingsHost.rootVisualElement.Add(settingsPanel);
        RenderSettings();
        return true;
    }

    private void CloseSettingsPanel()
    {
        CloseProtocolMenu();
        CloseProfileDialog();
        CancelModelCatalog();
        voiceSaveCheck = null;
        voiceSaveDraft = null;
        RemoveDiagnosticOverlay();
        if (settingsPanel != null && !settingsPanel.WasCollected && settingsPanel.parent != null)
            settingsPanel.RemoveFromHierarchy();
        foreach (var test in connectionTests) test?.Reset();
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel = null;
        settingsScroll = null;
        settingsTitle = null;
        settingsTabs = settingsFooter = null;
        settingsHost = null;
        settingsDraft = null;
        panelOpen = false;
    }

    private void RenderSettings()
    {
        CloseProtocolMenu();
        CloseProfileDialog();
        CancelModelCatalog();
        voiceSaveCheck = null;
        voiceSaveDraft = null;
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel.Clear();
        settingsFooter = null;
        settingsSaveButton = null;
        rebuildVoice = null;
        var heading = SettingsBar(settingsPanel);
        heading.style.alignItems = Align.Center;
        heading.style.borderBottomWidth = 1;
        heading.style.borderBottomColor = SettingsRule;
        settingsTitle = SettingsLabel("比赛解说设置", 48);
        ClearLabelSpacing(settingsTitle);
        settingsTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
        heading.Add(settingsTitle);
        var close = AddSettingsButton(heading, "×", CloseSettingsPanel);
        close.tooltip = "关闭";
        ClearThemeFrame(close);
        close.style.color = SettingsMuted;
        close.style.fontSize = 24;
        close.style.paddingLeft = close.style.paddingRight = 8;
        close.style.paddingTop = close.style.paddingBottom = 0;
        close.style.marginLeft = close.style.marginRight = close.style.marginTop = close.style.marginBottom = 0;
        var tabs = settingsTabs = SettingsBar(settingsPanel);
        tabs.style.justifyContent = Justify.FlexStart;
        tabs.style.borderBottomColor = SettingsRule;
        tabs.style.borderBottomWidth = 1;
        foreach (var (tab, title) in new[] { (SettingsTab.Services, "服务设置"), (SettingsTab.Style, "解说风格"), (SettingsTab.Usage, "用量统计") })
        {
            var selected = tab == settingsTab;
            var button = AddSettingsButton(tabs, title, () => { settingsTab = tab; RenderSettings(); });
            ClearThemeFrame(button);
            button.style.height = button.style.minHeight = 47;
            button.style.width = 60;
            button.style.flexShrink = 0;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.style.paddingTop = button.style.paddingBottom = 11;
            button.style.paddingLeft = button.style.paddingRight = 0;
            button.style.marginTop = button.style.marginLeft = button.style.marginBottom = 0;
            button.style.unityFontStyleAndWeight = FontStyle.Bold;
            button.style.borderBottomWidth = 2;
            button.style.borderBottomColor = selected ? SettingsAccent : Color.clear;
            button.style.color = selected ? SettingsAccent : SettingsMuted;
        }
        settingsScroll = new ScrollView();
        settingsScrollHeight = -1;
        settingsScroll.style.flexGrow = 0;
        settingsScroll.style.flexShrink = 1;
        settingsScroll.style.minHeight = 0;
        settingsPanel.Add(settingsScroll);
        // The scroll view can stretch its own content container to the previous viewport height.
        settingsBody = new VisualElement();
        settingsBody.style.flexGrow = 0;
        settingsBody.style.flexShrink = 0;
        settingsScroll.contentContainer.Add(settingsBody);
        if (settingsTab == SettingsTab.Usage) RenderUsage();
        else if (!configFileError && settingsDraft != null)
        {
            if (settingsTab == SettingsTab.Services) RenderServices();
            else if (settingsTab == SettingsTab.Style)
            {
                AddSettingsInput(settingsBody, settingsDraft, "commentaryStyle", "", multiline: true);
                var actions = SettingsBar(settingsBody);
                actions.style.alignItems = Align.Center;
                actions.style.flexWrap = Wrap.Wrap;
                actions.style.marginTop = 17;
                AddSecondaryButton(actions, "恢复默认风格", 116, () =>
                {
                    settingsDraft["commentaryStyle"] = PluginConfiguration.DefaultStyle;
                    MarkSettingsEdited(style: true);
                    configMessage = "已恢复默认文字，保存后生效。";
                    RenderSettings();
                });
                rebuildVoice = new Toggle("用新风格重录所有配音") { value = rebuildRequested };
                rebuildVoice.style.marginTop = 16;
                rebuildVoice.style.display = settingsStyleEdited ? DisplayStyle.Flex : DisplayStyle.None;
                rebuildVoice.RegisterCallback<ChangeEvent<bool>>((Action<ChangeEvent<bool>>)(change =>
                    rebuildRequested = change.newValue), TrickleDown.NoTrickleDown);
                settingsBody.Add(rebuildVoice);
            }
        }
        RenderSettingsFooter();
        SizeSettingsChrome();
    }

    private void SizeSettingsChrome()
    {
        var inset = narrowPanel ? 16 : 24;
        var heading = settingsTitle.parent;
        heading.style.paddingLeft = heading.style.paddingRight = inset;
        heading.style.paddingTop = heading.style.paddingBottom = inset;
        settingsTitle.style.fontSize = narrowPanel ? 21 : 28;
        settingsTitle.style.height = narrowPanel ? 32 : 42;
        settingsTitle.style.unityTextAlign = TextAnchor.MiddleLeft;
        settingsTabs.style.paddingLeft = settingsTabs.style.paddingRight = inset;
        for (var i = 0; i < settingsTabs.childCount; i++)
            settingsTabs.ElementAt(i).style.marginRight = i == settingsTabs.childCount - 1 ? 0 : narrowPanel ? 16 : 20;
        settingsBody.style.paddingLeft = settingsBody.style.paddingRight = inset;
        settingsBody.style.paddingTop = settingsBody.style.paddingBottom = inset;
        if (settingsFooter != null)
        {
            settingsFooter.style.paddingLeft = settingsFooter.style.paddingRight = inset;
            settingsFooter.style.paddingTop = settingsFooter.style.paddingBottom = inset;
        }
    }

    private void RenderSettingsFooter()
    {
        if (settingsTab == SettingsTab.Usage) return;
        var footer = settingsFooter = SettingsBar(settingsPanel);
        footer.style.alignItems = Align.Center;
        footer.style.borderTopWidth = 1;
        footer.style.borderTopColor = SettingsRule;
        footer.style.paddingTop = footer.style.paddingBottom = 16;
        footer.style.minHeight = 68;
        var settingsSaveStatus = SettingsLabel(configMessage, 36);
        settingsSaveStatus.style.whiteSpace = WhiteSpace.Normal;
        settingsSaveStatus.style.flexGrow = 1;
        settingsSaveStatus.style.minWidth = 0;
        footer.Add(settingsSaveStatus);
        if (settingsTab == SettingsTab.Services) AddSecondaryButton(footer, "导出日志", 96, OpenDiagnosticExport);
        if (settingsTab != SettingsTab.Usage && settingsDraft != null && !configFileError)
        {
            var save = settingsSaveButton = AddSettingsButton(footer, "保存设置", SaveSettings);
            save.SetEnabled(settingsTab == SettingsTab.Style ? settingsStyleEdited : settingsServicesEdited);
            save.style.width = 96;
            save.style.flexShrink = 0;
            StyleSettingsPrimary(save);
            save.style.marginLeft = 10;
            save.style.marginTop = save.style.marginRight = save.style.marginBottom = 0;
            save.style.paddingLeft = save.style.paddingRight = 18;
            save.style.paddingTop = save.style.paddingBottom = 9;
            save.style.height = save.style.minHeight = 41.25f;
            save.style.unityFontStyleAndWeight = FontStyle.Bold;
        }
    }

    private void RenderUsage()
    {
        var views = SettingsBar(settingsBody);
        views.style.justifyContent = Justify.FlexStart;
        views.style.marginBottom = 25;
        AddUsageChoice(views, "时间汇总", () => { showMatchUsage = false; RenderSettings(); }, !showMatchUsage);
        AddUsageChoice(views, "场次明细", () => { showMatchUsage = true; RenderSettings(); }, showMatchUsage);
        if (showMatchUsage)
        {
            RenderMatchUsage();
            return;
        }
        var toolbar = SettingsBar(settingsBody);
        toolbar.style.flexWrap = Wrap.Wrap;
        toolbar.style.alignItems = Align.Center;
        toolbar.style.justifyContent = narrowPanel ? Justify.FlexStart : Justify.SpaceBetween;
        toolbar.style.marginTop = -12;
        toolbar.style.marginBottom = 20;
        usagePeriod = MatchDetailText(toolbar, "正在读取用量…");
        usagePeriod.style.color = SettingsMuted;
        usagePeriod.style.fontSize = 13;
        usagePeriod.style.minHeight = 20.15f;
        usagePeriod.style.marginRight = 12;
        usagePeriod.style.marginTop = 12;
        var filters = SettingsBar(toolbar);
        filters.style.marginTop = 12;
        filters.style.backgroundColor = new Color(0.07f, 0.09f, 0.10f);
        SettingsOutline(filters, SettingsRule, 7);
        filters.style.paddingLeft = filters.style.paddingRight = filters.style.paddingTop = filters.style.paddingBottom = 4;
        foreach (var (days, label) in new[] { (7, "最近 7 天"), (30, "最近 30 天"), (0, "全部") })
            AddUsageChoice(filters, label, () => { usageDays = days; RenderSettings(); }, usageDays == days, segment: true);

        static void Cell(VisualElement row, VisualElement cell, int column)
        {
            cell.style.width = Length.Percent(column == 0 ? 24f : column == 3 ? 23f : column == 4 ? 17f : 18f);
            cell.style.height = StyleKeyword.Auto;
            cell.style.minWidth = 0;
            cell.style.marginLeft = cell.style.marginRight = cell.style.marginTop = cell.style.marginBottom = 0;
            cell.style.paddingLeft = cell.style.paddingRight = 7;
            cell.style.paddingTop = cell.style.paddingBottom = 0;
            cell.style.unityTextAlign = column == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            cell.style.whiteSpace = WhiteSpace.Normal;
            row.Add(cell);
        }
        var header = SettingsBar(settingsBody);
        header.style.minHeight = 53.1f;
        header.style.paddingTop = header.style.paddingBottom = 17;
        var titles = new[] { "项目", "缓存未命中量", "缓存命中量", "总用量", "场均用量" };
        for (var i = 0; i < titles.Length; i++)
        {
            var label = SettingsLabel(titles[i], 19);
            label.style.color = SettingsMuted;
            label.style.fontSize = 12;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            Cell(header, label, i);
        }
        var names = new[] { "解说模型 · 输入", "解说模型 · 输出", "配音模型" };
        for (int rowIndex = 0; rowIndex < names.Length; rowIndex++)
        {
            var row = SettingsBar(settingsBody);
            row.style.minHeight = 62.9f;
            row.style.paddingTop = row.style.paddingBottom = 17;
            row.style.borderTopWidth = 1;
            row.style.borderTopColor = SettingsRule;
            var name = SettingsLabel(names[rowIndex], 20);
            name.style.fontSize = 12;
            name.style.color = SettingsMuted;
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            Cell(row, name, 0);
            var cacheMissed = new VisualElement();
            var cacheRead = new VisualElement();
            Cell(row, cacheMissed, 1);
            Cell(row, cacheRead, 2);
            if (rowIndex == 0)
            {
                row.style.alignItems = Align.FlexStart;
                usageCacheMissed = AddCacheNumber(cacheMissed);
                usageCacheRead = AddCacheNumber(cacheRead);
                usageCacheRate = AddCacheRate(cacheRead);
            }
            for (int i = 0; i < 2; i++)
            {
                var label = SettingsLabel("…", 48);
                usageValues[rowIndex * 2 + i] = (label, new UsageNumber(label, smallUnit: true));
                label.enableRichText = true;
                if (i == 0)
                {
                    label.style.fontSize = 18;
                    label.style.unityFontStyleAndWeight = FontStyle.Bold;
                    var totalCell = new VisualElement();
                    Cell(row, totalCell, 3);
                    totalCell.style.justifyContent = Justify.Center;
                    ClearLabelSpacing(label);
                    label.style.height = StyleKeyword.Auto;
                    label.style.whiteSpace = WhiteSpace.Normal;
                    label.style.unityTextAlign = TextAnchor.MiddleRight;
                    label.style.color = SettingsAccent;
                    totalCell.Add(label);
                    var missing = usageMissingNotes[rowIndex] = SettingsLabel("", 18);
                    ClearLabelSpacing(missing);
                    missing.style.height = StyleKeyword.Auto;
                    missing.style.minHeight = 18;
                    missing.style.marginTop = 4;
                    missing.style.fontSize = 12;
                    missing.style.color = SettingsMuted;
                    missing.style.unityFontStyleAndWeight = FontStyle.Normal;
                    missing.style.unityTextAlign = TextAnchor.MiddleRight;
                    missing.style.whiteSpace = WhiteSpace.Normal;
                    missing.style.display = DisplayStyle.None;
                    totalCell.Add(missing);
                }
                else
                {
                    label.style.fontSize = 14;
                    Cell(row, label, 4);
                }
            }
        }
        var foot = SettingsBar(settingsBody);
        foot.style.flexWrap = Wrap.Wrap;
        foot.style.alignItems = Align.Center;
        foot.style.borderTopWidth = 1;
        foot.style.borderTopColor = SettingsRule;
        foot.style.paddingTop = 18;
        usageFootnote = MatchDetailText(foot, UsageAverageNote);
        usageFootnote.style.fontSize = 13;
        usageFootnote.style.color = SettingsMuted;
        usageWarning = SettingsLabel("", 44);
        usageWarning.style.display = DisplayStyle.None;
        usageWarning.style.whiteSpace = WhiteSpace.Normal;
        settingsBody.Add(usageWarning);
        RequestUsage();
    }

    private void RequestUsage()
    {
        usageRevision = usageLedger.Revision;
        usageDate = DateTime.Today;
        nextUsageRefresh = Time.unscaledTime + 3f;
        if (showMatchUsage) matchRead = usageLedger.ReadMatchesAsync();
        else usageRead = usageLedger.ReadAsync(usageDays);
    }

    private void RefreshUsage()
    {
        if (showMatchUsage)
        {
            RefreshMatchUsage();
            return;
        }
        if (usageRead?.IsCompleted == true)
        {
            var totals = usageRead.IsCompletedSuccessfully ? usageRead.Result : null;
            var readable = totals?.Readable == true;
            if (totals != null)
            {
                var matches = !readable ? "场数未知" : totals.Warning.Length > 0 ? $"可读记录 {totals.Matches:N0} 场" : $"共 {totals.Matches:N0} 场";
                usagePeriod.text = $"{totals.Start:yyyy-MM-dd} 至 {totals.End:yyyy-MM-dd} · {matches}";
            }
            else usagePeriod.text = "场数未知";
            var cache = readable ? totals.Cache : default;
            SetCacheNumber(usageCacheMissed, cache.Missed);
            SetCacheNumber(usageCacheRead, cache.Read);
            SetCacheRate(usageCacheRate, cache);
            var rows = new[] { (totals?.Input, totals?.UnknownInput), (totals?.Output, totals?.UnknownOutput), (totals?.Voice, totals?.UnknownVoice) };
            var hasMissing = false;
            for (int row = 0; row < rows.Length; row++)
            {
                var (total, unknown) = rows[row];
                var missing = usageMissingNotes[row];
                var showMissing = readable && unknown > 0;
                missing.text = showMissing ? $"{unknown:N0} 次请求未记录用量" : "";
                missing.style.display = showMissing ? DisplayStyle.Flex : DisplayStyle.None;
                hasMissing |= showMissing;
                var unit = row == 2 ? "估算计费字符" : "词元";
                var sum = usageValues[row * 2];
                sum.Number.Set(sum.Label, readable ? total : null, "", unit, "", "未知");
                var average = usageValues[row * 2 + 1];
                average.Number.Set(average.Label, readable && totals.Matches > 0 ? (decimal?)total / totals.Matches : null,
                    "", unit, "", readable ? "—" : "未知");
            }
            usageFootnote.text = hasMissing ? "总用量只合计有记录的用量。场均用量是这部分总量除以所选比赛场数。" : UsageAverageNote;
            if (readable && totals.MissingTextNote() is { Length: > 0 } missingTextNote)
                usageFootnote.text += "\n" + missingTextNote;
            usageWarning.text = totals?.Warning ?? "暂时无法读取用量，将稍后重试。";
            retryUsage = !readable;
            usageWarning.style.display = string.IsNullOrEmpty(usageWarning.text) ? DisplayStyle.None : DisplayStyle.Flex;
            usageRead = null;
        }
        if (usageRead == null && Time.unscaledTime >= nextUsageRefresh &&
            (usageRevision != usageLedger.Revision || usageDate != DateTime.Today || retryUsage))
            RequestUsage();
    }

    private void RenderMatchUsage()
    {
        usageWarning = SettingsLabel("正在读取场次…", 34);
        settingsBody.Add(usageWarning);
        var columns = new VisualElement();
        columns.style.display = matchHistory?.Matches.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        settingsBody.Add(columns);
        matchList = new ScrollView();
        var scroller = matchList.verticalScroller;
        var slider = scroller.slider;
        foreach (var part in new VisualElement[] { matchList.m_ContentAndVerticalScrollContainer, matchList.contentViewport,
            scroller, slider, slider.visualInput, slider.dragContainer, slider.trackElement, slider.dragBorderElement, slider.dragElement })
            ClearThemeFrame(part);
        scroller.style.width = scroller.style.minWidth = 9;
        scroller.style.backgroundColor = new Color(0.08f, 0.10f, 0.11f);
        scroller.lowButton.style.display = scroller.highButton.style.display = DisplayStyle.None;
        slider.style.minWidth = 0;
        slider.trackElement.style.backgroundColor = new Color(0.08f, 0.10f, 0.11f);
        slider.dragElement.style.backgroundColor = new Color(0.39f, 0.44f, 0.44f);
        slider.dragElement.style.width = slider.dragElement.style.minWidth = 7;
        SettingsOutline(slider.dragElement, Color.clear, 3);
        columns.Add(matchList);
        matchDetails = SettingsColumn(columns);
        SizeMatchColumns();
        visibleMatches = 0;
        selectedMatchButton = null;
        if (matchHistory != null)
        {
            AppendMatchButtons();
            ShowMatchDetails();
        }
        RequestUsage();
    }

    private void SizeMatchColumns()
    {
        matchList.parent.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
        // At narrow widths the 165-pixel viewport sits above 14 pixels of padding and a divider.
        matchList.style.height = narrowPanel ? 180 : 460;
        matchList.style.width = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(compactMatchList ? 210f : 254f);
        matchList.style.paddingRight = narrowPanel ? 0 : compactMatchList ? 12 : 22;
        matchList.style.paddingBottom = narrowPanel ? 14 : 0;
        matchList.style.borderBottomWidth = narrowPanel ? 1 : 0;
        matchList.style.borderBottomColor = SettingsRule;
        matchList.style.borderRightWidth = narrowPanel ? 0 : 1;
        matchList.style.borderRightColor = SettingsRule;
        matchDetails.style.flexBasis = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        matchDetails.style.marginTop = narrowPanel ? 18 : 0;
        matchDetails.style.marginLeft = narrowPanel ? 0 : compactMatchList ? 18 : 32;
    }

    private void RefreshMatchUsage()
    {
        if (matchRead?.IsCompleted == true)
        {
            if (matchRead.IsCompletedSuccessfully)
            {
                var result = matchRead.Result;
                var old = matchHistory;
                matchHistory = result;
                matchList.parent.style.display = result.Matches.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (old == null || old.Matches.Length != result.Matches.Length ||
                    !old.Matches.Select(m => (m.Id, m.ListTitle)).SequenceEqual(result.Matches.Select(m => (m.Id, m.ListTitle))))
                {
                    var count = Math.Max(visibleMatches, 24);
                    matchList.Clear();
                    selectedMatchButton = null;
                    visibleMatches = 0;
                    AppendMatchButtons(count);
                }
                ShowMatchDetails();
                usageWarning.text = result.Warning.Length > 0 ? result.Warning :
                    result.Matches.Length == 0 ? "还没有比赛记录。" : "";
                retryUsage = result.Retry;
            }
            else
            {
                usageWarning.text = "暂时无法读取场次，将稍后重试。";
                retryUsage = true;
            }
            usageWarning.style.display = string.IsNullOrEmpty(usageWarning.text) ? DisplayStyle.None : DisplayStyle.Flex;
            matchRead = null;
        }
        var bar = matchList.verticalScroller;
        if (matchHistory != null && visibleMatches < matchHistory.Matches.Length &&
            bar.highValue > 0 && bar.value >= bar.highValue - 60)
            AppendMatchButtons();
        if (matchRead == null && Time.unscaledTime >= nextUsageRefresh &&
            (usageRevision != usageLedger.Revision || usageDate != DateTime.Today || retryUsage)) RequestUsage();
    }

    private void AppendMatchButtons(int batch = 24)
    {
        var end = Math.Min(visibleMatches + batch, matchHistory.Matches.Length);
        while (visibleMatches < end)
        {
            var match = matchHistory.Matches[visibleMatches++];
            Button button = null;
            button = AddSettingsButton(matchList.contentContainer, "", () =>
            {
                if (selectedMatchButton != null) StyleMatchButton(selectedMatchButton, false);
                selectedUsageMatch = match.Id;
                selectedMatchButton = button;
                StyleMatchButton(button, true);
                ShowMatchDetails();
            });
            button.style.whiteSpace = WhiteSpace.Normal;
            button.style.flexDirection = FlexDirection.Column;
            button.style.alignItems = Align.Stretch;
            button.style.minHeight = 55;
            button.style.marginRight = 2;
            button.style.paddingLeft = button.style.paddingRight = 8;
            button.style.paddingTop = button.style.paddingBottom = 8;
            var date = MatchDetailText(button, match.Start.ToString("yyyy-MM-dd HH:mm"));
            date.pickingMode = PickingMode.Ignore;
            date.style.minHeight = 18;
            date.style.fontSize = 12;
            date.style.color = SettingsMuted;
            date.style.unityTextAlign = TextAnchor.MiddleLeft;
            var teams = MatchDetailText(button, match.Opponents);
            teams.pickingMode = PickingMode.Ignore;
            teams.style.fontSize = 14;
            teams.style.unityTextAlign = TextAnchor.MiddleLeft;
            date.style.marginTop = date.style.marginBottom = date.style.paddingTop = date.style.paddingBottom = 0;
            teams.style.marginTop = teams.style.marginBottom = teams.style.paddingTop = teams.style.paddingBottom = 0;
            StyleMatchButton(button, match.Id == selectedUsageMatch);
            if (match.Id == selectedUsageMatch)
                selectedMatchButton = button;
        }
    }

    [HideFromIl2Cpp]
    private static void StyleMatchButton(Button button, bool selected)
    {
        ClearThemeFrame(button);
        SettingsOutline(button, selected ? new Color(0.26f, 0.33f, 0.27f) : Color.clear, 7);
        button.style.backgroundColor = selected ? new Color(0.16f, 0.23f, 0.18f) : Color.clear;
        button.SetEnabled(!selected);
    }

    private void ShowMatchDetails()
    {
        matchDetails.Clear();
        if (matchHistory.Find(selectedUsageMatch) is not { } match) return;
        var meta = SettingsBar(matchDetails);
        meta.style.flexWrap = Wrap.Wrap;
        meta.style.alignItems = Align.Center;
        var date = MatchDetailText(meta, match.Start.ToString("yyyy-MM-dd HH:mm"));
        date.style.color = SettingsMuted;
        date.style.fontSize = 13;
        var score = SettingsBar(matchDetails);
        score.style.justifyContent = Justify.FlexStart;
        score.style.alignItems = Align.Center;
        score.style.flexWrap = Wrap.Wrap;
        score.style.paddingTop = 8;
        score.style.paddingBottom = 20;
        score.style.borderBottomWidth = 1;
        score.style.borderBottomColor = SettingsRule;
        var home = MatchDetailText(score, match.Home ?? "未记录");
        var result = MatchDetailText(score, match.Score == "未记录" ? "终场比分未记录" : match.Score.Replace(" 比 ", " : "));
        var away = MatchDetailText(score, match.Away ?? "未记录");
        home.style.fontSize = away.style.fontSize = 20;
        home.style.unityFontStyleAndWeight = away.style.unityFontStyleAndWeight = FontStyle.Bold;
        result.style.marginLeft = result.style.marginRight = 12;
        result.style.fontSize = match.Score == "未记录" ? 16 : 26;
        result.style.color = SettingsAccent;
        result.style.unityFontStyleAndWeight = FontStyle.Bold;
        if (match.Models.Length == 0)
        {
            MatchDetailText(matchDetails, matchHistory.Warning.Length == 0 ? "这场比赛没有模型调用记录。" : "模型用量未记录。");
            return;
        }
        var header = SettingsBar(matchDetails);
        header.style.marginTop = 16;
        header.style.paddingTop = header.style.paddingBottom = 8;
        foreach (var (title, weight) in new[] { ("本场使用的模型", 4), ("请求次数", 2), ("缓存未命中量", 3), ("缓存命中量", 3), ("本场用量", 5) })
        {
            var heading = MatchDetailText(MatchTableColumn(header, weight), title);
            heading.style.color = SettingsMuted;
            heading.style.fontSize = 12;
            heading.style.unityTextAlign = weight == 4 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
        }
        var modelRows = new VisualElement();
        modelRows.style.borderBottomWidth = 1;
        modelRows.style.borderBottomColor = SettingsRule;
        matchDetails.Add(modelRows);
        foreach (var row in match.Models)
        {
            var line = SettingsBar(modelRows);
            var voice = row.Kind == "voice";
            line.style.alignItems = voice ? Align.Center : Align.FlexStart;
            line.style.paddingTop = line.style.paddingBottom = 11;
            line.style.borderTopWidth = 1;
            line.style.borderTopColor = SettingsRule;
            var model = MatchTableColumn(line, 4);
            var kind = MatchDetailText(model, voice ? "配音模型" : "解说模型");
            kind.style.color = SettingsMuted;
            kind.style.fontSize = 12;
            kind.style.minHeight = 18;
            MatchDetailText(model, row.Model ?? "未记录").style.unityFontStyleAndWeight = FontStyle.Bold;
            var requests = MatchDetailText(MatchTableColumn(line, 2), $"{row.Requests:N0} 次");
            requests.style.unityTextAlign = TextAnchor.MiddleRight;
            requests.style.color = SettingsMuted;
            var cacheMissed = MatchTableColumn(line, 3);
            var cacheRead = MatchTableColumn(line, 3);
            var amounts = MatchTableColumn(line, 5);
            if (voice)
                AddMatchAmount(amounts, "", "估算计费字符", row.Requests, row.Voice, row.MissingVoice);
            else
            {
                SetCacheNumber(AddCacheNumber(cacheMissed), row.Cache.Missed);
                SetCacheNumber(AddCacheNumber(cacheRead), row.Cache.Read);
                SetCacheRate(AddCacheRate(cacheRead), row.Cache);
                AddMatchAmount(amounts, "输入 ", "词元", row.Requests, row.Input, row.MissingInput);
                AddMatchAmount(amounts, "输出 ", "词元", row.Requests, row.Output, row.MissingOutput);
            }
        }
        var note = UsageTotals.FormatMissingTextNote(match.MissingTextReasons);
        if (note.Length > 0) MatchDetailText(matchDetails, note).style.color = SettingsMuted;
    }

    [HideFromIl2Cpp]
    private (Label Label, UsageNumber Number) AddCacheNumber(VisualElement parent)
    {
        var label = MatchDetailText(parent, "—");
        ClearLabelSpacing(label);
        label.style.minHeight = 0;
        label.style.fontSize = 16;
        label.style.unityTextAlign = TextAnchor.MiddleRight;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = SettingsAccent;
        label.enableRichText = true;
        return (label, new UsageNumber(label, smallUnit: true));
    }

    [HideFromIl2Cpp]
    private Label AddCacheRate(VisualElement parent)
    {
        var label = MatchDetailText(parent, "");
        ClearLabelSpacing(label);
        label.style.minHeight = 0;
        label.style.marginTop = 4;
        label.style.fontSize = 12;
        label.style.unityTextAlign = TextAnchor.MiddleRight;
        label.style.color = SettingsMuted;
        return label;
    }

    [HideFromIl2Cpp]
    private static void SetCacheNumber((Label Label, UsageNumber Number) cell, long? amount) =>
        cell.Number.Set(cell.Label, amount, "", "词元", "", "—");

    [HideFromIl2Cpp]
    private static void SetCacheRate(Label label, CacheUsage cache)
    {
        var rate = cache.HitRate is decimal value ? value.ToString("0.#%") : "—";
        var coverage = cache.Measured < cache.Requests ? $"（{cache.Measured:N0}/{cache.Requests:N0} 笔）" : "";
        label.text = $"缓存命中率 {rate}{coverage}";
    }

    [HideFromIl2Cpp]
    private void AddMatchAmount(VisualElement parent, string prefix, string unit, long requests, long known, long missing)
    {
        var label = MatchDetailText(parent, "");
        label.style.unityTextAlign = TextAnchor.MiddleRight;
        new UsageNumber(label).Set(label, missing < requests ? known : null, prefix, unit,
            missing == 0 ? "" : $"（另有 {missing} 笔未记录）", prefix + "未记录 " + unit);
    }

    private sealed class UsageNumber
    {
        private readonly bool smallUnit;
        private decimal? value;
        private string prefix, unit, note;
        private float measuredWidth = -1;

        internal UsageNumber(Label label, bool smallUnit = false)
        {
            this.smallUnit = smallUnit;
            label.RegisterCallback<GeometryChangedEvent>((Action<GeometryChangedEvent>)OnGeometry, TrickleDown.NoTrickleDown);
        }

        internal void Set(Label label, decimal? number, string prefix, string unit, string note, string unavailable)
        {
            value = number;
            this.prefix = prefix;
            this.unit = unit;
            this.note = note;
            measuredWidth = -1;
            var exact = number?.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture);
            label.text = label.tooltip = number.HasValue ? $"{prefix}{exact} {unit}{note}" : unavailable;
            Fit(label);
        }

        private void OnGeometry(GeometryChangedEvent change)
        {
            if (change.elementTarget?.TryCast<Label>() is { } label) Fit(label);
        }

        private void Fit(Label label)
        {
            var width = label.contentRect.width;
            if (!value.HasValue || !float.IsFinite(width) || width <= 0 || Math.Abs(width - measuredWidth) < 0.1f) return;
            measuredWidth = width;
            float Measure(string text) => label.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined,
                0, VisualElement.MeasureMode.Undefined).x;
            var suffix = smallUnit ? $"<size=12><color=#B4C2C2>{unit}</color></size>" : unit;
            var number = UsageTotals.Fit(value.Value, width, Measure, prefix, " " + suffix);
            var lastLine = prefix + number;
            var text = lastLine;
            if (prefix.Length > 0 && Measure(lastLine) > width)
            {
                text = prefix.TrimEnd() + "\n" + number;
                lastLine = number;
            }
            var unitFits = Measure(lastLine + " " + suffix) <= width;
            text += (unitFits ? " " : "\n") + suffix;
            lastLine = unitFits ? lastLine + " " + suffix : suffix;
            if (note.Length > 0) text += (Measure(lastLine + note) <= width ? "" : "\n") + note;
            if (label.text != text) label.text = text;
        }
    }

    [HideFromIl2Cpp]
    private Label MatchDetailText(VisualElement parent, string value)
    {
        var label = SettingsLabel(value, 24);
        label.style.height = StyleKeyword.Auto;
        label.style.minHeight = 24;
        label.style.minWidth = 0;
        label.style.whiteSpace = WhiteSpace.Normal;
        parent.Add(label);
        return label;
    }

    [HideFromIl2Cpp]
    private static VisualElement MatchTableColumn(VisualElement parent, int weight)
    {
        var column = new VisualElement();
        column.style.flexBasis = 0;
        column.style.flexGrow = weight;
        column.style.minWidth = 0;
        column.style.paddingLeft = column.style.paddingRight = 4;
        parent.Add(column);
        return column;
    }

    private void RenderServices()
    {
        if (configuration.SelectedTextModel is not { Model.Length: > 0, Endpoint.Length: > 0 } ||
            configuration.SelectedVoice is not { Voice.Length: > 0, ApiKey.Length: > 0 })
        {
            var intro = AddSettingsHint(settingsBody, "填写解说模型和配音模型的资料，保存后即可使用解说。");
            intro.style.minHeight = 38.15f;
            intro.style.paddingTop = intro.style.paddingBottom = 9;
            intro.style.paddingLeft = intro.style.paddingRight = 12;
            intro.style.marginBottom = 14;
            intro.style.backgroundColor = (Color)new Color32(41, 50, 40, 255);
            intro.style.color = (Color)new Color32(223, 239, 218, 255);
            intro.style.borderLeftWidth = 2;
            intro.style.borderLeftColor = SettingsAccent;
        }
        var serviceColumns = new VisualElement();
        serviceColumns.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
        settingsBody.Add(serviceColumns);
        var writingSection = SettingsColumn(serviceColumns);
        var divider = new VisualElement();
        divider.style.flexShrink = 0;
        divider.style.backgroundColor = SettingsRule;
        serviceColumns.Add(divider);
        var voiceSection = SettingsColumn(serviceColumns);
        writingSection.style.paddingBottom = voiceSection.style.paddingBottom = 0;
        if (narrowPanel)
        {
            divider.style.height = 1;
            divider.style.marginTop = divider.style.marginBottom = 15.5f;
        }
        else
        {
            divider.style.width = 1;
            divider.style.marginLeft = divider.style.marginRight = 15.5f;
        }
        var writer = RenderModelChoice(writingSection, "解说模型", "textModels", "activeTextModel", ModelChoices.Text);
        AddSettingsInput(writingSection, writer, "endpoint", "服务地址");
        AddModelCatalogField(writingSection, writer);
        var formatField = writingSection;
        var formats = new[] { (ModelChoice.Responses, "OpenAI（响应接口）"), (ModelChoice.ChatCompletions, "OpenAI（聊天接口）"),
            (ModelChoice.AnthropicMessages, "Anthropic（消息接口）") };
        var format = writer["apiType"].GetValue<string>().Trim();
        AddFieldLabel(formatField, "接口类型");
        var formatLabel = SettingsLabel(formats.First(item => item.Item1 == format).Item2, 23);
        Button formatButton = null;
        formatButton = AddSettingsButton(formatField, "", () =>
        {
            CancelModelCatalog();
            OpenSettingsMenu(formatButton, formats.Select(item =>
            {
                var (key, title) = item;
                var selected = key == writer["apiType"].GetValue<string>().Trim();
                return (title, selected, (Action)(() =>
                {
                    if (key == writer["apiType"].GetValue<string>().Trim()) return;
                    writer["apiType"] = key;
                    formatLabel.text = title;
                    MarkSettingsEdited();
                    ResetConnection(ModelChoices.Text);
                }));
            }));
        });
        StyleSettingsField(formatButton, formatButton);
        formatButton.style.flexDirection = FlexDirection.Row;
        formatButton.style.alignItems = Align.Center;
        formatButton.style.justifyContent = Justify.SpaceBetween;
        formatButton.style.paddingLeft = formatButton.style.paddingRight = 11;
        formatButton.style.paddingTop = formatButton.style.paddingBottom = 0;
        formatButton.style.marginLeft = formatButton.style.marginTop = formatButton.style.marginRight = 0;
        formatButton.style.marginBottom = narrowPanel ? 15 : 20;
        formatButton.style.flexGrow = formatButton.style.flexShrink = 0;
        formatButton.style.height = formatButton.style.minHeight = formatButton.style.maxHeight = SingleLineInputHeight;
        ClearLabelSpacing(formatLabel);
        formatLabel.style.height = 23.25f;
        formatLabel.style.minWidth = 0;
        formatLabel.style.flexShrink = 1;
        formatLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
        formatLabel.pickingMode = PickingMode.Ignore;
        formatButton.Add(formatLabel);
        var arrow = new VisualElement();
        arrow.style.width = arrow.style.height = 7;
        arrow.style.flexShrink = 0;
        arrow.style.marginLeft = 5;
        arrow.style.marginBottom = 3;
        arrow.style.borderBottomWidth = arrow.style.borderRightWidth = 2;
        arrow.style.borderBottomColor = arrow.style.borderRightColor = SettingsMuted;
        arrow.style.rotate = new Rotate(Angle.Degrees(45f));
        arrow.pickingMode = PickingMode.Ignore;
        formatButton.Add(arrow);
        AddSettingsInput(writingSection, writer, "apiKey", "访问密钥（如需）", password: true);
        AddConnectionRow(writingSection, ModelChoices.Text, writer);
        var voice = RenderModelChoice(voiceSection, "配音模型", "voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
        AddCatalogField(voiceSection, voice, voiceCatalog: true);
        AddSettingsInput(voiceSection, voice, "apiKey", "配音密钥", password: true);
        AddConnectionRow(voiceSection, ModelChoices.Voice, voice);
    }

    [HideFromIl2Cpp]
    private JsonObject RenderModelChoice(VisualElement parent, string title, string listKey, string activeKey, ModelChoices kind)
    {
        var rows = settingsDraft[listKey].AsArray().Select(item => item.AsObject()).ToArray();
        var selected = rows.Single(row => row["id"].GetValue<string>() == settingsDraft[activeKey].GetValue<string>());
        var titleRow = SettingsBar(parent);
        titleRow.style.justifyContent = Justify.FlexStart;
        titleRow.style.alignItems = Align.FlexStart;
        titleRow.style.flexWrap = Wrap.Wrap;
        titleRow.style.minHeight = 32;
        titleRow.style.marginBottom = narrowPanel ? 15 : 20;
        var heading = SettingsLabel(title, 31);
        ClearLabelSpacing(heading);
        heading.style.fontSize = 20;
        heading.style.width = 80;
        heading.style.marginBottom = 1;
        heading.style.unityFontStyleAndWeight = FontStyle.Bold;
        heading.style.unityTextAlign = TextAnchor.MiddleLeft;
        titleRow.Add(heading);
        if (kind == ModelChoices.Voice)
        {
            heading.style.marginRight = 12;
            var product = AddSettingsHint(titleRow, "Doubao-Seed-TTS 3.0");
            ClearLabelSpacing(product);
            product.style.height = product.style.minHeight = 20.15f;
            product.style.marginTop = 8;
            if (rows.Length > 1)
            {
                Button chooser = null;
                chooser = AddSettingsButton(parent, selected["name"].GetValue<string>() + "  ▾", () =>
                    OpenSettingsMenu(chooser, rows.Select(row => (ProfileName(rows, row), ReferenceEquals(row, selected), (Action)(() =>
                    {
                        settingsDraft[activeKey] = row["id"].GetValue<string>();
                        MarkSettingsEdited();
                        ResetConnection(kind);
                        RenderSettings();
                    })))));
                StyleSettingsField(chooser, chooser);
            }
        }
        if (kind == ModelChoices.Text)
        {
            AddFieldLabel(parent, "配置名称");
            var controls = SettingsBar(parent);
            controls.style.alignItems = Align.Center;
            controls.style.marginBottom = 10;
            Button chooser = null;
            chooser = AddSettingsButton(controls, ProfileName(rows, selected) + "  ▾", () =>
                OpenSettingsMenu(chooser, rows.Select(row => (
                    ProfileName(rows, row),
                    ReferenceEquals(row, selected), (Action)(() =>
                    {
                        settingsDraft[activeKey] = row["id"].GetValue<string>();
                        MarkSettingsEdited();
                        ResetConnection(kind);
                        RenderSettings();
                    })))));
            StyleSettingsField(chooser, chooser);
            chooser.style.flexGrow = 1;
            chooser.style.flexBasis = 0;
            chooser.style.minWidth = 0;
            chooser.style.height = SingleLineInputHeight;
            chooser.style.unityTextAlign = TextAnchor.MiddleLeft;
            AddProfileLink(controls, "＋ 新增", () => EditWriterProfile("新增配置", rows, null), SettingsAccent);
            AddProfileLink(controls, "改名", () => EditWriterProfile("修改配置名", rows, selected), Color.white);
            var replacement = rows.FirstOrDefault(row => !ReferenceEquals(row, selected) && WriterProfileComplete(row));
            var delete = AddProfileLink(controls, "删除", () => DeleteWriterProfile(selected, replacement), Color.white);
            delete.SetEnabled(replacement != null);
        }
        return selected;
    }

    [HideFromIl2Cpp]
    private static string ProfileName(JsonObject[] rows, JsonObject selected)
    {
        var name = selected["name"].GetValue<string>();
        return rows.Count(row => row["name"].GetValue<string>() == name) == 1 ? name : $"{name}（{selected["id"]}）";
    }

    [HideFromIl2Cpp]
    private Button AddProfileLink(VisualElement parent, string title, Action action, Color color)
    {
        var button = AddSettingsButton(parent, title, action);
        ClearThemeFrame(button);
        button.style.backgroundColor = Color.clear;
        button.style.color = color;
        button.style.fontSize = 13;
        return button;
    }

    [HideFromIl2Cpp]
    private static bool WriterProfileComplete(JsonObject row)
    {
        var model = new ModelChoice("", "", row);
        return model.Model.Length > 0 && model.Endpoint.Length > 0 &&
            (model.ApiType != ModelChoice.AnthropicMessages || model.ApiKey.Length > 0);
    }

    [HideFromIl2Cpp]
    private void EditWriterProfile(string title, JsonObject[] rows, JsonObject selected)
    {
        var content = OpenProfileDialog(title);
        AddFieldLabel(content, "配置名称");
        var input = new TextField { value = selected?["name"]?.GetValue<string>() ?? "", maxLength = 45 };
        StyleSettingsField(input, input.textInput);
        input.style.height = SingleLineInputHeight;
        content.Add(input);
        var note = SettingsLabel("", 23);
        content.Add(note);
        AddProfileActions(content, "确定", () =>
        {
            var name = input.value.Trim();
            if (name.Length == 0 || rows.Any(row => !ReferenceEquals(row, selected) && row["name"].GetValue<string>() == name))
            {
                note.text = name.Length == 0 ? "请填写配置名称。" : "已有同名配置。";
                return;
            }
            if (selected == null)
            {
                var id = Guid.NewGuid().ToString("N");
                settingsDraft["textModels"].AsArray().Add(new JsonObject
                {
                    ["id"] = id, ["name"] = name, ["endpoint"] = "", ["model"] = "", ["apiKey"] = "", ["apiType"] = ModelChoice.Responses
                });
                settingsDraft["activeTextModel"] = id;
            }
            else selected["name"] = name;
            MarkSettingsEdited();
            ResetConnection(ModelChoices.Text);
            RenderSettings();
        });
        input.Focus();
    }

    [HideFromIl2Cpp]
    private void DeleteWriterProfile(JsonObject selected, JsonObject replacement)
    {
        var content = OpenProfileDialog("删除配置");
        content.Add(SettingsLabel($"删除「{selected["name"]}」？保存前仍可换选其他配置。", 42));
        AddProfileActions(content, "删除配置", () =>
        {
            settingsDraft["textModels"].AsArray().Remove(selected);
            settingsDraft["activeTextModel"] = replacement["id"].GetValue<string>();
            MarkSettingsEdited();
            ResetConnection(ModelChoices.Text);
            RenderSettings();
        });
    }

    [HideFromIl2Cpp]
    private VisualElement OpenProfileDialog(string title)
    {
        CloseProtocolMenu();
        CancelModelCatalog();
        CloseProfileDialog();
        profileDialog = new VisualElement();
        profileDialog.style.position = Position.Absolute;
        profileDialog.style.top = profileDialog.style.bottom = profileDialog.style.left = profileDialog.style.right = 0;
        profileDialog.style.alignItems = Align.Center;
        profileDialog.style.justifyContent = Justify.Center;
        profileDialog.style.backgroundColor = new Color(0.03f, 0.06f, 0.07f, 0.68f);
        var content = new VisualElement();
        content.style.width = Length.Percent(85);
        content.style.maxWidth = 400;
        content.style.paddingLeft = content.style.paddingRight = content.style.paddingTop = content.style.paddingBottom = 21;
        content.style.backgroundColor = (Color)new Color32(24, 33, 35, 255);
        SettingsOutline(content, SettingsRule, 10);
        content.Add(SettingsLabel(title, 34));
        profileDialog.Add(content);
        settingsPanel.Add(profileDialog);
        return content;
    }

    [HideFromIl2Cpp]
    private void AddProfileActions(VisualElement content, string label, Action confirm)
    {
        var actions = SettingsBar(content);
        actions.style.justifyContent = Justify.FlexEnd;
        AddSecondaryButton(actions, "取消", 78, CloseProfileDialog);
        StyleSettingsPrimary(AddSettingsButton(actions, label, confirm));
    }

    private void CloseProfileDialog()
    {
        profileDialog?.RemoveFromHierarchy();
        profileDialog = null;
    }

    [HideFromIl2Cpp]
    private void OpenSettingsMenu(VisualElement anchor, IEnumerable<(string Title, bool Selected, Action Choose)> options, IReadOnlyList<string> searchTerms = null)
    {
        CloseProtocolMenu();
        if (searchTerms != null)
        {
            OpenVoicePicker(anchor, options, searchTerms);
            return;
        }
        var menu = new GenericDropdownMenu();
        var menuLabels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (title, selected, choose) in options)
        {
            var label = title.EndsWith("/", StringComparison.Ordinal) ? title + "\u200B" : title;
            for (var index = 2; !menuLabels.Add(label); index++)
                label = $"{title}（{index}）";
            if (choose == null) menu.AddDisabledItem(label, false);
            else menu.AddItem(label, selected, choose);
            var item = menu.contentContainer.ElementAt(menu.contentContainer.childCount - 1);
            item.style.backgroundColor = selected ? new Color(0.15f, 0.21f, 0.17f) : new Color(0.09f, 0.12f, 0.13f);
            StyleProtocolText(item, selected ? SettingsAccent : Color.white);
        }
        var scroll = menu.m_ScrollView;
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        foreach (var part in new VisualElement[] { menu.m_OuterContainer, scroll, scroll.m_ContentAndVerticalScrollContainer,
            scroll.contentViewport, scroll.contentContainer }) ClearThemeFrame(part);
        menu.m_OuterContainer.style.backgroundColor = new Color(0.09f, 0.12f, 0.13f);
        SettingsOutline(menu.m_OuterContainer, SettingsRule, 6);
        menu.contentContainer.style.backgroundColor = menu.m_OuterContainer.style.backgroundColor;
        protocolMenu = menu;
        menu.DropDown(anchor.worldBound, anchor, true);
    }

    [HideFromIl2Cpp]
    private void OpenVoicePicker(VisualElement anchor, IEnumerable<(string Title, bool Selected, Action Choose)> options,
        IReadOnlyList<string> searchTerms)
    {
        voicePicker = new VisualElement();
        voicePicker.style.position = Position.Absolute;
        voicePicker.style.top = voicePicker.style.bottom = voicePicker.style.left = voicePicker.style.right = 0;
        var popup = new VisualElement();
        popup.style.position = Position.Absolute;
        var bounds = anchor.worldBound;
        var panel = settingsPanel.worldBound;
        popup.style.left = bounds.xMin - panel.xMin;
        popup.style.width = bounds.width;
        var roomBelow = panel.yMax - bounds.yMax - 4;
        var roomAbove = bounds.yMin - panel.yMin - 4;
        var openBelow = roomBelow >= 244 || roomBelow >= roomAbove;
        if (openBelow) popup.style.top = bounds.yMax - panel.yMin + 4;
        else popup.style.bottom = panel.yMax - bounds.yMin + 4;
        popup.style.paddingLeft = popup.style.paddingRight = popup.style.paddingTop = popup.style.paddingBottom = 4;
        popup.style.backgroundColor = (Color)new Color32(23, 31, 33, 255);
        SettingsOutline(popup, SettingsRule, 6);
        var search = new TextField { tooltip = "搜索音色名称或编号" };
        search.textEdition.placeholder = "搜索音色名称或编号";
        search.style.height = 34;
        search.style.marginBottom = 4;
        StyleSettingsField(search, search.textInput);
        popup.Add(search);
        var results = new ScrollView();
        results.style.maxHeight = Math.Clamp((openBelow ? roomBelow : roomAbove) - 48, 0, 196);
        popup.Add(results);
        var entries = options.ToArray();
        void RenderVoiceResults(string keyword)
        {
            results.Clear();
            Label heading = null;
            var shown = false;
            for (var index = 0; index < entries.Length; index++)
            {
                var (title, selected, choose) = entries[index];
                if (choose == null)
                {
                    heading = MatchDetailText(results, title);
                    heading.style.display = keyword.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    heading.style.color = SettingsMuted;
                    continue;
                }
                if (!searchTerms[index].Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                if (heading != null) heading.style.display = DisplayStyle.Flex;
                shown = true;
                var item = AddSettingsButton(results, title, () => { CloseProtocolMenu(); choose(); }, selected);
                ClearThemeFrame(item);
                item.style.unityTextAlign = TextAnchor.MiddleLeft;
                item.style.backgroundColor = selected ? new Color(0.15f, 0.21f, 0.17f) : Color.clear;
                item.style.color = selected ? SettingsAccent : Color.white;
            }
            if (!shown && keyword.Length > 0) MatchDetailText(results, "没有匹配的音色。");
        }
        RenderVoiceResults("");
        search.RegisterCallback<ChangeEvent<string>>((Action<ChangeEvent<string>>)(change => RenderVoiceResults(change.newValue.Trim())), TrickleDown.NoTrickleDown);
        voicePicker.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(e =>
        {
            if (!popup.Contains(e.target.TryCast<VisualElement>())) CloseProtocolMenu();
        }), TrickleDown.NoTrickleDown);
        voicePicker.Add(popup);
        settingsPanel.Add(voicePicker);
        search.Focus();
    }

    [HideFromIl2Cpp]
    private void AddModelCatalogField(VisualElement parent, JsonObject writer) => AddCatalogField(parent, writer, voiceCatalog: false);

    [HideFromIl2Cpp]
    private void AddCatalogField(VisualElement parent, JsonObject row, bool voiceCatalog)
    {
        var holder = new VisualElement();
        parent.Add(holder);
        var valueKey = voiceCatalog ? "voice" : "model";
        var nameKey = voiceCatalog ? "voiceDisplayName" : "modelDisplayName";
        var input = AddSettingsInput(holder, row, valueKey, voiceCatalog ? "解说音色" : "模型名称");
        input.value = CatalogDisplayName(row, nameKey) ?? input.value;
        input.textInput.style.paddingRight = 30;
        Button arrow = null;
        void RequestCatalog()
        {
            CloseProtocolMenu();
            CancelModelCatalog();
            var endpoint = row["endpoint"].GetValue<string>();
            var key = row["apiKey"].GetValue<string>();
            catalogCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(voiceCatalog ? 22 : 10));
            modelCatalog = voiceCatalog ? ReadVoiceChoices(catalogCancellation.Token) :
                ModelCatalogClient.ReadAsync(speechHttp, endpoint, key, catalogCancellation.Token);
            showModelCatalog = models =>
            {
                if (arrow.panel == null || endpoint != row["endpoint"].GetValue<string>() || key != row["apiKey"].GetValue<string>()) return;
                var options = new List<(string Title, bool Selected, Action Choose)>();
                var searchTerms = voiceCatalog ? new List<string>() : null;
                string group = null;
                foreach (var model in models)
                {
                    if (model.Group != group)
                    {
                        group = model.Group;
                        options.Add((group, false, null));
                        searchTerms?.Add(group);
                    }
                    if (model.Id == null)
                    {
                        options.Add((model.Name, false, null));
                        searchTerms?.Add(model.Name);
                        continue;
                    }
                    var title = models.Count(other => other.Name == model.Name) > 1 ? $"{model.Name}（{model.Id}）" : model.Name;
                    searchTerms?.Add(model.Name + " " + model.Id);
                    options.Add((title, model.Id == row[valueKey].GetValue<string>(), () =>
                    {
                        input.value = model.Name;
                        row[valueKey] = model.Id;
                        if (model.Name == model.Id) row.Remove(nameKey);
                        else row[nameKey] = model.Name;
                        MarkSettingsEdited();
                        ResetConnection(voiceCatalog ? ModelChoices.Voice : ModelChoices.Text);
                    }));
                }
                if (options.Count == 0)
                    options.Add((voiceCatalog ? "暂时读不到音色列表，请手动填写编号。" : "服务没有返回模型列表，请手动填写。", false, () => input.Focus()));
                OpenSettingsMenu(input, options, models.Length > 0 ? searchTerms : null);
            };
        }
        arrow = AddSettingsButton(holder, "▾", RequestCatalog);
        ClearThemeFrame(arrow);
        arrow.style.position = Position.Absolute;
        arrow.style.top = 29;
        arrow.style.right = 4;
        arrow.style.width = 27;
        arrow.style.height = 40;
        arrow.style.marginRight = arrow.style.marginTop = 0;
        arrow.style.backgroundColor = Color.clear;
        arrow.tooltip = voiceCatalog ? "选择解说音色" : "从服务获取模型列表";
        input.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(e =>
        {
            if (e.button != 0 || modelCatalog != null || protocolMenu != null || voicePicker != null) return;
            ReadSettingsInputs();
            RequestCatalog();
        }), TrickleDown.NoTrickleDown);
    }

    private async Task<CatalogModel[]> ReadVoiceChoices(CancellationToken token)
    {
        var project = Environment.GetEnvironmentVariable("FM_DOUBAO_PROJECT") ?? "default";
        var access = Environment.GetEnvironmentVariable("VOLCENGINE_ACCESS_KEY");
        var secret = Environment.GetEnvironmentVariable("VOLCENGINE_SECRET_KEY");
        var voices = await VoiceCatalogClient.ReadAsync(speechHttp, project, access, secret, token).ConfigureAwait(false);
        IEnumerable<CatalogModel> options = voices.Select(voice => new CatalogModel(voice.Id, voice.Name, voice.Personal ? "我的音色" : "官方音色"));
        if (!voices.Any(voice => voice.Personal))
            options = options.Prepend(new(null, "未读取到个人音色，可手动填写编号。", "我的音色"));
        if (!voices.Any(voice => !voice.Personal))
            options = options.Append(new(null, "暂时读不到官方音色，可手动填写编号。", "官方音色"));
        return options.ToArray();
    }

    private void UpdateModelCatalog()
    {
        if (modelCatalog?.IsCompleted != true) return;
        var completed = modelCatalog;
        var show = showModelCatalog;
        CancelModelCatalog();
        show?.Invoke(completed.IsCompletedSuccessfully ? completed.Result : Array.Empty<CatalogModel>());
        if (completed.IsFaulted) _ = completed.Exception;
    }

    private void CancelModelCatalog()
    {
        catalogCancellation?.Cancel();
        catalogCancellation?.Dispose();
        catalogCancellation = null;
        if (modelCatalog != null)
            _ = modelCatalog.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        modelCatalog = null;
        showModelCatalog = null;
    }

    private void CloseProtocolMenu(bool giveFocusBack = false)
    {
        if (protocolMenu?.contentContainer.panel != null) protocolMenu.Hide(giveFocusBack);
        protocolMenu = null;
        voicePicker?.RemoveFromHierarchy();
        voicePicker = null;
    }

    [HideFromIl2Cpp]
    private static void StyleProtocolText(VisualElement node, Color color)
    {
        if (node.TryCast<TextElement>() is { } text) text.style.color = color;
        for (var i = 0; i < node.childCount; i++) StyleProtocolText(node.ElementAt(i), color);
    }

    [HideFromIl2Cpp]
    private TextField AddSettingsInput(VisualElement parent, JsonObject row, string key, string label, bool password = false, bool multiline = false)
    {
        if (label.Length > 0) AddFieldLabel(parent, label);
        var input = new TextField { multiline = multiline, isPasswordField = password, value = row[key].GetValue<string>() };
        if (multiline) input.maxLength = 2000;
        input.style.height = input.style.minHeight = multiline ? 232 : SingleLineInputHeight;
        input.style.flexShrink = 0;
        input.style.fontSize = 15;
        input.style.paddingLeft = input.style.paddingRight = input.style.paddingTop = input.style.paddingBottom = 0;
        input.style.marginLeft = input.style.marginRight = input.style.marginTop = 0;
        if (multiline) input.style.whiteSpace = WhiteSpace.Normal;
        input.style.marginBottom = multiline ? 0 : narrowPanel ? 15 : 20;
        var editor = input.textInput;
        var text = editor.textElement;
        editor.style.marginLeft = editor.style.marginRight = editor.style.marginTop = editor.style.marginBottom = 0;
        editor.style.paddingLeft = editor.style.paddingRight = 11;
        editor.style.paddingTop = editor.style.paddingBottom = 9;
        text.style.paddingLeft = text.style.paddingRight = text.style.paddingTop = text.style.paddingBottom = 0;
        text.style.marginLeft = text.style.marginRight = text.style.marginTop = text.style.marginBottom = 0;
        text.style.fontSize = 15;
        if (!multiline)
        {
            text.style.minHeight = 23.25f;
            text.style.unityTextAlign = TextAnchor.MiddleLeft;
        }
        ClearThemeFrame(input);
        for (VisualElement layer = text; layer != null && layer.Pointer != editor.Pointer; layer = layer.parent)
            ClearThemeFrame(layer);
        StyleSettingsField(input, editor);
        text.style.color = Color.white;
        text.cursorColor = Color.white;
        parent.Add(input);
        settingsInputs.Add((input, row, key));
        return input;
    }

    [HideFromIl2Cpp]
    private void AddFieldLabel(VisualElement parent, string title)
    {
        var label = SettingsLabel(title, 22);
        label.style.height = 21.7f;
        label.style.marginLeft = label.style.marginRight = label.style.marginTop = 0;
        label.style.marginBottom = 7;
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
        label.style.fontSize = 14;
        label.style.color = (Color)new Color32(216, 226, 223, 255);
        label.style.unityTextAlign = TextAnchor.MiddleLeft;
        parent.Add(label);
    }

    private void ReadSettingsInputs()
    {
        foreach (var (input, row, key) in settingsInputs)
        {
            var displayKey = key == "model" ? "modelDisplayName" : key == "voice" ? "voiceDisplayName" : null;
            if (row[key].GetValue<string>() == input.value ||
                displayKey != null && CatalogDisplayName(row, displayKey) == input.value) continue;
            row[key] = input.value;
            if (displayKey != null) row.Remove(displayKey);
            if ((key is "endpoint" or "apiKey") && row.Parent == settingsDraft["textModels"] &&
                CatalogDisplayName(row, "modelDisplayName") is { } oldName)
            {
                var modelBox = settingsInputs.FirstOrDefault(entry => ReferenceEquals(entry.Row, row) && entry.Key == "model").Input;
                if (modelBox != null && modelBox.value == oldName) modelBox.value = row["model"].GetValue<string>();
                row.Remove("modelDisplayName");
                CancelModelCatalog();
            }
            MarkSettingsEdited(style: key == "commentaryStyle");
            if (key != "commentaryStyle") ResetConnection(ReferenceEquals(row.Parent, settingsDraft["voiceProfiles"]) ? ModelChoices.Voice : ModelChoices.Text);
        }
    }

    [HideFromIl2Cpp]
    private static string CatalogDisplayName(JsonObject row, string key) =>
        row[key] is JsonValue name && name.TryGetValue<string>(out var value) ? value : null;

    private void MarkSettingsEdited(bool style = false)
    {
        if (style) settingsStyleEdited = (string)settingsDraft["commentaryStyle"] != (string)savedSettingsView["commentaryStyle"];
        else settingsServicesEdited = new[] { "textModels", "activeTextModel", "voiceProfiles", "activeVoiceProfile" }
            .Any(key => settingsDraft[key].ToJsonString() != savedSettingsView[key].ToJsonString());
        settingsSaveButton?.SetEnabled(settingsTab == SettingsTab.Style ? settingsStyleEdited : settingsServicesEdited);
        if (style && rebuildVoice != null)
        {
            rebuildVoice.style.display = settingsStyleEdited ? DisplayStyle.Flex : DisplayStyle.None;
            if (!settingsStyleEdited) rebuildVoice.value = rebuildRequested = false;
        }
    }

    [HideFromIl2Cpp]
    private void AddConnectionRow(VisualElement parent, ModelChoices kind, JsonObject draft)
    {
        var row = SettingsBar(parent);
        row.style.justifyContent = Justify.FlexStart;
        row.style.flexWrap = Wrap.Wrap;
        row.style.alignItems = Align.Center;
        var index = (int)kind;
        var test = connectionTests[index];
        connectionButtons[index] = AddSecondaryButton(row, "测试连接", 86, () =>
        {
            _ = test.TestAsync(draft);
            RefreshConnections();
        });
        connectionLabels[index] = AddSettingsHint(row, "");
        connectionLabels[index].style.display = DisplayStyle.None;
        RefreshConnections();
    }

    private void RefreshConnections()
    {
        for (var index = 0; index < connectionTests.Length; index++)
        {
            var label = connectionLabels[index];
            if (label == null) continue;
            var test = connectionTests[index];
            var status = test.Status;
            var message = status == "尚未测试" ? "" : status;
            if (label.text != message)
            {
                label.text = message;
                label.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                Color tone = status == "连接成功" ? new Color32(188, 232, 142, 255) :
                    status.StartsWith("连接失败", StringComparison.Ordinal) ? (Color)new Color32(255, 192, 174, 255) : SettingsMuted;
                label.style.color = tone;
            }
            var button = connectionButtons[index];
            var pending = test.Pending;
            if (button.enabledSelf == pending)
            {
                button.SetEnabled(!pending);
                button.style.opacity = pending ? 0.55f : 1f;
                var panel = button.panel;
                VisualElement underMouse = null;
                if (!pending && panel != null &&
                    PointerDeviceState.GetPanel(PointerId.mousePointerId, panel.contextType)?.Pointer == panel.Pointer)
                    underMouse = panel.Pick(PointerDeviceState.GetPointerPosition(PointerId.mousePointerId, panel.contextType));
                SetSecondaryHover(button, underMouse != null && (underMouse.Pointer == button.Pointer || button.Contains(underMouse)));
            }
        }
    }

    [HideFromIl2Cpp]
    private Button AddSecondaryButton(VisualElement row, string title, int width, Action action)
    {
        var button = AddSettingsButton(row, title, action);
        ClearThemeFrame(button);
        SettingsOutline(button, new Color32(72, 85, 85, 255), 7);
        button.style.color = (Color)new Color32(239, 244, 242, 255);
        button.style.unityFontStyleAndWeight = FontStyle.Normal;
        button.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(e => SetSecondaryHover(e.currentTarget.TryCast<Button>(), true)),
            TrickleDown.NoTrickleDown);
        button.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(e => SetSecondaryHover(e.currentTarget.TryCast<Button>(), false)),
            TrickleDown.NoTrickleDown);
        button.style.width = width;
        button.style.flexShrink = button.style.flexGrow = 0;
        button.style.height = button.style.minHeight = 39.25f;
        button.style.paddingTop = button.style.paddingBottom = 7;
        button.style.paddingLeft = button.style.paddingRight = 12;
        button.style.marginLeft = button.style.marginTop = button.style.marginBottom = 0;
        button.style.marginRight = 12;
        return button;
    }

    [HideFromIl2Cpp]
    private static void SetSecondaryHover(Button button, bool hovered)
    {
        button.style.backgroundColor = hovered && button.enabledInHierarchy
            ? (Color)new Color32(41, 54, 52, 255) : Color.clear;
    }

    [HideFromIl2Cpp]
    private static void ClearLabelSpacing(Label label)
    {
        label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
    }

    [HideFromIl2Cpp]
    private Label AddSettingsHint(VisualElement parent, string text)
    {
        var hint = SettingsLabel(text, 20);
        ClearLabelSpacing(hint);
        hint.style.height = StyleKeyword.Auto;
        hint.style.minHeight = 20.15f;
        hint.style.minWidth = 0;
        hint.style.maxWidth = Length.Percent(100);
        hint.style.flexShrink = 1;
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.fontSize = 13;
        hint.style.unityTextAlign = TextAnchor.MiddleLeft;
        hint.style.unityFontStyleAndWeight = FontStyle.Normal;
        hint.style.color = SettingsMuted;
        parent.Add(hint);
        return hint;
    }

    [HideFromIl2Cpp]
    private void ResetConnection(ModelChoices kind)
    {
        connectionTests[(int)kind].Reset();
        RefreshConnections();
    }

    private void SaveSettings()
    {
        if (settingsTab == SettingsTab.Style && rebuildRequested && settingsStyleEdited)
        {
            if (configuration.VoiceRebuild != null || configuration.SelectedTextModel == null ||
                configuration.SelectedVoice == null || !configuration.Enabled)
            {
                configMessage = configuration.VoiceRebuild != null ? "已有重录任务，请等待它完成。" : "请先保存有效的解说和配音模型。";
                RenderSettings();
                return;
            }
            var dialog = OpenProfileDialog("重录所有配音");
            var notice = SettingsLabel("重录所有配音需要一次性消耗大量解说和配音模型的预算。将重做打底语音和当前库中仍可用的补录。", 72);
            notice.style.whiteSpace = WhiteSpace.Normal;
            dialog.Add(notice);
            AddProfileActions(dialog, "确认并保存", () =>
            {
                var oldKey = voiceLock.ActiveVoiceKey ??
                    (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
                var plan = VoiceRebuildPlan.Create((string)settingsDraft["commentaryStyle"], configuration.SelectedTextModel,
                    configuration.SelectedVoice, baseVoiceCache.ReadRebuildSources(oldKey));
                CommitSettings(plan);
            });
            return;
        }
        if (settingsTab != SettingsTab.Services || !configuration.Enabled)
        {
            CommitSettings();
            return;
        }
        if (voiceSaveCheck != null) return;
        var selected = settingsDraft["activeVoiceProfile"].GetValue<string>();
        var row = settingsDraft["voiceProfiles"].AsArray().Select(option => option.AsObject())
            .FirstOrDefault(option => (string)option["id"] == selected);
        var pendingVoice = row == null ? null : new ModelChoice(selected, (string)row["name"], row);
        var signature = StarterVoiceSignature(pendingVoice);
        if (pendingVoice == null || pendingVoice.Voice.Length == 0 || string.IsNullOrWhiteSpace(pendingVoice.ApiKey) ||
            signature == StarterVoiceSignature(configuration.SelectedVoice))
        {
            CommitSettings();
            return;
        }
        var legacy = StarterDrafts.LegacyVoiceKey(pendingVoice.VoiceSignature, starterStyle);
        var lines = baseVoiceLines;
        voiceSaveDraft = settingsDraft.ToJsonString();
        settingsSaveButton?.SetEnabled(false);
        voiceSaveCheck = Task.Run(() => baseVoiceCache.HasPreparedStarters(signature, lines, legacy));
    }

    private void UpdateVoiceSaveCheck()
    {
        if (voiceSaveCheck?.IsCompleted != true) return;
        var completed = voiceSaveCheck;
        voiceSaveCheck = null;
        var validDraft = settingsTab == SettingsTab.Services && settingsDraft?.ToJsonString() == voiceSaveDraft;
        voiceSaveDraft = null;
        if (completed.IsFaulted) _ = completed.Exception;
        settingsSaveButton?.SetEnabled(settingsServicesEdited);
        if (!validDraft) return;
        if (completed.IsCompletedSuccessfully && completed.Result)
        {
            CommitSettings();
            return;
        }
        var dialog = OpenProfileDialog("切换配音音色");
        var notice = SettingsLabel("切换音色会重新合成打底语音，可能一次性消耗大量配音预算。本场比赛继续用原音色。", 72);
        notice.style.whiteSpace = WhiteSpace.Normal;
        dialog.Add(notice);
        AddProfileActions(dialog, "确认并保存", () => CommitSettings());
    }

    [HideFromIl2Cpp]
    private void CommitSettings(VoiceRebuildPlan plan = null)
    {
        try
        {
            var saveServices = settingsTab == SettingsTab.Services;
            var updated = configuration.SaveSettings(configPath, settingsDraft, saveServices, plan);
            ApplyConfiguration(updated);
            ReadSelectedVoice();
            savedSettingsView = PluginConfiguration.EditServices(updated);
            if (saveServices)
            {
                var styleDraft = settingsDraft["commentaryStyle"]?.DeepClone();
                settingsDraft = PluginConfiguration.EditServices(updated);
                if (settingsStyleEdited) settingsDraft["commentaryStyle"] = styleDraft;
                settingsServicesEdited = false;
            }
            if (!saveServices)
            {
                settingsStyleEdited = false;
                rebuildRequested = false;
            }
            configMessage = plan == null ? "设置已保存。" : "设置已保存，旧录音会播放到新库准备好。";
        }
        catch (Exception error) { configMessage = SettingsError(error); }
        RenderSettings();
    }

    [HideFromIl2Cpp]
    private static string SettingsError(Exception error) => error switch
    {
        InvalidDataException => error.Message,
        JsonException json => $"配置格式错误，请检查第 {(json.LineNumber ?? 0) + 1} 行。",
        IOException or UnauthorizedAccessException => "无法读写配置文件，请检查文件权限、只读状态和可用空间。",
        _ => "配置无法使用，请检查字段类型和内容。",
    };

    [HideFromIl2Cpp]
    private VisualElement SettingsColumn(VisualElement parent)
    {
        var column = new VisualElement();
        column.style.flexGrow = 1;
        if (!narrowPanel) column.style.flexBasis = 0;
        column.style.flexShrink = 0;
        column.style.minWidth = 0;
        column.style.paddingBottom = 10;
        parent.Add(column);
        return column;
    }

    [HideFromIl2Cpp]
    private static VisualElement SettingsBar(VisualElement parent)
    {
        var bar = new VisualElement();
        bar.style.flexDirection = FlexDirection.Row;
        bar.style.justifyContent = Justify.SpaceBetween;
        bar.style.flexShrink = 0;
        parent.Add(bar);
        return bar;
    }

    [HideFromIl2Cpp]
    private static void ClearThemeFrame(VisualElement element)
    {
        if (element == null) return;
        var style = element.style;
        style.backgroundImage = StyleKeyword.None;
        style.backgroundColor = Color.clear;
        style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = 0;
    }

    [HideFromIl2Cpp]
    private static void SettingsOutline(VisualElement element, Color border, int radius)
    {
        var style = element.style;
        style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = border;
        style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = 1;
        style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = radius;
    }

    [HideFromIl2Cpp]
    private static void StyleSettingsField(VisualElement owner, VisualElement surface)
    {
        ClearThemeFrame(surface);
        SettingsOutline(surface, new Color32(57, 69, 73, 255), 7);
        surface.style.backgroundColor = (Color)new Color32(17, 23, 25, 255);
        owner.RegisterCallback<FocusInEvent>((Action<FocusInEvent>)(e => SetFieldBorder(e.currentTarget.TryCast<VisualElement>(), SettingsAccent)),
            TrickleDown.NoTrickleDown);
        owner.RegisterCallback<FocusOutEvent>((Action<FocusOutEvent>)(e => SetFieldBorder(e.currentTarget.TryCast<VisualElement>(), new Color32(57, 69, 73, 255))),
            TrickleDown.NoTrickleDown);
    }

    [HideFromIl2Cpp]
    private static void SetFieldBorder(VisualElement owner, Color color)
    {
        VisualElement surface = owner.TryCast<TextField>()?.textInput;
        var style = (surface ?? owner).style;
        style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = color;
    }

    [HideFromIl2Cpp]
    private void AddUsageChoice(VisualElement parent, string title, Action action, bool selected, bool segment = false)
    {
        var button = AddSettingsButton(parent, title, action);
        ClearThemeFrame(button);
        SettingsOutline(button, selected && !segment ? new Color(0.24f, 0.33f, 0.26f) : Color.clear, segment ? 4 : 6);
        button.style.color = selected ? SettingsAccent : SettingsMuted;
        button.style.backgroundColor = selected ? new Color(0.15f, 0.20f, 0.17f) : Color.clear;
        button.style.paddingLeft = button.style.paddingRight = segment ? 11 : 15;
        button.style.marginTop = button.style.marginBottom = button.style.marginLeft = button.style.marginRight = 0;
        if (segment)
        {
            if (parent.childCount > 1) button.style.marginLeft = 4;
            button.style.height = button.style.minHeight = button.style.maxHeight = 32;
            button.style.paddingTop = button.style.paddingBottom = 0;
        }
        else
        {
            if (parent.childCount > 1) button.style.marginLeft = 8;
            button.style.height = button.style.minHeight = 41.25f;
            button.style.paddingTop = button.style.paddingBottom = 8;
        }
        button.style.fontSize = segment ? 13 : 15;
    }

    [HideFromIl2Cpp]
    private Button AddSettingsButton(VisualElement parent, string title, Action action, bool selected = false)
    {
        var button = new Button((Action)(() =>
        {
            ReadSettingsInputs();
            action();
        })) { text = title };
        button.style.minHeight = 32;
        button.style.marginRight = 8;
        button.style.marginBottom = 4;
        button.style.fontSize = 15;
        button.style.color = selected ? new Color(0.77f, 0.93f, 0.66f) : Color.white;
        button.style.backgroundColor = selected ? new Color(0.17f, 0.23f, 0.18f) : new Color(0.14f, 0.18f, 0.18f);
        parent.Add(button);
        return button;
    }
}
