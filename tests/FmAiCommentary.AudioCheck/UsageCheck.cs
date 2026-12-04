using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class UsageCheck
{
    internal static async Task Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var now = new DateTime(2026, 10, 1, 23, 59, 0);
            var ledger = new UsageLedger(directory, () => now);
            var late = ledger.BeginText(false);
            now = new DateTime(2026, 11, 2);
            ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Idle, false);
            ledger.ObserveMatch(42, 0, 0, 0, MatchMode.Highlights, true);
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            ledger.ObserveMatch(42, 2, 0, 0, MatchMode.Replay, false);
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            ledger.EndMatch();
            ledger.ObserveMatch(42, 1, 0, 0, MatchMode.Highlights, false);
            var voice = new SpeechRequestUsage(Guid.NewGuid(), SpeechPurpose.ConnectionTest, 8);
            ledger.BeginSpeech(voice)();
            ledger.BeginSpeech(voice with { Result = "完成" })();
            ledger.BeginSpeech(voice)();
            late(1000000, 20);
            late(1000000, 20);
            ledger.BeginText(true)(null, 4);
            using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content = new StringContent("""{"usage":{"input_tokens":120,"output_tokens":10}}""") })));
            var search = new BackgroundSearchClient(http, ledger.BeginText);
            try { await search.Search(new("球队", "甲队", "", "队史"), "2026-11-02",
                new("test", "", "https://test.invalid/responses", ModelChoice.Responses), _ => { }, default); }
            catch (BackgroundSearchUnavailable) { }
            var month = await ledger.ReadAsync(30);
            if (month.Matches != 2 || month.Input != 120 || month.UnknownInput != 1 ||
                month.Output != 14 || month.Voice != 8 || month.Start != now.Date.AddDays(-29))
                throw new Exception("最近 30 天的场数、合计或未知用量有误。");
            var all = await new UsageLedger(directory, () => now).ReadAsync(0);
            if (all.Input != 1000120 || all.Output != 34 || all.Start != new DateTime(2026, 10, 1))
                throw new Exception("重启后跨日回包或重复回调统计有误。");
            await CheckConnectionRequestsAndRecovery(Path.Combine(directory, "recovery"), now);

        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        Console.WriteLine("用量统计检查通过。");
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
            UsageTotals.Display(1000000) != "100 万" || UsageTotals.Display(10000000000) != "100 亿")
            throw new Exception("跨日的时间范围或大数字有误。");

        File.AppendAllText(Directory.GetFiles(directory).Single(), "{");
        now = now.AddDays(-8);
        await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Run(() => ledger.BeginText(false)(1, 2))));
        await ledger.ReadAsync(0);
        all = await new UsageLedger(directory, () => now).ReadAsync(0);
        if (all.Warning.Length == 0 || all.Input != 120000024 || all.Output != 51 || all.Voice != 2)
            throw new Exception("并发写入或坏尾重启恢复有误。");

    }
}
