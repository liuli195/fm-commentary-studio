using System;
using System.IO;
using System.Linq;
using System.Collections.Concurrent;
using System.Threading;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundPreparationCheck
{
    internal static JsonDocument ReadQuery(JsonElement request)
    {
        var instructions = request.GetProperty("instructions").GetString();
        if (!instructions.Contains("直接证实这条事实及其发生日期") || !instructions.Contains("仅用于确认身份"))
            throw new InvalidDataException("The search request must distinguish a fact's dated source from an identity-only page.");
        var input = request.GetProperty("input");
        if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() != 1 ||
            input[0].GetProperty("role").GetString() != "user")
            throw new InvalidDataException("Search input must be a list with one user message.");
        var content = input[0].GetProperty("content");
        if (content.ValueKind != JsonValueKind.Array || content.GetArrayLength() != 1 ||
            content[0].GetProperty("type").GetString() != "input_text")
            throw new InvalidDataException("The user's search question must be sent as input_text.");
        return JsonDocument.Parse(content[0].GetProperty("text").GetString());
    }

    internal static async Task Until(Func<bool> condition, string failed)
    {
        for (var i = 0; i < 120 && !condition(); i++) await Task.Delay(15);
        if (!condition()) throw new InvalidDataException(failed);
    }

    internal static HttpResponseMessage Cited(string subject, string born = "-", bool includeSource = true, string toolStatus = "completed", string statement = null, string eventDate = "1998-10-10", bool doubleCitation = false)
    {
        statement ??= subject + "的球场在当天启用。";
        var prefix = $"{eventDate} | {subject} | {born} | {statement}";
        var text = prefix + (doubleCitation ? "[1] [2]。" : "[1]");
        var annotations = includeSource ? Enumerable.Range(0, doubleCitation ? 2 : 1).Select(i => new {
            type = "url_citation", url = "https://example.org/archive", title = "官方历史",
            start_index = prefix.Length + i * 4, end_index = prefix.Length + i * 4 + 3 }) : null;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
        {
            status = "completed", usage = new { input_tokens = 18, output_tokens = 12 },
            output = new object[]
            {
                new { type = "web_search_call", status = toolStatus, action = new { type = "search" } },
                new { type = "message", role = "assistant", status = "completed", content = new[]
                {
                    new { type = "output_text", text, annotations = annotations?.ToArray() ?? Array.Empty<object>() }
                } }
            }
        })) };
    }

    private static async Task CheckStreamedSearch(BackgroundSubject subject, string date)
    {
        using var cited = Cited(subject.Name);
        using var fixture = JsonDocument.Parse(await cited.Content.ReadAsStringAsync());
        var full = fixture.RootElement;
        static string Frame(object item) => "data: " + JsonSerializer.Serialize(item) + "\n\n";
        var done = string.Concat(full.GetProperty("output").EnumerateArray().Select((item, index) =>
            Frame(new { type = "response.output_item.done", output_index = index, item })));
        var completed = Frame(new { type = "response.completed", response = full });
        var empty = Frame(new { type = "response.completed", response = new { status = "completed", output = Array.Empty<object>() } });
        foreach (var (wire, kind, success) in new[] {
            (": keepalive\n\n" + completed, "application/json", true),
            (done + empty, "text/event-stream", true),
            (done, "text/event-stream", false) })
        {
            using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(wire, System.Text.Encoding.UTF8, kind) })));
            try
            {
                var fact = await new BackgroundSearchClient(http).Search(subject, date,
                    new("model", "", "http://localhost/v1/responses", ModelChoice.Responses), _ => { }, default);
                if (!success || fact?.Url != "https://example.org/archive")
                    throw new InvalidDataException("Streamed evidence or terminal status was lost.");
            }
            catch (JsonException) when (!success) { }
        }
    }

    private static async Task WriterGets(BackgroundFact[] facts, bool expected)
    {
        var names = new[] { new MatchPlayer(32, "Home", "林海") };
        var frame = new MatchSnapshot(1500, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var topic = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 1500, 15) { Team = "Home", Player = "林海" };
        var saved = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(32, 1, "旧甲", 1), new(32, 2, "旧乙", 1), new(32, 3, "旧丙", 1), new(32, 5, "旧东家", 8) });
        using var writing = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!prompt.Contains("\"效力过的球队\":\"旧东家\"") || !prompt.Contains("2026-10-08") || !prompt.Contains("2026-10-10") ||
                prompt.Contains("https://example.org/archive") != expected || prompt.Contains("1998-10-10") != expected ||
                !prompt.Contains("游戏内信息和现实信息有冲突时，以游戏内信息为准。"))
                throw new InvalidDataException("The production writer mixed or lost the dated sources.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content = """{"text":"无","direction":"平静","parameters":{}}""" } } } })) };
        }));
        var model = new ModelChoice("writer", "writer", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"writer"}""").AsObject());
        await new TacticalCommentary().WriteAsync(new TextModelClient(writing), model, frame, "上半场", new FixtureDisplayNames("主场", "旧东家", "示例杯"), names,
            highlight: (topic, ""), matchDate: "2026-10-10", saved: saved, real: facts);
    }

    private static async Task CheckNewsAge()
    {
        var history = new BackgroundSubject("球队", "老城", "", "球队历史");
        var news = history with { Question = "近期新闻" };
        var serviceDate = "2026-01-11";
        using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Cited("老城", eventDate: serviceDate))));
        var client = new BackgroundSearchClient(http);
        Task<BackgroundFact> Fetch(BackgroundSubject subject, string matchDate) => client.Search(subject, matchDate,
            new("model", "", "https://example.invalid/v1/responses", ModelChoice.Responses), _ => { }, default);
        var historical = await Fetch(history, "2027-02-07");
        if (historical == null || await Fetch(news, "2027-02-07") != null)
            throw new InvalidDataException("A year-old match result must qualify as history only.");
        await WriterGets(new[] { historical with { Subject = news, EventDate = "1998-10-10" } }, false);
        serviceDate = "2026-09-10";
        if (await Fetch(news, "2026-10-10") == null || await Fetch(news, "2026-10-11") != null)
            throw new InvalidDataException("Recent news must include day 30 and exclude day 31 at the match date.");
    }

    private static async Task CheckSharedModelSwitch(string directory, BackgroundScope scope)
    {
        var path = Path.Combine(directory, "shared-settings.json");
        File.WriteAllText(path, """
            {"activeTextModel":"legacy","textModels":[
                {"id":"legacy","model":"first-model","endpoint":"http://localhost:8444/any/chat","apiKey":"first-key"},
                {"id":"second","apiType":"responses","model":"second-model","endpoint":"http://localhost:8555/private/entry?rev=2","apiKey":"second-key"}],
             "backgroundSearch":{"enabled":true,"model":"ignored","apiKey":"ignored"}}
            """);
        var legacy = PluginConfiguration.Load(path);
        var calls = new ConcurrentQueue<string>();
        var log = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var model = body.RootElement.GetProperty("model").GetString();
            var url = request.RequestUri.AbsoluteUri;
            var auth = request.Headers.Authorization?.Parameter;
            calls.Enqueue(url);
            if (url == "http://localhost:8444/any/chat" && model == "first-model" && auth == "first-key" &&
                body.RootElement.TryGetProperty("messages", out _))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"choices":[{"message":{"content":"旧配置写词照常"}}]}""") };
            if (url == "http://localhost:8555/private/entry?rev=2" && model == "second-model" && auth == "second-key")
            {
                if (body.RootElement.TryGetProperty("tools", out _))
                {
                    using var query = ReadQuery(body.RootElement);
                    return Cited(query.RootElement.GetProperty("名称").GetString());
                }
                var text = body.RootElement.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString();
                if (text == "比赛情况") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """data: {"type":"response.completed","response":{"status":"completed","usage":{"input_tokens":7,"output_tokens":4},"output":[{"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","text":"同址写词"}]}]}}""" + "\n\n") };
            }
            throw new InvalidDataException("Unexpected destination, protocol, credentials or tool request.");
        }));
        using var research = new MatchBackground(Path.Combine(directory, "shared-switch"), new BackgroundSearchClient(http), log.Enqueue);
        research.Prepare(scope, legacy.BackgroundSearch);
        if (await new TextModelClient(http).WriteAsync(legacy.SelectedTextModel, "比赛情况") != "旧配置写词照常")
            throw new InvalidDataException("Existing chat writing configuration stopped working.");
        var second = PluginConfiguration.Select(path, ModelChoices.Text, "second");
        var usage = (0, 0);
        if (await new TextModelClient(http, (i, o) => usage = (i, o)).WriteAsync(second.SelectedTextModel, "比赛情况") != "同址写词" ||
            usage != (7, 4)) throw new InvalidDataException("The selected Responses writer lost its text or usage.");
        research.Prepare(scope, second.BackgroundSearch);
        await Until(() => research.Ready(scope).Length == 3, "Search did not use the literal writing endpoint.");
        research.Prepare(scope, legacy.BackgroundSearch);
        if (calls.Count != 5 || calls.Count(x => x == second.SelectedTextModel.Endpoint) != 4 || research.Ready(scope).Length != 3)
            throw new InvalidDataException("Legacy fallback or shared model requests used an unexpected address.");
    }

    private static async Task CheckFailures(string directory, BackgroundScope scope, HttpClient previous)
    {
        var cache = Path.Combine(directory, "unwritable");
        File.WriteAllText(cache, "regular file, not a directory");
        var failures = new ConcurrentQueue<string>();
        using var good = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Cited(scope.Subjects[0].Name))));
        using var unwritable = new MatchBackground(cache, new BackgroundSearchClient(good), failures.Enqueue);
        var one = scope with { Subjects = new[] { scope.Subjects[0] } };
        unwritable.Prepare(one, new("model", "credential", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await Until(() => failures.Any(x => x.Contains("保存失败")), "A failed local save was not reported.");
        if (unwritable.Ready(one).Length != 0) throw new InvalidDataException("A partially written fact was published.");

        foreach (var failure in new[] { "denied", "limited", "unsupported", "offline", "timeout", "no-citation", "no-tool" })
        {
            using var service = new HttpClient(new TestHttpHandler(_ => failure switch
            {
                "offline" => throw new HttpRequestException(),
                "timeout" => throw new TaskCanceledException(),
                "no-citation" => Task.FromResult(Cited(one.Subjects[0].Name, includeSource: false)),
                "no-tool" => Task.FromResult(Cited(one.Subjects[0].Name, toolStatus: "failed")),
                _ => Task.FromResult(new HttpResponseMessage(failure switch
                {
                    "limited" => HttpStatusCode.TooManyRequests, "denied" => HttpStatusCode.PaymentRequired, _ => HttpStatusCode.BadRequest,
                })),
            }));
            var log = new ConcurrentQueue<string>();
            using var failed = new MatchBackground(Path.Combine(directory, failure), new BackgroundSearchClient(service), log.Enqueue);
            failed.Prepare(one, new("model", "key", "https://example.invalid/v1/responses", ModelChoice.Responses));
            await Until(() => log.Any(m => m.Contains("失败") || m.Contains("超时") || m.Contains("没有可核实") || m.Contains("未接受网页搜索")),
                "Failure did not release the search or report an outcome: " + failure);
            if (failed.Ready(one).Length != 0) throw new InvalidDataException("Unverified search content leaked: " + failure);
        }
        var attempts = 0;
        var minutes = 0;
        var start = DateTime.UtcNow.AddDays(-1);
        var retryLog = new ConcurrentQueue<string>();
        using var interrupted = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Interlocked.Increment(ref attempts) == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"output\":[") }
            : Cited(one.Subjects[0].Name))));
        using var retry = new MatchBackground(Path.Combine(directory, "truncated-response"), new BackgroundSearchClient(interrupted),
            retryLog.Enqueue, () => start.AddMinutes(Volatile.Read(ref minutes)));
        var settings = new BackgroundSearchSettings("model", "key", "https://example.invalid/v1/responses", ModelChoice.Responses);
        retry.Prepare(one, settings);
        await Until(() => retryLog.Any(x => x.Contains("失败") || x.Contains("未接受网页搜索")), "Truncation went unreported.");
        if (retry.Ready(one).Length != 0 || attempts != 1) throw new InvalidDataException("A truncated response supplied a fact or retried immediately.");
        await Until(() =>
        {
            Interlocked.Increment(ref minutes);
            retry.Prepare(one, settings);
            return retry.Ready(one).Length == 1;
        }, "A truncated response permanently disabled search for the same model.");
        if (attempts != 2) throw new InvalidDataException("Expected exactly one retry of the interrupted search.");

        var quotaLog = new ConcurrentQueue<string>();
        int billableAttempts = 0;
        using var emptyBalance = new HttpClient(new TestHttpHandler(_ =>
        {
            Interlocked.Increment(ref billableAttempts);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PaymentRequired));
        }));
        using var noFunds = new MatchBackground(Path.Combine(directory, "no-funds"), new BackgroundSearchClient(emptyBalance), quotaLog.Enqueue);
        noFunds.Prepare(scope, new("model", "empty", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await Until(() => quotaLog.Any(m => m.Contains("暂缓")), "Account rejection did not defer remaining searches.");
        if (billableAttempts != 1) throw new InvalidDataException("An empty account was billed again for the next subject.");

        var corrupted = Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
            .First(file => File.ReadAllText(file).Contains("CheckedUtc"));
        File.WriteAllText(corrupted, "{truncated");
        using var reloaded = new MatchBackground(directory, new BackgroundSearchClient(previous), _ => { });
        reloaded.Prepare(scope, null);
        await Until(() => reloaded.Ready(scope).Length == 2, "Corrupt data hid a healthy cached fact.");
    }

    private static async Task CheckIdentityAndLateResult(string directory)
    {
        var players = new[]
        {
            new MatchPlayer(10, "Home", "林海") { KnownRealPlayer = true },
            new MatchPlayer(11, "Away", "新秀"),
        };
        var people = new[] { new SavedPersonIdentity(10, "Hai Lin", "1990-01-02"), new SavedPersonIdentity(11, "Generated Person", "2007-12-01") };
        var saved = new SavedMatchHistory("2026-10-08", Array.Empty<SavedLeagueAppearance>(), people);
        var scope = BackgroundScope.For(new("球队甲", "球队乙", null), "2026-10-10", players, saved);
        var person = scope.Subjects.Single(x => x.Kind == "球员");
        if (person.Name != "Hai Lin" || scope.Subjects.Any(x => x.Name == "Generated Person") ||
            BackgroundScope.For(new("球队甲", "球队乙", null), null, players, saved).Subjects.Length != 0 ||
            BackgroundScope.For(null, scope.Date, players, saved).Subjects.Length != 0 ||
            BackgroundScope.Person(players[0], players.Append(new MatchPlayer(4, "Away", "林海")).ToArray(), saved) != null)
            throw new InvalidDataException("Missing fixture/date, generated players or duplicate names must not trigger a public-person lookup.");
        var direct = scope with { Subjects = new[] { person } };
        var logs = new ConcurrentQueue<string>();
        var waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new HttpClient(new TestHttpHandler(async req =>
        {
            var request = await req.Content.ReadAsStringAsync();
            if (sent.TrySetResult(request)) return await waiting.Task;
            using var body = JsonDocument.Parse(request);
            using var query = ReadQuery(body.RootElement);
            return Cited(query.RootElement.GetProperty("名称").GetString());
        }));
        using var research = new MatchBackground(Path.Combine(directory, "late"), new BackgroundSearchClient(service), logs.Enqueue);
        research.Prepare(direct, new("model", "credential", "https://example.invalid/v1/responses", ModelChoice.Responses));
        var body = await sent.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (body.Contains(person.Born) || body.Contains("credential") || body.Contains("Generated Person"))
            throw new InvalidDataException("Private local matching data leaked into the web request.");
        var other = BackgroundScope.For(new("另一队", "另一对手", null), scope.Date, Array.Empty<MatchPlayer>(), null);
        research.Prepare(other, new("model", "credential", "https://example.invalid/v1/responses", ModelChoice.Responses));
        waiting.SetResult(Cited(person.Name, person.Born));
        await Until(() => logs.Any(x => x.Contains("已就绪")), "A verified late public source was not preserved.");
        await Until(() => research.Ready(other).Length == 2, "The next fixture did not receive its own two clubs.");
        if (research.Ready(other).Any(f => f.Subject.Name == person.Name) || research.Ready(direct).Length != 0)
            throw new InvalidDataException("A late result from an inactive fixture crossed into the new match.");

        using var wrong = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Cited(person.Name, "1990-01-03"))));
        var rejected = new ConcurrentQueue<string>();
        using var checkedPerson = new MatchBackground(Path.Combine(directory, "homonym"), new BackgroundSearchClient(wrong), rejected.Enqueue);
        checkedPerson.Prepare(direct, new("model", "key", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await Until(() => rejected.Any(x => x.Contains("没有可核实")), "A matching name with a conflicting birth date must be rejected.");
    }

    private static async Task CheckFormerClub(string directory)
    {
        const string club = "马德里竞技";
        var subject = new BackgroundSubject("球员", "Fermín López", club, "是否曾效力对手", "2003-05-11");
        var settings = new BackgroundSearchSettings("test", "", "https://example.invalid/model", ModelChoice.Responses);
        const string wrongStory = "他曾效力马德里竞技的对手巴塞罗那，并在客场对阵马德里竞技时打入巴萨的第三球。";
        foreach (var (answer, date, accept) in new[] { (wrongStory, "2024-10-10", false), ("巴塞罗那", "2024-10-10", false),
            (club, "1998-10-10", false), (club, "2024-10-10", true) })
        {
            var requestedClub = "";
            using var http = new HttpClient(new TestHttpHandler(async req =>
            {
                using var body = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
                using var query = ReadQuery(body.RootElement);
                if (query.RootElement.TryGetProperty("要证实的俱乐部", out var target)) requestedClub = target.GetString();
                return Cited(subject.Name, subject.Born, statement: answer, eventDate: date, doubleCitation: accept);
            }));
            var fact = await new BackgroundSearchClient(http).Search(subject, "2026-10-10", settings, _ => { }, default);
            if (!accept && fact != null) throw new InvalidDataException("An unrelated club or a date before birth was accepted as former membership.");
            if (requestedClub != club || accept && fact?.Text != "这名球员曾经效力于马德里竞技。")
                throw new InvalidDataException("The requested and confirmed former clubs must match exactly.");
        }

        foreach (var suffix in new[] { "的对手巴塞罗那", "" })
        {
            using var http = new HttpClient(new TestHttpHandler(async _ =>
            {
                using var source = Cited(subject.Name, subject.Born, statement: club + suffix, eventDate: "2024-10-10");
                var json = System.Text.Json.Nodes.JsonNode.Parse(await source.Content.ReadAsStringAsync());
                var part = json["output"][1]["content"][0];
                var text = part["text"].GetValue<string>();
                var annotated = suffix.Length == 0 ? club : suffix;
                var at = text.IndexOf(annotated, StringComparison.Ordinal);
                part["annotations"].AsArray().Add(new System.Text.Json.Nodes.JsonObject {
                    ["type"] = "url_citation", ["title"] = "比赛档案", ["url"] = "https://example.org/match",
                    ["start_index"] = at, ["end_index"] = at + annotated.Length });
                part["text"] = text + "。";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json.ToJsonString()) };
            }));
            var fact = await new BackgroundSearchClient(http).Search(subject, "2026-10-10", settings, _ => { }, default);
            if ((fact != null) != (suffix.Length == 0))
                throw new InvalidDataException("A citation covering ordinary words must preserve the whole club answer.");
        }

        var root = Path.Combine(directory, "former-club-cache");
        var scope = new BackgroundScope("2026-10-10", new[] { subject });
        using var goodHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(Cited(subject.Name, subject.Born,
            statement: club, eventDate: "2024-10-10"))));
        using (var seed = new MatchBackground(root, new BackgroundSearchClient(goodHttp), _ => { }))
        {
            seed.Prepare(scope, settings);
            await Until(() => seed.Ready(scope).Length == 1, "No verified former club saved to disk.");
        }
        var path = Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories).Single();
        var original = JsonSerializer.Deserialize<BackgroundFact>(File.ReadAllText(path));
        // A legacy cache may contain the exact current wording even though it did not validate the answer.
        File.WriteAllText(path, JsonSerializer.Serialize(new { original.Subject, original.EventDate, original.Text,
            original.SourceTitle, original.Url, original.CheckedUtc }));
        var legacyLog = new ConcurrentQueue<string>();
        using (var legacy = new MatchBackground(root, new BackgroundSearchClient(goodHttp), legacyLog.Enqueue))
        {
            legacy.Prepare(scope, settings);
            await Until(() => legacy.Ready(scope).Length == 1, "Legacy cache did not recover by rechecking.");
            if (!legacyLog.Any(line => line.Contains("搜索发起")))
                throw new InvalidDataException("An unversioned former-club statement bypassed the stronger verification.");
        }
        File.WriteAllText(path, JsonSerializer.Serialize(original with { Text = wrongStory }));
        var waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var retryHttp = new HttpClient(new TestHttpHandler(_ => { requested.TrySetResult(true); return waiting.Task; }));
        var cacheLog = new ConcurrentQueue<string>();
        using var reload = new MatchBackground(root, new BackgroundSearchClient(retryHttp), cacheLog.Enqueue);
        try
        {
            reload.Prepare(scope, settings);
            await Until(() => requested.Task.IsCompleted || reload.Ready(scope).Length != 0, "Cached former club never checked.");
            if (!requested.Task.IsCompleted || reload.Opening(scope, subject, "next-shot").Length != 0)
                throw new InvalidDataException("A legacy wrong-club cached story reached the next writing opportunity.");
        }
        finally { waiting.TrySetResult(Cited(subject.Name, subject.Born, includeSource: false)); }
        await Until(() => cacheLog.Any(entry => entry.Contains("没有可核实")), "Replacement search did not finish.");
    }

    private static async Task CheckNewGoal(string directory)
    {
        var calls = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async req =>
        {
            using var body = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            using var query = BackgroundPreparationCheck.ReadQuery(body.RootElement);
            var name = query.RootElement.GetProperty("名称").GetString();
            calls.Enqueue(name);
            return Cited(name, name == "Young Forward" ? "2000-01-02" : "-");
        }));
        using var research = new MatchBackground(Path.Combine(directory, "goal"), new BackgroundSearchClient(http), _ => { });
        var roster = new[] { new MatchPlayer(4, "Home", "替补前锋") { KnownRealPlayer = true } };
        var saved = new SavedMatchHistory("2026-10-09", Array.Empty<SavedLeagueAppearance>(),
            new[] { new SavedPersonIdentity(4, "Young Forward", "2000-01-02") });
        var scope = BackgroundScope.For(new("甲队", "乙队", "测试杯"), "2026-10-10", Array.Empty<MatchPlayer>(), null);
        research.Prepare(scope, new("model", "key", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await Until(() => research.Ready(scope).Length == 3, "Fixture prefetch did not finish.");
        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 1000, "EventShotHitsPost", team: "Home", playerText: "替补前锋") });
        preparation.Observe(match, frame, 30, false, _ => false, _ => true, true, true, out _);
        var writing = new TacticalCommentary();
        if (!preparation.TryStartWriting(match, frame, 30, 0, (topic, _) =>
        {
            writing.BackgroundAtOpening(research, scope, frame, topic?.Cue, "上半场", roster, saved);
            return Task.FromResult<LiveLine>(null);
        })) throw new InvalidDataException("A confirmed named highlight must reach the normal writing opportunity.");
        await Until(() => calls.Count(name => name == "Young Forward") == 1,
            "The newly involved substitute never registered a search gap at the real opening.");
    }

    internal static async Task Run(ModelChoice voice, string speechResponse)
    {
        var waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var logs = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = await request.Content.ReadAsStringAsync();
            if (request.RequestUri.AbsoluteUri != "http://127.0.0.1:8484/proxy/v1/responses" ||
                request.Headers.Authorization?.Scheme != "Bearer" || request.Headers.Authorization.Parameter != "local-key")
                throw new InvalidDataException("Search must use the selected writer's host, port, prefix and credential.");
            Interlocked.Increment(ref calls);
            sent.TrySetResult(body);
            using var args = JsonDocument.Parse(body);
            using var query = BackgroundPreparationCheck.ReadQuery(args.RootElement);
            var subject = query.RootElement.GetProperty("名称").GetString();
            if (subject == "示例海港")
                return await waiting.Task;
            return Cited(subject);
        }));
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var research = new MatchBackground(directory, new BackgroundSearchClient(http), logs.Enqueue);
            var configPath = Path.Combine(directory, "old-config.json");
            Directory.CreateDirectory(directory);
            File.WriteAllText(configPath, """{"activeTextModel":"chosen","textModels":[{"id":"chosen","apiType":"responses","endpoint":"http://127.0.0.1:8484/proxy/v1/responses","model":"test-model","apiKey":"local-key"}],"backgroundSearch":{"enabled":true,"model":"obsolete","apiKey":"obsolete-key"}}""");
            var shared = PluginConfiguration.Load(configPath).BackgroundSearch;
            if (shared?.Model != "test-model" || shared.Key != "local-key")
                throw new InvalidDataException("Background search did not use the selected writing model and credential.");
            File.WriteAllText(configPath, """{"backgroundSearch":{"enabled":true,"model":"obsolete","apiKey":"obsolete-key"}}""");
            if (PluginConfiguration.Load(configPath).BackgroundSearch != null)
                throw new InvalidDataException("Obsolete search credentials enabled a request without a selected writer.");
            File.WriteAllText(configPath, "{}");
            if (PluginConfiguration.Load(configPath).BackgroundSearch != null)
                throw new InvalidDataException("An old configuration must keep paid searches disabled.");
            var fixture = new FixtureDisplayNames("示例海港", "示例山城", "示例杯");
            var scope = BackgroundScope.For(fixture, "2026-10-10", Array.Empty<MatchPlayer>(), null);
            await CheckStreamedSearch(scope.Subjects[0], scope.Date);
            research.Prepare(scope, shared);
            if (await Task.WhenAny(sent.Task, Task.Delay(2000)) != sent.Task)
                throw new InvalidDataException("Confirmed teams failed to start the first background web search.");
            var body = await sent.Task;
            using var payload = JsonDocument.Parse(body);
            using var firstQuery = ReadQuery(payload.RootElement);
            if (firstQuery.RootElement.GetProperty("名称").GetString() != "示例海港") throw new InvalidDataException("The first club question changed.");
            if (payload.RootElement.GetProperty("tools")[0].GetProperty("type").GetString() != "web_search" ||
                research.Ready(scope).Length != 0)
                throw new InvalidDataException("The original writer must keep working while the first real search request is pending.");
            await WriterGets(research.Ready(scope), false);
            if (calls != 1) throw new InvalidDataException("Only one search can be running.");
            waiting.SetResult(Cited("示例海港"));
            await Until(() => research.Ready(scope).Length == 3, "Three dated, cited initial results never became available.");
            await WriterGets(research.Ready(scope), true);
            research.Prepare(scope, shared);
            if (logs.Count(x => x.Contains("背景搜索用量：网页查询 1 次，输入 18 词元，输出 12 词元")) != 3)
                throw new InvalidDataException("Search usage must be recorded separately for each successful dispatch.");
            if (calls != 3 || research.Ready(scope).Any(f => f.Url != "https://example.org/archive" || f.EventDate != "1998-10-10"))
                throw new InvalidDataException("Stable public sources should be kept without another dispatch.");
            using var offline = new MatchBackground(directory, new BackgroundSearchClient(http), _ => { });
            offline.Prepare(scope, null);
            await Until(() => offline.Ready(scope).Length == 3, "Disabled search must reuse the verified cache on restart.");
            if (calls != 3) throw new InvalidDataException("Disabled search sent a request.");
            var another = BackgroundScope.For(new("新对手", "示例海港", "另一杯赛"), "2026-11-10", Array.Empty<MatchPlayer>(), null);
            offline.Prepare(another, null);
            await Until(() => offline.Ready(another).Length == 1, "A club history must survive a different opponent, competition and side.");
            var earlier = another with { Date = "1998-10-09" };
            if (offline.Ready(earlier).Length != 0) throw new InvalidDataException("A future event leaked into an older career date.");
            await CheckNewsAge();
            await CheckSharedModelSwitch(directory, scope);
            await CheckFailures(directory, scope, http);
            await CheckIdentityAndLateResult(directory);
            await CheckFormerClub(directory);
            await CheckNewGoal(directory);
            await BackgroundGapCheck.Run(directory);
            await BackgroundPlaybackCheck.Run(directory, voice, speechResponse);
            Console.WriteLine("Background preparation: verified cited web results, independent usage, private identities, nonblocking writing and offline cross-match reuse.");
        }
        finally
        {
            waiting.TrySetResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
