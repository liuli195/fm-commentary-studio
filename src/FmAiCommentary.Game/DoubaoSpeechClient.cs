using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal enum SpeechPurpose { Recording, Starter, Adaptive, Streaming, ConnectionTest, PlayerName }

internal readonly record struct SpeechRequestUsage(Guid RequestId, SpeechPurpose Purpose, int Characters, string Result = null,
    string Diagnostic = null, string Model = null, Guid? MatchId = null, int? ResponseStatus = null);

internal sealed class DoubaoSpeechClient
{
    internal const string Provider = "doubao-voice";
    internal const string Model = "doubao-seed-tts-3.0";
    private const string Endpoint = "https://voice.cn-beijing.volces.com/api/v3/text-to-speech/";
    internal const int SampleRate = 24000;
    private static readonly JsonSerializerOptions RequestFormat = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly HttpClient http;
    private readonly Action<SpeechRequestUsage> reportUsage;

    private readonly Func<SpeechRequestUsage, Action> prepareUsage;
    private readonly PromptSettingsFile prompts;

    internal DoubaoSpeechClient(HttpClient http, Action<SpeechRequestUsage> reportUsage = null,
        Func<SpeechRequestUsage, Action> prepareUsage = null, PromptSettingsFile prompts = null)
    {
        this.prompts = prompts;
        this.http = http;
        this.reportUsage = reportUsage;
        this.prepareUsage = prepareUsage;
    }

    internal Task<byte[]> SynthesizeAsync(ModelChoice profile, BaseVoiceLine line, CancellationToken cancellation,
        SpeechPurpose purpose = SpeechPurpose.Recording, Guid? matchId = null) =>
        SynthesizeAsync(profile, line.Text, cancellation, line.Direction, line.Delivery, purpose: purpose, matchId: matchId,
            settings: line.SpeechSettings);

