using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using FmAiCommentary;

internal static class LegacyRecordingSamples
{
    private static readonly JsonSerializerOptions DeliveryFormat = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static IReadOnlyList<BaseVoiceLine> ReadLegacyLines()
    {
        using var resource = typeof(LegacyRecordingSamples).Assembly.GetManifestResourceStream("FmAiCommentary.Tests.LegacyBaseLines")
            ?? throw new InvalidDataException("测试资源缺少旧版打底台词。");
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

    internal static RecordingCatalog ReadAvailable(this BaseVoiceCache cache, string voiceSignature, IReadOnlyList<BaseVoiceLine> lines)
    {
        var recordings = new RecordingCatalog(Random.Shared, shareStarterRecordings: true);
        cache.ReadAvailable(voiceSignature, lines, (line, recording) => recordings.Add(line.Scene, recording, line.Position));
        return recordings;
    }

    internal static void CheckRetiredPositions()
    {
        var scratch = Directory.CreateTempSubdirectory("fm-retired-fragments-");
        try
        {
            const string voice = "legacy-fragment-voice";
            var cache = new BaseVoiceCache(scratch.FullName);
            var pool = Directory.CreateDirectory(Path.Combine(scratch.FullName, BaseVoiceCache.VoiceKey(voice)));
            const string fragment = "named-fragments/number/2";
            const string name = "names/player/sample";
            const string current = "goal";
            var wave = WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000);
            string WriteOldClip(string position, string text, bool includeBackground, string retired = null)
            {
                var line = new BaseVoiceLine(CommentaryScene.Goal, text, position, "语气自然。");
                var keyInput = position + "\n" + text + (includeBackground ? "\n" + BaseVoiceLine.CommentaryBackground : "") +
                    "\n" + line.Direction + "\n{\"speed\":null,\"volume\":null,\"pitch\":null}";
                var path = Path.Combine(pool.FullName, "goal-" + BaseVoiceCache.VoiceKey(keyInput) + ".wav");
                var index = JsonSerializer.SerializeToNode(line).AsObject();
                if (retired != null)
                    index["RetiredAdaptive"] = Path.GetFileName(retired);
                File.WriteAllBytes(path, wave);
                File.WriteAllText(path + ".adaptive.json", index.ToJsonString());
                return path;
            }
            var digit = WriteOldClip(fragment, "二", includeBackground: false);
            var newerDigit = WriteOldClip(fragment, "两", includeBackground: false, retired: digit);
            var nameFile = WriteOldClip(name, "示例", includeBackground: true);
            var regular = WriteOldClip(current, "球进啦！", includeBackground: true);
            var copies = pool.GetFiles().ToDictionary(file => file.FullName, file => File.ReadAllBytes(file.FullName));

            if (cache.ReadAdaptive(voice).Select(item => item.Recording.Name).ToArray() is not [var loaded] ||
                loaded != Path.GetFileName(regular) ||
                copies.Any(file => !File.Exists(file.Key) || !File.ReadAllBytes(file.Key).SequenceEqual(file.Value)))
                throw new InvalidDataException("Only the full sentence can load, and reading the cache must leave retired assets unchanged.");
            try
            {
                cache.EnsureAdaptiveCapacity(voice, fragment, Path.GetFileName(newerDigit));
                throw new InvalidDataException("An old fragment must never be selected as a replacement.");
            }
            catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
            if (cache.ReadAdaptiveStatements(voice, name, default).Length != 0 ||
                File.ReadAllBytes(nameFile).Length != wave.Length)
                throw new InvalidDataException("Old names must stay on disk and out of the drafting inventory.");

            var store = new RepetitionStore(scratch.FullName);
            var saved = new RepetitionState(2, new[]
            {
                new[] { new RepetitionPlay(fragment, "old-digit.wav", true), new RepetitionPlay(name, "old-name.wav", true) },
                new[] { new RepetitionPlay(current, "goal.wav", true), new RepetitionPlay(fragment, "old-digit.wav", false) },
            }, new(), PendingDemand: new()
            {
                [fragment] = new RepetitionDemand(CommentaryScene.AddedTimeLevel, 1, Array.Empty<string>()),
                [name] = null,
                ["varreview/consulting"] = new RepetitionDemand(CommentaryScene.VarReview, 1, Array.Empty<string>()),
                [current] = new RepetitionDemand(CommentaryScene.Goal, 1, new[] { "goal.wav" }),
            });
            store.Write(voice, saved);
            var restored = store.Read(voice);
            if (restored is not { FinishedTotal: 2, Matches: [[], [{ Position: current }]] } ||
                restored.PendingDemand.Count != 1 || !restored.PendingDemand.ContainsKey(current))
                throw new InvalidDataException("Recording history must ignore old fragments while keeping every completed match and full-sentence demand.");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }
}
