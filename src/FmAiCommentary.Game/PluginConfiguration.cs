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
    internal const string ChatCompletions = "chat-completions", Responses = "responses", AnthropicMessages = "anthropic-messages";
    internal string ApiType { get; }
    internal string Id { get; }
    internal string Name { get; }
    internal string Endpoint { get; }
    internal string ApiKey { get; }
    internal string Model { get; }
    internal string ModelDisplayName { get; }
    internal string Provider { get; }
    internal string Voice { get; }
    internal string VoiceDisplayName { get; }
    internal string ReasoningEffort { get; }

    internal ModelChoice(string id, string name, JsonObject options, string reasoningEffort = null)
    {
        Id = id;
        ReasoningEffort = reasoningEffort ?? PluginConfiguration.DefaultReasoningEffort;
        ApiType = options["apiType"]?.GetValue<string>()?.Trim() ?? ChatCompletions;
        Name = name;
        Endpoint = options["endpoint"]?.GetValue<string>()?.Trim() ?? "";
        LibraryOrigin = options["libraryOrigin"]?.GetValue<string>() ?? Endpoint;
        ApiKey = options["apiKey"]?.GetValue<string>() ?? "";
        Model = options["model"]?.GetValue<string>()?.Trim() ?? "";
        ModelDisplayName = options["modelDisplayName"] is JsonValue modelName && modelName.TryGetValue<string>(out var display)
            ? display?.Trim() : null;
        Provider = options["provider"]?.GetValue<string>()?.Trim() ?? "";
        Voice = options["voice"]?.GetValue<string>()?.Trim() ?? "";
        VoiceDisplayName = options["voiceDisplayName"] is JsonValue voiceName && voiceName.TryGetValue<string>(out var alias)
            ? alias?.Trim() : null;
    }

    private string LibraryOrigin { get; }
    internal string VoiceSignature => JsonSerializer.Serialize(new[] { Provider, LibraryOrigin, Model, Voice });
}

internal sealed class PluginConfiguration
{
    internal static int DefaultVoiceLibraryCapacityMb => Read<int>(Defaults, "voiceLibraryCapacityMb");
    internal static double DefaultRoutineInterval => ReadInterval(Defaults, "routineCommentaryIntervalSeconds");
    internal static double DefaultStateOfPlayInterval => ReadInterval(Defaults, "stateOfPlayIntervalSeconds");
    internal static double DefaultTacticalAnalysisInterval => ReadInterval(Defaults, "tacticalAnalysisIntervalSeconds");
    internal static double DefaultHighlightFollowUpWindow => ReadInterval(Defaults, "highlightFollowUpWindowSeconds");
    internal static int DefaultTacticalAnalysisMaxCharacters => Read<int>(Defaults, "tacticalAnalysisMaxBillableCharacters");
    internal static int DefaultCrossMatchWindow => Read<int>(Defaults, "crossMatchWindow");
    internal static int DefaultMatchBackgroundMaxCharacters => Read<int>(Defaults, "matchBackgroundMaxCharacters");
    internal static string DefaultReasoningEffort => Read<string>(Defaults, "reasoningEffort");
    internal string ReasoningEffort { get; }
    internal string UpgradeNotice { get; private set; }
    internal double RoutineCommentaryIntervalSeconds { get; }
    internal double StateOfPlayIntervalSeconds { get; }
    internal double TacticalAnalysisIntervalSeconds { get; }
    internal double HighlightFollowUpWindowSeconds { get; }
    internal int TacticalAnalysisMaxCharacters { get; }
    internal int MatchBackgroundMaxCharacters { get; }
    private static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal bool Enabled { get; }
    internal const string SmartKey = "smartCommentaryEnabled";
    internal bool SmartCommentaryEnabled { get; }
    internal bool SmartCommentaryActive => Enabled && SmartCommentaryEnabled;
    internal bool CaptureLiveSpeech { get; }
    internal int MatchStreamingBudgetCharacters { get; }
    internal string LibraryStyle { get; }
    internal string StarterLibraryKey { get; }
    internal VoiceRebuildPlan VoiceRebuild { get; }
    internal VoiceRebuildPlan ApplicableVoiceRebuild { get; }
    internal bool RequiresVoiceApproval => SelectedVoice != null && approvedVoice != VoiceApproval(SelectedVoice);
    private readonly string approvedVoice;
    private static string VoiceApproval(ModelChoice voice) => BaseVoiceCache.VoiceKey(voice.VoiceSignature);

