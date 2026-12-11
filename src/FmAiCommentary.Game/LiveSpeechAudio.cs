using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class LiveSpeechAudio : IDisposable
{
    internal const int Capacity = DoubaoSpeechClient.SampleRate * 20;
    internal const int PlaybackCapacity = Capacity * 2;
    // Real-game traces show the first block reaches 0.8 seconds even when less speech has arrived.
    internal const int StartupBufferSamples = DoubaoSpeechClient.SampleRate * 800 / 1000;
    private const int TraceSamples = DoubaoSpeechClient.SampleRate * 10;
    private readonly float[] samples = new float[Capacity];
    private readonly float[] traceOutput;
    private readonly List<LiveSpeechChunk> traceChunks;
    private readonly List<LiveSpeechRead> traceReads;
    private readonly object sync = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private int written;
    private int read;
    private int firstSound = -1;
    private int lowByte = -1;
    private int outputSamples;
    private int lastDataEnd;
    private int leadingSamplesSkipped;
    private readonly List<(int Start, int End)> confirmedGaps = new();

    internal (int ReceivedSamples, int GapCount, int GapSamples, int LongestGap, int? FirstGap, int TailSamples)
        PlaybackCounts(int playerPosition)
    {
        lock (sync)
        {
            var gapCount = 0;
            var gapSamples = 0;
            var longest = 0;
            int? first = null;
            foreach (var (start, end) in confirmedGaps)
            {
                if (start >= playerPosition)
                    break;
                var playedLength = Math.Min(end, playerPosition) - start;
                gapCount++;
                gapSamples += playedLength;
                longest = Math.Max(longest, playedLength);
                first ??= start;
            }
            var playedTail = Math.Max(0, Math.Min(outputSamples, playerPosition) - lastDataEnd);
            return (written, gapCount, gapSamples, longest, first, playedTail);
        }
    }

    internal CommentaryCue Cue { get; }
    internal LiveLine Line { get; }
    internal Task<byte[]> Response { get; }
    internal SpeechRequestUsage? Dispatched { get; private set; }
    internal bool Started { get; set; }
    internal bool Audible { get; private set; }
    internal bool ObserveFirstSound(int position)
    {
        if (!Started || Audible || LeadingSoundSample is not int first || position <= first) return false;
        Audible = true;
        return true;
    }
    internal bool Deferred { get; set; }
    private double? firstSoundMs;
    private readonly Func<bool> replayReady;
    internal double? FirstSoundMs { get { lock (sync) return firstSoundMs; } }
    internal int? LeadingSoundSample
    {
        get { lock (sync) return firstSound < 0 ? null : firstSound - leadingSamplesSkipped; }
    }
    internal double? PlayableSeconds
    {
        get
        {
            lock (sync)
                return Response.IsCompletedSuccessfully
                    ? Math.Max(0, written - leadingSamplesSkipped) / (double)DoubaoSpeechClient.SampleRate : null;
        }
    }

    internal bool ReadinessReported { get; set; }
    internal string DiagnosticCancellation { get; set; }
    internal bool HasPlayedAll(int playerPosition)
    {
        lock (sync)
            return Response.IsCompletedSuccessfully && read == written && playerPosition >= lastDataEnd;
    }

    internal string EndReason(int playerPosition, string reason) =>
        HasPlayedAll(playerPosition) ? "播完" : reason;

    internal bool Ready
    {
        get
        {
            if (replayReady != null)
                return replayReady();
            lock (sync)
                return firstSound >= 0 && (written - firstSound >= StartupBufferSamples ||
                    Response.IsCompletedSuccessfully);
        }
    }

    internal void SkipLeadingSilence()
    {
        lock (sync)
            read = leadingSamplesSkipped = Math.Max(0, firstSound - DoubaoSpeechClient.SampleRate / 100);
    }

    internal LiveSpeechAudio(CommentaryCue cue, Task<byte[]> response, Func<bool> isReady)
    {
        Cue = cue;
        Line = cue.LiveLine;
        Response = response;
        replayReady = isReady;
    }

    internal LiveSpeechAudio(DoubaoSpeechClient speech, ModelChoice voice, CommentaryCue cue, LiveLine line,
        bool capture = false, Func<int, bool> allowDispatch = null, Action<int> onUndispatched = null, Guid? matchId = null)
    {
        Cue = cue;
        Line = line;
        if (capture)
        {
            traceOutput = new float[TraceSamples];
            traceChunks = new List<LiveSpeechChunk>();
            traceReads = new List<LiveSpeechRead>();
        }
        cancellation.CancelAfter(TimeSpan.FromSeconds(20));
        Response = speech.SynthesizeAsync(voice, line.Text, cancellation.Token, line.Direction, line.Delivery,
            audioChunk: Add, allowDispatch: allowDispatch, onDispatch: usage => Dispatched = usage, onUndispatched: onUndispatched, matchId: matchId);
    }

    private void Add(byte[] pcm)
    {
        lock (sync)
        {
            if (traceChunks != null && traceChunks.Count < 128)
                traceChunks.Add(new LiveSpeechChunk(elapsed.Elapsed.TotalMilliseconds, written * sizeof(short) +
                    (lowByte < 0 ? 0 : 1), pcm.Length));
            foreach (var value in pcm)
            {
                if (lowByte == -1)
                {
                    lowByte = value;
                    continue;
                }
                if (written == samples.Length)
                    throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio);
                var sample = (short)(lowByte | value << 8);
                if (firstSound < 0 && Math.Abs((int)sample) >= WavePcm.AudibleSampleThreshold16Bit)
                {
                    firstSound = written;
                    firstSoundMs = elapsed.Elapsed.TotalMilliseconds;
                }
                samples[written++] = sample / 32768f;
                lowByte = -1;
            }
        }
    }

    internal void Read(float[] output)
    {
        lock (sync)
        {
            var available = Math.Min(output.Length, written - read);
            Array.Copy(samples, read, output, 0, available);
            Array.Clear(output, available, output.Length - available);
            if (traceOutput != null && outputSamples < traceOutput.Length)
            {
                Array.Copy(output, 0, traceOutput, outputSamples, Math.Min(output.Length, traceOutput.Length - outputSamples));
                if (traceReads.Count < 128)
                    traceReads.Add(new LiveSpeechRead(elapsed.Elapsed.TotalMilliseconds, outputSamples, output.Length, available));
            }
            read += available;
            if (available > 0)
            {
                // Waiting is inside the sentence only when a later block contains data.
                if (lastDataEnd > 0 && outputSamples > lastDataEnd)
                    confirmedGaps.Add((lastDataEnd, outputSamples));
                lastDataEnd = outputSamples + available;
            }
            outputSamples += output.Length;
        }
    }

    internal LiveSpeechTrace Capture(int playerPosition)
    {
        lock (sync)
        {
            if (traceOutput == null || playerPosition <= 0)
                return null;
            return new LiveSpeechTrace(samples[..Math.Min(written, TraceSamples)],
                traceOutput[..Math.Min(playerPosition, Math.Min(outputSamples, TraceSamples))],
                leadingSamplesSkipped, traceChunks.ToArray(), traceReads.ToArray());
        }
    }

    public void Dispose()
    {
        cancellation.Cancel();
        cancellation.Dispose();
        _ = Response.ContinueWith(failed => { _ = failed.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}

internal sealed record LiveSpeechChunk(double ArrivedMs, int ByteOffset, int ByteCount);
internal sealed record LiveSpeechRead(double RequestedMs, int OutputOffset, int RequestedSamples, int AvailableSamples);

internal sealed record LiveSpeechTrace(float[] Received, float[] Played, int LeadingSamplesSkipped,
    LiveSpeechChunk[] Chunks, LiveSpeechRead[] Reads)
{
    internal void Write(string path, LiveLine line, int clock, string reason, TaskStatus responseStatus)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        WriteWave(path + "-received.wav", Received);
        WriteWave(path + "-played.wav", Played);
        File.WriteAllText(path + ".json", JsonSerializer.Serialize(new
        {
            CapturedUtc = DateTimeOffset.UtcNow,
            line.Id,
            RequestedText = line.Text,
            Clock = clock,
            Reason = reason,
            Response = responseStatus.ToString(),
            ReceivedSamples = Received.Length,
            PlayedSamples = Played.Length,
            LeadingSamplesSkipped,
            Chunks,
            Reads,
        }));
    }

    private static void WriteWave(string path, float[] audio)
    {
        using var samples = new MemoryStream(audio.Length * sizeof(short));
        using var writer = new BinaryWriter(samples);
        foreach (var sample in audio)
            writer.Write((short)(sample * 32768f));
        File.WriteAllBytes(path, WavePcm.WrapMono16(samples, DoubaoSpeechClient.SampleRate));
    }
}
