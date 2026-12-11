using System;
using System.IO;
using System.Linq;
using System.Collections.Concurrent;
using System.Threading;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundPreparationCheck
{
    internal static async Task Until(Func<bool> condition, string failed)
    {
        for (var i = 0; i < 120 && !condition(); i++) await Task.Delay(15);
        if (!condition()) throw new InvalidDataException(failed);
    }

    private static async Task CheckSharedFlashLibrary(string directory, string format, string model, bool failure = false, string unfinished = null, string recovery = null)
    {
        var flash = model == "deepseek-flash";
        var supportsSearch = flash || format != ModelChoice.ChatCompletions;
        var folder = Path.Combine(directory, model + "-" + format + "-" + failure + "-" + unfinished + "-" + recovery);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "config.json");
        var config = PluginConfiguration.Load(path).Edit();
        var selected = config["textModels"][0];
        selected["name"] = "显示名 DeepSeek Flash";
        selected["model"] = model;
        selected["apiType"] = format;
        selected["endpoint"] = "https://example.org/selected/path?q=1";
        selected["apiKey"] = "example-only";
        config["activeTextModel"] = selected["id"].GetValue<string>();
        File.WriteAllText(path, config.ToJsonString());
        var settings = PluginConfiguration.Load(path).BackgroundSearch;
        const string story = "据2024年4月报道，俱乐部创办时，球迷亲手搭起了看台。";
        const string url = "https://example.org/archive";
        var log = new ConcurrentQueue<string>();
        var scope = BackgroundScope.For(new FixtureDisplayNames("甲队", "乙队", "杯赛"), "2026-10-10",
            new[] { new MatchPlayer(21, "Home", "已确认球员") { KnownRealPlayer = true },
                new MatchPlayer(22, "Away", "生成球员"), new MatchPlayer(0, "Away", "未确认球员") { KnownRealPlayer = true } }, null) with { Career = "verification", FixtureId = 10 };
        if (flash && !failure && unfinished == null && format == ModelChoice.Responses)
            scope = scope with { Saved = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(21, 31, "旧俱乐部", 8) }) };
        if (recovery == "empty")
        {
            var web = new LibraryEntry("old-general", "team", "甲队", "已选的旧球队故事。", "web", "队史", url, null, null, null, null, "long", DateTime.UtcNow, DateTime.UtcNow, null);
            var webPlayer = web with { Id = "old-player", Kind = "player", Subject = "21", Text = "已选的旧球员故事。" };
            var unused = web with { Id = "unused", Text = "未选的旧故事。" };
            var obsolete = web with { Id = "obsolete", Source = "game", Career = scope.MatchKey };
            var gamePlayer = obsolete with { Id = "old-game-player", Kind = "player", Subject = "22", Text = "第二名球员原有的存档履历。" };
            new BackgroundLibrary(new[] { web, webPlayer, unused, obsolete, gamePlayer }.ToDictionary(e => e.Id),
                new() { [scope.MatchKey] = new(new[] { web.Id }, new() { [21] = new[] { webPlayer.Id }, [22] = new[] { gamePlayer.Id } }) }).Save(folder, publish => publish());
        }
        var ledger = new UsageLedger(Path.Combine(folder, "usage"));
        ledger.ObserveMatch(10, 0, 0, 0, MatchMode.Highlights, true);
        var matchId = (await ledger.ReadMatchesAsync()).Matches.Single().Id;
        ledger.ObserveMatch(11, 0, 0, 0, MatchMode.Highlights, true);
        scope = scope with { UsageMatchId = matchId };
        var attempts = 0;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            attempts++;
            using var payload = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var body = payload.RootElement;
            var tool = flash ? "deepseek_web_search" : format == ModelChoice.Responses ? "web_search" : "web_search_20250305";
            var hasTool = body.TryGetProperty("tools", out var tools);
            var isFlashSearch = flash && attempts == 1;
            if (isFlashSearch && (body.TryGetProperty("system", out _) || body.TryGetProperty("instructions", out _) || body.GetRawText().Contains("byPlayer")))
                throw new InvalidDataException("The native search should receive just one question, without the organizer schema.");
            if (isFlashSearch && recovery != "empty")
            {
                var question = format == ModelChoice.Responses ? body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString() :
                    body.GetProperty("messages")[0].GetProperty("content").GetString();
                if (!question.Contains("甲队") || !question.Contains("乙队") || !question.Contains("杯赛") || !question.Contains("自选") ||
                    !question.Contains("如果需要补现实背景，请实际使用网页搜索查一次") || !question.Contains("如现有信息够用可不查") ||
                    !question.Contains("已确认球员") || question.Contains("生成球员") || question.Contains("未确认球员"))
                    throw new InvalidDataException("The native question must identify the fixture and allow the model to select the topic.");
            }
            if (hasTool != (supportsSearch && (!flash || isFlashSearch)) || hasTool && tools[0].GetProperty("type").GetString() != tool ||
                hasTool && format == ModelChoice.AnthropicMessages && tools[0].GetProperty("name").GetString() != (flash ? "deepseek_web_search" : "web_search") ||
                request.RequestUri.AbsoluteUri != settings.WriterEndpoint)
                throw new InvalidDataException("The selected formal model and full configured endpoint must control the tool.");
            var credential = format == ModelChoice.AnthropicMessages
                ? request.Headers.GetValues("x-api-key").Single() : request.Headers.Authorization?.Parameter;
            if (credential != "example-only" || body.GetProperty("model").GetString() != model ||
                format == ModelChoice.AnthropicMessages && request.Headers.GetValues("anthropic-version").Single() != "2023-06-01")
                throw new InvalidDataException("The configured identity and protocol credential were not preserved.");
            var result = JsonSerializer.Serialize(new { players = Array.Empty<object>(), teams = new[] { new { action = "add", id = "club",
                subject = "甲队", topic = "球队往事", text = story, source = "web", title = "队史", url, eventDate = "2024-04", freshness = "recent" } },
                competitions = Array.Empty<object>(), general = new[] { "club" }, byPlayer = new { } });
            if (flash && attempts == 2)
            {
                var requestText = body.GetRawText();
                if (!requestText.Contains(url) || !requestText.Contains("nativeSearch")) throw new InvalidDataException("The organizer did not receive search sources.");
                var instructions = format == ModelChoice.Responses ? body.GetProperty("instructions").GetString() :
                    format == ModelChoice.AnthropicMessages ? body.GetProperty("system").GetString() :
                    body.GetProperty("messages")[0].GetProperty("content").GetString();
                if (scope.Saved != null && (!instructions.Contains("\"source\":\"game\"") ||
                    !instructions.Contains("网页无关也照常整理存档") || !instructions.Contains("旧条目已准确时无需变更") ||
                    !instructions.Contains("game 正文只复述 saved、season、meetings 中有记录的事实") ||
                    !instructions.Contains("出生日期只用于确认身份")))
                    throw new InvalidDataException("An organizer with saved game facts must see their separate example and selection rules.");
                if (!instructions.Contains("\"teams\":[{\"action\":\"add\",\"id\":\"t1\",\"subject\":\"甲队\"") ||
                    !instructions.Contains("\"general\":[\"t1\"]"))
                    throw new InvalidDataException("The organizer must see a complete example with typed changes and reference-only selections.");
            }
            if (recovery != null && attempts == 2)
            {
                var rows = Enumerable.Range(0, recovery == "empty" ? 0 : 8).Select(i => new { action = "add", id = "item" + i,
                    subject = "甲队", topic = "球队往事", text = new string('字', i == 0 ? 55 : 50), source = i < 5 ? "game" : "web",
                    title = "测试", url = i < 5 ? null : url, freshness = i < 5 ? null : "long" }).ToArray();
                result = JsonSerializer.Serialize(new { players = Array.Empty<object>(), teams = rows, competitions = Array.Empty<object>(),
                    general = rows.Select(r => r.id), byPlayer = new { } }, BackgroundLibrary.Json);
            }
            if (recovery != null && attempts == 3)
            {
                using var input = JsonDocument.Parse(body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
                var directions = body.GetProperty("instructions").GetString();
                if (!directions.Contains("\"rows\":[{") || directions.Contains("\"id\":") || !directions.Contains("\"general\":true"))
                    throw new InvalidDataException("Recovery must put selection directly on the fact, without cross-referenced model IDs.");
                if (hasTool || input.RootElement.GetProperty("allowWeb").GetBoolean() || input.RootElement.GetProperty("nativeSearch").ValueKind != JsonValueKind.Null ||
                    input.RootElement.GetProperty("saved").GetArrayLength() != 1 || input.RootElement.GetProperty("existing").EnumerateArray().Any(r => r.GetProperty("source").GetString() != "game"))
                    throw new InvalidDataException("Recovery must use only current game evidence and existing game rows, without search.");
                result = JsonSerializer.Serialize(new { rows = new object[] {
                    new { kind = "competition", subject = "甲队 vs 乙队", topic = "误放的资料", text = "这是没有输入编号的对阵名。", general = true },
                    new { kind = "team", subject = "甲队", topic = "无效用途", text = "字段类型错误。", general = "yes" },
                    new { kind = "team", subject = "甲队", topic = "  ", text = "空白主题。", general = true },
                    new { kind = "team", subject = "甲队", topic = "缺少正文", general = true },
                    new { kind = "team", subject = "甲队", topic = "超长单条", text = new string('字', 101), general = true },
                    new { kind = "team", subject = "甲队", topic = "球队往事", text = "存档中的已知履历。", general = true, playerIds = new[] { 21 }, id = "g1" },
                    new { kind = "team", subject = "乙队", topic = "客队往事", text = "客队的另一条存档资料。", general = true },
                    new { kind = "player", subject = "21", topic = "球员往事", text = "另一条存档事实。", general = false, playerIds = new[] { 21 }, id = "g1" },
                    new { kind = "team", subject = "甲队", topic = "网页", text = story, source = "web", general = true }
                }, general = new[] { "g1", "g2" } });

            }
            if (isFlashSearch) result = "A short source summary.";
            var sources = failure ? Array.Empty<object>() : new object[] { new { type = "url", url, title = "队史" } };
            object reply = format switch
            {
                ModelChoice.Responses => new { status = "completed", output = new object[] {
                    new { type = "web_search_call", status = failure ? "failed" : "completed", action = new { type = "search", sources } },
                    new { type = "message", status = "completed", role = "assistant", content = new[] { new { type = "output_text", text = result } } } } },
                ModelChoice.ChatCompletions => new { choices = new[] { new { finish_reason = !isFlashSearch && unfinished != null ? unfinished : "stop", message = new { role = "assistant",
                    content = result, server_tool_calls = supportsSearch ? new object[] { new { calls = new[] { new { type = "deepseek_web_search", kind = "deep_search", action = new { type = "search" },
                        status = failure ? "failed" : "completed", sources } } } } : Array.Empty<object>() } } } },
                _ => new { type = "message", role = "assistant", stop_reason = !isFlashSearch && unfinished != null ? unfinished : "end_turn", usage = new { server_tool_use = new { tool_search = 3, web_search_requests = 2 } }, content = new object[] {
                    new { type = "server_tool_use", name = "web_search" },
                    new { type = "web_search_tool_result", content = failure ? (object)new[] { new { type = "web_search_tool_result_error", error_code = "too_many_requests" } } :
                        new[] { new { type = "web_search_result", url, title = "队史" } } },
                    new { type = "text", text = result } } }
            };
            var response = JsonSerializer.SerializeToNode(reply).AsObject();
            var hits = attempts == 1 ? 0 : 40;
            response["usage"] = format switch
            {
                ModelChoice.Responses => new JsonObject { ["input_tokens"] = 100, ["output_tokens"] = 2,
                    ["input_tokens_details"] = new JsonObject { ["cached_tokens"] = hits } },
                ModelChoice.ChatCompletions => new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 2,
                    ["prompt_cache_hit_tokens"] = hits },
                _ => new JsonObject { ["input_tokens"] = 100 - hits, ["output_tokens"] = 2, ["cache_read_input_tokens"] = hits,
                    ["server_tool_use"] = response["usage"]["server_tool_use"].DeepClone() },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response.ToJsonString()) };
        }));
        using var preparing = new MatchBackground(folder, new BackgroundSearchClient(http, ledger.BeginBackgroundSearch), log.Enqueue);
        preparing.Prepare(scope, settings);
        var finishMessage = unfinished != null ? "背景整理失败" :
            !supportsSearch || flash && failure && scope.Saved == null ? "背景整理未取得结果" : "本场背景整理完成";
        await Until(() => log.Any(m => m.Contains(finishMessage)), "The selected model bypassed shared background preparation: " + format);
        if (!await ledger.FlushAsync()) throw new InvalidDataException("Background usage was not saved.");
        var history = await new UsageLedger(Path.Combine(folder, "usage")).ReadMatchesAsync();
        var counted = history.Find(matchId).Models.Single();
        if (counted.Requests != attempts || counted.Input != 100 * attempts ||
            counted.Cache.Read != 40 * (attempts - 1) || counted.Cache.Missed != 100 + 60 * (attempts - 1) ||
            history.Matches.Single(m => m.Id != matchId).Models.Length != 0)
            throw new InvalidDataException("Each background request must record its own cache usage against the original match.");
        var expectedCount = !supportsSearch ? 0 : format == ModelChoice.AnthropicMessages ? flash ? 3 : 2 : failure && format == ModelChoice.ChatCompletions ? 0 : 1;
        if (!log.Any(x => x.Contains($"网页查询 {expectedCount} 次")))
            throw new InvalidDataException("Search usage or provider call fallback did not match the wire fields.");
        using var reopened = new MatchBackground(folder, new BackgroundSearchClient(http), log.Enqueue);
        reopened.Prepare(scope, null);
        if (recovery != null)
        {
            await Until(() => reopened.ForWriting(scope, 0).Render(500).Contains("存档中的已知履历。"), "The recovered game item did not reach the reopened library.");
            if (recovery == "empty")
            {
                var general = await BackgroundPlaybackCheck.Write(reopened, scope, 0);
                var player = await BackgroundPlaybackCheck.Write(reopened, scope, 21, name: "已确认球员");
                var unchangedPlayer = reopened.ForWriting(scope, 22).Render(500);
                if (!unchangedPlayer.Contains("第二名球员原有的存档履历。"))
                    throw new InvalidDataException("Game-only recovery must retain a still-valid player selection when no new group exists.");
                if (!general.Contains("已选的旧球队故事。") || general.Contains("已选的旧球员故事。") ||
                    !player.Contains("已选的旧球员故事。") || player.Contains("未选的旧故事。"))
                    throw new InvalidDataException("Game-only replacement must retain just the web choices previously selected for each group.");
            }
            var persisted = BackgroundLibrary.Load(folder, log.Enqueue).Relevant(scope);
            if (persisted.Any(row => row.Topic is "无效用途" or "缺少正文" or "超长单条" || row.Text == "空白主题。"))
                throw new InvalidDataException("Rows with invalid field types, missing text, blank topics or overlong text must not persist.");
            var playerMaterial = await BackgroundPlaybackCheck.Write(reopened, scope, 21, name: "已确认球员");
            if (playerMaterial.Contains("这是没有输入编号的对阵名。") || !playerMaterial.Contains("客队的另一条存档资料。") || !playerMaterial.Contains("另一条存档事实。") || !playerMaterial.Contains("存档中的已知履历。"))
                throw new InvalidDataException("Duplicate model IDs must not lose either row or its attached player selection.");
            if (attempts != 3 || (await BackgroundPlaybackCheck.Write(reopened, scope, 0)).Contains(story))
                throw new InvalidDataException("Retry only once and never authorize a new web row from game-only recovery.");
            return;
        }
        if (!failure && supportsSearch && unfinished == null) await Until(() => reopened.ForWriting(scope, 0).Render(500).Contains(story), "Flash material missing after reopening: " + format);
        var written = await BackgroundPlaybackCheck.Write(reopened, scope, 0);
        if (written.Contains(story) != (!failure && supportsSearch && unfinished == null) || attempts != (flash && !failure ? 2 : 1))
            throw new InvalidDataException("The shared writer failed to distinguish successful and missing Flash material: " + format);
        if (flash && format == ModelChoice.ChatCompletions && !failure && unfinished == null)
        {
            var refreshCalls = 0;
            using var skip = new HttpClient(new TestHttpHandler(async request =>
            {
                refreshCalls++;
                using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                var question = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                if (!question.Contains(story) || !question.Contains("2024年4月") || !question.Contains("上次查证") || !question.Contains("无需搜索"))
                    throw new InvalidDataException("A due story must include its context and let the model decline a redundant search.");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    """{"choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"无需搜索"}}]}""") };
            }));
            var refreshLog = new ConcurrentQueue<string>();
            using var refresh = new MatchBackground(folder, new BackgroundSearchClient(skip), refreshLog.Enqueue, () => DateTime.UtcNow.AddDays(8));
            var next = scope with { FixtureId = 11 };
            refresh.Prepare(next, settings);
            await Until(() => refreshLog.Any(m => m.Contains("本场背景整理完成")), "Optional refresh did not finish.");
            if (refreshCalls != 1 || !(await BackgroundPlaybackCheck.Write(refresh, next, 0)).Contains(story))
                throw new InvalidDataException("A declined update must reuse the library without another model call.");
        }
    }

    private static async Task CheckMeetingTopic(string folder)
    {
        const string topic = "三次国家德比交锋";
        const string story = "2026年10月16日巴萨主场4比2胜皇马；2027年1月23日和2月7日，皇马主场分别以1比3、0比1告负。";
        const string cup = "2019年5月25日，瓦伦西亚在国王杯决赛2比1击败巴萨。";
        const string url = "http://example.org:8080/cup-final";
        var history = new SavedMatchHistory("2027-02-10", Array.Empty<SavedLeagueAppearance>())
        {
            Meetings = JsonSerializer.SerializeToElement(new[] {
                new { Date = "2026-10-16", Home = "巴萨", Away = "皇马", HomeGoals = 4, AwayGoals = 2 },
                new { Date = "2027-01-23", Home = "皇马", Away = "巴萨", HomeGoals = 1, AwayGoals = 3 },
                new { Date = "2027-02-07", Home = "皇马", Away = "巴萨", HomeGoals = 0, AwayGoals = 1 } })
        };
        var scope = BackgroundScope.For(new FixtureDisplayNames("皇马", "巴萨", null), "2027-02-13", Array.Empty<MatchPlayer>(), history)
            with { Career = "topic-check", FixtureId = 14 };
        Directory.CreateDirectory(folder);
        var old = new { id = "legacy", kind = "team", subject = "皇马", text = "旧报道正文。", source = "web",
            sourceTitle = "旧报刊标题", url = "https://example.org/legacy", eventDate = "1999", publishedDate = "2000-01", freshness = "long" };
        File.WriteAllText(Path.Combine(folder, "library.json"), JsonSerializer.Serialize(new { entries = new { legacy = old }, matches = new { } }));
        var rows = new object[] { new { action = "add", id = "g1", subject = "皇马", topic, text = story, source = "game" },
            new { action = "add", id = "w1", subject = "巴萨", topic = "国王杯往事", text = cup, source = "web", url },
            new { action = "add", id = "bad", subject = "巴萨", topic = "无效出处", text = "缺少网址。", source = "web" } };
        var result = JsonSerializer.Serialize(new { players = Array.Empty<object>(), teams = rows, competitions = Array.Empty<object>(),
            general = new[] { "g1", "w1", "bad" }, byPlayer = new { } });
        var log = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            using var input = JsonDocument.Parse(body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
            var prompt = body.RootElement.GetProperty("system").GetString();
            if (input.RootElement.GetProperty("meetings").GetArrayLength() != 3 || !prompt.Contains("\"topic\"") ||
                (!prompt.Contains("现实历史比赛的比分") || prompt.Contains("技术统计不写入 web")) || prompt.Contains("\"gameDate\"") || prompt.Contains("\"publishedDate\""))
                throw new InvalidDataException("History needs one topic plus dated prose, without a model-supplied item date.");
            var content = new object[] { new { type = "server_tool_use", name = "web_search" },
                new { type = "web_search_tool_result", content = new[] { new { type = "web_search_result", url } } }, new { type = "text", text = result } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { type = "message", role = "assistant", content })) };
        }));
        using var preparing = new MatchBackground(folder, new BackgroundSearchClient(http), log.Enqueue);
        preparing.Prepare(scope, new("writer", "test", "https://example.invalid/messages", ModelChoice.AnthropicMessages));
        await Until(() => log.Any(s => s.Contains("本场背景整理完成") || s.Contains("背景整理失败")), "Multi-match topic did not finish.");
        if (!log.Any(s => s.Contains("本场背景整理完成"))) throw new InvalidDataException(string.Join(" / ", log));
        var stored = BackgroundLibrary.Load(folder, log.Enqueue).Relevant(scope);
        var game = stored.Single(r => r.Source == "game");
        var web = stored.Single(r => r.Source == "web" && r.Url == url);
        var retained = stored.Single(r => r.Id == old.id);
        if (retained.Title != old.sourceTitle || retained.Topic != null || retained.EventDate != old.eventDate || retained.PublishedDate != old.publishedDate ||
            retained.Url != old.url || !retained.ForWriter().Contains("现实事件1999") || !File.Exists(Path.Combine(folder, "library.json.previous")))
            throw new InvalidDataException("Existing source names and dates must remain distinct from topics after upgrading the library.");
        if (game.Text != story || game.GameDate != null || game.SaveDate != history.SavedDate || web.Url != url || web.Title != null ||
            !File.ReadAllText(Path.Combine(folder, "library.json")).Contains(topic))
            throw new InvalidDataException("Persist the topic, source URL and actual save cutoff without inventing an event date or source title.");
        using var reopened = new MatchBackground(folder, new BackgroundSearchClient(http), log.Enqueue);
        reopened.Prepare(scope, null);
        await Until(() => reopened.ForWriting(scope, 0).Render(500).Contains(story), "Reopening lost the multi-match story.");
        var material = await BackgroundPlaybackCheck.Write(reopened, scope, 0);
        if (!material.Contains(cup) || !material.Contains(topic) || !material.Contains(story) || material.Contains("缺少网址"))
            throw new InvalidDataException("The writer must receive the same optional multi-date topic after reopening.");
    }

    private static async Task CheckRejectedSearchRetry(string directory)
    {
        var ledger = new UsageLedger(Path.Combine(directory, "rejected-search"));
        ledger.ObserveMatch(10, 0, 0, 0, MatchMode.Highlights, true);
        var matchId = (await ledger.ReadMatchesAsync()).Matches.Single().Id;
        var attempts = 0;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var requestBody = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var root = requestBody.RootElement;
            if (++attempts == 1)
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent("""{"error":{"code":"unsupported_tool"}}""") };
            using var input = JsonDocument.Parse(root.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
            if (root.TryGetProperty("tools", out _) || input.RootElement.GetProperty("allowWeb").GetBoolean())
                throw new InvalidDataException("A retry after tool rejection must explicitly prohibit web search.");
            var message = JsonSerializer.Serialize(new { status = "completed",
                usage = new { input_tokens = 100, output_tokens = 5, input_tokens_details = new { cached_tokens = 40 } }, output = new[] {
                new { type = "message", role = "assistant", status = "completed", content = new[] { new { type = "output_text",
                    text = """{"players":[],"teams":[],"competitions":[],"general":[],"byPlayer":{}}""" } } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(message) };
        }));
        var scope = BackgroundScope.For(new FixtureDisplayNames("甲队", "乙队", "杯赛"),
            "2026-10-10", Array.Empty<MatchPlayer>(), null) with { UsageMatchId = matchId };
        var reply = await new BackgroundSearchClient(http, ledger.BeginBackgroundSearch).Organize(scope, Array.Empty<LibraryEntry>(),
            new("writer", "test", "https://example.invalid/responses", ModelChoice.Responses),
            DateTime.UtcNow, _ => { }, CancellationToken.None);
        var usage = (await ledger.ReadMatchesAsync()).Find(matchId).Models.Single();
        if (attempts != 2 || !reply.ToolFailed || usage.Requests != 2 ||
            (usage.Cache.Read, usage.Cache.Missed, usage.Cache.Measured, usage.Cache.Requests) != (40L, 60L, 1L, 2L))
            throw new InvalidDataException("A rejected background search should retry offline exactly once.");
    }

    private static async Task CheckPartialNativeFailure(string directory, string format, bool existingSelection)
    {
        var folder = Path.Combine(directory, $"native-partial-{format}-{existingSelection}");
        var now = DateTime.UtcNow;
        var players = new[] { new MatchPlayer(21, "Home", "已确认球员") { KnownRealPlayer = true } };
        var saved = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(21, 31, "旧俱乐部", 8) });
        var scope = BackgroundScope.For(new FixtureDisplayNames("甲队", "乙队", "杯赛"), "2026-10-10", players, saved)
            with { Career = "native-partial", FixtureId = 10, SavedFacts = saved.For("2026-10-10", players) };
        var web = new LibraryEntry("prior-team", "team", "甲队", "已有网页球队故事。", "web", "队史",
            "https://example.org/club", null, null, null, null, "long", now, now, null);
        var player = web with { Id = "prior-player", Subject = "21", Kind = "player", Text = "已有网页球员故事。" };
        new BackgroundLibrary(new[] { web, player }.ToDictionary(entry => entry.Id),
            existingSelection ? new() { [scope.MatchKey] = new(new[] { web.Id }, new() { [21] = new[] { player.Id } }) } : new())
            .Save(folder, publish => publish());
        var attempts = 0;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            attempts++;
            var input = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            if (attempts == 1)
            {
                if (input["tools"] == null) throw new InvalidDataException("The missing opposing data must trigger native search.");
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    { Content = new StringContent("""{"error":{"code":"unsupported_tool"}}""") };
            }
            var effort = format switch
            {
                ModelChoice.Responses => (string)input["reasoning"]?["effort"],
                _ => (string)input["thinking"]?["type"]
            };
            if (input["tools"] != null || effort != (format == ModelChoice.Responses ? "none" : "disabled") ||
                !input.ToJsonString().Contains("organizingGuidance"))
                throw new InvalidDataException("The organizer must take the cached offline route with OFF when native search fails.");
            const string result = """{"players":[{"action":"remove","id":"prior-player"},{"action":"add","id":"new-player","subject":"21","topic":"履历","text":"过去曾为旧俱乐部出场8次。","source":"game"}],"teams":[{"action":"remove","id":"prior-team"},{"action":"add","id":"new-team","subject":"甲队","topic":"旧资料","text":"有一条新的存档通用背景。","source":"game"}],"competitions":[],"general":["new-team"],"byPlayer":{"21":["new-player"]}}""";
            object reply = format switch
            {
                ModelChoice.Responses => new { status = "completed", output = new[] { new { type = "message", status = "completed", role = "assistant",
                    content = new[] { new { type = "output_text", text = result } } } } },
                ModelChoice.AnthropicMessages => new { type = "message", role = "assistant", stop_reason = "end_turn",
                    content = new[] { new { type = "text", text = result } } },
                _ => new { choices = new[] { new { finish_reason = "stop", message = new { content = result } } } }
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply)) };
        }));
        var suffix = format == ModelChoice.Responses ? "responses" :
            format == ModelChoice.AnthropicMessages ? "anthropic/v1/messages" : "chat/completions";
        var log = new ConcurrentQueue<string>();
        using var background = new MatchBackground(folder, new BackgroundSearchClient(http), log.Enqueue);
        background.Prepare(scope, new("deepseek-flash", "test", "https://api.deepseek.com/" + suffix, format));
        await Until(() => log.Any(l => l.Contains("本场背景整理完成") || l.Contains("背景整理失败")), "Native-failure background did not complete.");
        var text = await BackgroundPlaybackCheck.Write(background, scope, 21, 400, name: "已确认球员");
        if (attempts != 2 || !text.Contains(web.Text) || !text.Contains(player.Text) || !text.Contains("有一条新的存档通用背景。") ||
            !text.Contains("过去曾为旧俱乐部出场8次。"))
            throw new InvalidDataException("The real writer must receive both old web selections and the newly organized game facts.");
    }

    private static async Task CheckSameMatchModelChange(string directory, HttpStatusCode? replacementFailure = null)
    {
        var scope = BackgroundScope.For(new FixtureDisplayNames("甲队", "乙队", "杯赛"), "2026-10-10",
            new[] { new MatchPlayer(21, "Home", "球员甲") }, null) with
            {
                Career = "fixture-switch", FixtureId = 21,
                Saved = new SavedMatchHistory("2026-10-08", replacementFailure == HttpStatusCode.NotImplemented
                    ? Array.Empty<SavedLeagueAppearance>() : new[] { new SavedLeagueAppearance(21, 31, "测试俱乐部", 8) })
            };
        var old = new LibraryEntry("old-match", "team", "甲队", "已确认的旧背景。", "web", "队史",
            "https://example.org/history", null, null, null, null, "long", DateTime.UtcNow, DateTime.UtcNow, null);
        new BackgroundLibrary(new() { [old.Id] = old },
            new() { [scope.MatchKey] = new(new[] { old.Id }, new()) }).Save(directory, publish => publish());
        var log = new ConcurrentQueue<string>();
        var handler = new ModelSwitchHandler(replacementFailure);
        using var http = new HttpClient(handler);
        using var background = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue);
        var before = new BackgroundSearchSettings("old-model", "", "https://example.invalid/first", ModelChoice.ChatCompletions);
        var after = before with
        {
            Model = replacementFailure == HttpStatusCode.NotImplemented ? "deepseek-flash" : "new-model",
            WriterEndpoint = "https://example.invalid/second"
        };
        background.Prepare(scope, before);
        await handler.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        if (replacementFailure == HttpStatusCode.ServiceUnavailable)
        {
            background.Prepare(null, before);
            await handler.FirstCanceled.Task.WaitAsync(TimeSpan.FromSeconds(4));
            // Change and restore the setting while the previous fixture is still canceling.
            background.Prepare(null, after);
            background.Prepare(null, before);
            background.Prepare(scope, before);
            await Task.Delay(50);
            if (handler.OriginalRequestCount != 1)
                throw new InvalidDataException("Returning while the original request cancels must not start it a second time.");
        }
        background.Prepare(scope, after);
        await handler.FirstCanceled.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await handler.SecondStarted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        handler.ReleaseFirst.TrySetResult();
        for (var i = 0; i < 10; i++) background.Prepare(scope, after);
        var whileWaiting = await BackgroundPlaybackCheck.Write(background, scope, 21, name: "球员甲");
        if (!whileWaiting.Contains(old.Text) || whileWaiting.Contains("换模后保留的新背景"))
            throw new InvalidDataException("Writing lost relevant existing background while the replacement request was waiting.");
        handler.ReleaseSecond.TrySetResult();
        if (replacementFailure != null)
        {
            var fallback = replacementFailure == HttpStatusCode.ServiceUnavailable ? "背景服务拒绝" : "背景整理未取得结果";
            await Until(() => log.Any(line => line.Contains(fallback)), "The failing model did not finish.");
            background.Prepare(null, after);
            background.Prepare(null, before);
            background.Prepare(scope, after);
            if (!(await BackgroundPlaybackCheck.Write(background, scope, 21, name: "球员甲")).Contains(old.Text))
                throw new InvalidDataException("Failed replacement or leaving the fixture discarded the old selection.");
            var third = after with { Model = "third-model", WriterEndpoint = "https://example.invalid/third" };
            background.Prepare(scope, third);
            await handler.ThirdStarted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
        await Until(() => log.Any(line => line.Contains("本场背景整理完成") || line.Contains("背景整理失败")),
            "The replacement did not reach publication.");
        if (!log.Any(line => line.Contains("本场背景整理完成")))
            throw new InvalidDataException("The replacement did not publish its result: " + string.Join(" / ", log));
        var actual = await BackgroundPlaybackCheck.Write(background, scope, 21, name: "球员甲");
        if (handler.ReplacementRequestCount != 1 || !actual.Contains(old.Text) || !actual.Contains("换模后保留的新背景"))
            throw new InvalidDataException("The replacement must make one request, and writing must receive both old and new facts.");
        background.Prepare(scope, before);
        await Task.Delay(25);
        if (handler.OriginalRequestCount != 1)
            throw new InvalidDataException("Switching again must not organize a match which has already been published.");
    }

    private sealed class ModelSwitchHandler(HttpStatusCode? replacementFailure) : HttpMessageHandler
    {
        internal readonly TaskCompletionSource FirstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource FirstCanceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ReleaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource SecondStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ReleaseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource ThirdStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int OriginalRequestCount, ReplacementRequestCount;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri.AbsolutePath == "/first")
            {
                Interlocked.Increment(ref OriginalRequestCount);
                FirstStarted.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException)
                {
                    FirstCanceled.TrySetResult();
                    await ReleaseFirst.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    throw;
                }
            }
            if (request.RequestUri.AbsolutePath == "/second")
            {
                Interlocked.Increment(ref ReplacementRequestCount);
                SecondStarted.TrySetResult();
                await ReleaseSecond.Task.WaitAsync(token);
                if (replacementFailure == HttpStatusCode.Accepted)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                        """{"choices":[{"finish_reason":"stop","message":{"content":"{\"players\":[],\"teams\":[{\"action\":\"remove\",\"id\":\"old-match\"}],\"competitions\":[],\"general\":[\"unknown-id\"],\"byPlayer\":{}}","server_tool_calls":[{"calls":[{"status":"failed","type":"deepseek_web_search","kind":"search"}]}]}}]}""") };
                if (replacementFailure is { } status) return new HttpResponseMessage(status);
            }
            else ThirdStarted.TrySetResult();
            const string body = """{"players":[],"teams":[{"action":"add","id":"fresh","subject":"甲队","topic":"存档新增","text":"换模后保留的新背景。","source":"game"}],"competitions":[],"general":["old-match","fresh"],"byPlayer":{}}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { choices = new[] { new { finish_reason = "stop", message = new { content = body } } } })) };
        }
    }

    internal static async Task Run(ModelChoice voice, string speechResponse)
    {
        var directory = Path.Combine(Path.GetTempPath(), "fm-background-" + Guid.NewGuid().ToString("N"));
        try
        {
            await CheckSameMatchModelChange(Path.Combine(directory, "mid-match-model-switch"));
            await CheckSameMatchModelChange(Path.Combine(directory, "mid-match-model-switch-recovery"), HttpStatusCode.ServiceUnavailable);
            await CheckSameMatchModelChange(Path.Combine(directory, "mid-match-search-unavailable"), HttpStatusCode.NotImplemented);
            await CheckSameMatchModelChange(Path.Combine(directory, "mid-match-search-invalid-selection"), HttpStatusCode.Accepted);
            await CheckRejectedSearchRetry(directory);
            foreach (var format in new[] { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages })
            {
                await CheckSharedFlashLibrary(directory, format, "deepseek-flash");
                await CheckSharedFlashLibrary(directory, format, "deepseek-flash", failure: true);
                await CheckPartialNativeFailure(directory, format, existingSelection: true);
                await CheckPartialNativeFailure(directory, format, existingSelection: false);
            }
            foreach (var format in new[] { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages })
                await CheckSharedFlashLibrary(directory, format, "deepseek-v4-pro");
            await CheckSharedFlashLibrary(directory, ModelChoice.ChatCompletions, "deepseek-flash", unfinished: "tool_calls");
            await CheckSharedFlashLibrary(directory, ModelChoice.AnthropicMessages, "deepseek-flash", unfinished: "tool_use");
            await CheckSharedFlashLibrary(directory, ModelChoice.AnthropicMessages, "deepseek-flash", unfinished: "pause_turn");
            foreach (var reason in new[] { "405", "empty" })
                await CheckSharedFlashLibrary(directory, ModelChoice.Responses, "deepseek-flash", recovery: reason);
            await CheckMeetingTopic(Path.Combine(directory, "topics"));
            await BackgroundGapCheck.Run(directory);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
