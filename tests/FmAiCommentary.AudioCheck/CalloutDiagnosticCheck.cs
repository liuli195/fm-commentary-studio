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
            void Note(string kind, object data) => log.EnqueueEvidence(match, 3, kind, data);
            Note("match-start", new { selectionSeed = 1, openingObserved = true });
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
            Note("repair", new { cue = 1, stage = "失败", position = "goal" });
            Note("repair", new { cue = 1, stage = "完成", position = "goal", line = "new-clip" });
            Note("fixed-audio", new { cue = 5, line = "new-clip" });
            Note("fixed-audio", new { cue = 6, line = "new-clip" });
            Note("body-audible", new { cue = 6 });
            Note("cue", new { cue = 1, action = "开播", scene = "Goal" });
            Note("cue", new { cue = 1, action = "结束", scene = "Goal", naturalEnd = true });
            Note("cue", new { cue = 4, action = "开播", originalCue = 1, scene = "TacticalAnalysis" });
            Note("audible", new { cue = 4, observed = true });
            var ledger = new UsageLedger(Path.Combine(folder.FullName, "usage"));
            var diagnostics = new MatchDiagnostics(log, match);
            var missed = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 420, 1)
                { Actor = new CalloutActor(45, "Home", CalloutRole.Scorer, 6, "EventGoalScored"), DiagnosticId = 101 };
            diagnostics.Skipped(3, missed, new[] { new MatchPlayer(45, "Home", "林某", "小林") }, "过期");
            diagnostics.Skipped(3, missed, new[] { new MatchPlayer(45, "Home", "林某", "小林") }, "过期");
            var profile = new ModelChoice("mock", "写词", new JsonObject
            {
                ["endpoint"] = "https://example.invalid/chat/completions", ["model"] = "sample-model", ["apiKey"] = "fixture-private-key"
            });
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
                await writer.WriteAsync(profile, "完整写词指令", matchId: match);
                await writer.WriteAsync(profile, "完整写词指令", matchId: match);
                await new DoubaoSpeechClient(http, prepareUsage: ledger.BeginSpeech)
                    .SynthesizeAsync(voice, "小林！", default, purpose: SpeechPurpose.PlayerName, matchId: match);
            }
            await ledger.FlushAsync();
            ledger.ObserveMatch(100, 1, 0, 0, MatchMode.Highlights, true, false);
            var streamingOwner = ledger.MatchForFixture(100);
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
                var dispatch = ledger.BeginText(true, "sample-model", match);
                late = dispatch.Sent();
                MatchDiagnostics.Current.Request(dispatch.Id, match, "写词", "sample-model", new[] { "完整写词指令" }, null);
            }
            log.FinishMatch(match, 10, true, "完成");
            late(3, 2);
            await ledger.FlushAsync();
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
            var raw = File.ReadAllText(path);
            if (report.Int("generated") != 1 || report.Int("reused") != 1 || report.Int("failed") != 1)
                throw new InvalidDataException("Separate new, reused and failed name recordings in the match report.");
            if (report.Int("queued") != 2 || report.Int("started") != 3 || report.Int("finished") != 1 ||
                report.Int("repairs") != 1 || report.Int("repairFailures") != 1 ||
                report.GetProperty("firstUses")[0].Int("cue") != 6)
                throw new InvalidDataException("Trace repairs through retries to their first audible use and separate opening from completion.");
            var changes = MatchLogReplay.Read(path).Evidence(match).Where(e => e.Kind == "callout-settings").ToArray();
            if (changes.Length != 4 || changes[1].Data.String("version") != changes[2].Data.String("version") ||
                changes[2].Data.Bool("fallback") != true || changes[0].Data.String("version") != changes[3].Data.String("version"))
                throw new InvalidDataException("The log must retain changes, invalid settings, fallback and restoration.");
            var speech = MatchLogReplay.Read(path).Evidence(match).Single(e => e.Kind == "request" && e.Data.String("purpose") == "Streaming");
            if (streamingOwner == null || speech.Data.String("usageMatch") != streamingOwner.ToString())
                throw new InvalidDataException("Streaming must use the match selected by the usage ledger.");
            if (raw.Contains("fixture-private-key") || raw.Contains("example.invalid") ||
                raw.Split("完整写词指令").Length != 2 || report.Int("requests") != 5 || report.Int("input") != 45 ||
                report.Int("output") != 16 || report.Int("characters") != DoubaoSpeechClient.EstimateBillableCharacters("小林！") +
                    DoubaoSpeechClient.EstimateBillableCharacters("这脚球！") ||
                report.GetProperty("estimatedVoiceYuan").GetDecimal() != report.Int("characters") * MatchStreamingBudget.YuanPerCharacter)
                throw new InvalidDataException($"Export deduplicated prompts and actual billed requests without credentials. {raw.Split("完整写词指令").Length} {report.Int("requests")} {report.Int("input")} {report.Int("output")} {report.Int("characters")}");
        }
        finally { folder.Delete(true); }
    }
}
