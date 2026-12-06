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
    internal double RoutineCommentaryIntervalSeconds { get; }
    internal double StateOfPlayIntervalSeconds { get; }
    internal double TacticalAnalysisIntervalSeconds { get; }
    internal double HighlightFollowUpWindowSeconds { get; }
    internal int TacticalAnalysisMaxCharacters { get; }
    internal int MatchBackgroundMaxCharacters { get; }
    private static readonly JsonSerializerOptions Formatting = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal bool Enabled { get; }
    internal bool CaptureLiveSpeech { get; }
    internal int MatchStreamingBudgetCharacters { get; }
    internal string LibraryStyle { get; }
    internal string StarterLibraryKey { get; }
    internal VoiceRebuildPlan VoiceRebuild { get; }
    private readonly JsonObject document;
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
        Enabled = Read<bool>(root, "enabled");
        ReasoningEffort = Read<string>(root, "reasoningEffort");
        if (ReasoningEffort != DefaultReasoningEffort)
            throw new InvalidDataException($"reasoningEffort 必须为 {DefaultReasoningEffort}。");
        RoutineCommentaryIntervalSeconds = ReadInterval(root, "routineCommentaryIntervalSeconds");
        StateOfPlayIntervalSeconds = ReadInterval(root, "stateOfPlayIntervalSeconds");
        TacticalAnalysisIntervalSeconds = ReadInterval(root, "tacticalAnalysisIntervalSeconds");
        HighlightFollowUpWindowSeconds = ReadInterval(root, "highlightFollowUpWindowSeconds");
        TacticalAnalysisMaxCharacters = Read<int>(root, "tacticalAnalysisMaxBillableCharacters");
        MatchBackgroundMaxCharacters = Read<int>(root, "matchBackgroundMaxCharacters");
        if (MatchBackgroundMaxCharacters < 0) throw new InvalidDataException("背景字数不能小于零。");
        MatchStreamingBudgetCharacters = Read<int>(root, "matchStreamingBudgetCharacters");
        if (TacticalAnalysisMaxCharacters < 0 || MatchStreamingBudgetCharacters < 0)
            throw new InvalidDataException("单句和单场计费字符上限不能小于零。");
        CaptureLiveSpeech = Read<bool>(root, "captureLiveSpeech");
        CommentaryStyle = Read<string>(root, "commentaryStyle").Trim();
        if (CommentaryStyle.Length == 0)
            throw new InvalidDataException("请填写解说风格。");
        LibraryStyle = Read<string>(root, "libraryStyle");
        StarterLibraryKey = Read<string>(root, "starterLibraryKey");
        if (root["voiceRebuild"] is JsonObject pending)
        {
            VoiceRebuild = pending.Deserialize<VoiceRebuildPlan>();
            if (VoiceRebuild?.Key is not { Length: 64 } rebuildKey || !rebuildKey.All(Uri.IsHexDigit) ||
                VoiceRebuild.Additional == null || VoiceRebuild.Additional.Length > 10000 || string.IsNullOrWhiteSpace(VoiceRebuild.Style))
                throw new InvalidDataException("录音重录记录无效。");
        }
        if (StarterLibraryKey.Length > 0 && (StarterLibraryKey.Length != 64 ||
            !StarterLibraryKey.All(Uri.IsHexDigit)))
            throw new InvalidDataException("starterLibraryKey 不是有效的录音库编号。");
        if (CommentaryStyle.Length > 2000)
            throw new InvalidDataException("解说风格最多 2000 个字符。");
        VoiceLibraryCapacityMb = Read<int>(root, "voiceLibraryCapacityMb");
        SentencePlaysPerMatch = Read<int>(root, "sentencePlaysPerMatch");
        CrossMatchWindow = Read<int>(root, "crossMatchWindow");
        CrossMatchRepeatRatio = Read<double>(root, "crossMatchRepeatRatio");
        CrossMatchRotationGap = Read<int>(root, "crossMatchRotationGap");
        VoiceTranscriptEndpoint = Read<string>(root, "voiceTranscriptEndpoint").Trim();
        if (VoiceLibraryCapacityMb <= 0)
            throw new InvalidDataException("通用语音库容量必须大于零。");
        if (SentencePlaysPerMatch < 1)
            throw new InvalidDataException("同一句每场最多播出的次数必须至少为一。");
        if (CrossMatchWindow < 2 || !double.IsFinite(CrossMatchRepeatRatio) ||
            CrossMatchRepeatRatio <= 0 || CrossMatchRepeatRatio > 1 || CrossMatchRotationGap < 1)
            throw new InvalidDataException("跨场观察至少两场，重复比例须大于零且不超过 1，换新间隔至少一场。");
        TextModels = ReadChoices(root["textModels"], ReasoningEffort);
        VoiceProfiles = ReadChoices(root["voiceProfiles"]);
        ActiveTextModel = Read<string>(root, "activeTextModel");
        ActiveVoiceProfile = Read<string>(root, "activeVoiceProfile");
        if (ActiveTextModel != "" && SelectedTextModel == null || ActiveVoiceProfile != "" && SelectedVoice == null)
            throw new InvalidDataException("当前选择的模型编号不在清单中。");
        if (VoiceTranscriptEndpoint != "" && !VoiceTranscriptClient.IsLocalEndpoint(VoiceTranscriptEndpoint))
            throw new InvalidDataException("voiceTranscriptEndpoint 必须指向本机。");
        foreach (var row in TextModels.Concat(VoiceProfiles))
            if (row.ApiKey.Any(char.IsControl))
                throw new InvalidDataException("模型密钥不能包含换行或控制字符。");
        foreach (var voice in VoiceProfiles)
            if (voice.Provider != DoubaoSpeechClient.Provider || voice.Model != DoubaoSpeechClient.Model ||
                voice.Voice != "" && !IsVoiceId(voice.Voice))
                throw new InvalidDataException("请检查豆包配音模型和音色编号。");
        if (root[PersonalVoicesKey] is not JsonObject personalVoices)
            throw new InvalidDataException("我的音色设置无效。");
        foreach (var (id, value) in personalVoices)
        {
            if (!IsVoiceId(id) || value is not JsonObject record || string.IsNullOrWhiteSpace(Read<string>(record, "name")))
                throw new InvalidDataException("我的音色设置无效。");
            Read<bool>(record, "favorite");
        }
        foreach (var model in TextModels)
        {
            if (model.ApiType is not (ModelChoice.ChatCompletions or ModelChoice.Responses or ModelChoice.AnthropicMessages))
                throw new InvalidDataException("解说模型的接口类型无效。");
            if (model.Endpoint != "" && (!Uri.TryCreate(model.Endpoint, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || uri.Host.Length == 0))
                throw new InvalidDataException("请填写有效的解说模型服务地址。");
        }
        if (VoiceRebuild is { } pendingPlan)
        {
            VoiceRebuild = pendingPlan.UpgradeServiceIdentity(SelectedTextModel, SelectedVoice);
            if (VoiceRebuild != pendingPlan) root["voiceRebuild"] = JsonSerializer.SerializeToNode(VoiceRebuild);
        }
        if (root["backgroundSearch"] is not JsonObject search) throw new InvalidDataException("backgroundSearch 必须是一组设置。");
        if (Read<bool>(search, "enabled") && SelectedTextModel is { Endpoint.Length: > 0, Model.Length: > 0 } selected)
            BackgroundSearch = new(selected.Model, selected.ApiKey, selected.Endpoint, selected.ApiType, ReasoningEffort);
    }

    internal static JsonObject EditServices(PluginConfiguration config)
    {
        var draft = config.Edit();
        foreach (var (listKey, activeKey) in new[] { ("textModels", "activeTextModel"), ("voiceProfiles", "activeVoiceProfile") })
        {
            var rows = draft[listKey].AsArray();
            if (rows.Count == 0) rows.Add(Copy(Defaults[listKey][0]));
            if (Read<string>(draft, activeKey).Length == 0)
                draft[activeKey] = Read<string>(rows[0].AsObject(), "id");
        }
        return draft;
    }

    internal JsonObject Edit() => Copy(document).AsObject();
    private static JsonNode Copy(JsonNode value) => JsonNode.Parse(value.ToJsonString());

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

    private static T Read<T>(JsonObject root, string key)
    {
        if (root[key] is JsonValue value && value.TryGetValue<T>(out var result))
            return result;
        throw new InvalidDataException($"{key} 的值无效。");
    }

    internal static PluginConfiguration Load(string path, ReadyStarterProfile ready = null)
    {
        var exists = File.Exists(path);
        var root = ReadFile(path);
        var original = root.ToJsonString();
        var version = root.ContainsKey("schemaVersion") ? Read<int>(root, "schemaVersion") : 1;
        var currentVersion = Read<int>(Defaults, "schemaVersion");
        var old = version == 1;
        if (version < 1 || version > currentVersion)
            throw new InvalidDataException("配置文件版本无法识别。");
        if (version == currentVersion)
            Read<string>(root, "reasoningEffort");
        if (version < currentVersion && root.ContainsKey("reasoningEffort") && Read<string>(root, "reasoningEffort") == "LOW")
            root["reasoningEffort"] = Copy(Defaults["reasoningEffort"]);
        root["schemaVersion"] = currentVersion;
        if (old)
        {
            var oldStyle = root["commentaryStyle"] == null ? "" : Read<string>(root, "commentaryStyle").Trim();
            root["libraryStyle"] = oldStyle;
            if (oldStyle.Length == 0) root["commentaryStyle"] = DefaultStyle;
        }
        ConvertLegacy(root, "matchStreamingBudgetYuan", "matchStreamingBudgetCharacters",
            amount => decimal.Floor(amount / MatchStreamingBudget.YuanPerCharacter), false);
        ConvertLegacy(root, "tacticalAnalysisMaxCharacters", "tacticalAnalysisMaxBillableCharacters", amount => amount * 2, true);
        foreach (var pair in Defaults)
            if (!root.ContainsKey(pair.Key)) root[pair.Key] = Copy(pair.Value);
        if (root["backgroundSearch"] is not JsonObject search)
            throw new InvalidDataException("backgroundSearch 必须是一组设置。");
        if (!search.ContainsKey("enabled")) search["enabled"] = Copy(Defaults["backgroundSearch"]["enabled"]);
        Read<bool>(search, "enabled");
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
                    Read<string>(row, field.Key);
                }
                if (string.IsNullOrWhiteSpace(Read<string>(row, "name"))) row["name"] = id;
            }
        }
        if (!root.ContainsKey(PersonalVoicesKey))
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
        var config = new PluginConfiguration(root);
        if (old && config.SelectedTextModel is { } writer)
        {
            var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "starter-drafts");
            root["starterLibraryKey"] = StarterDrafts.ResolveKey(folder, writer, config.TextModels, config.LibraryStyle, ready);
            config = new PluginConfiguration(root);
        }
        if (!exists || original != root.ToJsonString()) Write(path, root);
        return config;
    }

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
        string reuseLibraryKey = null)
    {
        var next = Edit();
        var favoritesChanged = saveServices && draft.ContainsKey(PersonalVoicesKey) &&
            draft[PersonalVoicesKey]?.ToJsonString() != next[PersonalVoicesKey].ToJsonString();
        if (favoritesChanged) next[PersonalVoicesKey] = draft[PersonalVoicesKey] is { } favorites ? Copy(favorites) : null;
        if (!saveServices) next["commentaryStyle"] = Read<string>(draft, "commentaryStyle");
        if (VoiceRebuild is { SwitchesVoice: false } && !saveServices &&
            VoiceRebuild.Style != Read<string>(next, "commentaryStyle").Trim())
            next.Remove("voiceRebuild");
        if (saveServices && (!favoritesChanged || ServiceProfilesChanged(draft, EditServices(this))))
        {
            var form = EditServices(this);
            var firstSetup = ActiveTextModel == "" && ActiveVoiceProfile == "" &&
                TextModels.All(model => model.Model == "" && model.Endpoint == "") &&
                VoiceProfiles.All(voice => voice.Voice == "" && voice.ApiKey == "");
            ApplyService("textModels", "activeTextModel", ModelChoices.Text);
            ApplyService("voiceProfiles", "activeVoiceProfile", ModelChoices.Voice);
            RememberVoiceProfileNames(next);
            if (VoiceRebuild != null)
            {
                var services = new PluginConfiguration(next);
                if (!VoiceRebuild.Matches(services.SelectedTextModel, services.SelectedVoice))
                    next.Remove("voiceRebuild");
            }

            void ApplyService(string listKey, string activeKey, ModelChoices kind)
            {
                var selected = Read<string>(draft, activeKey);
                var originalRows = form[listKey].AsArray().ToDictionary(row => Read<string>(row.AsObject(), "id"));
                var changedSelection = selected != Read<string>(form, activeKey);
                var changedRows = form[listKey].ToJsonString() != draft[listKey].ToJsonString();
                foreach (var row in draft[listKey].AsArray().Select(node => node.AsObject()))
                {
                    var id = Read<string>(row, "id");
                    var changed = !originalRows.TryGetValue(id, out var before) || before.ToJsonString() != row.ToJsonString();
                    var required = kind == ModelChoices.Text ? ("endpoint", "model") : ("voice", "apiKey");
                    var complete = !string.IsNullOrWhiteSpace(Read<string>(row, required.Item1)) &&
                        !string.IsNullOrWhiteSpace(Read<string>(row, required.Item2));
                    var missingWriterKey = kind == ModelChoices.Text && Read<string>(row, "apiType").Trim() == ModelChoice.AnthropicMessages &&
                        string.IsNullOrWhiteSpace(Read<string>(row, "apiKey"));
                    complete &= !missingWriterKey;
                    if (id == selected && complete && Read<string>(document, activeKey) == "") changedSelection = true;
                    if (!complete && (changed || id == selected && (changedSelection || firstSetup)))
                        throw new InvalidDataException(missingWriterKey ? "请填写解说模型的访问密钥。" :
                            kind == ModelChoices.Text ? "请填写解说模型的服务地址和模型名称。" :
                            "请填写配音模型的音色编号和配音密钥。");
                }
                if (!firstSetup && !changedRows && !changedSelection) return;
                next[listKey] = Copy(draft[listKey]);
                next[activeKey] = selected;
            }
        }
        if (rebuild != null)
        {
            var target = new PluginConfiguration(next);
            var requestedStyle = saveServices ? LibraryStyle : target.CommentaryStyle;
            if (rebuild.Style != VoiceLibraryReuse.EffectiveStyle(requestedStyle) ||
                !rebuild.Matches(target.SelectedTextModel, target.SelectedVoice))
                throw new InvalidDataException("重录任务或服务配置已改变，请重新打开设置。");
            next["voiceRebuild"] = JsonSerializer.SerializeToNode(rebuild);
        }
        if (reuseLibraryKey != null)
        {
            next["starterLibraryKey"] = reuseLibraryKey;
            if (!saveServices) next["libraryStyle"] = VoiceLibraryReuse.EffectiveStyle(Read<string>(next, "commentaryStyle"));
        }
        if (!File.Exists(path) || ReadFile(path).ToJsonString() != document.ToJsonString())
            throw new InvalidDataException("配置文件已在面板外更改，请重新打开设置后再保存。");
        return Save(path, next);
    }

    internal PluginConfiguration FinishVoiceRebuild(string path, VoiceRebuildPlan completed)
    {
        if (VoiceRebuild?.Key != completed.Key || !completed.Matches(SelectedTextModel, SelectedVoice) ||
            !File.Exists(path) || ReadFile(path).ToJsonString() != document.ToJsonString())
            throw new InvalidDataException("录音已准备好，配置已变化，暂未切换录音库。");
        var next = Edit();
        next["starterLibraryKey"] = completed.Key;
        next["libraryStyle"] = completed.Style;
        next.Remove("voiceRebuild");
        return Save(path, next);
    }

    private static PluginConfiguration Save(string path, JsonObject root)
    {
        var updated = new PluginConfiguration(root);
        Write(path, root);
        return updated;
    }

    private static void Write(string path, JsonObject root)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(temporary, root.ToJsonString(Formatting) + Environment.NewLine);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static PluginConfiguration Select(string path, ModelChoices kind, string id)
    {
        var root = Load(path).Edit();
        root[kind == ModelChoices.Text ? "activeTextModel" : "activeVoiceProfile"] = id;
        return Save(path, root);
    }

    private static JsonObject ReadFile(string path)
    {
        if (!File.Exists(path))
            return new JsonObject();
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new InvalidDataException("插件配置的最外层必须是一个对象。");
    }

    private static IReadOnlyList<ModelChoice> ReadChoices(JsonNode list, string reasoningEffort = null)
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
            choices.Add(new ModelChoice(id, string.IsNullOrWhiteSpace(name) ? id : name, options, reasoningEffort));
        }
        return choices;
    }
}
