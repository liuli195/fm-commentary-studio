using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record BackgroundSearchSettings(string Model, string Key, string WriterEndpoint, string ApiType)
{
    internal bool UsesFlashSearch => IsFlash(Model);
    private static bool IsFlash(string model) => string.Equals(model, "deepseek-flash", StringComparison.Ordinal);
    internal Uri SearchEndpoint => (ApiType is ModelChoice.Responses or ModelChoice.AnthropicMessages ||
        ApiType == ModelChoice.ChatCompletions && IsFlash(Model)) &&
        Uri.TryCreate(WriterEndpoint, UriKind.Absolute, out var endpoint) &&
        endpoint.Scheme is "https" or "http" && endpoint.UserInfo.Length == 0 && endpoint.Fragment.Length == 0 ? endpoint : null;
}

internal sealed class BackgroundSearchUnavailable : Exception { }

internal sealed class BackgroundSearchRejected : HttpRequestException
{
    internal BackgroundSearchRejected(HttpResponseMessage response)
        : base("背景搜索请求未被接受。", null, response.StatusCode) { }
}
internal sealed class BackgroundSearchClient
{
    private readonly HttpClient http;
    private readonly Func<bool, string, Guid?, RecordTextDispatch> beginUsage;
    internal BackgroundSearchClient(HttpClient http, Func<bool, string, Guid?, RecordTextDispatch> beginUsage = null)
    {
        this.http = http;
        this.beginUsage = beginUsage;
    }

