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

    private static async Task CheckReadOriginalPage()
    {
        const string url = "https://example.org/final";
        const string quote = "On 20 May 1992, Barcelona won the European Cup.";
        const string sample = """
            {"status":"completed","output":[
              {"type":"web_search_call","status":"completed","action":{"type":"search"}},
              {"type":"web_search_call","status":"completed","action":{"type":"open_page","url":"https://example.org/final#ws_call_id=sample"}},
              {"type":"message","role":"assistant","status":"completed","content":[{"type":"output_text","annotations":[],"text":"1992-05-20 | Barcelona | - | On 20 May 1992, Barcelona won the European Cup. | https://example.org/final"}]}
            ]}
            """;
        var response = sample;
        using var model = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(response) })));
        var subject = new BackgroundSubject("球队", "Barcelona", "首次夺得欧冠", "队史");
        var requests = 0;
        var html = "<article><p>On 20 May 1992, <b>Barcelona</b> won the European Cup.</p></article>";
        HttpStatusCode pageStatus = HttpStatusCode.OK;
        Uri redirect = null;
        using var pages = new BackgroundPageReader(new TestHttpHandler(request =>
        {
            if (request.RequestUri.AbsoluteUri != url || request.Headers.Authorization != null || request.Headers.Contains("x-api-key"))
                throw new InvalidDataException("A page request must use the tool's source without the model credential.");
            requests++;
            var reply = new HttpResponseMessage(pageStatus) { Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html") };
            reply.Headers.Location = redirect;
            return Task.FromResult(reply);
        }));
        var client = new BackgroundSearchClient(model, readPage: pages.Read);
        Task<BackgroundFact> Search() => client.Search(subject, "2026-12-05",
            new("model", "model-secret", "https://example.invalid/responses", ModelChoice.Responses), _ => { }, default);
        var fact = await Search();
        if (fact?.Text != quote || fact.Url != url || fact.EventDate != "1992-05-20")
            throw new InvalidDataException("A source from the search tool must be verified against its original page.");
        response = sample.Replace("open_page", "find_in_page");
        if (await Search() != null || requests != 1)
            throw new InvalidDataException("A bare answer URL or page-find record must not authorize reading.");
        response = sample.Replace(url, url + "?value=model%2Dsecret");
        if (await Search() != null || requests != 1)
            throw new InvalidDataException("A provider URL must not forward the model key to a public site.");
        response = sample.Replace("1992-05-20", "1992-05-21").Replace("20 May", "21 May");
        if (await Search() != null || requests != 2)
            throw new InvalidDataException("A changed date must not be accepted from the original page.");
        response = sample;
        html = "<article><script>" + quote + "</script><p>Another story.</p></article>";
        if (await Search() != null || requests != 3)
            throw new InvalidDataException("Script text is not page evidence.");
        pageStatus = HttpStatusCode.Redirect;
        redirect = new Uri("https://127.0.0.1/final");
        if (await Search() != null || requests != 4)
            throw new InvalidDataException("A redirect to a private site must not be followed.");
        pageStatus = HttpStatusCode.ServiceUnavailable;
        var retry = await client.SearchMatch(subject, "2026-12-05", new("model", "model-secret",
            "https://example.invalid/responses", ModelChoice.Responses), _ => { }, default, null, Array.Empty<BackgroundFact>());
        if (!retry.RetryPages || retry.Facts.Length != 0)
            throw new InvalidDataException("Temporary page errors must leave the job eligible for retry.");
        using var cited = Cited("Barcelona");
        response = await cited.Content.ReadAsStringAsync();
        if (await Search() == null || requests != 5)
            throw new InvalidDataException("An accepted citation must bypass direct page reading.");
    }

    private static async Task CheckReadPagePartialResults()
    {
        const string playerOneUrl = "https://example.org/player-one";
        const string playerTwoUrl = "https://example.org/player-two";
        const string quote = "On 20 May 1992, Sample Player won the European Cup.";
        const string date = "2026-12-05";
        var first = new BackgroundSubject("球员", "Sample Player", "足球运动员", "球员往事", "1970-01-01");
        var second = new BackgroundSubject("球员", "Another Player", "足球运动员", "球员往事", "1971-01-01");
        var topic = new BackgroundSubject("比赛", "主队对客队", "", "本场焦点球员");
        var scope = new BackgroundScope(date, new[] { topic }) { KnownPeople = new[] { first, second } };
        var text = $"1992-05-20 | Sample Player | 1970-01-01 | {quote} | {playerOneUrl}\n" +
            $"1992-05-20 | Another Player | 1971-01-01 | On 20 May 1992, Another Player won the European Cup. | {playerTwoUrl}\n忽略 | 1";
        var wire = JsonSerializer.Serialize(new { status = "completed", output = new object[]
        {
            new { type = "web_search_call", status = "completed", action = new { type = "search", sources = new[] { new { url = playerOneUrl }, new { url = playerTwoUrl } } } },
            new { type = "message", status = "completed", role = "assistant", content = new[] { new { type = "output_text", text } } }
        } });
        using var model = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(wire) })));
        var birth = "1970-01-01";
        var birthSubject = "Sample Player";
        var client = new BackgroundSearchClient(model, readPage: (uri, _) => uri.AbsoluteUri == playerOneUrl
            ? Task.FromResult(new BackgroundPage(uri, "Club report", $"{birthSubject} was born on {birth}.\n{quote}"))
            : Task.FromException<BackgroundPage>(new IOException("Sample page stream disconnected.")));
        Task<BackgroundAnswer> Search() => client.SearchMatch(topic, date, new("model", "model-secret", "https://example.invalid/responses",
            ModelChoice.Responses), _ => { }, default, scope, new[] { new BackgroundFact(first, "1991-01-01", "旧资料", "旧来源", playerOneUrl, DateTime.UtcNow) });
        var partial = await Search();
        if (partial.Facts.Length != 1 || partial.Facts[0].Text != quote || partial.Decisions.Length != 1)
            throw new InvalidDataException("A disconnected source must not erase an independently verified fact.");
        birth = "1972-01-01";
        var retry = await Search();
        if (retry.Facts.Length != 0 || retry.Decisions.Length != 1 || !retry.RetryPages)
            throw new InvalidDataException("Reject homonyms and retain a retry even alongside cache decisions.");
        birth = "1970-01-01";
        birthSubject = "Sample Player's brother";
        if ((await Search()).Facts.Length != 0)
            throw new InvalidDataException("A relative's birthdate cannot identify the player.");
        birthSubject = "Senior Sample Player";
        if ((await Search()).Facts.Length != 0)
            throw new InvalidDataException("A name suffix cannot identify a different player.");
    }

    private static async Task WriterGets(BackgroundFact[] facts, bool expected)
    {
        var names = new[] { new MatchPlayer(32, "Home", "林海"), new MatchPlayer(45, "Away", "小江") };
        var frame = new MatchSnapshot(1500, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var topic = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 1500, 15) { Team = "Home", Player = "林海" };
        var saved = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(32, 1, "旧甲", 1), new(32, 2, "旧乙", 1), new(32, 3, "旧丙", 1), new(32, 5, "旧东家", 8), new(45, 6, "另一旧主", 4, 2023), new(45, 6, "另一旧主", 11, 2024) });
        using var writing = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!prompt.Contains("另一旧主") || !prompt.Contains("2023") || !prompt.Contains("2024") || !prompt.Contains("旧丙") || !prompt.Contains("\"效力过的球队\":\"旧东家\"") || !prompt.Contains("2026-10-08") || !prompt.Contains("2026-10-10") ||
                prompt.Contains("https://example.org/archive") != expected || prompt.Contains("1998-10-10") != expected ||
                !prompt.Contains("游戏内信息和现实信息有冲突时，以游戏内信息为准。"))
                throw new InvalidDataException("The real writer lost another squad member’s history or a separate archived season.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content = """{"text":"无","direction":"平静","parameters":{}}""" } } } })) };
        }));
        var model = new ModelChoice("writer", "writer", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"writer"}""").AsObject());
        await new TacticalCommentary().WriteAsync(new TextModelClient(writing), model, frame, "上半场", new FixtureDisplayNames("主场", "旧东家", "示例杯"), names,
            highlight: (topic, ""), matchDate: "2026-10-10", materials: new(saved.For("2026-10-10", names), facts));
    }

    private static async Task CheckRosterSearch(string root)
    {
        var players = new[] { new MatchPlayer(1, "Home", "队长") { KnownRealPlayer = true, Captain = true },
            new MatchPlayer(2, "Home", "前锋") { KnownRealPlayer = true }, new MatchPlayer(3, "Away", "门将") { KnownRealPlayer = true },
            new MatchPlayer(4, "Home", "同名"), new MatchPlayer(5, "Away", "同名"), new MatchPlayer(6, "Home", "新星") };
        var saved = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(2, 10, "北城", 8),
            new(4, 20, "虚构青年队", 3, 2024), new(5, 30, "虚构二队", 5, 2024), new(6, 40, "虚构三队", 1, 2025) },
            new[] { new SavedPersonIdentity(1,"Captain One","1990-01-01"), new(2,"Star Player","1998-01-02"), new(3,"Other Star","1999-02-03"),
                new(4,"Generated Home","2004-01-01"), new(5,"Generated Away","2005-02-02"), new(6,"Generated Star","2005-03-03") });
        var savePath = Path.Combine(root, "version-check.fm");
        File.WriteAllText(savePath, "offline test");
        var career = new SaveHistorySession();
        career.Loading(savePath, false);
        career.Observe(true, false);
        var scope = BackgroundScope.For(new("南岸", "北城", "示例杯"), "2026-10-10", players, saved)
            .ForCareer(career.CurrentFile, "offline-test", null, career);
        var questions = new ConcurrentQueue<string>();
        using var http = new HttpClient(new TestHttpHandler(async req =>
        {
            using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            using var q = ReadQuery(json.RootElement);
            var name = q.RootElement.GetProperty("名称").GetString();
            var topic = q.RootElement.GetProperty("问题").GetString();
            questions.Enqueue(topic);
            if (topic != "本场焦点球员") return Cited(name, statement: name + "曾举办决赛。");
            var game = q.RootElement.GetProperty("本场游戏资料");
            var publicRows = game.GetProperty("存档资料").EnumerateArray().ToArray();
            var identities = game.GetProperty("已核实球员").EnumerateArray().ToArray();
            if (identities.Any(row => row.GetProperty("球员编号").GetInt32() is 4 or 5 or 6) || publicRows.Length != 1 || publicRows[0].GetProperty("球员编号").GetInt32() != 2 ||
                !identities.Any(row => row.GetProperty("球员编号").GetInt32() == 2 && row.GetProperty("姓名").GetString() == "Star Player"))
                throw new InvalidDataException("Search used private game players or could not join public history to the confirmed person.");
            var context = game.GetRawText();
            if (!new[] { "Captain One", "Star Player", "Other Star", "1998-01-02" }.All(n => context.Contains(n)) ||
                !q.RootElement.TryGetProperty("本场已有资料", out var existing) || existing.GetArrayLength() == 0)
                throw new InvalidDataException("The real search request lost roster or existing sources.");
            using var a = Cited("Star Player","1998-01-02",statement: "前锋在杯赛决赛梅开二度。",eventDate: "2025-01-12");
            using var b = Cited("Other Star","1999-02-03",statement: "门将在决赛扑出点球。",eventDate: "2025-01-13");
            var response = System.Text.Json.Nodes.JsonNode.Parse(await a.Content.ReadAsStringAsync());
            var second = System.Text.Json.Nodes.JsonNode.Parse(await b.Content.ReadAsStringAsync());
            using var c = Cited("Captain One","1990-01-01",statement: "队长在决赛打入制胜球。",eventDate: "2025-01-14");
            var third = System.Text.Json.Nodes.JsonNode.Parse(await c.Content.ReadAsStringAsync());
            if (json.RootElement.GetProperty("instructions").GetString().Contains("最多两人")) throw new InvalidDataException("The request still limits verified players.");
            response["output"].AsArray().Add(third["output"][1].DeepClone());
            response["output"].AsArray().Add(second["output"][1].DeepClone());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response.ToJsonString()) };
        }));
        var logs = new ConcurrentQueue<string>();
        using var research = new MatchBackground(Path.Combine(root, "roster-search"), new BackgroundSearchClient(http), logs.Enqueue);
        research.Prepare(scope, new("model", "", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await Until(() => research.Ready(scope).Count(f => f.Subject.Kind == "球员") == 3, "The verified third player was not delivered by the actual roster query.");
        var materials = research.ForWriting(scope);
        if (materials.Saved.Length != 4 || materials.Saved.Select(row => row.资料键).Distinct().Count() != 4 ||
            !ReferenceEquals(materials.Saved, research.ForWriting(scope).Saved))
            throw new InvalidDataException("The shared match snapshot lost one of two separately identified players with the same name.");
        using var writerHttp = new HttpClient(new TestHttpHandler(async req =>
        {
            using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!materials.Saved.All(row => prompt.Contains(row.资料键)) || !materials.Reality.All(f => prompt.Contains(f.Text)))
                throw new InvalidDataException("A later event did not receive the same complete local and public material.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = """{"text":"无","direction":"平静","parameters":{}}""" } } } })) };
        }));
        var writer = new TacticalCommentary();
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        foreach (var signal in new[] { new MatchSignal(1, 250, "EventDefaultShot", team: "Home", playerText: "前锋"),
            new MatchSignal(2, 500, "EventGoalieCatchBall", team: "Away", playerText: "门将", incomingPlayers: new[] { players[2] }) })
        {
            var frame = new MatchSnapshot(signal.Clock, 0, 0, MatchMode.Highlights, new[] { signal });
            await writer.WriteAsync(new TextModelClient(writerHttp), model, frame, "上半场", new("南岸","北城","示例杯"), players,
                matchDate: scope.Date, materials: writer.BackgroundAtOpening(research, scope, frame, null, "上半场", players, saved));
        }
        var otherScope = scope with { Career = "另一存档" };
        if (research.ForWriting(otherScope).Saved.Length != 0) throw new InvalidDataException("A different career inherited the private snapshot.");
        var change = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[] {
            new MatchSignal(5, 1000, "EventSubstitution", "换上门将", team: "Away", playerText: "门将", incomingPlayers: new[] { players[2] }) });
        research.ObserveIncident(scope, change);
        research.ObserveIncident(scope, change);
        await Until(() => questions.Count(q => q == "是否曾效力对手") == 1, "A confirmed substitution without a writing opportunity never registered its background question.");
        // The archived game supplies the event, index and clock; the roster, participants and wording are controlled.
        const string doubleChange = "换下新星，换上队长和前锋。";
        var participants = new[] { 1, 2, 6, 4 };
        var incoming = MatchPlayer.IncomingSubstitutes("Home", participants, players, doubleChange);
        var doubleSignal = new MatchSignal(889, 11609, "EventDoubleSubstitutionAtHalfTime", doubleChange, "Home", incomingPlayers: incoming);
        var doubleFrame = new MatchSnapshot(11609, 0, 0, MatchMode.Highlights, new[] { doubleSignal });
        var previousGaps = logs.Count(m => m.Contains("背景资料缺口"));
        research.ObserveIncident(scope, new MatchSnapshot(11609, 0, 0, MatchMode.Replay, new[] { doubleSignal }));
        if (logs.Count(m => m.Contains("背景资料缺口")) != previousGaps)
            throw new InvalidDataException("Replay substitution registered live background work.");
        var earlierRoster = new[] { new MatchPlayer(88, "Home", "队长") };
        var oldParticipants = MatchPlayer.IncomingSubstitutes("Home", new[] { 88 }, earlierRoster, "换上队长。");
        research.ObserveIncident(scope, new MatchSnapshot(11608, 0, 0, MatchMode.Idle,
            new[] { new MatchSignal(888, 11608, "EventSubstitution", "换上队长。", "Home", incomingPlayers: oldParticipants) }));
        if (logs.Count(m => m.Contains("背景资料缺口")) != previousGaps)
            throw new InvalidDataException("A same-name player in a refreshed roster replaced the observed substitute's ID.");
        research.ObserveIncident(scope, doubleFrame);
        research.ObserveIncident(scope, doubleFrame);
        if (logs.Count(m => m.Contains("背景资料缺口")) != previousGaps + 2)
            throw new InvalidDataException("The confirmed halftime double substitution did not register both incoming players exactly once.");
        var triple = MatchPlayer.IncomingSubstitutes("Home", participants, players, "队长、前锋和新星替补登场。");
        if (!triple.Select(p => p.Name).OrderBy(n => n).SequenceEqual(new[] {"队长","前锋","新星"}.OrderBy(n => n)) ||
            MatchPlayer.IncomingSubstitutes("Home", new[] {1, 6}, players, doubleChange) is not [{ Id: 1 }] ||
            MatchPlayer.IncomingSubstitutes("Home", participants, players, "队长和前锋下场。").Length != 0 ||
            MatchPlayer.IncomingSubstitutes("Home", new[] { 4, 5 }, players, "换上同名。").Length != 0 ||
            !MatchSignal.ShouldRead(MatchMode.Idle, "EventTripleSubstitutionAtHalfTime", 11609, false))
            throw new InvalidDataException("Multiple substitutions must require both clear incoming wording and a matching event participant.");
        research.Opening(scope, scope.Fixture(), "fixture");
        await Until(() => research.Ready(scope).Any(f => f.Subject.Key == scope.Fixture().Key), "The dated fixture source never became ready.");
        File.AppendAllText(savePath, "changed before next poll");
        var lateFrame = new MatchSnapshot(1250, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>());
        var afterChange = writer.BackgroundAtOpening(research, scope, lateFrame, null, "上半场", players, saved);
        if (afterChange.Saved.Length != 0 || afterChange.Reality.Any(f => f.Subject.Kind == "球员") || !afterChange.Reality.Any(f => f.Subject.Key == scope.Fixture().Key) ||
            !afterChange.Reality.Any(f => f.Subject.Question == "双方交锋往事"))
            throw new InvalidDataException("A save rewritten between preparation and writing exposed private history or lost verified public pair history.");
        var before = questions.Count;
        research.Opening(scope, scope.Team("Away") with { Question = "近期新闻" }, "queued-before-next-poll");
        await Until(() => questions.Count > before || logs.Any(m => m.Contains("存档版本已变化")), "The pending search was not inspected.");
        if (questions.Count != before) throw new InvalidDataException("The background worker sent outdated saved evidence before the next poll.");
        if (questions.Any(q => q == "球队历史") || questions.Count(q => q == "本场比赛的赛前背景") != 1 || !questions.Contains("双方交锋往事") || questions.Count(q => q == "本场焦点球员") != 1)
            throw new InvalidDataException("The pre-match queue still substitutes generic team or captain lookups for the fixture.");
    }

    private static async Task CheckCachedReview(string root)
    {
        var cache = Path.Combine(root, "cached-review");
        var scope = BackgroundScope.For(new("南岸", "北城", "示例杯"), "2026-10-10", Array.Empty<MatchPlayer>(), null) with { Career = "first" };
        foreach (var subject in new[] {scope.Opponents(), scope.Subjects.Last(), scope.Team("Home")})
        {
            var folder = Path.Combine(cache, BaseVoiceCache.VoiceKey(subject.Key).ToUpperInvariant());
            Directory.CreateDirectory(folder);
            var text = subject.Question switch { "双方交锋往事" => "南岸五比二击败北城。", "赛事历史" => "示例杯决赛中南岸以五比二获胜。", _ => "与当前游戏不符的资料。" };
            File.WriteAllText(Path.Combine(folder, "2025-01-12.json"), JsonSerializer.Serialize(new BackgroundFact(subject,
                "2025-01-12", text, "官网", "https://example.org/" + subject.Kind, DateTime.UtcNow)));
        }
        var calls = 0;
        using var http = new HttpClient(new TestHttpHandler(async req =>
        {
            Interlocked.Increment(ref calls);
            using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            if (json.RootElement.TryGetProperty("tools", out _)) throw new InvalidDataException("Reviewing cached sources must not search again.");
            using var q = JsonDocument.Parse(json.RootElement.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
            var rows = q.RootElement.GetProperty("本场已有资料").EnumerateArray().ToArray();
            int Index(string text) => rows.Single(r => r.GetProperty("事实").GetString().StartsWith(text)).GetProperty("编号").GetInt32();
            var response = calls switch
            {
                1 => $"合并 | {Index("南岸")} | {Index("示例杯")}\n忽略 | {Index("与当前")}",
                2 => $"忽略 | {Index("与当前")}\n合并 | {Index("南岸")} | {Index("示例杯")}\n合并 | {Index("示例杯")} | {Index("与当前")}",
                _ => $"合并 | {Index("南岸")} | {Index("示例杯")}\n合并 | {Index("与当前")} | {Index("示例杯")}",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
                status = "completed", output = new[] { new { type = "message", role = "assistant", status = "completed",
                    content = new[] { new { type = "output_text", text = response } } } } })) };
        }));
        var settings = new BackgroundSearchSettings("model", "", "https://example.invalid/v1/responses", ModelChoice.Responses);
        using (var first = new MatchBackground(cache, new BackgroundSearchClient(http), _ => {}))
        {
            first.Prepare(scope, settings);
            await Until(() => calls == 1 && first.Ready(scope) is [{ Subject.Kind: "赛事" }],
                "Cached duplicate and conflicting records were never reviewed for the current fixture.");
        }
        using var restart = new MatchBackground(cache, new BackgroundSearchClient(http), _ => {});
        restart.Prepare(scope, settings);
        await Until(() => restart.Ready(scope) is [{ Subject.Kind: "赛事" }], "The cached representative was lost on restart.");
        var other = scope with { Career = "other" };
        restart.Prepare(other, null);
        await Until(() => restart.Ready(other).Length == 3, "Contextual review changed another career's public sources.");
        if (calls != 1) throw new InvalidDataException("An unchanged reviewed set incurred another request.");
        restart.Prepare(other, settings);
        await Until(() => calls == 2 && restart.Ready(other).Length == 0,
            "A conflict reported before chained merges left a duplicate in the writer inputs.");
        var third = scope with { Career = "third" };
        restart.Prepare(third, settings);
        await Until(() => calls == 3 && restart.Ready(third) is [{ EquivalentKeys.Length: 2 }], "Three sources were not merged.");
        var representative = restart.Ready(third).Single();
        var sourceFile = Path.Combine(cache, BaseVoiceCache.VoiceKey(representative.Subject.Key).ToUpperInvariant(), "2025-01-12.json");
        File.Delete(sourceFile);
        using var offline = new MatchBackground(cache, new BackgroundSearchClient(http), _ => {});
        offline.Prepare(third, null);
        await Until(() => offline.Ready(third) is [{ EquivalentKeys.Length: 2 }], "Missing representative released two duplicates or lost its spoken identity.");
        if (!offline.Ready(third)[0].EquivalentKeys.Contains(representative.EvidenceKey)) throw new InvalidDataException("Fallback lost the already spoken representative.");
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
        (int?, int?) usage = default;
        if (await new TextModelClient(http, (_, _, _) => new(Guid.NewGuid(), () => (i, o, _) => usage = (i, o), _ => { }))
            .WriteAsync(second.SelectedTextModel, "比赛情况") != "同址写词" ||
            usage != (7, 4)) throw new InvalidDataException("The selected Responses writer lost its text or usage.");
        research.Prepare(scope, second.BackgroundSearch);
        await Until(() => research.Ready(scope).Length == 2, "Search did not use the literal writing endpoint.");
        research.Prepare(scope, legacy.BackgroundSearch);
        if (calls.Count != 4 || calls.Count(x => x == second.SelectedTextModel.Endpoint) != 3 || research.Ready(scope).Length != 2)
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
        await Until(() => reloaded.Ready(scope).Length == 1, "Corrupt data hid a healthy cached fact.");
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
        var person = scope.KnownPeople.Single();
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
        if (!body.Contains(person.Born) || body.Contains("credential") || body.Contains("Generated Person"))
            throw new InvalidDataException("Private local matching data leaked into the web request.");
        var other = BackgroundScope.For(new("另一队", "另一对手", null), scope.Date, Array.Empty<MatchPlayer>(), null);
        research.Prepare(other, new("model", "credential", "https://example.invalid/v1/responses", ModelChoice.Responses));
        waiting.SetResult(Cited(person.Name, person.Born));
        await Until(() => logs.Any(x => x.Contains("已就绪")), "A verified late public source was not preserved.");
        await Until(() => research.Ready(other).Length == 1, "The next fixture did not receive its own pair history.");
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
            if (!requested.Task.IsCompleted || reload.Opening(scope, subject, "next-shot").Reality.Length != 0)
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
        await Until(() => research.Ready(scope).Length == 2, "Fixture prefetch did not finish.");
        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 1000, "EventShotHitsPost", team: "Home", playerText: "替补前锋") });
        var original = preparation.Observe(match, frame, 30, false, _ => true, _ => true, true, true, out _).Next;
        match.MarkPlaybackStarted(original, 30);
        preparation.RememberHighlightText(original, "这脚打在门柱上了！");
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
        await CheckReadOriginalPage();
        await CheckReadPagePartialResults();
        await CheckMessagesSearch();
        await CheckFlashSearch();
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
            if (query.RootElement.GetProperty("问题").GetString() == "双方交锋往事")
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
            if (firstQuery.RootElement.GetProperty("问题").GetString() != "双方交锋往事") throw new InvalidDataException("First lookup must be about the two opponents.");
            if (payload.RootElement.GetProperty("tools")[0].GetProperty("type").GetString() != "web_search" ||
                research.Ready(scope).Length != 0)
                throw new InvalidDataException("The original writer must keep working while the first real search request is pending.");
            await WriterGets(research.Ready(scope), false);
            if (calls != 1) throw new InvalidDataException("Only one search can be running.");
            waiting.SetResult(Cited(scope.Opponents().Name));
            await Until(() => research.Ready(scope).Length == 2, "Two dated, cited initial results never became available.");
            await WriterGets(research.Ready(scope), true);
            research.Prepare(scope, shared);
            if (logs.Count(x => x.Contains("背景搜索用量：网页查询 1 次")) != 2)
                throw new InvalidDataException("Search usage must be recorded separately for each successful dispatch.");
            if (calls != 2 || research.Ready(scope).Any(f => f.Url != "https://example.org/archive" || f.EventDate != "1998-10-10"))
                throw new InvalidDataException("Stable public sources should be kept without another dispatch.");
            using var offline = new MatchBackground(directory, new BackgroundSearchClient(http), _ => { });
            offline.Prepare(scope, null);
            await Until(() => offline.Ready(scope).Length == 2, "Disabled search must reuse the verified cache on restart.");
            if (calls != 2) throw new InvalidDataException("Disabled search sent a request.");
            var another = BackgroundScope.For(new("示例山城", "示例海港", "另一杯赛"), "2026-11-10", Array.Empty<MatchPlayer>(), null);
            offline.Prepare(another, null);
            await Until(() => offline.Ready(another).Length == 1, "A confirmed pair history must survive a different competition and swapped sides.");
            var earlier = another with { Date = "1998-10-09" };
            if (offline.Ready(earlier).Length != 0) throw new InvalidDataException("A future event leaked into an older career date.");
            await CheckCachedReview(directory);
            await CheckRosterSearch(directory);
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
