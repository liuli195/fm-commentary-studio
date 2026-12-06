using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TextModelRejection : HttpRequestException
{
    internal TextModelRejection(ModelChoice choice, HttpStatusCode status)
        : base(Describe(choice, status), null, status) { }

    private static string Describe(ModelChoice choice, HttpStatusCode status)
    {
        var model = choice.Model;
        if (model.Length > 128 || model.Any(c => !(char.IsLetterOrDigit(c) || "-_.:/".Contains(c))) ||
            choice.ApiKey.Length > 0 && model.Contains(choice.ApiKey, StringComparison.Ordinal))
            model = "（名称已隐藏）";
        var reason = (int)status switch
        {
            401 or 403 => "请检查服务访问权限。",
            402 => "请检查写词服务额度。",
            400 or 404 or 422 => "请检查模型名和请求设置。",
            _ => "服务暂未接受请求。",
        };
        return $"写词模型 {model} 返回状态码 {(int)status}。{reason}";
    }
}

internal sealed class TextModelClient
{
    internal readonly record struct TextUsage(int? Input, int? Output, int? CacheRead, int? CacheWrite)
    {
        internal TextUsage FillMissing(TextUsage other)
        {
            var sameInput = !Input.HasValue || !other.Input.HasValue || Input == other.Input;
            var input = Input ?? other.Input;
            return new(input, Output ?? other.Output,
                CacheUsage.ValidRead(input, CacheRead) ?? (sameInput ? CacheUsage.ValidRead(input, other.CacheRead) : null),
                CacheWrite ?? (sameInput ? other.CacheWrite : null));
        }
    }

    private readonly HttpClient http;
    private readonly Func<bool, string, Guid?, RecordTextDispatch> beginUsage;
    private readonly Action<string> report;

    internal TextModelClient(HttpClient http, Func<bool, string, Guid?, RecordTextDispatch> beginUsage = null, Action<string> report = null)
    {
        this.http = http;
        this.beginUsage = beginUsage;
        this.report = report;
    }

