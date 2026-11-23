using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class DoubaoSpeechClient
{
    internal const string Provider = "doubao-voice";
    internal const string Model = "doubao-seed-tts-3.0";
    private const string Endpoint = "https://voice.cn-beijing.volces.com/api/v3/text-to-speech/";
    private const int SampleRate = 24000;
    private static readonly JsonSerializerOptions RequestFormat = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly HttpClient http;

    internal DoubaoSpeechClient(HttpClient http) => this.http = http;

    internal async Task<byte[]> SynthesizeAsync(ModelChoice profile, string text, CancellationToken cancellation,
        string direction = "", VoiceDelivery delivery = default)
    {
        if (profile.Provider != Provider || profile.Model != Model || !delivery.IsValid ||
            !Regex.IsMatch(profile.Voice, @"\A[A-Za-z0-9_-]+\z") || string.IsNullOrWhiteSpace(text))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidRequest);
        if (string.IsNullOrWhiteSpace(profile.ApiKey))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidCredentials);

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint + profile.Voice + "/streaming");
        try
        {
            request.Headers.Add("X-Api-Key", profile.ApiKey);
        }
        catch (FormatException)
        {
            throw new VoiceServiceException(VoiceServiceFailure.InvalidCredentials);
        }
        request.Headers.Add("X-Request-Id", Guid.NewGuid().ToString());
        var instruction = profile.Style;
        if (!string.IsNullOrWhiteSpace(direction))
            instruction = BaseVoiceLine.FootballRole + (instruction.Length == 0 ? "" : " " + instruction) + " " + direction;
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            text,
            model_id = Model,
            language_code = "zh",
            output_format = new { format = "pcm", sample_rate = SampleRate },
            voice_settings = new
            {
                speed = delivery.Speed,
                volume = delivery.Volume,
                pitch = delivery.Pitch,
                instructions = instruction.Length == 0 ? Array.Empty<string>() : new[] { instruction },
            },
            enable_subtitle = false,
        }, RequestFormat), Encoding.UTF8, "application/json");

        try
        {
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new VoiceServiceException(await ReadHttpFailureAsync(response, cancellation).ConfigureAwait(false));
            using var content = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            return await ReadAudioAsync(content, cancellation).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException ||
            error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
        }
        catch (Exception error) when (error is JsonException or FormatException)
        {
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
        }
    }

    private static async Task<byte[]> ReadAudioAsync(Stream content, CancellationToken cancellation)
    {
        using var reader = new StreamReader(content);
        using var samples = new MemoryStream();
        while (await reader.ReadLineAsync().WaitAsync(cancellation).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            using var document = JsonDocument.Parse(line);
            var segment = document.RootElement;
            var kind = ReadString(segment, "event");
            switch (kind)
            {
                case "final":
                    if (!segment.TryGetProperty("is_final", out var finished) || finished.ValueKind != JsonValueKind.True)
                        throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                    var reason = ReadString(segment, "reason");
                    if (reason == "TTS_STREAM_FINAL_REASON_FLUSHED")
                        break;
                    if (reason != "TTS_STREAM_FINAL_REASON_CLOSED" ||
                        samples.Length == 0 || samples.Length % sizeof(short) != 0)
                        throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                    return WavePcm.WrapMono16(samples, SampleRate);
                case "error":
                    throw new VoiceServiceException(ReadServiceFailure(segment) ?? VoiceServiceFailure.InvalidRequest);
                case "audio":
                    if (!segment.TryGetProperty("audio", out var data) || data.ValueKind != JsonValueKind.String)
                        throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                    samples.Write(data.GetBytesFromBase64());
                    break;
                case "":
                    throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
            }
        }
        throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
    }

    private static async Task<VoiceServiceFailure> ReadHttpFailureAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        var fallback = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => VoiceServiceFailure.InvalidCredentials,
            HttpStatusCode.PaymentRequired => VoiceServiceFailure.NoBalance,
            HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout => VoiceServiceFailure.TryAgain,
            _ when (int)response.StatusCode >= 500 => VoiceServiceFailure.TryAgain,
            _ => VoiceServiceFailure.InvalidRequest,
        };

        using var content = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        try
        {
            using var body = await JsonDocument.ParseAsync(content, cancellationToken: cancellation).ConfigureAwait(false);
            return ReadServiceFailure(body.RootElement) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static VoiceServiceFailure? ReadServiceFailure(JsonElement payload)
    {
        var detail = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("error", out var error) ? error : payload;
        return ReadString(detail, "code") switch
        {
            "invalid_api_key" or "missing_api_key" or "invalid_authorization_header" or "unauthorized" => VoiceServiceFailure.InvalidCredentials,
            "insufficient_credits" => VoiceServiceFailure.NoBalance,
            "rate_limit_exceeded" or "concurrent_limit_exceeded" or "system_busy" or
                "internal_error" or "service_unavailable" or "maintenance" => VoiceServiceFailure.TryAgain,
            "forbidden" or "insufficient_permissions" or "voice_access_denied" or
                "model_access_denied" or "invalid_voice_id" or "voice_not_found" => VoiceServiceFailure.InvalidRequest,
            _ => null,
        };
    }

    private static string ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : "";
}
