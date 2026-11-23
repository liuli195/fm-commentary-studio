using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class DoubaoSpeechClient
{
    internal const string Provider = "doubao-voice";
    private const string Resource = "seed-icl-2.0";
    private const string Standard = "seed-tts-2.0-standard";
    private const string Expressive = "seed-tts-2.0-expressive";
    private const int SampleRate = 24000;
    private const int Finished = 20000000;
    private readonly HttpClient http;

    internal DoubaoSpeechClient(HttpClient http) => this.http = http;

    internal async Task<byte[]> SynthesizeAsync(ModelChoice profile, string text, CancellationToken cancellation)
    {
        if (profile.Provider != Provider || profile.Model != Resource ||
            profile.Style is not ("" or Standard or Expressive) ||
            string.IsNullOrWhiteSpace(profile.Voice) || string.IsNullOrWhiteSpace(text))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidRequest);
        if (string.IsNullOrWhiteSpace(profile.ApiKey))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidCredentials);

        using var request = new HttpRequestMessage(HttpMethod.Post,
            "https://openspeech.bytedance.com/api/v3/tts/unidirectional");
        try
        {
            request.Headers.Add("X-Api-Key", profile.ApiKey);
        }
        catch (FormatException)
        {
            throw new VoiceServiceException(VoiceServiceFailure.InvalidCredentials);
        }
        request.Headers.Add("X-Api-Resource-Id", Resource);
        request.Headers.Add("X-Api-Request-Id", Guid.NewGuid().ToString());
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            req_params = new
            {
                text,
                speaker = profile.Voice,
                model = profile.Style.Length == 0 ? Standard : profile.Style,
                audio_params = new { format = "pcm", sample_rate = SampleRate },
            }
        }), Encoding.UTF8, "application/json");

        try
        {
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new VoiceServiceException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => VoiceServiceFailure.InvalidCredentials,
                    HttpStatusCode.PaymentRequired => VoiceServiceFailure.NoBalance,
                    HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout => VoiceServiceFailure.TryAgain,
                    _ when (int)response.StatusCode >= 500 => VoiceServiceFailure.TryAgain,
                    _ => VoiceServiceFailure.InvalidRequest,
                });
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
            if (segment.ValueKind != JsonValueKind.Object || !segment.TryGetProperty("code", out var codeValue) ||
                codeValue.ValueKind != JsonValueKind.Number || !codeValue.TryGetInt32(out var code))
                throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);

            if (code == Finished)
            {
                if (samples.Length == 0 || samples.Length % sizeof(short) != 0)
                    throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                return WavePcm.WrapMono16(samples, SampleRate);
            }
            if (code != 0)
            {
                var message = segment.TryGetProperty("message", out var details) && details.ValueKind == JsonValueKind.String
                    ? details.GetString() : "";
                throw new VoiceServiceException(ClassifyServiceFailure(code, message));
            }
            if (segment.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String)
                samples.Write(data.GetBytesFromBase64());
        }
        throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
    }

    private static VoiceServiceFailure ClassifyServiceFailure(int code, string message)
    {
        if (message.Contains("concurrency", StringComparison.OrdinalIgnoreCase))
            return VoiceServiceFailure.TryAgain;
        if (message.Contains("balance", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("insufficient credits", StringComparison.OrdinalIgnoreCase))
            return VoiceServiceFailure.NoBalance;
        if (code == 55000000 && !message.Contains("mismatched with speaker", StringComparison.OrdinalIgnoreCase))
            return VoiceServiceFailure.TryAgain;
        return VoiceServiceFailure.InvalidRequest;
    }
}
