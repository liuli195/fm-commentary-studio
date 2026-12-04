using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FmAiCommentary;

internal enum ModelChoices { Text, Voice }

internal sealed class ModelChoice
{
    internal const string ChatCompletions = "chat-completions", Responses = "responses";
    internal string ApiType { get; }
    internal string Id { get; }
    internal string Name { get; }
    internal string Endpoint { get; }
    internal string ApiKey { get; }
    internal string Model { get; }
    internal string Provider { get; }
    internal string Voice { get; }

    internal ModelChoice(string id, string name, JsonObject options)
    {
        Id = id;
        ApiType = options["apiType"]?.GetValue<string>()?.Trim() ?? ChatCompletions;
        Name = name;
        Endpoint = options["endpoint"]?.GetValue<string>()?.Trim() ?? "";
        ApiKey = options["apiKey"]?.GetValue<string>() ?? "";
        Model = options["model"]?.GetValue<string>()?.Trim() ?? "";
        Provider = options["provider"]?.GetValue<string>()?.Trim() ?? "";
        Voice = options["voice"]?.GetValue<string>()?.Trim() ?? "";
    }

    internal string VoiceSignature => JsonSerializer.Serialize(new[] { Provider, Endpoint, Model, Voice });
}

internal sealed class PluginConfiguration
{
    internal const int DefaultVoiceLibraryCapacityMb = 256;
    internal const double DefaultRoutineInterval = 18;
    internal const double DefaultStateOfPlayInterval = 25;
    internal const double DefaultTacticalAnalysisInterval = 25;
    internal const double DefaultHighlightFollowUpWindow = 1;
    internal const int DefaultTacticalAnalysisMaxCharacters = 50;
    internal double RoutineCommentaryIntervalSeconds { get; }
    internal double StateOfPlayIntervalSeconds { get; }
    internal double TacticalAnalysisIntervalSeconds { get; }
    internal double HighlightFollowUpWindowSeconds { get; }
    internal int TacticalAnalysisMaxCharacters { get; }
    private static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true };
    internal bool Enabled { get; }
    internal bool CaptureLiveSpeech { get; }
    internal decimal MatchStreamingBudgetYuan { get; }
    internal string CommentaryStyle { get; }
    internal int VoiceLibraryCapacityMb { get; }
    internal int SentencePlaysPerMatch { get; }
    internal int CrossMatchWindow { get; }
    internal double CrossMatchRepeatRatio { get; }
    internal int CrossMatchRotationGap { get; }
    internal BackgroundSearchSettings BackgroundSearch { get; }
    internal string VoiceTranscriptEndpoint { get; }
    internal IReadOnlyList<ModelChoice> TextModels { get; }
    internal IReadOnlyList<ModelChoice> VoiceProfiles { get; }
    internal string ActiveTextModel { get; }
    internal string ActiveVoiceProfile { get; }
    internal ModelChoice SelectedVoice => VoiceProfiles.FirstOrDefault(profile => profile.Id == ActiveVoiceProfile);
    internal ModelChoice SelectedTextModel => TextModels.FirstOrDefault(profile => profile.Id == ActiveTextModel);

    private PluginConfiguration(JsonObject root)
    {
        Enabled = root["enabled"]?.GetValue<bool>() ?? true;
        RoutineCommentaryIntervalSeconds = ReadInterval(root, "routineCommentaryIntervalSeconds", DefaultRoutineInterval);
        StateOfPlayIntervalSeconds = ReadInterval(root, "stateOfPlayIntervalSeconds", DefaultStateOfPlayInterval);
        TacticalAnalysisIntervalSeconds = ReadInterval(root, "tacticalAnalysisIntervalSeconds", DefaultTacticalAnalysisInterval);
        HighlightFollowUpWindowSeconds = ReadInterval(root, "highlightFollowUpWindowSeconds", DefaultHighlightFollowUpWindow);
        TacticalAnalysisMaxCharacters = root["tacticalAnalysisMaxCharacters"] is JsonValue tacticalLength &&
            tacticalLength.TryGetValue<int>(out var characters) && characters > 0
            ? characters : DefaultTacticalAnalysisMaxCharacters;
        CaptureLiveSpeech = root["captureLiveSpeech"]?.GetValue<bool>() ?? false;
        MatchStreamingBudgetYuan = root.ContainsKey("matchStreamingBudgetYuan")
            ? root["matchStreamingBudgetYuan"]?.GetValue<decimal>() ?? throw new InvalidDataException("单场配音预算须为数字。")
            : 0.15m;
        if (MatchStreamingBudgetYuan < 0 || MatchStreamingBudgetYuan > MatchStreamingBudget.MaxYuan)
            throw new InvalidDataException("单场配音预算超出有效范围。");
        CommentaryStyle = root["commentaryStyle"]?.GetValue<string>()?.Trim() ?? "";
        if (CommentaryStyle.Length > 2000)
            throw new InvalidDataException("解说风格最多 2000 个字符。");
        VoiceLibraryCapacityMb = root["voiceLibraryCapacityMb"]?.GetValue<int>() ?? DefaultVoiceLibraryCapacityMb;
        SentencePlaysPerMatch = root["sentencePlaysPerMatch"]?.GetValue<int>() ?? 2;
        CrossMatchWindow = root["crossMatchWindow"]?.GetValue<int>() ?? 6;
        CrossMatchRepeatRatio = root["crossMatchRepeatRatio"]?.GetValue<double>() ?? 1;
        CrossMatchRotationGap = root["crossMatchRotationGap"]?.GetValue<int>() ?? 1;
        VoiceTranscriptEndpoint = root["voiceTranscriptEndpoint"]?.GetValue<string>()?.Trim() ?? "";
        if (VoiceLibraryCapacityMb <= 0)
            throw new InvalidDataException("通用语音库容量必须大于零。");
        if (SentencePlaysPerMatch < 1)
            throw new InvalidDataException("同一句每场最多播出的次数必须至少为一。");
        if (CrossMatchWindow < 2 || !double.IsFinite(CrossMatchRepeatRatio) ||
            CrossMatchRepeatRatio <= 0 || CrossMatchRepeatRatio > 1 || CrossMatchRotationGap < 1)
            throw new InvalidDataException("跨场观察至少两场，重复比例须大于零且不超过 1，换新间隔至少一场。");
        TextModels = ReadChoices(root["textModels"]);
        VoiceProfiles = ReadChoices(root["voiceProfiles"]);
        ActiveTextModel = root["activeTextModel"]?.GetValue<string>() ?? "";
        ActiveVoiceProfile = root["activeVoiceProfile"]?.GetValue<string>() ?? "";
        if (root["backgroundSearch"] is JsonObject search && search["enabled"] is JsonValue flag &&
            flag.TryGetValue<bool>(out var enabled) && enabled && SelectedTextModel is { } selected)
            BackgroundSearch = new(selected.Model, selected.ApiKey, selected.Endpoint, selected.ApiType);
    }

    internal static PluginConfiguration Load(string path) => new(ReadFile(path));

    private static double ReadInterval(JsonObject root, string key, double fallback)
    {
        if (!root.TryGetPropertyValue(key, out var node))
            return fallback;
        if (node is JsonValue value && value.TryGetValue<double>(out var seconds) && double.IsFinite(seconds) && seconds >= 0)
            return seconds;
        throw new InvalidDataException($"{key} 须为大于或等于零的秒数。");
    }

    internal static PluginConfiguration Select(string path, ModelChoices kind, string id)
    {
        var root = ReadFile(path);
        var config = new PluginConfiguration(root);
        var choices = kind == ModelChoices.Text ? config.TextModels : config.VoiceProfiles;
        foreach (var choice in choices)
        {
            if (choice.Id != id)
                continue;

            root[kind == ModelChoices.Text ? "activeTextModel" : "activeVoiceProfile"] = id;
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, root.ToJsonString(Formatting) + Environment.NewLine);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            return new PluginConfiguration(root);
        }
        throw new InvalidDataException("所选模型已不在配置文件中。");
    }

    private static JsonObject ReadFile(string path)
    {
        if (!File.Exists(path))
            return new JsonObject();
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new InvalidDataException("插件配置的最外层必须是一个对象。");
    }

    private static IReadOnlyList<ModelChoice> ReadChoices(JsonNode list)
    {
        if (list == null)
            return Array.Empty<ModelChoice>();
        if (list is not JsonArray array)
            throw new InvalidDataException("模型清单必须是一个列表。");

        var choices = new List<ModelChoice>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in array)
        {
            if (row is not JsonObject options)
                throw new InvalidDataException("模型条目必须是一个对象。");
            var id = options["id"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                throw new InvalidDataException("模型编号不能为空或重复。");
            var name = options["name"]?.GetValue<string>();
            choices.Add(new ModelChoice(id, string.IsNullOrWhiteSpace(name) ? id : name, options));
        }
        return choices;
    }
}
