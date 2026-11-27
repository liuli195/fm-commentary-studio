using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal sealed class LiveLineLibrary
{
    private static readonly Regex Slots = new(@"\{[^{}]+\}", RegexOptions.CultureInvariant);
    private static readonly Regex Spoken = new(@"[^\p{L}\p{N}]", RegexOptions.CultureInvariant);
    private readonly string file;
    private readonly bool packagedFallback;
    private Dictionary<LiveScene, LiveLineTemplate[]> overrides = new();

    internal LiveLineLibrary(string file, bool packagedFallback = true)
    {
        this.file = file;
        this.packagedFallback = packagedFallback;
        if (!File.Exists(file))
            return;
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<LiveScene, LiveLineTemplate[]>>(File.ReadAllBytes(file));
            if (saved != null)
                foreach (var (scene, lines) in saved)
                {
                    if (!Enum.IsDefined(typeof(LiveScene), scene) || lines is not { Length: > 0 })
                        continue;
                    var legacyStarters = LiveCommentaryLines.Starters(scene).SelectMany((line, index) => new[]
                    {
                        (Id: $"{scene}/{index}", Line: line),
                        (Id: $"{scene}/starter-v2-{index}", Line: line),
                    })
                        .ToDictionary(item => item.Id, item => item.Line, StringComparer.Ordinal);
                    var available = lines.Where(line => line?.Id != null)
                        .Select(line => legacyStarters.GetValueOrDefault(line.Id) ?? line)
                        .Where(line => CanUse(scene, line))
                        .DistinctBy(line => line.Id).DistinctBy(line => Normalize(line.Text)).ToArray();
                    if (available.Length > 0)
                        overrides[scene] = available;
                }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
    }

    internal static string Position(LiveScene scene) => "live/" + scene;
    internal static LiveLineTemplate Draft(LiveScene scene, BaseVoiceLine line) =>
        new(scene + "/" + Guid.NewGuid().ToString("N"), line.Text, line.Direction, line.Delivery);
    internal LiveLineTemplate[] Lines(LiveScene scene) =>
        overrides.TryGetValue(scene, out var lines) ? lines :
        packagedFallback ? LiveCommentaryLines.Starters(scene) : Array.Empty<LiveLineTemplate>();

    internal int Apply(LiveScene scene, IEnumerable<LiveLineTemplate> newLines, string retire = null)
    {
        var existing = Lines(scene);
        var spoken = existing.Select(line => Normalize(line.Text)).ToHashSet(StringComparer.Ordinal);
        var additions = newLines.Where(line => CanUse(scene, line) && spoken.Add(Normalize(line.Text))).ToArray();
        if (additions.Length == 0)
            return 0;
        var updated = new Dictionary<LiveScene, LiveLineTemplate[]>(overrides)
        {
            [scene] = existing.Where(line => line.Id != retire).Concat(additions).ToArray()
        };
        var temp = file + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(updated));
            File.Move(temp, file, overwrite: true);
            overrides = updated;
            return additions.Length;
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    internal static bool CanUse(LiveScene scene, LiveLineTemplate line)
    {
        var highlight = LiveCommentaryLines.IsHighlight(scene);
        if (line == null || string.IsNullOrWhiteSpace(line.Id) || string.IsNullOrWhiteSpace(line.Text) ||
            string.IsNullOrWhiteSpace(line.Direction) ||
            line.Text.Length > (highlight ? AdaptiveLineWriter.HighlightTextLimit : AdaptiveLineWriter.TextLimit) ||
            highlight && !line.Text.StartsWith(LiveCommentaryLines.PlayerSlot, StringComparison.Ordinal) ||
            line.Direction.Length > AdaptiveLineWriter.DirectionLimit ||
            !line.Delivery.IsValid || line.Text.IndexOfAny(new[] { '\r', '\n', '<', '>' }) >= 0 ||
            line.Direction.IndexOfAny(new[] { '\r', '\n', '{', '}', '<', '>' }) >= 0)
            return false;
        var remaining = Slots.Replace(line.Text, "");
        if (remaining.IndexOfAny(new[] { '{', '}' }) >= 0 || !remaining.Any(char.IsLetter))
            return false;
        if (scene == LiveScene.AddedTime &&
            (!line.Text.Contains("至少", StringComparison.Ordinal) || !line.Text.Contains("{细节}分钟", StringComparison.Ordinal) ||
             Mentions(remaining, "只有", "最多", "马上结束", "最后", "终场哨已经")))
            return false;
        if (scene == LiveScene.Goal &&
            (remaining.Any(char.IsDigit) || Mentions(remaining, "比分", "领先", "落后", "扳平", "反超",
                "比零", "比一", "比二", "比两", "比三", "比四", "比五", "比六", "比七", "比八", "比九", "比十")))
            return false;
        if (scene == LiveScene.Woodwork && Mentions(remaining, "没进", "不进", "出界", "进了", "打偏"))
            return false;
        var slots = Slots.Matches(line.Text).Select(match => match.Value).ToArray();
        var needed = scene switch
        {
            LiveScene.Introduction => new[] { "{主队}", "{客队}" },
            LiveScene.AddedTime or LiveScene.Woodwork => new[] { "{细节}" },
            _ => Array.Empty<string>(),
        };
        var optional = scene switch
        {
            LiveScene.Introduction => "{赛事}",
            LiveScene.AddedTime => "",
            _ => LiveCommentaryLines.PlayerSlot,
        };
        var body = line.Text.StartsWith(optional, StringComparison.Ordinal)
            ? line.Text[optional.Length..].TrimStart() : line.Text;
        return needed.All(slots.Contains) && slots.Distinct().Count() == slots.Length &&
            slots.All(slot => slot == optional || needed.Contains(slot)) &&
            (optional.Length == 0 || !slots.Contains(optional) ||
                line.Text.StartsWith(optional, StringComparison.Ordinal) && body.Length > 0 &&
                (char.IsLetter(body[0]) || needed.Any(slot => body.StartsWith(slot, StringComparison.Ordinal))));
    }

    private static bool Mentions(string text, params string[] words) =>
        words.Any(word => text.Contains(word, StringComparison.Ordinal));

    internal static string Normalize(string text) => Spoken.Replace(Slots.Replace(text, ""), "");
}
