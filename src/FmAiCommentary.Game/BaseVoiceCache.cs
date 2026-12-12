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
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string OriginalText { get; init; } = null;
    // Set only on the transient copy sent to the synthesizer, never on a library draft.
    internal PromptSettings SpeechSettings { get; init; } = null;
    internal Guid? WritingRequest { get; init; } = null;
    internal static bool IsLegacyPosition(string position) => position != null &&
        (position.StartsWith("names/", StringComparison.OrdinalIgnoreCase) ||
         position.StartsWith("named-fragments/", StringComparison.OrdinalIgnoreCase) ||
         position.Equals("varreview/consulting", StringComparison.OrdinalIgnoreCase));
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
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize = null, bool includeAdaptive = false,
        string legacyVoiceKey = null)
    {
        Completion = Task.Run(async () =>
        {
            var token = stop.Token;
            try
            {
                var found = new HashSet<string>(StringComparer.Ordinal);
                if (includeAdaptive)
                    foreach (var item in cache.ReadAdaptive(voiceSignature, token))
                    {
                        found.Add(item.Line.Position);
                        recordings.Enqueue(item);
                    }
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
                    found.Add(scene.Position);
                    ready++;
                }, token);
                if (includeAdaptive)
                    cache.ReadLegacyStarters(BaseVoiceCache.VoiceKey(voiceSignature), legacyVoiceKey, found.Contains,
                        (line, recording) =>
                        {
                            recordings.Enqueue((line, recording));
                            found.Add(line.Position);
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
internal sealed record RecordedPrompt(string Version, string Instruction, VoiceDelivery Delivery,
    Guid? Request = null, Guid? WritingRequest = null);
internal sealed record PreparedAdaptiveAudio(BaseVoiceLine Line, byte[] Bytes, WavePcm Audio, RecordedPrompt Prompt = null);

internal sealed class BaseVoiceCache
{
    private const string AdaptiveSuffix = ".adaptive.json";
    private const string PromptSuffix = ".prompt.json";
    private static readonly Regex AdaptiveTemporary = new(
        @"\A[a-z0-9]+-[0-9a-f]{64}\.wav\.adaptive-(?<owner>[0-9]+)-[0-9a-f]{32}\.tmp(?:\.json)?\z",
        RegexOptions.CultureInvariant);
    private const int MaxAttempts = 3;
    private static readonly JsonSerializerOptions DeliveryFormat = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string root;
    private readonly PromptSettingsFile prompts;
    private readonly Action<string> reportWriting;
    private readonly TimeSpan retryDelay;
    private readonly SemaphoreSlim prepareGate = new(1);
    private readonly SemaphoreSlim calloutGate = new(1);
    private readonly Func<byte[], BaseVoiceLine, CancellationToken, Task> verifyTranscript;
    private long generalCapacity = PluginConfiguration.DefaultVoiceLibraryCapacityMb * 1_000_000L;

    internal BaseVoiceCache(string root, TimeSpan? retryDelay = null,
        Func<byte[], BaseVoiceLine, CancellationToken, Task> verifyTranscript = null, PromptSettingsFile prompts = null,
        Action<string> reportWriting = null)
    {
        this.reportWriting = reportWriting;
        this.prompts = prompts;
        this.root = root;
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(1);
        this.verifyTranscript = verifyTranscript;
    }

    internal void ReportDuplicate(BaseVoiceLine line, string reason)
    {
        if (MatchDiagnostics.Current is { } job)
            job.Writing(new { request = line.WritingRequest, line.Position, stage = "重复", reason });
        else
            reportWriting?.Invoke($"写词诊断：请求 {line.WritingRequest}，位置 {line.Position}，重复，{reason}");
    }

    internal void SetGeneralCapacity(long bytes) => Interlocked.Exchange(ref generalCapacity, bytes);

    internal void EnsureAdaptiveCapacity(string signature, string position, string retired) =>
        EnsureGeneralCapacity(FindRetirableAdaptive(signature, position, retired), 46);

    internal void EnsureRebuildSupplementCapacity(string signature, BaseVoiceLine line)
    {
        var path = LinePath(VoiceDirectory(signature), line);
        if (File.Exists(path))
        {
            if (!CanRemoveAdaptive(path))
                throw new VoiceServiceException(VoiceServiceFailure.Capacity);
            using var writableAudio = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        EnsureGeneralCapacity(path, 46);
    }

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
        bool includeLegacy = false, string readyVoiceKey = null, string legacyVoiceKey = null)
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
                ReadLegacyStarters(key, legacyVoiceKey, catalog.HasRecordingAt,
                    (line, recording) => catalog.Add(line.Scene, recording, line.Position), default);
            var starterComplete = catalog.Count == lines.Count;
            foreach (var (line, recording) in ReadAdaptiveByKey(key, default))
                catalog.Add(line.Scene, recording, line.Position);
            if (includeLegacy)
                starterComplete = StarterDrafts.Positions.All(slot => catalog.HasRecordingAt(slot.Position));
            return (key, catalog, starterComplete);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal void ReadLegacyStarters(string key, string legacyVoiceKey, Func<string, bool> available,
        Action<BaseVoiceLine, Recording> add, CancellationToken token)
    {
        ReadLegacyStarterDirectory(key, available, add, token);
        if (legacyVoiceKey != null && legacyVoiceKey != key && Regex.IsMatch(legacyVoiceKey, "\\A[0-9a-f]{64}\\z"))
            ReadLegacyStarterDirectory(legacyVoiceKey, available, add, token);
    }

    private void ReadLegacyStarterDirectory(string key, Func<string, bool> available,
        Action<BaseVoiceLine, Recording> add, CancellationToken token)
    {
        var directory = Path.Combine(root, key);
        if (!Directory.Exists(directory))
            return;
        foreach (var slot in StarterDrafts.Positions)
        {
            token.ThrowIfCancellationRequested();
            if (slot.LegacyFile == null || available(slot.Position))
                continue;
            var line = new BaseVoiceLine(slot.Scene, "", slot.Position);
            var path = Path.Combine(directory, slot.LegacyFile);
            if (Read(path) is { } audio)
                add(line, FromFile(path, audio, line));
        }
    }

    internal void ReadAvailable(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadAvailableByKey(VoiceKey(voiceSignature), lines, read, cancellation);

    internal void ReadAvailableByKey(string key, IReadOnlyList<BaseVoiceLine> lines,
        Action<BaseVoiceLine, Recording> read, CancellationToken cancellation = default) =>
        ReadDirectory(Path.Combine(root, key), lines, read, cancellation);

    internal bool HasPreparedStarters(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines, string legacyKey)
        => CountReusableStarters(voiceSignature, lines, legacyKey) == StarterDrafts.OrdinaryCount;

    internal int CountReusableStarters(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines, string legacyKey)
        => ReusableStarterPositions(voiceSignature, lines, legacyKey).Count;

    internal HashSet<string> ReusableStarterPositions(string voiceSignature, IReadOnlyList<BaseVoiceLine> lines, string legacyKey)
    {
        var positions = new HashSet<string>();
        var key = VoiceKey(voiceSignature);
        ReadAvailableByKey(key, lines, (line, _) => positions.Add(line.Position));
        ReadLegacyStarters(key, legacyKey, positions.Contains, (line, _) => positions.Add(line.Position), default);
        var missing = StarterDrafts.Positions.Where(slot => !positions.Contains(slot.Position)).Select(slot => slot.Position).ToHashSet();
        if (missing.Count != 0)
        {
            foreach (var item in ReadAdaptiveIndex(key, default))
                if (missing.Contains(item.Line.Position) && Read(item.Path) != null)
                {
                    positions.Add(item.Line.Position);
                    missing.Remove(item.Line.Position);
                }
        }
        return positions;
    }

    internal async Task<Recording> PrepareCallout(string signature, MatchPlayer player, Guid career,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken token)
    {
        var directory = VoiceDirectory("player-callout\n" + signature);
        var text = player.Name.TrimEnd('！', '!') + "！";
        string FileFor(PromptSettings.CalloutSettings options)
        {
            var id = Hash(JsonSerializer.Serialize(new { player.Id, Save = player.KnownRealPlayer ? (Guid?)null : career,
                text, signature, options.提示词, options.语速, options.音量 }));
            return Path.Combine(directory, "player-" + id + ".wav");
        }

        token.ThrowIfCancellationRequested();
        var existing = FileFor((prompts?.Read() ?? PromptSettings.Defaults).球员点名);
        if (Read(existing) is { } ready) return new Recording(Path.GetFileName(existing), ready, text: text) { Prompt = ReadPrompt(existing) };
        // Only missing clips queue for synthesis. Recheck both the settings and the cache after waiting.
        await calloutGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var settings = prompts?.Read() ?? PromptSettings.Defaults;
            var name = settings.球员点名;
            var delivery = new VoiceDelivery(name.语速, name.音量);
            var path = FileFor(name);
            if (Read(path) is { } cached) return new Recording(Path.GetFileName(path), cached, text: text) { Prompt = ReadPrompt(path) };
            EnsureGeneralCapacity(path, 46);
            var line = new BaseVoiceLine(default, text, "player-callout", name.提示词, delivery) { SpeechSettings = settings };
            var bytes = await SynthesizeWithRetry(line, synthesize, token).ConfigureAwait(false);
            var audio = await CheckGenerated(bytes, line, token).ConfigureAwait(false);
            var prepared = new PreparedAdaptiveAudio(line, bytes, audio,
                new RecordedPrompt(settings.Version, name.提示词, delivery, MatchDiagnostics.Current?.LastRequest));
            await prepareGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                EnsureGeneralCapacity(path, bytes.LongLength);
                Directory.CreateDirectory(directory);
                await StoreStarter(path, prepared, token).ConfigureAwait(false);
                return new Recording(Path.GetFileName(path), audio, text: text) { Prompt = prepared.Prompt };
            }
            finally { prepareGate.Release(); }
        }
        finally { calloutGate.Release(); }
    }

    internal async Task<PreparedAdaptiveAudio> PrepareAdaptiveAudio(BaseVoiceLine line,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken cancellation)
    {
        var settings = prompts?.Read();
        var bytes = await SynthesizeWithRetry(line with { SpeechSettings = settings }, synthesize, cancellation).ConfigureAwait(false);
        var audio = await CheckGenerated(bytes, line, cancellation).ConfigureAwait(false);
        return new PreparedAdaptiveAudio(line, bytes, audio, settings == null ? null :
            new RecordedPrompt(settings.Version, settings.SpeechInstruction(line.Direction), line.Delivery,
                MatchDiagnostics.Current?.LastRequest, line.WritingRequest));
    }

    internal Recording TryCommitAdaptive(string voiceSignature, PreparedAdaptiveAudio prepared, string retired,
        CancellationToken cancellation, string supersededStarter = null, bool repairInvalid = false)
    {
        if (!prepareGate.Wait(0, cancellation))
            return null;
        try
        {
            var line = prepared.Line;
            var directory = VoiceDirectory(voiceSignature);
            var path = LinePath(directory, line);
            var oldPath = FindRetirableAdaptive(voiceSignature, line.Position, retired);
            var replace = File.Exists(path);
            if (replace && (!repairInvalid || Read(path) != null || !CanRemoveAdaptive(path)))
            {
                ReportDuplicate(line, "发布时通用录音文件已存在");
                throw new InvalidDataException("通用录音文件已存在。");
            }
            EnsureGeneralCapacity(replace ? path : oldPath, prepared.Bytes.LongLength);
            Directory.CreateDirectory(directory);
            var index = path + AdaptiveSuffix;
            var prior = repairInvalid ? ReadAdaptiveIndex(VoiceKey(voiceSignature), cancellation, includeMissing: true)
                .FirstOrDefault(entry => entry.Path == path) : default;
            var previousIndex = prior.Path != null ? File.ReadAllBytes(index) : null;
            var temporary = path + ".adaptive-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N") + ".tmp";
            var indexed = false;
            var promptInstalled = false;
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
                    {
                        metadata["RetiredAdaptive"] = Path.GetFileName(oldPath);
                        var ancestors = ReadRetiredHistory(oldPath);
                        if (ancestors.Length > 0) metadata["RetiredAdaptiveHistory"] = JsonSerializer.SerializeToNode(ancestors);
                    }
                    if (prior.Path != null)
                    {
                        if (prior.RetiredAdaptive != null)
                            metadata["RetiredAdaptive"] = prior.RetiredAdaptive;
                        var history = ReadRetiredHistory(path);
                        if (history.Length > 0)
                            metadata["RetiredAdaptiveHistory"] = JsonSerializer.SerializeToNode(history);
                    }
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
                // Keep unbounded prompt text out of the size-limited recording index.
                if (prepared.Prompt != null)
                {
                    var pendingPrompt = temporary + ".json";
                    try
                    {
                        using (var file = new FileStream(pendingPrompt, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            JsonSerializer.Serialize(file, prepared.Prompt);
                        File.Move(pendingPrompt, path + PromptSuffix, overwrite: true);
                        promptInstalled = true;
                    }
                    finally { TryDelete(pendingPrompt); }
                }
                File.Move(temporary, path, overwrite: replace);
                installed = true;
                if (oldPath != null)
                    File.Delete(oldPath);
            }
            catch
            {
                if (installed)
                    TryDelete(path);
                if (promptInstalled)
                    TryDelete(path + PromptSuffix);
                if (indexed)
                {
                    if (previousIndex == null) TryDelete(index);
                    else File.WriteAllBytes(index, previousIndex);
                }
                throw;
            }
            finally { TryDelete(temporary); }
            if (oldPath != null)
            {
                TryDelete(oldPath + AdaptiveSuffix);
                TryDelete(oldPath + PromptSuffix);
            }
            return new Recording(Path.GetFileName(path), prepared.Audio, adaptive: true,
                supersededStarter: supersededStarter, text: prepared.Line.Text, originalText: prepared.Line.OriginalText) { Prompt = prepared.Prompt };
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

    internal RebuildRecording[] ReadRebuildSources(string key)
    {
        if (key == null) return Array.Empty<RebuildRecording>();
        prepareGate.Wait();
        try
        {
            var entries = ReadAdaptiveIndex(key, default).Where(entry => Read(entry.Path) != null).ToArray();
            var retired = entries.Where(entry => entry.RetiredAdaptive != null)
                .Select(entry => (entry.Line.Position, entry.RetiredAdaptive)).ToHashSet();
            return entries.Where(entry => !retired.Contains((entry.Line.Position, Path.GetFileName(entry.Path))))
                .Select(entry => new RebuildRecording(entry.Line, entry.SupersededStarter != null)).ToArray();
        }
        finally
        {
            prepareGate.Release();
        }
    }

    internal HashSet<BaseVoiceLine> ReusableRebuildSupplements(string signature, IReadOnlyCollection<BaseVoiceLine> expected)
    {
        if (expected.Count == 0) return new HashSet<BaseVoiceLine>();
        var key = VoiceKey(signature);
        prepareGate.Wait();
        try
        {
            var entries = RebuildSupplementIndices(key);
            var covered = entries.Where(entry => Read(entry.Path) != null).Select(entry => entry.Line).ToHashSet();
            var replacements = entries.SelectMany(entry => ReadRetiredHistory(entry.Path)
                .Select(file => (entry.Line.Position, file))).ToHashSet();
            var directory = VoiceDirectory(signature);
            return expected.Where(line => covered.Contains(line) ||
                replacements.Contains((line.Position, Path.GetFileName(LinePath(directory, line))))).ToHashSet();
        }
        finally
        {
            prepareGate.Release();
        }
    }

    internal RebuildRecording[] ReadKnownSupplements(string signature)
    {
        var key = VoiceKey(signature);
        prepareGate.Wait();
        try
        {
            var entries = RebuildSupplementIndices(key);
            var retired = entries.SelectMany(entry => ReadRetiredHistory(entry.Path)
                .Select(file => (entry.Line.Position, file))).ToHashSet();
            return entries.Where(entry => !retired.Contains((entry.Line.Position, Path.GetFileName(entry.Path))))
                .Select(entry => new RebuildRecording(entry.Line, entry.SupersededStarter != null)).ToArray();
        }
        finally
        {
            prepareGate.Release();
        }
    }

    private (BaseVoiceLine Line, string Path, string SupersededStarter, string RetiredAdaptive)[] RebuildSupplementIndices(string key)
    {
        var entries = ReadAdaptiveIndex(key, default, includeMissing: true);
        var playable = entries.Where(entry => Read(entry.Path) != null)
            .Select(entry => (entry.Line.Position, Path.GetFileName(entry.Path))).ToHashSet();
        // An interrupted rotation can leave the new index on disk before its audio is installed.
        return entries.Where(entry => entry.RetiredAdaptive == null ||
            playable.Contains((entry.Line.Position, Path.GetFileName(entry.Path))) ||
            !playable.Contains((entry.Line.Position, entry.RetiredAdaptive))).ToArray();
    }

    internal bool RestoreRebuildSupplementIndex(string signature, BaseVoiceLine line, string superseded)
    {
        var directory = VoiceDirectory(signature);
        var path = LinePath(directory, line);
        if (!File.Exists(path)) return false;
        prepareGate.Wait();
        try
        {
            if (Read(path) == null) return false;
            var index = path + AdaptiveSuffix;
            if (ReadAdaptiveIndex(VoiceKey(signature), default).Any(entry => entry.Path == path)) return true;
            var metadata = JsonSerializer.SerializeToNode(line).AsObject();
            if (superseded != null) metadata["SupersededStarter"] = superseded;
            StarterDrafts.Write(index, metadata);
            return true;
        }
        finally
        {
            prepareGate.Release();
        }
    }

    private static string[] ReadRetiredHistory(string path)
    {
        try
        {
            using var input = File.OpenRead(path + AdaptiveSuffix);
            using var metadata = JsonDocument.Parse(input);
            var root = metadata.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Array.Empty<string>();
            var ancestors = root.TryGetProperty("RetiredAdaptiveHistory", out var history)
                ? history.Deserialize<string[]>() ?? Array.Empty<string>() : Array.Empty<string>();
            return root.TryGetProperty("RetiredAdaptive", out var previous) && previous.ValueKind == JsonValueKind.String
                ? ancestors.Append(previous.GetString()).Distinct(StringComparer.Ordinal).ToArray() : ancestors;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return Array.Empty<string>(); }
    }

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
            var decoded = index.Select(item => (Index: item, Audio: Read(item.Path))).ToArray();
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
                    TryDelete(discard + PromptSuffix);
                    removed.Add(discard);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Both versions can still be read if the old file cannot be reclaimed yet.
                }
            }
            return decoded.Where(item => item.Audio != null && !removed.Contains(item.Index.Path)).Select(item => (item.Index.Line,
                new Recording(Path.GetFileName(item.Index.Path), item.Audio, adaptive: true,
                    supersededStarter: item.Index.SupersededStarter, text: item.Index.Line.Text,
                    originalText: item.Index.Line.OriginalText) { Prompt = ReadPrompt(item.Index.Path) })).ToArray();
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
        ReadAdaptiveIndex(string key, CancellationToken cancellation, bool includeMissing = false)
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
                if (string.IsNullOrWhiteSpace(line.Text) || line.Text.Contains('{') || line.Text.Contains('}') ||
                    string.IsNullOrWhiteSpace(line.Direction) ||
                    string.IsNullOrWhiteSpace(line.Position) || BaseVoiceLine.IsLegacyPosition(line.Position) || !line.Delivery.IsValid ||
                    !Enum.IsDefined(typeof(CommentaryScene), line.Scene))
                    continue;
                var path = LinePath(directory, line);
                if (string.Equals(path + AdaptiveSuffix, index, StringComparison.OrdinalIgnoreCase) &&
                    (includeMissing || File.Exists(path)))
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
        return Read(path) is { } audio ? FromFile(path, audio, line) : null;
    }

    internal string RebuildStarterFileName(string signature, BaseVoiceLine line) =>
        Path.GetFileName(LinePath(VoiceDirectory(signature), line));

    internal async Task<string> PrepareRebuildStarter(string signature, BaseVoiceLine line,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken token)
    {
        var directory = VoiceDirectory(signature);
        var path = LinePath(directory, line);
        if (ReadExisting(directory, line) != null) return Path.GetFileName(path);
        EnsureGeneralCapacity(path, 46);
        var prepared = await PrepareAdaptiveAudio(line, synthesize, token).ConfigureAwait(false);
        await prepareGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            EnsureGeneralCapacity(path, prepared.Bytes.LongLength);
            Directory.CreateDirectory(directory);
            await StoreStarter(path, prepared, token).ConfigureAwait(false);
            return Path.GetFileName(path);
        }
        finally
        {
            prepareGate.Release();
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
                EnsureGeneralCapacity(Path.GetFullPath(item.Path), 46);
                var prepared = await PrepareAdaptiveAudio(item.Line, synthesize, cancellation).ConfigureAwait(false);
                EnsureGeneralCapacity(Path.GetFullPath(item.Path), prepared.Bytes.LongLength);
                Directory.CreateDirectory(directory);
                await StoreStarter(item.Path, prepared, cancellation).ConfigureAwait(false);
                publish?.Invoke(item.Line, FromFile(item.Path, prepared.Audio, item.Line));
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

    private static RecordedPrompt ReadPrompt(string path)
    {
        try
        {
            return File.Exists(path + PromptSuffix)
                ? JsonSerializer.Deserialize<RecordedPrompt>(File.ReadAllBytes(path + PromptSuffix)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private Recording FromFile(string path, WavePcm audio, BaseVoiceLine line) =>
        new(Path.GetFileName(path), audio, text: line.Text, originalText: line.OriginalText) { Prompt = ReadPrompt(path) };

    private async Task StoreStarter(string path, PreparedAdaptiveAudio prepared, CancellationToken cancellation)
    {
        if (prepared.Prompt != null)
            await Store(path + PromptSuffix, JsonSerializer.SerializeToUtf8Bytes(prepared.Prompt), cancellation).ConfigureAwait(false);
        try
        {
            await Store(path, prepared.Bytes, cancellation).ConfigureAwait(false);
        }
        catch
        {
            if (prepared.Prompt != null) TryDelete(path + PromptSuffix);
            throw;
        }
    }

    private async Task Store(string path, byte[] bytes, CancellationToken cancellation)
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
        if (VoiceAudioQuality.Rejection(audio) is { } reason)
            throw new VoiceServiceException(VoiceServiceFailure.InvalidAudio, reason);
        if (verifyTranscript != null)
            await verifyTranscript(bytes, line, cancellation).ConfigureAwait(false);
        return audio;
    }

    private static WavePcm Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var audio = WavePcm.Read(stream);
            return VoiceAudioQuality.Rejection(audio) == null ? audio : null;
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
        // Keep the original lookup key across prompt edits. Only the recording metadata describes the actual request.
        var input = line.Position == null ? line.Text : line.Position + "\n" + line.Text;
        if (!string.IsNullOrEmpty(line.Direction) || line.Delivery != default)
            input += "\n" + BaseVoiceLine.CommentaryBackground + "\n" + line.Direction + "\n" +
                JsonSerializer.Serialize(line.Delivery, DeliveryFormat);
        return Path.Combine(directory, RecordingCatalog.DefaultPosition(line.Scene) + "-" + Hash(input) + ".wav");
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
