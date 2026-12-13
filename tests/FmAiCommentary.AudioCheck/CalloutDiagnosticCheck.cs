using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class CalloutDiagnosticCheck
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("fm-callout-report-");
        try
        {
            var match = Guid.NewGuid();
            var log = new PlaybackLog(Path.Combine(folder.FullName, "probe.log"), _ => { }, wholeMatches: true);
            await CheckRecalculation(log, folder.FullName);
            void Note(string kind, object data) => log.EnqueueEvidence(match, 3, kind, data);
            var ledger = new UsageLedger(Path.Combine(folder.FullName, "usage"));
            Note("match-start", new { selectionSeed = 1, openingObserved = true, fixture = 100, usageMatch = ledger.MatchForFixture(100) });
            var diagnostics = new MatchDiagnostics(log, match, 100, ledger.MatchForFixture(100));
            diagnostics.ObserveUsageMatch(3, 100, ledger);
            ledger.ObserveMatch(100, 1, 0, 0, MatchMode.Highlights, true, false);
            var streamingOwner = ledger.MatchForFixture(100);
            diagnostics.ObserveUsageMatch(3, 100, ledger);
            diagnostics.ObserveUsageMatch(3, 100, ledger);
            Note("callout", new { cue = 1, id = 45, role = "Scorer", team = "Home", bypass = true });
            Note("cue", new { cue = 1, action = "开播失败", scene = "Goal", detail = "无法创建录音" });
            foreach (var cue in new[] { 1, 2, 3 })
                Note("callout", new { cue, id = 45, name = "小林", role = "Scorer", team = "Home",
                    reason = cue == 2 ? "间隔未到" : null, bypass = true });
            Note("fixed-audio", new { cue = 1, nameText = "小林！" });
            Note("fixed-audio", new { cue = 3, nameText = "小林！" });
            Note("audible", new { cue = 1, observed = true });
            Note("audible", new { cue = 3, observed = false });
            Note("body-audible", new { cue = 1 });
            Note("cue", new { cue = 1, action = "入队", scene = "Goal" });
            Note("cue", new { cue = 2, action = "入队", scene = "Goal" });
            Note("cue", new { cue = 5, action = "开播", scene = "Goal" });
            Note("cue", new { cue = 5, action = "结束", scene = "Goal", naturalEnd = false });
            Note("repair", new { cue = 1, stage = "登记", position = "goal" });
            diagnostics.Add(3, "rotation", new RotationReview("goal", ReplayRecordingIdentity.For("goal.wav"), 6, 6, 1, "计划换新"));
            var count = new PlaybackRepetition { CrossMatchWindow = 1 };
            var body = new RecordingSelection(new Recording("hidden-goal.wav", null, text: "好球！"), "goal");
            count.Played(body, CommentaryScene.Goal);
            diagnostics.BodyUsage(3, 1, "正文开播", body, count);
            diagnostics.InventoryJob(3, "goal", true, "完成", body.Clip);
            Note("repair", new { cue = 1, stage = "失败", position = "goal" });
            Note("repair", new { cue = 1, stage = "完成", position = "goal", line = "new-clip" });
            Note("fixed-audio", new { cue = 5, line = "new-clip" });
            Note("fixed-audio", new { cue = 6, line = "new-clip" });
            Note("body-audible", new { cue = 6 });
            Note("cue", new { cue = 1, action = "开播", scene = "Goal" });
            Note("cue", new { cue = 1, action = "结束", scene = "Goal", naturalEnd = true });
            Note("cue", new { cue = 4, action = "开播", originalCue = 1, scene = "TacticalAnalysis" });
            Note("audible", new { cue = 4, observed = true });
            var missed = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 420, 1)
                { Actor = new CalloutActor(45, "Home", CalloutRole.Scorer, 6, "EventGoalScored"), DiagnosticId = 101 };
            diagnostics.Skipped(3, missed, new[] { new MatchPlayer(45, "Home", "林某", "小林") }, "过期");
            diagnostics.Skipped(3, missed, new[] { new MatchPlayer(45, "Home", "林某", "小林") }, "过期");
            var profile = new ModelChoice("mock", "写词", new JsonObject
            {
                ["endpoint"] = "https://example.invalid/chat/completions", ["model"] = "sample-model", ["apiKey"] = "fixture-private-key"
            });
            var local = new System.Collections.Generic.List<string>();
            const string broken = "  {\r\n\t\"text\":\"坏文稿\\n\\\"举例\\\"\\u3002\"  ";
            using (var malformed = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage
            {
                Content = new StringContent(JsonSerializer.Serialize(new { privateField = "never-export",
                    choices = new[] { new { message = new { content = broken } } } }))
            }))))
            {
                try
                {
                    await AdaptiveLineWriter.WriteAsync(new TextModelClient(malformed, ledger.BeginText, line => { local.Add(line); log.Enqueue(line); }),
                        profile, CommentaryScene.Goal, "goal", default);
                    throw new Exception("Expected an invalid draft.");
                }
                catch (InvalidDataException) { }
                using (diagnostics.Begin(3.5))
                {
                    try
                    {
                        await AdaptiveLineWriter.WriteAsync(new TextModelClient(malformed, ledger.BeginText),
                            profile, CommentaryScene.Goal, "goal", default);
                        throw new Exception("Expected an invalid draft.");
                    }
                    catch (InvalidDataException) { }
                }
                await ledger.FlushAsync();
                var evidence = string.Join("", local);
                if (!evidence.Contains("格式") || !evidence.Contains("goal") ||
                    !evidence.Contains("sample-model") || evidence.Contains("never-export") || evidence.Contains("fixture-private-key"))
                    throw new InvalidDataException("Keep malformed model content and failure context in local diagnostics only.");
            }
            using (var rejected = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)
                { Content = new StringContent("""{"error":"never-export"}""") }))))
            {
                local.Clear();
                try
                {
                    await AdaptiveLineWriter.WriteAsync(new TextModelClient(rejected, ledger.BeginText, local.Add), profile,
                        new[] { new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 1, null, Initial: true) }, default);
                    throw new Exception("Expected a rejected request.");
                }
                catch (TextModelRejection) { }
                await ledger.FlushAsync();
                if (!local.Any(e => e.Contains("首次打底") && e.Contains("goal") && e.Contains("401")) ||
                    local.Any(e => e.Contains("never-export") || e.Contains("fixture-private-key")))
                    throw new InvalidDataException("Report the service status and task without private response data.");
            }
            var voice = new ModelChoice("mock", "配音", new JsonObject
            {
                ["provider"] = "doubao-voice", ["model"] = DoubaoSpeechClient.Model, ["voice"] = "S_Test",
                ["apiKey"] = "fixture-private-key"
            });
            using var http = new HttpClient(new TestHttpHandler(request => Task.FromResult(new HttpResponseMessage
            {
                Content = new StringContent(request.RequestUri.Host == "example.invalid"
                    ? """{"usage":{"prompt_tokens":21,"completion_tokens":7},"choices":[{"message":{"content":"回答"}}]}"""
                    : """
                      {"event":"audio","audio":"AIA="}
                      {"event":"final","is_final":true,"reason":"TTS_STREAM_FINAL_REASON_CLOSED"}
                      """)
            })));
            using (diagnostics.Begin(4, 4))
            {
                var writer = new TextModelClient(http, ledger.BeginText);
                await writer.WriteAsync(profile, "完整写词指令", matchId: streamingOwner);
                await writer.WriteAsync(profile, "其他比赛", matchId: Guid.NewGuid());
                await new DoubaoSpeechClient(http, prepareUsage: ledger.BeginSpeech)
                    .SynthesizeAsync(voice, "场外", default, purpose: SpeechPurpose.Starter);
                await writer.WriteAsync(profile, "完整写词指令", matchId: streamingOwner);
                await new DoubaoSpeechClient(http, prepareUsage: ledger.BeginSpeech)
                    .SynthesizeAsync(voice, "小林！", default, purpose: SpeechPurpose.PlayerName, matchId: streamingOwner);
            }
            await ledger.FlushAsync();
            using (diagnostics.Begin(4.5, 5))
                await new DoubaoSpeechClient(http, prepareUsage: ledger.BeginSpeech)
                    .SynthesizeAsync(voice, "这脚球！", default, audioChunk: _ => { });
            await ledger.FlushAsync();
            var settings = new PromptSettingsFile(folder.FullName, null);
            var configFile = Path.Combine(folder.FullName, "prompts.json");
            var initial = File.ReadAllText(configFile);
            settings.Attach(diagnostics, 5);
            File.WriteAllText(configFile, JsonSerializer.Serialize(PromptSettings.Defaults with { 普通战术分析 = "变更" }));
            settings.Read();
            File.WriteAllText(configFile, "{");
            settings.Read();
            File.WriteAllText(configFile, initial);
            settings.Read();
            var cache = new BaseVoiceCache(Path.Combine(folder.FullName, "names"), TimeSpan.Zero, prompts: settings);
            using var draftHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[]
                {
                    new { message = new { content = """{"text":"{球员}射门！","direction":"现场","parameters":{}}""" } }
                } }))
            })));
            BaseVoiceLine draft;
            Guid? draftRequest;
            using (var writing = diagnostics.Begin(5, 8, position: "goal"))
            {
                draft = await AdaptiveLineWriter.WriteAsync(new TextModelClient(draftHttp, ledger.BeginText),
                    profile, CommentaryScene.Goal, "goal", default, matchId: streamingOwner);
                draftRequest = writing.LastRequest;
                try
                {
                    await cache.PrepareAdaptiveAudio(draft, (_, _) => throw new IOException("failed voice"), default);
                    throw new InvalidDataException("Expected the first voice attempt to fail.");
                }
                catch (IOException error) when (error.Message == "failed voice") { }
            }
            using (diagnostics.Begin(5.5, 8, position: "goal"))
            {
                var retry = await cache.PrepareAdaptiveAudio(draft,
                    (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 60 }), 24000)), default);
                if (draftRequest == null || retry.Prompt?.WritingRequest != draftRequest)
                    throw new InvalidDataException("Voice retries must retain the request that wrote the draft.");
            }
            using (diagnostics.Begin(5.55, 8, position: "goal"))
            {
                var request = new MissingRecording("fixture", draft.Scene, draft.Position, 1);
                try
                {
                    await AdaptiveRecordingRun.WriteAsync(cache, "fixture", request, (_, _, _) => Task.FromResult(draft),
                        default, new[] { draft.Text }, null);
                    throw new Exception("Expected a duplicate.");
                }
                catch (InvalidDataException) { }
                var audio = await cache.PrepareAdaptiveAudio(draft,
                    (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 60 }), 24000)), default);
                cache.TryCommitAdaptive("fixture", audio, null, default);
                try
                {
                    cache.TryCommitAdaptive("fixture", audio, null, default);
                    throw new Exception("Expected a duplicate file.");
                }
                catch (InvalidDataException) { }
            }
            const string mixed = """
                [{"taskId":"01","text":"{球员}射门！","direction":"现场","parameters":{}},
                 {"taskId":"01","text":"{球员}射门！","direction":"现场","parameters":{}},
                 {"taskId":"02","text":"射门！","direction":"现场","parameters":{}},
                 {"taskId":"02","text":"{球员}射门！","direction":"现场","parameters":{"speed":4}},
                 {"taskId":"02","text":"{球员}射门！","parameters":{}},
                 {"taskId":"03"}]
                """;
            var privateModel = new ModelChoice("mock", "写词", new JsonObject
            {
                ["endpoint"] = profile.Endpoint, ["model"] = "mock-" + profile.ApiKey, ["apiKey"] = profile.ApiKey
            });
            using (var batch = new HttpClient(new TestHttpHandler(async request =>
            {
                if (JsonNode.Parse(await request.Content.ReadAsStringAsync())["model"].GetValue<string>() != privateModel.Model)
                    throw new InvalidDataException("Hiding the diagnostic model must not modify the request.");
                return new HttpResponseMessage
                { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = mixed } } } })) };
            })))
            using (diagnostics.Begin(5.6))
            {
                var results = await AdaptiveLineWriter.WriteAsync(new TextModelClient(batch, ledger.BeginText, log.Enqueue), privateModel,
                    new[] { new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 2, null),
                        new AdaptiveWritingTask(CommentaryScene.Woodwork, "woodwork/bar", 1, null) }, default);
                if (results[0].Length != 1 || results[1].Length != 0)
                    throw new InvalidDataException("Keep valid items from the same batch.");
            }
            var player = new MatchPlayer(45, "Home", "小林") { KnownRealPlayer = true };
            using (diagnostics.Begin(5, player: 45))
            {
                var name = await cache.PrepareCallout(voice.VoiceSignature, player, match,
                    (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 60 }), 24000)), default);
                var reused = await cache.PrepareCallout(voice.VoiceSignature, player, match,
                    (_, _) => throw new InvalidOperationException("Do not synthesize a reused name."), default);
                if (name.Prompt?.Version != PromptSettings.Defaults.Version || reused.Prompt != name.Prompt)
                    throw new InvalidDataException("An old clip must retain its own recording settings after cache reload.");
            }
            var incoming = new[] { player, new MatchPlayer(46, "Home", "小王"), new MatchPlayer(47, "Home", "小张") };
            var attempts = 0;
            var calls = new PlayerCallouts(cache,
                (_, _, _, _) => System.Threading.Interlocked.Increment(ref attempts) == 2 ? throw new InvalidDataException("fixture-private-key") :
                    Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 60 }), 24000)), null);
            calls.Observe(new MatchSnapshot(600, 0, 0, MatchMode.Highlights, new[]
            {
                new MatchSignal(5, 600, "EventSubstitution", team: "Home", incomingPlayers: incoming)
            }), incoming, voice, match, match, diagnostics, 6);
            await calls.Completion;
            RecordTextCompletion late;
            using (diagnostics.Begin(7, 7))
            {
                var dispatch = ledger.BeginText(true, "sample-model", streamingOwner);
                late = dispatch.Sent();
                MatchDiagnostics.Current.Request(dispatch.Id, streamingOwner, "写词", "sample-model", new[] { "完整写词指令" }, null);
            }
            diagnostics.Register(8, missed, "late", CalloutRole.Scorer, true);
            diagnostics.Register(8, missed, "cancel", CalloutRole.Scorer, true);
            diagnostics.Repair(8, "cancel", "开始");
            diagnostics.Repair(8, "cancel", "取消");
            diagnostics.Repair(8, "late", "开始");
            using (diagnostics.Begin(8, missed.DiagnosticId, position: "late"))
                log.FinishMatch(match, 10, true, "完成");
            late(3, 2);
            await ledger.FlushAsync();
            diagnostics.Repair(10.5, "late", "完成", new Recording("late.wav", null));
            var path = await log.ExportAsync(folder.FullName);
            using var output = new StringWriter();
            if (MatchLogReplayCommand.Run(new[] { path, match.ToString() }, output, TextWriter.Null) != 0)
                throw new InvalidDataException("Failed to read exported match.");
            using var json = JsonDocument.Parse(output.ToString());
            if (!json.RootElement.GetProperty("matches")[0].TryGetProperty("callouts", out var report) ||
                report.Int("eligible") != 4 || report.Int("heard") != 1 || report.Int("bypassed") != 1 ||
                report.Int("followed") != 1 || report.GetProperty("skipped").EnumerateObject().Sum(p => p.Value.GetInt32()) != 3 ||
                report.GetProperty("calls")[3].GetProperty("decision").String("nameSource") != "球衣名")
                throw new InvalidDataException("Count actual name onsets, skipped attempts and audible replies from the exported match.");
            var details = report.GetProperty("details").EnumerateArray();
            var usage = details.Single(e => e.String("kind") == "body-usage").GetProperty("data");
            if (usage.Int("plays") != 1 || usage.Int("matches") != 1 || usage.Int("recent") != 0 ||
                usage.Long("qualifiedOrder") != 1 || usage.String("line") != ReplayRecordingIdentity.For(body.Clip.Name) ||
                details.Single(e => e.String("kind") == "inventory-job").GetProperty("data").String("stage") != "完成")
                throw new InvalidDataException("Report actual body counts, recent order, qualification and publication.");
            var rotation = report.GetProperty("details").EnumerateArray().SingleOrDefault(e => e.String("kind") == "rotation");
            if (rotation.ValueKind != JsonValueKind.Object || rotation.GetProperty("data").Int("matches") != 6)
                throw new InvalidDataException("The exported report omitted the renewal decision.");
            var raw = File.ReadAllText(path);
            if (report.Int("generated") != 1 || report.Int("reused") != 1 || report.Int("failed") != 1)
                throw new InvalidDataException("Separate new, reused and failed name recordings in the match report.");
            if (report.Int("queued") != 2 || report.Int("started") != 3 || report.Int("finished") != 1 ||
                report.Int("repairs") != 2 || report.Int("repairFailures") != 1 ||
                report.GetProperty("firstUses")[0].Int("cue") != 6)
                throw new InvalidDataException("Trace repairs through retries to their first audible use and separate opening from completion.");
            if (MatchLogReplay.Read(path).Evidence(match).Last().Kind != "match-end")
                throw new InvalidDataException("Seal the match once the repair result has been recorded.");
            var changes = MatchLogReplay.Read(path).Evidence(match).Where(e => e.Kind == "callout-settings").ToArray();
            if (changes.Length != 4 || changes[1].Data.String("version") != changes[2].Data.String("version") ||
                changes[2].Data.Bool("fallback") != true || changes[0].Data.String("version") != changes[3].Data.String("version"))
                throw new InvalidDataException("The log must retain changes, invalid settings, fallback and restoration.");
            if (report.String("usageMatch") != streamingOwner.ToString() ||
                MatchLogReplay.Read(path).Evidence(match).Count(e => e.Kind == "usage-match") != 1)
                throw new InvalidDataException("Attach the ledger match once after kickoff when it was unknown during the lineup.");
            var speech = MatchLogReplay.Read(path).Evidence(match).Single(e => e.Kind == "request" && e.Data.String("purpose") == "Streaming");
            if (streamingOwner == null || speech.Data.String("usageMatch") != streamingOwner.ToString())
                throw new InvalidDataException("Streaming must use the match selected by the usage ledger.");
            var drafts = report.GetProperty("details").EnumerateArray().Where(e => e.String("kind") == "writing-draft")
                .Select(e => e.GetProperty("data")).ToArray();
            const string prefix = " | 写词文稿：";
            foreach (var source in new[] { Path.Combine(folder.FullName, "probe.log"), path })
            {
                var record = File.ReadLines(source).SingleOrDefault(line => line.Contains(prefix));
                if (record == null || !record.Split(prefix, 2)[1].StartsWith("{") ||
                    JsonNode.Parse(record.Split(prefix, 2)[1])["content"]?.GetValue<string>() != broken ||
                    File.ReadAllText(source).Contains(profile.ApiKey))
                    throw new InvalidDataException("Preserve malformed content exactly in the local log and exported copy.");
            }
            if (!drafts.Any(e => e.String("content") == broken) || raw.Contains("never-export"))
                throw new InvalidDataException("Keep escaped text in the match report without exposing transport data.");
            var duplicates = drafts.Where(e => e.String("request") == draftRequest.ToString() && e.String("stage") == "重复").ToArray();
            if (!duplicates.Any(e => e.String("reason").Contains("已有录音")) || !duplicates.Any(e => e.String("reason").Contains("文件")))
                throw new InvalidDataException("Distinguish duplicate drafts from late file conflicts using the original request.");
            if (raw.Contains(profile.ApiKey))
                throw new InvalidDataException("Hide credentials in both the logged model and request parameters.");
            var batchRequest = drafts.Single(e => e.String("content") == mixed).String("request");
            var items = drafts.Where(e => e.String("request") == batchRequest).ToArray();
            if (batchRequest == null || !items.Any(e => e.String("stage") == "重复" && e.Int("item") == 2) ||
                !items.Any(e => e.String("stage") == "占位符" && e.String("position") == "woodwork/bar") ||
                !items.Any(e => e.String("stage") == "配音参数" && e.String("reason").Contains("speed")) ||
                !items.Any(e => e.String("stage") == "字段" && e.String("reason").Contains("direction")) ||
                !items.Any(e => e.String("stage") == "任务编号" && e.Int("item") == 6))
                throw new InvalidDataException("Trace each rejected batch item to its own reason and the original model content.");
            if (raw.Contains("fixture-private-key") || raw.Contains("example.invalid") ||
                raw.Split("完整写词指令").Length != 2 || report.Int("requests") != 6 || report.Int("input") != 45 ||
                report.Int("output") != 16 || report.Int("characters") != DoubaoSpeechClient.EstimateBillableCharacters("小林！") +
                    DoubaoSpeechClient.EstimateBillableCharacters("这脚球！") ||
                report.GetProperty("estimatedVoiceYuan").GetDecimal() != report.Int("characters") * MatchStreamingBudget.YuanPerCharacter)
                throw new InvalidDataException($"Export deduplicated prompts and actual billed requests without credentials. {raw.Split("完整写词指令").Length} {report.Int("requests")} {report.Int("input")} {report.Int("output")} {report.Int("characters")}");
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckRecalculation(PlaybackLog log, string folder)
    {
        var match = Guid.NewGuid();
        log.EnqueueEvidence(match, 0, "match-start", new { openingObserved = true, selectionSeed = 1 });
        void Decision(int cue, double at, double? interval, bool exceptions, bool selected, bool bypass,
            bool? audible = null, double? onset = null)
        {
            log.EnqueueEvidence(match, at, "callout", new { cue, id = 42, decisionAt = at, scene = "Goal",
                code = "EventGoalScored", candidate = "小林！", interval, exceptions, selected, bypass });
            if (audible.HasValue)
                log.EnqueueEvidence(match, at + 0.3, "audible", new { cue, observed = audible, nameAt = onset });
        }
        Decision(11, 1, 5, false, true, false, false);
        Decision(12, 2, 5, false, true, false, true, 2.2);
        Decision(13, 7.1, 5, false, true, false, false);
        Decision(14, 7.15, 5, true, true, true, false);
        Decision(15, 7.2, 5, false, false, false);
        Decision(16, 8, null, false, true, false, true);
        Decision(17, 9, 5, false, true, false);
        Decision(18, 9.1, 5, false, true, false, true, 9.12);
        Decision(19, 9.5, 5, true, true, true);
        Decision(20, 9.8, 5, false, false, false);
        Decision(21, 10, 5, false, false, false, true, 10.1);
        Decision(22, 10.6, 5, false, false, false);
        log.FinishMatch(match, 11, true, "完成");
        using var output = new StringWriter();
        var path = await log.ExportAsync(folder);
        MatchLogReplayCommand.Run(new[] { path, match.ToString() }, output, TextWriter.Null);
        using var json = JsonDocument.Parse(output.ToString());
        var report = json.RootElement.GetProperty("matches")[0];
        if (!report.GetProperty("replay").TryGetProperty("callouts", out var calls) ||
            calls[1].Bool("expected") != true || calls[2].Bool("expected") != false ||
            calls[3].Bool("expectedBypass") != true || calls[4].Bool("expected") != true ||
            calls[5].Bool("expected") != null || calls[6].Bool("expected") != null ||
            calls[9].Bool("expected") != null || calls[11].Bool("expected") != false ||
            !report.GetProperty("calloutDifferences").EnumerateArray().Select(e => e.Int("cue")).SequenceEqual(new int?[] { 13, 15 }))
            throw new InvalidDataException("Recompute name decisions from audible onsets and recorded rules, with unknowns for missing evidence.");
        File.AppendAllText(path, Environment.NewLine + MatchLogArchive.GapLine(match, 1) + Environment.NewLine);
        var damaged = MatchLogReplay.Read(path);
        if (damaged.IntegrityOf(match).WriteGaps.Length == 0 ||
            damaged.Run(match).Callouts.Any(item => item.Expected.HasValue || item.Different.HasValue))
            throw new InvalidDataException("An unlocated disk write gap makes the callout interval unknown.");
    }
}
