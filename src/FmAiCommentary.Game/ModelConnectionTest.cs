using System;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class ModelConnectionTest
{
    private readonly ModelChoices kind;
    private readonly TextModelClient writer;
    private readonly DoubaoSpeechClient speech;
    private readonly TimeSpan limit;
    private readonly object gate = new();
    private CancellationTokenSource active;
    private volatile string status = "尚未测试";

    private readonly Action<string> report;

    internal ModelConnectionTest(ModelChoices kind, TextModelClient writer, DoubaoSpeechClient speech, TimeSpan? limit = null,
        Action<string> report = null)
    {
        this.kind = kind;
        this.writer = writer;
        this.speech = speech;
        this.limit = limit ?? TimeSpan.FromSeconds(10);
        this.report = report;
    }

    internal string Status => status;
    internal bool Pending { get { lock (gate) return active != null; } }

    internal void Reset()
    {
        lock (gate)
        {
            var previous = active;
            active = null;
            status = "尚未测试";
            previous?.Cancel();
        }
    }

    internal async Task TestAsync(JsonObject draft, string reasoningEffort = null)
    {
        CancellationTokenSource reset;
        CancellationTokenSource attempt;
        lock (gate)
        {
            if (active != null) return;
            active = reset = new CancellationTokenSource();
            attempt = CancellationTokenSource.CreateLinkedTokenSource(reset.Token);
            attempt.CancelAfter(limit);
            status = "正在测试…";
        }
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        Exception failure = null;
        string result;
        try
        {
            var choice = new ModelChoice("", "", draft, reasoningEffort);
            if (kind == ModelChoices.Text)
                await writer.WriteAsync(choice, "只答好", attempt.Token, connectionTest: true,
                        explainCancellation: () => reset.IsCancellationRequested ? "连接测试取消" : "连接测试等待超时")
                    .WaitAsync(attempt.Token).ConfigureAwait(false);
            else
            {
                var bytes = await speech.SynthesizeAsync(choice, "好", attempt.Token, purpose: SpeechPurpose.ConnectionTest)
                    .WaitAsync(attempt.Token).ConfigureAwait(false);
                using var stream = new MemoryStream(bytes, writable: false);
                var audio = WavePcm.Read(stream);
                // Allow a short syllable, but reject a fragment shorter than 50 ms.
                if (audio.Samples.Length < audio.SampleRate * audio.Channels / 20 || VoiceAudioQuality.Rejection(audio) != null)
                    throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
            }
            result = "连接成功";
        }
        catch (Exception error)
        {
            failure = error;
            result = "连接失败：" + (error switch
            {
                OperationCanceledException => "等待超时，请检查网络后重试。",
                TextModelRejection { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden } =>
                    "请检查访问密钥和服务权限。",
                TextModelRejection rejected => rejected.Message,
                HttpRequestException => "请检查服务地址和网络后重试。",
                VoiceServiceException voice => voice.Failure switch
                {
                    VoiceServiceFailure.InvalidCredentials => "请检查配音密钥和访问权限。",
                    VoiceServiceFailure.InvalidRequest => "请检查音色编号和访问权限。",
                    VoiceServiceFailure.NoBalance => "请检查配音服务额度。",
                    VoiceServiceFailure.InvalidAudio => "服务未返回有效音频，请检查音色后重试。",
                    _ => "未收到完整音频，请检查网络后重试。",
                },
                InvalidDataException invalid => invalid.Message,
                FormatException => "请检查密钥和服务地址。",
                _ => "服务未返回有效内容，请检查接口类型后重试。",
            });
        }
        var outcome = failure switch
        {
            TextModelRejection rejected => $"服务拒绝（状态 {(int)rejected.StatusCode}）",
            VoiceServiceException voice => $"配音失败（{voice.Failure}）",
            OperationCanceledException => "超时或取消",
            null => "成功",
            _ => failure.GetType().Name,
        };
        report?.Invoke(FormattableString.Invariant($"模型连接测试：{DateTimeOffset.UtcNow:O}，{(kind == ModelChoices.Text ? "写词" : "配音")}，{outcome}，耗时 {elapsed.Elapsed.TotalSeconds:F3} 秒"));
        lock (gate)
        {
            if (ReferenceEquals(active, reset))
            {
                status = result;
                active = null;
            }
            attempt.Dispose();
            reset.Dispose();
        }
    }
}