    internal static bool UsesDeepSeekFlashCache(string model, string address, string format)
    {
        if (model != "deepseek-flash" || !Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != "https" || endpoint.IdnHost != "api.deepseek.com" || !endpoint.IsDefaultPort ||
            endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
            return false;
        return format switch
        {
            ModelChoice.ChatCompletions => endpoint.AbsolutePath is "/chat/completions" or "/v1/chat/completions",
            ModelChoice.Responses => endpoint.AbsolutePath == "/responses",
            ModelChoice.AnthropicMessages => endpoint.AbsolutePath == "/anthropic/v1/messages",
            _ => false
        };
    }

    internal async Task<string> WriteAsync(ModelChoice choice, string prompt,
        CancellationToken cancellation = default, bool connectionTest = false, bool backgroundWork = false,
        Guid? matchId = null, Func<string> explainCancellation = null, Func<bool> finishSentRequest = null,
        IReadOnlyList<string> promptParts = null)
    {
        if (choice == null || string.IsNullOrWhiteSpace(choice.Model) ||
            !Uri.TryCreate(choice.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("https" or "http"))
            throw new InvalidDataException("请在配置中填好写词地址和模型名。");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        var anthropic = choice.ApiType == ModelChoice.AnthropicMessages;
        Authorize(request, choice.ApiType, choice.ApiKey);
        const int testOutputLimit = 256;
        var messages = promptParts ?? new[] { prompt };
        var payload = new Dictionary<string, object> { ["model"] = choice.Model };
        switch (choice.ApiType)
        {
            case ModelChoice.Responses:
                payload["input"] = ResponsesProtocol.Input(messages);
                payload["stream"] = true;
                if (connectionTest) payload["max_output_tokens"] = testOutputLimit;
                break;
            case ModelChoice.ChatCompletions:
            case ModelChoice.AnthropicMessages:
                payload["messages"] = messages.Select(content => new { role = "user", content }).ToArray();
                if (anthropic) payload["max_tokens"] = connectionTest ? testOutputLimit : 4096;
                else if (connectionTest && endpoint.Host == "api.openai.com") payload["max_completion_tokens"] = testOutputLimit;
                else if (connectionTest && endpoint.Host == "api.deepseek.com") payload["max_tokens"] = testOutputLimit;
                break;
            default:
                throw new InvalidDataException("请在模型配置中选择支持的接口类型。");
        }
        SetReasoning(choice.Model, choice.ApiType, choice.ReasoningEffort, (name, value) => payload[name] = value, report);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return await SendWithUsageAsync(http, request, choice.ApiType,
            beginUsage?.Invoke(connectionTest || backgroundWork, choice.Model, connectionTest ? null : matchId), cancellation,
            (response, _) => new TextModelRejection(choice, response.StatusCode),
            (root, output) => ReadLine(choice.ApiType, root, output, connectionTest), explainCancellation, finishSentRequest,
            formatTiming: choice.ApiType == ModelChoice.Responses ? report : null).ConfigureAwait(false);
    }

    internal static void SetReasoning(string model, string format, string configuredEffort,
        Action<string, object> set, Action<string> report = null)
    {
        var name = model.Split('/')[^1].ToLowerInvariant();
        var deepSeek = name is "deepseek-flash" or "deepseek-v4-pro";
        var openAi = !name.Contains("-chat", StringComparison.Ordinal) &&
            !(name.StartsWith("gpt-5", StringComparison.Ordinal) && name.Contains("-pro", StringComparison.Ordinal)) &&
            (name.StartsWith("gpt-5", StringComparison.Ordinal) || name.StartsWith("gpt-6", StringComparison.Ordinal) ||
             name == "o3" || name.StartsWith("o3-mini", StringComparison.Ordinal) || name.StartsWith("o4-mini", StringComparison.Ordinal));
        var claude = name.StartsWith("claude-opus-4-5", StringComparison.Ordinal) ||
            name.StartsWith("claude-opus-4-6", StringComparison.Ordinal) ||
            name.StartsWith("claude-sonnet-4-6", StringComparison.Ordinal) ||
            name.StartsWith("claude-opus-4-7", StringComparison.Ordinal) ||
            name.StartsWith("claude-opus-4-8", StringComparison.Ordinal) ||
            name.StartsWith("claude-opus-5", StringComparison.Ordinal) ||
            name.StartsWith("claude-sonnet-5", StringComparison.Ordinal) ||
            name.StartsWith("claude-haiku-5", StringComparison.Ordinal) ||
            name.StartsWith("claude-fable-5", StringComparison.Ordinal) ||
            name.StartsWith("claude-mythos-5", StringComparison.Ordinal);
        var effort = configuredEffort.ToLowerInvariant();
        if (format == ModelChoice.Responses && (deepSeek || openAi))
            set("reasoning", new { effort });
        else if (format == ModelChoice.ChatCompletions && (deepSeek || openAi))
            set("reasoning_effort", effort);
        else if (format == ModelChoice.AnthropicMessages && (deepSeek || claude))
        {
            set("output_config", new { effort });
            if (claude && !name.StartsWith("claude-opus-4-5", StringComparison.Ordinal))
                set("thinking", new { type = "adaptive" });
        }
        else
            report?.Invoke($"模型 {model} 在当前接口未确认支持思考强度，沿用兼容请求。");
    }

    internal static void Authorize(HttpRequestMessage request, string format, string key)
    {
        if (key?.Any(char.IsControl) == true)
            throw new InvalidDataException("请检查密钥，去掉换行或控制字符。");
        if (format == ModelChoice.AnthropicMessages)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidDataException("请填写解说模型的访问密钥。");
            request.Headers.Add("x-api-key", key);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else if (!string.IsNullOrWhiteSpace(key))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    internal static string ReadLine(string format, JsonElement root, JsonElement[] output, bool connectionTest)
    {
        if (format == ModelChoice.Responses)
        {
            var status = ResponsesProtocol.StringAt(root, "status");
            var allowPartial = connectionTest && status == "incomplete" &&
                root.TryGetProperty("incomplete_details", out var details) &&
                ResponsesProtocol.StringAt(details, "reason") == "max_output_tokens";
            if (output == null || status != "completed" && !allowPartial)
                throw new InvalidDataException("写词服务未返回完成的台词。");
            var text = string.Concat(output.Where(item => ResponsesProtocol.StringAt(item, "type") == "message" &&
                ResponsesProtocol.StringAt(item, "role") == "assistant" &&
                (ResponsesProtocol.StringAt(item, "status") is "completed" ||
                 allowPartial && ResponsesProtocol.StringAt(item, "status") == "incomplete"))
                .SelectMany(item => ResponsesProtocol.ReadArray(item, "content"))
                .Where(part => ResponsesProtocol.StringAt(part, "type") == "output_text")
                .Select(part => ResponsesProtocol.StringAt(part, "text"))).Trim();
            if (text.Length == 0 || connectionTest && !text.EnumerateRunes().Any(Rune.IsLetterOrDigit))
                throw new InvalidDataException("写词服务没有返回可用台词。");
            return text;
        }
        if (format == ModelChoice.AnthropicMessages)
        {
            if (ResponsesProtocol.StringAt(root, "type") == "message" && ResponsesProtocol.StringAt(root, "role") == "assistant")
            {
                var text = string.Concat(ResponsesProtocol.ReadArray(root, "content")
                    .Where(part => ResponsesProtocol.StringAt(part, "type") == "text")
                    .Select(part => ResponsesProtocol.StringAt(part, "text"))).Trim();
                if (text.Length > 0) return text;
            }
        }
        else if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object &&
            choices[0].TryGetProperty("message", out var message) &&
            ResponsesProtocol.StringAt(message, "content")?.Trim() is { Length: > 0 } line)
            return line;
        throw new InvalidDataException("写词服务没有返回可用台词。");
    }

    internal static async Task<T> SendWithUsageAsync<T>(HttpClient http, HttpRequestMessage request, string format,
        RecordTextDispatch tracking, CancellationToken cancellation, Func<HttpResponseMessage, JsonElement, Exception> reject,
        Func<JsonElement, JsonElement[], T> read, Func<string> explainCancellation, Func<bool> finishSentRequest = null,
        Action<string> formatTiming = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (tracking != null)
            request.Headers.TryAddWithoutValidation("X-Client-Request-Id", tracking.Id.ToString());
        using var stopRead = new CancellationTokenSource();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopRead.Token);
        limit.CancelAfter(http.Timeout);
        using var stop = cancellation.Register(() =>
        {
            if (finishSentRequest?.Invoke() == true) stopRead.CancelAfter(TimeSpan.FromSeconds(2));
            else stopRead.Cancel();
        });
        var token = limit.Token;
        cancellation.ThrowIfCancellationRequested();
        var timing = formatTiming == null ? null : System.Diagnostics.Stopwatch.StartNew();
        var pending = http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        var finish = tracking?.Sent();
        TextReceipt receipt = null;
        TextUsage usage = default;
        HttpStatusCode? rejected = null;
        string reason = null;
        try
        {
            using var response = await pending.ConfigureAwait(false);
            var headersAt = timing?.ElapsedMilliseconds;
            long? firstEventAt = null;
            long? firstTextAt = null;
            var credential = request.Headers.Authorization?.Parameter ??
                (request.Headers.TryGetValues("x-api-key", out var keys) ? keys.FirstOrDefault() : null);
            var requestId = SafeIdentifier(response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null, credential) ??
                SafeIdentifier(response.Headers.TryGetValues("request-id", out ids) ? ids.FirstOrDefault() : null, credential);
            receipt = new((int)response.StatusCode, requestId);
            tracking?.Receipt(receipt);
            if (!response.IsSuccessStatusCode) rejected = response.StatusCode;
            (JsonElement Root, JsonElement[] Items) reply = default;
            try
            {
                using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                reply = await ResponsesProtocol.ReadOutputAsync(stream, response.Content.Headers.ContentType?.MediaType, token,
                    http.MaxResponseContentBufferSize,
                    (root, final) =>
                    {
                        var responseId = SafeIdentifier(ResponsesProtocol.StringAt(root, "id"), credential) ?? receipt.ResponseId;
                        var stored = root.TryGetProperty("store", out var state) &&
                            state.ValueKind is JsonValueKind.True or JsonValueKind.False ? state.GetBoolean() : receipt.Stored;
                        var next = receipt with { ResponseId = responseId, Stored = stored };
                        if (next != receipt) tracking?.Receipt(next);
                        receipt = next;
                        if (final)
                            usage = ReadUsage(root, format).FillMissing(usage);
                    }, timing == null ? null : () => firstEventAt = timing.ElapsedMilliseconds,
                    timing == null ? null : () => firstTextAt = timing.ElapsedMilliseconds).ConfigureAwait(false);
                if (timing != null)
                {
                    var reasoning = reply.Root.ValueKind == JsonValueKind.Object &&
                        reply.Root.TryGetProperty("usage", out var recordedUsage) &&
                        recordedUsage.ValueKind == JsonValueKind.Object &&
                        recordedUsage.TryGetProperty("output_tokens_details", out var outputDetails)
                        ? UsageCount(outputDetails, "reasoning_tokens") : null;
                    string Elapsed(long? value) => value.HasValue ? $"{value} 毫秒" : "未单独记录";
                    formatTiming($"写词响应时序：请求 {tracking?.Id}，响应头 {Elapsed(headersAt)}，首条消息 {Elapsed(firstEventAt)}，首段正文 {Elapsed(firstTextAt)}，完成 {Elapsed(timing.ElapsedMilliseconds)}，思考词元 {reasoning?.ToString() ?? "未知"}。");
                }
            }
            catch (Exception error) when (rejected.HasValue &&
                (error is JsonException or HttpRequestException or IOException ||
                 error is OperationCanceledException && !cancellation.IsCancellationRequested)) { }
            if (rejected.HasValue) throw reject(response, reply.Root);
            return read(reply.Root, reply.Items);
        }
        catch (Exception error)
        {
            reason = error is BackgroundSearchUnavailable && rejected == null ? "服务不支持背景搜索" :
                error is OperationCanceledException && limit.IsCancellationRequested && !cancellation.IsCancellationRequested ?
                "等待超时" : UsageFailure(error, cancellation, rejected, explainCancellation);
            throw;
        }
        finally
        {
            if (finish != null)
            {
                if ((!usage.Input.HasValue || !usage.Output.HasValue) && format == ModelChoice.Responses &&
                    receipt is { ResponseId: not null, Stored: not false } && !rejected.HasValue)
                {
                    if (usage != default)
                        tracking.Receipt(receipt with { Input = usage.Input, Output = usage.Output,
                            CacheRead = usage.CacheRead, CacheWrite = usage.CacheWrite });
                    _ = FinishStoredUsageAsync(http, request.RequestUri, request.Headers.Authorization, receipt.ResponseId,
                        usage, reason, finish);
                }
                else
                    finish(usage.Input, usage.Output, reason, usage.CacheRead, usage.CacheWrite);
            }
        }
    }

    private static async Task FinishStoredUsageAsync(HttpClient http, Uri endpoint, AuthenticationHeaderValue authorization,
        string responseId, TextUsage usage, string reason, RecordTextCompletion finish)
    {
        try
        {
            var recovered = await ReadStoredUsageAsync(http, endpoint, authorization, responseId).ConfigureAwait(false);
            usage = usage.FillMissing(recovered);
        }
        finally
        {
            if (!usage.Input.HasValue || !usage.Output.HasValue)
                reason = reason == null ? "服务用量待核对" : $"{reason}，服务用量待核对";
            finish(usage.Input, usage.Output, reason, usage.CacheRead, usage.CacheWrite);
        }
    }

    private static async Task<TextUsage> ReadStoredUsageAsync(HttpClient http,
        Uri endpoint, AuthenticationHeaderValue authorization, string responseId)
    {
        var path = endpoint.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/responses", StringComparison.Ordinal) || responseId is "." or "..") return default;
        var uri = new UriBuilder(endpoint) { Path = path + "/" + Uri.EscapeDataString(responseId) };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            while (true)
            {
                using var lookup = new HttpRequestMessage(HttpMethod.Get, uri.Uri);
                lookup.Headers.Authorization = authorization;
                using var response = await http.SendAsync(lookup, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return default;
                using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(body, cancellationToken: timeout.Token).ConfigureAwait(false);
                var result = document.RootElement;
                if (ResponsesProtocol.StringAt(result, "id") != responseId) return default;
                var status = ResponsesProtocol.StringAt(result, "status");
                if (status is "completed" or "failed" or "incomplete" or "cancelled")
                    return ReadUsage(result, ModelChoice.Responses);
                if (status is not ("queued" or "in_progress")) return default;
                await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException or ObjectDisposedException) { }
        return default;
    }

    private static string SafeIdentifier(string value, string credential) =>
        value is { Length: > 0 and <= 96 } && value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
            or >= '0' and <= '9' or '_' or '-' or '.' or ':') && value != credential &&
            (credential is not { Length: >= 8 } || !value.Contains(credential, StringComparison.Ordinal)) ? value : null;

    internal static string UsageFailure(Exception error, CancellationToken cancellation, HttpStatusCode? rejected,
        Func<string> explainCancellation = null) =>
        rejected.HasValue ? $"服务拒绝（状态码 {(int)rejected.Value}）" : error switch
        {
            OperationCanceledException when cancellation.IsCancellationRequested => explainCancellation?.Invoke() ?? "请求取消",
            OperationCanceledException { InnerException: TimeoutException } or TimeoutException => "等待超时",
            OperationCanceledException => "请求中断",
            InvalidDataException or JsonException => "服务回复无法读取",
            HttpRequestException or IOException => "网络或连接失败",
            _ => "请求处理失败"
        };

    internal static TextUsage ReadUsage(JsonElement root, string format)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object) return default;
        var chat = format == ModelChoice.ChatCompletions || format == ModelChoice.Responses &&
            root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array;
        var input = UsageCount(usage, chat ? "prompt_tokens" : "input_tokens");
        var output = UsageCount(usage, chat ? "completion_tokens" : "output_tokens");
        if (format == ModelChoice.AnthropicMessages)
        {
            var cacheRead = UsageCount(usage, "cache_read_input_tokens");
            var cacheWrite = UsageCount(usage, "cache_creation_input_tokens");
            input = AddCacheInput(AddCacheInput(input, usage, "cache_read_input_tokens", cacheRead),
                usage, "cache_creation_input_tokens", cacheWrite);
            return new(input, output, cacheRead, cacheWrite);
        }
        // Pi's provider mapping covers the alternate cache fields used by compatible services.
        usage.TryGetProperty(chat ? "prompt_tokens_details" : "input_tokens_details", out var details);
        var read = UsageCount(details, "cached_tokens");
        if (chat)
            read ??= UsageCount(usage, "prompt_cache_hit_tokens") ?? UsageCount(usage, "cached_tokens");
        return new(input, output, read, UsageCount(details, "cache_write_tokens"));
    }

    private static int? UsageCount(JsonElement usage, string field) =>
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(field, out var item) &&
        item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number) && number >= 0 ? number : null;

    private static int? AddCacheInput(int? input, JsonElement usage, string field, int? count)
    {
        if (!usage.TryGetProperty(field, out var item) || item.ValueKind == JsonValueKind.Null) return input;
        return count <= int.MaxValue - input ? input + count : null;
    }
}
