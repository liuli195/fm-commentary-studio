using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class SettingsCheck
{
    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("fm-settings-");
        var path = Path.Combine(temp.FullName, "config.json");
        try
        {
            var first = PluginConfiguration.Load(path);
            var stored = JsonNode.Parse(File.ReadAllText(path));
            Check(first.CommentaryStyle.Length > 100 && first.TacticalAnalysisMaxCharacters == 100 &&
                first.MatchStreamingBudgetCharacters == 1000 && stored["backgroundSearch"]["enabled"].GetValue<bool>(),
                "First launch must write complete settings, both limits, search and an editable style.");

            foreach (var style in new[] { "", "旧的自定义风格。", null })
                CheckMigration(path, style);
            File.WriteAllText(path, """{"voiceProfiles":[{"id":"bad","voice":"two words","apiKey":"secret-example"}]}""");
            try { PluginConfiguration.Load(path); throw new Exception("An invalid voice was allowed to become active."); }
            catch (InvalidDataException error) { Check(!error.Message.Contains("secret-example"), "A secret leaked in an error."); }

            CheckOptionalModelFields(path);
            CheckIndependentSaving(path);
            CheckPersonalVoiceSaving(path);
            CheckWriterProfileManagement(path);
            CheckProviderCatalog().GetAwaiter().GetResult();
            CheckVoiceCatalog().GetAwaiter().GetResult();
            CheckRebuildConfirmation(path).GetAwaiter().GetResult();
            CheckWriterKey(path);
            var text = new string('球', 49) + "。";
            var reply = JsonSerializer.Serialize(new { text, direction = "自然", parameters = new { } });
            Check(DoubaoSpeechClient.EstimateBillableCharacters(text) == 99 &&
                AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", reply, out _, 99).Text == text,
                "49 Han characters and one punctuation mark must fit a limit of 99.");
            try
            {
                AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", reply, out _, 98);
                throw new Exception("A 99-character tactical line passed a 98-character limit.");
            }
            catch (InvalidDataException) { }
            Console.WriteLine("Settings: first launch, old libraries, editing, read-only recovery and billable text passed.");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckPersonalVoiceSaving(string path)
    {
        File.WriteAllText(path, """
            {"activeVoiceProfile":"v","voiceProfiles":[{"id":"v","voice":"S_saved","voiceDisplayName":"比赛解说"}]}
            """);
        var config = PluginConfiguration.Load(path);
        var draft = PluginConfiguration.EditServices(config);
        Check((string)draft["personalVoices"]?["S_saved"]?["name"] == "比赛解说" &&
            (bool?)draft["personalVoices"]?["S_saved"]?["favorite"] == true,
            "An already configured cloned voice should migrate into My Voices under its saved name.");
        var favorites = draft["personalVoices"].AsObject();
        PluginConfiguration.RemovePersonalVoice(draft, PluginConfiguration.EditServices(config), "S_saved");
        PluginConfiguration.AddPersonalVoice(draft, " S_new ", null);
        PluginConfiguration.AddPersonalVoice(draft, "two words", null);
        PluginConfiguration.AddPersonalVoice(draft, "S_new", "错误的重复名称");
        PluginConfiguration.AddPersonalVoice(draft, "official_sample", "官方音色", official: true);
        PluginConfiguration.AddPersonalVoice(draft, "S_undo", "临时加入的音色");
        PluginConfiguration.RemovePersonalVoice(draft, PluginConfiguration.EditServices(config), "S_undo");
        Check(favorites.Count == 2 && (string)favorites["S_new"]?["name"] == "S_new",
            "Adding voices should trim IDs, reject invalid or duplicate IDs, and let a new favorite be undone before saving.");
        var unopened = PluginConfiguration.EditServices(PluginConfiguration.Load(path));
        Check(!unopened["personalVoices"].AsObject().ContainsKey("S_new") && (bool)unopened["personalVoices"]["S_saved"]["favorite"],
            "An unsaved favorites draft must not change the saved list.");
        config.SaveSettings(path, draft, saveServices: true);
        config = PluginConfiguration.Load(path);
        favorites = PluginConfiguration.EditServices(config)["personalVoices"].AsObject();
        Check(config.SelectedVoice.Voice == "S_saved" && config.StarterLibraryKey == "" && config.VoiceRebuild == null &&
            !(bool)favorites["S_saved"]["favorite"] && (string)favorites["S_saved"]["name"] == "比赛解说" &&
            (bool)favorites["S_new"]["favorite"] && (string)favorites["S_new"]["name"] == "S_new",
            "Save must keep the chosen voice, save the new favorite, and remember a removed voice's name without reviving it.");

        draft = PluginConfiguration.EditServices(config);
        PluginConfiguration.AddPersonalVoice(draft, "S_saved", "供应商名称");
        PluginConfiguration.AddPersonalVoice(draft, "S_provider", "供应商音色");
        config.SaveSettings(path, draft, saveServices: true);
        favorites = PluginConfiguration.EditServices(PluginConfiguration.Load(path))["personalVoices"].AsObject();
        Check((string)favorites["S_saved"]["name"] == "比赛解说" && (string)favorites["S_provider"]["name"] == "供应商音色",
            "Adding a favorite should use a saved name first and then a known provider name.");

        config = PluginConfiguration.Load(path);
        draft = PluginConfiguration.EditServices(config);
        PluginConfiguration.RemovePersonalVoice(draft, PluginConfiguration.EditServices(config), "S_new");
        config = config.SaveSettings(path, draft, saveServices: true);
        favorites = PluginConfiguration.EditServices(config)["personalVoices"].AsObject();
        Check((bool?)favorites["S_new"]?["favorite"] == false,
            "Removing a saved ID-only favorite must still remember the removal when the project later returns that ID.");

        draft = PluginConfiguration.EditServices(config);
        var saved = PluginConfiguration.EditServices(config);
        PluginConfiguration.AddPersonalVoice(draft, "S_late", null);
        PluginConfiguration.AddPersonalVoice(draft, "official_late", null);
        var directory = new[]
        {
            new CatalogVoice("S_late", "同名解说", true),
            new CatalogVoice("S_saved", "服务商改名", true),
            new CatalogVoice("S_project", "同名解说", true),
            new CatalogVoice("S_new", "已移除的音色", true),
            new CatalogVoice("S_provider", "供应商音色", false),
            new CatalogVoice("official_late", "官方新音色", false)
        };
        var corrected = PluginConfiguration.ApplyVoiceCatalog(draft, saved, directory);
        var personal = PluginConfiguration.PersonalVoiceChoices(draft, directory).ToArray();
        Check(corrected && draft["personalVoices"]["official_late"] == null &&
            (bool)draft["personalVoices"]["S_provider"]["favorite"] &&
            personal.Count(row => row.Voice.Id == "S_late" && row.Voice.Name == "同名解说" && row.Favorite) == 1 &&
            personal.Count(row => row.Voice.Id == "S_project" && row.Voice.Name == "同名解说" && !row.Favorite) == 1 &&
            personal.Count(row => row.Voice.Id == "S_saved" && row.Voice.Name == "比赛解说" && row.Favorite) == 1 &&
            personal.All(row => row.Voice.Id is not ("S_new" or "S_provider" or "official_late")) &&
            draft["personalVoices"]["S_project"] == null &&
            PluginConfiguration.EditServices(PluginConfiguration.Load(path))["personalVoices"]["S_late"] == null,
            "Late project names may update a staged favorite, but only current project rows are shown and official IDs stay official.");
        config.SaveSettings(path, draft, saveServices: true);
        favorites = PluginConfiguration.EditServices(PluginConfiguration.Load(path))["personalVoices"].AsObject();
        Check((string)favorites["S_late"]?["name"] == "同名解说" && (bool?)favorites["S_new"]?["favorite"] == false,
            "Only an explicit save should persist the late name and it should leave removed voices hidden.");

        File.WriteAllText(path, "{}");
        config = PluginConfiguration.Load(path);
        draft = PluginConfiguration.EditServices(config);
        draft["personalVoices"]["S_new"] = new JsonObject { ["name"] = "S_new", ["favorite"] = true };
        config = config.SaveSettings(path, draft, saveServices: true);
        Check(config.SelectedVoice == null && config.SelectedTextModel == null &&
            (bool)PluginConfiguration.EditServices(PluginConfiguration.Load(path))["personalVoices"]["S_new"]["favorite"],
            "Saving favorites must not require or activate unrelated services on first setup.");
    }

    private static void CheckOptionalModelFields(string path)
    {
        const string old = """
            {"textModels":[{"id":"w","name":null,"apiType":null,"endpoint":null,"model":null,"apiKey":null}],
             "voiceProfiles":[{"id":"v","name":null,"provider":null,"endpoint":null,"model":null,"voice":null,"apiKey":null}]}
            """;
        File.WriteAllText(path, old);
        PluginConfiguration.Load(path);
        var saved = JsonNode.Parse(File.ReadAllText(path));
        var writer = saved["textModels"][0];
        var voice = saved["voiceProfiles"][0];
        Check((string)writer["name"] == "w" && (string)writer["apiType"] == "chat-completions" &&
            (string)writer["endpoint"] == "" && (string)writer["model"] == "" && (string)writer["apiKey"] == "" &&
            (string)voice["name"] == "v" && (string)voice["provider"] == DoubaoSpeechClient.Provider &&
            (string)voice["model"] == DoubaoSpeechClient.Model && (string)voice["voice"] == "" &&
            (string)voice["apiKey"] == "" && (string)voice["libraryOrigin"] == "" && !voice.AsObject().ContainsKey("endpoint"),
            "Legacy null fields must be written with their explicit defaults.");
        foreach (var section in new[] { "textModels", "voiceProfiles" })
        foreach (var field in JsonNode.Parse(old)[section][0].AsObject().Where(pair => pair.Value == null))
        {
            var current = JsonNode.Parse(saved.ToJsonString());
            current[section][0][field.Key] = null;
            File.WriteAllText(path, current.ToJsonString());
            try { PluginConfiguration.Load(path); throw new Exception($"Current {section}.{field.Key} accepted null."); }
            catch (InvalidDataException) { }
        }
    }

    private static void CheckWriterKey(string path)
    {
        File.WriteAllText(path, """{"activeTextModel":"local","textModels":[{"id":"local","apiType":"responses","endpoint":"http://localhost/write","model":"local"},{"id":"other","apiType":"anthropic-messages","endpoint":"https://writer.invalid/messages","model":"claude"}]}""");
        var config = PluginConfiguration.Load(path);
        var draft = PluginConfiguration.EditServices(config);
        draft["textModels"][0]["model"] = "local2";
        config = config.SaveSettings(path, draft, saveServices: true);
        Check(config.SelectedTextModel.Model == "local2", "未修改的旧消息配置不影响本地免密模型保存");
        draft = PluginConfiguration.EditServices(config);
        draft["activeTextModel"] = "other";
        foreach (var key in new[] { "", "  " })
        {
            draft["textModels"][1]["apiKey"] = key;
            try { config.SaveSettings(path, draft, saveServices: true); throw new Exception("缺少密钥的消息接口被保存"); }
            catch (InvalidDataException error) { Check(error.Message.Contains("密钥"), "缺项提示需要指明密钥"); }
            Check(PluginConfiguration.Load(path).ActiveTextModel == "local", "校验失败改变已选模型");
        }
        draft["textModels"][1]["apiKey"] = "sample";
        Check(config.SaveSettings(path, draft, saveServices: true).SelectedTextModel.ApiType == "anthropic-messages", "有效的消息配置可保存");
    }

    private static void CheckIndependentSaving(string path)
    {
        File.WriteAllText(path, """{"activeVoiceProfile":"one","voiceProfiles":[{"id":"one","name":"","voice":"v1","apiKey":"test"},{"id":"two","voice":"v2","apiKey":"test"}]}""");
        var config = PluginConfiguration.Load(path);
        var draft = PluginConfiguration.EditServices(config);
        Check(draft["voiceProfiles"][0]["name"].GetValue<string>() == "one", "A blank profile name is invisible in the settings menu.");
        draft["commentaryStyle"] = "只改风格。";
        var saved = config.SaveSettings(path, draft, saveServices: false);
        Check(saved.CommentaryStyle == "只改风格。" && saved.SelectedTextModel == null, "A style-only save activated an incomplete writer.");
        draft = PluginConfiguration.EditServices(saved);
        draft["activeVoiceProfile"] = "two";
        saved = saved.SaveSettings(path, draft, saveServices: true);
        Check(saved.ActiveVoiceProfile == "two" && saved.SelectedTextModel == null, "Switching voices must allow an unconfigured writer.");
        draft = PluginConfiguration.EditServices(saved);
        draft["textModels"][0]["model"] = "缺少地址";
        try { saved.SaveSettings(path, draft, saveServices: true); throw new Exception("Incomplete edited writer was accepted."); }
        catch (InvalidDataException) { }
        draft = PluginConfiguration.EditServices(saved);
        draft["commentaryStyle"] = "窗口中编辑的风格。";
        var external = saved.Edit();
        external["matchStreamingBudgetCharacters"] = 1234;
        external["voiceProfiles"][0]["apiKey"] = "external-test";
        File.WriteAllText(path, external.ToJsonString());
        try { saved.SaveSettings(path, draft, saveServices: false); throw new Exception("An external settings update was overwritten."); }
        catch (InvalidDataException error) { Check(error.Message.Contains("重新打开"), "Conflict must explain how to recover."); }
        Check(File.ReadAllText(path) == external.ToJsonString(), "Saving overwrote a file-only field or another profile.");
        external["activeVoiceProfile"] = "";
        File.WriteAllText(path, external.ToJsonString());
        var withoutSelection = PluginConfiguration.Load(path);
        var suggested = withoutSelection.SaveSettings(path, PluginConfiguration.EditServices(withoutSelection), saveServices: true);
        Check(suggested.ActiveVoiceProfile == "one" && suggested.SelectedTextModel == null,
            "Saving the displayed, complete voice should activate it while leaving the empty writer inactive.");
    }

    private static void CheckWriterProfileManagement(string path)
    {
        File.WriteAllText(path, """{"activeTextModel":"a","textModels":[{"id":"a","name":"常用","endpoint":"https://example.invalid/v1/responses","model":"one","apiType":"responses","apiKey":"test"},{"id":"b","name":"备用","endpoint":"https://example.invalid/v1/responses","model":"two","apiType":"responses"}]}""");
        var config = PluginConfiguration.Load(path);
        var draft = PluginConfiguration.EditServices(config);
        draft["textModels"].AsArray().RemoveAt(1);
        config.SaveSettings(path, draft, saveServices: true);
        config = PluginConfiguration.Load(path);
        Check(config.TextModels.Count == 1 && config.SelectedTextModel?.Id == "a",
            "Deleting only an unselected writer must be saved.");
        draft = PluginConfiguration.EditServices(config);
        draft["textModels"][0]["name"] = "比赛解说";
        draft["textModels"].AsArray().Add(JsonNode.Parse("""{"id":"c","name":"另一配置","endpoint":"https://example.invalid/v1/responses","model":"three","apiType":"responses","apiKey":""}"""));
        draft["activeTextModel"] = "c";
        config.SaveSettings(path, draft, saveServices: true);
        config = PluginConfiguration.Load(path);
        Check(config.SelectedTextModel?.Id == "c" && config.SelectedTextModel.Model == "three" &&
            config.TextModels[0].Name == "比赛解说" && config.TextModels[0].ApiKey == "test", "Profile edits and active selection must persist together.");
    }

    private static async Task CheckProviderCatalog()
    {
        foreach (var (endpoint, expected) in new[] {
            ("https://api.deepseek.com/responses", "https://api.deepseek.com/models"),
            ("https://api.openai.com/v1/responses", "https://api.openai.com/v1/models"),
            ("https://proxy.example.invalid/litellm/v1/chat/completions", "https://proxy.example.invalid/litellm/v1/models") })
        {
            using var http = new HttpClient(new TestHttpHandler(request =>
            {
                Check(request.Method == HttpMethod.Get && request.RequestUri.AbsoluteUri == expected &&
                    request.Headers.Authorization?.Parameter == "sample", "Model lists must use the selected service and credentials.");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"data":[{"id":"from-service","name":"Service model"},{"id":"manual-name"},{"id":"from-service"}]}""") });
            }));
            var models = await ModelCatalogClient.ReadAsync(http, endpoint, "sample", CancellationToken.None);
            Check(models.Length == 2 && models[0] == new CatalogModel("from-service", "Service model") &&
                models[1].Name == "manual-name", "The selectable models must come from the live response, with local display fallback.");
        }
        using var denied = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        Check((await ModelCatalogClient.ReadAsync(denied, "https://proxy.example.invalid/v1/responses", "", CancellationToken.None)).Length == 0,
            "A failed model list must allow the manual entry path.");
    }

    private static async Task CheckVoiceCatalog()
    {
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            if (request.RequestUri.Host == "docs.volcengine.com")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                    <table><tr><th>场景</th><th>音色名称</th><th>voice_type</th></tr>
                    <tr><td>场景&#8203;</td><td>音色名称&#8203;</td><td>voice_type&#8203;</td></tr>
                    <tr><td>通用</td><td><span>官方音色&#8203;</span></td><td>sample_public_voice&#8203;</td></tr></table>
                    """) };
            Check(request.RequestUri.Host == "open.volcengineapi.com" &&
                request.Headers.TryGetValues("Authorization", out var authorization) && authorization.Single().Contains("Credential=test-access/"),
                "The project list requires permission signed for the official host.");
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var project = body.RootElement.GetProperty("ProjectName").GetString();
            if (project == "denied-project")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """{"ResponseMetadata":{"Error":{"Code":"AccessDenied","Message":"Denied"}}}""") };
            Check(project == "test-project", "The selected project must be queried.");
            var state = body.RootElement.GetProperty("State").GetString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(state == "Success"
                ? """{"Result":{"Statuses":[{"SpeakerID":"S_test","Alias":"个人解说","State":"Success"},{"SpeakerID":"S_training","Alias":"训练中","State":"Training"},{"SpeakerID":"S_old","Alias":"旧版","ModelTypeDetails":[{"ModelType":1}]}],"TotalCount":3}}"""
                : """{"Result":null}""") };
        }));
        var (result, status) = await VoiceCatalogClient.ReadAsync(http, "test-project", "test-access", "test-secret", CancellationToken.None);
        Check(status == PersonalVoiceCatalogStatus.Ready && result.Length == 2 && result[0] == new CatalogVoice("S_test", "个人解说", true) &&
            result[1] == new CatalogVoice("sample_public_voice", "官方音色", false), "The selectable list must include personal voices first and official voices.");
        var (publicOnly, missing) = await VoiceCatalogClient.ReadAsync(http, "test-project", null, null, CancellationToken.None);
        Check(missing == PersonalVoiceCatalogStatus.MissingCredentials && publicOnly.SequenceEqual(result.Skip(1)),
            "Missing project credentials must preserve the public catalog.");
        var (deniedVoices, denied) = await VoiceCatalogClient.ReadAsync(http, "denied-project", "test-access", "test-secret", CancellationToken.None);
        Check(denied == PersonalVoiceCatalogStatus.Unavailable && deniedVoices.SequenceEqual(publicOnly),
            "An error inside a successful HTTP response must not appear to be an empty project.");
    }

    private static void CheckMigration(string path, string oldStyle)
    {
        var writerRow = new { id = "one", model = "m", apiKey = (string)null, endpoint = "https://example.invalid/write" };
        var voiceRow = new { id = "voice", provider = DoubaoSpeechClient.Provider, model = DoubaoSpeechClient.Model,
            endpoint = "https://example.invalid/unused", voice = "v1", apiKey = "secret-example" };
        File.WriteAllText(path, JsonSerializer.Serialize(new { commentaryStyle = oldStyle,
            textModels = new[] { writerRow, writerRow with { id = "two" } }, activeTextModel = "two",
            voiceProfiles = new[] { voiceRow }, activeVoiceProfile = "voice", captureLiveSpeech = false,
            routineCommentaryIntervalSeconds = 0, matchStreamingBudgetYuan = 0, backgroundSearch = new { enabled = false } }));
        var oldDraftKey = BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] {
            "zh", "starter-v1", "two", writerRow.endpoint, "m", oldStyle ?? "" }));
        var folder = Path.Combine(Path.GetDirectoryName(path), "starter-drafts");
        var oldLine = new BaseVoiceLine(CommentaryScene.Goal, "进了！", "goal", "兴奋");
        StarterDrafts.Write(Path.Combine(folder, oldDraftKey, "ordinary.json"), new[] { oldLine });
        var originalVoice = JsonSerializer.Serialize(new[] { voiceRow.provider, voiceRow.endpoint, voiceRow.model, "v1" });
        var cache = new BaseVoiceCache(Path.Combine(Path.GetDirectoryName(path), "voice-cache"), TimeSpan.Zero);
        var oldSignature = StarterDrafts.VoiceSignature(originalVoice, oldDraftKey);
        using var sample = new MemoryStream(new byte[] { 80, 1, 100, 1, 130, 1 });
        var wave = WavePcm.WrapMono16(sample, 24000);
        var recorded = cache.PrepareAsync(oldSignature, new[] { oldLine }, (_, _) => Task.FromResult(wave)).GetAwaiter().GetResult();
        Check(recorded.Ready == 1, "The legacy fixture must contain a playable recording.");
        var config = PluginConfiguration.Load(path);
        Check(config.SelectedTextModel.ApiKey == "" && config.CommentaryStyle == (string.IsNullOrEmpty(oldStyle) ? PluginConfiguration.DefaultStyle : oldStyle) &&
            config.StarterLibraryKey == oldDraftKey && config.SelectedVoice.VoiceSignature == originalVoice &&
            config.SelectedTextModel.Id == "two" && config.BackgroundSearch == null && config.MatchStreamingBudgetCharacters == 0 &&
            config.RoutineCommentaryIntervalSeconds == 0, "Upgrade lost partial drafts, a voice, selection, zero or disabled setting.");
        var before = File.ReadAllText(path);
        var draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "新写词风格。";
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            try { config.SaveSettings(path, draft, saveServices: false); throw new Exception("Saving to a read-only file succeeded."); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            Check(File.ReadAllText(path) == before && config.CommentaryStyle != "新写词风格。", "A failed save changed live settings.");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        config.SaveSettings(path, draft, saveServices: false);
        var reopened = PluginConfiguration.Load(path);
        var drafts = new StarterDrafts(folder, reopened.StarterLibraryKey);
        Check(reopened.CommentaryStyle == "新写词风格。" && drafts.Ordinary.Single().Text == oldLine.Text &&
            drafts.Next().All(task => task.Position != oldLine.Position) && reopened.SelectedVoice.VoiceSignature == originalVoice,
            "Editing the style must reuse old words and voice after restart.");
        var selectedVoice = StarterDrafts.VoiceSignature(reopened.SelectedVoice.VoiceSignature, reopened.StarterLibraryKey);
        var reused = cache.PrepareAsync(selectedVoice, drafts.Ordinary, (_, _) =>
            throw new Exception("Existing speech was requested again.")).GetAwaiter().GetResult();
        Check(reused.Generated == 0 && cache.ReadAvailable(selectedVoice, drafts.Ordinary).Select(CommentaryScene.Goal) != null,
            "An old recording must remain playable after changing style, without recording it again.");
        var modified = reopened.Edit();
        modified["matchStreamingBudgetYuan"] = 1;
        File.WriteAllText(path, modified.ToJsonString());
        try { PluginConfiguration.Load(path); throw new Exception("Conflicting budget fields were accepted."); }
        catch (InvalidDataException) { }
        Check(File.ReadAllText(path) == modified.ToJsonString(), "Invalid settings must remain available for correction.");
    }

    private static async Task CheckRebuildConfirmation(string path)
    {
        File.WriteAllText(path, """{"activeTextModel":"a","textModels":[{"id":"a","endpoint":"https://example.invalid/v1/responses","model":"one","apiType":"responses","apiKey":"private-test"}],"activeVoiceProfile":"v","voiceProfiles":[{"id":"v","voice":"v1","apiKey":"sample"}]}""");
        var config = PluginConfiguration.Load(path);
        var originalKey = config.StarterLibraryKey;
        var draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第一种风格。";
        config = config.SaveSettings(path, draft, saveServices: false);
        Check(!config.Edit().ContainsKey("voiceRebuild"), "Saving only the style must not schedule a rebuild.");
        draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第二种风格。";
        var plan = VoiceRebuildPlan.Create("第二种风格。", config.SelectedTextModel, config.SelectedVoice,
            new[] { new RebuildRecording(new BaseVoiceLine(CommentaryScene.Goal, "旧词。", "goal", "自然"), true) });
        config.SaveSettings(path, draft, saveServices: false, rebuild: plan);
        config = PluginConfiguration.Load(path);
        var savedPlan = config.Edit()["voiceRebuild"]?.Deserialize<VoiceRebuildPlan>();
        Check(savedPlan != null && savedPlan.Key == plan.Key && savedPlan.Additional.Length == 1 &&
            config.StarterLibraryKey == originalKey && config.CommentaryStyle == plan.Style,
            "A confirmed rebuild must persist once and leave the old library active until it is ready.");
        var root = Path.GetDirectoryName(path);
        var legacyConfig = config.Edit();
        var writer = config.SelectedTextModel;
        var voice = config.SelectedVoice;
        legacyConfig["voiceRebuild"] = JsonSerializer.SerializeToNode(plan with
        {
            Writer = BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] { writer.Endpoint, writer.Model, writer.ApiType, writer.ApiKey })),
            Voice = BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] { voice.VoiceSignature, voice.ApiKey })),
        });
        File.WriteAllText(path, legacyConfig.ToJsonString());
        config = PluginConfiguration.Load(path);
        Check(config.VoiceRebuild.Key == plan.Key && config.VoiceRebuild.Matches(config.SelectedTextModel, config.SelectedVoice),
            "Earlier rebuild plans must stay resumable and retain the same recording directory.");
        var starters = Path.Combine(root, "rebuild-starters");
        var cache = new BaseVoiceCache(Path.Combine(root, "rebuild-audio"), TimeSpan.Zero);
        var signature = StarterDrafts.VoiceSignature(config.SelectedVoice.VoiceSignature, plan.Key);
        using var pcm = new MemoryStream(new byte[] { 80, 1, 100, 1, 130, 1 });
        var clip = WavePcm.WrapMono16(pcm, 24000);
        var writeCount = 0;
        var synthCount = 0;
        Task<BaseVoiceLine[][]> Write(AdaptiveWritingTask[] tasks, CancellationToken token)
        {
            writeCount++;
            return Task.FromResult(tasks.Select(task => new[] { new BaseVoiceLine(task.Scene,
                task.Initial ? "这球继续往前送。" : "门前把握住了机会。", task.Position, "自然解说。") }).ToArray());
        }
        async Task<byte[]> Synthesize(BaseVoiceLine line, CancellationToken token)
        {
            synthCount++;
            if (synthCount == 1)
                await Task.Run(() => cache.ReadAdaptive("old-voice", token), token).WaitAsync(TimeSpan.FromSeconds(2), token);
            if (synthCount == 2) throw new VoiceServiceException(VoiceServiceFailure.NoBalance);
            return clip;
        }

        try
        {
            await VoiceRebuildRun.PrepareAsync(plan, starters, cache, config.SelectedVoice, Write, Synthesize, default);
            throw new Exception("A failed rebuild was allowed to finish.");
        }
        catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.NoBalance) { }
        Check(PluginConfiguration.Load(path).StarterLibraryKey == originalKey, "A failed rebuild must keep the old library active.");
        draft = PluginConfiguration.EditServices(config);
        draft["textModels"][0]["apiKey"] = "replacement-writing-key";
        draft["voiceProfiles"][0]["apiKey"] = "replacement-voice-key";
        config.SaveSettings(path, draft, saveServices: true);
        config = PluginConfiguration.Load(path);
        Check(config.VoiceRebuild?.Key == plan.Key && config.StarterLibraryKey == originalKey,
            "Updating both service keys after a balance error must preserve the accepted job and the active library.");
        plan = config.VoiceRebuild;
        var fixedWriting = writeCount;
        await VoiceRebuildRun.PrepareAsync(plan, starters, cache, config.SelectedVoice, Write, Synthesize, default);
        Check(writeCount == fixedWriting + 1 && synthCount == StarterDrafts.OrdinaryCount + 2 &&
            cache.ReadAdaptive(signature).Single().Recording.SupersededStarter != null,
            "Restart must reuse written and checked audio, rebuild supplements, and keep their replacement relationship.");
        await VoiceRebuildRun.PrepareAsync(plan, starters, cache, config.SelectedVoice, Write, Synthesize, default);
        Check(writeCount == fixedWriting + 1 && synthCount == StarterDrafts.OrdinaryCount + 2,
            "Reopening a prepared rebuild must not make additional calls.");
        var fullCache = new BaseVoiceCache(Path.Combine(root, "rebuild-full"), TimeSpan.Zero);
        fullCache.SetGeneralCapacity(0);
        try
        {
            await VoiceRebuildRun.PrepareAsync(plan, starters, fullCache, config.SelectedVoice, Write, Synthesize, default);
            throw new Exception("A rebuild with no space was allowed to finish.");
        }
        catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
        Check(synthCount == StarterDrafts.OrdinaryCount + 2 && PluginConfiguration.Load(path).StarterLibraryKey == originalKey,
            "A full voice library must keep old recordings active and must not send another paid synthesis request.");
        config = config.FinishVoiceRebuild(path, plan);
        Check(config.StarterLibraryKey == plan.Key && config.VoiceRebuild == null, "Only the finished rebuild should replace the old library.");

        draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第三种风格。";
        var next = VoiceRebuildPlan.Create("第三种风格。", config.SelectedTextModel, config.SelectedVoice, Array.Empty<RebuildRecording>());
        config = config.SaveSettings(path, draft, saveServices: false, rebuild: next);
        draft = PluginConfiguration.EditServices(config);
        draft["textModels"][0]["model"] = "replacement-model";
        config = config.SaveSettings(path, draft, saveServices: true);
        Check(config.VoiceRebuild == null && config.StarterLibraryKey == plan.Key,
            "Changing the writing model must invalidate the accepted job without removing the old library.");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidDataException(message);
    }
}
