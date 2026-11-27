using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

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
        var payload = JsonSerializer.Serialize(new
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
            throw new HttpRequestException($"写词服务返回错误 {(int)response.StatusCode}。", null, response.StatusCode);
        using var body = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var result = await JsonDocument.ParseAsync(body, cancellationToken: cancellation).ConfigureAwait(false);
        if (reportUsage != null && result.RootElement.ValueKind == JsonValueKind.Object &&
            result.RootElement.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty("prompt_tokens", out var input) && input.ValueKind == JsonValueKind.Number &&
            usage.TryGetProperty("completion_tokens", out var output) && output.ValueKind == JsonValueKind.Number &&
            input.TryGetInt32(out var promptTokens) && output.TryGetInt32(out var completionTokens))
            reportUsage(promptTokens, completionTokens);
        if (result.RootElement.ValueKind == JsonValueKind.Object &&
            result.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object &&
            choices[0].TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
            message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String &&
            content.GetString()?.Trim() is { Length: > 0 } line)
            return line;
        throw new InvalidDataException("写词服务没有返回可用台词。");
    }
}
