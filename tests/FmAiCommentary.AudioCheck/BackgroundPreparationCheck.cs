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

    private static async Task CheckMessagesSearch(bool flash = false)
    {
        const string endpoint = "https://example.org/tenant/anthropic/v1/messages?scope=demo";
        const string source = "https://example.org/archive";
        var subject = new BackgroundSubject("球队", "甲队", "", "队史");
        const string excerpt = "甲队的球场于1998年10月10日启用。";
        const string prefix = "1998-10-10 | 甲队 | - | ";
        var text = prefix + excerpt;
        var model = flash ? "deepseek-flash" : "deepseek-v4-pro";
        var tool = flash ? "deepseek_web_search" : "web_search_20250305";
        string variant = "native";
        var reports = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var body = json.RootElement;
            if (request.RequestUri.AbsoluteUri != endpoint || request.Headers.GetValues("x-api-key").Single() != "same-key" ||
                request.Headers.GetValues("anthropic-version").Single() != "2023-06-01" ||
                body.GetProperty("model").GetString() != model ||
                body.GetProperty("tools")[0].GetProperty("type").GetString() != tool ||
                body.GetProperty("messages")[0].GetProperty("role").GetString() != "user")
                throw new InvalidDataException("Standard Messages search must use the selected writer endpoint, key, model and protocol.");
            var savedExcerpt = variant switch
            {
                "former" => "林海于1998年10月10日曾效力于北城足球俱乐部。",
                "former-denied" => "林海于1998年10月10日不曾效力于北城足球俱乐部。",
                "former-reserves" => "林海于1998年10月10日曾效力于北城足球俱乐部二队。",
                "former-other-player" => "林海于1998年10月10日与曾效力于北城足球俱乐部的王锋同场竞技。",
                "rumor" => "据称甲队于1998年10月10日赢得洲际决赛的消息不实。",
                "question" => "## 甲队于1998年10月10日赢得洲际决赛？\n实际并未夺冠。",
                "reported-date" => "甲队的新球场于10月12日启用，据1998年10月20日的赛报记载。",
                "english-reported-date" => "甲队 opened its new stadium on 12 October, according to the report dated 20 October 1998.",
                _ => excerpt,
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
            {
                type = "message", role = "assistant", stop_reason = "end_turn",
                usage = new { input_tokens = 8, output_tokens = 4, server_tool_use = new { web_search_requests = 1, tool_search = 2 } },
                content = new object[]
                {
                    new { type = "server_tool_use", id = "query", name = "web_search" },
                    new { type = "web_search_tool_result", tool_use_id = "query", content = variant == "limited"
                        ? flash ? (object)new[] { new { type = "web_search_tool_result_error", error_code = "too_many_requests" } }
                            : new { type = "web_search_tool_result_error", error_code = "too_many_requests" }
                        : new[] { new { type = "web_search_result", url = source, title = "官方历史", snippet = savedExcerpt } } },
                    new { type = "text", text = variant is "split" or "uncited-tail" ? prefix : "" },
                    variant is "native" or "split" or "uncited-tail" or "misdated" or "self-cite"
                        ? (object)new { type = "text", text = variant switch
                        {
                            "split" => excerpt + "\n", "uncited-tail" => excerpt.TrimEnd('。'),
                            "misdated" => "1998-10-11 | 甲队 | - | " + excerpt,
                            "self-cite" => prefix + "甲队于1998年10月10日赢得洲际决赛。", _ => text
                        }, citations = new[] { new { type = "web_search_result_location", url = source, title = "官方历史",
                            cited_text = variant == "self-cite" ? "甲队于1998年10月10日赢得洲际决赛。" : excerpt } } }
                        : new { type = "text", text = variant switch
                        {
                            "excerpt" => text + " | " + source,
                            "fake" or "rumor" or "question" => prefix + "甲队于1998年10月10日赢得洲际决赛。 | " + source,
                            "reported-date" or "english-reported-date" => "2026-10-10 | 甲队 | - | " + savedExcerpt + " | " + source,
                            "former" or "former-denied" or "former-reserves" or "former-other-player" =>
                                "1998-10-10 | 林海 | 1980-04-08 | " + savedExcerpt + " | " + source,
                            _ => text,
                        } },
                    new { type = "text", text = variant == "uncited-tail" ? "并赢得洲际决赛。" : "" },
                }
            })) };
        }));
        var client = new BackgroundSearchClient(http);
        var settings = new BackgroundSearchSettings(model, "same-key", endpoint, ModelChoice.AnthropicMessages);
        foreach (var example in new[] { "native", "split", "excerpt", "fake", "rumor", "question", "reported-date", "english-reported-date", "uncited", "uncited-tail", "misdated" })
        {
            variant = example;
            var fact = await client.Search(subject, "2026-10-10", settings, reports.Enqueue, default);
            if (example is "native" or "split" or "excerpt"
                ? fact?.Url != source || fact.EventDate != "1998-10-10" || fact.Text.Contains('|')
                : fact != null)
                throw new InvalidDataException("Standard Messages search did not correctly admit or reject the evidence.");
        }
        variant = "former";
        var player = new BackgroundSubject("球员", "林海", "北城足球俱乐部", "是否曾效力对手", "1980-04-08");
        var previousClub = await client.Search(player, "2026-10-10", settings, reports.Enqueue, default);
        if (previousClub?.VerifiedFormerClub != true || previousClub.Text != player.FormerClubStatement || previousClub.Url != source)
            throw new InvalidDataException("Messages lost a direct, dated former-club source.");
        foreach (var negative in new[] { "former-denied", "former-reserves", "former-other-player" })
        {
            variant = negative;
            if (await client.Search(player, "2026-10-10", settings, reports.Enqueue, default) != null)
                throw new InvalidDataException("Messages accepted an unrelated former-club source: " + negative);
        }
        if (flash)
        {
            variant = "self-cite";
            if (await client.Search(subject, "2026-10-10", settings, reports.Enqueue, default) != null)
                throw new InvalidDataException("Flash Messages accepted its own output as webpage evidence.");
        }
        variant = "limited";
        try
        {
            await client.Search(subject, "2026-10-10", settings, reports.Enqueue, default);
            throw new InvalidDataException("A temporarily limited tool is not a successful empty search.");
        }
        catch (BackgroundSearchRejected error) when (error.StatusCode == HttpStatusCode.TooManyRequests) { }
        if (!reports.Any(report => report.Contains(flash ? "网页查询 2 次" : "网页查询 1 次")))
            throw new InvalidDataException("The standard Messages tool-usage count was not recorded.");
    }

    private static async Task CheckFlashSearch()
    {
        await CheckMessagesSearch(flash: true);
        await CheckFlashReadPage();
        const string source = "https://example.org/archive";
        const string excerpt = "甲队的球场于1998年10月10日启用。";
        var subject = new BackgroundSubject("球队", "甲队", "", "队史");
        foreach (var format in new[] { ModelChoice.Responses, ModelChoice.ChatCompletions })
        {
            var endpoint = "https://example.org/tenant/selected-" + format;
            var variant = "valid";
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                var body = json.RootElement;
                if (request.RequestUri.AbsoluteUri != endpoint || request.Headers.Authorization?.Parameter != "same-key" ||
                    body.GetProperty("model").GetString() != "deepseek-flash" ||
                    body.GetProperty("tools")[0].GetProperty("type").GetString() != "deepseek_web_search" ||
                    body.TryGetProperty("tool_choice", out _))
                    throw new InvalidDataException("Flash search must select its native tool on the exact configured endpoint.");
                var prefix = variant == "wire-date" ? "2026-10-10 | 甲队 | - | " : "1998-10-10 | 甲队 | - | ";
                var statement = variant == "unrelated" ? "甲队于1998年10月10日赢得洲际决赛。" : excerpt;
                var text = prefix + statement;
                var link = variant == "wrong-url" ? "https://example.org/unrelated" : source;
                var annotation = new { url = link, title = "官方历史", start_index = prefix.Length, end_index = text.Length };
                var sources = new[] { new { type = "url", url = source, title = "官方历史",
                    snippet = variant == "wire-date" ? "## " + excerpt + "\n档案馆藏" : excerpt } };
                if (format == ModelChoice.Responses)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        status = "completed", output = new object[]
                        {
                            new { type = "web_search_call", status = "completed", action = new { type = "search", sources } },
                            new { type = "message", role = "assistant", status = "completed", content = new[] { new
                            {
                                type = "output_text", text, annotations = new[] { new { type = "url_citation", url = link,
                                    title = "官方历史", start_index = prefix.Length, end_index = text.Length } },
                            } } },
                        }
                    })) };
                var reply = new
                {
                    choices = new[] { new { finish_reason = "stop", message = new
                    {
                        role = "assistant",
                        content = text,
                        annotations = new[] { new { type = "url_citation", url_citation = annotation } },
                        server_tool_calls = new[] { new { calls = new[]
                        {
                            new { type = "deepseek_web_search", kind = "search", status = "completed",
                                action = new { type = "search" },
                                sources },
                        } } },
                    } } },
                    usage = new { prompt_tokens = 12, completion_tokens = 8, server_tool_use = new { tool_search = 3 } },
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply)) };
            }));
            var reports = new ConcurrentQueue<string>();
            var fact = await new BackgroundSearchClient(http).Search(subject, "2026-10-10",
                new("deepseek-flash", "same-key", endpoint, format), reports.Enqueue, default);
            if (fact?.Url != source || format == ModelChoice.ChatCompletions && !reports.Any(report => report.Contains("网页查询 3 次")))
                throw new InvalidDataException("Flash search must recognize the factual evidence and report actual usage.");
            variant = "wire-date";
            var corrected = await new BackgroundSearchClient(http).Search(subject, "2026-10-10",
                new("deepseek-flash", "same-key", endpoint, format), _ => { }, default);
            if (corrected?.EventDate != "1998-10-10")
                throw new InvalidDataException("The source's date must replace a copied search cutoff.");
            foreach (var invalid in new[] { "unrelated", "wrong-url" })
            {
                variant = invalid;
                if (await new BackgroundSearchClient(http).Search(subject, "2026-10-10",
                    new("deepseek-flash", "same-key", endpoint, format), _ => { }, default) != null)
                    throw new InvalidDataException("Flash accepted a false or unrelated citation: " + invalid);
            }
        }
    }

    private static async Task CheckFlashReadPage()
    {
        const string source = "https://example.org/archive";
        const string quote = "甲队的球场于1998年10月10日启用。";
        var fourFields = $"1998-10-10 | 甲队 | - | {quote}";
        var text = fourFields + " | " + source;
        var annotation = new { type = "url_citation", url = source, title = "档案", start_index = fourFields.Length - quote.Length, end_index = fourFields.Length };
        var link = new[] { new { type = "web_search_result", url = source, title = "档案" } };
        var responses = new { status = "completed", output = new object[]
        {
            new { type = "web_search_call", status = "completed", action = new { type = "search", sources = link } },
            new { type = "message", role = "assistant", status = "completed", content = new[] { new { type = "output_text", text, annotations = new[] { annotation } } } }
        } };
        var messages = new { type = "message", role = "assistant", stop_reason = "end_turn", content = new object[]
        {
            new { type = "web_search_tool_result", content = link }, new { type = "text", text,
                citations = new[] { new { type = "web_search_result_location", url = source, title = "档案" } } }
        } };
        var chat = new { choices = new[] { new { finish_reason = "stop", message = new
        {
            role = "assistant", content = text, annotations = new[] { annotation }, server_tool_calls = new[] { new { calls = new[]
                { new { type = "deepseek_web_search", kind = "search", status = "completed", sources = link } } } }
        } } } };
        foreach (var (format, wire) in new (string, object)[]
            { (ModelChoice.Responses, responses), (ModelChoice.AnthropicMessages, messages), (ModelChoice.ChatCompletions, chat) })
        {
            var body = JsonSerializer.Serialize(wire);
            var reads = 0;
            using var model = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(body) })));
            var client = new BackgroundSearchClient(model, readPage: (uri, _) =>
            {
                reads++;
                return Task.FromResult(uri.AbsoluteUri == source ? new BackgroundPage(uri, "档案", quote) : null);
            });
            Task<BackgroundFact> Search() => client.Search(new BackgroundSubject("球队", "甲队", "", "队史"), "2026-10-10",
                new("deepseek-flash", "key", "https://example.invalid/search", format), _ => { }, default);
            var fact = await Search();
            if (fact?.Url != source || fact.EventDate != "1998-10-10" || reads != 1)
                throw new InvalidDataException("A Flash source without a snippet must use the shared page verifier: " + format);
            body = body.Replace("\"type\":\"web_search_result\",\"url\"", "\"type\":\"web_search_result\",\"snippet\":" +
                JsonSerializer.Serialize(quote) + ",\"url\"");
            if ((await Search())?.Url != source || reads != 1)
                throw new InvalidDataException("A Flash source with an exact matching snippet must not open a page: " + format);
            body = JsonSerializer.Serialize(wire).Replace(JsonSerializer.Serialize(text), JsonSerializer.Serialize(fourFields));
            if ((await Search())?.Url != source || reads != 2)
                throw new InvalidDataException("An incomplete citation must retain its tool source for page reading: " + format);
        }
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

    internal static async Task Run(ModelChoice voice, string speechResponse)
    {
        await CheckFlashSearch();
        await CheckPublicPageReader();
        var directory = Path.Combine(Path.GetTempPath(), "fm-background-" + Guid.NewGuid().ToString("N"));
        try { await BackgroundGapCheck.Run(directory); }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