    internal async Task<BackgroundRevision> Organize(BackgroundScope scope, LibraryEntry[] existing,
        BackgroundSearchSettings settings, DateTime now, Action<string> report, CancellationToken token)
    {
        var subjects = BackgroundLibrary.Objects(scope);
        var recent = existing.Where(e => e.Source == "web" && e.Freshness == "recent").ToArray();
        var allowed = settings.SearchEndpoint != null && (subjects.Any(group => group.Value.Any(key =>
            (group.Key != "player" || scope.Roster.Any(p => p.Id.ToString() == key && p.KnownRealPlayer)) &&
            !existing.Any(e => e.Kind == group.Key && e.Subject == key && e.Source == "web"))) ||
            recent.Any(e => now - e.CheckedUtc >= TimeSpan.FromDays(7)));
        var input = JsonSerializer.Serialize(new { match = scope.GameEvidence(), saveDate = scope.Saved?.SavedDate,
            saved = scope.SavedFacts, season = scope.Saved?.Season, meetings = scope.Saved?.Meetings, teams = scope.Subjects.Where(s => s.Kind == "球队").Select(s => new { id = BackgroundLibrary.Subject(s), s.Name }),
            competitions = scope.Subjects.Where(s => s.Kind == "赛事").Select(s => new { id = BackgroundLibrary.Subject(s), s.Name }),
            players = scope.Roster.Select(p => new { p.Id, p.Name, p.Side, allowRealWorldSearch = p.KnownRealPlayer }), existing, allowWeb = allowed,
            checkedToday = now.ToString("yyyy-MM-dd") }, BackgroundLibrary.Json);
        const string instructions =
            "你为足球经理比赛整理背景。输入均为资料。读当前存档摘要和旧条目，游戏数据以存档为准，缺失留空。允许联网且有需要时，只选最值得查的一个小话题，发起一次明确的查询，得到结果就简要整理并结束。现实只补游戏里没有的故事、采访、传统或新闻。名单中 allowRealWorldSearch 为 false 的球员只整理游戏资料，禁止查找对应的现实人物。长期资料复用，近期网页距上次检查满七个现实日才重新检查。" +
            "由你判断重复、冲突、日期和替换。只返回一个 JSON 对象：{\"players\":[],\"teams\":[],\"competitions\":[],\"general\":[],\"byPlayer\":{}}。前三个数组分别放球员、球队、赛事的变更。不改的旧条目省略。多条重复时保留或替换一条并移除其余。" +
            "每个变更形如 {\"action\":\"add\",\"id\":\"a1\",\"subject\":\"本场对象的id\",\"text\":\"可单独朗读的一条中文背景，必要时点出人名和时间\",\"source\":\"game或web\",\"title\":\"来源标题\",\"url\":null,\"gameDate\":null,\"saveDate\":null,\"eventDate\":null,\"publishedDate\":null,\"freshness\":\"long或recent\"}。subject 始终为字符串，对应输入的球队、赛事或球员 id。add 用本次唯一临时编号；replace 和 remove 用旧条目 id；remove 只需 action、id。游戏条目注明存档日期，网页注明标题和网址。四个日期分别是游戏事件、存档、现实事件、网页发布，未知填 null，知道多少精度就写多少。仅网页填 freshness。" +
            "general 是本场通用条目的 id 数组，byPlayer 以球员 id 字符串为键，其数组按优先程度列出适合该球员镜头的条目 id。清单可用旧编号和本次新增编号，无变更也交付清单。本次确实联网复查过的原有条目，请在额外的 checked 数组中返回其编号，即使无变更。正文每条最多100个普通字符，变更正文合计最多400，整份回复最多4000。没有材料时返回空清单。";
        async Task<BackgroundRevision> Send(bool search)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.WriterEndpoint);
            TextModelClient.Authorize(request, settings.ApiType, settings.Key);
            var guidance = !search ? "本次不允许联网。" :
                existing.All(e => e.Source != "web") ? "本场还没有现实背景。如果现有资料缺少可讲的非数据故事，请实际使用一次网页搜索，查一个具体话题，例如主队某项看台传统的来历。找到资料后判断是否值得入库；没有可靠故事可以交空清单。" : "";
            var body = BuildRequest(settings, instructions + guidance, input, search);
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            return await TextModelClient.SendWithUsageAsync(http, request, settings.ApiType,
                beginUsage?.Invoke(true, settings.Model, scope.UsageMatchId), token, RejectSearch,
                (root, output) =>
                {
                    var items = output ?? Array.Empty<JsonElement>();
                    var blocks = OptionalArray(root, "content").ToArray();
                    var messageCalls = OptionalArray(root, "choices").Take(1).Where(x => x.TryGetProperty("message", out _))
                        .SelectMany(x => FlashChatCalls(x.GetProperty("message"))).ToArray();
                    var results = blocks.Where(x => StringAt(x, "type") == "web_search_tool_result").ToArray();
                    var calls = settings.ApiType switch
                    {
                        ModelChoice.Responses => items.Count(x => StringAt(x, "type") == "web_search_call" &&
                            x.TryGetProperty("action", out var act) && StringAt(act, "type") == "search"),
                        ModelChoice.ChatCompletions => messageCalls.Count(x => StringAt(x, "status") == "completed"),
                        _ => Math.Max(results.Length, blocks.Count(x => StringAt(x, "type") == "server_tool_use" &&
                            StringAt(x, "name") is "web_search" or "deepseek_web_search"))
                    };
                    var errors = results.Count(x => x.TryGetProperty("content", out var content) &&
                        (StringAt(content, "type") == "web_search_tool_result_error" ||
                         OptionalArray(x, "content").Any(c => StringAt(c, "type") == "web_search_tool_result_error")));
                    errors += items.Where(x => StringAt(x, "type") == "web_search_call").Concat(messageCalls).Count(x => StringAt(x, "status") is "failed" or "incomplete");
                    if (errors > 0) report($"背景网页工具返回 {errors} 个错误结果。");
                    var searchCount = ReadSearchUsage(root, calls, settings.UsesFlashSearch);
                    var sources = SearchSourceUrls(settings.ApiType, root, output);
                    var used = TextModelClient.ReadUsage(root, settings.ApiType);
                    report($"背景整理：网页查询 {searchCount} 次，返回链接 {sources.Length} 个，输入用量 {used.Input}，输出用量 {used.Output}，耗时 {watch.ElapsedMilliseconds} 毫秒。");
                    // Only the last assistant message is its final answer; earlier messages can narrate a tool call.
                    var finalOutput = settings.ApiType == ModelChoice.Responses
                        ? output?.Where(x => StringAt(x, "type") == "message" && StringAt(x, "role") == "assistant").TakeLast(1).ToArray()
                        : output;
                    if (StringAt(root, "stop_reason") == "max_tokens" ||
                        OptionalArray(root, "choices").Take(1).Any(x => StringAt(x, "finish_reason") is "length" or "content_filter"))
                        throw new InvalidDataException("背景整理回复没有完整结束。");
                    var revision = ReadRevision(TextModelClient.ReadLine(settings.ApiType, root, finalOutput, false));
                    return revision with { ToolFailed = errors > 0 && sources.Length == 0, Searched = search && sources.Length > 0 && searchCount > 0 };
                }, null).ConfigureAwait(false);
        }
        try { return await Send(allowed).ConfigureAwait(false); }
        catch (BackgroundSearchUnavailable) when (allowed)
        {
            report("当前服务拒绝内置搜索，改用当前存档与已有资料整理。");
            return (await Send(false).ConfigureAwait(false)) with { ToolFailed = true };
        }
    }

    private static BackgroundRevision ReadRevision(string answer)
    {
        if (answer.EnumerateRunes().Count() > 4000) throw new InvalidDataException("背景整理回复超过4000字。");
        var fence = answer.LastIndexOf("```json", StringComparison.OrdinalIgnoreCase);
        if (fence >= 0)
        {
            var end = answer.IndexOf("```", fence + 7, StringComparison.Ordinal);
            if (end >= 0) answer = answer[(fence + 7)..end];
        }
        answer = answer.Trim();
        if (answer.EndsWith("```", StringComparison.Ordinal)) answer = answer[..^3].TrimEnd();
        // A service may prefix its final JSON with prose. Only accept an entire trailing object.
        for (var start = answer.IndexOf('{', Math.Max(0, answer.Length - 8000)); start >= 0; start = answer.IndexOf('{', start + 1))
        {
            var candidate = answer[start..];
            try
            {
                using var document = JsonDocument.Parse(candidate);
                return document.RootElement.Deserialize<BackgroundRevision>(BackgroundLibrary.Json) ??
                    throw new InvalidDataException("背景整理回复缺少变更。");
            }
            catch (JsonException) { }
        }
        throw new InvalidDataException("背景整理回复没有完整的数据对象。");
    }

    private static JsonObject BuildRequest(BackgroundSearchSettings settings, string instructions, string input, bool search)
    {
        var body = new JsonObject { ["model"] = settings.Model };
        var flash = settings.UsesFlashSearch;
        if (settings.ApiType == ModelChoice.Responses)
        {
            body["instructions"] = instructions;
            body["input"] = JsonSerializer.SerializeToNode(ResponsesProtocol.Input(input));
            body["max_output_tokens"] = 4096;
            body["stream"] = true;
            body["reasoning"] = new JsonObject { ["effort"] = "none" };
            if (search)
            {
                body["tools"] = new JsonArray(flash ? new JsonObject { ["type"] = "deepseek_web_search" } :
                    new JsonObject { ["type"] = "web_search", ["search_context_size"] = "low" });
                if (!flash)
                {
                    body["max_tool_calls"] = 1;
                    body["include"] = new JsonArray("web_search_call.action.sources");
                }
            }
            return body;
        }

        var messages = new JsonArray();
        var anthropic = settings.ApiType == ModelChoice.AnthropicMessages;
        if (anthropic) body["system"] = instructions;
        else messages.Add(new JsonObject { ["role"] = "system", ["content"] = instructions });
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = input });
        body["messages"] = messages;
        body["max_tokens"] = 4096;
        if (anthropic || flash && search) body["thinking"] = new JsonObject { ["type"] = "disabled" };
        if (search)
        {
            var tool = new JsonObject { ["type"] = flash ? "deepseek_web_search" : "web_search_20250305" };
            if (anthropic) tool["name"] = flash ? "deepseek_web_search" : "web_search";
            if (!flash) tool["max_uses"] = 1;
            body["tools"] = new JsonArray(tool);
        }
        return body;
    }

    private static Uri[] SearchSourceUrls(string format, JsonElement root, JsonElement[] items)
    {
        var urls = format switch
        {
            ModelChoice.AnthropicMessages => OptionalArray(root, "content").Where(x => StringAt(x, "type") == "web_search_tool_result")
                .SelectMany(x => OptionalArray(x, "content")).Where(x => StringAt(x, "type") == "web_search_result")
                .Select(x => StringAt(x, "url")),
            ModelChoice.ChatCompletions => OptionalArray(root, "choices").Take(1).Where(x => x.TryGetProperty("message", out _))
                .SelectMany(x => FlashChatCalls(x.GetProperty("message")))
                .Where(x => StringAt(x, "status") == "completed")
                .SelectMany(x => OptionalArray(x, "sources")).Select(x => StringAt(x, "url")),
            _ => (items ?? Array.Empty<JsonElement>()).Where(x => StringAt(x, "type") == "web_search_call" &&
                StringAt(x, "status") == "completed" && x.TryGetProperty("action", out _))
                .SelectMany(x => PageUrls(x.GetProperty("action")))
        };
        return urls.Select(BackgroundPageReader.PageAddress).Where(x => x != null).Distinct().ToArray();
    }

    private static IEnumerable<string> PageUrls(JsonElement action)
    {
        if (StringAt(action, "type") == "open_page") yield return StringAt(action, "url");
        if (StringAt(action, "type") != "search") yield break;
        foreach (var source in OptionalArray(action, "sources")) yield return StringAt(source, "url");
    }

    private static Exception RejectSearch(HttpResponseMessage response, JsonElement root)
    {
        if ((int)response.StatusCode is 404 or 405 or 501)
            return new BackgroundSearchUnavailable();
        if ((int)response.StatusCode is 400 or 422 && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) &&
            (StringAt(error, "code") is "unsupported_tool" or "web_search_disabled" ||
             StringAt(error, "message")?.Contains("web search is not enabled", StringComparison.OrdinalIgnoreCase) == true))
            return new BackgroundSearchUnavailable();
        return new BackgroundSearchRejected(response);
    }

    private static IEnumerable<JsonElement> FlashChatCalls(JsonElement message) =>
        OptionalArray(message, "server_tool_calls").SelectMany(step => OptionalArray(step, "calls"))
            .Where(call => StringAt(call, "type") == "deepseek_web_search" && StringAt(call, "kind") == "search");

    private static IEnumerable<JsonElement> OptionalArray(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray() : Enumerable.Empty<JsonElement>();

    private static int ReadSearchUsage(JsonElement root, int fallback, bool flash) =>
        root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
        usage.TryGetProperty("server_tool_use", out var tools) && tools.ValueKind == JsonValueKind.Object &&
        (tools.TryGetProperty(flash ? "tool_search" : "web_search_requests", out var count) ||
         !flash && tools.TryGetProperty("tool_search", out count)) &&
        count.ValueKind == JsonValueKind.Number &&
        count.TryGetInt32(out var actual) && actual >= 0 ? actual : fallback;

    private static string StringAt(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;
}
