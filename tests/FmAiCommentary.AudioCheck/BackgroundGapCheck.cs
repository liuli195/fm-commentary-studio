using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundGapCheck
{
    private static readonly BackgroundSearchSettings enabled = new("model", "local");
    private static readonly BackgroundScope scope = BackgroundScope.For(new("南岸", "北城", "示例杯"), "2026-10-10",
        Array.Empty<MatchPlayer>(), null) with { Career = "career-a" };
    private static readonly BackgroundSubject news = scope.Team("Home") with { Question = "近期新闻" };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static async Task Run(string root)
    {
        var time = DateTime.UtcNow.AddDays(-10);
        var calls = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        var hold = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitForGap = false;
        var fail = false;
        var noSource = false;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            using var query = JsonDocument.Parse(body.RootElement.GetProperty("input").GetString());
            var name = query.RootElement.GetProperty("名称").GetString();
            var question = query.RootElement.GetProperty("问题").GetString();
            calls.Enqueue(question);
            if (waitForGap && question == "近期新闻") return await hold.Task;
            if (fail && question == "近期新闻") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return BackgroundPreparationCheck.Cited(name, includeSource: !noSource || question != "本场比赛的赛前背景");
        }));
        string directory = Path.Combine(root, "gap-queue");
        using var b = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue, () => time);
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => b.Ready(scope).Length == 3, "Seed topics missing.");
        int Count(string q) => calls.Count(s => s == q);
        void Ask(string signal, BackgroundSubject subject) => b.Opening(scope, subject, null, signal);
        waitForGap = true;
        Ask("team/1", news);
        await BackgroundPreparationCheck.Until(() => Count("近期新闻") == 1, "A new team subject was never dispatched.");
        Ask("team/1", news);
        var pair = scope.Opponents();
        Ask("pair/2", pair);
        Ask("pair/3", pair);
        b.Prepare(scope, enabled);
        Check(Count("双方交锋往事") == 0, "Another subject ran simultaneously with a pending web request.");
        await BackgroundPreparationCheck.Until(() => Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
            .Count(f => f.Contains(Path.DirectorySeparatorChar + "pending" + Path.DirectorySeparatorChar)) >= 2,
            "The second paid gap was not saved while the first was still blocked.");
        var nextCareer = scope with { Career = "career-b", Date = "1997-01-01" };
        b.Prepare(nextCareer, null);
        hold.TrySetResult(BackgroundPreparationCheck.Cited(news.Name));
        Check(b.Ready(nextCareer).Length == 0, "A future source from the old career was selected in the new one.");
        waitForGap = false;
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => Count("双方交锋往事") == 1 &&
            log.Any(x => x.Contains("已就绪：球队，近期新闻")), "Two held subjects did not resume under the restored settings.");
        Check(Count("双方交锋往事") == 1 && Count("近期新闻") <= 2, "Repeated eligible topics produced duplicate requests.");
        var before = Count("近期新闻");
        time = time.AddDays(7).AddSeconds(-1);
        Ask("team/4", news);
        Check(Count("近期新闻") == before, "News refreshed before seven real days.");
        time = time.AddSeconds(1);
        b.Prepare(scope, enabled);
        Check(Count("近期新闻") == before, "The elapsed time alone started a new search.");
        fail = true;
        Check(b.Opening(scope, news, null, "team/5").Any(f => f.Subject.Question == news.Question),
            "Refreshing discarded the earlier verified story before the network replied.");
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("503")), "A news refresh failure was not recorded.");
        fail = false;
        time = time.AddMinutes(2);
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => log.Count(x => x.Contains("已就绪：球队，近期新闻")) == 2,
            "A transient failure never released its queued work.");
        var fixture = scope.Fixture();
        noSource = true;
        Ask("phase/half", fixture);
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("没有可核实")), "A missing fixture source was not recorded.");
        using var restart = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue, () => time);
        restart.Prepare(scope, enabled);
        restart.Opening(scope, fixture, null, "phase/half");
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("上次没有可靠来源")), "Missing-result cooldown was lost on restart.");
        Check(Count(fixture.Question) == 1, "A reopened match repeated a missing search during its waiting period.");
        time = time.AddHours(24);
        restart.Prepare(scope, enabled);
        Check(Count(fixture.Question) == 1, "An expired missing result refreshed without a new topic.");
        noSource = false;
        restart.Opening(scope, fixture, null, "phase/full");
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("已就绪：比赛")), "A new topic failed to reuse its gap after 24 hours.");
        var resumeDir = Path.Combine(root, "pending-restart");
        var pairCount = Count(pair.Question);
        using (var disabled = new MatchBackground(resumeDir, new BackgroundSearchClient(http), log.Enqueue, () => time))
        {
            disabled.Prepare(scope, null);
            disabled.Opening(scope, pair, null, "important");
            await BackgroundPreparationCheck.Until(() => Directory.Exists(resumeDir) &&
                Directory.EnumerateFiles(resumeDir, "*.json", SearchOption.AllDirectories).Any(),
                "A disabled missed opportunity was not saved as pending.");
        }
        using var resumed = new MatchBackground(resumeDir, new BackgroundSearchClient(http), log.Enqueue, () => time);
        resumed.Prepare(nextCareer, enabled);
        await BackgroundPreparationCheck.Until(() => resumed.Ready(nextCareer).Length == 0 && calls.Count > 0, "New career setup failed.");
        Check(Count(pair.Question) == pairCount, "A different career resumed an old fixture's pending work.");
        resumed.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => Count(pair.Question) == pairCount + 1, "Restart lost an eligible pending gap.");
        var swapped = BackgroundScope.For(new("北城", "南岸", "示例杯"), scope.Date, Array.Empty<MatchPlayer>(), null);
        Check(swapped.Opponents().Key == pair.Key && swapped.Fixture().Key != fixture.Key &&
            (scope with { Date = "2026-10-11" }).Fixture().Key != fixture.Key, "Pair and fixture identities were conflated.");
    }
}
