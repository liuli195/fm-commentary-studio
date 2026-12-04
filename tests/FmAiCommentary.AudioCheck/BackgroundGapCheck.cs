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
    private static readonly BackgroundSearchSettings enabled = new("model", "local", "https://example.invalid/v1/responses", ModelChoice.Responses);
    private static readonly BackgroundScope scope = BackgroundScope.For(new("南岸", "北城", "示例杯"), "2026-10-10",
        Array.Empty<MatchPlayer>(), null) with { Career = "career-a" };
    private static readonly BackgroundSubject news = scope.Team("Home") with { Question = "近期新闻" };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static async Task Run(string root)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach (var region in new[] { "th-TH", "ar-SA", "zh-CN" })
            {
                System.Globalization.CultureInfo.CurrentCulture = new(region);
                var actual = SavedMatchHistory.CalendarDate(2026, 10, 10);
                Check(actual == "2026-10-10", $"Game date in {region} became {actual}.");
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
        var commonStory = "南岸在杯赛决赛击败北城。";
        using (var sharedSource = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            using var query = BackgroundPreparationCheck.ReadQuery(body.RootElement);
            return BackgroundPreparationCheck.Cited(query.RootElement.GetProperty("名称").GetString(), statement: commonStory);
        })))
        {
            var seen = new ConcurrentQueue<string>();
            using var shared = new MatchBackground(Path.Combine(root, "same-match-fact"), new BackgroundSearchClient(sharedSource), seen.Enqueue);
            shared.Prepare(scope, enabled);
            await BackgroundPreparationCheck.Until(() => seen.Count(entry => entry.Contains("已就绪")) == 2, "Shared history was never checked for all three subjects.");
            Check(shared.Ready(scope).Length == 1, "The same dated story under the clubs and cup must occupy only one entry.");
            commonStory = "南岸夺得示例杯首冠。";
            var clubAndCup = scope with { Subjects = scope.Subjects.Where(s => s.Name != "北城").ToArray() };
            var namedLog = new ConcurrentQueue<string>();
            using var named = new MatchBackground(Path.Combine(root, "named-club-and-cup"), new BackgroundSearchClient(sharedSource), namedLog.Enqueue);
            named.Prepare(clubAndCup, enabled);
            await BackgroundPreparationCheck.Until(() => namedLog.Count(entry => entry.Contains("已就绪")) == 2, "Club and cup were not checked.");
            Check(named.Ready(clubAndCup).Length == 1, "An explicitly named club winning a named cup was duplicated across the two subjects.");
            commonStory = "这支球队在当天启用了新球场。";
            var twoTeams = scope with { Subjects = scope.Subjects.Where(s => s.Kind == "球队").ToArray() };
            var separateLog = new ConcurrentQueue<string>();
            using var separate = new MatchBackground(Path.Combine(root, "separate-club-facts"), new BackgroundSearchClient(sharedSource), separateLog.Enqueue);
            separate.Prepare(twoTeams, enabled);
            foreach (var team in twoTeams.Subjects) separate.Opening(twoTeams, team, "home-ground");
            await BackgroundPreparationCheck.Until(() => separateLog.Count(entry => entry.Contains("已就绪")) == 3, "Both club histories were not queried.");
            var groundFacts = separate.Ready(twoTeams).Where(f => f.Subject.Question == "球队历史").ToArray();
            Check(groundFacts.Length == 2, "Two unrelated clubs opening different stadiums on the same day lost one verified fact.");
            await BackgroundPlaybackCheck.SameWordsDifferentClubs(groundFacts);
        }
        var time = DateTime.UtcNow.AddDays(-20);
        var calls = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        var hold = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitForGap = false;
        var fail = false;
        var noSource = false;
        var newsStory = "南岸在本场之前赢得比赛。";
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            using var query = BackgroundPreparationCheck.ReadQuery(body.RootElement);
            var name = query.RootElement.GetProperty("名称").GetString();
            var question = query.RootElement.GetProperty("问题").GetString();
            calls.Enqueue(question);
            if (waitForGap && question == "近期新闻") return await hold.Task;
            if (fail && question == "近期新闻") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return BackgroundPreparationCheck.Cited(name, eventDate: question == "近期新闻" ? "2026-10-01" : "1998-10-10", statement: question == "近期新闻" ? newsStory : name + "在本场之前赢得比赛。", includeSource: !noSource || question != "近期新闻" || name != "北城");
        }));
        string directory = Path.Combine(root, "gap-queue");
        using var b = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue, () => time);
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => b.Ready(scope).Length == 2, "Seed topics missing.");
        int Count(string q) => calls.Count(s => s == q);
        void Ask(string signal, BackgroundSubject subject) => b.Opening(scope, subject, signal);
        waitForGap = true;
        Ask("team/1", news);
        await BackgroundPreparationCheck.Until(() => Count("近期新闻") == 1, "A new team subject was never dispatched.");
        Ask("team/1", news);
        var pair = scope.Team("Home");
        Ask("pair/2", pair);
        Ask("pair/3", pair);
        b.Prepare(scope, enabled);
        Check(Count(pair.Question) == 0, "Another subject ran simultaneously with a pending web request.");
        await BackgroundPreparationCheck.Until(() => Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
            .Count(f => f.Contains(Path.DirectorySeparatorChar + "pending" + Path.DirectorySeparatorChar)) >= 2,
            "The second paid gap was not saved while the first was still blocked.");
        var nextCareer = scope with { Career = "career-b", Date = "1997-01-01" };
        b.Prepare(nextCareer, null);
        hold.TrySetResult(BackgroundPreparationCheck.Cited(news.Name, eventDate: "2026-10-01"));
        Check(b.Ready(nextCareer).Length == 0, "A future source from the old career was selected in the new one.");
        waitForGap = false;
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => Count(pair.Question) == 1 &&
            log.Any(x => x.Contains("已就绪：球队，近期新闻")), "Two held subjects did not resume under the restored settings.");
        Check(Count(pair.Question) == 1 && Count("近期新闻") <= 2, "Repeated eligible topics produced duplicate requests.");
        var before = Count("近期新闻");
        time = time.AddDays(7).AddSeconds(-1);
        Ask("team/4", news);
        Check(Count("近期新闻") == before, "News refreshed before seven real days.");
        time = time.AddSeconds(1);
        b.Prepare(scope, enabled);
        Check(Count("近期新闻") == before, "The elapsed time alone started a new search.");
        fail = true;
        Check(b.Opening(scope, news, "team/5").Reality.Any(f => f.Subject.Question == news.Question),
            "Refreshing discarded the earlier verified story before the network replied.");
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("503")), "A news refresh failure was not recorded.");
        fail = false;
        newsStory = "南岸在同一天宣布新球场正式启用。";
        time = time.AddMinutes(2);
        b.Prepare(scope, enabled);
        await BackgroundPreparationCheck.Until(() => log.Count(x => x.StartsWith("背景查询完成：近期新闻", StringComparison.Ordinal)) == 2,
            "A transient failure never released its queued work.");
        time = time.AddDays(7);
        Ask("team/6", news);
        await BackgroundPreparationCheck.Until(() => log.Count(x => x.Contains("已就绪：球队，近期新闻")) == 3,
            "The same fact was not refreshed when next requested.");
        Check(b.Ready(scope).Count(f => f.Subject.IsNews) == 2 && b.Ready(scope).Any(f => f.Text == newsStory && f.CheckedUtc == time),
            "Refreshing identical same-day evidence must replace the earlier check without adding another story.");
        using (var reload = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue, () => time))
        {
            reload.Prepare(scope, null);
            reload.Opening(scope, news, "team/restart");
            await BackgroundPreparationCheck.Until(() => reload.Ready(scope).Count(f => f.Subject.IsNews) == 2,
                "Restart lost one of two different verified facts for the same club, topic and day.");
        }
        var fixture = scope.Team("Away") with { Question = "近期新闻" };
        var priorNews = Count(fixture.Question);
        noSource = true;
        Ask("phase/half", fixture);
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("没有可核实")), "A missing fixture source was not recorded.");
        using var restart = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue, () => time);
        restart.Prepare(scope, enabled);
        restart.Opening(scope, fixture, "phase/half");
        await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("上次没有可靠来源")), "Missing-result cooldown was lost on restart.");
        Check(Count(fixture.Question) == priorNews + 1, "A reopened match repeated a missing search during its waiting period.");
        time = time.AddHours(24);
        restart.Prepare(scope, enabled);
        Check(Count(fixture.Question) == priorNews + 1, "An expired missing result refreshed without a new topic.");
        noSource = false;
        restart.Opening(scope, fixture, "phase/full");
        await BackgroundPreparationCheck.Until(() => Count(fixture.Question) == priorNews + 2, "A new topic failed to reuse its gap after 24 hours.");
        var absentDir = Path.Combine(root, "missing-cutoff");
        // A pair of clubs has the same key at two dates; the absence of a story at the first date says nothing about the second.
        using var emptyHttp = new HttpClient(new TestHttpHandler(_ =>
        {
            calls.Enqueue("两次截止日");
            return Task.FromResult(BackgroundPreparationCheck.Cited("南岸与北城", includeSource: false));
        }));
        using var empty = new MatchBackground(absentDir, new BackgroundSearchClient(emptyHttp), log.Enqueue, () => time);
        var onlyPair = new BackgroundScope(scope.Date, new[] { pair });
        var missingBefore = log.Count(x => x.Contains("没有可核实"));
        empty.Prepare(onlyPair, enabled);
        await BackgroundPreparationCheck.Until(() => log.Count(x => x.Contains("没有可核实")) > missingBefore, "Missing initial cutoff.");
        empty.Prepare(onlyPair with { Date = "2026-10-11" }, enabled);
        await BackgroundPreparationCheck.Until(() => Count("两次截止日") == 2, "Earlier missing result blocked a later cutoff.");
        var resumeDir = Path.Combine(root, "pending-restart");
        var pairCount = Count(pair.Question);
        using (var disabled = new MatchBackground(resumeDir, new BackgroundSearchClient(http), log.Enqueue, () => time))
        {
            disabled.Prepare(scope, null);
            disabled.Opening(scope, pair, "important");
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
        var knownFixture = new LeagueFixture(13, 21, 0, 2026, 1234, true);
        BackgroundScope Unknown(string session, LeagueFixture? game) => BackgroundScope.For(new("南岸", "北城", "示例杯"),
            scope.Date, Array.Empty<MatchPlayer>(), null, game).ForCareer(null, session, game);
        var first = Unknown("run-a", knownFixture);
        var afterRestart = Unknown("run-b", knownFixture);
        var anonymousDir = Path.Combine(root, "unidentified-restart");
        using (var off = new MatchBackground(anonymousDir, new BackgroundSearchClient(http), log.Enqueue, () => time))
        {
            off.Prepare(first, null);
            off.Opening(first, first.Team("Home"), "pair");
            await BackgroundPreparationCheck.Until(() => Directory.Exists(anonymousDir) &&
                Directory.EnumerateFiles(anonymousDir, "*.json", SearchOption.AllDirectories).Any(), "Missing public pending file.");
        }
        using var on = new MatchBackground(anonymousDir, new BackgroundSearchClient(http), log.Enqueue, () => time);
        var priorPairs = Count(pair.Question);
        on.Prepare(afterRestart, enabled);
        await BackgroundPreparationCheck.Until(() => Count(pair.Question) == priorPairs + 1,
            "An unidentified save lost its confirmed public fixture gap after restart.");
        Check(first.MatchKey != Unknown("run-c", knownFixture with { MatchId = 999 }).MatchKey &&
            Unknown("run-d", null).MatchKey != Unknown("run-e", null).MatchKey, "Unconfirmed fixtures shared pending work.");
        var swapped = BackgroundScope.For(new("北城", "南岸", "示例杯"), scope.Date, Array.Empty<MatchPlayer>(), null);
        Check(swapped.Opponents().Key == scope.Opponents().Key && swapped.Fixture().Key != scope.Fixture().Key &&
            (scope with { Date = "2026-10-11" }).Fixture().Key != scope.Fixture().Key, "Pair and fixture identities were conflated.");
    }
}
