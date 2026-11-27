using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class VoiceTranscriptClient
{
    private static readonly Regex Digits = new("[0-9]+", RegexOptions.CultureInvariant);
    private const string ChineseDigits = "零一二三四五六七八九";
    private readonly HttpClient http;

    internal VoiceTranscriptClient(HttpClient http) => this.http = http;

    internal static bool IsLocalEndpoint(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1" && uri.UserInfo.Length == 0 &&
        uri.AbsolutePath == "/transcribe" && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    internal async Task CheckReadyAsync(string endpoint, CancellationToken cancellation)
    {
        if (!IsLocalEndpoint(endpoint))
            throw Unavailable();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(endpoint), "/health"));
        var reply = await ReadReplyAsync(request, cancellation).ConfigureAwait(false);
        if (!reply.TryGetProperty("ready", out var ready) || ready.ValueKind != JsonValueKind.True)
            throw Unavailable();
    }

    internal async Task VerifyAsync(string endpoint, byte[] wave, BaseVoiceLine line, CancellationToken cancellation)
    {
        if (!IsLocalEndpoint(endpoint))
            throw Unavailable();
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Content = new ByteArrayContent(wave);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        var result = await ReadReplyAsync(request, cancellation).ConfigureAwait(false);
        if (!result.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            throw Unavailable();
        var expected = Normalize(line.Text);
        if (expected.Length == 0 || !string.Equals(expected, Normalize(text.GetString()), StringComparison.Ordinal))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio, "录音朗读内容与原文不一致或无法确认");
    }

    private async Task<JsonElement> ReadReplyAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw Unavailable();
            var body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            using var result = JsonDocument.Parse(body);
            if (result.RootElement.ValueKind != JsonValueKind.Object)
                throw Unavailable();
            return result.RootElement.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException ||
            error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw Unavailable();
        }
    }

    private static VoiceServiceException Unavailable() =>
        new(VoiceServiceFailure.TranscriptUnavailable, "本机录音核对服务未就绪");

    private static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var normalized = Digits.Replace(text.Normalize(NormalizationForm.FormKC), match =>
        {
            var value = match.Value;
            if (value.Length == 2 && value[0] != '0' && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                return (number >= 20 ? ChineseDigits[number / 10].ToString() : "") + "十" +
                    (number % 10 != 0 ? ChineseDigits[number % 10].ToString() : "");
            var characters = new StringBuilder(value.Length);
            foreach (var digit in value)
                characters.Append(ChineseDigits[digit - '0']);
            return characters.ToString();
        });
        var letters = new StringBuilder(normalized.Length);
        foreach (var character in normalized.EnumerateRunes())
            if (Rune.IsLetterOrDigit(character) || character.Value == '〇')
                letters.Append(character.Value == '〇' ? "零" : Rune.ToUpperInvariant(character).ToString());
        return letters.ToString();
    }
}
