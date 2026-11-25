using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class AdaptiveRecordingRun
{
    internal static async Task<(BaseVoiceLine Line, Recording Recording)> PrepareAsync(BaseVoiceCache cache,
        string voiceSignature, MissingRecording request,
        Func<MissingRecording, IReadOnlyList<string>, CancellationToken, Task<BaseVoiceLine>> write,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken cancellation,
        IEnumerable<string> existingStatements = null, string retired = null)
    {
        var prepared = await DraftAsync(cache, voiceSignature, request, write, synthesize, cancellation, existingStatements, retired)
            .ConfigureAwait(false);
        Recording recording;
        while ((recording = cache.TryCommitAdaptive(voiceSignature, prepared, retired, cancellation)) == null)
            await Task.Delay(25, cancellation).ConfigureAwait(false);
        return (prepared.Line, recording);
    }

    internal static async Task<PreparedAdaptiveAudio> DraftAsync(BaseVoiceCache cache,
        string voiceSignature, MissingRecording request,
        Func<MissingRecording, IReadOnlyList<string>, CancellationToken, Task<BaseVoiceLine>> write,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken cancellation,
        IEnumerable<string> existingStatements = null, string retired = null)
    {
        var line = await WriteAsync(cache, voiceSignature, request, write, cancellation, existingStatements, retired)
            .ConfigureAwait(false);
        return await cache.PrepareAdaptiveAudio(line, synthesize, cancellation).ConfigureAwait(false);
    }

    internal static async Task<BaseVoiceLine> WriteAsync(BaseVoiceCache cache, string voiceSignature, MissingRecording request,
        Func<MissingRecording, IReadOnlyList<string>, CancellationToken, Task<BaseVoiceLine>> write,
        CancellationToken cancellation, IEnumerable<string> existingStatements, string retired)
    {
        cache.EnsureAdaptiveCapacity(voiceSignature, request.Position, retired);
        var known = (existingStatements ?? Array.Empty<string>())
            .Concat(cache.ReadAdaptiveStatements(voiceSignature, request.Position, cancellation))
            .Distinct(StringComparer.Ordinal).ToArray();
        var line = await write(request, known, cancellation).ConfigureAwait(false);
        if (line.Scene != request.Scene || line.Position != request.Position || string.IsNullOrWhiteSpace(line.Text) ||
            string.IsNullOrWhiteSpace(line.Direction) || !line.Delivery.IsValid)
            throw new InvalidDataException("补录台词与缺音位置不匹配。");
        var normalized = Normalize(line.Text);
        if (known.Any(statement => Normalize(statement) == normalized))
            throw new InvalidDataException("写词结果与已有录音重复。");
        return line;
    }

    private static string Normalize(string value) => string.Join(" ",
        value.Normalize(NormalizationForm.FormKC).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
}

internal sealed class AdaptiveRetry
{
    private const int Limit = 3;
    private int failures;
    private float nextAttempt;

    internal bool HasFailures => failures > 0;
    internal bool MayAttempt(float now) => failures < Limit && now >= nextAttempt;

    internal bool Failed(float now)
    {
        nextAttempt = now + 30;
        return ++failures >= Limit;
    }

    internal void Reset()
    {
        failures = 0;
        nextAttempt = 0;
    }
}
