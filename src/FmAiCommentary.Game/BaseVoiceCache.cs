using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal readonly record struct VoiceDelivery(double? Speed = null, double? Volume = null, int? Pitch = null)
{
    internal bool IsValid =>
        (Speed == null || Speed is >= 0.5 and <= 2.0) &&
        (Volume == null || Volume is >= 0.5 and <= 2.0) &&
        (Pitch == null || Pitch is >= -12 and <= 12);
}

internal readonly record struct BaseVoiceLine(CommentaryScene Scene, string Text, string Position = null, string Direction = "",
    VoiceDelivery Delivery = default)
{
    internal const string FootballRole = "你是一名正在做中文电视直播的职业足球解说员。像现场看着比赛一样说话。停顿和重音跟着句意走，吐字清楚，保持同一音色。只读台词正文。";
}

internal enum VoiceServiceFailure { TryAgain, InvalidCredentials, NoBalance, InvalidRequest, InvalidAudio, Storage }

internal sealed class VoiceServiceException : Exception
{
    internal VoiceServiceFailure Failure { get; }

    internal VoiceServiceException(VoiceServiceFailure failure) => Failure = failure;
}

internal sealed class BaseVoiceRun : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<(BaseVoiceLine Line, Recording Recording)> recordings = new();
    private readonly ConcurrentQueue<BaseVoiceProgress> reports = new();
    internal Task Completion { get; }

    internal BaseVoiceRun(BaseVoiceCache cache, string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize = null)
    {
        Completion = Task.Run(async () =>
        {
            var token = stop.Token;
            try
            {
                if (synthesize != null)
                {
                    await cache.PrepareAsync(voiceSignature, lines, synthesize, reports.Enqueue, token,
                        (scene, recording) => recordings.Enqueue((scene, recording))).ConfigureAwait(false);
                    return;
                }
                var ready = 0;
                cache.ReadAvailable(voiceSignature, lines, (scene, recording) =>
                {
                    recordings.Enqueue((scene, recording));
                    ready++;
                }, token);
                reports.Enqueue(new BaseVoiceProgress(ready, lines.Count));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Selection changed while preparation was running.
            }
        });
    }

    internal BaseVoiceProgress? DrainInto(RecordingCatalog catalog)
    {
        BaseVoiceProgress? latest = null;
        while (reports.TryDequeue(out var report))
            latest = report;
        while (recordings.TryDequeue(out var item))
            catalog.Add(item.Line.Scene, item.Recording.Name, item.Recording.Audio, item.Line.Position);
        return latest;
    }

    public void Dispose()
    {
        stop.Cancel();
        _ = Completion.ContinueWith(task =>
        {
            _ = task.Exception;
            stop.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}

internal readonly record struct BaseVoiceProgress(int Ready, int Total, VoiceServiceFailure? Failure = null, int Generated = 0);

internal sealed class BaseVoiceCache
{
    private const int MaxAttempts = 3;
    private static readonly JsonSerializerOptions DeliveryFormat = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string root;
    private readonly TimeSpan retryDelay;
    private readonly SemaphoreSlim prepareGate = new(1);

    internal BaseVoiceCache(string root, TimeSpan? retryDelay = null)
    {
        this.root = root;
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
    }

    internal static IReadOnlyList<BaseVoiceLine> LoadPackagedLines()
    {
        using var resource = typeof(BaseVoiceCache).Assembly.GetManifestResourceStream("FmAiCommentary.BaseLines.zh-CN")
            ?? throw new InvalidDataException("安装包缺少打底台词。");
        using var reader = new StreamReader(resource, Encoding.UTF8);
        var lines = new List<BaseVoiceLine>();
        var positions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } row)
        {
            var columns = row.Split('\t', StringSplitOptions.TrimEntries);
            if (columns.Length != 5 || !Enum.TryParse<CommentaryScene>(columns[0], out var scene) ||
                columns[0] != scene.ToString() || columns[1].Length == 0 || columns[3].Length == 0)
                throw new InvalidDataException($"第 {lines.Count + 1} 行打底台词格式无效。");
            var position = columns[2].Length == 0 ? null : columns[2];
            if (!positions.Add(position ?? RecordingCatalog.DefaultPosition(scene)))
                throw new InvalidDataException($"第 {lines.Count + 1} 行打底台词的位置为空或重复。");
            var delivery = JsonSerializer.Deserialize<VoiceDelivery>(columns[4], DeliveryFormat);
            if (!delivery.IsValid)
                throw new InvalidDataException($"第 {lines.Count + 1} 行打底台词的配音参数超出范围。");
            lines.Add(new BaseVoiceLine(scene, columns[1], position, columns[3], delivery));
        }
        return lines;
    }

    internal RecordingCatalog ReadAvailable(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines)
    {
        var recordings = new RecordingCatalog(Random.Shared, shareStarterRecordings: true);
        ReadAvailable(voiceSignature, lines, (line, recording) => recordings.Add(line.Scene, recording.Name, recording.Audio, line.Position));
        return recordings;
    }

    internal void RememberLastVoice(string signature)
    {
        var path = Path.Combine(root, "last-voice.txt");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(temporary, Hash(signature));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The active voice is already in memory.
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    internal (string Key, RecordingCatalog Catalog)? ReadLastVoice(IReadOnlyList<BaseVoiceLine> lines)
    {
        try
        {
            var key = File.ReadAllText(Path.Combine(root, "last-voice.txt")).Trim();
            if (!Regex.IsMatch(key, "\\A[0-9a-f]{64}\\z"))
                return null;
            var catalog = new RecordingCatalog(Random.Shared, shareStarterRecordings: true);
            ReadDirectory(Path.Combine(root, key), lines,
                (line, recording) => catalog.Add(line.Scene, recording.Name, recording.Audio, line.Position), CancellationToken.None);
            return (key, catalog);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void ReadAvailable(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadDirectory(VoiceDirectory(voiceSignature), lines, read, cancellation);

    private static void ReadDirectory(string directory, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation)
    {
        foreach (var line in lines)
        {
            cancellation.ThrowIfCancellationRequested();
            var path = LinePath(directory, line);
            if (Read(path) is { } audio)
                read(line, new Recording(Path.GetFileName(path), audio));
        }
    }

    internal async Task<BaseVoiceProgress> PrepareAsync(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, Action<BaseVoiceProgress> report = null,
        CancellationToken cancellation = default, Action<BaseVoiceLine, Recording> publish = null)
    {
        await prepareGate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            return await PrepareMissing(voiceSignature, lines, synthesize, report, cancellation, publish).ConfigureAwait(false);
        }
        finally
        {
            prepareGate.Release();
        }
    }

    private async Task<BaseVoiceProgress> PrepareMissing(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, Action<BaseVoiceProgress> report,
        CancellationToken cancellation, Action<BaseVoiceLine, Recording> publish)
    {
        var directory = VoiceDirectory(voiceSignature);
        var ready = 0;
        var missing = new List<(BaseVoiceLine Line, string Path)>();
        foreach (var line in lines)
        {
            cancellation.ThrowIfCancellationRequested();
            var path = LinePath(directory, line);
            if (Read(path) is { } audio)
            {
                ready++;
                publish?.Invoke(line, new Recording(Path.GetFileName(path), audio));
            }
            else
                missing.Add((line, path));
        }
        var reused = ready;
        report?.Invoke(new BaseVoiceProgress(ready, lines.Count));
        foreach (var item in missing)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var bytes = await SynthesizeWithRetry(item.Line, synthesize, cancellation).ConfigureAwait(false);
                using var stream = new MemoryStream(bytes ?? Array.Empty<byte>(), writable: false);
                var audio = WavePcm.Read(stream);
                Directory.CreateDirectory(directory);
                await Store(item.Path, bytes, cancellation).ConfigureAwait(false);
                publish?.Invoke(item.Line, new Recording(Path.GetFileName(item.Path), audio));
            }
            catch (VoiceServiceException failure)
            {
                return Finish(failure.Failure);
            }
            catch (InvalidDataException)
            {
                return Finish(VoiceServiceFailure.InvalidAudio);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Finish(VoiceServiceFailure.Storage);
            }
            ready++;
            report?.Invoke(new BaseVoiceProgress(ready, lines.Count, Generated: ready - reused));
        }
        return new BaseVoiceProgress(ready, lines.Count, Generated: ready - reused);

        BaseVoiceProgress Finish(VoiceServiceFailure failure)
        {
            var status = new BaseVoiceProgress(ready, lines.Count, failure, ready - reused);
            report?.Invoke(status);
            return status;
        }
    }

    private async Task<byte[]> SynthesizeWithRetry(BaseVoiceLine line, Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize,
        CancellationToken cancellation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await synthesize(line, cancellation).ConfigureAwait(false);
            }
            catch (VoiceServiceException failure) when (failure.Failure == VoiceServiceFailure.TryAgain && attempt < MaxAttempts)
            {
                await Task.Delay(retryDelay * attempt, cancellation).ConfigureAwait(false);
            }
        }
    }

    private static async Task Store(string path, byte[] bytes, CancellationToken cancellation)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Incomplete temporary files are never part of the playable cache.
        }
    }

    private static WavePcm Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return WavePcm.Read(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private string VoiceDirectory(string voiceSignature) => Path.Combine(root, Hash(voiceSignature));

    private static string LinePath(string directory, BaseVoiceLine line)
    {
        var input = line.Position == null ? line.Text : line.Position + "\n" + line.Text;
        if (!string.IsNullOrEmpty(line.Direction) || line.Delivery != default)
            input += "\n" + BaseVoiceLine.FootballRole + "\n" + line.Direction + "\n" +
                JsonSerializer.Serialize(line.Delivery, DeliveryFormat);
        return Path.Combine(directory, RecordingCatalog.DefaultPosition(line.Scene) + "-" + Hash(input) + ".wav");
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
