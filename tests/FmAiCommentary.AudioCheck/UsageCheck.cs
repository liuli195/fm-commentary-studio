using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class UsageCheck
{
    private static Task<BackgroundRevision> Organize(BackgroundSearchClient client, string model = "test", Guid? matchId = null)
    {
        var scope = new BackgroundScope("2026-11-02", new[] { new BackgroundSubject("球队", "甲队", "", "队史") }) { UsageMatchId = matchId };
        return client.Organize(scope, Array.Empty<LibraryEntry>(), new(model, "", "https://test.invalid/responses", ModelChoice.Responses),
            DateTime.UtcNow, _ => { }, default);
    }

    internal static async Task Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var now = new DateTime(2026, 10, 1, 23, 59, 0);
            var ledger = new UsageLedger(directory, () => now);
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            var late = ledger.BeginText(false).Sent();
            var delayedReply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var delayedService = new HttpClient(new TestHttpHandler(_ => delayedReply.Task));
            var draft = new ModelChoice("draft", "不会被写入账本的显示名", new JsonObject {
                ["model"] = "delayed", ["apiType"] = ModelChoice.ChatCompletions, ["endpoint"] = "https://writer.invalid/private-url",
                ["apiKey"] = "private-key"
            });
            var writing = new TextModelClient(delayedService, ledger.BeginText).WriteAsync(draft, "private-prompt");
            if (!await ledger.FlushAsync()) throw new Exception("退出时应冲刷已发请求，不等待网络回报。");
            var pending = await ledger.ReadMatchesAsync();
            var reopened = await new UsageLedger(directory, () => now).ReadMatchesAsync();
            if (pending.Matches.Single().Models.SingleOrDefault(m => m.Model == "delayed") is not { Requests: 1, MissingInput: 1 } ||
                reopened.Matches.Single().Models.All(m => m.Model != "delayed"))
                throw new Exception("请求已发送但尚未回报，重开账本也应看见这次调用。");
            now = new DateTime(2026, 11, 2);
            // The game can briefly show a different view during an unsuccessful load.
            ledger.ObserveExit(outsideMatch: true, loadingSave: true);
            ledger.ObserveExit(outsideMatch: false, loadingSave: false);
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            ledger.ObserveMatch(42, 2, 0, 0, MatchMode.Replay, false);
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            ledger.ObserveMatch(42, 23000, 1, 0, MatchMode.Idle, false, atFullTime: true);
            ledger.ObserveMatch(42, 12, 0, 0, MatchMode.Replay, true);
            ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Idle, false);
            ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Highlights, true);
            var voice = new SpeechRequestUsage(Guid.NewGuid(), SpeechPurpose.ConnectionTest, 8);
            ledger.BeginSpeech(voice)();
            ledger.BeginSpeech(voice with { Result = "完成" })();
            ledger.BeginSpeech(voice)();
            delayedReply.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """{"choices":[{"message":{"content":"好"}}],"usage":{"prompt_tokens":9,"completion_tokens":0,"prompt_cache_hit_tokens":4,"prompt_tokens_details":{"cache_write_tokens":2}}}""") });
            await writing;
            late(1000000, 20);
            late(1000000, 20);
            ledger.BeginText(true).Sent()(null, 4);
            foreach (var (status, body) in new[] {
                (HttpStatusCode.BadRequest, """{"usage":{"input_tokens":120,"output_tokens":10}}"""),
                (HttpStatusCode.OK, """{"choices":[{"message":{"content":"没有联网结果"}}],"usage":{"prompt_tokens":31,"completion_tokens":7}}"""),
            })
            {
                using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
                    new HttpResponseMessage(status) { Content = new StringContent(body) })));
                var search = new BackgroundSearchClient(http, ledger.BeginText);
                try
                {
                    await Organize(search, matchId: ledger.MatchForFixture(42));
                    throw new Exception("搜索不受支持时应继续使用已有资料。");
                }
                catch (InvalidDataException) when (status == HttpStatusCode.OK) { }
                catch (BackgroundSearchRejected error) when (error.StatusCode == HttpStatusCode.BadRequest && status == HttpStatusCode.BadRequest) { }
            }
            using (var service = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                    Content = new StringContent("""{"choices":[{"message":{"content":"好"}}],"usage":{"prompt_tokens":0,"completion_tokens":0,"prompt_tokens_details":{"cached_tokens":0}}}""")
            }))))
            {
                var writer = new TextModelClient(service, ledger.BeginText);
                foreach (var model in new[] { "test", "second" })
                    await writer.WriteAsync(new ModelChoice("draft", "与模型名称不同的显示名", new JsonObject {
                        ["model"] = model, ["apiType"] = ModelChoice.ChatCompletions, ["endpoint"] = "https://test.invalid/chat"
                    }), "测试写词");
            }
            using (var service = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)))))
            {
                var speech = new DoubaoSpeechClient(service, prepareUsage: ledger.BeginSpeech);
                try
                {
                    await speech.SynthesizeAsync(new ModelChoice("v", "v", new JsonObject { ["provider"] = DoubaoSpeechClient.Provider,
                        ["model"] = DoubaoSpeechClient.Model, ["voice"] = "demo", ["apiKey"] = "demo-secret" }), "好", default);
                }
                catch (VoiceServiceException) { }
            }
            var month = await ledger.ReadAsync(30);
            if (month.VoiceRequests != 2 || month.Cache.Requests != 5)
                throw new Exception($"最近 30 天请求次数有误：写词 {month.Cache.Requests}，配音 {month.VoiceRequests}。");
            if (month.Matches != 1 || month.Input != 151 || month.UnknownInput != 1 ||
                month.Output != 21 || month.Voice != 10 || month.Start != now.Date.AddDays(-29))
                throw new Exception("最近 30 天的场数、合计或未知用量有误。");
            var all = await new UsageLedger(directory, () => now).ReadAsync(0);
            if (all.Matches != 2 || all.Input != 1000160 || all.Output != 41 || all.Start != new DateTime(2026, 10, 1) ||
                all.Cache is not { Read: 4, Missed: 5, Written: 2 })
                throw new Exception("重启后跨日回包或重复回调统计有误。");
            var history = await new UsageLedger(directory, () => now).ReadMatchesAsync();
            if (history.Matches.Length != 2 || history.Matches[0].Start != now ||
                history.Matches[1].Score != "1 比 0" || history.Matches[0].Score != "未记录" ||
                history.Matches[1].Models.Single(m => m.Model == null) is not { Input: 1000000, Cache: { Read: null } } ||
                history.Matches[1].Models.Single(m => m.Model == "delayed") is not { Input: 9, Cache: { Read: 4, Missed: 5 } })
                throw new Exception("重启后要按开场倒序，并保留原场终场比分和迟到用量。");
            var models = history.Matches[0].Models;
            if (models.Length != 3 || models.Single(m => m.Model == "test") is not { Requests: 3, Input: 151, Output: 17 } ||
                models.Single(m => m.Model == "second") is not { Requests: 1, Input: 0, MissingInput: 0,
                    Cache: { Read: 0, Missed: 0, HitRate: null, Written: null } } ||
                models.Single(m => m.Kind == "voice") is not { Model: DoubaoSpeechClient.Model, Requests: 1, Voice: 2 })
                throw new Exception("场次必须分开实际模型，合并联网搜索，并排除连接测试。");
            if (history.Find(null) != null || history.Find(history.Matches[1].Id)?.ListTitle != "2026-10-01 23:59\n未记录 对 未记录")
                throw new Exception("点选前无详情，列表应只有日期和对阵。");
            await CheckBackgroundAttribution(Path.Combine(directory, "background"), now);
            await CheckOldJournal(Path.Combine(directory, "old"), now);
            var firstDay = File.ReadLines(Path.Combine(directory, "2026-10-01.jsonl")).Where(line => line.Length > 0)
                .Select(line => JsonNode.Parse(line)).ToArray();
            var firstMatch = (string)firstDay[0]["Id"];
            if (firstDay.Length != 6 || (string)firstDay[0]["Kind"] != "match" ||
                firstDay.Skip(1).Any(row => (string)row["Kind"] is not ("textSent" or "textReceipt" or "textUsage") || (string)row["Match"] != firstMatch) ||
                firstDay.Any(row => row.ToJsonString().Contains("private-", StringComparison.Ordinal)))
                throw new Exception("迟到请求必须保留开赛当天的时间和第一场的编号。");
            await CheckPreMatchSearch(Path.Combine(directory, "prematch"), now);
            await CheckTeams(Path.Combine(directory, "teams"), now);
            await CheckLoadNotifications(Path.Combine(directory, "load"), now);
            await CheckConnectionRequestsAndRecovery(Path.Combine(directory, "recovery"), now);
            await CheckMissingReasons(Path.Combine(directory, "missing"), now);
            await CheckServiceReceipts(Path.Combine(directory, "receipts"), now);

        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        Console.WriteLine("用量统计检查通过。");
    }

    private static async Task CheckServiceReceipts(string directory, DateTime now)
    {
        var ledger = new UsageLedger(directory, () => now);
        var settings = new JsonObject
        {
            ["model"] = "writer", ["apiType"] = ModelChoice.Responses,
            ["endpoint"] = "https://test.invalid/v1/responses", ["apiKey"] = "test-key"
        };
        var writer = new ModelChoice("writer", "writer", settings);
        var holdResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<HttpMethod>();
        var localIds = new List<string>();
        var lookupCount = 0;
        using var service = new HttpClient(new TestHttpHandler(async (request, token) =>
        {
            requests.Add(request.Method);
            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri.AbsoluteUri != "https://test.invalid/v1/responses/resp_saved" ||
                    request.Headers.Authorization?.Parameter != "test-key")
                    throw new Exception("应只向原接口回查服务确认保存的原单。");
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(++lookupCount == 1 ? """{"id":"resp_saved","status":"in_progress"}""" :
                        """{"id":"resp_saved","status":"completed","usage":{"input_tokens":11,"output_tokens":0}}""")
                };
            }
            localIds.Add(request.Headers.GetValues("X-Client-Request-Id").Single());
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync(token));
            if (((JsonObject)body).ContainsKey("store") || (bool?)body["stream"] != true)
                throw new Exception("默认读取服务编号，用量回查沿用服务的保存规则。");
            if (localIds.Count == 1) await holdResponse.Task.WaitAsync(token);
            var result = new HttpResponseMessage(HttpStatusCode.OK);
            result.Headers.Add("x-request-id", localIds.Count == 1 ? "req_delayed" : "req_interrupted");
            result.Content = new StringContent(localIds.Count == 1
                ? """{"id":"resp_delayed","status":"completed","output":[{"type":"message","status":"completed","role":"assistant","content":[{"type":"output_text","text":"好"}]}],"usage":{"input_tokens":5,"output_tokens":2}}"""
                : "data: {\"type\":\"response.created\",\"response\":{\"id\":\"resp_saved\"}}\n\n");
            return result;
        }));

        var client = new TextModelClient(service, ledger.BeginText);
        using var playback = new CancellationTokenSource();
        var writing = client.WriteAsync(writer, "写词", playback.Token, finishSentRequest: () => true);
        playback.Cancel();
        holdResponse.SetResult();
        if (await writing != "好") throw new Exception("播放放弃后应仍能收到已发请求的用量。");
        try { await client.WriteAsync(writer, "写词"); }
        catch (System.Text.Json.JsonException) { }
        if (await ledger.FlushOnExitAsync(TimeSpan.FromSeconds(3)) != (true, 0))
            throw new Exception("原单回查应在后台完成并写入账本。");
        var totals = await ledger.ReadAsync(0);
        if (!requests.SequenceEqual(new[] { HttpMethod.Post, HttpMethod.Post, HttpMethod.Get, HttpMethod.Get }) ||
            totals.Input != 16 || totals.Output != 2 || totals.UnknownInput != 0 || totals.UnknownOutput != 0)
            throw new Exception("必须用查询补原单用量，只算一次，保留服务确认的零。");
        var rows = File.ReadLines(Directory.GetFiles(directory).Single()).Where(line => line.Length > 0)
            .Select(line => JsonNode.Parse(line)).ToArray();
        foreach (var (localId, serviceId, responseId) in new[]
        {
            (localIds[0], "req_delayed", "resp_delayed"), (localIds[1], "req_interrupted", "resp_saved")
        })
        {
            var same = rows.Where(row => (string)row["Id"] == localId).ToArray();
            if (!same.Select(row => (string)row["Kind"]).SequenceEqual(new[] { "textSent", "textReceipt", "textReceipt", "textUsage" }) ||
                (string)same[1]["Receipt"]["RequestId"] != serviceId || (string)same[2]["Receipt"]["ResponseId"] != responseId)
                throw new Exception("一个本地编号必须串起发出、服务请求号、服务结果号和最终用量。");
        }

        var lateLedger = new UsageLedger(Path.Combine(directory, "late"), () => now);
        var releaseLookup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lateService = new HttpClient(new TestHttpHandler(async (request, token) =>
        {
            if (request.Method == HttpMethod.Get)
            {
                await releaseLookup.Task.WaitAsync(token);
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"resp_late","status":"completed","usage":{"input_tokens":3,"input_tokens_details":{"cached_tokens":2},"output_tokens":1}}""")
                };
            }
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"resp_late","store":true,"status":"completed","output":[{"type":"message","status":"completed","role":"assistant","content":[{"type":"output_text","text":"好"}]}],"usage":{"input_tokens":3}}""")
            };
        }));
        var ready = new TextModelClient(lateService, lateLedger.BeginText).WriteAsync(writer, "写词");
        try
        {
            if (await ready.WaitAsync(TimeSpan.FromSeconds(2)) != "好" ||
                !await lateLedger.FlushAsync() ||
                await new UsageLedger(Path.Combine(directory, "late"), () => now).ReadAsync(0) is not { Input: 3, UnknownInput: 0, UnknownOutput: 1 })
                throw new Exception("台词和已确认的输入用量应先就绪，原单在后台核对缺项。");
        }
        finally { releaseLookup.TrySetResult(); }
        if (await lateLedger.FlushOnExitAsync(TimeSpan.FromSeconds(3)) != (true, 0) ||
            await lateLedger.ReadAsync(0) is not { Input: 3, Output: 1, UnknownInput: 0, Cache: { Read: 2, Missed: 1 } })
            throw new Exception("后台回查结束应将同一笔的用量补到账本。");

        var supplement = lateLedger.BeginText(true).Sent();
        supplement(10, null, cacheRead: 15);
        supplement(99, 2, cacheRead: 8, cacheWrite: 8);
        supplement(10, 20, cacheRead: 4, cacheWrite: 3);
        supplement(10, 20, cacheRead: 9, cacheWrite: 9);
        var reopened = new UsageLedger(Path.Combine(directory, "late"), () => now);
        if (!await lateLedger.FlushAsync() || await reopened.ReadAsync(0) is not
            { Input: 13, Output: 3, Cache: { Read: 6, Missed: 7, Written: 3 } })
            throw new Exception("重复回报只补齐相同输入的缺项，不重算已记录的用量和缓存。");

        var noStoreLedger = new UsageLedger(Path.Combine(directory, "not-stored"), () => now);
        var noStoreLookups = 0;
        using var noStoreService = new HttpClient(new TestHttpHandler(request =>
        {
            if (request.Method == HttpMethod.Get) noStoreLookups++;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"type\":\"response.created\",\"response\":{\"id\":\"resp_not_stored\"}}\n\n" +
                    """data: {"type":"response.completed","response":{"store":false,"status":"completed","output":[{"type":"message","status":"completed","role":"assistant","content":[{"type":"output_text","text":"好"}]}]}}""" +
                    "\n\n")
            };
            response.Headers.Add("x-request-id", "echo-test-key");
            return Task.FromResult(response);
        }));
        if (await new TextModelClient(noStoreService, noStoreLedger.BeginText).WriteAsync(writer, "写词") != "好" ||
            await noStoreLedger.FlushOnExitAsync(TimeSpan.FromSeconds(3)) != (true, 0) ||
            noStoreLookups != 0 || await noStoreLedger.ReadAsync(0) is not { UnknownInput: 1, UnknownOutput: 1 })
            throw new Exception("服务明确不保存结果时，应直接登记缺项且不查原单。");
        if (File.ReadAllText(Directory.GetFiles(Path.Combine(directory, "not-stored")).Single())
            .Contains("test-key", StringComparison.Ordinal))
            throw new Exception("服务误将访问密钥回显在编号里时，密钥不能进账本或日志。");
    }

    private static async Task CheckMissingReasons(string directory, DateTime now)
    {
        var diagnostics = new List<string>();
        var ledger = new UsageLedger(directory, () => now, message =>
        {
            if (message.Contains("，输入 ", StringComparison.Ordinal)) diagnostics.Add(message);
        });
        using var stop = new CancellationTokenSource();
        using var http = new HttpClient(new TestHttpHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("测试应在回包前取消请求。");
        }));
        var settings = new JsonObject
        {
            ["model"] = "writer", ["apiType"] = ModelChoice.ChatCompletions,
            ["endpoint"] = "https://test.invalid/chat"
        };
        var draft = new ModelChoice("writer", "writer", settings);
        var writing = new TextModelClient(http, ledger.BeginText).WriteAsync(draft, "测试写词", stop.Token);
        if (!await ledger.FlushAsync()) throw new Exception("应记录已发请求。");
        if ((await ledger.ReadAsync(0)).MissingTextReasons.GetValueOrDefault("没有结束记录（旧账或仍在等待）") != 1)
            throw new Exception("请求等待回包时，应显示没有结束记录。");
        var interruptedExit = await ledger.FlushOnExitAsync(TimeSpan.Zero);
        if (interruptedExit != (true, 1))
            throw new Exception("退出等待到时后，应保存现有记录并指出还有一笔未结账。");
        var closing = ledger.FlushOnExitAsync(TimeSpan.FromSeconds(3));
        if (closing.IsCompleted) throw new Exception("退出时应允许正在处理的取消先写入账本。");
        stop.Cancel();
        try { await writing; }
        catch (OperationCanceledException) { }
        if (await closing != (true, 0)) throw new Exception("应记录取消结果。");
        var file = Directory.EnumerateFiles(directory, "*.jsonl").Single();
        var rows = File.ReadLines(file).Where(line => line.Length > 0).Select(line => JsonNode.Parse(line)).ToArray();
        if (rows.Length != 2 || (string)rows[1]["Kind"] != "textUsage" ||
            (string)rows[1]["Id"] != (string)rows[0]["Id"] || (string)rows[1]["UsageReason"] != "请求取消")
            throw new Exception("已发后取消的写词请求应留下同一编号及未知用量的原因。");
        if (!diagnostics.Single().Contains($"请求 {(string)rows[0]["Id"]}，", StringComparison.Ordinal) ||
            !diagnostics.Single().Contains("请求取消", StringComparison.Ordinal))
            throw new Exception("诊断日志应能按同一编号查到原因。");

        const string partialReply = """{"choices":[{"message":{"content":"好"}}],"usage":{"prompt_tokens":7}}""";
        var cases = new (Func<Task<HttpResponseMessage>> Send, string Reason)[]
        {
            (() => Task.FromException<HttpResponseMessage>(new OperationCanceledException("传输超时", new TimeoutException())), "等待超时"),
            (() => Task.FromException<HttpResponseMessage>(new HttpRequestException()), "网络或连接失败"),
            (() => Reply(HttpStatusCode.TooManyRequests, "{}"), "服务拒绝（状态码 429）"),
            (() => Reply(HttpStatusCode.OK, "{"), "服务回复无法读取"),
            (() => Reply(HttpStatusCode.OK, partialReply), "服务未返回完整用量"),
            (() => Reply(HttpStatusCode.OK, partialReply.Replace("\"prompt_tokens\":7", "\"prompt_tokens\":0,\"completion_tokens\":0")), null),
        };
        foreach (var (send, reason) in cases)
        {
            using var service = new HttpClient(new TestHttpHandler(_ => send()));
            try { await new TextModelClient(service, ledger.BeginText).WriteAsync(draft, "测试写词"); }
            catch (Exception error) when (error is OperationCanceledException or HttpRequestException or System.Text.Json.JsonException) { }
            if (reason == null ? diagnostics[^1].Contains("未知", StringComparison.Ordinal) :
                !diagnostics[^1].Contains(reason, StringComparison.Ordinal))
                throw new Exception($"写词日志的用量和原因有误，预期：{reason ?? "用量完整"}。");
        }

        using var denied = new HttpClient(new TestHttpHandler(_ => Reply(HttpStatusCode.TooManyRequests, "{}")));
        try
        {
            await Organize(new BackgroundSearchClient(denied, ledger.BeginText));
        }
        catch (BackgroundSearchRejected) { }
        if (!await ledger.FlushAsync()) throw new Exception("重新打开前应写完真实账本中的测试记录。");
        var totals = await new UsageLedger(directory, () => now).ReadAsync(0);
        if (totals.Input != 7 || totals.Output != 0 || totals.UnknownInput != 6 || totals.UnknownOutput != 7 ||
            totals.MissingTextReasons.Values.Sum() != 7 || totals.MissingTextReasons.GetValueOrDefault("请求取消") != 1 ||
            totals.MissingTextReasons.GetValueOrDefault("服务拒绝（状态码 429）") != 2 ||
            totals.MissingTextReasons.ContainsKey("没有结束记录（旧账或仍在等待）"))
            throw new Exception("重开账本后应保留原因、部分用量和确认为零的用量，原因按请求计数一次。");
        if (!totals.MissingTextNote().Contains("服务拒绝（状态码 429） 2 笔", StringComparison.Ordinal))
            throw new Exception("用量页面应显示来自账本的具体原因和笔数。");

        const string completedBackground = """{"status":"completed","output":[{"type":"web_search_call","status":"completed","action":{"type":"search"}},{"type":"message","role":"assistant","status":"completed","content":CONTENT}]}""";
        var badBackgroundReplies = new[]
        {
            """{"status":"failed","output":[]}""",
            completedBackground.Replace("CONTENT", "{}"),
            completedBackground.Replace("CONTENT", """[{"type":"output_text","text":"LONG"}]""").Replace("LONG", new string('长', 6001)),
            completedBackground.Replace("CONTENT", """[{"type":"output_text","text":"2024-01-01 | 甲队 | - | 测试资料","annotations":[{"type":"url_citation","start_index":"24","end_index":27}]}]"""),
        };
        foreach (var reply in badBackgroundReplies)
        {
            var before = diagnostics.Count;
            using var badBackground = new HttpClient(new TestHttpHandler(_ => Reply(HttpStatusCode.OK, reply)));
            var rejectedReply = false;
            try
            {
                await Organize(new BackgroundSearchClient(badBackground, ledger.BeginBackgroundSearch));
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException) { rejectedReply = true; }
            if (!rejectedReply || diagnostics.Count != before + 1 || !diagnostics[^1].StartsWith("背景搜索词元用量：", StringComparison.Ordinal) ||
                !diagnostics[^1].Contains("服务回复无法读取", StringComparison.Ordinal))
                throw new Exception("背景搜索应在核对服务回复后记录准确的用量原因。");
        }

        var connectionLog = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectionLedger = new UsageLedger(Path.Combine(directory, "connection"), () => now,
            result => connectionLog.TrySetResult(result));
        var connection = new ModelConnectionTest(ModelChoices.Text, new TextModelClient(http, connectionLedger.BeginText), null,
            TimeSpan.FromMilliseconds(100));
        await connection.TestAsync(settings);
        if (!(await connectionLog.Task.WaitAsync(TimeSpan.FromSeconds(3))).Contains("连接测试等待超时", StringComparison.Ordinal) ||
            !await connectionLedger.FlushAsync())
            throw new Exception("测试连接自身的限时应记录超时，不能混作手动取消。");

        static Task<HttpResponseMessage> Reply(HttpStatusCode status, string body) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private static async Task CheckBackgroundAttribution(string directory, DateTime now)
    {
        var ledger = new UsageLedger(directory, () => now);
        ledger.ObserveMatch(1, 1, 0, 0, MatchMode.Highlights, true);
        var a = (await ledger.ReadMatchesAsync()).Matches.Single().Id;
        var gaps = new MissingAudio();
        var cue = new CommentaryCue(CommentaryScene.Goal, "Home", 100, 0);
        gaps.Record("voice", cue, matchId: a);
        now = now.AddDays(1);
        ledger.ObserveMatch(2, 1, 0, 0, MatchMode.Highlights, true);
        var gap = gaps.Next("voice").Value;
        gaps.Record("voice", cue, matchId: ledger.MatchForFixture(2));
        if (gaps.Next("voice").Value.MatchId != null) throw new Exception("多场共同缺音不能猜成某一场。");
        using var service = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent("""{"choices":[{"message":{"content":"好"}}],"usage":{"prompt_tokens":12,"completion_tokens":1}}""")
        })));
        var writer = new TextModelClient(service, ledger.BeginText);
        var choice = new ModelChoice("writer", "writer", new JsonObject { ["model"] = "writer", ["apiType"] = ModelChoice.ChatCompletions,
            ["endpoint"] = "https://test.invalid/chat" });
        foreach (var owner in new Guid?[] { null, gap.MatchId })
        {
            try { await AdaptiveLineWriter.WriteAsync(writer, choice, cue.Scene, gap.Position, default, matchId: owner); }
            catch (InvalidDataException) { }
        }
        ledger.BeginSpeech(new(Guid.NewGuid(), SpeechPurpose.Starter, 8, Model: "speech"))();
        ledger.BeginSpeech(new(Guid.NewGuid(), SpeechPurpose.Adaptive, 4, Model: "speech", MatchId: gap.MatchId))();
        var history = await ledger.ReadMatchesAsync();
        var total = await ledger.ReadAsync(0);
        if (history.Matches[0].Models.Length != 0 || history.Find(a).Models.Single(m => m.Kind == "text").Input != 12 ||
            history.Find(a).Models.Single(m => m.Kind == "voice").Voice != 4 || total.Input != 24 || total.Voice != 12)
            throw new Exception("通用打底只进总量。已核实来源的迟发补录归原场。");
    }

    private static async Task CheckOldJournal(string directory, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var id = Guid.NewGuid();
        string Entry(Guid record, string kind, int? input, int? output) => System.Text.Json.JsonSerializer.Serialize(new {
            Id = record, Time = now, Match = id, Kind = kind, Input = input, Output = output
        });
        var text = Entry(Guid.NewGuid(), "text", 4, 0);
        File.WriteAllLines(Path.Combine(directory, now.ToString("yyyy-MM-dd") + ".jsonl"), new[] {
            Entry(id, "match", null, null), text, text, Entry(Guid.NewGuid(), "text", null, 8),
            Entry(Guid.NewGuid(), "voice", null, null)
        });
        var history = await new UsageLedger(directory, () => now).ReadMatchesAsync();
        var match = history.Matches.Single();
        var writer = match.Models.Single(m => m.Kind == "text");
        var speech = match.Models.Single(m => m.Kind == "voice");
        if (history.Warning != "" || writer.Model != null || writer.Requests != 2 ||
            writer.Amount(writer.Input, writer.MissingInput) != "4（另有 1 笔未记录）" ||
            writer.Amount(writer.Output, writer.MissingOutput) != "8" ||
            speech.Amount(speech.Voice, speech.MissingVoice) != "未记录")
            throw new Exception("旧账缺少配音字符不是坏行，应保留已知笔数与用量。");
        File.AppendAllText(Directory.GetFiles(directory).Single(), "{");
        var damaged = await new UsageLedger(directory, () => now).ReadMatchesAsync();
        if (damaged.Warning == "" || damaged.Retry) throw new Exception("确实的坏行应提示，但不应反复重读。");
    }

    private static async Task CheckPreMatchSearch(string directory, DateTime now)
    {
        var ledger = new UsageLedger(directory, () => now);
        using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) {
            Content = new StringContent("""{"usage":{"input_tokens":7,"output_tokens":1}}""")
        })));
        var client = new BackgroundSearchClient(http, ledger.BeginText);
        async Task Search(long id)
        {
            try { await Organize(client, "search", ledger.MatchForFixture(id)); }
            catch (BackgroundSearchRejected error) when (error.StatusCode == HttpStatusCode.BadRequest) { }
        }
        ledger.ObserveTeams(50, "主队", "客队");
        await Search(50);
        ledger.ObserveLoadResult(true);
        ledger.ObserveTeams(50, "甲", "乙");
        ledger.BeginSpeech(new(Guid.NewGuid(), SpeechPurpose.Streaming, 13, Model: "intro", MatchId: ledger.MatchForFixture(50)))();
        await Search(50);
        if ((await ledger.ReadMatchesAsync()).Matches.Length != 0) throw new Exception("赛前搜索不能提前算开场。");
        ledger.ObserveMatch(50, 0, 0, 0, MatchMode.Highlights, true);
        var first = (await ledger.ReadMatchesAsync()).Matches.Single();
        if (first.Opponents != "甲 对 乙" || first.Models.Length != 2 || !first.Models.Any(m => m.Input == 7 && m.Requests == 1) || !first.Models.Any(m => m.Voice == 13) ||
            (await ledger.ReadAsync(0)).Input != 14) throw new Exception("开赛后只纳入本次赛前搜索，读档前取消的搜索只进总量。");
        ledger.ObserveMatch(50, 23000, 0, 0, MatchMode.Idle, false, true);
        ledger.ObserveLoadResult(true);
        var reads = 0;
        bool Visible() { reads++; return true; }
        var (atLineup, beforeKickoff) = MatchCommentary.ReadLineupFrame(0, MatchMode.Idle, false, Visible);
        ledger.ObserveMatch(50, 0, 0, 0, MatchMode.Idle, false);
        ledger.ObserveTeams(50, "甲", "乙", beforeKickoff);
        if (!atLineup || reads != 1 || ledger.MatchForFixture(50) is not { } reserved || reserved == first.Id)
            throw new Exception("读档重踢的零时刻阵容帧，应读取一次阵容并保留新场的搜索归属。");
        if (MatchCommentary.ReadLineupFrame(0, MatchMode.Idle, true, Visible) != (true, false) ||
            MatchCommentary.ReadLineupFrame(0, MatchMode.Replay, false, Visible) != (false, false) || reads != 2)
            throw new Exception("开球或回放不能预留下一场，回放也无需读取阵容。");
        await Search(50);
        now = now.AddHours(1);
        ledger.ObserveMatch(50, 0, 0, 0, MatchMode.Highlights, true);
        var again = (await ledger.ReadMatchesAsync()).Matches;
        if (again.Length != 2 || again[0].Id == first.Id || again.Any(m => !m.Models.Any(row => row.Input == 7 && row.Requests == 1)) || again[0].Models.Any(m => m.Voice > 0))
            throw new Exception("重踢前的搜索须与上一次进场分开。");

        ledger.ObserveExit(true, false);
        ledger.ObserveTeams(51, "丙", "丁");
        await Search(51);
        ledger.ObserveExit(true, false);
        ledger.ObserveTeams(51, "丙", "丁");
        ledger.ObserveMatch(51, 500, 0, 0, MatchMode.Highlights, false);
        if ((await ledger.ReadMatchesAsync()).Matches.Single(m => m.Home == "丙").Models.Length != 0 ||
            (await ledger.ReadAsync(0)).Input != 28)
            throw new Exception("取消未开赛的对阵只保留时间总量。");

        using var stopped = new HttpClient(new TestHttpHandler(_ => throw new Exception()));
        stopped.Dispose();
        try
        {
            await new TextModelClient(stopped, ledger.BeginText).WriteAsync(new ModelChoice("x", "x", new JsonObject {
                ["apiType"] = ModelChoice.ChatCompletions, ["model"] = "never", ["endpoint"] = "https://test.invalid/chat"
            }), "不应发出");
        }
        catch (ObjectDisposedException) { }
        if ((await ledger.ReadMatchesAsync()).Matches.Any(m => m.Models.Any(row => row.Model == "never")))
            throw new Exception("发送前失败不能记调用。");
    }

    private static async Task CheckTeams(string directory, DateTime now)
    {
        var club = FixtureDisplayNames.ReadHeader(key => key switch
        {
            "ClubHomeTeamText" => "毕尔巴鄂竞技",
            "ClubAwayTeamText" => "巴塞罗那",
            _ => null
        });
        var nation = FixtureDisplayNames.ReadHeader(key => key switch
        {
            "NationHomeTeamText" => "西班牙",
            "NationAwayTeamText" => "法国",
            _ => null
        });
        var mixed = FixtureDisplayNames.ReadHeader(key => key switch
        {
            "ClubHomeTeamText" => "毕尔巴鄂竞技",
            "NationAwayTeamText" => "法国",
            _ => null
        });
        var legacy = FixtureDisplayNames.ReadHeader(key => key switch
        {
            "HomeTeamName" => "南岸",
            "AwayTeamName" => "北城",
            "CompetitionName" => "示例杯",
            _ => null
        });
        if (club is not { Home: "毕尔巴鄂竞技", Away: "巴塞罗那" } ||
            nation is not { Home: "西班牙", Away: "法国" } || mixed != null ||
            legacy is not { Home: "南岸", Away: "北城", Competition: "示例杯" })
            throw new Exception("计分栏必须按同组控件读取主客队，并保留原有标题读法。");

        var ledger = new UsageLedger(directory, () => now);
        // Muted opening: the verified team sheet can disappear before the first live frame.
        ledger.ObserveTeams(54, "甲", "乙");
        ledger.ObserveMatch(54, 100, 1, 0, MatchMode.Highlights, false);
        ledger.ObserveTeams(56, "别场", "资料");
        now = now.AddMinutes(2);
        ledger.ObserveMatch(55, 100, 2, 0, MatchMode.Highlights, false);
        ledger.ObserveMatch(55, 23001, 3, 0, MatchMode.Replay, false, true);
        var matches = (await ledger.ReadMatchesAsync()).Matches;
        if (matches[1].Opponents != "甲 对 乙" || matches[0].Opponents != "未记录 对 未记录" ||
            matches.Any(m => m.Score != "未记录" || m.Models.Length != 0))
            throw new Exception("静音场需保留赛前名称，不得使用别场名单、未完赛或回放比分。");
        ledger.ObserveMatch(55, 1200, 2, 0, MatchMode.Highlights, false);
        ledger.ObserveMatch(0, 23001, 9, 9, MatchMode.Idle, false, true);
        ledger.ObserveMatch(99, 23001, 8, 8, MatchMode.Idle, false, true);
        if ((await ledger.ReadMatchesAsync()).Matches is not [{ Score: "未记录" }, { Score: "未记录" }])
            throw new Exception("未知或别场编号的终场画面不能认作本场终场。");
        ledger.ObserveTeams(55, "丙", "丁");
        ledger.ObserveMatch(55, 23001, 2, 0, MatchMode.Idle, false, true);
        ledger.ConfirmFullTime(54, 9, 9);
        ledger.ObserveMatch(55, 1500, 1, 0, MatchMode.Replay, false);
        // Verified by the same fixture, full-time state and an explicitly hidden replay banner after the frame disappears.
        ledger.ConfirmFullTime(55, 3, 0);
        var finished = (await ledger.ReadMatchesAsync()).Matches;
        if (finished.Length != 2 || finished[0].Opponents != "丙 对 丁" || finished[0].Score != "3 比 0")
            throw new Exception("后到的球队和终场资料应补在原场。");
        ledger.ObserveMatch(57, 100, 0, 0, MatchMode.Highlights, false);
        var unnamed = ledger.MatchForFixture(57);
        ledger.ObserveMatch(58, 100, 0, 0, MatchMode.Highlights, false);
        ledger.ObserveTeams(58, club.Value.Home, club.Value.Away);
        var history = await ledger.ReadMatchesAsync();
        if (history.Find(unnamed)?.Opponents != "未记录 对 未记录" ||
            history.Find(ledger.MatchForFixture(58))?.Opponents != "毕尔巴鄂竞技 对 巴塞罗那")
            throw new Exception("当前计分栏的球队只能补在当前比赛，不能回填旧记录。");
    }

    private static async Task CheckLoadNotifications(string directory, DateTime now)
    {
        var sheet = Enumerable.Range(1, 22).Select(i => new MatchPlayer(i, i <= 11 ? "Home" : "Away", i.ToString()) { Starter = true }).ToArray();
        var partial = sheet.Skip(1).ToArray();
        if (!MatchPlayer.ConfirmedLineup(sheet) || MatchPlayer.ConfirmedLineup(partial) ||
            !MatchPlayer.ConfirmedLineup(partial.Append(sheet[0] with { Id = 30 }).ToArray()))
            throw new Exception("缺少首发时应暂停取材，补齐后可重新准备。");
        var history = new SaveHistorySession();
        var ledger = new UsageLedger(directory, () => now);
        history.LoadResult += ledger.ObserveLoadResult;
        ledger.ObserveMatch(42, 5, 0, 0, MatchMode.Highlights, true);
        history.Loading(null, true);
        history.Failed();
        ledger.ObserveExit(true, history.Pending);
        ledger.ObserveMatch(42, 5, 0, 0, MatchMode.Highlights, true);
        if ((await ledger.ReadAsync(0)).Matches != 1)
            throw new Exception("失败后回到同一开球画面不能再记一场。");

        ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
        history.Loading(null, true);
        history.Failed();
        ledger.ObserveMatch(42, 1201, 0, 0, MatchMode.Highlights, false);
        ledger.ObserveExit(true, history.Pending);
        if (!ledger.RetainingFailedLoad) throw new Exception("短暂离场时应保留额度及已播记录。");
        ledger.ObserveMatch(42, 1202, 0, 0, MatchMode.Highlights, false);
        if ((await ledger.ReadAsync(0)).Matches != 1)
            throw new Exception("失败通知先到，短暂离场后续踢应沿用原场。");

        ledger.ObserveMatch(42, 23000, 2, 1, MatchMode.Idle, false, atFullTime: true);
        history.Loading(null, true);
        history.ConfirmLoaded();
        history.Observe(true, false);
        ledger.ObserveExit(true, history.Pending);
        // A stale positive-clock frame must not consume the confirmed load or start a new match.
        ledger.ObserveMatch(42, 23000, 2, 1, MatchMode.Idle, false);
        ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Idle, false);
        if ((await ledger.ReadAsync(0)).Matches != 1) throw new Exception("确认读档还未开球时不能提前记场。");
        ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Highlights, true);
        ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Highlights, true);
        if ((await ledger.ReadAsync(0)).Matches != 2)
            throw new Exception("确认载入后同编号重踢应在明确开球时另记一场。");

        if (ledger.RetainingFailedLoad) throw new Exception("成功重载后应释放旧场状态。");
        var loadedGeneration = history.Generation;
        if (!history.Observe(false, true) || history.Generation != loadedGeneration + 1 ||
            history.Observe(false, true) || history.Generation != loadedGeneration + 1)
            throw new Exception("无存档路径时首次返回主菜单也必须清空上一个生涯的比赛资料。");
    }

    private static async Task CheckConnectionRequestsAndRecovery(string directory, DateTime now)
    {
        File.WriteAllText(directory, "阻止创建用量目录");
        var ledger = new UsageLedger(directory, () => now);
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new HttpClient(new TestHttpHandler(req => req.RequestUri.Host == "writer.invalid"
            ? reply.Task : Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        var writer = new TextModelClient(service, ledger.BeginText);
        var speech = new DoubaoSpeechClient(service, prepareUsage: ledger.BeginSpeech);
        var writerDraft = new JsonObject { ["apiType"] = ModelChoice.ChatCompletions, ["model"] = "sample",
            ["endpoint"] = "https://writer.invalid/chat" };
        var voiceDraft = new JsonObject { ["provider"] = DoubaoSpeechClient.Provider, ["model"] = DoubaoSpeechClient.Model,
            ["voice"] = "sample", ["apiKey"] = "sample" };
        var writing = new ModelConnectionTest(ModelChoices.Text, writer, speech).TestAsync(writerDraft);
        await new ModelConnectionTest(ModelChoices.Voice, writer, speech).TestAsync(voiceDraft);
        now = now.AddDays(8);
        reply.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
            """{"choices":[{"message":{"content":"好"}}],"usage":{"prompt_tokens":120000000,"completion_tokens":3}}""") });
        await writing;
        if ((await ledger.ReadAsync(0)).Warning.Length == 0) throw new Exception("未提示用量保存失败。");
        File.Delete(directory);
        var all = await ledger.ReadAsync(0);
        if (all.Warning.Length > 0 || all.Input != 120000000 || all.Output != 3 || all.Voice != 2 || all.Matches != 0)
            throw new Exception("未恢复两个实际发出的测试请求，或零场统计有误。");
        if ((await ledger.ReadAsync(7)).Input != 0 || UsageTotals.Display(all.Input) != "1.2 亿" ||
            UsageTotals.Display(9_999) != "9,999" || UsageTotals.Display(10_000) != "1 万" ||
            UsageTotals.Display(1_000_000) != "1 百万" || UsageTotals.Display(98_765_432) != "9.88 千万" ||
            UsageTotals.Display(99_999_950) != "1 亿" || UsageTotals.Display(99_999_999) != "1 亿" ||
            UsageTotals.Display(10_000_000_000) != "100 亿" || UsageTotals.Display(123_456_789_012) != "1,234.57 亿")
            throw new Exception("跨日的时间范围或大数字有误。");

        static float Width(string text) => text.Length;
        if (UsageTotals.Fit(123_456_789, 11, Width) != "123,456,789" ||
            UsageTotals.Fit(12_345_678, 9, Width) != "1.23 千万" ||
            UsageTotals.Fit(1_000_000, 4, Width) != "1 百万" ||
            UsageTotals.Fit(10_000_000, 4, Width) != "1 千万" ||
            UsageTotals.Fit(99_999_999, 3, Width) != "1 亿" ||
            UsageTotals.Fit(123_456_789, 1, Width) != "1 亿")
            throw new Exception("数字应优先显示能放下的精确值，再按实际宽度选择尽量准确的缩写。");
        if (UsageTotals.Fit(15_300_609_646, 20, Width, "", " 词元") != "15,300,609,646" ||
            UsageTotals.Fit(15_300_609_646, 14, Width, "", " 词元") != "153.01 亿" ||
            UsageTotals.Fit(15_300_609_646, 9, Width, "", " 词元") != "153 亿" ||
            UsageTotals.Fit(10_426, 7, Width, "", " 估算计费字符") != "10,426")
            throw new Exception("大数应使用量级相符的缩写与单位同排，小额估算计费应保留能放下的完整数字。");

        File.AppendAllText(Directory.GetFiles(directory).Single(), "{");
        now = now.AddDays(-8);
        await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Run(() => ledger.BeginText(false).Sent()(1, 2))));
        await ledger.ReadAsync(0);
        all = await new UsageLedger(directory, () => now).ReadAsync(0);
        if (all.Warning.Length == 0 || all.Input != 120000024 || all.Output != 51 || all.Voice != 2)
            throw new Exception("并发写入或坏尾重启恢复有误。");

    }
}
