using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record RebuildRecording(BaseVoiceLine Line, bool ReplacesStarter);

internal sealed record VoiceRebuildPlan(string Key, string Style, string Writer, string Voice, RebuildRecording[] Additional)
{
    internal static VoiceRebuildPlan Create(string style, ModelChoice writer, ModelChoice voice, RebuildRecording[] additional,
        string existingKey = null) =>
        new(existingKey ?? BaseVoiceCache.VoiceKey(Guid.NewGuid().ToString("N")), style.Trim(), WriterIdentity(writer), VoiceIdentity(voice), additional);

    internal bool Matches(ModelChoice writer, ModelChoice voice) =>
        HasServices(writer, voice) && Writer == WriterIdentity(writer) && Voice == VoiceIdentity(voice);

    internal VoiceRebuildPlan UpgradeServiceIdentity(ModelChoice writer, ModelChoice voice)
    {
        if (!HasServices(writer, voice) ||
            Writer != BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] { writer.Endpoint, writer.Model, writer.ApiType, writer.ApiKey })) ||
            Voice != BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] { voice.VoiceSignature, voice.ApiKey })))
            return this;
        return this with { Writer = WriterIdentity(writer), Voice = VoiceIdentity(voice) };
    }

    internal static bool HasServices(ModelChoice writer, ModelChoice voice) =>
        writer is { Endpoint.Length: > 0, Model.Length: > 0 } &&
        (writer.ApiType != ModelChoice.AnthropicMessages || !string.IsNullOrWhiteSpace(writer.ApiKey)) &&
        voice is { Voice.Length: > 0 } && !string.IsNullOrWhiteSpace(voice.ApiKey);

    private static string WriterIdentity(ModelChoice writer) => BaseVoiceCache.VoiceKey(
        JsonSerializer.Serialize(new[] { writer.Endpoint, writer.Model, writer.ApiType }));

    private static string VoiceIdentity(ModelChoice voice) => BaseVoiceCache.VoiceKey(voice.VoiceSignature);
}

internal sealed record VoiceLibraryMatch(string Key, RebuildRecording[] Additional, bool Complete);

internal static class VoiceLibraryReuse
{
    private const string Metadata = "recording-library.json";
    private const string AdditionalDrafts = "rebuild-additional.json";
    private sealed record Library(string Style, RebuildRecording[] Additional);

    internal static string EffectiveStyle(string style) =>
        string.IsNullOrWhiteSpace(style) ? PluginConfiguration.DefaultStyle.Trim() : style.Trim();

    internal static void Remember(string root, string key, string style, RebuildRecording[] additional = null)
    {
        if (!ValidKey(key)) return;
        var path = Path.Combine(root, key, Metadata);
        if (File.Exists(path)) return;
        StarterDrafts.Write(path, new Library(EffectiveStyle(style), additional));
    }

    internal static VoiceLibraryMatch Find(string root, BaseVoiceCache cache, ModelChoice writer, ModelChoice voice,
        string style, ReadyStarterProfile current, ReadyStarterProfile lastReady)
    {
        if (string.IsNullOrWhiteSpace(voice?.Voice)) return null;
        var effectiveStyle = EffectiveStyle(style);
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        if (current != null && EffectiveStyle(current.Style) == effectiveStyle) candidates.Add(current.DraftKey);
        if (lastReady?.Style != null && EffectiveStyle(lastReady.Style) == effectiveStyle) candidates.Add(lastReady.DraftKey);
        if (writer != null)
        {
            candidates.Add(StarterDrafts.ProfileKey(writer, effectiveStyle));
            if (effectiveStyle == EffectiveStyle(null)) candidates.Add(StarterDrafts.ProfileKey(writer, ""));
        }
        if (Directory.Exists(root))
            foreach (var dir in Directory.GetDirectories(root).OrderBy(path => path, StringComparer.Ordinal))
            {
                var key = Path.GetFileName(dir);
                if (ValidKey(key) && ReadLibrary(dir)?.Style == effectiveStyle) candidates.Add(key);
            }
        VoiceLibraryMatch partial = null;
        var partialScore = -1;
        foreach (var key in candidates.Where(ValidKey))
        {
            var directory = Path.Combine(root, key);
            if (!Directory.Exists(directory)) continue;
            var metadata = ReadLibrary(directory);
            if (metadata != null && metadata.Style != effectiveStyle) continue;
            var drafts = new StarterDrafts(root, key);
            var signature = StarterDrafts.VoiceSignature(voice.VoiceSignature, key);
            var voiceKey = BaseVoiceCache.VoiceKey(signature);
            var legacy = effectiveStyle == EffectiveStyle(null) ? StarterDrafts.LegacyVoiceKey(voice.VoiceSignature, "") : null;
            var existingSupplements = cache.ReadRebuildSources(voiceKey);
            var generatedPath = Path.Combine(directory, AdditionalDrafts);
            var generated = File.Exists(generatedPath) ? Read<BaseVoiceLine[]>(generatedPath) : Array.Empty<BaseVoiceLine>();
            if (generated == null)
                throw new InvalidDataException("已有补录文稿暂时无法核对。");
            var additional = metadata?.Additional ?? generated.Select(line =>
                new RebuildRecording(line, existingSupplements.Any(item => item.Line == line && item.ReplacesStarter))).ToArray();
            if (generated.Length > additional.Length) continue;
            var missingSupplements = generated.Length - cache.ReusableRebuildSupplements(signature, generated).Count;
            var complete = generated.Length == additional.Length &&
                missingSupplements == 0 && cache.HasPreparedStarters(signature, drafts.Ordinary, legacy);
            if (complete) return new VoiceLibraryMatch(key, additional, true);
            // Prefer intact audio over a draft-only library for the same style.
            var available = cache.CountReusableStarters(signature, drafts.Ordinary, legacy);
            if (drafts.Words == 0 && available == 0 && generated.Length == 0 && metadata == null) continue;
            var score = available * 2 + generated.Length - missingSupplements + drafts.Words;
            if (score > partialScore)
            {
                partialScore = score;
                partial = new VoiceLibraryMatch(key, additional, false);
            }
        }
        return partial;
    }

