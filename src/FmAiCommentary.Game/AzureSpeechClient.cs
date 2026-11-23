using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace FmAiCommentary;

internal sealed class AzureSpeechClient
{
    internal const string Provider = "azure-speech";
    private static readonly XNamespace SpeechMarkup = "http://www.w3.org/2001/10/synthesis";
    private static readonly XNamespace MicrosoftSpeech = "https://www.w3.org/2001/mstts";
    private readonly HttpClient http;

    internal AzureSpeechClient(HttpClient http) => this.http = http;

    internal async Task<byte[]> SynthesizeAsync(ModelChoice profile, string text, CancellationToken cancellation)
    {
        if (profile.Provider != Provider || string.IsNullOrWhiteSpace(profile.ApiKey) ||
            !Uri.TryCreate(profile.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo) ||
            string.IsNullOrWhiteSpace(profile.Voice))
            throw new VoiceServiceException(VoiceServiceFailure.InvalidRequest);

        var voice = new XElement(SpeechMarkup + "voice", new XAttribute("name", profile.Voice));
        if (profile.Style.Length == 0)
            voice.Add(text);
        else
            voice.Add(new XElement(MicrosoftSpeech + "express-as", new XAttribute("style", profile.Style), text));
        var markup = new XElement(SpeechMarkup + "speak", new XAttribute("version", "1.0"),
            new XAttribute(XNamespace.Xml + "lang", "zh-CN"),
            new XAttribute(XNamespace.Xmlns + "mstts", MicrosoftSpeech), voice);

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        try
        {
            request.Headers.Add("Ocp-Apim-Subscription-Key", profile.ApiKey);
        }
        catch (FormatException)
        {
            throw new VoiceServiceException(VoiceServiceFailure.InvalidCredentials);
        }
        request.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
        request.Headers.UserAgent.ParseAdd("FM-AI-Commentary");
        request.Content = new StringContent(markup.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/ssml+xml");
        try
        {
            using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new VoiceServiceException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => VoiceServiceFailure.InvalidCredentials,
                    HttpStatusCode.PaymentRequired => VoiceServiceFailure.NoBalance,
                    HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout => VoiceServiceFailure.TryAgain,
                    _ when (int)response.StatusCode >= 500 => VoiceServiceFailure.TryAgain,
                    _ => VoiceServiceFailure.InvalidRequest,
                });
            return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException ||
            error is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
        }
    }
}
