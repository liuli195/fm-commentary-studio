using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    internal bool IsFixedFragment => Position?.StartsWith("named-fragments/", StringComparison.Ordinal) == true;
}

internal enum VoiceServiceFailure { TryAgain, InvalidCredentials, NoBalance, InvalidRequest, InvalidAudio, Storage, Capacity, TranscriptUnavailable }

internal sealed class VoiceServiceException : Exception
{
    internal VoiceServiceFailure Failure { get; }

    internal VoiceServiceException(VoiceServiceFailure failure, string message = null) : base(message) => Failure = failure;
}

internal sealed class BaseVoiceRun : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<(BaseVoiceLine Line, Recording Recording)> recordings = new();
    private readonly ConcurrentQueue<BaseVoiceProgress> reports = new();
    internal Task Completion { get; }

    internal BaseVoiceRun(BaseVoiceCache cache, string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize = null, bool includeAdaptive = false)
    {
        Completion = Task.Run(async () =>
        {
            var token = stop.Token;
            try
            {
                if (includeAdaptive)
                    foreach (var item in cache.ReadAdaptive(voiceSignature, token))
                        recordings.Enqueue(item);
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
            var position = item.Line.Position ?? RecordingCatalog.DefaultPosition(item.Line.Scene);
            if (!catalog.ContainsRecording(position, item.Recording.Name))
                catalog.Add(item.Line.Scene, item.Recording, position);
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
internal sealed record PreparedAdaptiveAudio(BaseVoiceLine Line, byte[] Bytes, WavePcm Audio);

internal sealed class BaseVoiceCache
{
    private const string AdaptiveSuffix = ".adaptive.json";
    private static readonly Regex AdaptiveTemporary = new(
        @"\A[a-z0-9]+-[0-9a-f]{64}\.wav\.adaptive-(?<owner>[0-9]+)-[0-9a-f]{32}\.tmp(?:\.json)?\z",
        RegexOptions.CultureInvariant);
    private const int MaxAttempts = 3;
    private static readonly JsonSerializerOptions DeliveryFormat = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string root;
    private readonly TimeSpan retryDelay;
    private readonly SemaphoreSlim prepareGate = new(1);
    private readonly bool boundedNames;
    private readonly Func<byte[], BaseVoiceLine, CancellationToken, Task> verifyTranscript;
    private readonly HashSet<string> protectedNames = new(StringComparer.OrdinalIgnoreCase);
    private long nameCapacity = 64_000_000;
    private long generalCapacity = PluginConfiguration.DefaultVoiceLibraryCapacityMb * 1_000_000L;

    internal BaseVoiceCache(string root, TimeSpan? retryDelay = null, bool boundedNames = false,
        Func<byte[], BaseVoiceLine, CancellationToken, Task> verifyTranscript = null)
    {
        this.root = root;
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        this.boundedNames = boundedNames;
        this.verifyTranscript = verifyTranscript;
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

    internal void SetGeneralCapacity(long bytes) => Interlocked.Exchange(ref generalCapacity, bytes);

    internal void EnsureAdaptiveCapacity(string signature, string position, string retired) =>
        EnsureGeneralCapacity(FindRetirableAdaptive(signature, position, retired), 46);

    private void EnsureGeneralCapacity(string replacedPath, long bytes)
    {
        var available = Interlocked.Read(ref generalCapacity);
        if (Directory.Exists(root))
        {
            var directories = new DirectoryInfo(root).EnumerateDirectories()
                .Where(folder => (folder.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    Regex.IsMatch(folder.Name, "\\A[0-9a-f]{64}\\z"));
            available -= directories.SelectMany(folder => folder.EnumerateFiles("*.wav"))
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    !string.Equals(file.FullName, replacedPath, StringComparison.OrdinalIgnoreCase))
                .Sum(file => file.Length);
        }
        if (available < bytes)
            throw new VoiceServiceException(VoiceServiceFailure.Capacity);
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

    internal (string Key, RecordingCatalog Catalog, bool StarterComplete)? ReadLastVoice(IReadOnlyList<BaseVoiceLine> lines,
        bool includeLegacy = false, string readyVoiceKey = null)
    {
        try
        {
            var key = readyVoiceKey ?? File.ReadAllText(Path.Combine(root, "last-voice.txt")).Trim();
            if (!Regex.IsMatch(key, "\\A[0-9a-f]{64}\\z"))
                return null;
            var catalog = new RecordingCatalog(Random.Shared, shareStarterRecordings: true);
            ReadDirectory(Path.Combine(root, key), lines,
                (line, recording) => catalog.Add(line.Scene, recording, line.Position), CancellationToken.None);
            if (includeLegacy)
                ReadLegacyStarters(key, catalog);
            var starterComplete = catalog.Count == (includeLegacy ? StarterDrafts.OrdinaryCount : lines.Count);
            foreach (var (line, recording) in ReadAdaptiveByKey(key, default))
                catalog.Add(line.Scene, recording, line.Position);
            return (key, catalog, starterComplete);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ReadLegacyStarters(string key, RecordingCatalog catalog)
    {
        var directory = Path.Combine(root, key);
        foreach (var slot in StarterDrafts.Positions)
        {
            if (catalog.HasRecordingAt(slot.Position))
                continue;
            var line = new BaseVoiceLine(slot.Scene, "", slot.Position);
            var path = Path.Combine(directory, slot.LegacyFile);
            if (Read(path, line) is { } audio)
                catalog.Add(slot.Scene, FromFile(path, audio, ""), slot.Position);
        }
    }

    internal void ReadAvailable(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadAvailableByKey(VoiceKey(voiceSignature), lines, read, cancellation);

    internal void ReadAvailableByKey(string key, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadDirectory(Path.Combine(root, key), lines, read, cancellation);

    internal async Task<PreparedAdaptiveAudio> PrepareAdaptiveAudio(BaseVoiceLine line,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken cancellation)
    {
        var bytes = await SynthesizeWithRetry(line, synthesize, cancellation).ConfigureAwait(false);
        var audio = await CheckGenerated(bytes, line, cancellation).ConfigureAwait(false);
        return new PreparedAdaptiveAudio(line, bytes, audio);
    }

    internal Recording TryCommitAdaptive(string voiceSignature, PreparedAdaptiveAudio prepared, string retired,
        CancellationToken cancellation, string supersededStarter = null)
    {
        if (!prepareGate.Wait(0, cancellation))
            return null;
        try
        {
            var line = prepared.Line;
            var directory = VoiceDirectory(voiceSignature);
            var path = LinePath(directory, line);
            var oldPath = FindRetirableAdaptive(voiceSignature, line.Position, retired);
            EnsureGeneralCapacity(oldPath, prepared.Bytes.LongLength);
            if (File.Exists(path))
                throw new InvalidDataException("通用录音文件已存在。");
            Directory.CreateDirectory(directory);
            var index = path + AdaptiveSuffix;
            var temporary = path + ".adaptive-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N") + ".tmp";
            var indexed = false;
            var installed = false;
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(prepared.Bytes);
                    file.Flush(flushToDisk: true);
                }
                var pendingIndex = temporary + ".json";
                try
                {
                    var metadata = JsonSerializer.SerializeToNode(line).AsObject();
                    if (supersededStarter != null)
                        metadata["SupersededStarter"] = supersededStarter;
                    if (oldPath != null)
                        metadata["RetiredAdaptive"] = Path.GetFileName(oldPath);
                    using (var file = new FileStream(pendingIndex, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        JsonSerializer.Serialize(file, metadata);
                        file.Flush(flushToDisk: true);
                    }
                    cancellation.ThrowIfCancellationRequested();
                    File.Move(pendingIndex, index, overwrite: true);
                    indexed = true;
                }
                finally { TryDelete(pendingIndex); }
                File.Move(temporary, path);
                installed = true;
                if (oldPath != null)
                    File.Delete(oldPath);
            }
            catch
            {
                if (installed)
                    TryDelete(path);
                if (indexed)
                    TryDelete(index);
                throw;
            }
            finally { TryDelete(temporary); }
            if (oldPath != null)
                TryDelete(oldPath + AdaptiveSuffix);
            return new Recording(Path.GetFileName(path), prepared.Audio, adaptive: true,
                supersededStarter: supersededStarter, text: prepared.Line.Text);
        }
        finally
        {
            prepareGate.Release();
        }
    }

    private string FindRetirableAdaptive(string voiceSignature, string position, string retired)
    {
        if (retired == null)
            return null;
        var item = ReadAdaptiveIndex(VoiceKey(voiceSignature), default).FirstOrDefault(candidate =>
            string.Equals(candidate.Line.Position, position, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.GetFileName(candidate.Path), retired, StringComparison.Ordinal));
        if (item.Path == null || !CanRemoveAdaptive(item.Path))
            throw new VoiceServiceException(VoiceServiceFailure.Capacity);
        return Path.GetFullPath(item.Path);
    }

    private static bool CanRemoveAdaptive(string path) =>
        (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) == 0 &&
        (File.GetAttributes(Path.GetDirectoryName(path)) & FileAttributes.ReparsePoint) == 0;

    internal IReadOnlyList<(BaseVoiceLine Line, Recording Recording)> ReadAdaptive(string voiceSignature,
        CancellationToken cancellation = default) => ReadAdaptiveByKey(VoiceKey(voiceSignature), cancellation);

    internal string[] ReadAdaptiveStatements(string voiceSignature, string position, CancellationToken cancellation) =>
        ReadAdaptiveIndex(VoiceKey(voiceSignature), cancellation)
            .Where(item => string.Equals(item.Line.Position, position, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Line.Text).ToArray();

    private (BaseVoiceLine Line, Recording Recording)[] ReadAdaptiveByKey(string key, CancellationToken cancellation)
    {
        prepareGate.Wait(cancellation);
        try
        {
            CleanAdaptiveTemporaryFiles(key, cancellation);
            var index = ReadAdaptiveIndex(key, cancellation);
            var decoded = index.Select(item => (Index: item, Audio: Read(item.Path, item.Line))).ToArray();
            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (replacement, audio) in decoded)
            {
                if (replacement.RetiredAdaptive == null)
                    continue;
                var (previous, previousAudio) = decoded.FirstOrDefault(item => string.Equals(item.Index.Line.Position, replacement.Line.Position,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFileName(item.Index.Path), replacement.RetiredAdaptive, StringComparison.Ordinal));
                if (previous.Path == null || previous.Path == replacement.Path)
                    continue;
                var discard = audio != null ? previous.Path : previousAudio != null ? replacement.Path : null;
                if (discard == null || removed.Contains(discard))
                    continue;
                try
                {
                    if (!CanRemoveAdaptive(discard))
                        continue;
                    // A shutdown can leave both files. Keep the replacement only if it passes audio checks.
                    File.Delete(discard);
                    TryDelete(discard + AdaptiveSuffix);
                    removed.Add(discard);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Both versions can still be read if the old file cannot be reclaimed yet.
                }
            }
            return decoded.Where(item => item.Audio != null && !removed.Contains(item.Index.Path)).Select(item => (item.Index.Line,
                new Recording(Path.GetFileName(item.Index.Path), item.Audio, adaptive: true,
                    supersededStarter: item.Index.SupersededStarter, text: item.Index.Line.Text))).ToArray();
        }
        finally
        {
            prepareGate.Release();
        }
    }

    private void CleanAdaptiveTemporaryFiles(string key, CancellationToken cancellation)
    {
        var directory = Path.Combine(root, key);
        try
        {
            if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                return;
            foreach (var candidate in new DirectoryInfo(directory).EnumerateFiles("*.adaptive-*.tmp*"))
            {
                cancellation.ThrowIfCancellationRequested();
                var match = AdaptiveTemporary.Match(candidate.Name);
                if (match.Success && (candidate.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    int.TryParse(match.Groups["owner"].Value, out var owner) && CanCleanOwner(owner))
                    TryDelete(candidate.FullName);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A locked temporary file has no effect on the playable recordings.
        }
    }

    private static bool CanCleanOwner(int owner)
    {
        if (owner == Environment.ProcessId)
            return false;
        try
        {
            using var process = Process.GetProcessById(owner);
            return process.HasExited;
        }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private IReadOnlyList<(BaseVoiceLine Line, string Path, string SupersededStarter, string RetiredAdaptive)>
        ReadAdaptiveIndex(string key, CancellationToken cancellation)
    {
        var directory = Path.Combine(root, key);
        var recordings = new List<(BaseVoiceLine, string, string, string)>();
        string[] indexes;
        try
        {
            indexes = Directory.GetFiles(directory, "*" + AdaptiveSuffix);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return recordings;
        }
        foreach (var index in indexes)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var input = File.OpenRead(index);
                if (input.Length > 8192)
                    continue;
                using var metadata = JsonDocument.Parse(input);
                var line = metadata.RootElement.Deserialize<BaseVoiceLine>();
                if (string.IsNullOrWhiteSpace(line.Text) || string.IsNullOrWhiteSpace(line.Direction) ||
                    string.IsNullOrWhiteSpace(line.Position) || !line.Delivery.IsValid ||
                    !Enum.IsDefined(typeof(CommentaryScene), line.Scene))
                    continue;
                var path = LinePath(directory, line);
                if (string.Equals(path + AdaptiveSuffix, index, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    string ReadString(string name) => metadata.RootElement.TryGetProperty(name, out var stored) &&
                        stored.ValueKind == JsonValueKind.String ? stored.GetString() : null;
                    recordings.Add((line, path, ReadString("SupersededStarter"), ReadString("RetiredAdaptive")));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                // The starter library and other valid adaptive recordings are still usable.
            }
        }
        return recordings;
    }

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
        if (Read(path, line) is { } audio)
            return FromFile(path, audio, line.Text);
        if (!boundedNames || line.Delivery != NameVoiceLibrary.PlayerDelivery ||
            line.Position?.StartsWith("names/player/", StringComparison.Ordinal) != true)
            return null;
        var legacy = LinePath(directory, line with { Delivery = default });
        return Read(legacy, line) is { } previous ? FromFile(legacy, previous, line.Text) : null;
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
        var rejected = false;
        foreach (var item in missing)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                if (!boundedNames)
                    EnsureGeneralCapacity(Path.GetFullPath(item.Path), 46);
                var bytes = await SynthesizeWithRetry(item.Line, synthesize, cancellation).ConfigureAwait(false);
                var audio = await CheckGenerated(bytes, item.Line, cancellation).ConfigureAwait(false);
                if (!boundedNames)
                    EnsureGeneralCapacity(Path.GetFullPath(item.Path), bytes.LongLength);
                Directory.CreateDirectory(directory);
                await Store(item.Path, bytes, cancellation).ConfigureAwait(false);
                publish?.Invoke(item.Line, FromFile(item.Path, audio, item.Line.Text));
            }
            catch (VoiceServiceException failure) when (failure.Failure == VoiceServiceFailure.InvalidAudio)
            {
                rejected = true;
                continue;
            }
            catch (VoiceServiceException failure)
            {
                return Finish(failure.Failure);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Finish(VoiceServiceFailure.Storage);
            }
            ready++;
            report?.Invoke(new BaseVoiceProgress(ready, lines.Count, Generated: ready - reused));
        }
        return rejected ? Finish(VoiceServiceFailure.InvalidAudio) :
            new BaseVoiceProgress(ready, lines.Count, Generated: ready - reused);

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
            cancellation.ThrowIfCancellationRequested();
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

    private Recording FromFile(string path, WavePcm audio, string text) =>
        new(Path.GetFileName(path), audio, boundedNames ? path : null, text: text);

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

    private async Task<WavePcm> CheckGenerated(byte[] bytes, BaseVoiceLine line, CancellationToken cancellation)
    {
        using var stream = new MemoryStream(bytes ?? Array.Empty<byte>(), writable: false);
        WavePcm audio;
        try
        {
            audio = WavePcm.Read(stream);
        }
        catch (InvalidDataException error)
        {
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio, error.Message);
        }
        if (VoiceAudioQuality.Rejection(audio, line) is { } reason)
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio, reason);
        if (verifyTranscript != null)
            await verifyTranscript(bytes, line, cancellation).ConfigureAwait(false);
        return audio;
    }

    private static WavePcm Read(string path, BaseVoiceLine line)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var audio = WavePcm.Read(stream);
            return VoiceAudioQuality.Rejection(audio, line) == null ? audio : null;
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
        {
            if (!line.IsFixedFragment)
                input += "\n" + BaseVoiceLine.CommentaryBackground;
            input += "\n" + line.Direction + "\n" + JsonSerializer.Serialize(line.Delivery, DeliveryFormat);
        }
        return Path.Combine(directory, RecordingCatalog.DefaultPosition(line.Scene) + "-" + Hash(input) + ".wav");
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
