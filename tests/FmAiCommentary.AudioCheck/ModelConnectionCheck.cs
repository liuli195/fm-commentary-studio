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
        (int?, int?) usage = default;
        var client = new TextModelClient(http, _ => (i, o) => usage = (i, o));
        Check(await client.WriteAsync(new ModelChoice("a", "a", draft), "开球") == "开球！" && usage == (16, 4), "消息回复和缓存输入用量");
        await CheckButtons();
        Console.WriteLine("模型连接检查通过。");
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
            return Reply("""{"event":"audio","audio":"AQI="}""" + "\n" +
                """{"event":"final","is_final":true,"reason":"TTS_STREAM_FINAL_REASON_CLOSED"}""");
        }));
        var charges = new System.Collections.Generic.List<SpeechRequestUsage>();
        int sent = 0, known = 0, unknown = 0;
        var writer = new TextModelClient(http, connectionTest =>
        {
            Check(connectionTest, "测试写词用量必须标为无场次");
            sent++;
            return (input, output) =>
            {
                if (input == null && output == null) unknown++;
                else if (input == 7 && output == 3) known++;
            };
        });
        var speech = new DoubaoSpeechClient(http, charges.Add);
        var text = new ModelConnectionTest(ModelChoices.Text, writer, speech, TimeSpan.FromSeconds(1));
        var voice = new ModelConnectionTest(ModelChoices.Voice, writer, speech);
        var late = text.TestAsync(writerDraft);
        Check(text.Pending, "测试期间显示正在测试");
        await text.TestAsync(writerDraft);
        Check(requests == 1, "同一模型不能重复发请求");
        await voice.TestAsync(voiceDraft);
        Check(voice.Status == "连接成功" && text.Pending && charges.Count == 2 &&
            charges[0].Purpose == SpeechPurpose.ConnectionTest && charges[0].Characters == 2, "两项测试独立，配音按实际字符上报");
        text.Reset();
        Check(text.Status == "尚未测试" && voice.Status == "连接成功", "修改只清本项");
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
    }

    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
