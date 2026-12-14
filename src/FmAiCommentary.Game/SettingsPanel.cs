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
    private Label usagePeriod, usageWarning;
    private Label usageTextRequests, usageVoiceRequests;
    private static readonly string[] UsageRows = { "解说模型 · 输入", "解说模型 · 输出", "配音模型" };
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
    private VisualElement matchDetails, matchDivider;
    private Button selectedMatchButton;
    private int visibleMatches;

    private enum SettingsTab { Services, Style, Usage }
    private SettingsTab settingsTab;
    private JsonObject settingsDraft;
    private bool configFileError;
    private GenericDropdownMenu protocolMenu;
    private CatalogModel[] lastPublicVoiceCatalog = Array.Empty<CatalogModel>();
    private VisualElement voicePicker;
    private VisualElement voicePickerAnchor;
    private Label voiceIdHint;
    private EventCallback<PointerDownEvent> voicePickerOutsideClick;
    private Button settingsSaveButton;
    private Label settingsSaveStatus;
    private string settingsFavoriteMessage;
    private bool settingsServicesEdited, settingsStyleEdited;
    private JsonObject savedSettingsView;
    private VisualElement profileDialog;
    private CancellationTokenSource catalogCancellation;
    private Task<CatalogModel[]> modelCatalog;
    private Action<CatalogModel[]> showModelCatalog;
    private Task<VoiceLibraryMatch> voiceSaveCheck;
    private string voiceSaveDraft;
    private PluginConfiguration voiceSaveConfiguration;
    private SettingsTab voiceSaveTab;
    private Task<VoiceRebuildPlan> rebuildPlanRead;
    private PluginConfiguration rebuildPlanConfig;
    private bool rebuildSmartEnabled;
    private Action animateSmartSwitch;
    private Toggle rebuildVoice;
    private bool rebuildRequested;
    private VisualElement settingsBody;
    private Label settingsTitle;
    private VisualElement settingsTabs, settingsFooter;
    private ScrollView settingsScroll;
    private float settingsScrollHeight;
    private bool narrowPanel;
    private const int SingleLineInputHeight = 42;
    private static readonly Color SettingsRule = new Color32(49, 61, 64, 255);
    private static readonly Color SettingsAccent = new Color32(194, 232, 143, 255);
    private static readonly Color SettingsMuted = new Color32(181, 194, 194, 255);
    private static readonly Color SettingsText = new Color32(238, 244, 241, 255);
    private static readonly Color SettingsFieldLine = new Color32(57, 69, 73, 255);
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
        animateSmartSwitch?.Invoke();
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
        if (!panelOpen || settingsScroll == null) return;
        // Measure the content inside the viewport. The title, tabs and save row stay outside its scroll range.
        var available = maxHeight - 2;
        for (var i = 0; i < settingsPanel.childCount; i++)
        {
            var child = settingsPanel.ElementAt(i);
            if (child.Pointer != settingsScroll.Pointer && (profileDialog == null || child.Pointer != profileDialog.Pointer) &&
                (voicePicker == null || child.Pointer != voicePicker.Pointer) &&
                (voiceIdHint == null || child.Pointer != voiceIdHint.Pointer))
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
        animateSmartSwitch = null;
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel = null;
        settingsScroll = null;
        settingsTitle = null;
        settingsTabs = settingsFooter = null;
        settingsSaveStatus = null;
        settingsFavoriteMessage = null;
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
        animateSmartSwitch = null;
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel.Clear();
        settingsFooter = null;
        settingsSaveButton = null;
        settingsSaveStatus = null;
        rebuildVoice = null;
        var heading = SettingsBar(settingsPanel);
        heading.style.alignItems = Align.Center;
        heading.style.borderBottomWidth = 1;
        heading.style.borderBottomColor = SettingsRule;
        settingsTitle = SettingsLabel("比赛解说设置", 48);
        ClearLabelSpacing(settingsTitle);
        settingsTitle.style.color = SettingsText;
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
        foreach (var (tab, title) in new[] { (SettingsTab.Services, "模型配置"), (SettingsTab.Style, "解说配置"), (SettingsTab.Usage, "用量统计") })
        {
            var selected = tab == settingsTab;
            var button = AddSettingsButton(tabs, title, () =>
            {
                if (tab == SettingsTab.Style && settingsTab != tab) rebuildRequested = false;
                settingsTab = tab;
                RenderSettings();
            });
            ClearThemeFrame(button);
            button.style.height = button.style.minHeight = 47;
            button.style.width = 60;
            button.style.flexShrink = 0;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.style.paddingTop = button.style.paddingBottom = 11;
            button.style.paddingLeft = button.style.paddingRight = 0;
            button.style.marginTop = button.style.marginLeft = button.style.marginBottom = 0;
            button.style.unityFontStyleAndWeight = selected ? FontStyle.Bold : FontStyle.Normal;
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
                RenderSmartSwitch();
                AddSettingsInput(settingsBody, settingsDraft, "commentaryStyle", "", multiline: true);
                var actions = SettingsBar(settingsBody);
                actions.style.alignItems = Align.Center;
                actions.style.flexWrap = Wrap.Wrap;
                actions.style.marginTop = 15;
                AddSecondaryButton(actions, "恢复默认风格", 120, () =>
                {
                    settingsDraft["commentaryStyle"] = PluginConfiguration.DefaultStyle;
                    MarkSettingsEdited(style: true);
                    configMessage = "已恢复默认文字，保存后生效。";
                    RenderSettings();
                });
                rebuildVoice = new Toggle { text = "用新风格重录所有配音", value = rebuildRequested };
                rebuildVoice.style.marginLeft = rebuildVoice.style.marginRight = rebuildVoice.style.marginBottom = 0;
                rebuildVoice.style.marginTop = 26.5f;
                rebuildVoice.style.height = 22.5f;
                rebuildVoice.style.color = SettingsText;
                UpdateRebuildChoice();
                var checkmark = rebuildVoice.Q<VisualElement>(className: "unity-toggle__checkmark");
                VisualElement tick = null;
                if (checkmark != null)
                {
                    checkmark.style.width = checkmark.style.height = 13;
                    checkmark.style.marginRight = 8;
                    checkmark.style.backgroundImage = StyleKeyword.None;
                    SettingsOutline(checkmark, SettingsFieldLine, 3);
                    checkmark.style.alignItems = Align.Center;
                    checkmark.style.justifyContent = Justify.Center;
                    tick = new VisualElement { pickingMode = PickingMode.Ignore };
                    tick.style.width = 8;
                    tick.style.height = 5;
                    tick.style.marginBottom = 2;
                    tick.style.borderLeftWidth = tick.style.borderBottomWidth = 2;
                    tick.style.borderLeftColor = tick.style.borderBottomColor = (Color)new Color32(21, 32, 19, 255);
                    tick.style.rotate = new Rotate(Angle.Degrees(-45f));
                    checkmark.Add(tick);
                    StyleRebuildCheckmark(checkmark, tick, rebuildRequested);
                }
                rebuildVoice.RegisterCallback<ChangeEvent<bool>>((Action<ChangeEvent<bool>>)(change =>
                {
                    rebuildRequested = change.newValue;
                    if (checkmark != null) StyleRebuildCheckmark(checkmark, tick, rebuildRequested);
                    RefreshSettingsSaveButton();
                }), TrickleDown.NoTrickleDown);
                settingsBody.Add(rebuildVoice);
            }
        }
        RenderSettingsFooter();
        SizeSettingsChrome();
    }

    private void RenderSmartSwitch()
    {
        var row = SettingsBar(settingsBody);
        row.style.alignItems = Align.Center;
        row.style.flexWrap = Wrap.Wrap;
        AddTitle(row, "智能解说");
        var hint = AddSettingsHint(settingsBody, "");
        hint.style.borderBottomWidth = 1;
        hint.style.borderBottomColor = SettingsRule;
        hint.style.paddingBottom = 16;
        hint.style.marginBottom = 16;
        AddTitle(settingsBody, "解说风格提示词").style.marginBottom = 8;

        var enabled = (bool)settingsDraft[PluginConfiguration.SmartKey];
        var position = enabled ? 1f : 0f;
        var hovered = false;
        var state = SettingsLabel("", 28);
        ClearLabelSpacing(state);
        state.style.width = 42;
        state.pickingMode = PickingMode.Ignore;
        var track = new VisualElement { pickingMode = PickingMode.Ignore };
        track.style.width = 48;
        track.style.height = 28;
        track.style.justifyContent = Justify.Center;
        SettingsOutline(track, Color.clear, 14);
        var thumb = new VisualElement { pickingMode = PickingMode.Ignore };
        thumb.style.width = thumb.style.height = 22;
        SettingsOutline(thumb, Color.clear, 11);
        track.Add(thumb);
        var button = AddSettingsButton(row, "", () =>
        {
            enabled = !enabled;
            settingsDraft[PluginConfiguration.SmartKey] = enabled;
            MarkSettingsEdited(style: true);
            ShowState();
            animateSmartSwitch = Animate;
        });
        ClearThemeFrame(button);
        button.style.flexDirection = FlexDirection.Row;
        button.style.alignItems = Align.Center;
        button.style.height = 44;
        button.style.marginRight = button.style.marginBottom = 0;
        button.style.paddingLeft = button.style.paddingRight = 0;
        button.Add(state);
        button.Add(track);
        button.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ => { hovered = true; Paint(); }),
            TrickleDown.NoTrickleDown);
        button.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ => { hovered = false; Paint(); }),
            TrickleDown.NoTrickleDown);
        ShowState();
        Paint();

        Label AddTitle(VisualElement parent, string text)
        {
            var title = SettingsLabel(text, 27);
            ClearLabelSpacing(title);
            title.style.fontSize = 18;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(title);
            return title;
        }

        void ShowState()
        {
            state.text = enabled ? "开启" : "关闭";
            hint.text = enabled
                ? "根据实时赛况生成赛前介绍、战术分析和精彩镜头点评。关闭此功能，每场可节省约 50%～60% 的费用。"
                : "仅保留固定解说和球员点名，当前每场已节省约 50%～60% 的费用。";
        }

        void Animate()
        {
            var target = enabled ? 1f : 0f;
            position = Mathf.MoveTowards(position, target, Time.unscaledDeltaTime / 0.18f);
            Paint();
            if (position == target) animateSmartSwitch = null;
        }

        void Paint()
        {
            var fill = Color.Lerp(new Color32(117, 131, 135, 255), SettingsAccent, position);
            track.style.backgroundColor = hovered ? Color.Lerp(fill, Color.white, 0.12f) : fill;
            thumb.style.backgroundColor = Color.Lerp(Color.white, new Color32(32, 54, 30, 255), position);
            thumb.style.marginLeft = 2 + 20 * position;
        }
    }

    [HideFromIl2Cpp]
    private void UpdateRebuildChoice()
    {
        var style = ((string)settingsDraft["commentaryStyle"]).Trim();
        var show = style.Length > 0 && style != PluginConfiguration.DefaultStyle.Trim();
        rebuildVoice.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        if (!show) rebuildVoice.value = rebuildRequested = false;
    }

    [HideFromIl2Cpp]
    private static void StyleRebuildCheckmark(VisualElement checkmark, VisualElement tick, bool checkedValue)
    {
        checkmark.style.backgroundColor = checkedValue ? SettingsAccent : (Color)new Color32(17, 23, 25, 255);
        tick.style.display = checkedValue ? DisplayStyle.Flex : DisplayStyle.None;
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
        var message = settingsTab == SettingsTab.Style && string.IsNullOrEmpty(configMessage) ? rebuildStatus : configMessage;
        if (settingsTab == SettingsTab.Style && settingsStyleEdited)
            message = "有未保存的改动。" + (configMessage == "设置已保存。" ? "" : configMessage);
        if (settingsTab == SettingsTab.Services && settingsFavoriteMessage != null) message = settingsFavoriteMessage;
        settingsSaveStatus = SettingsLabel(message, 36);
        ClearLabelSpacing(settingsSaveStatus);
        settingsSaveStatus.style.height = StyleKeyword.Auto;
        settingsSaveStatus.style.minHeight = 20;
        settingsSaveStatus.style.fontSize = 13;
        settingsSaveStatus.style.color = SettingsMuted;
        settingsSaveStatus.style.whiteSpace = WhiteSpace.Normal;
        settingsSaveStatus.style.flexGrow = 1;
        settingsSaveStatus.style.minWidth = 0;
        footer.Add(settingsSaveStatus);
        if (settingsTab == SettingsTab.Services)
            AddSecondaryButton(footer, "导出日志", 90, OpenDiagnosticExport).style.marginRight = 0;
        if (settingsTab != SettingsTab.Usage && settingsDraft != null && !configFileError)
        {
            var save = settingsSaveButton = AddSettingsButton(footer, "保存设置", SaveSettings);
            save.style.width = 90;
            save.style.flexShrink = 0;
            StyleSettingsPrimary(save);
            save.style.marginLeft = 8;
            save.style.marginTop = save.style.marginRight = save.style.marginBottom = 0;
            save.style.paddingLeft = save.style.paddingRight = 14;
            save.style.paddingTop = save.style.paddingBottom = 7;
            save.style.height = save.style.minHeight = 38.5f;
            save.style.unityFontStyleAndWeight = FontStyle.Bold;
            RefreshSettingsSaveButton();
        }
    }

    private void RefreshSettingsSaveButton() =>
        SetSettingsSaveEnabled(voiceSaveCheck == null && (settingsTab == SettingsTab.Style
            ? (settingsStyleEdited || rebuildRequested) && rebuildPlanRead == null
            : settingsServicesEdited || settingsTab == SettingsTab.Services && configuration?.RequiresVoiceApproval == true));

    private void SetSettingsSaveEnabled(bool enabled)
    {
        if (settingsSaveButton == null) return;
        settingsSaveButton.SetEnabled(enabled);
        settingsSaveButton.style.opacity = 1;
        settingsSaveButton.style.backgroundColor = enabled ? (Color)new Color32(185, 218, 139, 255) : (Color)new Color32(96, 116, 82, 255);
        settingsSaveButton.style.color = enabled ? (Color)new Color32(21, 32, 19, 255) : (Color)new Color32(22, 32, 27, 255);
    }

    private void RenderUsage()
    {
        var views = UsageSelector(settingsBody);
        views.style.alignSelf = Align.FlexStart;
        views.style.marginBottom = 14;
        AddUsageChoice(views, "时间汇总", () => { showMatchUsage = false; RenderSettings(); }, !showMatchUsage, 87);
        AddUsageChoice(views, "场次明细", () => { showMatchUsage = true; RenderSettings(); }, showMatchUsage, 87);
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
        toolbar.style.marginBottom = 10;
        usagePeriod = MatchDetailText(toolbar, "正在读取用量…");
        usagePeriod.style.color = SettingsMuted;
        usagePeriod.style.fontSize = 13;
        usagePeriod.style.minHeight = 20.15f;
        usagePeriod.style.marginRight = 12;
        usagePeriod.style.marginTop = 12;
        var filters = UsageSelector(toolbar);
        filters.style.marginTop = 12;
        foreach (var (days, label) in new[] { (7, "最近 7 天"), (30, "最近 30 天"), (0, "全部") })
            AddUsageChoice(filters, label, () => { usageDays = days; RenderSettings(); }, usageDays == days);

        AddUsageHeader(settingsBody, summary: true);
        for (int rowIndex = 0; rowIndex < UsageRows.Length; rowIndex++)
        {
            var cells = AddUsageRow(settingsBody, rowIndex, summary: true);
            if (rowIndex != 1)
            {
                var count = AddUsageText(cells[1], "…");
                if (rowIndex == 0) usageTextRequests = count;
                else usageVoiceRequests = count;
            }
            if (rowIndex == 0)
            {
                usageCacheMissed = AddCacheNumber(cells[2]);
                usageCacheRead = AddCacheNumber(cells[3]);
                usageCacheRate = AddCacheRate(cells[3]);
            }
            for (int i = 0; i < 2; i++)
            {
                var label = AddUsageText(cells[4 + i], "…");
                usageValues[rowIndex * 2 + i] = (label, new UsageNumber(label));
                label.enableRichText = true;
                if (i == 0)
                {
                    label.style.unityFontStyleAndWeight = FontStyle.Bold;
                    label.style.color = SettingsAccent;
                    usageMissingNotes[rowIndex] = AddUsageNote(cells[4]);
                }
            }
        }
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
            usageTextRequests.text = readable ? $"{cache.Requests:N0} 次" : "未知";
            usageVoiceRequests.text = readable ? $"{totals.VoiceRequests:N0} 次" : "未知";
            SetCacheNumber(usageCacheMissed, cache.Missed);
            SetCacheNumber(usageCacheRead, cache.Read);
            SetCacheRate(usageCacheRate, cache);
            var rows = new[] { (totals?.Input, totals?.UnknownInput), (totals?.Output, totals?.UnknownOutput), (totals?.Voice, totals?.UnknownVoice) };
            for (int row = 0; row < rows.Length; row++)
            {
                var (total, unknown) = rows[row];
                var missing = usageMissingNotes[row];
                SetUsageNote(missing, readable && unknown > 0 ? $"{unknown:N0} 次未记录" : "");
                missing.tooltip = readable && unknown > 0 && row != 2 ? totals.MissingTextNote() : null;
                missing.pickingMode = string.IsNullOrEmpty(missing.tooltip) ? PickingMode.Ignore : PickingMode.Position;
                var unit = row == 2 ? "字符" : "词元";
                var sum = usageValues[row * 2];
                sum.Number.Set(sum.Label, readable ? total : null, "", unit, "", "未知");
                var average = usageValues[row * 2 + 1];
                average.Number.Set(average.Label, readable && totals.Matches > 0 ? (decimal?)total / totals.Matches : null,
                    "", unit, "", readable ? "—" : "未知");
                if (row == 2 && readable)
                {
                    sum.Label.tooltip = $"{total:N0} 估算计费字符";
                    if (totals.Matches > 0) average.Label.tooltip = $"{(decimal?)total / totals.Matches:N2} 估算计费字符";
                }
            }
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
        matchList.verticalScrollerVisibility = ScrollerVisibility.Auto;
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
        matchDivider = new VisualElement();
        matchDivider.style.backgroundColor = SettingsRule;
        matchDivider.style.flexShrink = 0;
        columns.Add(matchDivider);
        matchDetails = SettingsColumn(columns);
        matchDetails.style.paddingBottom = 0;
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
        matchList.style.height = StyleKeyword.Auto;
        matchList.style.maxHeight = narrowPanel ? 180 : 460;
        matchList.style.width = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(Length.Percent(26));
        matchList.style.minWidth = narrowPanel ? 0 : 176;
        matchDivider.style.width = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(1);
        matchDivider.style.height = narrowPanel ? new StyleLength(1) : new StyleLength(StyleKeyword.Auto);
        matchDivider.style.marginTop = matchDivider.style.marginBottom = narrowPanel ? 15.5f : 0;
        matchDivider.style.marginLeft = matchDivider.style.marginRight = narrowPanel ? 0 : 15.5f;
        matchDetails.style.flexBasis = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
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
                if (result.Find(selectedUsageMatch) == null)
                    selectedUsageMatch = result.Matches.FirstOrDefault()?.Id;
                matchList.parent.style.display = result.Matches.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (old == null || old.Matches.Length != result.Matches.Length ||
                    !old.Matches.Select(m => (m.Id, m.ListTitle, m.Score)).SequenceEqual(result.Matches.Select(m => (m.Id, m.ListTitle, m.Score))))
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
            button.style.marginLeft = button.style.marginRight = 0;
            button.style.marginTop = 0;
            button.style.marginBottom = 4;
            button.style.paddingLeft = button.style.paddingRight = 10;
            button.style.paddingTop = button.style.paddingBottom = 8;
            button.tooltip = match.Start.ToString("yyyy-MM-dd HH:mm");
            var repeated = matchHistory.Matches.Count(other => other.Start.Date == match.Start.Date &&
                other.Home == match.Home && other.Away == match.Away && other.Score == match.Score) > 1;
            var date = AddUsageText(button, match.Start.ToString(repeated ? "MM-dd HH:mm" : "MM-dd"), fontSize: 12);
            date.pickingMode = PickingMode.Ignore;
            date.style.color = SettingsMuted;
            date.style.unityTextAlign = TextAnchor.MiddleCenter;
            date.style.marginBottom = 3;
            AddScoreboard(button, match, compact: true);
            StyleMatchButton(button, match.Id == selectedUsageMatch);
            if (match.Id == selectedUsageMatch)
                selectedMatchButton = button;
        }
    }

    [HideFromIl2Cpp]
    private static void StyleMatchButton(Button button, bool selected)
    {
        ClearThemeFrame(button);
        SettingsOutline(button, Color.clear, 4);
        button.style.borderLeftWidth = button.style.borderRightWidth = button.style.borderTopWidth = button.style.borderBottomWidth = 0;
        button.style.backgroundColor = selected ? (Color)new Color32(38, 53, 43, 255) : Color.clear;
        foreach (var score in button.Query<Label>(name: null, className: null).ToList())
            score.style.color = selected ? SettingsAccent : SettingsMuted;
    }

    private void ShowMatchDetails()
    {
        matchDetails.Clear();
        if (matchHistory.Find(selectedUsageMatch) is not { } match) return;
        AddScoreboard(matchDetails, match, compact: false);
        if (match.Models.Length == 0)
        {
            MatchDetailText(matchDetails, matchHistory.Warning.Length == 0 ? "这场比赛没有模型调用记录。" : "模型用量未记录。");
            return;
        }
        AddUsageHeader(matchDetails, summary: false);
        var text = match.Models.Where(model => model.Kind == "text").ToArray();
        var speech = match.Models.Where(model => model.Kind == "voice").ToArray();
        var cache = text.Aggregate(default(CacheUsage), (total, model) => total + model.Cache);
        var missingTextReason = UsageTotals.FormatMissingTextNote(match.MissingTextReasons);
        for (int i = 0; i < UsageRows.Length; i++)
        {
            var cells = AddUsageRow(matchDetails, i, summary: false);
            var models = i == 2 ? speech : text;
            var requests = models.Sum(model => model.Requests);
            if (i != 1)
            {
                foreach (var model in models)
                {
                    var name = UsageModelName(model.Model);
                    var detail = i == 2 ? $"{model.Amount(model.Voice, model.MissingVoice)} 字符" :
                        $"输入 {model.Amount(model.Input, model.MissingInput)} · 输出 {model.Amount(model.Output, model.MissingOutput)} 词元";
                    if (i == 0 && models.Length > 1 && model.Cache.HitRate is decimal rate)
                        detail += $"\n未命中 {model.Cache.Missed:N0} · 命中 {model.Cache.Read:N0}\n{rate:0.0%}";
                    SetUsageNote(AddUsageNote(cells[0], left: true), models.Length == 1 ? name : $"{name}\n{model.Requests:N0} 次 · {detail}");
                }
                AddUsageText(cells[1], $"{requests:N0} 次");
            }
            if (i == 0)
            {
                SetCacheNumber(AddCacheNumber(cells[2]), cache.Missed);
                SetCacheNumber(AddCacheNumber(cells[3]), cache.Read);
                var rate = AddCacheRate(cells[3]);
                rate.style.marginTop = 6;
                rate.style.paddingBottom = 5;
                SetCacheRate(rate, cache);
            }
            var (amount, missing, unit) = i switch
            {
                0 => (text.Sum(model => model.Input), text.Sum(model => model.MissingInput), "词元"),
                1 => (text.Sum(model => model.Output), text.Sum(model => model.MissingOutput), "词元"),
                _ => (speech.Sum(model => model.Voice), speech.Sum(model => model.MissingVoice), "字符"),
            };
            var total = AddUsageText(cells[4], "");
            total.style.color = SettingsAccent;
            total.style.unityFontStyleAndWeight = FontStyle.Bold;
            new UsageNumber(total).Set(total, requests == 0 || missing < requests ? amount : null, "", unit, "", "未记录");
            if (i == 2 && missing < requests) total.tooltip = $"{amount:N0} 估算计费字符";
            if (missing > 0)
            {
                var note = AddUsageNote(cells[4]);
                SetUsageNote(note, $"{missing:N0} 次未记录");
                if (i != 2 && missingTextReason.Length > 0)
                {
                    note.tooltip = missingTextReason;
                    note.pickingMode = PickingMode.Position;
                }
            }
        }
    }

    [HideFromIl2Cpp]
    private (Label Label, UsageNumber Number) AddCacheNumber(VisualElement parent)
    {
        var label = MatchDetailText(parent, "—");
        ClearLabelSpacing(label);
        label.style.minHeight = 0;
        label.style.fontSize = 14;
        label.style.unityTextAlign = TextAnchor.MiddleRight;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = SettingsAccent;
        label.enableRichText = true;
        return (label, new UsageNumber(label));
    }

    [HideFromIl2Cpp]
    private Label AddCacheRate(VisualElement parent)
    {
        var label = MatchDetailText(parent, "");
        ClearLabelSpacing(label);
        label.style.minHeight = 0;
        label.style.marginTop = 4;
        label.style.fontSize = 13;
        label.style.unityTextAlign = TextAnchor.MiddleRight;
        label.style.color = SettingsMuted;
        return label;
    }

    [HideFromIl2Cpp]
    private static void SetCacheNumber((Label Label, UsageNumber Number) cell, long? amount) =>
        cell.Number.Set(cell.Label, amount, "", "", "", "");

    [HideFromIl2Cpp]
    private static void SetCacheRate(Label label, CacheUsage cache)
    {
        SetUsageNote(label, cache.HitRate is decimal rate ? $"{rate:0.0%}" : "");
        label.pickingMode = PickingMode.Ignore;
    }

    private sealed class UsageNumber
    {
        private decimal? value;
        private string prefix, unit, note;
        private float measuredWidth = -1;

        internal UsageNumber(Label label)
        {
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
            var suffix = unit;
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
    private void AddScoreboard(VisualElement parent, MatchUsage match, bool compact)
    {
        var row = SettingsBar(parent);
        row.pickingMode = PickingMode.Ignore;
        row.style.alignItems = Align.Center;
        if (!compact) row.style.marginBottom = 10;
        if (!compact) row.style.minHeight = 22.5f;
        var left = AddUsageText(row, match.Home ?? "未记录", fontSize: 15);
        var score = AddUsageText(row, match.Score.Replace(" 比 ", " : "), fontSize: 15);
        var right = AddUsageText(row, match.Away ?? "未记录", left: true, fontSize: 15);
        foreach (var team in new[] { left, right })
        {
            team.style.flexGrow = 1;
            team.style.flexBasis = 0;
            if (!compact) team.style.unityFontStyleAndWeight = FontStyle.Bold;
        }
        score.style.whiteSpace = WhiteSpace.NoWrap;
        score.style.flexShrink = 0;
        score.style.marginLeft = score.style.marginRight = 6;
        score.style.unityFontStyleAndWeight = FontStyle.Bold;
        score.style.color = SettingsAccent;
    }

    [HideFromIl2Cpp]
    private void AddUsageHeader(VisualElement parent, bool summary)
    {
        var cells = AddUsageCells(SettingsBar(parent), summary);
        var titles = new[] { "项目", "请求次数", "缓存未命中量", "缓存命中量", "总用量", "场均用量" };
        for (int i = 0; i < cells.Length; i++)
        {
            var heading = AddUsageText(cells[i], titles[i], left: i == 0, fontSize: 12);
            heading.style.minHeight = 18;
            heading.style.color = SettingsMuted;
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
        }
    }

    [HideFromIl2Cpp]
    private VisualElement[] AddUsageRow(VisualElement parent, int index, bool summary)
    {
        var row = SettingsBar(parent);
        row.style.minHeight = 68;
        row.style.borderTopWidth = 1;
        row.style.borderTopColor = SettingsRule;
        var cells = AddUsageCells(row, summary);
        AddUsageText(cells[0], UsageRows[index], left: true);
        return cells;
    }

    [HideFromIl2Cpp]
    private static VisualElement[] AddUsageCells(VisualElement row, bool summary)
    {
        row.style.paddingTop = row.style.paddingBottom = 11;
        row.style.alignItems = Align.FlexStart;
        var cells = new VisualElement[summary ? 6 : 5];
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i] = new VisualElement();
            cell.style.width = Length.Percent(i == 0 ? 24f : 76f / (cells.Length - 1));
            cell.style.minWidth = 0;
            cell.style.paddingLeft = i == 0 ? 0 : 5;
            cell.style.paddingRight = i == cells.Length - 1 ? 0 : 5;
            row.Add(cell);
        }
        return cells;
    }

    [HideFromIl2Cpp]
    private Label AddUsageText(VisualElement parent, string value, bool left = false, int fontSize = 14)
    {
        var label = MatchDetailText(parent, value);
        ClearLabelSpacing(label);
        label.pickingMode = PickingMode.Ignore;
        label.style.minHeight = label.style.minWidth = 0;
        label.style.fontSize = fontSize;
        label.style.color = SettingsText;
        label.style.unityTextAlign = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
        return label;
    }

    [HideFromIl2Cpp]
    private Label AddUsageNote(VisualElement parent, bool left = false)
    {
        var label = AddUsageText(parent, "", left, 13);
        label.style.marginTop = 4;
        label.style.color = SettingsMuted;
        label.style.display = DisplayStyle.None;
        return label;
    }

    [HideFromIl2Cpp]
    private static void SetUsageNote(Label label, string value)
    {
        label.text = value;
        label.style.display = value.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
    }

    [HideFromIl2Cpp]
    private string UsageModelName(string model)
    {
        if (model == DoubaoSpeechClient.Model) return "Doubao-Seed-TTS 3.0";
        if (string.IsNullOrEmpty(model)) return "未记录";
        var profiles = configuration.TextModels.Where(choice => choice.Model == model).ToArray();
        var names = profiles.Select(choice => choice.ModelDisplayName).Distinct(StringComparer.Ordinal).ToArray();
        return names.Length == 1 && !string.IsNullOrWhiteSpace(names[0]) ? names[0] : model;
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
        formatButton.style.marginBottom = 0;
        formatButton.style.flexGrow = formatButton.style.flexShrink = 0;
        formatButton.style.height = formatButton.style.minHeight = formatButton.style.maxHeight = SingleLineInputHeight;
        ClearLabelSpacing(formatLabel);
        formatLabel.style.height = 23.25f;
        formatLabel.style.minWidth = 0;
        formatLabel.style.flexShrink = 1;
        formatLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
        formatLabel.pickingMode = PickingMode.Ignore;
        formatButton.Add(formatLabel);
        formatButton.Add(SettingsChevron());
        AddSettingsInput(writingSection, writer, "apiKey", "访问密钥", password: true);
        AddConnectionRow(writingSection, ModelChoices.Text, writer);
        var voice = RenderModelChoice(voiceSection, "配音模型", "voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
        AddCatalogField(voiceSection, voice, voiceCatalog: true);
        AddSettingsInput(voiceSection, voice, "apiKey", "配音密钥", password: true);
        AddConnectionRow(voiceSection, ModelChoices.Voice, voice);
    }

    [HideFromIl2Cpp]
    private static VisualElement SettingsChevron()
    {
        var arrow = new VisualElement();
        arrow.style.width = arrow.style.height = 7;
        arrow.style.flexShrink = 0;
        arrow.style.marginLeft = 5;
        arrow.style.marginBottom = 3;
        arrow.style.borderBottomWidth = arrow.style.borderRightWidth = 2;
        arrow.style.borderBottomColor = arrow.style.borderRightColor = SettingsMuted;
        arrow.style.rotate = new Rotate(Angle.Degrees(45f));
        arrow.pickingMode = PickingMode.Ignore;
        return arrow;
    }

    [HideFromIl2Cpp]
    private JsonObject RenderModelChoice(VisualElement parent, string title, string listKey, string activeKey, ModelChoices kind)
    {
        var rows = settingsDraft[listKey].AsArray().Select(item => item.AsObject()).ToArray();
        var active = settingsDraft[activeKey].GetValue<string>();
        var selected = rows.FirstOrDefault(row => row["id"].GetValue<string>() == active) ?? rows[0];
        var titleRow = SettingsBar(parent);
        titleRow.style.justifyContent = Justify.FlexStart;
        titleRow.style.alignItems = Align.FlexStart;
        titleRow.style.flexWrap = Wrap.Wrap;
        titleRow.style.minHeight = 27;
        titleRow.style.marginBottom = 17;
        var heading = SettingsLabel(title, 31);
        ClearLabelSpacing(heading);
        heading.style.fontSize = 18;
        heading.style.height = heading.style.minHeight = 27;
        heading.style.width = 72;
        heading.style.unityFontStyleAndWeight = FontStyle.Bold;
        heading.style.unityTextAlign = TextAnchor.MiddleLeft;
        titleRow.Add(heading);
        if (kind == ModelChoices.Voice)
        {
            heading.style.marginRight = 12;
            var product = AddSettingsHint(titleRow, "Doubao-Seed-TTS 3.0");
            ClearLabelSpacing(product);
            product.style.whiteSpace = WhiteSpace.NoWrap;
            product.style.flexShrink = 0;
            product.style.height = product.style.minHeight = 20.15f;
            product.style.marginTop = 5;
            if (rows.Length > 1 || active == "")
            {
                Button chooser = null;
                chooser = AddSettingsButton(parent, "", () =>
                    OpenSettingsMenu(chooser, rows.Select(row => (ProfileName(rows, row), (string)row["id"] == active, (Action)(() =>
                    {
                        settingsDraft[activeKey] = row["id"].GetValue<string>();
                        MarkSettingsEdited();
                        ResetConnection(kind);
                        RenderSettings();
                    })))));
                StyleSettingsField(chooser, chooser);
                chooser.style.flexDirection = FlexDirection.Row;
                chooser.style.justifyContent = Justify.SpaceBetween;
                chooser.style.paddingLeft = chooser.style.paddingRight = 11;
                AddUsageText(chooser, active == "" ? "未选择" : ProfileName(rows, selected), left: true, fontSize: 15);
                chooser.Add(SettingsChevron());
            }
        }
        if (kind == ModelChoices.Text)
        {
            AddFieldLabel(parent, "配置名称", first: true);
            var controls = SettingsBar(parent);
            controls.style.alignItems = Align.Center;
            Button chooser = null;
            chooser = AddSettingsButton(controls, "", () =>
                OpenSettingsMenu(chooser, rows.Select(row => (
                    ProfileName(rows, row),
                    (string)row["id"] == active, (Action)(() =>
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
            chooser.style.flexDirection = FlexDirection.Row;
            chooser.style.alignItems = Align.Center;
            chooser.style.justifyContent = Justify.SpaceBetween;
            chooser.style.marginLeft = chooser.style.marginTop = chooser.style.marginBottom = 0;
            chooser.style.marginRight = 4;
            chooser.style.paddingLeft = chooser.style.paddingRight = 11;
            var name = AddUsageText(chooser, active == "" ? "未选择" : ProfileName(rows, selected), left: true, fontSize: 15);
            name.style.whiteSpace = WhiteSpace.NoWrap;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            chooser.Add(SettingsChevron());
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
        button.style.marginTop = button.style.marginBottom = button.style.marginLeft = 0;
        button.style.marginRight = title == "删除" ? 0 : 4;
        button.style.paddingLeft = button.style.paddingRight = 6;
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
                    ["id"] = id, ["name"] = name, ["endpoint"] = "", ["model"] = "", ["modelDisplayName"] = null,
                    ["apiKey"] = "", ["apiType"] = ModelChoice.Responses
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
    private void OpenSettingsMenu(VisualElement anchor, IEnumerable<(string Title, bool Selected, Action Choose)> options)
    {
        CloseProtocolMenu();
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
    private void OpenVoicePicker(TextField anchor, JsonObject profile, Action<CatalogModel> choose)
    {
        voicePickerAnchor = anchor;
        voicePicker = new VisualElement { pickingMode = PickingMode.Ignore };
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
        var openBelow = roomBelow >= 313 || roomBelow >= roomAbove;
        if (openBelow) popup.style.top = bounds.yMax - panel.yMin + 4;
        else popup.style.bottom = panel.yMax - bounds.yMin + 4;
        popup.style.paddingLeft = popup.style.paddingRight = popup.style.paddingTop = popup.style.paddingBottom = 4;
        popup.style.backgroundColor = (Color)new Color32(23, 31, 33, 255);
        SettingsOutline(popup, SettingsRule, 6);
        var search = VoicePickerInput("搜索音色名称或编号");
        search.style.marginBottom = 4;
        popup.Add(search);
        var results = new ScrollView();
        results.horizontalScrollerVisibility = results.verticalScrollerVisibility = ScrollerVisibility.Hidden;
        results.style.maxHeight = Math.Clamp((openBelow ? roomBelow : roomAbove) - 116, 20, 196);
        popup.Add(results);
        var footer = SettingsBar(popup);
        footer.style.alignItems = Align.Center;
        footer.style.marginTop = 4;
        footer.style.paddingTop = 8;
        footer.style.paddingBottom = footer.style.paddingLeft = footer.style.paddingRight = 4;
        footer.style.borderTopWidth = 1;
        footer.style.borderTopColor = SettingsRule;
        var paste = VoicePickerInput("粘贴音色编号");
        paste.style.flexGrow = 1;
        paste.style.flexBasis = paste.style.minWidth = 0;
        paste.style.marginRight = 8;
        footer.Add(paste);
        var error = MatchDetailText(popup, "");
        error.style.display = DisplayStyle.None;
        error.style.fontSize = 13;
        error.style.color = (Color)new Color32(230, 129, 121, 255);
        var draft = settingsDraft;
        var catalog = lastPublicVoiceCatalog.Length > 0 ? lastPublicVoiceCatalog :
            new[] { new CatalogModel(null, "正在读取官方音色…", "官方音色") };

        void ReportEdit(string message)
        {
            MarkSettingsEdited();
            settingsFavoriteMessage = settingsServicesEdited ? message : null;
            settingsSaveStatus.text = settingsFavoriteMessage ?? configMessage;
        }

        void RenderVoiceResults(string keyword)
        {
            HideVoiceIdHint();
            results.Clear();
            var shown = false;
            var publicIds = catalog.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
            var personal = draft[PluginConfiguration.PersonalVoicesKey].AsObject()
                .Where(entry => (bool)entry.Value["favorite"] && !publicIds.Contains(entry.Key))
                .Select(entry => (Entry: new CatalogModel(entry.Key, (string)entry.Value["name"]), Favorite: true)).ToArray();
            var official = catalog.Where(entry => entry.Group == "官方音色").Select(entry => (Entry: entry, Favorite: false)).ToArray();
            RenderGroup("我的音色", personal);
            RenderGroup("官方音色", official);
            if (!shown && keyword.Length > 0) MatchDetailText(results, "没有匹配的音色。");

            void RenderGroup(string title, IEnumerable<(CatalogModel Entry, bool Favorite)> entries)
            {
                var matches = entries.Where(choice => choice.Entry.Id == null ? keyword.Length == 0 :
                    choice.Entry.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    choice.Entry.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0 && keyword.Length > 0) return;
                var heading = MatchDetailText(results, title);
                ClearLabelSpacing(heading);
                heading.style.fontSize = 12;
                heading.style.color = SettingsMuted;
                heading.style.paddingTop = heading.style.paddingBottom = 5;
                heading.style.paddingLeft = heading.style.paddingRight = 9;
                foreach (var (entry, favorite) in matches)
                {
                    if (entry.Id == null)
                    {
                        MatchDetailText(results, entry.Name).style.color = SettingsMuted;
                        continue;
                    }
                    shown = true;
                    var selected = entry.Id == (string)profile["voice"];
                    var row = SettingsBar(results);
                    row.style.alignItems = Align.Center;
                    SettingsOutline(row, Color.clear, 4);
                    row.style.borderLeftWidth = row.style.borderRightWidth = row.style.borderTopWidth = row.style.borderBottomWidth = 0;
                    row.style.backgroundColor = selected ? (Color)new Color32(38, 53, 43, 255) : Color.clear;
                    if (!selected)
                    {
                        row.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ =>
                            row.style.backgroundColor = (Color)new Color32(37, 48, 51, 255)), TrickleDown.NoTrickleDown);
                        row.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ =>
                            row.style.backgroundColor = Color.clear), TrickleDown.NoTrickleDown);
                    }
                    var titleText = favorite ? entry.Id : NamedVoice(entry.Id, entry.Name) ?? entry.Id;
                    var item = AddSettingsButton(row, titleText, () => { CloseProtocolMenu(); choose(entry); });
                    StyleVoicePickerButton(item);
                    AddVoiceIdHint(item, () => entry.Id);
                    item.style.unityTextAlign = TextAnchor.MiddleLeft;
                    item.style.flexGrow = 1;
                    item.style.minWidth = 0;
                    item.style.whiteSpace = WhiteSpace.Normal;
                    item.style.paddingLeft = item.style.paddingRight = 9;
                    item.style.paddingTop = item.style.paddingBottom = 8;
                    item.style.color = selected ? SettingsAccent : SettingsText;
                    if (!favorite) continue;

                    var remove = AddSettingsButton(row, "−", () =>
                    {
                        PluginConfiguration.RemovePersonalVoice(draft, savedSettingsView, entry.Id);
                        var offset = results.scrollOffset;
                        RenderVoiceResults(search.value.Trim());
                        results.scrollOffset = offset;
                        ReportEdit("已从「我的音色」移除，请保存设置。");
                        search.Focus();
                    });
                    StyleVoicePickerButton(remove);
                    remove.tooltip = "从我的音色移除";
                    remove.style.width = remove.style.height = remove.style.minHeight = 30;
                    remove.style.flexShrink = 0;
                    remove.style.marginLeft = 4;
                    remove.style.fontSize = 21;
                    remove.style.unityFontStyleAndWeight = FontStyle.Bold;
                    remove.style.unityTextAlign = TextAnchor.MiddleCenter;
                    remove.style.color = (Color)new Color32(230, 129, 121, 255);
                    remove.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ =>
                        remove.style.color = (Color)new Color32(255, 155, 145, 255)), TrickleDown.NoTrickleDown);
                    remove.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ =>
                        remove.style.color = (Color)new Color32(230, 129, 121, 255)), TrickleDown.NoTrickleDown);
                }
            }
        }

        void AddFavorite()
        {
            var id = paste.value.Trim();
            var message = PluginConfiguration.AddPersonalVoice(draft, id, catalog.Any(entry => entry.Id == id));
            error.text = message;
            error.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            if (message.Length != 0) { paste.Focus(); return; }
            paste.value = "";
            search.SetValueWithoutNotify("");
            RenderVoiceResults("");
            results.scrollOffset = Vector2.zero;
            ReportEdit("已添加到「我的音色」，请保存设置。");
        }

        var add = AddSecondaryButton(footer, "添加我的音色", 101, AddFavorite);
        add.style.marginRight = 0;
        add.style.height = add.style.minHeight = SingleLineInputHeight;
        add.style.paddingTop = add.style.paddingBottom = 5;
        add.style.paddingLeft = add.style.paddingRight = 11;
        add.style.fontSize = 13;
        paste.RegisterCallback<ChangeEvent<string>>((Action<ChangeEvent<string>>)(_ => error.style.display = DisplayStyle.None),
            TrickleDown.NoTrickleDown);
        paste.RegisterCallback<KeyDownEvent>((Action<KeyDownEvent>)(e =>
        {
            if (e.keyCode is not (KeyCode.Return or KeyCode.KeypadEnter)) return;
            e.StopPropagation();
            AddFavorite();
        }), TrickleDown.TrickleDown);
        RenderVoiceResults("");
        search.RegisterCallback<ChangeEvent<string>>((Action<ChangeEvent<string>>)(change => RenderVoiceResults(change.newValue.Trim())), TrickleDown.NoTrickleDown);
        voicePickerOutsideClick = (Action<PointerDownEvent>)(e =>
        {
            var target = e.target.TryCast<VisualElement>();
            if (popup.Contains(target)) return;
            if (anchor.parent.Contains(target)) e.StopPropagation();
            CloseProtocolMenu();
        });
        settingsPanel.RegisterCallback<PointerDownEvent>(voicePickerOutsideClick, TrickleDown.TrickleDown);
        voicePicker.Add(popup);
        settingsPanel.Add(voicePicker);
        search.Focus();
        showModelCatalog = models =>
        {
            var showingVoiceName = anchor.value == VoiceFieldLabel(profile);
            if (models.Length > 0) lastPublicVoiceCatalog = models;
            if (showingVoiceName) anchor.SetValueWithoutNotify(VoiceFieldLabel(profile));
            catalog = lastPublicVoiceCatalog.Length > 0 ? lastPublicVoiceCatalog :
                new[] { new CatalogModel(null, "暂时读不到官方音色，可手动填写编号。", "官方音色") };
            var favorites = draft[PluginConfiguration.PersonalVoicesKey].AsObject();
            var duplicate = false;
            foreach (var entry in lastPublicVoiceCatalog)
            {
                if ((bool?)favorites[entry.Id]?["favorite"] != true) continue;
                PluginConfiguration.RemovePersonalVoice(draft, savedSettingsView, entry.Id);
                duplicate = true;
            }
            if (duplicate)
            {
                error.text = "官方音色已在列表里。";
                error.style.display = DisplayStyle.Flex;
                ReportEdit("官方音色已保留在官方列表。请保存设置。");
            }
            var offset = results.scrollOffset;
            RenderVoiceResults(search.value.Trim());
            results.scrollOffset = offset;
        };
    }

    [HideFromIl2Cpp]
    private static TextField VoicePickerInput(string placeholder)
    {
        var input = new TextField { tooltip = placeholder };
        input.textEdition.placeholder = placeholder;
        input.style.height = input.style.minHeight = SingleLineInputHeight;
        input.style.flexShrink = 0;
        input.style.fontSize = 15;
        input.style.paddingLeft = input.style.paddingRight = input.style.paddingTop = input.style.paddingBottom = 0;
        input.style.marginLeft = input.style.marginTop = input.style.marginRight = input.style.marginBottom = 0;
        var editor = input.textInput;
        var text = editor.textElement;
        editor.style.marginLeft = editor.style.marginRight = editor.style.marginTop = editor.style.marginBottom = 0;
        editor.style.paddingLeft = editor.style.paddingRight = 11;
        editor.style.paddingTop = editor.style.paddingBottom = 7;
        text.style.marginLeft = text.style.marginRight = text.style.marginTop = text.style.marginBottom = 0;
        text.style.paddingLeft = text.style.paddingRight = text.style.paddingTop = text.style.paddingBottom = 0;
        text.style.fontSize = 15;
        text.style.minHeight = 23.25f;
        text.style.unityTextAlign = TextAnchor.MiddleLeft;
        ClearThemeFrame(input);
        for (VisualElement layer = text; layer != null && layer.Pointer != editor.Pointer; layer = layer.parent)
            ClearThemeFrame(layer);
        StyleSettingsField(input, editor);
        text.style.color = SettingsText;
        text.cursorColor = Color.white;
        return input;
    }

    [HideFromIl2Cpp]
    private static void StyleVoicePickerButton(Button button)
    {
        ClearThemeFrame(button);
        button.style.marginLeft = button.style.marginTop = button.style.marginRight = button.style.marginBottom = 0;
        button.style.paddingLeft = button.style.paddingTop = button.style.paddingRight = button.style.paddingBottom = 0;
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
        var input = AddSettingsInput(holder, row, valueKey, voiceCatalog ? "解说音色" : "模型名称", first: voiceCatalog);
        input.value = voiceCatalog ? VoiceFieldLabel(row) : CatalogDisplayName(row, nameKey) ?? input.value;
        if (voiceCatalog)
        {
            AddVoiceIdHint(input, () => (string)row[valueKey]);
            input.RegisterCallback<FocusOutEvent>((Action<FocusOutEvent>)(change =>
            {
                if (change.relatedTarget?.TryCast<VisualElement>() is { } next && input.Contains(next)) return;
                ReadSettingsInputs();
                if (PluginConfiguration.IsVoiceId(((string)row[valueKey]).Trim()))
                    input.SetValueWithoutNotify(VoiceFieldLabel(row));
            }), TrickleDown.NoTrickleDown);
        }
        input.textInput.style.paddingRight = 30;
        Button arrow = null;
        void Choose(CatalogModel model)
        {
            row[valueKey] = model.Id;
            if (model.Name == model.Id || string.IsNullOrWhiteSpace(model.Name)) row[nameKey] = null;
            else row[nameKey] = model.Name;
            input.value = voiceCatalog ? VoiceFieldLabel(row) : model.Name;
            MarkSettingsEdited();
            ResetConnection(voiceCatalog ? ModelChoices.Voice : ModelChoices.Text);
        }
        void RequestCatalog()
        {
            CloseProtocolMenu();
            CancelModelCatalog();
            var endpoint = voiceCatalog ? null : row["endpoint"].GetValue<string>();
            var key = row["apiKey"].GetValue<string>();
            catalogCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(voiceCatalog ? 22 : 10));
            if (voiceCatalog)
            {
                modelCatalog = ReadVoiceChoices(catalogCancellation.Token);
                OpenVoicePicker(input, row, Choose);
                return;
            }
            modelCatalog = ModelCatalogClient.ReadAsync(speechHttp, endpoint, key, catalogCancellation.Token);
            showModelCatalog = models =>
            {
                if (arrow.panel == null || endpoint != row["endpoint"].GetValue<string>() || key != row["apiKey"].GetValue<string>()) return;
                var options = new List<(string Title, bool Selected, Action Choose)>();
                string group = null;
                foreach (var model in models)
                {
                    if (model.Group != group)
                    {
                        group = model.Group;
                        options.Add((group, false, null));
                    }
                    if (model.Id == null)
                    {
                        options.Add((model.Name, false, null));
                        continue;
                    }
                    var title = models.Count(other => other.Name == model.Name) > 1 ? $"{model.Name}（{model.Id}）" : model.Name;
                    options.Add((title, model.Id == row[valueKey].GetValue<string>(), () => Choose(model)));
                }
                if (options.Count == 0)
                    options.Add(("服务没有返回模型列表，请手动填写。", false, () => input.Focus()));
                OpenSettingsMenu(input, options);
            };
        }
        arrow = AddSettingsButton(holder, "", RequestCatalog);
        ClearThemeFrame(arrow);
        arrow.style.position = Position.Absolute;
        arrow.style.top = voiceCatalog ? 25.5f : 40.5f;
        arrow.style.right = 4;
        arrow.style.width = 27;
        arrow.style.height = SingleLineInputHeight;
        arrow.style.marginRight = arrow.style.marginTop = arrow.style.marginBottom = 0;
        arrow.style.paddingLeft = arrow.style.paddingRight = arrow.style.paddingTop = arrow.style.paddingBottom = 0;
        arrow.style.alignItems = Align.Center;
        arrow.style.justifyContent = Justify.Center;
        arrow.style.backgroundColor = Color.clear;
        var chevron = SettingsChevron();
        chevron.style.marginLeft = 0;
        arrow.Add(chevron);
        arrow.tooltip = voiceCatalog ? "选择解说音色" : "从服务获取模型列表";
        input.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(e =>
        {
            if (e.button != 0 || modelCatalog != null || protocolMenu != null || voicePicker != null) return;
            ReadSettingsInputs();
            RequestCatalog();
        }), TrickleDown.NoTrickleDown);
    }

    private async Task<CatalogModel[]> ReadVoiceChoices(CancellationToken token) =>
        (await VoiceCatalogClient.ReadAsync(speechHttp, token).ConfigureAwait(false))
        .Select(voice => new CatalogModel(voice.Id, voice.Name, "官方音色")).ToArray();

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
        HideVoiceIdHint();
        if (protocolMenu?.contentContainer.panel != null) protocolMenu.Hide(giveFocusBack);
        protocolMenu = null;
        if (voicePicker == null) return;
        settingsPanel?.UnregisterCallback<PointerDownEvent>(voicePickerOutsideClick, TrickleDown.TrickleDown);
        voicePickerOutsideClick = null;
        voicePicker.RemoveFromHierarchy();
        voicePicker = null;
        if (giveFocusBack) voicePickerAnchor?.Focus();
        voicePickerAnchor = null;
        CancelModelCatalog();
    }

    [HideFromIl2Cpp]
    private static void StyleProtocolText(VisualElement node, Color color)
    {
        if (node.TryCast<TextElement>() is { } text) text.style.color = color;
        for (var i = 0; i < node.childCount; i++) StyleProtocolText(node.ElementAt(i), color);
    }

    [HideFromIl2Cpp]
    private TextField AddSettingsInput(VisualElement parent, JsonObject row, string key, string label,
        bool password = false, bool multiline = false, bool first = false)
    {
        if (label.Length > 0) AddFieldLabel(parent, label, first);
        var input = new TextField { multiline = multiline, isPasswordField = password, value = row[key].GetValue<string>() };
        if (multiline) input.maxLength = 2000;
        input.style.height = input.style.minHeight = multiline ? 210 : SingleLineInputHeight;
        input.style.flexShrink = 0;
        input.style.fontSize = 15;
        input.style.paddingLeft = input.style.paddingRight = input.style.paddingTop = input.style.paddingBottom = 0;
        input.style.marginLeft = input.style.marginRight = input.style.marginTop = 0;
        if (multiline) input.style.whiteSpace = WhiteSpace.Normal;
        input.style.marginBottom = 0;
        var editor = input.textInput;
        var text = editor.textElement;
        editor.style.marginLeft = editor.style.marginRight = editor.style.marginTop = editor.style.marginBottom = 0;
        editor.style.paddingLeft = editor.style.paddingRight = 11;
        editor.style.paddingTop = editor.style.paddingBottom = multiline ? 11 : 9;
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
        text.style.color = SettingsText;
        text.cursorColor = Color.white;
        parent.Add(input);
        settingsInputs.Add((input, row, key));
        return input;
    }

    [HideFromIl2Cpp]
    private void AddFieldLabel(VisualElement parent, string title, bool first = false)
    {
        var label = SettingsLabel(title, 22);
        label.style.height = label.style.minHeight = 19.5f;
        label.style.marginLeft = label.style.marginRight = 0;
        label.style.marginTop = first ? 0 : 15;
        label.style.marginBottom = 6;
        label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
        label.style.fontSize = 13;
        label.style.color = (Color)new Color32(216, 226, 223, 255);
        label.style.unityTextAlign = TextAnchor.MiddleLeft;
        parent.Add(label);
    }

    private void ReadSettingsInputs()
    {
        foreach (var (input, row, key) in settingsInputs)
        {
            var displayKey = key == "model" ? "modelDisplayName" : key == "voice" ? "voiceDisplayName" : null;
            var displayValue = key == "voice" ? VoiceFieldLabel(row) : displayKey == null ? null : CatalogDisplayName(row, displayKey);
            if (row[key].GetValue<string>() == input.value || displayValue == input.value) continue;
            row[key] = input.value;
            if (displayKey != null) row[displayKey] = null;
            if ((key is "endpoint" or "apiKey") && row.Parent == settingsDraft["textModels"] &&
                CatalogDisplayName(row, "modelDisplayName") is { } oldName)
            {
                var modelBox = settingsInputs.FirstOrDefault(entry => ReferenceEquals(entry.Row, row) && entry.Key == "model").Input;
                if (modelBox != null && modelBox.value == oldName) modelBox.value = row["model"].GetValue<string>();
                row["modelDisplayName"] = null;
                CancelModelCatalog();
            }
            MarkSettingsEdited(style: key == "commentaryStyle");
            if (key != "commentaryStyle") ResetConnection(ReferenceEquals(row.Parent, settingsDraft["voiceProfiles"]) ? ModelChoices.Voice : ModelChoices.Text);
        }
    }

    [HideFromIl2Cpp]
    private static string CatalogDisplayName(JsonObject row, string key) =>
        row[key] is JsonValue name && name.TryGetValue<string>(out var value) ? value : null;

    [HideFromIl2Cpp]
    private string VoiceFieldLabel(JsonObject profile)
    {
        var id = ((string)profile["voice"]).Trim();
        if (id.Length == 0) return "";
        var official = lastPublicVoiceCatalog.FirstOrDefault(entry => entry.Id == id);
        if (NamedVoice(id, official?.Name) is { } officialName) return officialName;
        if (id.StartsWith("S_", StringComparison.Ordinal) ||
            (bool?)settingsDraft[PluginConfiguration.PersonalVoicesKey][id]?["favorite"] == true)
            return id;
        return NamedVoice(id, CatalogDisplayName(profile, "voiceDisplayName")) ?? id;
    }

    private static string NamedVoice(string id, string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim() != id ? name : null;

    [HideFromIl2Cpp]
    private void AddVoiceIdHint(VisualElement target, Func<string> readId)
    {
        target.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ =>
        {
            HideVoiceIdHint();
            var id = readId().Trim();
            if (id.Length == 0) return;
            var hint = voiceIdHint = MatchDetailText(settingsPanel, id);
            ClearLabelSpacing(hint);
            hint.pickingMode = PickingMode.Ignore;
            hint.style.position = Position.Absolute;
            hint.style.left = target.worldBound.xMin - settingsPanel.worldBound.xMin;
            hint.style.top = target.worldBound.yMax - settingsPanel.worldBound.yMin;
            hint.style.backgroundColor = (Color)new Color32(17, 23, 25, 255);
            hint.style.color = SettingsText;
            hint.style.paddingLeft = hint.style.paddingRight = 6;
            hint.style.paddingTop = hint.style.paddingBottom = 3;
            SettingsOutline(hint, SettingsRule, 3);
        }), TrickleDown.NoTrickleDown);
        target.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ => HideVoiceIdHint()), TrickleDown.NoTrickleDown);
    }

    private void HideVoiceIdHint()
    {
        voiceIdHint?.RemoveFromHierarchy();
        voiceIdHint = null;
    }

    private bool CommentarySettingsChanged() =>
        (string)settingsDraft["commentaryStyle"] != (string)savedSettingsView["commentaryStyle"] ||
        (bool)settingsDraft[PluginConfiguration.SmartKey] != (bool)savedSettingsView[PluginConfiguration.SmartKey];

    [HideFromIl2Cpp]
    private void MarkSettingsEdited(bool style = false)
    {
        if (style) settingsStyleEdited = CommentarySettingsChanged();
        else settingsServicesEdited = PluginConfiguration.ServiceProfilesChanged(settingsDraft, savedSettingsView) ||
            settingsDraft[PluginConfiguration.PersonalVoicesKey].ToJsonString() !=
            savedSettingsView[PluginConfiguration.PersonalVoicesKey].ToJsonString();
        if (style && rebuildVoice != null)
        {
            UpdateRebuildChoice();
            if (settingsTab == SettingsTab.Style && settingsSaveStatus != null)
                settingsSaveStatus.text = settingsStyleEdited ? "有未保存的改动。" : rebuildStatus;
        }
        RefreshSettingsSaveButton();
    }

    [HideFromIl2Cpp]
    private void AddConnectionRow(VisualElement parent, ModelChoices kind, JsonObject draft)
    {
        var row = SettingsBar(parent);
        row.style.justifyContent = Justify.FlexStart;
        row.style.flexWrap = Wrap.Wrap;
        row.style.alignItems = Align.Center;
        row.style.marginTop = 15;
        var index = (int)kind;
        var test = connectionTests[index];
        connectionButtons[index] = AddSecondaryButton(row, "测试连接", 90, () =>
        {
            _ = test.TestAsync(draft, configuration.ReasoningEffort);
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
        SettingsOutline(button, SettingsFieldLine, 7);
        button.style.color = SettingsText;
        button.style.unityFontStyleAndWeight = FontStyle.Normal;
        button.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(e => SetSecondaryHover(e.currentTarget.TryCast<Button>(), true)),
            TrickleDown.NoTrickleDown);
        button.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(e => SetSecondaryHover(e.currentTarget.TryCast<Button>(), false)),
            TrickleDown.NoTrickleDown);
        button.style.width = width;
        button.style.flexShrink = button.style.flexGrow = 0;
        button.style.height = button.style.minHeight = 38.5f;
        button.style.paddingTop = button.style.paddingBottom = 7;
        button.style.paddingLeft = button.style.paddingRight = 14;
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
        if (voiceSaveCheck != null || settingsTab == SettingsTab.Style && rebuildPlanRead != null) return;
        if (settingsTab == SettingsTab.Style && rebuildRequested)
        {
            var style = ((string)settingsDraft["commentaryStyle"]).Trim();
            var alreadyQueued = runningRebuild != null || configuration.ApplicableVoiceRebuild?.Style == style;
            if (alreadyQueued)
            {
                configMessage = runningRebuild != null ? "已有重录任务，请等待它完成。" : "此风格已有重录任务，重启游戏可继续。";
                RenderSettings();
                return;
            }
            CheckVoiceLibrary(configuration.SelectedVoice, style);
            return;
        }
        if (settingsTab != SettingsTab.Services)
        {
            CommitSettings();
            return;
        }
        if (!PluginConfiguration.ServiceProfilesChanged(settingsDraft, savedSettingsView) && !configuration.RequiresVoiceApproval)
        {
            CommitSettings();
            return;
        }
        var selected = settingsDraft["activeVoiceProfile"].GetValue<string>();
        var row = settingsDraft["voiceProfiles"].AsArray().Select(option => option.AsObject())
            .FirstOrDefault(option => (string)option["id"] == selected);
        var pendingVoice = row == null ? null : new ModelChoice(selected, (string)row["name"], row);
        var signature = StarterVoiceSignature(pendingVoice);
        if (pendingVoice == null || pendingVoice.Voice.Length == 0 || string.IsNullOrWhiteSpace(pendingVoice.ApiKey) ||
            signature == StarterVoiceSignature(configuration.SelectedVoice) && !configuration.RequiresVoiceApproval)
        {
            CommitSettings();
            return;
        }
        CheckVoiceLibrary(pendingVoice, starterStyle);
    }

    [HideFromIl2Cpp]
    private void CheckVoiceLibrary(ModelChoice voice, string style)
    {
        var current = starterDrafts == null ? null : new ReadyStarterProfile(starterDrafts.Key, null, starterStyle);
        var lastReady = lastReadyStarters;
        var writer = configuration.SelectedTextModel;
        voiceSaveConfiguration = configuration;
        voiceSaveTab = settingsTab;
        voiceSaveDraft = settingsDraft.ToJsonString();
        voiceSaveCheck = Task.Run(() =>
        {
            if (current != null) VoiceLibraryReuse.Remember(starterDirectory, current.DraftKey, current.Style);
            return VoiceLibraryReuse.Find(starterDirectory, baseVoiceCache, writer, voice, style, current, lastReady);
        });
        _ = voiceSaveCheck.ContinueWith(task => { _ = task.Exception; }, TaskScheduler.Default);
        RefreshSettingsSaveButton();
    }

    private void UpdateRebuildPlan()
    {
        if (rebuildPlanRead?.IsCompleted != true) return;
        var completed = rebuildPlanRead;
        var savedConfig = rebuildPlanConfig;
        rebuildPlanRead = null;
        rebuildPlanConfig = null;
        try
        {
            if (!completed.IsCompletedSuccessfully)
                throw new InvalidDataException("暂时无法读取原录音库，请稍后重新确认。");
            var plan = completed.Result;
            var approvedDraft = new JsonObject { ["commentaryStyle"] = plan.Style, [PluginConfiguration.SmartKey] = rebuildSmartEnabled };
            var updated = savedConfig.SaveSettings(configPath, approvedDraft, saveServices: false, rebuild: plan);
            ApplyConfiguration(updated);
            ReadSelectedVoice();
            if (panelOpen)
            {
                savedSettingsView = PluginConfiguration.EditServices(updated);
                settingsStyleEdited = CommentarySettingsChanged();
                rebuildRequested = false;
            }
            configMessage = "设置已保存，旧录音会播放到新库准备好。";
            rebuildStatus = configMessage;
            Record("已保存确认的重录任务。");
        }
        catch (Exception error) { configMessage = SettingsError(error); }
        if (panelOpen && settingsTab == SettingsTab.Style) RenderSettings();
    }

    private void UpdateVoiceSaveCheck()
    {
        if (voiceSaveCheck?.IsCompleted != true) return;
        var completed = voiceSaveCheck;
        voiceSaveCheck = null;
        var validDraft = settingsTab == voiceSaveTab && configuration == voiceSaveConfiguration &&
            settingsDraft?.ToJsonString() == voiceSaveDraft && (settingsTab != SettingsTab.Style || rebuildRequested);
        voiceSaveDraft = null;
        voiceSaveConfiguration = null;
        RefreshSettingsSaveButton();
        if (!validDraft) return;
        if (!completed.IsCompletedSuccessfully)
        {
            configMessage = "暂时无法检查已有录音，请重试。";
            RenderSettings();
            return;
        }
        var library = completed.Result;
        if (library?.Complete == true)
        {
            CommitSettings(library);
            return;
        }
        if (settingsTab == SettingsTab.Style)
        {
            ConfirmStyleRebuild(library);
            return;
        }
        var dialog = OpenProfileDialog("切换配音音色");
        AddBudgetNotice(dialog, library == null ? "没有可核实的现有录音库。继续会合成基础解说配音，可能一次性消耗大量配音预算。"
            : "会复用已有文稿和录音，只补齐缺少的内容，可能消耗写词或配音预算。");
        var checkedConfiguration = configuration;
        var checkedDraft = settingsDraft.ToJsonString();
        var checkedStyle = starterStyle;
        AddProfileActions(dialog, "确认并保存", () =>
        {
            if (!ConfirmLibraryCheck(checkedConfiguration, checkedDraft)) return;
            var selected = (string)settingsDraft["activeVoiceProfile"];
            var row = settingsDraft["voiceProfiles"].AsArray().Select(item => item.AsObject())
                .First(option => (string)option["id"] == selected);
            var voice = new ModelChoice(selected, (string)row["name"], row);
            var writerId = (string)settingsDraft["activeTextModel"];
            var writerRow = settingsDraft["textModels"].AsArray().Select(item => item.AsObject())
                .FirstOrDefault(option => (string)option["id"] == writerId);
            var writer = writerRow == null ? null : new ModelChoice(writerId, (string)writerRow["name"], writerRow);
            var repair = library != null && VoiceRebuildPlan.HasServices(writer, voice)
                ? VoiceRebuildPlan.Create(VoiceLibraryReuse.EffectiveStyle(checkedStyle), writer, voice, library.Additional,
                    library.Key, library.Repair, switchesVoice: true)
                : null;
            CommitSettings(repair: repair, approveVoicePreparation: true);
        });
    }

    [HideFromIl2Cpp]
    private bool ConfirmLibraryCheck(PluginConfiguration checkedConfiguration, string checkedDraft)
    {
        if (configuration == checkedConfiguration && settingsDraft.ToJsonString() == checkedDraft) return true;
        configMessage = "设置或录音库已变化，请重新保存以检查可复用的录音。";
        RenderSettings();
        return false;
    }

    [HideFromIl2Cpp]
    private void ConfirmStyleRebuild(VoiceLibraryMatch library)
    {
        if (!configuration.Enabled || !VoiceRebuildPlan.HasServices(configuration.SelectedTextModel, configuration.SelectedVoice))
        {
            configMessage = "请先保存有效的解说和配音模型。";
            RenderSettings();
            return;
        }
        var dialog = OpenProfileDialog("重录所有配音");
        AddBudgetNotice(dialog, library == null ? "没有可核实的现有录音库。重录所有配音需要一次性消耗大量解说和配音模型的预算。"
            : "会复用已有文稿和录音，只补齐缺少的内容，可能消耗写词或配音预算。");
        var checkedConfiguration = configuration;
        var checkedDraft = settingsDraft.ToJsonString();
        AddProfileActions(dialog, "确认并保存", () =>
        {
            if (!ConfirmLibraryCheck(checkedConfiguration, checkedDraft)) return;
            CloseProfileDialog();
            var oldKey = voiceLock.ActiveVoiceKey ??
                (requestedVoiceSignature == null ? null : BaseVoiceCache.VoiceKey(requestedVoiceSignature));
            var style = (string)settingsDraft["commentaryStyle"];
            rebuildSmartEnabled = (bool)settingsDraft[PluginConfiguration.SmartKey];
            var current = rebuildPlanConfig = configuration;
            SetSettingsSaveEnabled(false);
            rebuildPlanRead = Task.Run(() => VoiceRebuildPlan.Create(style, current.SelectedTextModel,
                current.SelectedVoice, library?.Additional ?? baseVoiceCache.ReadRebuildSources(oldKey), library?.Key, library?.Repair));
            _ = rebuildPlanRead.ContinueWith(task => { _ = task.Exception; }, TaskScheduler.Default);
        });
    }

    [HideFromIl2Cpp]
    private void AddBudgetNotice(VisualElement parent, string message)
    {
        var notice = AddUsageText(parent, message, left: true, fontSize: 14);
        notice.style.color = SettingsMuted;
        notice.style.marginBottom = 18;
    }

    [HideFromIl2Cpp]
    private void CommitSettings(VoiceLibraryMatch reuse = null, VoiceRebuildPlan repair = null, bool approveVoicePreparation = false)
    {
        try
        {
            var saveServices = settingsTab == SettingsTab.Services;
            if (saveServices) settingsFavoriteMessage = null;
            var pendingRebuild = configuration.ApplicableVoiceRebuild;
            var updated = configuration.SaveSettings(configPath, settingsDraft, saveServices, rebuild: repair,
                reuseLibraryKey: reuse?.Key, approveVoicePreparation: approveVoicePreparation);
            if (saveServices && updated.RequiresVoiceApproval == configuration.RequiresVoiceApproval &&
                !PluginConfiguration.ServiceProfilesChanged(settingsDraft, savedSettingsView))
                configuration = updated;
            else
            {
                ApplyConfiguration(updated);
                ReadSelectedVoice();
            }
            savedSettingsView = PluginConfiguration.EditServices(updated);
            if (saveServices)
            {
                var styleDraft = (string)settingsDraft["commentaryStyle"];
                var smartDraft = (bool)settingsDraft[PluginConfiguration.SmartKey];
                settingsDraft = PluginConfiguration.EditServices(updated);
                if (settingsStyleEdited)
                {
                    settingsDraft["commentaryStyle"] = styleDraft;
                    settingsDraft[PluginConfiguration.SmartKey] = smartDraft;
                }
                settingsServicesEdited = false;
            }
            if (!saveServices)
            {
                settingsStyleEdited = false;
                rebuildRequested = false;
            }
            configMessage = pendingRebuild != null && updated.ApplicableVoiceRebuild == null
                ? "设置已保存。原重录任务与当前设置不一致，已暂停并保留进度。" : "设置已保存。";
            if (reuse != null) configMessage = "设置已保存，已复用现有录音。";
            if (repair != null) configMessage = "设置已保存，将补齐缺少的录音。";
            if (pendingRebuild != null && updated.ApplicableVoiceRebuild == null) rebuildStatus = configMessage;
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
        SettingsOutline(surface, SettingsFieldLine, 7);
        surface.style.backgroundColor = (Color)new Color32(17, 23, 25, 255);
        owner.RegisterCallback<FocusInEvent>((Action<FocusInEvent>)(e => SetFieldBorder(e.currentTarget.TryCast<VisualElement>(), SettingsAccent)),
            TrickleDown.NoTrickleDown);
        owner.RegisterCallback<FocusOutEvent>((Action<FocusOutEvent>)(e => SetFieldBorder(e.currentTarget.TryCast<VisualElement>(), SettingsFieldLine)),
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
    private VisualElement UsageSelector(VisualElement parent)
    {
        var selector = SettingsBar(parent);
        selector.style.justifyContent = Justify.FlexStart;
        selector.style.flexWrap = Wrap.Wrap;
        selector.style.backgroundColor = (Color)new Color32(17, 23, 25, 255);
        SettingsOutline(selector, SettingsRule, 7);
        selector.style.paddingLeft = selector.style.paddingRight = selector.style.paddingTop = selector.style.paddingBottom = 3;
        return selector;
    }

    [HideFromIl2Cpp]
    private void AddUsageChoice(VisualElement parent, string title, Action action, bool selected, int minWidth = 0)
    {
        var button = AddSettingsButton(parent, title, action);
        ClearThemeFrame(button);
        SettingsOutline(button, Color.clear, 4);
        button.style.borderLeftWidth = button.style.borderRightWidth = button.style.borderTopWidth = button.style.borderBottomWidth = 0;
        button.style.color = selected ? SettingsAccent : SettingsMuted;
        button.style.backgroundColor = selected ? (Color)new Color32(38, 53, 43, 255) : Color.clear;
        button.style.paddingLeft = button.style.paddingRight = 9;
        button.style.paddingTop = button.style.paddingBottom = 6;
        button.style.marginTop = button.style.marginBottom = button.style.marginLeft = button.style.marginRight = 0;
        if (parent.childCount > 1) button.style.marginLeft = 2;
        button.style.height = button.style.minHeight = 34.5f;
        button.style.minWidth = minWidth;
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
