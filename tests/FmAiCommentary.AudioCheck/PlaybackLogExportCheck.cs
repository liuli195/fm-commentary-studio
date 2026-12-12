using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class PlaybackLogExportCheck
{
    internal static async Task Run()
    {
        Check(PlaybackLog.CapacityBytes == 33_554_432, "Live diagnostics must be capped at 32 MiB.");
        const string firstMatch = "a0000000000000000000000000000000";
        const string secondMatch = "b0000000000000000000000000000000";
        var root = Directory.CreateTempSubdirectory("fm-diagnostic-export-").FullName;
        try
        {
            var source = Path.Combine(root, "probe.log");
            File.WriteAllLines(source, new[]
            {
                $"已读到比赛事件：EventVarResultRefIsGoal，18299，编号 1445，场次 {firstMatch}，2026-12-04T11:00:00.0000000+00:00，运行秒 30.000，模式 Highlight，快进 False",
                $"比赛资料：场次 {firstMatch}，游戏场次 123，日期 2027-02-03，主队 海港，客队 青岛，赛事 联赛",
                $"比赛资料：场次 {firstMatch}，游戏场次 123，日期 2027-02-03，主队 海港，客队 青岛，赛事 联赛 {{\"raw\":\"fake-raw-json\"}}",
                $"比赛播放状态：Highlight，速度 1.25，18299，场次 {firstMatch}",
                $"现场比分：1 比 0，比赛时刻 18299，Highlight，场次 {firstMatch}",
                "插件开始加载：2026-12-04T10:59:00.0000000+00:00，插件 0.1.0，加载器 6.0.0，应用版本 未取得，引擎 6000.3.18f1",
                $"播放时序：2026-12-04T11:00:01.0000000+00:00，运行秒 31.000，开播，VarGoalConfirmed，EventVarResultRefIsGoal，比赛时刻 18299，候选 55，事件 1445，场次 {firstMatch}，组 重点",
                "游戏版本：27.1.1+2511875",
                "未知旧日志，sample-private-legacy",
                @"2026-12-04T11:10:00.0000000+00:00 | 旧记录：［已隐藏］，备份/fake-forward-tail/private.fm",
                @"2026-12-04T11:10:00.0000000+00:00 | 旧记录：［已隐藏］，备份\fake-backward-tail\private.fm",
            });
            var log = new PlaybackLog(source, _ => { });
            log.Enqueue("比赛资料：场次甲，海港对阵青岛");
            log.Enqueue(@"模型故障：API Key: sample-private-key，https://example.invalid/api，路径 C:\Users\fake-person\secret.fm");
            log.Enqueue("模型错误：Authorization: Bearer fake-authorization-value");
            log.Enqueue("模型错误：{\"api_key\":\"fake-json-value\"}");
            log.Enqueue(@"音频错误：C:\资料，备份\fake-user\private.fm");
            log.Enqueue(@"音频错误：无法打开C:\Users\fake-adjacent\career.fm");
            log.Enqueue(@"旧导出：［已隐藏］，备份\fake-path-tail\private.fm");
            log.Enqueue("场次乙，选定快照前");
            var chosen = Path.Combine(root, "比赛反馈");
            var saving = log.ExportAsync(chosen, "本场诊断.log");
            log.Enqueue("场次乙，选定快照后");
            var result = await saving;
            var exported = File.ReadAllText(result);
            Check(result == Path.Combine(chosen, "本场诊断.log") && exported.Contains("记录时间：") &&
                exported.Contains("场次甲") && exported.Contains("选定快照前") &&
                exported.Contains($"编号 1445，场次 {firstMatch}") && exported.Contains("游戏版本：27.1.1") &&
                exported.Contains("主队 海港，客队 青岛") && exported.Contains($"尚无结局：场次 {firstMatch}，候选 55") &&
                exported.Contains("记录时间：2026-12-04T10:59:00") && exported.Contains("应用版本 未取得") &&
                exported.Contains($"速度 1.25，18299，场次 {firstMatch}") && exported.Contains($"Highlight，场次 {firstMatch}") &&
                !exported.Contains("选定快照后"),
                "Saving in the chosen directory must copy the retained records at the requested instant.");
            Check(!exported.Contains("sample-private") && !exported.Contains("example.invalid") &&
                !exported.Contains("fake-person") && !exported.Contains("fake-authorization-value") &&
                !exported.Contains("fake-json-value") && !exported.Contains("fake-user") &&
                !exported.Contains("fake-raw-json") && !exported.Contains("fake-adjacent") &&
                !exported.Contains("fake-path-tail") && !exported.Contains("fake-forward-tail") &&
                !exported.Contains("fake-backward-tail") && exported.Contains("未导出 2 条"),
                "Both current and uncertain historical private content must stay out of exports.");
            Check(log.TryFlush(TimeSpan.FromSeconds(3)) && File.ReadAllText(source).Contains("选定快照后") &&
                !File.ReadAllText(source).Contains("sample-private-key"), "Logging must continue and omit sensitive values.");

            var unavailable = Path.Combine(root, "not-a-folder");
            File.WriteAllText(unavailable, "已有内容");
            try
            {
                await log.ExportAsync(unavailable);
                throw new InvalidDataException("An unavailable destination cannot report success.");
            }
            catch (IOException) { }
            Check(File.ReadAllText(unavailable) == "已有内容" &&
                File.Exists(await log.ExportAsync(chosen)), "A failed export must preserve the data and allow retry.");

            var restart = Path.Combine(root, "rotating.log");
            var limited = new PlaybackLog(restart, _ => { }, maxBytes: 1024);
            limited.Enqueue("插件开始加载：版本 A");
            limited.Enqueue("比赛资料：场次乙");
            for (var i = 0; i < 50; i++)
                limited.Enqueue($"滚动条目 {i:D2}，{new string('球', 19)}");
            Check(limited.TryFlush(TimeSpan.FromSeconds(3)), "The queued records must finish before restarting.");
            var reopened = new PlaybackLog(restart, _ => { }, maxBytes: 1024);
            reopened.Enqueue("重启后继续记录");
            var tail = File.ReadAllText(await reopened.ExportAsync(chosen));
            Check(new FileInfo(restart).Length <= 1024 && tail.Contains("较早日志已按容量上限淘汰") &&
                tail.Contains("插件开始加载：版本 A") && tail.Contains("滚动条目 49") &&
                tail.Contains("重启后继续记录") && !tail.Contains("滚动条目 00") && !tail.Contains('\uFFFD'),
                "Rotation and restart must preserve recent complete Chinese records and show the gap.");

            var multi = Path.Combine(root, "multi.log");
            var acrossRestart = new PlaybackLog(multi, _ => { }, maxBytes: 2600);
            acrossRestart.Enqueue("插件开始加载：版本 A");
            acrossRestart.Enqueue("游戏版本：27.1.1+2511875");
            acrossRestart.Enqueue($"比赛资料：场次 {firstMatch}，海港对阵青岛");
            acrossRestart.Enqueue($"比赛资料：场次 {secondMatch}，北京对阵天津");
            for (var i = 0; i < 13; i++)
                acrossRestart.Enqueue($"中间过程 {i}，{new string('球', 31)}");
            acrossRestart.Enqueue($"比赛事件：场次 {firstMatch}，确认进球");
            acrossRestart.Enqueue($"比赛事件：场次 {secondMatch}，比赛结束");
            Check(acrossRestart.TryFlush(TimeSpan.FromSeconds(3)), "All fixture records must be saved before restart.");
            var afterRestart = new PlaybackLog(multi, _ => { }, maxBytes: 2600);
            afterRestart.Enqueue("插件开始加载：版本 B");
            afterRestart.Enqueue("游戏版本：27.2.0+9999999");
            for (var i = 0; i < 12; i++)
                afterRestart.Enqueue($"重启后的记录 {i}，{new string('赛', 12)}");
            var matches = File.ReadAllText(await afterRestart.ExportAsync(chosen));
            Check(matches.Contains("较早日志已按容量上限淘汰") && matches.Contains("游戏版本：27.1.1") &&
                matches.Contains("游戏版本：27.2.0") &&
                matches.Contains($"场次 {firstMatch}，确认进球") && matches.Contains($"场次 {firstMatch}，海港对阵青岛") &&
                matches.Contains($"场次 {secondMatch}，比赛结束") && matches.Contains($"场次 {secondMatch}，北京对阵天津"),
                "A rollover after restarting must keep metadata for retained events from both matches.");

            var quietFile = Path.Combine(root, "quiet.log");
            var quiet = new PlaybackLog(quietFile, _ => { }, maxBytes: 1024);
            quiet.Enqueue($"比赛资料：场次 {firstMatch}，海港对阵青岛");
            quiet.Enqueue($"比赛资料：场次 {secondMatch}，北京对阵天津");
            for (var i = 0; i < 4; i++) quiet.Enqueue($"换场前后台任务 {i}，{new string('赛', 15)}");
            quiet.Enqueue($"比赛事件：场次 {firstMatch}，上一场结束记录迟到");
            for (var i = 0; i < 40; i++) quiet.Enqueue($"背景任务 {i}，{new string('赛', 15)}");
            quiet.Enqueue($"比赛事件：场次 {secondMatch}，比赛恢复");
            var quietExport = File.ReadAllText(await quiet.ExportAsync(chosen));
            Check(quietExport.Contains("较早日志已按容量上限淘汰") && quietExport.Contains("北京对阵天津") &&
                quietExport.Contains("比赛恢复"), "Background-only rotation must keep context for the currently observed match.");

            await CheckExportedCommentaryText(root, chosen);
            await CheckWholeMatches(root, chosen);
            await CheckOverload(root, chosen);
            await CheckTemporaryWriteLock(root, chosen);
            await CheckRetryLoss(root, chosen);
            await CheckExportWhileWriteBlocked(root, chosen);
            var broken = Path.Combine(root, "broken.log");
            Directory.CreateDirectory(broken);
            var warnings = new List<string>();
            var recoverable = new PlaybackLog(broken, warnings.Add, writeRetry: TimeSpan.Zero);
            recoverable.Enqueue("受阻记录");
            Check(recoverable.TryFlush(TimeSpan.FromSeconds(3)) && warnings.Count == 1, "Log failures should be visible.");
            Directory.Delete(broken);
            recoverable.Enqueue("恢复后记录");
            var recovered = File.ReadAllText(await recoverable.ExportAsync(chosen));
            Check(recovered.Contains("遗漏 1 条记录") && recovered.Contains("恢复后记录") && !recovered.Contains("受阻记录"),
                "The same writer must recover and report the missing records.");
            Check(!Directory.EnumerateFiles(chosen).Any(path => path.EndsWith(".tmp", StringComparison.Ordinal)),
                "Export must leave only complete final files in the chosen folder.");
            Console.WriteLine("诊断日志检查通过：滚动、重启、恢复、过滤及快照导出。");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.Delete(file);
            foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                         .OrderByDescending(path => path.Length))
                Directory.Delete(directory);
            Directory.Delete(root);
        }
    }

    private static async Task CheckExportedCommentaryText(string root, string target)
    {
        var log = new PlaybackLog(Path.Combine(root, "spoken.log"), _ => { });
        var timeline = new PlaybackTimeline();
        var now = new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);
        var words = "门将抢先一步，伸手把球拨出了底线！";
        var cue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 1241, 3)
        {
            LiveLine = new LiveLine("line-1", words, "", default, new SpokenLine(SpokenLine.TextKey(words)))
        };
        var signal = new MatchSignal(37, 1241, "EventGoalkeeperTippedWide", @"密钥: fake-frame-secret C:\Players\local",
            "客队", playerText: "门将陈明", playerId: 12);
        var frame = new MatchSnapshot(1242, 1, 0, MatchMode.Highlights, new[] { signal }, "虚构联赛");
        var liveFrame = new MatchReplayObservation(MatchReplayFrame.From(frame, true), "Highlight", 1, "2027-02-10",
            new FixtureDisplayNames("主队", "客队", "虚构联赛"), true, false);
        log.EnqueueEvidence(timeline.Match, 3, "frame", liveFrame);
        log.EnqueueEvidence(timeline.Match, 3.1, "schema-check", new { measurement = double.NaN });
        log.Enqueue(timeline.Begin(cue, 4, now, "智能解说"));
        timeline.RecordCueEvidence(log, cue, 4, "开播", "智能解说", counted: true);
        timeline.RecordCueEvidence(log, cue, 6, "结束", "播完");
        log.Enqueue(timeline.End(6, now.AddSeconds(2), "播完"));

        const string saveText = "门将把球抱住了。";
        var flow = new TacticalPreparation
        {
            ReportDiagnostic = (candidate, second, action, reason) =>
                timeline.RecordCueEvidence(log, candidate, second ?? 31, action, reason),
        };
        var match = new MatchCommentary(reportHighlightQueued: flow.OfferHighlight);
        match.SetPlaybackIntervals(0, 0, 0);
        var fixedFrame = new MatchSnapshot(1300, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(38, 1300, "EventGreatSave") });
        var fixedCue = match.Observe(fixedFrame, 30, false, _ => true).Next;
        Check(fixedCue?.SignalIndex == 38, "The game rule must select the fixture's save commentary.");
        match.MarkPlaybackStarted(fixedCue, 30);
        log.Enqueue(timeline.Begin(fixedCue, 30, now.AddSeconds(26), "重点", recordingText: saveText));
        flow.RememberHighlightText(fixedCue, saveText);

        var output = JsonSerializer.Serialize(new { text = saveText, direction = "平静", parameters = new { speed = 1 } });
        using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = output } } } })),
        })));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
            """{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var commentary = new TacticalCommentary();
        Task<LiveLine> writing = null;
        Check(flow.TryStartWriting(match, fixedFrame, 30, 0, (candidate, topic, token, _, _) =>
            writing = commentary.WriteAsync(new TextModelClient(http), model, fixedFrame, "上半场", null,
                Array.Empty<MatchPlayer>(), token, highlight: topic,
                reportRejectedText: (text, reason) => PlaybackTimeline.RecordWritingRejection(log,
                    timeline.Match, candidate.DiagnosticId, 30.5, text, reason))), "The save must offer an intelligent follow-up.");
        Check(await writing == null, "The writing rule must reject repetition of the save just played.");
        flow.AdvanceWriting(match, fixedFrame, 31, 0,
            _ => throw new InvalidDataException("Rejected writing must not reach speech."),
            error => throw error);
        var resultPath = await log.ExportAsync(target);
        var result = File.ReadAllText(resultPath);
        using var rejected = JsonDocument.Parse(File.ReadLines(resultPath)
            .Single(line => line.Contains("\"kind\":\"writing-rejected\"")).Split(PlaybackLog.EvidencePrefix, 2)[1]);
        var rejection = rejected.RootElement.GetProperty("data");
        var rejectedCue = rejection.GetProperty("cue").GetInt64();
        using var start = JsonDocument.Parse(File.ReadLines(resultPath)
            .Single(line => line.Contains("\"action\":\"开始写词\"")).Split(PlaybackLog.EvidencePrefix, 2)[1]);
        var writingCue = start.RootElement.GetProperty("data");
        Check(writingCue.GetProperty("cue").GetInt64() == rejectedCue &&
            writingCue.GetProperty("originalCue").GetInt64() == fixedCue.DiagnosticId &&
            rejection.GetProperty("text").GetString() == saveText &&
            rejection.GetProperty("reason").GetString() == "正文重复精彩镜头原播报",
            "The export must link the real rejected text and reason to the writing candidate and the original save.");
        using var started = JsonDocument.Parse(File.ReadLines(resultPath)
            .Single(line => line.Contains("\"action\":\"开播\"")).Split(PlaybackLog.EvidencePrefix, 2)[1]);
        Check(started.RootElement.GetProperty("data").GetProperty("counted").GetBoolean(),
            "The opening evidence must say whether it was counted for later recording choices.");
        await CheckShareableRecordingIdentity(root, target);
        Check(result.Contains(words) && result.Contains(cue.DiagnosticReference) &&
            result.Contains("门将把球抱住了。") && result.Contains(fixedCue.DiagnosticReference),
            "The exported match must contain the original spoken words and identify the commentary without a recording.");
        var item = File.ReadLines(resultPath)
            .Single(line => line.Contains("重放证据：", StringComparison.Ordinal) && line.Contains("\"kind\":\"frame\"", StringComparison.Ordinal));
        Check(result.Contains("\"kind\":\"schema-check\"") && result.Contains("\"error\""),
            "Malformed diagnostic payloads must be recorded as missing without interrupting later playback evidence.");
        using var evidence = JsonDocument.Parse(item[(item.IndexOf("重放证据：", StringComparison.Ordinal) + "重放证据：".Length)..]);
        var record = evidence.RootElement;
        var observed = record.GetProperty("data").GetProperty("frame").GetProperty("signals")[0];
        Check(record.GetProperty("match").GetGuid() == timeline.Match && record.GetProperty("second").GetDouble() == 3 &&
            observed.GetProperty("index").GetInt32() == 37 && observed.GetProperty("playerText").GetString() == "门将陈明" &&
            !result.Contains("fake-frame-secret", StringComparison.Ordinal),
            "A single export must carry match observations and preserve adjacent evidence when a private value is omitted.");
        var restored = record.GetProperty("data").Deserialize<MatchReplayObservation>(PlaybackLog.EvidenceJson).Frame.ToSnapshot();
        Check(restored.HomeGoals == 1 && restored.Clock == 1242 && restored.Mode == MatchMode.Highlights &&
            restored.Signals.Single().PlayerId == 12 && restored.Signals.Single().Team == "客队",
            "Exported match evidence alone must rebuild inputs to the real match selector.");
    }

    private static async Task CheckShareableRecordingIdentity(string root, string target)
    {
        var catalog = new RecordingCatalog(new Random(1));
        using var samples = new MemoryStream(new byte[64]);
        using var wave = new MemoryStream(WavePcm.WrapMono16(samples, 24000));
        var pcm = WavePcm.Read(wave);
        const string played = @"greatsave\a.wav";
        const string next = @"greatsave\A.wav";
        catalog.Add(CommentaryScene.ShotSaved, played, pcm);
        catalog.Add(CommentaryScene.ShotSaved, next, pcm);
        catalog.Add(CommentaryScene.ShotSaved, @"greatsave\ſ.wav", pcm);
        catalog.Add(CommentaryScene.ShotSaved, @"greatsave\S.wav", pcm);
        var chosen = new RecordingSelection(new Recording(played, pcm), "shotsaved");
        catalog.MarkPlayed(chosen);
        var repetition = new PlaybackRepetition();
        repetition.Played(chosen);

        var log = new PlaybackLog(Path.Combine(root, "recording-ids.log"), _ => { });
        var timeline = new PlaybackTimeline();
        log.EnqueueEvidence(timeline.Match, 1, "catalog", catalog.ReplayInventory());
        log.EnqueueEvidence(timeline.Match, 1.1, "selection-history",
            new { history = ReplayRecordingIdentity.History(repetition.Export()),
                current = Array.ConvertAll(repetition.CurrentReplayPlays(), ReplayRecordingIdentity.Play) });
        var cue = new CommentaryCue(CommentaryScene.ShotSaved, "EventGreatSave", 50, 1);
        timeline.RecordCueEvidence(log, cue, 1.2, "开播", "重点", chosen, counted: true);
        timeline.RecordCueEvidence(log, cue, 1.25, "开播失败", "不可解码",
            new RecordingSelection(new Recording(next, pcm), "shotsaved"));
        var output = File.ReadAllLines(await log.ExportAsync(target));
        JsonDocument Evidence(string kind) => JsonDocument.Parse(output.Single(item => item.Contains($"\"kind\":\"{kind}\""))
            .Split(PlaybackLog.EvidencePrefix, 2)[1]);
        using var inventoryRow = Evidence("catalog");
        using var historyRow = Evidence("selection-history");
        using var playRow = JsonDocument.Parse(output.Single(item => item.Contains("\"action\":\"开播\""))
            .Split(PlaybackLog.EvidencePrefix, 2)[1]);
        using var failureRow = JsonDocument.Parse(output.Single(item => item.Contains("\"action\":\"开播失败\""))
            .Split(PlaybackLog.EvidencePrefix, 2)[1]);
        var inventory = inventoryRow.RootElement.GetProperty("data").Deserialize<RecordingReplayInventory>(PlaybackLog.EvidenceJson);
        var history = historyRow.RootElement.GetProperty("data").GetProperty("current")[0];
        var play = playRow.RootElement.GetProperty("data");
        var recordingId = inventory.Clips[0].Name;
        var saved = historyRow.RootElement.GetProperty("data").GetProperty("history").Deserialize<RepetitionState>(PlaybackLog.EvidenceJson);
        Check(saved.Totals.Single().Play.Statement == recordingId && saved.Totals.Single().Play.Sentence == "file:" + recordingId &&
            saved.PendingDemand == null && saved.RotationMatches.Count == 0, "Cumulative playback must not expose paths or restore jobs.");
        var replay = new PlaybackRepetition();
        replay.RestoreReplayHistory(saved, new[] { saved.Totals.Single().Play }, 6);
        replay.Played("shotsaved", recordingId, new SpokenLine("file:" + recordingId));
        Check(replay.Export().Totals.Single().Matches == 1 && replay.Export().Matches.Single().Length == 2 &&
            repetition.Export().Matches.Single().Length == 1, "A replay extends the same audible entry in isolation.");
        Check(inventory.Clips.Select(clip => clip.Name).Distinct().Count() == 4 &&
            inventory.Clips[0].ComparisonKey == inventory.Clips[1].ComparisonKey &&
            inventory.Clips[2].ComparisonKey != inventory.Clips[3].ComparisonKey &&
            inventory.RecentComparisonKeys.Single() == inventory.Clips[0].ComparisonKey &&
            recordingId == inventory.Recent.Single() && recordingId == inventory.PositionHistory["shotsaved"].Single() &&
            recordingId == history.GetProperty("statement").GetString() &&
            "file:" + recordingId == history.GetProperty("sentence").GetString() &&
            recordingId == play.GetProperty("line").GetString() &&
            inventory.Clips[1].Name == failureRow.RootElement.GetProperty("data").GetProperty("line").GetString() &&
            inventory.Clips.SelectMany(clip => new[] { clip.Name, clip.ComparisonKey })
                .Concat(inventory.Recent).Concat(inventory.RecentComparisonKeys)
                .Concat(inventory.PositionHistory.Values.SelectMany(keys => keys))
                .Concat(inventory.PositionComparisonKeys.Values.SelectMany(keys => keys))
                .All(key => key.StartsWith("recording-", StringComparison.Ordinal) &&
                    key.Length == "recording-".Length + 64 && key["recording-".Length..].All(Uri.IsHexDigit)),
            "An exported Windows recording and its selection history must share a unique non-path identity.");
    }

    private static async Task CheckWholeMatches(string root, string target)
    {
        var path = Path.Combine(root, "whole.log");
        var log = new PlaybackLog(path, _ => { }, maxBytes: 2400, wholeMatches: true);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var unfinished = Guid.NewGuid();

        void Run(PlaybackLog recorder, Guid id, string name)
        {
            recorder.EnqueueEvidence(id, 0, "match-start", new { name });
            for (var i = 0; i < 6; i++)
                recorder.EnqueueEvidence(id, i + 1, "frame", new { marker = $"{name}-{i}", note = new string('x', 250) });
            recorder.FinishMatch(id, 90, complete: true, reason: "比赛正常结束");
        }

        Run(log, first, "first-match");
        Run(log, second, "second-match");
        var complete = File.ReadAllText(await log.ExportAsync(target));
        Check(!complete.Contains("first-match", StringComparison.Ordinal) &&
            Enumerable.Range(0, 6).All(i => complete.Contains($"second-match-{i}", StringComparison.Ordinal)) &&
            complete.Contains("比赛日志状态：完整", StringComparison.Ordinal),
            "Capacity cleanup must keep the newest match intact even when that match alone exceeds the target.");
        log.EnqueueEvidence(unfinished, 0, "match-start", new { name = "unfinished-match" });
        var active = File.ReadAllText(await log.ExportAsync(target));
        Check(active.Contains("比赛日志状态：进行中") && active.Contains("unfinished-match"),
            "An export while a match is active must identify it as in progress.");
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The match recorder must drain before the restart.");
        var reopened = new PlaybackLog(path, _ => { }, maxBytes: 2400, wholeMatches: true);
        var afterRestart = File.ReadAllText(await reopened.ExportAsync(target));
        Check(afterRestart.Contains("比赛日志状态：未完成") && afterRestart.Contains("unfinished-match") &&
            afterRestart.Contains($"整场日志清理：已清理 1 场，场次 {first:N}") &&
            Enumerable.Range(0, 6).All(i => afterRestart.Contains($"second-match-{i}", StringComparison.Ordinal)),
            "After restart an abandoned match is incomplete and the last complete match stays available.");

        var retirementPath = Path.Combine(root, "retirement.log");
        var retirement = new PlaybackLog(retirementPath, _ => { }, maxBytes: 2400, wholeMatches: true);
        var oldMatch = Guid.NewGuid();
        var newMatch = Guid.NewGuid();
        var retirementIndex = retirementPath + ".matches.index";
        var pendingRemoval = Path.Combine(retirementPath + ".matches", $"{oldMatch:N}.retired.log");
        File.WriteAllText(retirementIndex, "retired broken-partial-line");
        using (File.Open(retirementIndex, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Run(retirement, oldMatch, "retired-match");
            Run(retirement, newMatch, "kept-match");
            Check(retirement.TryFlush(TimeSpan.FromSeconds(3)) && File.Exists(pendingRemoval),
                "The old whole file must retain the retirement evidence while the index is unavailable.");
        }
        var afterRetirement = new PlaybackLog(retirementPath, _ => { }, maxBytes: 2400, wholeMatches: true);
        var recoveredRetirement = File.ReadAllText(await afterRetirement.ExportAsync(target));
        Check(recoveredRetirement.Contains($"整场日志清理：已清理 1 场，场次 {oldMatch:N}") &&
            !recoveredRetirement.Contains("retired-match-0") && !File.Exists(pendingRemoval),
            "Restart must recover and persist a whole-match removal delayed by an index fault.");
        var rereadRetirement = new PlaybackLog(retirementPath, _ => { }, maxBytes: 2400, wholeMatches: true);
        Check(File.ReadAllText(await rereadRetirement.ExportAsync(target))
            .Contains($"整场日志清理：已清理 1 场，场次 {oldMatch:N}"),
            "A partial index line must not absorb a recovered retirement when it is read on a later restart.");

        var missingCapture = new PlaybackLog(Path.Combine(root, "missing-capture.log"), _ => { }, wholeMatches: true);
        var damagedMatch = Guid.NewGuid();
        missingCapture.EnqueueEvidence(damagedMatch, 0, "match-start", new { });
        missingCapture.EnqueueEvidence(damagedMatch, 2, "frame", new { measurement = double.NaN });
        missingCapture.FinishMatch(damagedMatch, 90, complete: true, reason: "比赛正常结束");
        var damaged = File.ReadAllText(await missingCapture.ExportAsync(target));
        Check(damaged.Contains($"比赛日志状态：未完成，场次 {damagedMatch:N}") && damaged.Contains("\"error\""),
            "A game reaching full time must not be advertised as a complete log if capture was lost.");
        Check(damaged.Contains("\"complete\":false") && !damaged.Contains("\"complete\":true"),
            "The match status and structured completion record must agree.");

        var activities = new PlaybackLog(Path.Combine(root, "activities.log"), _ => { }, wholeMatches: true);
        var waiting = Guid.NewGuid();
        using (activities.TrackMatchActivity(waiting))
        {
            activities.EnqueueEvidence(waiting, 0, "match-start", new { marker = "before" });
            activities.EnqueueEvidence(waiting, 45, "frame", new { marker = "middle" });
            activities.FinishMatch(waiting, 90, complete: true, reason: "比赛结束");
            var waitingSnapshot = File.ReadAllText(await activities.ExportAsync(target));
            Check(waitingSnapshot.Contains($"比赛日志状态：进行中，场次 {waiting:N}"),
                "An unfinished writing request must keep the match snapshot open.");
            activities.EnqueueEvidence(waiting, 91, "writing-return", new { marker = "returned-before-seal" });
        }
        activities.EnqueueEvidence(waiting, 92, "frame", new { marker = "late-after-seal" });
        activities.EnqueueEvidence(waiting, 92.1, "frame", new { invalidLate = double.NaN });
        var frozen = File.ReadAllText(await activities.ExportAsync(target));
        Check(frozen.Contains($"比赛日志状态：完整，场次 {waiting:N}") &&
            frozen.Contains("returned-before-seal") && !frozen.Contains("late-after-seal"),
            "Finish must wait for known work and prevent later changes to a sealed match.");

        var immutablePath = Path.Combine(root, "immutable.log");
        var immutable = new PlaybackLog(immutablePath, _ => { }, wholeMatches: true);
        var lockedMatch = Guid.NewGuid();
        immutable.EnqueueEvidence(lockedMatch, 0, "match-start", new { });
        immutable.EnqueueEvidence(lockedMatch, 45, "frame", new { });
        Check(immutable.TryFlush(TimeSpan.FromSeconds(3)), "The open source must exist before testing publication.");
        var openPath = Path.Combine(immutablePath + ".matches", $"{lockedMatch:N}.open.log");
        using (File.Open(openPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            immutable.FinishMatch(lockedMatch, 90, complete: true, reason: "比赛结束");
            var sealedMatch = File.ReadAllLines(await immutable.ExportAsync(target));
            Check(sealedMatch.Count(line => line.StartsWith("比赛日志状态：")) == 1 &&
                sealedMatch.Any(line => line.Contains($"比赛日志状态：完整，场次 {lockedMatch:N}")) &&
                sealedMatch.Any(line => line.Contains("\"complete\":true")),
                "An old open file held by a reader must not create a second, contradictory exported match.");
        }

        var publicationPath = Path.Combine(root, "publication-failure.log");
        var publication = new PlaybackLog(publicationPath, _ => { }, writeRetry: TimeSpan.Zero, wholeMatches: true);
        var blockedMatch = Guid.NewGuid();
        publication.EnqueueEvidence(blockedMatch, 0, "match-start", new { });
        publication.EnqueueEvidence(blockedMatch, 45, "frame", new { });
        Check(publication.TryFlush(TimeSpan.FromSeconds(3)), "The match must be on disk before simulated publication failure.");
        var blockedOpen = Path.Combine(publicationPath + ".matches", $"{blockedMatch:N}.open.log");
        var beforeFailure = File.ReadAllText(blockedOpen);
        Directory.CreateDirectory(Path.Combine(publicationPath + ".matches", $"{blockedMatch:N}.complete.log"));
        publication.FinishMatch(blockedMatch, 90, complete: true, reason: "比赛结束");
        var failedPublish = File.ReadAllText(await publication.ExportAsync(target));
        Check(failedPublish.Contains($"比赛日志状态：未完成，场次 {blockedMatch:N}") &&
            !failedPublish.Contains("\"complete\":true") && File.ReadAllText(blockedOpen) == beforeFailure,
            "A publication failure must leave the original open capture unchanged and clearly incomplete.");

        var diskFile = Path.Combine(root, "disk-failure.log");
        var blockedArchivePath = diskFile + ".matches";
        File.WriteAllText(blockedArchivePath, "block the directory");
        var failed = new PlaybackLog(diskFile, _ => { }, writeRetry: TimeSpan.Zero, wholeMatches: true);
        var failure = Guid.NewGuid();
        using (File.Open(diskFile + ".matches.index", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            failed.EnqueueEvidence(failure, 1, "frame", new { marker = "failed-frame" });
            Check(failed.TryFlush(TimeSpan.FromSeconds(3)), "The disk and index faults must be observed.");
        }
        failed.Enqueue("索引写入恢复");
        Check(failed.TryFlush(TimeSpan.FromSeconds(3)), "Recovered storage must receive the pending index record.");
        var restartedFailure = new PlaybackLog(diskFile, _ => { }, writeRetry: TimeSpan.Zero, wholeMatches: true);
        using (File.Open(diskFile + ".matches.index", FileMode.Open, FileAccess.Read, FileShare.None))
            await restartedFailure.ExportAsync(target);
        var noBody = File.ReadAllText(await restartedFailure.ExportAsync(target));
        Check(noBody.Contains($"比赛日志写入缺口：场次 {failure:N}，没有可读正文，写入故障遗漏 1 条"),
            "Restart must preserve the identity of a match that could not write any evidence.");
        File.Delete(blockedArchivePath);
        failed.EnqueueEvidence(failure, 2, "frame", new { marker = "recovered-frame" });
        failed.FinishMatch(failure, 90, complete: true, reason: "比赛结束");
        var recoveredSnapshot = File.ReadAllText(await failed.ExportAsync(target));
        Check(recoveredSnapshot.Contains($"比赛日志状态：未完成，场次 {failure:N}") &&
            recoveredSnapshot.Contains($"比赛日志写入缺口：场次 {failure:N}，写入故障遗漏 1 条") &&
            recoveredSnapshot.Contains("recovered-frame"), "A recovered disk fault must leave a durable match-specific gap.");
    }

    private static async Task CheckTemporaryWriteLock(string root, string target)
    {
        var path = Path.Combine(root, "temporary-lock.log");
        using var failed = new ManualResetEventSlim();
        string warning = null;
        var log = new PlaybackLog(path, message => { warning = message; failed.Set(); },
            writeRetry: TimeSpan.FromMilliseconds(50), wholeMatches: true);
        var match = Guid.NewGuid();
        log.EnqueueEvidence(match, 0, "match-start", new { });
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The match must be open before imposing a write lock.");
        var open = Path.Combine(path + ".matches", $"{match:N}.open.log");
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            log.EnqueueEvidence(match, 1, "frame", new { marker = "first-locked" });
            Check(failed.Wait(TimeSpan.FromSeconds(3)), "The temporary storage fault must be observed.");
            log.EnqueueEvidence(match, 2, "note", new { marker = "second-locked" });
            log.FinishMatch(match, 3, complete: true, reason: "比赛结束");
        }

        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "After unlocking, the writer must retry without another message.");
        var sealedPath = Path.Combine(path + ".matches", $"{match:N}.complete.log");
        Check(File.Exists(sealedPath), "A recovered write must still allow the match to seal complete.");
        var direct = File.ReadAllLines(sealedPath);
        var exported = File.ReadLines(await log.ExportAsync(target)).Where(line => line.Contains(PlaybackLog.EvidencePrefix));
        Check(direct.SequenceEqual(exported) && direct.Length == 4 && direct[1].Contains("first-locked") &&
            direct[2].Contains("second-locked") && direct[3].Contains("match-end"),
            "Retry must preserve the original record order exactly once in both the archive and the export.");
        Check(warning.Contains("frame") && warning.Contains("IOException") &&
            (!OperatingSystem.IsWindows() || warning.Contains("系统错误码 32")) &&
            !warning.Contains(path), "The warning must identify where and why the write failed without exposing a local path.");
    }

    private static async Task CheckRetryLoss(string root, string target)
    {
        var path = Path.Combine(root, "retry-overflow.log");
        using var failed = new ManualResetEventSlim();
        var log = new PlaybackLog(path, _ => failed.Set(), writeRetry: TimeSpan.FromMilliseconds(30),
            pendingLimit: 2, wholeMatches: true);
        var match = Guid.NewGuid();
        log.EnqueueEvidence(match, 0, "match-start", new { });
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The match must begin before blocking writes.");
        var open = Path.Combine(path + ".matches", $"{match:N}.open.log");
        Task<string> duringLock;
        var secondMatch = Guid.NewGuid();
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            log.EnqueueEvidence(match, 1, "frame", new { marker = "head" });
            Check(failed.Wait(TimeSpan.FromSeconds(3)), "The queued head must try to write.");
            log.EnqueueEvidence(match, 2, "note", new { marker = "second" });
            log.EnqueueEvidence(match, 3, "note", new { marker = "too-many" });
            duringLock = log.ExportAsync(target);
            log.FinishMatch(match, 4, complete: true, reason: "比赛结束");
            log.FinishMatch(secondMatch, 5, complete: false, reason: "第二场未播完");
        }
        var beforeEnd = File.ReadAllText(await duringLock);
        Check(!beforeEnd.Contains("\"kind\":\"match-end\""), "Export must stop at the clicked boundary.");
        var snapshot = File.ReadAllText(await log.ExportAsync(target));
        Check(snapshot.Contains($"比赛日志状态：未完成，场次 {match:N}") &&
            snapshot.Contains("\"kind\":\"capture-gap\",\"data\":{\"count\":1") &&
            snapshot.Contains("head") && snapshot.Contains("second") && !snapshot.Contains("too-many") &&
            File.Exists(Path.Combine(path + ".matches", $"{match:N}.incomplete.log")) &&
            File.Exists(Path.Combine(path + ".matches", $"{secondMatch:N}.incomplete.log")) &&
            snapshot.Contains("\"kind\":\"match-end\""),
            "Only the excess entry should be lost, and its gap and the final marker must both be retained.");

        path = Path.Combine(root, "retry-shutdown.log");
        failed.Reset();
        log = new PlaybackLog(path, _ => failed.Set(), wholeMatches: true);
        match = Guid.NewGuid();
        log.EnqueueEvidence(match, 0, "match-start", new { });
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The shutdown fixture must begin before blocking writes.");
        open = Path.Combine(path + ".matches", $"{match:N}.open.log");
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            log.EnqueueEvidence(match, 1, "frame", new { });
            Check(failed.Wait(TimeSpan.FromSeconds(3)), "The shutdown fixture must observe the failing write.");
            log.FinishMatch(match, 2, complete: true, reason: "比赛结束");
            Check(!log.TryFlush(TimeSpan.FromSeconds(1), exiting: true),
                "Shutdown must report real losses in the queue even after it drained.");
        }
        var restarted = new PlaybackLog(path, _ => { }, wholeMatches: true);
        var afterExit = File.ReadAllText(await restarted.ExportAsync(target));
        Check(afterExit.Contains($"比赛日志状态：未完成，场次 {match:N}") &&
            afterExit.Contains("写入故障遗漏 2 条") && !afterExit.Contains("\"complete\":true"),
            "A shutdown under a persistent fault must leave both the frame and final marker accounted for.");
        var direct = MatchLogReplay.Read(open).IntegrityOf(match);
        var exported = MatchLogReplay.Read(await restarted.ExportAsync(target)).IntegrityOf(match);
        Check(direct.Status == exported.Status && direct.WriteGaps.SequenceEqual(exported.WriteGaps),
            "Direct replay of an unsealed file and export must report the same durable write gap.");
    }

    private static async Task CheckExportWhileWriteBlocked(string root, string target)
    {
        var path = Path.Combine(root, "blocked-export.log");
        using var failed = new ManualResetEventSlim();
        var log = new PlaybackLog(path, _ => failed.Set(), pendingLimit: 3, wholeMatches: true);
        var earlier = Guid.NewGuid();
        log.EnqueueEvidence(earlier, 0, "match-start", new { });
        log.EnqueueEvidence(earlier, 1, "frame", new { });
        log.FinishMatch(earlier, 2, complete: true, reason: "比赛结束");
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The earlier match must finish before this fixture.");
        var current = Guid.NewGuid();
        log.EnqueueEvidence(current, 0, "match-start", new { });
        Check(log.TryFlush(TimeSpan.FromSeconds(3)), "The first archive and second open file must be ready.");
        var open = Path.Combine(path + ".matches", $"{current:N}.open.log");
        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            log.EnqueueEvidence(current, 3, "note", new { marker = "still-pending" });
            Check(failed.Wait(TimeSpan.FromSeconds(3)), "The second match must be waiting to write.");
            log.EnqueueEvidence(current, 4, "note", new { });
            log.EnqueueEvidence(current, 5, "note", new { });
            var exports = new Task<string>[8];
            for (var i = 0; i < exports.Length; i++)
            {
                log.EnqueueEvidence(current, 6 + i, "note", new { marker = "overflowed" });
                exports[i] = log.ExportAsync(target);
            }
            log.Enqueue("点击后不应出现在导出内容");
            var firstExports = await Task.WhenAll(exports);
            var snapshot = File.ReadAllText(await log.ExportAsync(target));
            Check(firstExports.All(File.Exists) && snapshot.Contains($"比赛日志状态：完整，场次 {earlier:N}") &&
                snapshot.Contains("尚未写完") && !snapshot.Contains("still-pending") &&
                !snapshot.Contains("点击后不应出现在导出内容"),
                "F8 must still export sealed matches and label the incomplete snapshot if the writer remains blocked.");
        }
        Check(log.TryFlush(TimeSpan.FromSeconds(3)) && File.ReadAllText(open).Contains("still-pending"),
            "Taking a partial export must not abandon pending writes.");
        var gaps = MatchLogReplay.Read(open).Evidence(current).Where(entry => entry.Kind == "capture-gap").ToArray();
        Check(gaps.Length <= 4 && gaps.Sum(entry => entry.Data.GetProperty("count").GetInt32()) == 8,
            "Repeated partial exports must keep gap notices bounded without losing the dropped entry counts.");
    }

    private static async Task CheckOverload(string root, string target)
    {
        var blocked = Path.Combine(root, "blocked.log");
        Directory.CreateDirectory(blocked);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var log = new PlaybackLog(blocked, _ => { entered.Set(); release.Wait(TimeSpan.FromSeconds(3)); },
            writeRetry: TimeSpan.Zero, pendingLimit: 3);
        log.Enqueue("首次受阻");
        Check(entered.Wait(TimeSpan.FromSeconds(3)), "The writer must hold the write failure while building the queue backlog.");
        Task<string> export;
        try
        {
            log.Enqueue("点击前第一条");
            log.Enqueue("点击前第二条");
            for (var i = 0; i < 3; i++) log.Enqueue("点击前超过暂存上限");
            export = log.ExportAsync(target);
            for (var i = 0; i < 7; i++) log.Enqueue("点击后超过暂存上限");
            Directory.Delete(blocked);
        }
        finally { release.Set(); }
        var snapshot = File.ReadAllText(await export);
        Check(snapshot.Contains("遗漏 3 条记录") && !snapshot.Contains("遗漏 7 条记录") &&
            snapshot.Contains("点击前第二条"), "Snapshot exclusions must follow the click boundary, even when the writer is overloaded.");
        Check(log.TryFlush(TimeSpan.FromSeconds(3)) && File.ReadAllText(blocked).Contains("遗漏 7 条记录"),
            "The live log must later account for drops after the save.");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidDataException(message);
    }
}
