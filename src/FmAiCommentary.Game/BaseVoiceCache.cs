using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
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
    internal const string CommentaryBackground = "你是足球解说员，请保持激情和快速的解说风格。";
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

    internal BaseVoiceProgress? DrainInto(RecordingCatalog catalog, Action<BaseVoiceLine, Recording> published = null)
    {
        BaseVoiceProgress? latest = null;
        while (reports.TryDequeue(out var report))
            latest = report;
        while (recordings.TryDequeue(out var item))
        {
            catalog.Add(item.Line.Scene, item.Recording, item.Line.Position);
            published?.Invoke(item.Line, item.Recording);
        }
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
    private readonly bool boundedNames;
    private readonly HashSet<string> protectedNames = new(StringComparer.OrdinalIgnoreCase);
    private long nameCapacity = 64_000_000;

    internal BaseVoiceCache(string root, TimeSpan? retryDelay = null, bool boundedNames = false)
    {
        this.root = root;
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        this.boundedNames = boundedNames;
    }

    internal void ProtectName(string signature, BaseVoiceLine line)
    {
        ProtectNamePath(LinePath(VoiceDirectory(signature), line));
    }

    internal void ProtectNamePath(string path)
    {
        lock (protectedNames)
            protectedNames.Add(path);
    }

    internal void ReleaseNames()
    {
        lock (protectedNames)
            protectedNames.Clear();
    }

    internal void SetNameCapacity(long bytes)
    {
        lock (protectedNames)
            nameCapacity = bytes;
    }

    internal static void MarkNamePlayed(string path)
    {
        if (path == null)
            return;
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Playback already succeeded. A missing timestamp must not interrupt it.
        }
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
        ReadAvailable(voiceSignature, lines, (line, recording) => recordings.Add(line.Scene, recording, line.Position));
        return recordings;
    }

    internal void RememberLastVoice(string signature)
    {
        var path = Path.Combine(root, "last-voice.txt");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(temporary, VoiceKey(signature));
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
                (line, recording) => catalog.Add(line.Scene, recording, line.Position), CancellationToken.None);
            return (key, catalog);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void ReadAvailable(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadAvailableByKey(VoiceKey(voiceSignature), lines, read, cancellation);

    internal void ReadAvailableByKey(string key, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadDirectory(Path.Combine(root, key), lines, read, cancellation);

    private void ReadDirectory(string directory, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation)
    {
        foreach (var line in lines)
        {
            cancellation.ThrowIfCancellationRequested();
            if (ReadExisting(directory, line) is { } recording)
                read(line, recording);
        }
    }

    private Recording ReadExisting(string directory, BaseVoiceLine line)
    {
        var path = LinePath(directory, line);
        if (Read(path) is { } audio)
            return FromFile(path, audio);
        if (!boundedNames || line.Delivery != NameVoiceLibrary.PlayerDelivery ||
            line.Position?.StartsWith("names/player/", StringComparison.Ordinal) != true)
            return null;
        var legacy = LinePath(directory, line with { Delivery = default });
        return Read(legacy) is { } previous ? FromFile(legacy, previous) : null;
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
            if (ReadExisting(directory, line) is { } recording)
            {
                ready++;
                publish?.Invoke(line, recording);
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
                publish?.Invoke(item.Line, FromFile(item.Path, audio));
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

    private Recording FromFile(string path, WavePcm audio) => new(Path.GetFileName(path), audio, boundedNames ? path : null);

    private async Task Store(string path, byte[] bytes, CancellationToken cancellation)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (boundedNames)
                StoreName(temporary, path, bytes.LongLength);
            else
                File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private void StoreName(string temporary, string path, long bytes)
    {
        lock (protectedNames)
        {
            var stored = new DirectoryInfo(root).EnumerateDirectories()
                .Where(folder => (folder.Attributes & FileAttributes.ReparsePoint) == 0)
                .SelectMany(folder => folder.EnumerateFiles())
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    file.Extension is ".wav" or ".evicted" &&
                    !string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var excess = stored.Sum(file => file.Length) + bytes - nameCapacity;
            var evict = new List<FileInfo>();
            foreach (var file in stored.Where(file => file.Extension == ".wav" &&
                         (file.Attributes & FileAttributes.ReadOnly) == 0 && !protectedNames.Contains(file.FullName))
                .OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.FullName, StringComparer.Ordinal))
            {
                if (excess <= 0)
                    break;
                evict.Add(file);
                excess -= file.Length;
            }
            if (excess > 0)
                throw new IOException("名称库没有足够的可清理空间。");

            var staged = new List<(string Original, string Backup)>();
            try
            {
                foreach (var file in evict)
                {
                    var original = file.FullName;
                    var backup = original + "." + Guid.NewGuid().ToString("N") + ".evicted";
                    File.Move(original, backup);
                    staged.Add((original, backup));
                }
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                foreach (var (original, backup) in staged)
                    File.Move(backup, original);
                throw;
            }
            foreach (var (_, backup) in staged)
                TryDelete(backup);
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

    private string VoiceDirectory(string voiceSignature) => Path.Combine(root, VoiceKey(voiceSignature));

    internal static string VoiceKey(string voiceSignature) => Hash(voiceSignature);

    private static string LinePath(string directory, BaseVoiceLine line)
    {
        var input = line.Position == null ? line.Text : line.Position + "\n" + line.Text;
        if (!string.IsNullOrEmpty(line.Direction) || line.Delivery != default)
            input += "\n" + BaseVoiceLine.CommentaryBackground + "\n" + line.Direction + "\n" +
                JsonSerializer.Serialize(line.Delivery, DeliveryFormat);
        return Path.Combine(directory, RecordingCatalog.DefaultPosition(line.Scene) + "-" + Hash(input) + ".wav");
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
