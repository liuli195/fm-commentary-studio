using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
    private int usageDays = 30;
    private bool fullUsage;
    private int usageRevision;
    private DateTime usageDate;
    private float nextUsageRefresh;
    private Task<UsageTotals> usageRead;
    private Label usagePeriod, usageWarning;
    private readonly Label[] usageValues = new Label[6];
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
    private string openChoiceList;
    private VisualElement settingsBody;
    private Label settingsTitle;
    private VisualElement settingsTabs, settingsFooter;
    private ScrollView settingsScroll;
    private float settingsScrollHeight;
    private bool narrowPanel;
    private bool pairedServiceFields;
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
        var keyboard = Keyboard.current;
        if (keyboard?.f8Key.wasPressedThisFrame == true)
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
        if (keyboard?.escapeKey.wasPressedThisFrame == true || settingsHost == null || settingsHost.WasCollected ||
            settingsPanel.WasCollected || settingsPanel.panel == null)
        {
            CloseSettingsPanel();
            return;
        }
        ReadSettingsInputs();
        RefreshConnections();
        if (settingsTab == SettingsTab.Usage) RefreshUsage();
        SizeSettingsPanel();
    }

    private void SizeSettingsPanel()
    {
        var hostBounds = settingsHost.rootVisualElement.worldBound;
        var hostWidth = hostBounds.width;
        var width = Math.Min(hostWidth * 0.94f, 990f);
        settingsPanel.style.left = (hostWidth - width) / 2;
        settingsPanel.style.width = width;
        var narrow = width < 720;
        var paired = width >= 880;
        var narrowChanged = narrowPanel != narrow;
        if (narrowChanged || pairedServiceFields != paired)
        {
            narrowPanel = narrow;
            pairedServiceFields = paired;
            if (panelOpen && (narrowChanged || settingsTab == SettingsTab.Services))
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
        var available = hostBounds.height * 0.90f - 2;
        for (var i = 0; i < settingsPanel.childCount; i++)
        {
            var child = settingsPanel.ElementAt(i);
            if (child.Pointer != settingsScroll.Pointer) available -= child.layout.height;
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
        usageDays = 30;
        fullUsage = false;
        showMatchUsage = false;
        selectedUsageMatch = null;
        matchHistory = null;
        settingsTab = SettingsTab.Services;
        openChoiceList = null;
        connectionTests[(int)ModelChoices.Text] = new(ModelChoices.Text, adaptiveWriter, speech);
        connectionTests[(int)ModelChoices.Voice] = new(ModelChoices.Voice, adaptiveWriter, speech);
        settingsPanel = new VisualElement();
        settingsPanel.style.position = Position.Absolute;
        SizeSettingsPanel();
        settingsPanel.style.top = Length.Percent(5);
        settingsPanel.style.maxHeight = Length.Percent(90);
        settingsPanel.style.backgroundColor = new Color(0.095f, 0.12f, 0.13f);
        settingsPanel.style.borderLeftWidth = settingsPanel.style.borderRightWidth =
            settingsPanel.style.borderTopWidth = settingsPanel.style.borderBottomWidth = 1;
        settingsPanel.style.borderLeftColor = settingsPanel.style.borderRightColor =
            settingsPanel.style.borderTopColor = settingsPanel.style.borderBottomColor = SettingsRule;
        settingsPanel.style.borderTopLeftRadius = settingsPanel.style.borderTopRightRadius =
            settingsPanel.style.borderBottomLeftRadius = settingsPanel.style.borderBottomRightRadius = 14;
        settingsPanel.style.overflow = Overflow.Hidden;
        if (settingsFontDefinition is not null) settingsPanel.style.unityFontDefinition = settingsFontDefinition;
        settingsHost.rootVisualElement.Add(settingsPanel);
        RenderSettings();
        return true;
    }

    private void CloseSettingsPanel()
    {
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
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel.Clear();
        settingsFooter = null;
        var heading = SettingsBar(settingsPanel);
        heading.style.paddingTop = heading.style.paddingBottom = 10;
        heading.style.alignItems = Align.Center;
        heading.style.borderBottomWidth = 1;
        heading.style.borderBottomColor = SettingsRule;
        settingsTitle = SettingsLabel("比赛解说设置", 40);
        settingsTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
        heading.Add(settingsTitle);
        var close = AddSettingsButton(heading, "关闭", CloseSettingsPanel);
        ClearButtonSurface(close);
        var tabs = settingsTabs = SettingsBar(settingsPanel);
        tabs.style.justifyContent = Justify.FlexStart;
        tabs.style.borderBottomColor = SettingsRule;
        tabs.style.borderBottomWidth = 1;
        foreach (var (tab, title) in new[] { (SettingsTab.Services, "服务设置"), (SettingsTab.Style, "解说风格"), (SettingsTab.Usage, "用量统计") })
        {
            var selected = tab == settingsTab;
            var button = AddSettingsButton(tabs, title, () => { settingsTab = tab; openChoiceList = null; RenderSettings(); });
            ClearButtonSurface(button);
            button.style.minHeight = 42;
            button.style.marginBottom = 0;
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
                settingsBody.Add(SettingsLabel("保存后用于新写的解说词。已有录音可以继续播放。", 28));
                AddSettingsInput(settingsBody, settingsDraft, "commentaryStyle", "解说风格", multiline: true);
                AddSettingsButton(settingsBody, "恢复默认风格", () =>
                {
                    settingsDraft["commentaryStyle"] = PluginConfiguration.DefaultStyle;
                    configMessage = "已恢复默认文字，保存后生效。";
                    RenderSettings();
                });
            }
        }
        if (settingsTab != SettingsTab.Usage || !string.IsNullOrEmpty(configMessage))
            RenderSettingsFooter();
        SizeSettingsChrome();
    }

    private void SizeSettingsChrome()
    {
        var inset = narrowPanel ? 16 : 32;
        var heading = settingsTitle.parent;
        heading.style.paddingLeft = heading.style.paddingRight = inset;
        settingsTitle.style.fontSize = narrowPanel ? 24 : 28;
        settingsTabs.style.paddingLeft = settingsTabs.style.paddingRight = inset;
        for (var i = 0; i < settingsTabs.childCount; i++)
            settingsTabs.ElementAt(i).style.marginRight = narrowPanel ? 10 : 24;
        settingsBody.style.paddingLeft = settingsBody.style.paddingRight = inset;
        settingsBody.style.paddingTop = settingsBody.style.paddingBottom = narrowPanel ? 14 : 24;
        if (settingsFooter != null) settingsFooter.style.paddingLeft = settingsFooter.style.paddingRight = inset;
    }

    private void RenderSettingsFooter()
    {
        var footer = settingsFooter = SettingsBar(settingsPanel);
        footer.style.alignItems = Align.Center;
        footer.style.borderTopWidth = 1;
        footer.style.borderTopColor = SettingsRule;
        footer.style.paddingTop = footer.style.paddingBottom = 8;
        var settingsSaveStatus = SettingsLabel(configMessage, 36);
        settingsSaveStatus.style.whiteSpace = WhiteSpace.Normal;
        settingsSaveStatus.style.flexGrow = 1;
        settingsSaveStatus.style.minWidth = 0;
        footer.Add(settingsSaveStatus);
        if (settingsTab != SettingsTab.Usage && settingsDraft != null && !configFileError)
        {
            var save = AddSettingsButton(footer, "保存设置", SaveSettings);
            save.style.backgroundImage = StyleKeyword.None;
            save.style.backgroundColor = SettingsAccent;
            save.style.color = new Color(0.10f, 0.16f, 0.10f);
            save.style.marginRight = save.style.marginBottom = 0;
            save.style.paddingLeft = save.style.paddingRight = 16;
        }
    }

    private void RenderUsage()
    {
        var views = SettingsBar(settingsBody);
        views.style.justifyContent = Justify.FlexStart;
        AddSettingsButton(views, "时间汇总", () => { showMatchUsage = false; RenderSettings(); }, !showMatchUsage);
        AddSettingsButton(views, "场次明细", () => { showMatchUsage = true; RenderSettings(); }, showMatchUsage);
        if (showMatchUsage)
        {
            RenderMatchUsage();
            return;
        }
        usagePeriod = SettingsLabel("正在读取用量…", 32);
        settingsBody.Add(usagePeriod);
        var filters = SettingsBar(settingsBody);
        filters.style.justifyContent = Justify.FlexStart;
        foreach (var (days, label) in new[] { (7, "最近 7 天"), (30, "最近 30 天"), (0, "全部") })
            AddSettingsButton(filters, label, () => { usageDays = days; RenderSettings(); }, usageDays == days);

        void Cell(VisualElement row, Label label)
        {
            label.style.flexGrow = 1;
            label.style.flexBasis = 0;
            label.style.whiteSpace = WhiteSpace.Normal;
            row.Add(label);
        }
        var header = SettingsBar(settingsBody);
        foreach (var title in new[] { "项目", "总用量", "场均用量" }) Cell(header, SettingsLabel(title, 30));
        var names = new[] { "解说模型 · 输入词元", "解说模型 · 输出词元", "配音模型 · 估算计费字符" };
        for (int rowIndex = 0; rowIndex < names.Length; rowIndex++)
        {
            var row = SettingsBar(settingsBody);
            Cell(row, SettingsLabel(names[rowIndex], 48));
            for (int i = 0; i < 2; i++)
            {
                var label = SettingsLabel("…", 48);
                usageValues[rowIndex * 2 + i] = label;
                Cell(row, label);
            }
        }
        AddSettingsButton(settingsBody, fullUsage ? "按万、亿显示" : "显示完整数字",
            () => { fullUsage = !fullUsage; RenderSettings(); });
        usageWarning = SettingsLabel("", 44);
        usageWarning.style.whiteSpace = WhiteSpace.Normal;
        settingsBody.Add(usageWarning);
        var note = SettingsLabel("场均用量 = 总用量 ÷ 比赛场数。词元是解说模型计量文字的单位。", 48);
        note.style.whiteSpace = WhiteSpace.Normal;
        settingsBody.Add(note);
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
            retryUsage = true;
            if (usageRead.IsCompletedSuccessfully)
            {
                var totals = usageRead.Result;
                var matches = !totals.Readable ? "场数未知" : totals.Warning.Length > 0 ? $"可读记录 {totals.Matches:N0} 场" : $"共 {totals.Matches:N0} 场";
                usagePeriod.text = $"{totals.Start:yyyy-MM-dd} 至 {totals.End:yyyy-MM-dd} · {matches}";
                var rows = new[] { (totals.Input, totals.UnknownInput), (totals.Output, totals.UnknownOutput), (totals.Voice, totals.UnknownVoice) };
                for (int row = 0; row < rows.Length; row++)
                {
                    var (total, unknown) = rows[row];
                    [HideFromIl2Cpp]
                    string Format(decimal n) => fullUsage || row == 2 ? n.ToString("#,0.##") : UsageTotals.Display(n);
                    var partial = unknown == 0 ? "" : $"（另有 {unknown} 笔未知）";
                    usageValues[row * 2].text = totals.Readable ? Format(total) + partial : "未知";
                    usageValues[row * 2 + 1].text = !totals.Readable ? "未知" : totals.Matches == 0 ? "—" :
                        Format((decimal)total / totals.Matches) + (unknown == 0 ? "" : "（已知部分）");
                }
                usageWarning.text = totals.Warning;
                retryUsage = !totals.Readable;
            }
            else usageWarning.text = "暂时无法读取用量，将稍后重试。";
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
        columns.style.marginTop = 12;
        columns.style.display = matchHistory?.Matches.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        settingsBody.Add(columns);
        matchList = new ScrollView();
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
        matchList.style.height = narrowPanel ? 190 : 360;
        matchList.style.width = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(Length.Percent(29));
        matchList.style.paddingRight = narrowPanel ? 0 : 12;
        matchList.style.borderRightWidth = narrowPanel ? 0 : 1;
        matchList.style.borderRightColor = SettingsRule;
        matchDetails.style.flexBasis = narrowPanel ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f);
        matchDetails.style.paddingTop = narrowPanel ? 16 : 0;
        matchDetails.style.paddingLeft = narrowPanel ? 0 : 20;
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
            button = AddSettingsButton(matchList.contentContainer, match.ListTitle, () =>
            {
                if (selectedMatchButton != null) StyleMatchButton(selectedMatchButton, false);
                selectedUsageMatch = match.Id;
                selectedMatchButton = button;
                StyleMatchButton(button, true);
                ShowMatchDetails();
            });
            button.style.whiteSpace = WhiteSpace.Normal;
            button.style.minHeight = 52;
            button.style.unityTextAlign = TextAnchor.MiddleLeft;
            StyleMatchButton(button, match.Id == selectedUsageMatch);
            if (match.Id == selectedUsageMatch)
                selectedMatchButton = button;
        }
    }

    [HideFromIl2Cpp]
    private static void StyleMatchButton(Button button, bool selected)
    {
        ClearButtonSurface(button);
        button.style.backgroundColor = selected ? new Color(0.16f, 0.23f, 0.18f) : Color.clear;
        button.SetEnabled(!selected);
    }

    private void ShowMatchDetails()
    {
        matchDetails.Clear();
        if (matchHistory.Find(selectedUsageMatch) is not { } match) return;
        MatchDetailText(matchDetails, match.Start.ToString("yyyy-MM-dd HH:mm")).style.color = SettingsMuted;
        var score = SettingsBar(matchDetails);
        score.style.justifyContent = Justify.FlexStart;
        score.style.alignItems = Align.Center;
        score.style.flexWrap = Wrap.Wrap;
        score.style.paddingTop = 8;
        score.style.paddingBottom = 14;
        score.style.borderBottomWidth = 1;
        score.style.borderBottomColor = SettingsRule;
        var home = MatchDetailText(score, match.Home ?? "未记录");
        var result = MatchDetailText(score, match.Score == "未记录" ? "终场比分未记录" : match.Score);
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
        if (!narrowPanel)
        {
            var header = SettingsBar(matchDetails);
            header.style.paddingTop = header.style.paddingBottom = 6;
            MatchTableCell(header, "本场使用的模型", 4).style.color = SettingsMuted;
            MatchTableCell(header, "请求次数", 2).style.color = SettingsMuted;
            MatchTableCell(header, "本场用量", 5).style.color = SettingsMuted;
        }
        foreach (var row in match.Models)
        {
            var line = SettingsBar(matchDetails);
            line.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
            line.style.alignItems = narrowPanel ? Align.Stretch : Align.Center;
            line.style.paddingTop = line.style.paddingBottom = 7;
            line.style.borderTopWidth = 1;
            line.style.borderTopColor = SettingsRule;
            var voice = row.Kind == "voice";
            MatchTableCell(line, (voice ? "配音模型" : "解说模型") + "\n" + (row.Model ?? "未记录"), 4);
            MatchTableCell(line, (narrowPanel ? "请求 " : "") + $"{row.Requests:N0} 次", 2);
            var amount = voice ? "估算计费字符  " + row.Amount(row.Voice, row.MissingVoice) :
                "输入词元  " + row.Amount(row.Input, row.MissingInput) + "\n输出词元  " + row.Amount(row.Output, row.MissingOutput);
            MatchTableCell(line, amount, 5);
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
    private Label MatchTableCell(VisualElement parent, string value, int weight)
    {
        var label = MatchDetailText(parent, value);
        if (!narrowPanel)
        {
            label.style.flexBasis = 0;
            label.style.flexGrow = weight;
            label.style.paddingRight = 6;
        }
        return label;
    }

    private void RenderServices()
    {
        if (configuration.SelectedTextModel is not { Model.Length: > 0, Endpoint.Length: > 0 } ||
            configuration.SelectedVoice is not { Voice.Length: > 0, ApiKey.Length: > 0 })
            settingsBody.Add(SettingsLabel("填写解说模型和配音模型的资料，保存后即可使用解说。", 30));
        var serviceColumns = new VisualElement();
        serviceColumns.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
        settingsBody.Add(serviceColumns);
        var writingSection = SettingsColumn(serviceColumns);
        var voiceSection = SettingsColumn(serviceColumns);
        if (narrowPanel)
        {
            voiceSection.style.borderTopWidth = 1;
            voiceSection.style.borderTopColor = SettingsRule;
            voiceSection.style.paddingTop = 12;
        }
        else
        {
            writingSection.style.paddingRight = 20;
            voiceSection.style.borderLeftWidth = 1;
            voiceSection.style.borderLeftColor = SettingsRule;
            voiceSection.style.paddingLeft = 20;
        }
        var writer = RenderModelChoice(writingSection, "解说模型", "textModels", "activeTextModel", ModelChoices.Text);
        AddSettingsInput(writingSection, writer, "endpoint", "服务地址");
        var modelField = writingSection;
        var formatField = writingSection;
        if (pairedServiceFields)
        {
            var pair = SettingsBar(writingSection);
            modelField = SettingsColumn(pair);
            formatField = SettingsColumn(pair);
            modelField.style.flexBasis = formatField.style.flexBasis = 0;
            modelField.style.marginRight = 10;
            modelField.style.paddingBottom = formatField.style.paddingBottom = 0;
        }
        AddSettingsInput(modelField, writer, "model", "模型名称");
        var formats = new[] { (ModelChoice.Responses, "OpenAI（响应接口）"), (ModelChoice.ChatCompletions, "OpenAI（聊天接口）"),
            (ModelChoice.AnthropicMessages, "Anthropic（消息接口）") };
        var format = writer["apiType"].GetValue<string>().Trim();
        formatField.Add(SettingsLabel("接口类型", 22));
        var formatButton = AddSettingsButton(formatField, formats.First(item => item.Item1 == format).Item2 + " ▼",
            () => ToggleSettingsList("apiType"));
        formatButton.style.whiteSpace = WhiteSpace.Normal;
        formatButton.style.marginRight = 0;
        formatButton.style.minHeight = SingleLineInputHeight;
        if (openChoiceList == "apiType")
            foreach (var (key, title) in formats)
                AddSettingsButton(formatField, title, () =>
                {
                    writer["apiType"] = key;
                    ResetConnection(ModelChoices.Text);
                    ToggleSettingsList("apiType");
                });
        AddSettingsInput(writingSection, writer, "apiKey", "访问密钥（如需）", password: true);
        AddConnectionRow(writingSection, ModelChoices.Text, writer);
        var voice = RenderModelChoice(voiceSection, "配音模型", "voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
        voiceSection.Add(SettingsLabel("豆包语音合成模型 3.0", 24));
        AddSettingsInput(voiceSection, voice, "voice", "音色编号");
        AddSettingsInput(voiceSection, voice, "apiKey", "配音密钥", password: true);
        AddConnectionRow(voiceSection, ModelChoices.Voice, voice);
    }

    [HideFromIl2Cpp]
    private JsonObject RenderModelChoice(VisualElement parent, string title, string listKey, string activeKey, ModelChoices kind)
    {
        var rows = settingsDraft[listKey].AsArray().Select(item => item.AsObject()).ToArray();
        var selected = rows.Single(row => row["id"].GetValue<string>() == settingsDraft[activeKey].GetValue<string>());
        var heading = SettingsLabel(title, 32);
        heading.style.fontSize = 19;
        heading.style.unityFontStyleAndWeight = FontStyle.Bold;
        parent.Add(heading);
        if (rows.Length > 1)
        {
            string Name(JsonObject row)
            {
                var name = row["name"].GetValue<string>();
                return rows.Count(item => item["name"].GetValue<string>() == name) == 1 ? name : $"{name}（{row["id"]}）";
            }
            AddSettingsButton(parent, Name(selected) + " ▼", () => ToggleSettingsList(listKey));
            if (openChoiceList == listKey)
                foreach (var row in rows)
                    AddSettingsButton(parent, Name(row), () =>
                    {
                        settingsDraft[activeKey] = row["id"].GetValue<string>();
                        ResetConnection(kind);
                        ToggleSettingsList(listKey);
                    });
        }
        return selected;
    }

    private void ToggleSettingsList(string key)
    {
        openChoiceList = openChoiceList == key ? null : key;
        RenderSettings();
    }

    [HideFromIl2Cpp]
    private void AddSettingsInput(VisualElement parent, JsonObject row, string key, string label, bool password = false, bool multiline = false)
    {
        parent.Add(SettingsLabel(label, 22));
        var input = new TextField { multiline = multiline, isPasswordField = password, value = row[key].GetValue<string>() };
        if (multiline) input.maxLength = 2000;
        input.style.height = multiline ? 210 : SingleLineInputHeight;
        input.style.fontSize = 16;
        if (multiline) input.style.whiteSpace = WhiteSpace.Normal;
        input.style.marginBottom = 9;
        var editor = input.textInput;
        var text = editor.textElement;
        if (!multiline)
        {
            input.style.flexShrink = 0;
            editor.style.paddingTop = editor.style.paddingBottom = 0;
            text.style.paddingTop = text.style.paddingBottom = 0;
            text.style.minHeight = 28;
            text.style.fontSize = 16;
            text.style.unityTextAlign = TextAnchor.MiddleLeft;
        }
        var background = new Color(0.14f, 0.18f, 0.18f);
        editor.style.backgroundImage = StyleKeyword.None;
        editor.style.backgroundColor = background;
        text.style.backgroundColor = background;
        text.style.color = Color.white;
        text.cursorColor = Color.white;
        parent.Add(input);
        settingsInputs.Add((input, row, key));
    }

    private void ReadSettingsInputs()
    {
        foreach (var (input, row, key) in settingsInputs)
        {
            if (row[key].GetValue<string>() == input.value) continue;
            row[key] = input.value;
            if (key != "commentaryStyle") ResetConnection(ReferenceEquals(row.Parent, settingsDraft["voiceProfiles"]) ? ModelChoices.Voice : ModelChoices.Text);
        }
    }

    [HideFromIl2Cpp]
    private void AddConnectionRow(VisualElement parent, ModelChoices kind, JsonObject draft)
    {
        var row = SettingsBar(parent);
        row.style.justifyContent = Justify.FlexStart;
        row.style.flexWrap = Wrap.Wrap;
        var index = (int)kind;
        var test = connectionTests[index];
        connectionButtons[index] = AddSettingsButton(row, "测试连接", () =>
        {
            _ = test.TestAsync(draft);
            RefreshConnections();
        });
        connectionLabels[index] = SettingsLabel(test.Status, 32);
        row.Add(connectionLabels[index]);
        RefreshConnections();
    }

    private void RefreshConnections()
    {
        for (var index = 0; index < connectionTests.Length; index++)
        {
            if (connectionLabels[index] == null) continue;
            var test = connectionTests[index];
            SetSettingsText(connectionLabels[index], test.Status);
            if (connectionButtons[index].enabledSelf == test.Pending)
                connectionButtons[index].SetEnabled(!test.Pending);
        }
    }

    [HideFromIl2Cpp]
    private void ResetConnection(ModelChoices kind)
    {
        connectionTests[(int)kind].Reset();
        RefreshConnections();
    }

    private void SaveSettings()
    {
        try
        {
            var saveServices = settingsTab == SettingsTab.Services;
            var updated = configuration.SaveSettings(configPath, settingsDraft, saveServices);
            ApplyConfiguration(updated);
            ReadSelectedVoice();
            if (saveServices) settingsDraft = PluginConfiguration.EditServices(updated);
            configMessage = "设置已保存。";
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
    private static void ClearButtonSurface(Button button)
    {
        button.style.backgroundImage = StyleKeyword.None;
        button.style.backgroundColor = Color.clear;
        button.style.borderLeftWidth = button.style.borderRightWidth =
            button.style.borderTopWidth = button.style.borderBottomWidth = 0;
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
