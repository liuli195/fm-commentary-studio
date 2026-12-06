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
    internal static VoiceRebuildPlan Create(string style, ModelChoice writer, ModelChoice voice, RebuildRecording[] additional) =>
        new(BaseVoiceCache.VoiceKey(Guid.NewGuid().ToString("N")), style.Trim(), WriterIdentity(writer), VoiceIdentity(voice), additional);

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

internal static class VoiceRebuildRun
{
    internal static async Task PrepareAsync(VoiceRebuildPlan plan, string starterDirectory, BaseVoiceCache cache,
        ModelChoice voice, Func<AdaptiveWritingTask[], CancellationToken, Task<BaseVoiceLine[][]>> write,
        Func<BaseVoiceLine, CancellationToken, Task<byte[]>> synthesize, CancellationToken token)
    {
        var drafts = new StarterDrafts(starterDirectory, plan.Key);
        while (drafts.Next() is { Length: > 0 } tasks)
        {
            token.ThrowIfCancellationRequested();
            if (drafts.Publish(tasks, await write(tasks, token).ConfigureAwait(false)) == 0)
                throw new InvalidDataException("没有收到可用的打底文稿。");
        }
        var signature = StarterDrafts.VoiceSignature(voice.VoiceSignature, plan.Key);
        var starters = drafts.Ordinary;
        var starterFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in starters)
        {
            token.ThrowIfCancellationRequested();
            starterFiles.Add(line.Position, await cache.PrepareRebuildStarter(signature, line, synthesize, token).ConfigureAwait(false));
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
        var recorded = cache.ReadAdaptive(signature, token).Select(item => item.Line).ToHashSet();
        for (int i = 0; i < additional.Count; i++)
        {
            var line = additional[i];
            if (recorded.Contains(line)) continue;
            cache.EnsureAdaptiveCapacity(signature, line.Position, retired: null);
            var prepared = await cache.PrepareAdaptiveAudio(line, synthesize, token).ConfigureAwait(false);
            var superseded = plan.Additional[i].ReplacesStarter ? starterFiles.GetValueOrDefault(line.Position) : null;
            while (cache.TryCommitAdaptive(signature, prepared, retired: null, cancellation: token, supersededStarter: superseded) == null)
                await Task.Delay(75, token).ConfigureAwait(false);
            recorded.Add(line);
        }
    }
}
