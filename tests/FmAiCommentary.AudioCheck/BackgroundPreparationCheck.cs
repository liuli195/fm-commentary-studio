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
    internal static async Task Until(Func<bool> condition, string failed)
    {
        for (var i = 0; i < 120 && !condition(); i++) await Task.Delay(15);
        if (!condition()) throw new InvalidDataException(failed);
    }

    private static async Task CheckPublicPageReader()
    {
        var source = new Uri("https://example.org/history");
        var requests = 0;
        var redirect = false;
        using var reader = new BackgroundPageReader(new TestHttpHandler(request =>
        {
            if (request.RequestUri != source || request.Headers.Authorization != null || request.Headers.Contains("x-api-key"))
                throw new InvalidDataException("Page requests must contain only the public address and no model credentials.");
            requests++;
            var reply = redirect ? new HttpResponseMessage(HttpStatusCode.Redirect) :
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<article><p>球场历史。</p></article>",
                    System.Text.Encoding.UTF8, "text/html") };
            if (redirect) reply.Headers.Location = new Uri("https://127.0.0.1/private");
            return Task.FromResult(reply);
        }));
        if ((await reader.Read(source, default))?.Text != "球场历史。") throw new InvalidDataException("Public text missing.");
        redirect = true;
        if (await reader.Read(source, default) != null || requests != 2)
            throw new InvalidDataException("A nonpublic redirect must be rejected before dispatch.");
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
        const string story = "俱乐部创办时，球迷亲手搭起了看台。";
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
            var obsolete = web with { Id = "obsolete", Source = "game", Career = scope.Career };
            var gamePlayer = obsolete with { Id = "old-game-player", Kind = "player", Subject = "22", Text = "第二名球员原有的存档履历。" };
            new BackgroundLibrary(new[] { web, webPlayer, unused, obsolete, gamePlayer }.ToDictionary(e => e.Id),
                new() { [scope.MatchKey] = new(new[] { web.Id }, new() { [21] = new[] { webPlayer.Id }, [22] = new[] { gamePlayer.Id } }) }).Save(folder, publish => publish());
        }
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
                subject = "甲队", text = story, source = "web", title = "队史", url, eventDate = "2024-04", freshness = "recent" } },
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
                    subject = "甲队", text = new string('字', i == 0 ? 55 : 50), source = i < 5 ? "game" : "web",
                    title = "测试", url = i < 5 ? null : url, freshness = i < 5 ? null : "long" }).ToArray();
                result = JsonSerializer.Serialize(new { players = Array.Empty<object>(), teams = rows, competitions = Array.Empty<object>(),
                    general = rows.Select(r => r.id), byPlayer = new { } }, BackgroundLibrary.Json);
            }
            if (recovery != null && attempts == 3)
            {
                using var input = JsonDocument.Parse(body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
                var directions = body.GetProperty("instructions").GetString();
                if (!directions.Contains("\"action\":\"add\",\"id\":\"g1\"") || !directions.Contains("\"general\":[\"g1\"]"))
                    throw new InvalidDataException("A new game-only fact must be demonstrated as both a change and a selected reference.");
                if (hasTool || input.RootElement.GetProperty("allowWeb").GetBoolean() || input.RootElement.GetProperty("nativeSearch").ValueKind != JsonValueKind.Null ||
                    input.RootElement.GetProperty("saved").GetArrayLength() != 1 || input.RootElement.GetProperty("existing").EnumerateArray().Any(r => r.GetProperty("source").GetString() != "game"))
                    throw new InvalidDataException("Recovery must use only current game evidence and existing game rows, without search.");
                result = JsonSerializer.Serialize(new { players = Array.Empty<object>(),
                    teams = new[] { new { action = "add", id = "game", subject = "甲队", text = "存档中的已知履历。", source = "game", title = "存档", url = (string)null, freshness = (string)null },
                        new { action = "add", id = "web", subject = "甲队", text = story + new string('字', 101), source = "web", title = "不应加入", url, freshness = "long" } }.Concat(
                        recovery == "empty" ? new[] { new { action = "remove", id = "obsolete", subject = "甲队", text = new string('删', 101), source = "game", title = "存档", url = (string)null, freshness = (string)null } } : Array.Empty<object>()),
                    competitions = Array.Empty<object>(), general = new[] { "game", "web" }, byPlayer = new System.Collections.Generic.Dictionary<string, string[]> { ["21"] = new[] { "game" } } });
            }
            if (isFlashSearch) result = "A short source summary.";
            var sources = failure ? Array.Empty<object>() : new object[] { new { type = "url", url, title = "队史" } };
            object reply = format switch
            {
                ModelChoice.Responses => new { status = "completed", output = new object[] {
                    new { type = "web_search_call", status = failure ? "failed" : "completed", action = new { type = "search", sources } },
                    new { type = "message", status = "completed", role = "assistant", content = new[] { new { type = "output_text", text = result } } } } },
                ModelChoice.ChatCompletions => new { choices = new[] { new { finish_reason = !isFlashSearch && unfinished != null ? unfinished : "stop", message = new { role = "assistant",
                    content = result, server_tool_calls = supportsSearch ? new object[] { new { calls = new[] { new { type = "deepseek_web_search", kind = "search",
                        status = failure ? "failed" : "completed", sources } } } } : Array.Empty<object>() } } } },
                _ => new { type = "message", role = "assistant", stop_reason = !isFlashSearch && unfinished != null ? unfinished : "end_turn", usage = new { server_tool_use = new { tool_search = 3, web_search_requests = 2 } }, content = new object[] {
                    new { type = "server_tool_use", name = "web_search" },
                    new { type = "web_search_tool_result", content = failure ? (object)new[] { new { type = "web_search_tool_result_error", error_code = "too_many_requests" } } :
                        new[] { new { type = "web_search_result", url, title = "队史" } } },
                    new { type = "text", text = result } } }
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply)) };
        }));
        using var preparing = new MatchBackground(folder, new BackgroundSearchClient(http), log.Enqueue);
        preparing.Prepare(scope, settings);
        await Until(() => log.Any(m => m.Contains(unfinished == null ? "本场背景整理完成" : "背景整理失败")), "The selected model bypassed shared background preparation: " + format);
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
                if (!question.Contains(story) || !question.Contains("2024-04") || !question.Contains("上次查证") || !question.Contains("无需搜索"))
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

    internal static async Task Run(ModelChoice voice, string speechResponse)
    {
        await CheckPublicPageReader();
        var directory = Path.Combine(Path.GetTempPath(), "fm-background-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var format in new[] { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages })
            {
                await CheckSharedFlashLibrary(directory, format, "deepseek-flash");
                await CheckSharedFlashLibrary(directory, format, "deepseek-flash", failure: true);
            }
            foreach (var format in new[] { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages })
                await CheckSharedFlashLibrary(directory, format, "deepseek-v4-pro");
            await CheckSharedFlashLibrary(directory, ModelChoice.ChatCompletions, "deepseek-flash", unfinished: "tool_calls");
            await CheckSharedFlashLibrary(directory, ModelChoice.AnthropicMessages, "deepseek-flash", unfinished: "tool_use");
            await CheckSharedFlashLibrary(directory, ModelChoice.AnthropicMessages, "deepseek-flash", unfinished: "pause_turn");
            foreach (var reason in new[] { "405", "empty" })
                await CheckSharedFlashLibrary(directory, ModelChoice.Responses, "deepseek-flash", recovery: reason);
            await BackgroundGapCheck.Run(directory);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
