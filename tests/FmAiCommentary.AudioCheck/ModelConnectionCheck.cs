using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class ModelConnectionCheck
{
    internal static async Task Run()
    {
        var draft = new JsonObject { ["apiType"] = "anthropic-messages", ["model"] = "writer",
            ["endpoint"] = "https://writer.invalid/custom/messages", ["apiKey"] = "sample-secret" };
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            Check(request.RequestUri.AbsoluteUri == "https://writer.invalid/custom/messages" &&
                request.Headers.Authorization == null && request.Headers.GetValues("x-api-key").Single() == "sample-secret" &&
                request.Headers.GetValues("anthropic-version").Single() == "2023-06-01" &&
                (int)body["max_tokens"] > 0 && (string)body["model"] == "writer" &&
                (string)body["messages"][0]["role"] == "user" && (string)body["messages"][0]["content"] == "开球", "消息请求格式");
            return Reply("""{"type":"message","role":"assistant","content":[{"type":"thinking","thinking":"跳过"},{"type":"text","text":"开球！"}],"usage":{"input_tokens":8,"cache_creation_input_tokens":3,"cache_read_input_tokens":5,"output_tokens":4}}""");
        }));
        (int?, int?, int?, int?) usage = default;
        var client = new TextModelClient(http, (_, _, _) =>
            new(Guid.NewGuid(), () => (input, output, _, read, written) => usage = (input, output, read, written), _ => { }));
        Check(await client.WriteAsync(new ModelChoice("a", "a", draft), "开球") == "开球！" &&
            usage == (16, 4, 5, 3), "消息回复、总输入和独立缓存读写量");
        await CheckIncompleteResponses();
        await CheckOutputLimits();
        await CheckButtons();
        Console.WriteLine("模型连接检查通过。");
    }

    private static async Task CheckIncompleteResponses()
    {
        var draft = new JsonObject { ["apiType"] = "responses", ["model"] = "test", ["endpoint"] = "https://writer.invalid/write" };
        var choice = new ModelChoice("test", "test", draft);
        foreach (var (status, reason, hasUsage, text, test, succeeds) in new[]
        {
            ("failed", null, true, "", false, false), ("incomplete", "max_output_tokens", true, "好", false, false),
            ("failed", null, false, "", true, false), ("incomplete", "max_output_tokens", true, "好", true, true),
            ("incomplete", "content_filter", true, "前半句", true, false), ("incomplete", null, true, "好", true, false),
            ("incomplete", "max_output_tokens", true, "", true, false), ("incomplete", "max_output_tokens", true, "……！", true, false),
            ("completed", null, true, "。", true, false),
        })
        {
            var message = new { type = "message", role = "assistant", status, content = new[] { new { type = "output_text", text } } };
            var frame = System.Text.Json.JsonSerializer.Serialize(new { type = "response." + status, response = new { status,
                incomplete_details = reason == null ? null : new { reason },
                usage = hasUsage ? new { input_tokens = 12, output_tokens = 10 } : null, output = new[] { message } } });
            using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Reply("data: " + frame + "\n\n"))));
            int reports = 0;
            (int?, int?) counts = default;
            var writer = new TextModelClient(http, (_, _, _) =>
                new(Guid.NewGuid(), () => (input, output, _, _, _) => { reports++; counts = (input, output); }, _ => { }));
            if (test)
            {
                var connection = new ModelConnectionTest(ModelChoices.Text, writer, null);
                await connection.TestAsync(draft);
                Check((connection.Status == "连接成功") == succeeds, "测试不完整的回包时，必须已经返回可用正文");
            }
            else
            {
                try { await writer.WriteAsync(choice, "一句话"); throw new Exception("普通写词接受了失败回包"); }
                catch (Exception error) when (error is System.Text.Json.JsonException or InvalidDataException) { }
            }
            Check(reports == 1 && counts == (hasUsage ? ((int?)12, (int?)10) : default), "失败或中断回包需要一次性报告服务实际返回的用量");
        }
    }

    private static async Task CheckOutputLimits()
    {
        foreach (var (format, host, field) in new[]
        {
            ("responses", "writer.invalid", "max_output_tokens"), ("anthropic-messages", "writer.invalid", "max_tokens"),
            ("chat-completions", "api.openai.com", "max_completion_tokens"), ("chat-completions", "api.deepseek.com", "max_tokens"),
            ("chat-completions", "custom.invalid", (string)null),
        })
        {
            JsonObject body = null;
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                body = JsonNode.Parse(await request.Content.ReadAsStringAsync()).AsObject();
                return Reply(format switch
                {
                    "responses" => """{"status":"completed","output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"好"}]}]}""",
                    "anthropic-messages" => """{"type":"message","role":"assistant","content":[{"type":"text","text":"好"}]}""",
                    _ => """{"choices":[{"message":{"content":"好"}}]}""",
                });
            }));
            var draft = new JsonObject { ["apiType"] = format, ["model"] = "test", ["apiKey"] = "sample", ["endpoint"] = $"https://{host}/write" };
            var check = new ModelConnectionTest(ModelChoices.Text, new TextModelClient(http), null);
            await check.TestAsync(draft);
            Check(check.Status == "连接成功", "有效回复应连通");
            if (field != null)
                Check((int?)body[field] is >= 16 and <= 256, $"连接测试需使用服务的输出上限 {format} {field}");
            else
                Check(body.Count == 3 && (string)body["reasoning_effort"] == "none",
                    "自填聊天服务使用通用请求字段并尝试关闭思考");
        }
    }

    private static async Task CheckButtons()
    {
        var writerDraft = new JsonObject { ["model"] = "deepseek-test", ["apiType"] = "chat-completions",
            ["endpoint"] = "https://deepseek.invalid/chat/completions", ["apiKey"] = "sample-secret" };
        var voiceDraft = new JsonObject { ["provider"] = DoubaoSpeechClient.Provider, ["model"] = DoubaoSpeechClient.Model,
            ["voice"] = "sample-voice", ["apiKey"] = "voice-sample" };
        var held = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timedOut = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var samples = new byte[DoubaoSpeechClient.SampleRate / 2];
        for (var i = 0; i < samples.Length; i += 2)
            BitConverter.TryWriteBytes(samples.AsSpan(i), (short)(4000 * Math.Sin(i * 0.06)));
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            if (request.RequestUri.Host == "deepseek.invalid")
            {
                var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
                Check(request.RequestUri.AbsolutePath == "/chat/completions" && request.Headers.Authorization.Parameter == "sample-secret" &&
                    (string)body["model"] == "deepseek-test" && (string)body["messages"][0]["content"] != "", "聊天请求须用当前资料");
                return ++requests switch
                {
                    1 => await held.Task,
                    2 => Reply("not json"),
                    3 => Reply("""{"choices":[{"message":{"content":" "}}],"usage":{"prompt_tokens":7,"completion_tokens":3}}"""),
                    4 => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("sample-secret") },
                    5 => Reply("""{"choices":[{"message":{"content":"好"}}]}"""),
                    _ => await timedOut.Task,
                };
            }
            Check(request.RequestUri.AbsolutePath.Contains("/sample-voice/") &&
                request.Headers.GetValues("X-Api-Key").Single() == "voice-sample", "配音用当前音色和密钥");
            return Reply($$"""{"event":"audio","audio":"{{Convert.ToBase64String(samples)}}"}""" + "\n" +
                """{"event":"final","is_final":true,"reason":"TTS_STREAM_FINAL_REASON_CLOSED"}""");
        }));
        var charges = new System.Collections.Generic.List<SpeechRequestUsage>();
        int sent = 0, known = 0, unknown = 0;
        var writer = new TextModelClient(http, (connectionTest, _, _) =>
        {
            Check(connectionTest, "测试写词用量必须标为无场次");
            sent++;
            return new(Guid.NewGuid(), () => (input, output, _, _, _) =>
            {
                if (input == null && output == null) unknown++;
                else if (input == 7 && output == 3) known++;
            }, _ => { });
        });
        var speech = new DoubaoSpeechClient(http, charges.Add);
        var diagnostics = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var text = new ModelConnectionTest(ModelChoices.Text, writer, speech, TimeSpan.FromSeconds(1), diagnostics.Enqueue);
        var voice = new ModelConnectionTest(ModelChoices.Voice, writer, speech, report: diagnostics.Enqueue);
        var late = text.TestAsync(writerDraft);
        Check(text.Pending, "测试期间显示正在测试");
        await text.TestAsync(writerDraft);
        Check(requests == 1, "同一模型不能重复发请求");
        await voice.TestAsync(voiceDraft);
        Check(voice.Status == "连接成功" && text.Pending && charges.Count == 2 &&
            charges[0].Purpose == SpeechPurpose.ConnectionTest && charges[0].Characters == 2, "两项测试独立，配音按实际字符上报");
        foreach (var invalid in new[] { new byte[samples.Length], new byte[] { 1, 2 } })
        {
            samples = invalid;
            await voice.TestAsync(voiceDraft);
            Check(voice.Status.Contains("连接失败") && voice.Status.Contains("音频"), "完全无声或只有一个采样的音频不能算连通");
        }
        text.Reset();
        Check(text.Status == "尚未测试" && voice.Status.Contains("连接失败"), "修改只清本项");
        for (var n = 2; n <= 4; n++)
        {
            await text.TestAsync(writerDraft);
            Check(text.Status.StartsWith("连接失败") && !text.Status.Contains("sample-secret"), "失败可重试，诊断隐藏密钥");
        }
        Check(sent == 4 && known == 1 && unknown >= 2, "空文本仍计用量，错误回包记为未知");
        held.SetResult(Reply("""{"choices":[{"message":{"content":"旧回复"}}]}"""));
        await late;
        Check(text.Status.StartsWith("连接失败"), "旧结果不能覆盖新测试");
        await text.TestAsync(writerDraft);
        Check(text.Status == "连接成功", "有效文本即可成功");
        await text.TestAsync(writerDraft);
        Check(text.Status.Contains("超时") && !text.Pending && requests == 6, "即便服务不响应取消也必须及时结束");
        timedOut.SetResult(Reply("{}"));
        writerDraft["endpoint"] = "";
        await text.TestAsync(writerDraft);
        Check(text.Status.Contains("地址") && requests == 6, "地址无效不能发请求");
        using var badHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Reply("""{"event":"audio","audio":"?"}"""))));
        var bad = new ModelConnectionTest(ModelChoices.Voice, writer, new DoubaoSpeechClient(badHttp));
        await bad.TestAsync(voiceDraft);
        Check(bad.Status.StartsWith("连接失败") && bad.Status.Contains("音频"), "坏音频不能成功");
        var logDirectory = Directory.CreateTempSubdirectory("fm-model-diagnostic-");
        var logPath = Path.Combine(logDirectory.FullName, "probe.log");
        try
        {
            var log = new PlaybackLog(logPath, _ => { });
            foreach (var item in diagnostics)
                log.Enqueue(item);
            Check(log.TryFlush(TimeSpan.FromSeconds(3)), "连接日志要写完");
            var saved = File.ReadAllLines(logPath);
            Check(saved.Any(item => item.Contains("配音，成功，耗时")) &&
                saved.Any(item => item.Contains("写词，服务拒绝（状态 401）")) &&
                saved.Any(item => item.Contains("写词，超时或取消")) &&
                saved.All(item => !item.Contains("sample-secret") && !item.Contains("deepseek.invalid")),
                "连接测试日志应保留结果及耗时，同时排除虚构密钥和地址");
        }
        finally
        {
            File.Delete(logPath);
            logDirectory.Delete();
        }
    }

    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