    private bool RebuildMatchesSettings(VoiceRebuildPlan plan) =>
        plan.Matches(SelectedTextModel, SelectedVoice) &&
        plan.Style == VoiceLibraryReuse.EffectiveStyle(plan.SwitchesVoice ? LibraryStyle : CommentaryStyle);
    private readonly JsonObject document;
    private string savedContents;
    private static readonly JsonObject Defaults = LoadTemplate();
    internal static string DefaultStyle => Read<string>(Defaults, "commentaryStyle");

    private static JsonObject LoadTemplate()
    {
        using var resource = typeof(PluginConfiguration).Assembly.GetManifestResourceStream("FmAiCommentary.DefaultSettings");
        return JsonNode.Parse(resource).AsObject();
    }
    internal string CommentaryStyle { get; }
    internal int VoiceLibraryCapacityMb { get; }
    internal int SentencePlaysPerMatch { get; }
    internal int CrossMatchWindow { get; }
    internal double CrossMatchRepeatRatio { get; }
    internal int CrossMatchRotationGap { get; }
    private const string ExperimentalBackgroundKey = "experimentalMatchBackgroundEnabled";
    internal bool ExperimentalMatchBackgroundEnabled { get; }
    internal BackgroundSearchSettings BackgroundSearch { get; }
    internal string VoiceTranscriptEndpoint { get; }
    internal IReadOnlyList<ModelChoice> TextModels { get; }
    internal IReadOnlyList<ModelChoice> VoiceProfiles { get; }
    internal string ActiveTextModel { get; }
    internal string ActiveVoiceProfile { get; }
    internal ModelChoice SelectedVoice => VoiceProfiles.FirstOrDefault(profile => profile.Id == ActiveVoiceProfile);
    internal ModelChoice SelectedTextModel => TextModels.FirstOrDefault(profile => profile.Id == ActiveTextModel);
    internal const string PersonalVoicesKey = "personalVoices";

