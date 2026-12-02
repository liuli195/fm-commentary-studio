using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class AdaptiveRecordingCheck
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
        var line = await AdaptiveRecordingRun.WriteAsync(cache, voiceSignature, request, write, cancellation, existingStatements, retired)
            .ConfigureAwait(false);
        return await cache.PrepareAdaptiveAudio(line, synthesize, cancellation).ConfigureAwait(false);
    }
}
