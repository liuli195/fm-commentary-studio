using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FmAiCommentary;

public sealed partial class MatchPlaybackProbe
{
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
        if (serviceColumns != null) RenderSettings();
    }

    private bool OpenSettingsPanel()
    {
        settingsHost = Resources.FindObjectsOfTypeAll<UIDocument>()
            .Where(document => document != null && document.isActiveAndEnabled && document.rootVisualElement?.panel != null)
            .OrderByDescending(document => document.sortingOrder).FirstOrDefault();
        if (settingsHost == null) return false;
        LoadSettingsFont();
        settingsDraft = configuration == null ? null : PluginConfiguration.EditServices(configuration);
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
        if (!configFileError && settingsDraft != null)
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
            else settingsBody.Add(SettingsLabel("暂无用量记录", 32));
        }
        var footer = SettingsBar(settingsPanel);
        var settingsSaveStatus = SettingsLabel(configMessage, 44);
        settingsSaveStatus.style.whiteSpace = WhiteSpace.Normal;
        settingsSaveStatus.style.flexGrow = 1;
        footer.Add(settingsSaveStatus);
        if (settingsTab != SettingsTab.Usage && settingsDraft != null && !configFileError)
            AddSettingsButton(footer, "保存设置", SaveSettings, true);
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
