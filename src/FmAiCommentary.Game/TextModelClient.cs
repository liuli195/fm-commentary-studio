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
    private readonly HttpClient http;
    private readonly Func<bool, string, Guid?, RecordTextDispatch> beginUsage;

    internal TextModelClient(HttpClient http, Func<bool, string, Guid?, RecordTextDispatch> beginUsage = null)
    {
        this.http = http;
        this.beginUsage = beginUsage;
    }

    internal async Task<string> WriteAsync(ModelChoice choice, string prompt,
        CancellationToken cancellation = default, bool connectionTest = false, bool backgroundWork = false, Guid? matchId = null)
    {
        if (choice == null || string.IsNullOrWhiteSpace(choice.Model) ||
            !Uri.TryCreate(choice.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("https" or "http"))
            throw new InvalidDataException("请在配置中填好写词地址和模型名。");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        var anthropic = choice.ApiType == ModelChoice.AnthropicMessages;
        if (choice.ApiKey.Any(char.IsControl))
            throw new InvalidDataException("请检查密钥，去掉换行或控制字符。");
        if (anthropic)
        {
            if (string.IsNullOrWhiteSpace(choice.ApiKey)) throw new InvalidDataException("请填写解说模型的访问密钥。");
            request.Headers.Add("x-api-key", choice.ApiKey);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else if (!string.IsNullOrWhiteSpace(choice.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", choice.ApiKey);
        const int testOutputLimit = 256;
        var payload = new Dictionary<string, object> { ["model"] = choice.Model };
        switch (choice.ApiType)
        {
            case ModelChoice.Responses:
                payload["input"] = ResponsesProtocol.Input(prompt);
                payload["store"] = false;
                if (connectionTest) payload["max_output_tokens"] = testOutputLimit;
                break;
            case ModelChoice.ChatCompletions:
            case ModelChoice.AnthropicMessages:
                payload["messages"] = new[] { new { role = "user", content = prompt } };
                if (anthropic) payload["max_tokens"] = connectionTest ? testOutputLimit : 4096;
                else if (connectionTest && endpoint.Host == "api.openai.com") payload["max_completion_tokens"] = testOutputLimit;
                else if (connectionTest && endpoint.Host == "api.deepseek.com") payload["max_tokens"] = testOutputLimit;
                break;
            default:
                throw new InvalidDataException("请在模型配置中选择支持的接口类型。");
        }
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        cancellation.ThrowIfCancellationRequested();
        var dispatch = beginUsage?.Invoke(connectionTest || backgroundWork, choice.Model, connectionTest ? null : matchId);
        var pending = http.SendAsync(request, cancellation);
        var finishUsage = dispatch?.Invoke();
        (int? Input, int? Output) usage = default;
        try
        {
            using var response = await pending.ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                usage = await ReadRejectedUsage(response, choice.ApiType, cancellation).ConfigureAwait(false);
                throw new TextModelRejection(choice, response.StatusCode);
            }
            if (choice.ApiType == ModelChoice.Responses)
            {
                var (root, output) = ResponsesProtocol.ReadOutput(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false),
                    response.Content.Headers.ContentType?.MediaType);
                usage = ReadUsage(root, choice.ApiType);
                var status = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("status", out var state) ? state.GetString() : null;
                var allowPartial = connectionTest && status == "incomplete" &&
                    root.TryGetProperty("incomplete_details", out var details) && details.ValueKind == JsonValueKind.Object &&
                    details.TryGetProperty("reason", out var reason) && reason.ValueKind == JsonValueKind.String &&
                    reason.GetString() == "max_output_tokens";
                if (output == null || status != "completed" && !allowPartial)
                    throw new InvalidDataException("写词服务未返回完成的台词。");
                var text = string.Concat(output.Where(item => item.TryGetProperty("type", out var type) && type.GetString() == "message" &&
                    item.TryGetProperty("role", out var role) && role.GetString() == "assistant" &&
                    item.TryGetProperty("status", out var itemStatus) &&
                    (itemStatus.GetString() == "completed" || allowPartial && itemStatus.GetString() == "incomplete"))
                    .SelectMany(item => item.GetProperty("content").EnumerateArray())
                    .Where(part => part.GetProperty("type").GetString() == "output_text")
                    .Select(part => part.GetProperty("text").GetString())).Trim();
                if (text.Length == 0 || connectionTest && !text.EnumerateRunes().Any(Rune.IsLetterOrDigit))
                    throw new InvalidDataException("写词服务没有返回可用台词。");
                return text;
            }
            using var body = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            using var result = await JsonDocument.ParseAsync(body, cancellationToken: cancellation).ConfigureAwait(false);
            if (anthropic)
            {
                var root = result.RootElement;
                usage = ReadUsage(root, choice.ApiType);
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var kind) && kind.GetString() == "message" &&
                    root.TryGetProperty("role", out var role) && role.GetString() == "assistant" &&
                    root.TryGetProperty("content", out var parts) && parts.ValueKind == JsonValueKind.Array)
                {
                    var text = string.Concat(parts.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.Object &&
                        part.TryGetProperty("type", out var type) && type.GetString() == "text")
                        .Select(part => part.GetProperty("text").GetString())).Trim();
                    if (text.Length > 0) return text;
                }
                throw new InvalidDataException("写词服务没有返回可用台词。");
            }
            usage = ReadUsage(result.RootElement, choice.ApiType);
            if (result.RootElement.ValueKind == JsonValueKind.Object &&
                result.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object &&
                choices[0].TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
                message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
                content.GetString()?.Trim() is { Length: > 0 } line)
                return line;
            throw new InvalidDataException("写词服务没有返回可用台词。");
        }
        finally
        {
            finishUsage?.Invoke(usage.Input, usage.Output);
        }
    }

    internal static async Task<(int? Input, int? Output)> ReadRejectedUsage(HttpResponseMessage response, string format,
        CancellationToken cancellation)
    {
        try
        {
            var (root, _) = ResponsesProtocol.ReadOutput(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false),
                response.Content.Headers.ContentType?.MediaType);
            return ReadUsage(root, format);
        }
        catch (JsonException) { return default; }
    }

    internal static (int? Input, int? Output) ReadUsage(JsonElement root, string format)
    {
        var chat = format == ModelChoice.ChatCompletions || format == ModelChoice.Responses && root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array;
        return chat ? ReadUsage(root, "prompt_tokens", "completion_tokens") :
            ReadUsage(root, "input_tokens", "output_tokens", format == ModelChoice.AnthropicMessages);
    }

    private static (int? Input, int? Output) ReadUsage(JsonElement root, string inputField, string outputField, bool includeCache = false)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usage", out var usage) ||
            usage.ValueKind != JsonValueKind.Object) return default;
        int? Count(string field) => usage.TryGetProperty(field, out var item) && item.ValueKind == JsonValueKind.Number &&
            item.TryGetInt32(out var number) && number >= 0 ? number : null;
        var input = Count(inputField);
        if (includeCache && input.HasValue)
            foreach (var field in new[] { "cache_creation_input_tokens", "cache_read_input_tokens" })
                if (usage.TryGetProperty(field, out var item) && item.ValueKind != JsonValueKind.Null)
                {
                    var count = Count(field);
                    input = count <= int.MaxValue - input ? input + count : null;
                }
        return (input, Count(outputField));
    }
}
