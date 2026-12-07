using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FmAiCommentary;

internal sealed class MatchLogArchive
{
    private readonly string directory;
    private readonly string legacyPath;
    private readonly int maxBytes;
    private readonly HashSet<Guid> active = new();
    private readonly HashSet<Guid> incomplete = new();
    private readonly HashSet<Guid> retired = new();

    internal MatchLogArchive(string legacyPath, int maxBytes)
    {
        this.legacyPath = legacyPath;
        directory = Path.GetFullPath(legacyPath) + ".matches";
        this.maxBytes = maxBytes;
    }

    internal void MarkGap(Guid match) => incomplete.Add(match);

    internal void Append(Guid match, string line, bool? complete)
    {
        if (retired.Contains(match))
            return;
        Directory.CreateDirectory(directory);
        var finished = FileFor(match, "complete");
        var interrupted = FileFor(match, "incomplete");
        var pending = FileFor(match, "open");
        var current = File.Exists(finished) ? finished : File.Exists(interrupted) ? interrupted : pending;
        if (current == pending)
            active.Add(match);
        File.AppendAllText(current, line + Environment.NewLine);
        if (current == pending && complete.HasValue)
        {
            File.Move(pending, complete.Value && !incomplete.Contains(match) ? finished : interrupted);
            active.Remove(match);
            Prune(complete.Value && !incomplete.Contains(match) ? match : null);
        }
        else if (current == finished && incomplete.Contains(match))
        {
            File.Move(finished, interrupted);
            Prune();
        }
    }

    internal IEnumerable<string> ReadSnapshot()
    {
        foreach (var entry in Files().OrderBy(item => item.File.CreationTimeUtc).ThenBy(item => item.File.Name))
        {
            var status = entry.State == "complete" && !incomplete.Contains(entry.Match) ? "完整" :
                entry.State == "open" && active.Contains(entry.Match) && !incomplete.Contains(entry.Match) ? "进行中" : "未完成";
            yield return $"比赛日志状态：{status}，场次 {entry.Match:N}";
            foreach (var line in File.ReadLines(entry.File.FullName))
                yield return line;
        }
    }

    private string FileFor(Guid match, string status) => Path.Combine(directory, $"{match:N}.{status}.log");

    private IEnumerable<(FileInfo File, Guid Match, string State)> Files()
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.log"))
        {
            var name = file.Name.Split('.');
            if (name.Length == 3 && Guid.TryParseExact(name[0], "N", out var match) &&
                name[1] is "open" or "complete" or "incomplete")
                yield return (file, match, name[1]);
        }
    }

    private void Prune(Guid? newestComplete = null)
    {
        var files = Files().ToArray();
        var total = files.Sum(entry => entry.File.Length);
        if (File.Exists(legacyPath))
            total += new FileInfo(legacyPath).Length;
        var sealedMatches = files.Where(entry => entry.State != "open" || !active.Contains(entry.Match))
            .OrderBy(entry => entry.File.CreationTimeUtc).ThenBy(entry => entry.File.Name).ToArray();
        var latestComplete = newestComplete ?? sealedMatches.LastOrDefault(entry => entry.State == "complete").Match;
        var latestSealed = sealedMatches.LastOrDefault().Match;
        foreach (var entry in sealedMatches)
        {
            if (total <= maxBytes)
                break;
            if (entry.Match == (latestComplete != Guid.Empty ? latestComplete : latestSealed))
                continue;
            var length = entry.File.Length;
            entry.File.Delete();
            retired.Add(entry.Match);
            incomplete.Remove(entry.Match);
            total -= length;
        }
    }
}