    private PluginConfiguration(JsonObject root)
    {
        document = root;
        RequireFields(root, Defaults, "");
        ExperimentalMatchBackgroundEnabled = Read<bool>(root, ExperimentalBackgroundKey);
        CheckRows(root, "textModels");
        CheckRows(root, "voiceProfiles");
        Enabled = Read<bool>(root, "enabled");
        SmartCommentaryEnabled = Read<bool>(root, SmartKey);
        ReasoningEffort = Read<string>(root, "reasoningEffort");
        if (ReasoningEffort is not ("OFF" or "LOW"))
            throw new InvalidDataException("reasoningEffort 必须为 OFF（关闭）或 LOW（低）。");
        RoutineCommentaryIntervalSeconds = ReadInterval(root, "routineCommentaryIntervalSeconds");
        StateOfPlayIntervalSeconds = ReadInterval(root, "stateOfPlayIntervalSeconds");
        TacticalAnalysisIntervalSeconds = ReadInterval(root, "tacticalAnalysisIntervalSeconds");
        HighlightFollowUpWindowSeconds = ReadInterval(root, "highlightFollowUpWindowSeconds");
        TacticalAnalysisMaxCharacters = Read<int>(root, "tacticalAnalysisMaxBillableCharacters");
        MatchBackgroundMaxCharacters = Read<int>(root, "matchBackgroundMaxCharacters");
        if (MatchBackgroundMaxCharacters < 0) throw new InvalidDataException("matchBackgroundMaxCharacters（背景字数）不能小于零。");
        MatchStreamingBudgetCharacters = Read<int>(root, "matchStreamingBudgetCharacters");
        if (TacticalAnalysisMaxCharacters < 0)
            throw new InvalidDataException("tacticalAnalysisMaxBillableCharacters（单句计费字符上限）不能小于零。");
        if (MatchStreamingBudgetCharacters < 0)
            throw new InvalidDataException("matchStreamingBudgetCharacters（单场计费字符上限）不能小于零。");
        CaptureLiveSpeech = Read<bool>(root, "captureLiveSpeech");
        CommentaryStyle = Read<string>(root, "commentaryStyle").Trim();
        if (CommentaryStyle.Length == 0)
            throw new InvalidDataException("请填写 commentaryStyle（解说风格）。");
        LibraryStyle = Read<string>(root, "libraryStyle");
        StarterLibraryKey = Read<string>(root, "starterLibraryKey");
        if (root["voiceRebuild"] != null)
        {
            try { VoiceRebuild = root["voiceRebuild"].Deserialize<VoiceRebuildPlan>(); }
            catch (JsonException error) { throw new InvalidDataException("voiceRebuild 的录音重录记录格式无效。", error); }
            if (VoiceRebuild?.Key is not { Length: 64 } rebuildKey || !rebuildKey.All(Uri.IsHexDigit) ||
                string.IsNullOrWhiteSpace(VoiceRebuild.Style) || string.IsNullOrWhiteSpace(VoiceRebuild.Writer) ||
                string.IsNullOrWhiteSpace(VoiceRebuild.Voice) || !ValidRebuildLines(VoiceRebuild.Additional) ||
                VoiceRebuild.Repair != null && !ValidRebuildLines(VoiceRebuild.Repair))
                throw new InvalidDataException("voiceRebuild 的录音重录记录无效。");
        }
        if (StarterLibraryKey.Length > 0 && (StarterLibraryKey.Length != 64 ||
            !StarterLibraryKey.All(Uri.IsHexDigit)))
            throw new InvalidDataException("starterLibraryKey 不是有效的录音库编号。");
        if (CommentaryStyle.Length > 2000)
            throw new InvalidDataException("commentaryStyle（解说风格）最多 2000 个字符。");
        VoiceLibraryCapacityMb = Read<int>(root, "voiceLibraryCapacityMb");
        SentencePlaysPerMatch = Read<int>(root, "sentencePlaysPerMatch");
        CrossMatchWindow = Read<int>(root, "crossMatchWindow");
        CrossMatchRepeatRatio = Read<double>(root, "crossMatchRepeatRatio");
        CrossMatchRotationGap = Read<int>(root, "crossMatchRotationGap");
        VoiceTranscriptEndpoint = Read<string>(root, "voiceTranscriptEndpoint").Trim();
        if (VoiceLibraryCapacityMb <= 0)
            throw new InvalidDataException("voiceLibraryCapacityMb（通用语音库容量）必须大于零。");
        if (SentencePlaysPerMatch < 1)
            throw new InvalidDataException("sentencePlaysPerMatch（同一句每场最多播放次数）必须至少为一。");
        if (CrossMatchWindow < 2)
            throw new InvalidDataException("crossMatchWindow（跨场观察）至少两场。");
        if (!double.IsFinite(CrossMatchRepeatRatio) || CrossMatchRepeatRatio <= 0 || CrossMatchRepeatRatio > 1)
            throw new InvalidDataException("crossMatchRepeatRatio（重复比例）须大于零且不超过 1。");
        if (CrossMatchRotationGap < 1)
            throw new InvalidDataException("crossMatchRotationGap（换新间隔）至少一场。");
        TextModels = ReadChoices(root, "textModels", ReasoningEffort);
        VoiceProfiles = ReadChoices(root, "voiceProfiles");
        ActiveTextModel = Read<string>(root, "activeTextModel");
        ActiveVoiceProfile = Read<string>(root, "activeVoiceProfile");
        if (ActiveTextModel != "" && SelectedTextModel == null)
            throw new InvalidDataException("activeTextModel（当前解说模型）的编号不在清单中。");
        if (ActiveVoiceProfile != "" && SelectedVoice == null)
            throw new InvalidDataException("activeVoiceProfile（当前配音配置）的编号不在清单中。");
        if (VoiceTranscriptEndpoint != "" && !VoiceTranscriptClient.IsLocalEndpoint(VoiceTranscriptEndpoint))
            throw new InvalidDataException("voiceTranscriptEndpoint 必须指向本机。");
        if (root[PersonalVoicesKey] is not JsonObject personalVoices)
            throw new InvalidDataException("我的音色设置无效。");
        foreach (var (id, value) in personalVoices)
        {
            if (!IsVoiceId(id) || value is not JsonObject record)
                throw new InvalidDataException("personalVoices 有不合法的音色编号或条目。");
            var prefix = $"personalVoices.{id}.";
            if (string.IsNullOrWhiteSpace(Read<string>(record, "name", prefix)))
                throw new InvalidDataException($"{prefix}name 不能为空。");
            Read<bool>(record, "favorite", prefix);
        }
        if (SelectedTextModel is { } writer && ServiceError(writer, ModelChoices.Text) is { } writerError)
            throw new InvalidDataException($"activeTextModel（{writer.Name}）：{writerError}");
        if (SelectedVoice is { } selectedVoice && ServiceError(selectedVoice, ModelChoices.Voice) is { } voiceError)
            throw new InvalidDataException($"activeVoiceProfile（{selectedVoice.Name}）：{voiceError}");
        if (root["voicePreparationApproval"] != null)
        {
            approvedVoice = Read<string>(root, "voicePreparationApproval");
            if (approvedVoice.Length != 0 && (approvedVoice.Length != 64 || !approvedVoice.All(Uri.IsHexDigit)))
                throw new InvalidDataException("voicePreparationApproval 的确认记录无效。");
        }
        if (VoiceRebuild is { PausedForSettings: false } plan && RebuildMatchesSettings(plan))
            ApplicableVoiceRebuild = plan;
        if (SmartCommentaryActive && SelectedTextModel is { Endpoint.Length: > 0, Model.Length: > 0 } selected)
            BackgroundSearch = new(selected.Model, selected.ApiKey, selected.Endpoint, selected.ApiType, ReasoningEffort);
    }

