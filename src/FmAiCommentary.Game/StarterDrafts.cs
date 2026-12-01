using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record StarterPosition(CommentaryScene Scene, string Position, string LegacyFile);
internal sealed record ReadyStarterProfile(string DraftKey, string VoiceKey, string Style = null);

internal sealed class StarterDrafts
{
    internal const int OrdinaryCount = 89;
    internal const int TotalCharacters = 2000;
    internal const int LinesPerLiveScene = 3;
    internal static readonly LiveScene[] LiveScenes = Enum.GetValues<LiveScene>().Where(scene => scene != LiveScene.Tactics).ToArray();
    private static readonly Lazy<StarterPosition[]> Manifest = new(ReadManifest);
    internal static IReadOnlyList<StarterPosition> Positions => Manifest.Value;
    private readonly string file;
    private Dictionary<string, BaseVoiceLine> ordinary;
    internal LiveLineLibrary Live { get; }
    internal BaseVoiceLine[] Ordinary => Positions.Where(position => ordinary.ContainsKey(position.Position))
        .Select(position => ordinary[position.Position]).ToArray();
    internal int Words => ordinary.Count;
    internal int LiveWords => LiveScenes.Sum(scene => Math.Min(LinesPerLiveScene, Live.Lines(scene).Length));
    internal string Key { get; }
    internal bool IsStarterPosition(string position) => Positions.Any(slot => slot.Position == position);
    internal bool IsUnwrittenStarter(string position) =>
        !ordinary.ContainsKey(position) && IsStarterPosition(position);

    internal static string ProfileKey(ModelChoice profile, string style) => profile == null ? null :
        BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] { "zh", "starter-style-v1", style }));

    internal static string ResolveKey(string root, ModelChoice writer, IReadOnlyList<ModelChoice> choices,
        string style, ReadyStarterProfile ready)
    {
        var key = ProfileKey(writer, style);
        var legacyKeys = choices.OrderByDescending(choice => choice.Id == writer.Id)
            .Select(choice => BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(new[] {
                "zh", "starter-v1", choice.Id, choice.Endpoint, choice.Model, style }))).ToArray();
        if (ready != null && (ready.Style != null && ready.Style == style ||
            ready.DraftKey == key || legacyKeys.Contains(ready.DraftKey)))
            return ready.DraftKey;
        if (Directory.Exists(Path.Combine(root, key)))
            return key;
        foreach (var legacy in legacyKeys)
        {
            if (Directory.Exists(Path.Combine(root, legacy)))
                return legacy;
        }
        return key;
    }

    internal static string VoiceSignature(string voice, string starterKey) =>
        starterKey == null ? voice : voice + "\nstarter:" + starterKey;

    internal StarterDrafts(string root, string key)
    {
        Key = key;
        var directory = Path.Combine(root, key);
        file = Path.Combine(directory, "ordinary.json");
        Live = new LiveLineLibrary(Path.Combine(directory, "live.json"), packagedFallback: false);
        ordinary = ReadOrdinary();
    }

    internal AdaptiveWritingTask[] Next(string urgentPosition = null)
    {
        var firstPositions = new[] { "kickoff", "goal", "halftimelevel", "fulltimelevel", "shortpass", "shot" };
        var missing = Positions.Where(slot => !ordinary.ContainsKey(slot.Position))
            .OrderByDescending(slot => firstPositions.Contains(slot.Position, StringComparer.Ordinal)).ToArray();
        if (urgentPosition != null && missing.FirstOrDefault(slot => slot.Position == urgentPosition) is { } urgent)
            return new[] { new AdaptiveWritingTask(urgent.Scene, urgent.Position, 1, null, Initial: true) };
        var tasks = missing.Take(AdaptiveLineWriter.BackgroundLinesPerRequest)
            .Select(slot => new AdaptiveWritingTask(slot.Scene, slot.Position, 1, null, Initial: true)).ToList();
        var space = AdaptiveLineWriter.BackgroundLinesPerRequest - tasks.Count;
        foreach (var scene in LiveScenes)
        {
            if (space == 0)
                break;
            var lines = Live.Lines(scene);
            var count = Math.Min(space, LinesPerLiveScene - lines.Length);
            if (count > 0)
            {
                tasks.Add(AdaptiveWritingTask.ForLive(scene, count, lines) with { Initial = true });
                space -= count;
            }
        }
        return tasks.ToArray();
    }

    internal int Publish(AdaptiveWritingTask[] tasks, BaseVoiceLine[][] generated)
    {
        var next = new Dictionary<string, BaseVoiceLine>(ordinary, StringComparer.Ordinal);
        var characters = next.Values.Sum(line => line.Text.Length);
        var addedLive = 0;
        for (var index = 0; index < tasks.Length; index++)
        {
            var task = tasks[index];
            if (task.Live is { } scene)
            {
                var remaining = LinesPerLiveScene - Live.Lines(scene).Length;
                if (remaining > 0)
                    addedLive += Live.Apply(scene, generated[index].Take(remaining).Select(line => LiveLineLibrary.Draft(scene, line)));
                continue;
            }
            if (next.ContainsKey(task.Position))
                continue;
            if (generated[index].FirstOrDefault() is var line && Usable(line) && characters + line.Text.Length <= TotalCharacters)
            {
                next.Add(task.Position, line);
                characters += line.Text.Length;
            }
        }
        var added = next.Count - ordinary.Count;
        if (added > 0)
        {
            Write(file, next.Values.ToArray());
            ordinary = next;
        }
        return added + addedLive;
    }

    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private Dictionary<string, BaseVoiceLine> ReadOrdinary()
    {
        var lines = new Dictionary<string, BaseVoiceLine>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(file))
                return lines;
            var saved = JsonSerializer.Deserialize<BaseVoiceLine[]>(File.ReadAllBytes(file));
            var allowed = Positions.ToDictionary(slot => slot.Position, slot => slot.Scene, StringComparer.Ordinal);
            var characters = 0;
            foreach (var line in saved ?? Array.Empty<BaseVoiceLine>())
            {
                if (Usable(line) && allowed.TryGetValue(line.Position, out var scene) && scene == line.Scene &&
                    characters + line.Text.Length <= TotalCharacters && lines.TryAdd(line.Position, line))
                    characters += line.Text.Length;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return lines;
    }

    private static bool Usable(BaseVoiceLine line) => !string.IsNullOrWhiteSpace(line.Position) &&
        !string.IsNullOrWhiteSpace(line.Text) && line.Text.Length <= AdaptiveLineWriter.InitialOrdinaryTextLimit &&
        line.Text.IndexOfAny(new[] { '{', '}', '\r', '\n' }) < 0 &&
        !string.IsNullOrWhiteSpace(line.Direction) && line.Delivery.IsValid;

    private static StarterPosition[] ReadManifest()
    {
        using var stream = typeof(StarterDrafts).Assembly.GetManifestResourceStream("FmAiCommentary.StarterPositions");
        using var reader = new StreamReader(stream);
        var result = new List<StarterPosition>();
        while (reader.ReadLine() is { } row)
        {
            var fields = row.Split('\t');
            if (fields.Length == 3 && Enum.TryParse<CommentaryScene>(fields[0], out var scene))
                result.Add(new StarterPosition(scene, fields[1], fields[2]));
        }
        if (result.Count != OrdinaryCount || result.Select(item => item.Position).Distinct().Count() != result.Count)
            throw new InvalidDataException("首批打底位置清单有缺失或重复。");
        return result.ToArray();
    }
}