    private static Library ReadLibrary(string dir) => Read<Library>(Path.Combine(dir, Metadata));
    private static bool ValidKey(string key) => key?.Length == 64 && key.All(Uri.IsHexDigit);

    private static T Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}

internal static class VoiceRebuildRun
{
    internal static async Task PrepareAsync(VoiceRebuildPlan plan, string starterDirectory, BaseVoiceCache cache,
        ModelChoice voice, Func<AdaptiveWritingTask[], CancellationToken, Task<BaseVoiceLine[][]>> write,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken token)
    {
        VoiceLibraryReuse.Remember(starterDirectory, plan.Key, plan.Style, plan.Additional);
        var drafts = new StarterDrafts(starterDirectory, plan.Key);
        var signature = StarterDrafts.VoiceSignature(voice.VoiceSignature, plan.Key);
        var legacy = VoiceLibraryReuse.EffectiveStyle(plan.Style) == VoiceLibraryReuse.EffectiveStyle(null)
            ? StarterDrafts.LegacyVoiceKey(voice.VoiceSignature, "") : null;
        var reusable = cache.ReusableStarterPositions(signature, drafts.Ordinary, legacy);
        while (drafts.Next(recorded: reusable) is { Length: > 0 } tasks)
        {
            token.ThrowIfCancellationRequested();
            if (drafts.Publish(tasks, await write(tasks, token).ConfigureAwait(false)) == 0)
                throw new InvalidDataException("没有收到可用的打底文稿。");
        }
        var starters = drafts.Ordinary;
        var starterFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in starters)
        {
            token.ThrowIfCancellationRequested();
            if (!reusable.Contains(line.Position))
                await cache.PrepareRebuildStarter(signature, line, synthesize, token).ConfigureAwait(false);
            starterFiles.Add(line.Position, cache.RebuildStarterFileName(signature, line));
        }

        var file = Path.Combine(starterDirectory, plan.Key, "rebuild-additional.json");
        var additional = File.Exists(file) ? JsonSerializer.Deserialize<List<BaseVoiceLine>>(File.ReadAllBytes(file)) : new();
        if (additional == null || additional.Count > plan.Additional.Length) throw new InvalidDataException("重录文稿记录无效。");
        while (additional.Count < plan.Additional.Length)
        {
            token.ThrowIfCancellationRequested();
            var source = plan.Additional[additional.Count].Line;
            var oldLines = plan.Additional.Select(item => item.Line).Concat(additional).Concat(starters)
                .Where(line => line.Position == source.Position)
                .Select(line => line.Text).ToArray();
            var output = await write(new[] { new AdaptiveWritingTask(source.Scene, source.Position, 1, oldLines) }, token)
                .ConfigureAwait(false);
            if (output.Length != 1 || output[0].Length != 1 ||
                starters.Contains(output[0][0]) || additional.Contains(output[0][0]))
                throw new InvalidDataException("没有收到可用的补录文稿。");
            additional.Add(output[0][0]);
            StarterDrafts.Write(file, additional);
        }
        var recorded = cache.ReusableRebuildSupplements(signature, additional);
        for (int i = 0; i < additional.Count; i++)
        {
            var line = additional[i];
            if (recorded.Contains(line)) continue;
            cache.EnsureAdaptiveCapacity(signature, line.Position, retired: null);
            var prepared = await cache.PrepareAdaptiveAudio(line, synthesize, token).ConfigureAwait(false);
            var superseded = plan.Additional[i].ReplacesStarter ? starterFiles.GetValueOrDefault(line.Position) : null;
            while (cache.TryCommitAdaptive(signature, prepared, retired: null, cancellation: token,
                supersededStarter: superseded, repairInvalid: true) == null)
                await Task.Delay(75, token).ConfigureAwait(false);
            recorded.Add(line);
        }
    }
}