    internal static JsonObject EditServices(PluginConfiguration config, JsonObject pendingCommentary = null)
    {
        var draft = config.Edit();
        if (pendingCommentary != null)
        {
            draft["commentaryStyle"] = (string)pendingCommentary["commentaryStyle"];
            draft[SmartKey] = (bool)pendingCommentary[SmartKey];
        }
        foreach (var listKey in new[] { "textModels", "voiceProfiles" })
        {
            var rows = draft[listKey].AsArray();
            if (rows.Count == 0) rows.Add(Copy(Defaults[listKey][0]));
        }
        return draft;
    }

    internal JsonObject Edit() => Copy(document).AsObject();
    private static JsonNode Copy(JsonNode value) => value == null ? null : JsonNode.Parse(value.ToJsonString());

    internal static bool IsVoiceId(string value) => System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9_-]+\z");

    internal static bool ServiceProfilesChanged(JsonObject draft, JsonObject saved) =>
        new[] { "textModels", "activeTextModel", "voiceProfiles", "activeVoiceProfile" }
            .Any(key => draft[key].ToJsonString() != saved[key].ToJsonString());

    internal static string AddPersonalVoice(JsonObject draft, string pastedId, bool official = false)
    {
        var id = pastedId.Trim();
        if (!IsVoiceId(id)) return "请粘贴有效的音色编号。";
        var names = draft[PersonalVoicesKey].AsObject();
        if (official || (bool?)names[id]?["favorite"] == true) return "这个音色已在列表里。";
        var knownName = (string)names[id]?["name"];
        if (knownName == id) knownName = null;
        names.Remove(id);
        names[id] = new JsonObject { ["name"] = knownName ?? id, ["favorite"] = true };
        return "";
    }

    internal static void RemovePersonalVoice(JsonObject draft, JsonObject saved, string id)
    {
        var names = draft[PersonalVoicesKey].AsObject();
        var previous = saved[PersonalVoicesKey][id];
        if ((bool?)previous?["favorite"] == true)
            names[id]["favorite"] = false;
        else if ((bool?)previous?["favorite"] == false)
            names[id] = Copy(previous);
        else
            names.Remove(id);
    }

    private static void RememberVoiceProfileNames(JsonObject root)
    {
        var names = root[PersonalVoicesKey].AsObject();
        foreach (var row in root["voiceProfiles"].AsArray().Select(node => node.AsObject()))
        {
            var profile = new ModelChoice((string)row["id"], (string)row["name"], row);
            if (profile.Voice.Length == 0 || string.IsNullOrEmpty(profile.VoiceDisplayName) || profile.VoiceDisplayName == profile.Voice)
                continue;
            var id = profile.Voice;
            if (names[id] == null)
                names[id] = new JsonObject { ["name"] = profile.VoiceDisplayName, ["favorite"] = false };
            else if ((string)names[id]["name"] == id)
                names[id]["name"] = profile.VoiceDisplayName;
        }
    }

    private static double ReadInterval(JsonObject root, string key)
    {
        var interval = Read<double>(root, key);
        if (!double.IsFinite(interval) || interval < 0)
            throw new InvalidDataException($"{key} 须为大于或等于零的秒数。");
        return interval;
    }

    private static T Read<T>(JsonObject root, string key, string prefix = "")
    {
        if (root[key] is JsonValue value && value.TryGetValue<T>(out var result))
            return result;
        throw new InvalidDataException($"{prefix}{key} 的值无效。");
    }

    private static bool ValidRebuildLines(RebuildRecording[] lines) => lines is { Length: <= 10000 } &&
        lines.All(line => line != null && !string.IsNullOrWhiteSpace(line.Line.Text) && Enum.IsDefined(typeof(CommentaryScene), line.Line.Scene));

    private static void RequireFields(JsonObject root, JsonObject sample, string prefix)
    {
        foreach (var field in sample)
            if (!root.ContainsKey(field.Key))
                throw new InvalidDataException($"配置缺少 {prefix}{field.Key}。");
    }

    private static void CheckRows(JsonObject root, string section)
    {
        if (root[section] is not JsonArray list) throw new InvalidDataException($"{section} 必须是列表。");
        for (var index = 0; index < list.Count; index++)
        {
            var prefix = $"{section}[{index}].";
            if (list[index] is not JsonObject row) throw new InvalidDataException($"{section}[{index}] 必须是一组设置。");
            var sample = Defaults[section][0].AsObject();
            RequireFields(row, sample, prefix);
            foreach (var field in sample)
                if ((field.Value != null || row[field.Key] != null) &&
                    (row[field.Key] is not JsonValue value || !value.TryGetValue<string>(out _)))
                    throw new InvalidDataException($"{prefix}{field.Key} 必须是文字。");
            if (string.IsNullOrWhiteSpace((string)row["name"]))
                throw new InvalidDataException($"{prefix}name 不能为空。");
            if (((string)row["apiKey"]).Any(char.IsControl))
                throw new InvalidDataException($"{prefix}apiKey 不能包含换行或控制字符。");
            if (section == "textModels")
            {
                if (((string)row["apiType"]).Trim() is not (ModelChoice.ChatCompletions or ModelChoice.Responses or ModelChoice.AnthropicMessages))
                    throw new InvalidDataException($"{prefix}apiType 的接口类型无效。");
                var endpoint = ((string)row["endpoint"]).Trim();
                if (endpoint != "" && (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https") || uri.Host.Length == 0))
                    throw new InvalidDataException($"{prefix}endpoint 不是有效的服务地址。");
            }
            else
            {
                if (((string)row["provider"]).Trim() != DoubaoSpeechClient.Provider)
                    throw new InvalidDataException($"{prefix}provider 必须是已支持的豆包配音服务。");
                if (((string)row["model"]).Trim() != DoubaoSpeechClient.Model)
                    throw new InvalidDataException($"{prefix}model 必须是已支持的配音模型。");
                var voice = ((string)row["voice"]).Trim();
                if (voice.Length != 0 && !IsVoiceId(voice))
                    throw new InvalidDataException($"{prefix}voice 的音色编号无效。");
            }
        }
    }

    private static string ServiceError(ModelChoice choice, ModelChoices kind)
    {
        if (kind == ModelChoices.Voice)
        {
            if (choice.Voice.Length == 0) return "请填写 voice（音色编号）。";
            return string.IsNullOrWhiteSpace(choice.ApiKey) ? "请填写 apiKey（配音密钥）。" : null;
        }
        if (choice.Endpoint.Length == 0) return "请填写 endpoint（解说服务地址）。";
        if (choice.Model.Length == 0) return "请填写 model（解说模型名称）。";
        return choice.ApiType == ModelChoice.AnthropicMessages && string.IsNullOrWhiteSpace(choice.ApiKey)
            ? "消息接口必须填写 apiKey（访问密钥）。" : null;
    }

    internal static PluginConfiguration Load(string path, ReadyStarterProfile ready = null)
    {
        EnsureNoInterruptedWrite(path);
        var original = ReadContents(path);
        EnsureNoInterruptedWrite(path);
        if (original == null) return Save(path, Copy(Defaults).AsObject(), null);
        var root = ReadFile(original);
        if (!root.ContainsKey("schemaVersion") &&
            (root.Any(field => field.Key is "voiceRebuild" or "reasoningEffort" or "matchStreamingBudgetCharacters" or
                "libraryStyle" or "starterLibraryKey" or "personalVoices") ||
             !root.Any(field => Defaults.ContainsKey(field.Key) || field.Key is "matchStreamingBudgetYuan" or "tacticalAnalysisMaxCharacters")))
            throw new InvalidDataException("无法识别缺少 schemaVersion 的配置，请检查版本号。");
        var version = root.ContainsKey("schemaVersion") ? Read<int>(root, "schemaVersion") : 1;
        var currentVersion = Read<int>(Defaults, "schemaVersion");
        var old = version == 1;
        if (version < 1 || version > currentVersion)
            throw new InvalidDataException("配置文件版本无法识别。");
        var addSmartSwitch = !root.ContainsKey(SmartKey);
        if (addSmartSwitch) root[SmartKey] = Copy(Defaults[SmartKey]);
        if (!root.ContainsKey(ExperimentalBackgroundKey))
            root[ExperimentalBackgroundKey] = Copy(Defaults[ExperimentalBackgroundKey]);
        if (version == currentVersion)
        {
            foreach (var oldKey in new[] { "matchStreamingBudgetYuan", "tacticalAnalysisMaxCharacters", "nameLibraryCapacityMb", "repeatWindowMatches", "averageRepeatsTarget" })
                if (root.ContainsKey(oldKey)) throw new InvalidDataException($"当前版配置不再使用 {oldKey}。");
            if (root["voiceProfiles"] is JsonArray voices && voices.Any(voice => voice is JsonObject row && row.ContainsKey("endpoint")))
                throw new InvalidDataException("当前版配音配置请使用 libraryOrigin（录音库归属）。");
            var current = new PluginConfiguration(root) { savedContents = original };
            if (current.approvedVoice == null && (!current.Enabled || current.SelectedVoice != null))
            {
                root["voicePreparationApproval"] = current.Enabled &&
                    (ready == null || ReadyVoiceMatches(ready, current.SelectedVoice)) ? VoiceApproval(current.SelectedVoice) : "";
                return Save(path, root, original);
            }
            if (addSmartSwitch || current.VoiceRebuild is { PausedForSettings: false } && current.ApplicableVoiceRebuild == null)
                return Save(path, root, original);
            return current;
        }
        var deriveLibraryKey = old && !root.ContainsKey("starterLibraryKey");
        var hadPersonalVoices = root.ContainsKey(PersonalVoicesKey);
        root["schemaVersion"] = currentVersion;
        if (old)
        {
            var oldStyle = root["commentaryStyle"] == null ? "" : Read<string>(root, "commentaryStyle").Trim();
            if (!root.ContainsKey("libraryStyle")) root["libraryStyle"] = oldStyle;
            if (oldStyle.Length == 0) root["commentaryStyle"] = DefaultStyle;
        }
        ConvertLegacy(root, "matchStreamingBudgetYuan", "matchStreamingBudgetCharacters",
            amount => decimal.Floor(amount / MatchStreamingBudget.YuanPerCharacter), false);
        ConvertLegacy(root, "tacticalAnalysisMaxCharacters", "tacticalAnalysisMaxBillableCharacters", amount => amount * 2, true);
        var notices = new List<string>();
        foreach (var retired in new[] { "nameLibraryCapacityMb", "repeatWindowMatches", "averageRepeatsTarget" })
            if (root.Remove(retired)) notices.Add($"已移除停用字段 {retired}。");
        foreach (var pair in Defaults)
            if (!root.ContainsKey(pair.Key)) root[pair.Key] = Copy(pair.Value);
        foreach (var name in new[] { "textModels", "voiceProfiles" })
        {
            if (root[name] is not JsonArray list) throw new InvalidDataException($"{name} 必须是列表。");
            foreach (var item in list)
            {
                if (item is not JsonObject row) throw new InvalidDataException($"{name} 的模型条目无效。");
                var id = Read<string>(row, "id");
                if (name == "voiceProfiles" && row.ContainsKey("endpoint"))
                {
                    var origin = old && row["endpoint"] == null ? "" : Read<string>(row, "endpoint").Trim();
                    if (row.ContainsKey("libraryOrigin") && Read<string>(row, "libraryOrigin") != origin)
                        throw new InvalidDataException("配音旧库归属有冲突。");
                    row["libraryOrigin"] = origin;
                    row.Remove("endpoint");
                }
                foreach (var field in Defaults[name][0].AsObject())
                {
                    if (!row.ContainsKey(field.Key) || old && row[field.Key] == null)
                        row[field.Key] = field.Key == "name" ? JsonValue.Create(id) : Copy(field.Value);
                }
                if (string.IsNullOrWhiteSpace(Read<string>(row, "name"))) row["name"] = id;
            }
        }
        if (!hadPersonalVoices)
        {
            var names = new JsonObject();
            root[PersonalVoicesKey] = names;
            RememberVoiceProfileNames(root);
            var selected = root["voiceProfiles"].AsArray().FirstOrDefault(row => (string)row["id"] == (string)root["activeVoiceProfile"]);
            var id = ((string)selected?["voice"])?.Trim();
            if (id?.StartsWith("S_", StringComparison.Ordinal) == true && IsVoiceId(id))
            {
                if (names[id] == null) names[id] = new JsonObject { ["name"] = id };
                names[id]["favorite"] = true;
            }
        }
        KeepIncompleteProfile("textModels", "activeTextModel", ModelChoices.Text);
        KeepIncompleteProfile("voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
        var config = new PluginConfiguration(root);
        if (deriveLibraryKey && config.SelectedTextModel is { } writer)
        {
            var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "starter-drafts");
            root["starterLibraryKey"] = StarterDrafts.ResolveKey(folder, writer, config.TextModels, config.LibraryStyle, ready);
            config = new PluginConfiguration(root);
        }
        if (config.VoiceRebuild is { } pending)
        {
            var upgraded = pending.UpgradeServiceIdentity(config.SelectedTextModel, config.SelectedVoice);
            if (upgraded != pending)
            {
                root["voiceRebuild"] = JsonSerializer.SerializeToNode(upgraded);
                config = new PluginConfiguration(root);
            }
        }
        if (config.approvedVoice == null && config.SelectedVoice is { } existingVoice)
        {
            root["voicePreparationApproval"] = config.Enabled && ReadyVoiceMatches(ready, existingVoice)
                ? VoiceApproval(existingVoice) : "";
        }
        else if (config.approvedVoice == null && !config.Enabled) root["voicePreparationApproval"] = "";
        var saved = Save(path, root, original);
        saved.UpgradeNotice = string.Join(" ", notices);
        return saved;

        void KeepIncompleteProfile(string section, string activeKey, ModelChoices kind)
        {
            var selected = Read<string>(root, activeKey);
            if (selected.Length == 0) return;
            var row = root[section].AsArray().OfType<JsonObject>()
                .FirstOrDefault(item => (string)item["id"] == selected);
            if (row == null || ServiceError(new ModelChoice(selected, Read<string>(row, "name"), row), kind) is not { } error)
                return;
            root[activeKey] = "";
            notices.Add($"{error} 已保留该配置，补齐后可重新选择。");
        }
    }

    private static bool ReadyVoiceMatches(ReadyStarterProfile ready, ModelChoice voice) =>
        ready != null && ready.VoiceKey == BaseVoiceCache.VoiceKey(StarterDrafts.VoiceSignature(voice.VoiceSignature, ready.DraftKey));

    private static void ConvertLegacy(JsonObject root, string oldKey, string key, Func<decimal, decimal> convert, bool integer)
    {
        if (!root.ContainsKey(oldKey)) return;
        var previous = Read<decimal>(root, oldKey);
        if (previous < 0 || previous > int.MaxValue || integer && decimal.Truncate(previous) != previous)
            throw new InvalidDataException($"{oldKey} 超出有效范围。");
        var converted = convert(previous);
        if (converted > int.MaxValue || root.ContainsKey(key) && Read<int>(root, key) != converted)
            throw new InvalidDataException($"{oldKey} 与 {key} 冲突或超出有效范围。");
        root[key] = (int)converted;
        root.Remove(oldKey);
    }

    internal PluginConfiguration SaveSettings(string path, JsonObject draft, bool saveServices, VoiceRebuildPlan rebuild = null,
        string reuseLibraryKey = null, bool approveVoicePreparation = false)
    {
        var next = Edit();
        var favoritesChanged = saveServices && draft.ContainsKey(PersonalVoicesKey) &&
            draft[PersonalVoicesKey]?.ToJsonString() != next[PersonalVoicesKey].ToJsonString();
        if (favoritesChanged) next[PersonalVoicesKey] = draft[PersonalVoicesKey] is { } favorites ? Copy(favorites) : null;
        if (!saveServices)
        {
            next["commentaryStyle"] = Read<string>(draft, "commentaryStyle");
            if (draft.ContainsKey(SmartKey)) next[SmartKey] = Read<bool>(draft, SmartKey);
        }
        if (saveServices && (!favoritesChanged || ServiceProfilesChanged(draft, EditServices(this))))
        {
            var form = EditServices(this);
            ApplyService("textModels", "activeTextModel", ModelChoices.Text);
            ApplyService("voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
            RememberVoiceProfileNames(next);

            void ApplyService(string listKey, string activeKey, ModelChoices kind)
            {
                var selected = Read<string>(draft, activeKey);
                var originalRows = form[listKey].AsArray().ToDictionary(row => Read<string>(row.AsObject(), "id"));
                var changedSelection = selected != Read<string>(form, activeKey);
                var changedRows = form[listKey].ToJsonString() != draft[listKey].ToJsonString();
                foreach (var row in draft[listKey].AsArray().Select(node => node.AsObject()))
                {
                    var id = Read<string>(row, "id");
                    if (id != selected) continue;
                    var changed = !originalRows.TryGetValue(id, out var before) || before.ToJsonString() != row.ToJsonString();
                    var choice = new ModelChoice(id, Read<string>(row, "name"), row);
                    if ((changed || changedSelection) && ServiceError(choice, kind) is { } error)
                        throw new InvalidDataException(error);
                }
                if (!changedRows && !changedSelection) return;
                next[listKey] = Copy(draft[listKey]);
                next[activeKey] = selected;
            }
        }
        if (rebuild != null)
        {
            var target = new PluginConfiguration(next);
            if (!target.RebuildMatchesSettings(rebuild))
                throw new InvalidDataException("重录任务或服务配置已改变，请重新打开设置。");
            next["voiceRebuild"] = JsonSerializer.SerializeToNode(rebuild);
        }
        if (reuseLibraryKey != null)
        {
            next["starterLibraryKey"] = reuseLibraryKey;
            if (!saveServices) next["libraryStyle"] = VoiceLibraryReuse.EffectiveStyle(Read<string>(next, "commentaryStyle"));
        }
        if (saveServices && (approveVoicePreparation || reuseLibraryKey != null))
        {
            var selected = new PluginConfiguration(next).SelectedVoice;
            if (selected != null) next["voicePreparationApproval"] = VoiceApproval(selected);
        }
        if (reuseLibraryKey != null && next["voiceRebuild"] is JsonObject pending)
            pending["PausedForSettings"] = true;
        return Save(path, next, savedContents);
    }

    internal PluginConfiguration FinishVoiceRebuild(string path, VoiceRebuildPlan completed)
    {
        if (ApplicableVoiceRebuild?.Key != completed.Key || !RebuildMatchesSettings(completed))
            throw new InvalidDataException("录音已准备好，配置已变化，暂未切换录音库。");
        var next = Edit();
        next["starterLibraryKey"] = completed.Key;
        next["libraryStyle"] = completed.Style;
        next["voiceRebuild"] = null;
        next["voicePreparationApproval"] = VoiceApproval(SelectedVoice);
        return Save(path, next, savedContents);
    }

    private static PluginConfiguration Save(string path, JsonObject root, string expected)
    {
        var updated = new PluginConfiguration(root);
        if (updated.VoiceRebuild is { PausedForSettings: false } && updated.ApplicableVoiceRebuild == null)
        {
            root["voiceRebuild"]["PausedForSettings"] = true;
            updated = new PluginConfiguration(root);
        }
        updated.savedContents = Write(path, root, expected);
        return updated;
    }

    private static string Write(string path, JsonObject root, string expected)
    {
        var staged = path + "." + Guid.NewGuid().ToString("N");
        var temporary = staged + ".tmp";
        var backupDraft = staged + ".backup";
        var previous = path + ".recovery";
        var contents = root.ToJsonString(Formatting) + Environment.NewLine;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(temporary, contents);
            if (expected == null)
            {
                File.Move(temporary, path);
                return contents;
            }

            // Keep the same exclusively opened file through comparison and writing.
            // On Windows this also bars an editor from replacing the file during the write.
            using (var current = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                using (var reader = new StreamReader(current, leaveOpen: true))
                    if (reader.ReadToEnd() != expected) throw SettingsChanged();

                current.Position = 0;
                using (var recovery = new FileStream(backupDraft, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    current.CopyTo(recovery);
                    recovery.Flush(flushToDisk: true);
                }
                EnsureNoInterruptedWrite(path);
                File.Move(backupDraft, previous);
                try
                {
                    ReplaceContents(current, temporary);
                }
                catch (IOException)
                {
                    try
                    {
                        ReplaceContents(current, previous);
                    }
                    catch (IOException error)
                    {
                        throw new InvalidDataException("配置写入失败，自动恢复未完成。" + RecoveryNotice(path), error);
                    }
                    throw;
                }
                File.Delete(previous);
            }
            return contents;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            if (File.Exists(backupDraft)) File.Delete(backupDraft);
        }
    }

    private static void ReplaceContents(FileStream target, string source)
    {
        using var input = File.OpenRead(source);
        target.Position = 0;
        input.CopyTo(target);
        target.SetLength(target.Position);
        target.Flush(flushToDisk: true);
    }

    private static InvalidDataException SettingsChanged() =>
        new("配置文件已在面板外更改，请重新打开设置后再保存。");

    internal static PluginConfiguration Select(string path, ModelChoices kind, string id)
    {
        var current = Load(path);
        var root = current.Edit();
        root[kind == ModelChoices.Text ? "activeTextModel" : "activeVoiceProfile"] = id;
        return Save(path, root, current.savedContents);
    }

    private static string ReadContents(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static string RecoveryNotice(string path) => File.Exists(path + ".recovery")
        ? $" 原配置可从 {Path.GetFileName(path)}.recovery 恢复。"
        : "";

    private static void EnsureNoInterruptedWrite(string path)
    {
        if (File.Exists(path + ".recovery"))
            throw new InvalidDataException("上次配置写入可能未完成，请确认或恢复配置后移走恢复文件。" + RecoveryNotice(path));
    }

    private static JsonObject ReadFile(string contents)
    {
        try
        {
            return JsonNode.Parse(contents) as JsonObject
                ?? throw new InvalidDataException("插件配置的最外层必须是一个对象。");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("插件配置的文件格式不完整，请检查配置文件。", error);
        }
    }

    private static IReadOnlyList<ModelChoice> ReadChoices(JsonObject root, string section, string reasoningEffort = null)
    {
        var list = root[section].AsArray();
        var choices = new List<ModelChoice>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < list.Count; index++)
        {
            var options = list[index].AsObject();
            var id = (string)options["id"];
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                throw new InvalidDataException($"{section}[{index}].id（配置编号）不能为空或重复。");
            choices.Add(new ModelChoice(id, (string)options["name"], options, reasoningEffort));
        }
        return choices;
    }
}
