using System;
using System.Collections.Generic;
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
            Check((bool?)JsonNode.Parse(File.ReadAllText(path))["smartCommentaryEnabled"] == true,
                "First launch must explicitly enable smart commentary.");
            var legacyPath = Path.Combine(temp.FullName, "before-toggle.json");
            var legacy = first.Edit();
            legacy.Remove("smartCommentaryEnabled");
            File.WriteAllText(legacyPath, legacy.ToJsonString());
            var legacySwitch = PluginConfiguration.Load(legacyPath);
            Check((bool?)JsonNode.Parse(File.ReadAllText(legacyPath))["smartCommentaryEnabled"] == true,
                "Upgrade must add the enabled switch to an existing file.");
            var toggle = PluginConfiguration.EditServices(legacySwitch);
            toggle["smartCommentaryEnabled"] = false;
            var switched = legacySwitch.SaveSettings(legacyPath, toggle, saveServices: false);
            Check((bool?)PluginConfiguration.Load(legacyPath).Edit()["smartCommentaryEnabled"] == false &&
                switched.Enabled && switched.CommentaryStyle == first.CommentaryStyle && switched.VoiceRebuild == null,
                "Saving only smart commentary must persist without changing style or triggering a rebuild.");
            toggle["smartCommentaryEnabled"] = true;
            switched = switched.SaveSettings(legacyPath, toggle, saveServices: true);
            Check((bool?)switched.Edit()["smartCommentaryEnabled"] == false, "Saving models must leave the switch alone.");
            File.AppendAllText(legacyPath, " ");
            try { switched.SaveSettings(legacyPath, toggle, saveServices: false); throw new Exception("Lost concurrent edit"); }
            catch (InvalidDataException) { }
            Check((bool?)PluginConfiguration.Load(legacyPath).Edit()["smartCommentaryEnabled"] == false,
                "Failed save must leave the old switch intact.");
            var promptPath = Path.Combine(temp.FullName, "prompts.json");
            var errors = new List<string>();
            var prompts = new PromptSettingsFile(temp.FullName, errors.Add);
            Check(File.Exists(promptPath), "First launch should create prompts.json beside config.json.");
            var editable = JsonNode.Parse(File.ReadAllText(promptPath));
            Check(editable.AsObject().Count == 9 && editable["解说风格"] == null &&
                (double)editable["球员点名"]["语速"] == 1.1 && (double)editable["球员点名"]["音量"] == 1 &&
                (double)editable["球员点名"]["间隔秒数"] == 4 && (bool)editable["球员点名"]["关键事件例外"] &&
                ((string)editable["点名正文衔接"]).Contains("{球员}"), "Provide nine independent settings, with no second global style.");
            const string custom = """{"普通镜头写词":"跟上节奏。","球员点名":{"语速":1.5,"间隔秒数":0,"关键事件例外":false}}""";
            File.WriteAllText(promptPath, custom);
            var saved = prompts.Read();
            Check(saved.普通镜头写词 == "跟上节奏。" && saved.球员点名 is { 语速: 1.5, 音量: 1, 间隔秒数: 0, 关键事件例外: false },
                "Read saved prompt changes with nested defaults.");
            Check(new PromptSettingsFile(temp.FullName, errors.Add).Read() == saved && File.ReadAllText(promptPath) == custom,
                "Restart and upgrade must preserve prompt edits.");
            foreach (var bad in new[] { ("{\n", "行"), ("""{"球员点名":{"语速":2.1}}""", "球员点名.语速"),
                ("""{"球员点名":{"音量":0.4}}""", "球员点名.音量"), ("""{"球员点名":{"间隔秒数":-1}}""", "球员点名.间隔秒数"),
                ("""{"球员点名":{"间隔秒数":1e999}}""", "球员点名.间隔秒数"), ("""{"写词情绪":{"智能解说":""}}""", "写词情绪.智能解说"),
                ("""{"精彩镜头点评":"{原播报}重复{原播报}"}""", "精彩镜头点评"),
                ("""{"普通镜头写词":"\uD800"}""", "普通镜头写词"),
                ("""{"普通镜头写词":"新","普通镜头写词":"旧"}""", "普通镜头写词"), ("""{"普通战术分析":false}""", "普通战术分析") })
            {
                errors.Clear();
                File.WriteAllText(promptPath, bad.Item1);
                Check(prompts.Read() == saved && errors.Any(e => e.Contains(bad.Item2)), "Reject the whole edit at " + bad.Item2);
                Check(new PromptSettingsFile(temp.FullName, errors.Add).Read() == PromptSettings.Defaults &&
                    File.ReadAllText(promptPath) == bad.Item1, "A broken file survives a cold start.");
            }
            File.WriteAllText(promptPath, "{}");
            Check(prompts.Read() == PromptSettings.Defaults, "A repaired prompt file must take effect without restart.");
            var stored = JsonNode.Parse(File.ReadAllText(path));
            Check(first.CommentaryStyle.Length > 100 && first.TacticalAnalysisMaxCharacters == 120 &&
                first.MatchStreamingBudgetCharacters == 1000 &&
                stored["experimentalMatchBackgroundEnabled"] is JsonValue experiment && !experiment.GetValue<bool>() &&
                !stored.AsObject().ContainsKey("backgroundSearch"),
                "First launch must write complete settings, both limits, an experiment off by default and an editable style.");
            Check((int)stored["routineCommentaryIntervalSeconds"] == 9 && (int)stored["stateOfPlayIntervalSeconds"] == 18 &&
                (int)stored["tacticalAnalysisIntervalSeconds"] == 45,
                "First launch must write the default routine, state-of-play and tactical intervals.");

            CheckExperimentalBackgroundSettings(path, first);
            Check((string)stored["reasoningEffort"] == "OFF", "First launch must write OFF in the actual configuration.");
            File.WriteAllText(path, """{"schemaVersion":2,"routineCommentaryIntervalSeconds":31,"stateOfPlayIntervalSeconds":45,"tacticalAnalysisIntervalSeconds":25}""");
            var upgraded = PluginConfiguration.Load(path);
            var migrated = JsonNode.Parse(File.ReadAllText(path));
            Check((string)migrated["reasoningEffort"] == "OFF" && upgraded.RoutineCommentaryIntervalSeconds == 31 &&
                upgraded.StateOfPlayIntervalSeconds == 45 && upgraded.TacticalAnalysisIntervalSeconds == 25,
                "Upgrading must write OFF and preserve existing settings.");
            File.WriteAllText(path, """{"schemaVersion":3,"reasoningEffort":"LOW","routineCommentaryIntervalSeconds":32}""");
            upgraded = PluginConfiguration.Load(path);
            migrated = JsonNode.Parse(File.ReadAllText(path));
            Check((string)migrated["reasoningEffort"] == "LOW" && upgraded.ReasoningEffort == "LOW" && upgraded.RoutineCommentaryIntervalSeconds == 32,
                "Upgrading must preserve the existing LOW setting and its neighboring value.");
            File.WriteAllText(path, """{"schemaVersion":3,"routineCommentaryIntervalSeconds":33}""");
            upgraded = PluginConfiguration.Load(path);
            migrated = JsonNode.Parse(File.ReadAllText(path));
            Check((string)migrated["reasoningEffort"] == "OFF" && upgraded.RoutineCommentaryIntervalSeconds == 33,
                "An older configuration that omitted reasoning must receive the new default.");
            migrated.AsObject().Remove("reasoningEffort");
            File.WriteAllText(path, migrated.ToJsonString());
            try { PluginConfiguration.Load(path); throw new Exception("A current configuration omitted its reasoning effort."); }
            catch (InvalidDataException) { }

            CheckConfigurationPersistence(path, first);
            var missingEnabled = first.Edit();
            missingEnabled.Remove("enabled");
            File.WriteAllText(path, missingEnabled.ToJsonString());
            RejectConfiguration(path, "enabled", "A current configuration silently restored a removed switch.");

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
            CheckVoicePreparationApproval(path);
            CheckWriterKey(path);
            CheckReasoningRequests(path).GetAwaiter().GetResult();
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

    private static void CheckExperimentalBackgroundSettings(string path, PluginConfiguration first)
    {
        var existing = first.Edit();
        existing.Remove("experimentalMatchBackgroundEnabled");
        existing["backgroundSearch"] = new JsonObject { ["enabled"] = true };
        existing["routineCommentaryIntervalSeconds"] = 31;
        var oldContents = existing.ToJsonString();
        File.WriteAllText(path, oldContents);
        var upgraded = PluginConfiguration.Load(path);
        Check(!upgraded.ExperimentalMatchBackgroundEnabled && upgraded.RoutineCommentaryIntervalSeconds == 31 &&
            File.ReadAllText(path) == oldContents, "The old search switch must not opt players into the experiment or overwrite their settings.");
        existing["experimentalMatchBackgroundEnabled"] = true;
        File.WriteAllText(path, existing.ToJsonString());
        Check(PluginConfiguration.Load(path).ExperimentalMatchBackgroundEnabled, "Explicit opt-in did not load.");
        existing["experimentalMatchBackgroundEnabled"] = false;
        File.WriteAllText(path, existing.ToJsonString());
        Check(!PluginConfiguration.Load(path).ExperimentalMatchBackgroundEnabled, "Explicit opt-out did not load.");
        existing["experimentalMatchBackgroundEnabled"] = "true";
        File.WriteAllText(path, existing.ToJsonString());
        RejectConfiguration(path, "experimentalMatchBackgroundEnabled", "A non-boolean setting enabled the experiment.");
    }

    private static async Task CheckReasoningRequests(string path)
    {
        foreach (var (format, endpoint, answer) in new[]
        {
            (ModelChoice.Responses, "/responses",
                """{"status":"completed","output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"好"}]}]}"""),
            (ModelChoice.ChatCompletions, "/chat/completions", """{"choices":[{"message":{"content":"好"},"finish_reason":"stop"}]}"""),
            (ModelChoice.AnthropicMessages, "/anthropic/v1/messages", """{"type":"message","role":"assistant","content":[{"type":"text","text":"好"}],"stop_reason":"end_turn"}""")
        })
        foreach (var effort in new[] { "OFF", "LOW" })
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                schemaVersion = 3,
                reasoningEffort = effort,
                activeTextModel = "flash", textModels = new[]
                { new { id = "flash", endpoint = "https://api.deepseek.com" + endpoint, model = "deepseek-flash", apiType = format, apiKey = "test" } }
            }));
            var config = PluginConfiguration.Load(path);
            var count = 0;
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                count++;
                var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
                var sent = (format, effort) switch
                {
                    (ModelChoice.Responses, _) => (string)body["reasoning"]?["effort"],
                    (ModelChoice.ChatCompletions, "LOW") => (string)body["reasoning_effort"],
                    (ModelChoice.AnthropicMessages, "LOW") => (string)body["output_config"]?["effort"],
                    _ => (string)body["thinking"]?["type"]
                };
                var expected = effort == "LOW" ? "low" : format == ModelChoice.Responses ? "none" : "disabled";
                Check(sent == expected, $"Configured {effort} must travel to the model's real request field.");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };
            }));
            var client = new TextModelClient(http);
            Check(await client.WriteAsync(config.SelectedTextModel, "只答好") == "好", "The writer must still parse the reply.");
            var probe = new ModelConnectionTest(ModelChoices.Text, client, null);
            await probe.TestAsync((JsonObject)PluginConfiguration.EditServices(config)["textModels"][0], config.ReasoningEffort);
            Check(count == 2 && probe.Status == "连接成功", "The F8 connection probe must request the same effort.");
        }
        foreach (var (model, format, field, level) in new[]
        {
            ("gpt-6.1-terra", ModelChoice.Responses, "reasoning", "none"),
            ("openai/gpt-5.5", ModelChoice.ChatCompletions, "reasoning_effort", "none"),
            ("gpt-6.1-sol", ModelChoice.Responses, "reasoning", "low"),
            ("gpt-6.2-sol", ModelChoice.Responses, "reasoning", "low"),
            ("claude-opus-4-8", ModelChoice.AnthropicMessages, "thinking", "disabled"),
            ("claude-haiku-5-5", ModelChoice.AnthropicMessages, "thinking", "disabled"),
            ("claude-opus-5-5", ModelChoice.AnthropicMessages, "thinking", "adaptive"),
            ("claude-sonnet-5-5", ModelChoice.AnthropicMessages, "thinking", "between_tools")
        })
        {
            var payload = new JsonObject();
            TextModelClient.SetReasoning(model, format, PluginConfiguration.DefaultReasoningEffort,
                (key, value) => payload[key] = JsonSerializer.SerializeToNode(value));
            var sent = field is "thinking" ? (string)payload[field]?["type"] :
                field is "reasoning" ? (string)payload[field]?["effort"] : (string)payload[field];
            Check(sent == level, $"{model}: use the provider's accepted OFF or fallback value.");
        }
        const string timedBody = """
                data: {"type":"response.created","response":{}}

                data: {"type":"response.reasoning_text.delta","delta":"仅用于测试"}

                data: {"type":"response.output_text.delta","delta":"好"}

                data: {"type":"response.completed","response":{"status":"completed","output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"好"}]}],"usage":{"input_tokens":500,"output_tokens":19,"output_tokens_details":{"reasoning_tokens":18}}}}

                """;
        var observed = new List<string>();
        using (var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(timedBody)))
        {
            await ResponsesProtocol.ReadOutputAsync(body, "text/event-stream", CancellationToken.None, 10000,
                (_, final) => observed.Add(final ? "completed" : "created"),
                () => observed.Add("first event"), () => observed.Add("first text"));
        }
        Check(observed.SequenceEqual(new[] { "first event", "created", "first text", "completed" }),
            "Event timing must run on the first emitted message before any visible text arrives.");
        using var streamed = new HttpClient(new TestHttpHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(timedBody, System.Text.Encoding.UTF8, "text/event-stream") })));
        var waiting = "";
        var timedChoice = new ModelChoice("flash", "flash", new JsonObject
        {
            ["model"] = "deepseek-flash", ["apiType"] = ModelChoice.Responses, ["endpoint"] = "https://api.deepseek.com/responses"
        });
        var timedWriter = new TextModelClient(streamed, report: line => waiting = line);
        Check(await timedWriter.WriteAsync(timedChoice, "只答好") == "好" &&
            waiting.Contains("首条消息") && waiting.Contains("首段正文") &&
            waiting.Contains("思考词元 18") && !waiting.Contains("未单独记录") && !waiting.Contains("仅用于测试"),
            "The writer should record separate text timing and reasoning token count without exposing reasoning text.");

        using var compatibleHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            Check(body["reasoning"] == null, "A model that accepts only a higher effort must keep its compatible request.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """{"status":"completed","output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"好"}]}]}""") };
        }));
        var unsupported = new ModelChoice("pro", "pro", new JsonObject
        {
            ["model"] = "gpt-5.2-pro", ["apiType"] = ModelChoice.Responses, ["endpoint"] = "https://api.openai.com/v1/responses"
        });
        var diagnostic = "";
        var compatibleWriter = new TextModelClient(compatibleHttp, report: line => diagnostic += line);
        Check(await compatibleWriter.WriteAsync(unsupported, "只答好") == "好" && diagnostic.Contains("未确认支持"),
            "Unsupported effort must be reported without breaking an existing model.");

        const string complete = """{"status":"completed","output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"好"}]}]}""";
        var attempts = new List<JsonObject>();
        var initialMatch = Guid.NewGuid();
        var nextMatch = Guid.NewGuid();
        var activeMatch = initialMatch;
        var billedMatches = new List<Guid?>();
        using var fallbackHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync()).AsObject();
            attempts.Add(body);
            if (body["reasoning"] != null)
            {
                activeMatch = nextMatch;
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(
                    """{"error":{"code":"unsupported_parameter","message":"Unsupported parameter 'reasoning'."}}""") };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(complete) };
        }));
        var alias = new ModelChoice("alias", "alias", new JsonObject
        {
            ["model"] = "proxied-test-alias", ["apiType"] = ModelChoice.Responses, ["endpoint"] = "https://proxy.example.invalid/responses"
        });
        var fallbackWriter = new TextModelClient(fallbackHttp, (explicitMatch, _, matchId) =>
        {
            var owner = explicitMatch ? matchId : activeMatch;
            billedMatches.Add(owner);
            return new RecordTextDispatch(Guid.NewGuid(), () => (_, _, _, _, _) => { }, _ => { }, owner);
        });
        Check(await fallbackWriter.WriteAsync(alias, "同一份指令") == "好" &&
            await fallbackWriter.WriteAsync(alias, "下一次指令") == "好" && attempts.Count == 3 &&
            (string)attempts[0]["reasoning"]?["effort"] == "none" && attempts[1]["reasoning"] == null && attempts[2]["reasoning"] == null,
            "An explicit refusal to turn off thinking must retry once and remember the compatible path.");
        attempts[0].Remove("reasoning");
        Check(JsonNode.DeepEquals(attempts[0], attempts[1]), "The compatibility retry must preserve the complete request apart from thinking.");
        Check(billedMatches.SequenceEqual(new Guid?[] { initialMatch, initialMatch, nextMatch }),
            "A retry must belong to the same match even if the game advances.");

        var backgroundRequests = 0;
        using var compatibleBackground = new HttpClient(new TestHttpHandler(async request =>
        {
            backgroundRequests++;
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            Check(body["reasoning"] == null, "Background preparation must reuse the writer's compatibility result.");
            var result = """{"players":[],"teams":[],"competitions":[],"general":[],"byPlayer":{}}""";
            var envelope = new { status = "completed", output = new[] { new { type = "message", role = "assistant", status = "completed",
                content = new[] { new { type = "output_text", text = result } } } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(envelope)) };
        }));
        await new BackgroundSearchClient(compatibleBackground).Organize(
            BackgroundScope.For(null, "2026-12-06", Array.Empty<MatchPlayer>(), null), Array.Empty<LibraryEntry>(),
            new BackgroundSearchSettings(alias.Model, "test", "https://PROXY.example.invalid:443/responses", ModelChoice.Responses),
            DateTime.UtcNow, _ => { }, CancellationToken.None);
        Check(backgroundRequests == 1, "Equivalent gateway addresses must share the compatibility result.");
        var lowChoice = new ModelChoice(alias.Id, alias.Name, new JsonObject
        {
            ["endpoint"] = alias.Endpoint, ["model"] = alias.Model, ["apiType"] = alias.ApiType
        }, "LOW");
        using var lowHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            Check((string)body["reasoning"]?["effort"] == "low", "A cached rejection of OFF discarded an explicit LOW.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(complete) };
        }));
        Check(await new TextModelClient(lowHttp).WriteAsync(lowChoice, "同一份指令") == "好",
            "An explicit LOW must be sent after the same service rejected OFF.");
        using var badRequest = new HttpResponseMessage(HttpStatusCode.BadRequest);
        foreach (var (field, code, message, expected) in new[]
        {
            ("thinking", "unknown_parameter", "Unknown parameter: 'thinking'.", true),
            ("thinking", "unsupported_parameter", "Unsupported parameter 'thinking'.", true),
            ("thinking", "unsupported_parameter", "Unsupported parameter: 'thinking-tool'.", false),
            ("reasoning", "unsupported_value", "Unsupported value: 'none' is not supported.", false)
        })
        {
            using var error = JsonDocument.Parse(JsonSerializer.Serialize(new { error = new { code, message } }));
            Check(TextModelClient.RejectsReasoningSetting(badRequest, error.RootElement, field) == expected,
                $"Only a rejection that names the exact sent field should retry: {message}");
        }

        foreach (var (status, parameter, message) in new[]
        {
            (HttpStatusCode.BadRequest, "input", "Unsupported parameter reasoning.effort none."),
            (HttpStatusCode.TooManyRequests, "reasoning.effort", "Unsupported parameter reasoning.effort none."),
            (HttpStatusCode.BadRequest, (string)null, "Unsupported parameter: tools. Supported parameters include reasoning_effort (none, low)."),
            (HttpStatusCode.BadRequest, (string)null, "Unsupported parameter: thinking_tool."),
            (HttpStatusCode.BadRequest, "thinking", "Unsupported parameter: thinking.")
        })
        {
            var rejectedCount = 0;
            using var rejectedHttp = new HttpClient(new TestHttpHandler(_ =>
            {
                rejectedCount++;
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(
                    JsonSerializer.Serialize(new { error = new { param = parameter, code = "unsupported_parameter", message } })) });
            }));
            var other = new ModelChoice("other", "other", new JsonObject
            {
                ["model"] = "another-test-model", ["apiType"] = ModelChoice.Responses, ["endpoint"] = "https://other.example.invalid/responses"
            });
            try
            {
                await new TextModelClient(rejectedHttp).WriteAsync(other, "只答好");
                throw new Exception("An unrelated rejection was unexpectedly accepted.");
            }
            catch (TextModelRejection error)
            {
                Check(error.StatusCode == status && rejectedCount == 1, "An unrelated failure must not trigger a second request.");
            }
        }
    }

    private static void CheckPersonalVoiceSaving(string path)
    {
        File.WriteAllText(path, """
            {"activeVoiceProfile":"v","voiceProfiles":[{"id":"v","voice":"S_saved","apiKey":"test","voiceDisplayName":"比赛解说"}]}
            """);
        var config = PluginConfiguration.Load(path);
        var draft = PluginConfiguration.EditServices(config);
        Check((string)draft["personalVoices"]?["S_saved"]?["name"] == "比赛解说" &&
            (bool?)draft["personalVoices"]?["S_saved"]?["favorite"] == true,
            "An already configured cloned voice should migrate into My Voices under its saved name.");
        var favorites = draft["personalVoices"].AsObject();
        PluginConfiguration.RemovePersonalVoice(draft, PluginConfiguration.EditServices(config), "S_saved");
        PluginConfiguration.AddPersonalVoice(draft, " S_new ");
        PluginConfiguration.AddPersonalVoice(draft, "two words");
        PluginConfiguration.AddPersonalVoice(draft, "S_new");
        PluginConfiguration.AddPersonalVoice(draft, "official_sample", official: true);
        PluginConfiguration.AddPersonalVoice(draft, "S_undo");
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
        PluginConfiguration.AddPersonalVoice(draft, "S_saved");
        PluginConfiguration.AddPersonalVoice(draft, "S_unknown");
        config = config.SaveSettings(path, draft, saveServices: true);
        favorites = PluginConfiguration.EditServices(config)["personalVoices"].AsObject();
        Check((string)favorites["S_saved"]["name"] == "比赛解说" && (string)favorites["S_unknown"]["name"] == "S_unknown",
            "A favorite must use a previously saved name or its pasted ID without a project lookup.");

        draft = PluginConfiguration.EditServices(config);
        PluginConfiguration.RemovePersonalVoice(draft, PluginConfiguration.EditServices(config), "S_new");
        config = config.SaveSettings(path, draft, saveServices: true);
        favorites = PluginConfiguration.EditServices(config)["personalVoices"].AsObject();
        Check((bool?)favorites["S_new"]?["favorite"] == false,
            "Removing a saved ID-only favorite must survive a reload.");

        File.WriteAllText(path, """{"schemaVersion":1}""");
        config = PluginConfiguration.Load(path);
        draft = PluginConfiguration.EditServices(config);
        draft["personalVoices"]["S_new"] = new JsonObject { ["name"] = "S_new", ["favorite"] = true };
        config = config.SaveSettings(path, draft, saveServices: true);
        Check(config.SelectedVoice == null && config.SelectedTextModel == null &&
            (bool)PluginConfiguration.EditServices(PluginConfiguration.Load(path))["personalVoices"]["S_new"]["favorite"],
            "Saving favorites must not require or activate unrelated services on first setup.");
    }

    private static void CheckConfigurationPersistence(string path, PluginConfiguration first)
    {
        var old = first.Edit();
        old["schemaVersion"] = 1;
        old["libraryStyle"] = "仍可用的旧录音风格";
        old["starterLibraryKey"] = new string('a', 64);
        old["textModels"][0]["endpoint"] = "http://localhost/write";
        old["textModels"][0]["model"] = "existing-writer";
        old["activeTextModel"] = "text-primary";
        File.WriteAllText(path, old.ToJsonString());
        var migrated = PluginConfiguration.Load(path);
        Check(migrated.LibraryStyle == "仍可用的旧录音风格" && migrated.StarterLibraryKey == new string('a', 64),
            "Migration replaced an explicit recording library.");
        var unchanged = File.ReadAllText(path);
        PluginConfiguration.Load(path);
        Check(File.ReadAllText(path) == unchanged, "A second load rewrote a migrated configuration.");
        var missingVersion = migrated.Edit();
        missingVersion.Remove("schemaVersion");
        missingVersion.Remove("enabled");
        File.WriteAllText(path, missingVersion.ToJsonString());
        RejectConfiguration(path, "schemaVersion", "Missing current version was mistaken for an old configuration.");
        missingVersion.Remove("voiceRebuild");
        File.WriteAllText(path, missingVersion.ToJsonString());
        RejectConfiguration(path, "schemaVersion", "Missing both version and job marker was mistaken for an old configuration.");
        missingVersion["voiceRebuild"] = new JsonObject { ["Style"] = "已有任务" };
        File.WriteAllText(path, missingVersion.ToJsonString());
        RejectConfiguration(path, "schemaVersion", "A current configuration with a pending task was mistaken for an old version.");
        File.WriteAllText(path + ".recovery", unchanged);
        var mixed = migrated.Edit();
        mixed["commentaryStyle"] = "部分写入也可能是合法文字";
        File.WriteAllText(path, mixed.ToJsonString());
        RejectConfiguration(path, "config.json.recovery", "An interrupted write was trusted solely because JSON still parsed.");
        File.WriteAllText(path, "{");
        RejectConfiguration(path, "config.json.recovery", "An interrupted write did not identify the intact recovery file.");
        Check(File.ReadAllText(path + ".recovery") == unchanged, "The recovery contents were changed.");
        File.Move(path + ".recovery", path, overwrite: true);
        Check(PluginConfiguration.Load(path).StarterLibraryKey == migrated.StarterLibraryKey,
            "Restoring the saved configuration must preserve the existing library.");
        var invalid = migrated.Edit();
        invalid["voiceRebuild"] = "not an object";
        File.WriteAllText(path, invalid.ToJsonString());
        RejectConfiguration(path, "voiceRebuild", "An invalid rebuild plan was treated as no plan.");
        invalid["voiceRebuild"] = null;
        invalid["textModels"][0]["modelDisplayName"] = 123;
        File.WriteAllText(path, invalid.ToJsonString());
        RejectConfiguration(path, "textModels[0].modelDisplayName", "A malformed model display name was ignored.");
        invalid["textModels"][0]["modelDisplayName"] = null;
        invalid["textModels"][0]["apiType"] = ModelChoice.AnthropicMessages;
        File.WriteAllText(path, invalid.ToJsonString());
        RejectConfiguration(path, "apiKey", "An active messages model was accepted without credentials.");
        invalid["schemaVersion"] = 4;
        invalid["nameLibraryCapacityMb"] = 200;
        File.WriteAllText(path, invalid.ToJsonString());
        var recoverable = PluginConfiguration.Load(path);
        Check(recoverable.ActiveTextModel == "" && recoverable.TextModels[0].Model == "existing-writer" &&
            recoverable.UpgradeNotice.Contains("apiKey") && recoverable.UpgradeNotice.Contains("nameLibraryCapacityMb"),
            "Migration must preserve incomplete profiles as repairable drafts and explain retired fields.");
    }

    private static void RejectConfiguration(string path, string field, string failure)
    {
        var original = File.ReadAllText(path);
        try { PluginConfiguration.Load(path); }
        catch (InvalidDataException error)
        {
            Check(error.Message.Contains(field) && File.ReadAllText(path) == original, failure);
            return;
        }
        throw new InvalidDataException(failure);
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
        saved = saved.SaveSettings(path, draft, saveServices: true);
        Check(saved.SelectedTextModel == null && saved.TextModels[0].Model == "缺少地址",
            "An incomplete profile may remain a draft while it is explicitly unselected.");
        draft = PluginConfiguration.EditServices(saved);
        draft["activeTextModel"] = "text-primary";
        try { saved.SaveSettings(path, draft, saveServices: true); throw new Exception("Incomplete writer was activated."); }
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
        var otherDraft = PluginConfiguration.EditServices(withoutSelection);
        otherDraft["textModels"][0]["endpoint"] = "http://localhost/write";
        otherDraft["textModels"][0]["model"] = "configured-writer";
        otherDraft["activeTextModel"] = "text-primary";
        var suggested = withoutSelection.SaveSettings(path, otherDraft, saveServices: true);
        Check(suggested.ActiveVoiceProfile == "" && suggested.SelectedTextModel?.Id == "text-primary",
            "Saving a writer must leave an explicitly unselected voice inactive.");
        var voiceDraft = PluginConfiguration.EditServices(suggested);
        voiceDraft["activeVoiceProfile"] = "one";
        Check(suggested.SaveSettings(path, voiceDraft, saveServices: true).ActiveVoiceProfile == "one",
            "An explicit selection must activate the complete voice.");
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
        draft["textModels"].AsArray().Add(JsonNode.Parse("""{"id":"c","name":"另一配置","endpoint":"https://example.invalid/v1/responses","model":"three","apiType":"responses","apiKey":"","modelDisplayName":null}"""));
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
        var requests = 0;
        using var http = new HttpClient(new TestHttpHandler(request =>
        {
            requests++;
            Check(request.Method == HttpMethod.Get && request.RequestUri.Host == "docs.volcengine.com" &&
                !request.Headers.Contains("Authorization"), "The voice list must use only the public catalog.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                <table><tr><th>场景</th><th>音色名称</th><th>voice_type</th></tr>
                <tr><td>场景&#8203;</td><td>音色名称&#8203;</td><td>voice_type&#8203;</td></tr>
                <tr><td>通用</td><td><span>官方音色&#8203;</span></td><td>sample_public_voice&#8203;</td></tr>
                <tr><td>通用</td><td>同一个编号</td><td>sample_public_voice</td></tr></table>
                """) });
        }));
        var result = await VoiceCatalogClient.ReadAsync(http, CancellationToken.None);
        Check(requests == 1 && result.SequenceEqual(new[] { new CatalogVoice("sample_public_voice", "官方音色") }),
            "The public directory must load without account permissions and retain official IDs once.");
        using var denied = new HttpClient(new TestHttpHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        Check((await VoiceCatalogClient.ReadAsync(denied, CancellationToken.None)).Length == 0,
            "An unavailable public directory must leave local favorites usable.");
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
            config.SelectedTextModel.Id == "two" && !config.ExperimentalMatchBackgroundEnabled && config.MatchStreamingBudgetCharacters == 0 &&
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

    private static void CheckVoicePreparationApproval(string path)
    {
        File.WriteAllText(path, """
            {"schemaVersion":5,"enabled":true,"activeVoiceProfile":"a","voiceProfiles":[
                {"id":"a","voice":"old-voice","apiKey":"test"},{"id":"b","voice":"other-voice","apiKey":"test"}]}
            """);
        var library = new string('a', 64);
        var signature = JsonSerializer.Serialize(new[] { DoubaoSpeechClient.Provider, "", DoubaoSpeechClient.Model, "old-voice" });
        var ready = new ReadyStarterProfile(library, BaseVoiceCache.VoiceKey(StarterDrafts.VoiceSignature(signature, library)));
        var config = PluginConfiguration.Load(path, ready);
        Check(!config.RequiresVoiceApproval && config.SelectedVoice.Id == "a",
            "Migration must retain the selected voice and any preparation that is already verified.");
        Check((int)config.Edit()["schemaVersion"] == 6, "The previous format must migrate before requiring the approval field.");
        var oldPath = Path.Combine(Path.GetDirectoryName(path), "old-unapproved-voice.json");
        var beforeUpgrade = config.Edit();
        beforeUpgrade["schemaVersion"] = 4;
        beforeUpgrade.Remove("voicePreparationApproval");
        beforeUpgrade["activeVoiceProfile"] = "b";
        File.WriteAllText(oldPath, beforeUpgrade.ToJsonString());
        Check(PluginConfiguration.Load(oldPath, ready).RequiresVoiceApproval,
            "An enabled older file may still select a different voice from the last verified library.");
        beforeUpgrade["activeVoiceProfile"] = "a";
        beforeUpgrade["enabled"] = false;
        File.WriteAllText(oldPath, beforeUpgrade.ToJsonString());
        Check(PluginConfiguration.Load(oldPath, ready).RequiresVoiceApproval,
            "A disabled old config is not implicit authorization to prepare more recordings.");
        var document = config.Edit();
        document["enabled"] = false;
        document["activeVoiceProfile"] = "b";
        File.WriteAllText(path, document.ToJsonString());
        config = PluginConfiguration.Load(path);
        document = config.Edit();
        document["enabled"] = true;
        File.WriteAllText(path, document.ToJsonString());
        config = PluginConfiguration.Load(path);
        Check(config.RequiresVoiceApproval && config.SelectedVoice.Id == "b",
            "Hand editing the voice while disabled must not authorize paid preparation after enabling.");
        config.SaveSettings(path, PluginConfiguration.EditServices(config), saveServices: true,
            approveVoicePreparation: true);
        Check(!PluginConfiguration.Load(path).RequiresVoiceApproval,
            "Explicit approval for this voice must survive a restart.");

        var initialPath = Path.Combine(Path.GetDirectoryName(path), "first-voice.json");
        var fresh = PluginConfiguration.Load(initialPath).Edit();
        fresh["voiceProfiles"][0]["voice"] = "first-voice";
        fresh["voiceProfiles"][0]["apiKey"] = "test";
        fresh["activeVoiceProfile"] = "voice-primary";
        File.WriteAllText(initialPath, fresh.ToJsonString());
        Check(!PluginConfiguration.Load(initialPath).RequiresVoiceApproval,
            "First-time manual setup while enabled must still allow initialization.");
        File.WriteAllText(initialPath, fresh.ToJsonString());
        Check(PluginConfiguration.Load(initialPath, ready).RequiresVoiceApproval,
            "Recreating the config must not automatically approve a voice different from the verified recording library.");
    }

    private static async Task CheckRebuildConfirmation(string path)
    {
        File.WriteAllText(path, """{"activeTextModel":"a","textModels":[{"id":"a","endpoint":"https://example.invalid/v1/responses","model":"one","apiType":"responses","apiKey":"private-test"}],"activeVoiceProfile":"v","voiceProfiles":[{"id":"v","voice":"v1","apiKey":"sample"}]}""");
        var config = PluginConfiguration.Load(path);
        var originalKey = config.StarterLibraryKey;
        var draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第一种风格。";
        config = config.SaveSettings(path, draft, saveServices: false);
        Check(config.Edit()["voiceRebuild"] == null, "Saving only the style must not schedule a rebuild.");
        draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第二种风格。";
        draft["smartCommentaryEnabled"] = false;
        var reopened = PluginConfiguration.EditServices(config, draft);
        Check((bool)reopened["smartCommentaryEnabled"] == false && (string)reopened["commentaryStyle"] == "第二种风格。",
            "Reopening during rebuild confirmation should display the pending settings.");
        reopened["smartCommentaryEnabled"] = true;
        Check(!(bool)draft["smartCommentaryEnabled"], "Later edits must not mutate the approved switch.");
        var plan = VoiceRebuildPlan.Create("第二种风格。", config.SelectedTextModel, config.SelectedVoice,
            new[] { new RebuildRecording(new BaseVoiceLine(CommentaryScene.Goal, "旧词。", "goal", "自然"), true) });
        config.SaveSettings(path, draft, saveServices: false, rebuild: plan);
        config = PluginConfiguration.Load(path);
        Check(!config.SmartCommentaryEnabled, "Confirming a rebuild must also save the switch.");
        Check(config.BackgroundSearch == null && config.SelectedTextModel != null && config.SelectedVoice != null,
            "Turning off smart commentary must suspend search without losing the fixed commentary models.");
        var savedPlan = config.Edit()["voiceRebuild"]?.Deserialize<VoiceRebuildPlan>();
        var completedInput = File.ReadAllText(path);
        File.WriteAllText(path, "{");
        try { config.FinishVoiceRebuild(path, plan); throw new Exception("A broken settings file was overwritten."); }
        catch (InvalidDataException)
        {
            Check(File.ReadAllText(path) == "{" && config.VoiceRebuild?.Key == plan.Key,
                "A failed finish must keep the existing job and edited file.");
        }
        File.WriteAllText(path, completedInput);
        Check(savedPlan != null && savedPlan.Key == plan.Key && savedPlan.Additional.Length == 1 &&
            config.StarterLibraryKey == originalKey && config.CommentaryStyle == plan.Style,
            "A confirmed rebuild must persist once and leave the old library active until it is ready.");
        var originalPlanFile = File.ReadAllText(path);
        var changedStyle = config.Edit();
        changedStyle["commentaryStyle"] = "手动更新了风格。";
        File.WriteAllText(path, changedStyle.ToJsonString());
        var stale = PluginConfiguration.Load(path);
        try { stale.FinishVoiceRebuild(path, plan); throw new Exception("The completed old-style job replaced the live library after a hand edit."); }
        catch (InvalidDataException)
        {
            Check(stale.VoiceRebuild?.Key == plan.Key && stale.StarterLibraryKey == originalKey,
                "An inapplicable plan must retain its progress and leave the working recording library intact.");
        }
        changedStyle = stale.Edit();
        changedStyle["commentaryStyle"] = plan.Style;
        stale = stale.SaveSettings(path, changedStyle, saveServices: false);
        Check(stale.ApplicableVoiceRebuild == null && stale.VoiceRebuild?.Key == plan.Key,
            "A normal save of the earlier style must not restart a paused paid job.");
        File.WriteAllText(path, originalPlanFile);
        config = PluginConfiguration.Load(path);
        var reuseKey = new string('b', 64);
        var reused = config.SaveSettings(path, config.Edit(), saveServices: false, reuseLibraryKey: reuseKey);
        Check(reused.ApplicableVoiceRebuild == null && reused.VoiceRebuild?.Key == plan.Key && reused.StarterLibraryKey == reuseKey,
            "Selecting a complete library must not launch an older paying job for a different library.");
        File.WriteAllText(path, originalPlanFile);
        config = PluginConfiguration.Load(path);
        var root = Path.GetDirectoryName(path);
        var legacyConfig = config.Edit();
        legacyConfig["schemaVersion"] = 4;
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
        var reopenedLibrary = VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, current: null, lastReady: null);
        Check(reopenedLibrary is { Complete: true } && reopenedLibrary.Key == plan.Key,
            "A previously completed style and voice must be discoverable after reopening without the active library pointer.");
        var missingLine = new StarterDrafts(starters, plan.Key).Ordinary.First(line => line.Position != "goal");
        var voiceDirectory = Path.Combine(root, "rebuild-audio", BaseVoiceCache.VoiceKey(signature));
        var missingFile = Path.Combine(voiceDirectory, cache.PrepareRebuildStarter(signature, missingLine,
            (_, _) => throw new Exception("An existing clip was requested again."), default).GetAwaiter().GetResult());
        File.Delete(missingFile);
        var partial = VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, current: null, lastReady: null);
        Check(partial is { Complete: false } && partial.Key == plan.Key, "A partial library must retain its original key.");
        var beforeRepair = synthCount;
        await VoiceRebuildRun.PrepareAsync(plan, starters, cache, voice, Write, Synthesize, default);
        Check(synthCount == beforeRepair + 1 && writeCount == fixedWriting + 1,
            "A missing clip must be repaired with one synthesis and no writing.");
        var supplement = cache.ReadAdaptive(signature).Single();
        var supplementFile = Path.Combine(voiceDirectory, supplement.Recording.Name);
        var supplementIndex = Directory.GetFiles(voiceDirectory, supplement.Recording.Name + "*.json").Single();
        File.Delete(supplementIndex);
        Check(VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null) is { Complete: true } &&
            File.Exists(supplementIndex), "A valid supplement with a lost index must be recognized and restored without synthesizing.");
        File.WriteAllText(supplementFile, "corrupted sound");
        var brokenSupplement = VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null);
        Check(brokenSupplement is { Complete: false }, "A damaged supplemental clip must not count as complete.");
        beforeRepair = synthCount;
        await VoiceRebuildRun.PrepareAsync(plan, starters, cache, voice, Write, Synthesize, default);
        Check(synthCount == beforeRepair + 1 && writeCount == fixedWriting + 1 && cache.ReadAdaptive(signature).Count == 1,
            "Repairing a damaged supplemental clip must synthesize only that clip and reuse its text.");
        var rotatedLine = supplement.Line with { Text = "轮换后应当只补这一条。" };
        var rotatedAudio = await cache.PrepareAdaptiveAudio(rotatedLine, Synthesize, default);
        var rotation = cache.TryCommitAdaptive(signature, rotatedAudio, supplement.Recording.Name, default,
            supplement.Recording.SupersededStarter);
        var rotationPath = Path.Combine(voiceDirectory, rotation.Name);
        File.WriteAllBytes(rotationPath, new byte[rotatedAudio.Bytes.Length]);
        cache.SetGeneralCapacity(Directory.EnumerateFiles(Path.Combine(root, "rebuild-audio"), "*.wav", SearchOption.AllDirectories)
            .Sum(file => new FileInfo(file).Length));
        var missingRotation = VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null);
        Check(missingRotation is { Complete: false } && missingRotation.Repair.Single().Line == rotatedLine,
            "A damaged rotation must be repaired in place, without bringing back the retired take.");
        beforeRepair = synthCount;
        await VoiceRebuildRun.PrepareAsync(plan with { Repair = missingRotation.Repair },
            starters, cache, voice, Write, Synthesize, default);
        Check(synthCount == beforeRepair + 1 && writeCount == fixedWriting + 1 &&
            cache.ReadAdaptive(signature).Single().Line == rotatedLine &&
            VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null) is { Complete: true },
            "Repair must reuse the corrupt file's capacity, keep retirement history, and make exactly one speech request.");
        File.Delete(rotationPath);
        var absentRotation = VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null);
        Check(absentRotation is { Complete: false } && absentRotation.Repair.Single().Line == rotatedLine,
            "A missing rotation WAV with its index still present must keep the same repair target.");
        beforeRepair = synthCount;
        await VoiceRebuildRun.PrepareAsync(plan with { Repair = absentRotation.Repair },
            starters, cache, voice, Write, Synthesize, default);
        Check(synthCount == beforeRepair + 1 && writeCount == fixedWriting + 1 &&
            VoiceLibraryReuse.Find(starters, cache, writer, voice, plan.Style, null, null) is { Complete: true },
            "Repair of a wholly missing WAV must retain the retirement history on subsequent lookups.");
        Check(VoiceLibraryReuse.Find(starters, cache, writer, voice, "另一种风格。", null, null) == null,
            "Another style must not select this library.");

        draft = PluginConfiguration.EditServices(config);
        draft["commentaryStyle"] = "第三种风格。";
        var next = VoiceRebuildPlan.Create("第三种风格。", config.SelectedTextModel, config.SelectedVoice, Array.Empty<RebuildRecording>());
        config = config.SaveSettings(path, draft, saveServices: false, rebuild: next);
        draft = PluginConfiguration.EditServices(config);
        draft["textModels"][0]["model"] = "replacement-model";
        config = config.SaveSettings(path, draft, saveServices: true);
        Check(config.ApplicableVoiceRebuild == null && config.VoiceRebuild?.Key == next.Key && config.StarterLibraryKey == plan.Key,
            "Changing the writing model must pause the accepted job without losing progress or removing the old library.");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidDataException(message);
    }
}
