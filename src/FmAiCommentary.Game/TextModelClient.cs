using System;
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
    private readonly Action<int, int> reportUsage;

    internal TextModelClient(HttpClient http, Action<int, int> reportUsage = null)
    {
        this.http = http;
        this.reportUsage = reportUsage;
    }

    internal async Task<string> WriteAsync(ModelChoice choice, string prompt,
        CancellationToken cancellation = default)
    {
        if (choice == null || string.IsNullOrWhiteSpace(choice.Model) ||
            !Uri.TryCreate(choice.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("https" or "http"))
            throw new InvalidDataException("请在配置中填好写词地址和模型名。");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (!string.IsNullOrWhiteSpace(choice.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", choice.ApiKey);
        if (choice.ApiType is not (ModelChoice.Responses or ModelChoice.ChatCompletions))
            throw new InvalidDataException("请在模型配置中选择支持的接口类型。");
        var responses = choice.ApiType == ModelChoice.Responses;
        var payload = responses
            ? JsonSerializer.Serialize(new { model = choice.Model, input = ResponsesProtocol.Input(prompt), store = false })
            : JsonSerializer.Serialize(new
        {
            model = choice.Model,
            messages = new[]
            {
                new { role = "user", content = prompt },
            },
        });
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new TextModelRejection(choice, response.StatusCode);
        if (responses)
        {
            var (root, output) = ResponsesProtocol.ReadOutput(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false),
                response.Content.Headers.ContentType?.MediaType);
            if (output == null || !root.TryGetProperty("status", out var status) || status.GetString() != "completed")
                throw new InvalidDataException("写词服务未返回完成的台词。");
            ReportUsage(root, "input_tokens", "output_tokens");
            var text = string.Concat(output.Where(item => item.TryGetProperty("type", out var type) && type.GetString() == "message" &&
                item.TryGetProperty("role", out var role) && role.GetString() == "assistant" &&
                item.TryGetProperty("status", out var state) && state.GetString() == "completed")
                .SelectMany(item => item.GetProperty("content").EnumerateArray())
                .Where(part => part.GetProperty("type").GetString() == "output_text")
                .Select(part => part.GetProperty("text").GetString())).Trim();
            return text.Length > 0 ? text : throw new InvalidDataException("写词服务没有返回可用台词。");
        }
        using var body = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var result = await JsonDocument.ParseAsync(body, cancellationToken: cancellation).ConfigureAwait(false);
        ReportUsage(result.RootElement, "prompt_tokens", "completion_tokens");
        if (result.RootElement.ValueKind == JsonValueKind.Object &&
            result.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object &&
            choices[0].TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
            message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
            content.GetString()?.Trim() is { Length: > 0 } line)
            return line;
        throw new InvalidDataException("写词服务没有返回可用台词。");
    }

    private void ReportUsage(JsonElement root, string inputField, string outputField)
    {
        if (reportUsage != null && root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty(inputField, out var input) && input.ValueKind == JsonValueKind.Number &&
            usage.TryGetProperty(outputField, out var output) && output.ValueKind == JsonValueKind.Number &&
            input.TryGetInt32(out var promptTokens) && output.TryGetInt32(out var completionTokens))
            reportUsage(promptTokens, completionTokens);
    }
}
