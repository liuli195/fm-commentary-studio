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
    private VisualElement serviceColumns;
    private bool narrowPanel;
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
        var hostWidth = settingsHost.rootVisualElement.worldBound.width;
        var width = Math.Min(hostWidth * 0.94f, 990f);
        settingsPanel.style.left = (hostWidth - width) / 2;
        settingsPanel.style.width = width;
        if (narrowPanel == (width < 620)) return;
        narrowPanel = width < 620;
        if (serviceColumns != null || settingsTab == SettingsTab.Usage && showMatchUsage) RenderSettings();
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
        settingsPanel.style.top = Length.Percent(6);
        settingsPanel.style.height = Length.Percent(86);
        settingsPanel.style.paddingLeft = settingsPanel.style.paddingRight = 24;
        settingsPanel.style.paddingTop = settingsPanel.style.paddingBottom = 12;
        settingsPanel.style.backgroundColor = new Color(0.09f, 0.12f, 0.12f);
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
        serviceColumns = null;
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel = null;
        settingsHost = null;
        settingsDraft = null;
        panelOpen = false;
    }

    private void RenderSettings()
    {
        serviceColumns = null;
        settingsInputs.Clear();
        Array.Clear(connectionLabels, 0, connectionLabels.Length);
        Array.Clear(connectionButtons, 0, connectionButtons.Length);
        settingsPanel.Clear();
        var heading = SettingsBar(settingsPanel);
        var titleLabel = SettingsLabel("比赛解说设置", 44);
        titleLabel.style.fontSize = 25;
        heading.Add(titleLabel);
        AddSettingsButton(heading, "关闭", CloseSettingsPanel);
        var tabs = SettingsBar(settingsPanel);
        tabs.style.justifyContent = Justify.FlexStart;
        tabs.style.marginBottom = 12;
        foreach (var (tab, title) in new[] { (SettingsTab.Services, "服务设置"), (SettingsTab.Style, "解说风格"), (SettingsTab.Usage, "用量统计") })
            AddSettingsButton(tabs, title, () => { settingsTab = tab; openChoiceList = null; RenderSettings(); }, tab == settingsTab);
        var scroll = new ScrollView();
        scroll.style.flexGrow = 1;
        scroll.style.flexShrink = 1;
        settingsPanel.Add(scroll);
        settingsBody = scroll.contentContainer;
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
        var footer = SettingsBar(settingsPanel);
        var settingsSaveStatus = SettingsLabel(configMessage, 44);
        settingsSaveStatus.style.whiteSpace = WhiteSpace.Normal;
        settingsSaveStatus.style.flexGrow = 1;
        footer.Add(settingsSaveStatus);
        if (settingsTab != SettingsTab.Usage && settingsDraft != null && !configFileError)
            AddSettingsButton(footer, "保存设置", SaveSettings, true);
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
        columns.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
        settingsBody.Add(columns);
        matchList = new ScrollView();
        matchList.style.height = narrowPanel ? 190 : 360;
        if (!narrowPanel) matchList.style.width = Length.Percent(36);
        columns.Add(matchList);
        matchDetails = SettingsColumn(columns);
        visibleMatches = 0;
        selectedMatchButton = null;
        if (matchHistory != null)
        {
            AppendMatchButtons();
            ShowMatchDetails();
        }
        RequestUsage();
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
                selectedMatchButton?.SetEnabled(true);
                selectedUsageMatch = match.Id;
                selectedMatchButton = button;
                button.SetEnabled(false);
                ShowMatchDetails();
            });
            button.style.whiteSpace = WhiteSpace.Normal;
            button.style.minHeight = 52;
            if (match.Id == selectedUsageMatch)
            {
                selectedMatchButton = button;
                button.SetEnabled(false);
            }
        }
    }

    private void ShowMatchDetails()
    {
        matchDetails.Clear();
        if (matchHistory.Find(selectedUsageMatch) is not { } match) return;
        void Line(string text)
        {
            var label = SettingsLabel(text, 28);
            label.style.height = StyleKeyword.Auto;
            label.style.minHeight = 28;
            label.style.whiteSpace = WhiteSpace.Normal;
            matchDetails.Add(label);
        }
        Line(match.ListTitle);
        Line("终场比分  " + match.Score);
        foreach (var row in match.Models)
        {
            var voice = row.Kind == "voice";
            Line((voice ? "配音模型  " : "解说模型  ") + (row.Model ?? "未记录"));
            Line($"请求 {row.Requests:N0} 次");
            if (voice) Line("估算计费字符  " + row.Amount(row.Voice, row.MissingVoice));
            else
            {
                Line("输入词元  " + row.Amount(row.Input, row.MissingInput));
                Line("输出词元  " + row.Amount(row.Output, row.MissingOutput));
            }
        }
        if (match.Models.Length == 0)
            Line(matchHistory.Warning.Length == 0 ? "这场比赛没有模型调用记录。" : "模型用量未记录。");
    }

    private void RenderServices()
    {
        if (configuration.SelectedTextModel is not { Model.Length: > 0, Endpoint.Length: > 0 } ||
            configuration.SelectedVoice is not { Voice.Length: > 0, ApiKey.Length: > 0 })
            settingsBody.Add(SettingsLabel("填写解说模型和配音模型的资料，保存后即可使用解说。", 30));
        serviceColumns = new VisualElement();
        serviceColumns.style.flexDirection = narrowPanel ? FlexDirection.Column : FlexDirection.Row;
        settingsBody.Add(serviceColumns);
        var writingSection = SettingsColumn(serviceColumns);
        var voiceSection = SettingsColumn(serviceColumns);
        var writer = RenderModelChoice(writingSection, "解说模型", "textModels", "activeTextModel", ModelChoices.Text);
        AddSettingsInput(writingSection, writer, "endpoint", "服务地址");
        AddSettingsInput(writingSection, writer, "model", "模型名称");
        var formats = new[] { (ModelChoice.Responses, "OpenAI（响应接口）"), (ModelChoice.ChatCompletions, "OpenAI（聊天接口）"),
            (ModelChoice.AnthropicMessages, "Anthropic（消息接口）") };
        var format = writer["apiType"].GetValue<string>().Trim();
        writingSection.Add(SettingsLabel("接口类型", 22));
        AddSettingsButton(writingSection, formats.First(item => item.Item1 == format).Item2 + " ▼",
            () => ToggleSettingsList("apiType"));
        if (openChoiceList == "apiType")
            foreach (var (key, title) in formats)
                AddSettingsButton(writingSection, title, () =>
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
        parent.Add(SettingsLabel(title, 28));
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
        input.style.height = multiline ? 210 : 32;
        input.style.fontSize = 16;
        if (multiline) input.style.whiteSpace = WhiteSpace.Normal;
        input.style.marginBottom = 9;
        var editor = input.textInput;
        var text = editor.textElement;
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
        column.style.paddingRight = 12;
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
