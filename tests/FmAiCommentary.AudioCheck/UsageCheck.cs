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
            ledger.ObserveMatch(42, 1200, 0, 0, MatchMode.Highlights, false);
            var late = ledger.BeginText(false);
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
            late(1000000, 20);
            late(1000000, 20);
            ledger.BeginText(true)(null, 4);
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
                    await search.Search(new("球队", "甲队", "", "队史"), "2026-11-02",
                        new("test", "", "https://test.invalid/responses", ModelChoice.Responses), _ => { }, default);
                    throw new Exception("搜索不受支持时应继续使用已有资料。");
                }
                catch (BackgroundSearchUnavailable) { }
            }
            var month = await ledger.ReadAsync(30);
            if (month.Matches != 1 || month.Input != 151 || month.UnknownInput != 1 ||
                month.Output != 21 || month.Voice != 8 || month.Start != now.Date.AddDays(-29))
                throw new Exception("最近 30 天的场数、合计或未知用量有误。");
            var all = await new UsageLedger(directory, () => now).ReadAsync(0);
            if (all.Matches != 2 || all.Input != 1000151 || all.Output != 41 || all.Start != new DateTime(2026, 10, 1))
                throw new Exception("重启后跨日回包或重复回调统计有误。");
            var firstDay = File.ReadLines(Path.Combine(directory, "2026-10-01.jsonl")).Where(line => line.Length > 0)
                .Select(line => JsonNode.Parse(line)).ToArray();
            if (firstDay.Length != 2 || (string)firstDay[0]["Kind"] != "match" || (string)firstDay[1]["Kind"] != "text" ||
                (string)firstDay[0]["Id"] != (string)firstDay[1]["Match"] || (int)firstDay[1]["Input"] != 1000000)
                throw new Exception("迟到请求必须保留开赛当天的时间和第一场的编号。");
            await CheckLoadNotifications(Path.Combine(directory, "load"), now);
            await CheckConnectionRequestsAndRecovery(Path.Combine(directory, "recovery"), now);

        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        Console.WriteLine("用量统计检查通过。");
    }

    private static async Task CheckLoadNotifications(string directory, DateTime now)
    {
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