    internal async Task<byte[]> SynthesizeAsync(ModelChoice profile, string text, CancellationToken cancellation,
        string direction = "", VoiceDelivery delivery = default,
        Action<byte[]> audioChunk = null, SpeechPurpose purpose = SpeechPurpose.Recording, Func<int, bool> allowDispatch = null,
        Action<SpeechRequestUsage> onDispatch = null, Action<int> onUndispatched = null, Guid? matchId = null, PromptSettings settings = null)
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
        var requestId = Guid.NewGuid();
        var name = purpose == SpeechPurpose.PlayerName;
        if ((name || !string.IsNullOrWhiteSpace(direction)) && prompts != null)
            settings = prompts.ForTask((name ? "球员点名 " : "普通解说配音 ") + requestId, settings);
        settings ??= PromptSettings.Defaults;
        var instruction = name ? settings.球员点名.提示词 : settings.SpeechInstruction(direction);
        if (name) delivery = new VoiceDelivery(settings.球员点名.语速, settings.球员点名.音量);
        request.Headers.Add("X-Request-Id", requestId.ToString());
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
                instructions = instruction == null ? Array.Empty<string>() : new[] { instruction },
            },
            enable_subtitle = false,
        }, RequestFormat), Encoding.UTF8, "application/json");

        cancellation.ThrowIfCancellationRequested();
        var usage = new SpeechRequestUsage(requestId, audioChunk == null ? purpose : SpeechPurpose.Streaming,
            EstimateBillableCharacters(text), Model: profile.Model, MatchId: matchId);
        if (allowDispatch != null && !allowDispatch(usage.Characters))
            throw new OperationCanceledException("本场流式配音额度不足。");
        var dispatched = false;
        using var pendingResult = MatchDiagnostics.Current?.TrackRequest();
        var result = "异常中止";
        string diagnostic = null;
        int? responseStatus = null;
        string responseLog = null;
        try
        {
            var recordDispatch = prepareUsage?.Invoke(usage);
            var pending = http.SendAsync(request, audioChunk != null
                ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, cancellation);
            dispatched = true;
            recordDispatch?.Invoke();
            if (MatchDiagnostics.Current is { } job)
            {
                job.Settings = settings.Version;
                job.Request(requestId, job.SpeechOwner ?? matchId, usage.Purpose.ToString(), Model,
                    instruction == null ? Array.Empty<string>() : new[] { instruction },
                    new { profile.Voice, delivery.Speed, delivery.Volume, language = "zh", format = "pcm", sampleRate = SampleRate, subtitle = false },
                    usage.Characters, text);
            }
            onDispatch?.Invoke(usage);
            reportUsage?.Invoke(usage);
            using var response = await pending.ConfigureAwait(false);
            responseStatus = (int)response.StatusCode;
            var responseLogId = response.Headers.TryGetValues("X-Tt-Logid", out var values) ? values.FirstOrDefault() : null;
            responseLog = DiagnosticField("服务日志编号", responseLogId, profile);

            VoiceServiceFailure? ReadFailure(JsonElement payload)
            {
                var detail = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("error", out var error) ? error : payload;
                var code = ReadString(detail, "code");
                var bodyLogId = DiagnosticField("服务日志编号", ReadString(detail, "logid"), profile);
                diagnostic = $"状态 {responseStatus}" + DiagnosticField("错误码", code, profile) +
                    DiagnosticField("错误字段", ReadString(detail, "param"), profile) +
                    DiagnosticField("服务请求编号", ReadString(detail, "request_id"), profile) + (bodyLogId ?? responseLog);
                return ClassifyServiceFailure(code);
            }

            if (!response.IsSuccessStatusCode)
                throw new VoiceServiceException(await ReadHttpFailureAsync(response, cancellation, ReadFailure).ConfigureAwait(false));
            using var content = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            var audio = await ReadAudioAsync(content, cancellation, audioChunk, ReadFailure).ConfigureAwait(false);
            result = "已收到完整音频";
            return audio;
        }
        catch (VoiceServiceException failure)
        {
            result = failure.Failure.ToString();
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or IOException ||
            error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            result = "连接失败或超时";
            throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
        }
        catch (OperationCanceledException)
        {
            result = "已取消";
            throw;
        }
        catch (Exception error) when (error is JsonException or FormatException)
        {
            result = "返回音频无效";
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
        }
        finally
        {
            if (!dispatched) onUndispatched?.Invoke(usage.Characters);
            if (dispatched)
            {
                if (diagnostic == null && responseStatus.HasValue && result is not ("已收到完整音频" or "已取消"))
                    diagnostic = $"状态 {responseStatus}" + responseLog;
                reportUsage?.Invoke(usage with { Result = result, Diagnostic = diagnostic, ResponseStatus = responseStatus });
                MatchDiagnostics.Current?.Result(requestId, result);
            }
        }
    }

    internal static int EstimateBillableCharacters(string text)
    {
        var count = text.Length;
        foreach (var letter in text)
            if (letter is >= '\u4e00' and <= '\u9fff')
                count++;
        return count;
    }

    private static async Task<byte[]> ReadAudioAsync(Stream content, CancellationToken cancellation, Action<byte[]> audioChunk,
        Func<JsonElement, VoiceServiceFailure?> readFailure)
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
                    throw new VoiceServiceException(readFailure(segment) ?? VoiceServiceFailure.InvalidRequest);
                case "audio":
                    if (!segment.TryGetProperty("audio", out var data) || data.ValueKind != JsonValueKind.String)
                        throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                    var pcm = data.GetBytesFromBase64();
                    samples.Write(pcm);
                    audioChunk?.Invoke(pcm);
                    break;
                case "":
                    throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
            }
        }
        throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
    }

    private static async Task<VoiceServiceFailure> ReadHttpFailureAsync(HttpResponseMessage response, CancellationToken cancellation,
        Func<JsonElement, VoiceServiceFailure?> readFailure)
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
            return readFailure(body.RootElement) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static VoiceServiceFailure? ClassifyServiceFailure(string code) =>
        code switch
        {
            "invalid_api_key" or "missing_api_key" or "invalid_authorization_header" or "unauthorized" => VoiceServiceFailure.InvalidCredentials,
            "insufficient_credits" => VoiceServiceFailure.NoBalance,
            "rate_limit_exceeded" or "concurrent_limit_exceeded" or "system_busy" or
                "internal_error" or "service_unavailable" or "maintenance" => VoiceServiceFailure.TryAgain,
            "forbidden" or "insufficient_permissions" or "voice_access_denied" or
                "model_access_denied" or "invalid_voice_id" or "voice_not_found" => VoiceServiceFailure.InvalidRequest,
            _ => null,
        };

    private static string DiagnosticField(string label, string value, ModelChoice profile) =>
        value != null && Regex.IsMatch(value, @"\A[A-Za-z0-9_.:\[\]-]{1,96}\z") &&
        !value.Contains(profile.ApiKey, StringComparison.Ordinal) &&
        !value.Contains(profile.Voice, StringComparison.Ordinal) ? $"，{label} {value}" : null;

    private static string ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : "";
}
