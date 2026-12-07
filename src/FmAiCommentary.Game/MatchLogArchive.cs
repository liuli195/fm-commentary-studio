using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FmAiCommentary;

internal sealed class MatchLogArchive
{
    private readonly string directory;
    private readonly int maxBytes;
    private readonly Action<string> warn;
    private readonly HashSet<Guid> active = new();
    private readonly HashSet<Guid> incomplete = new();
    private readonly HashSet<Guid> started = new();
    private readonly HashSet<Guid> observed = new();
    private readonly Dictionary<Guid, int> writeGaps = new();
    private readonly HashSet<Guid> retired = new();

    internal MatchLogArchive(string legacyPath, int maxBytes, Action<string> warn)
    {
        directory = Path.GetFullPath(legacyPath) + ".matches";
        this.maxBytes = maxBytes;
        this.warn = warn;
    }

    internal void MarkGap(Guid match) => incomplete.Add(match);

    internal void MarkWriteFailure(Guid match, int count)
    {
        MarkGap(match);
        writeGaps[match] = writeGaps.GetValueOrDefault(match) + count;
    }

    internal bool CanFinish(Guid match) => started.Contains(match) && observed.Contains(match) && !incomplete.Contains(match);

    internal bool Append(Guid match, string line, string kind, bool? complete)
    {
        if (retired.Contains(match))
            return false;
        Directory.CreateDirectory(directory);
        var finished = FileFor(match, "complete");
        var interrupted = FileFor(match, "incomplete");
        if (File.Exists(finished) || File.Exists(interrupted))
            return false;

        var pending = FileFor(match, "open");
        active.Add(match);
        var lost = writeGaps.GetValueOrDefault(match);
        var prefix = lost == 0 ? "" :
            $"{DateTimeOffset.UtcNow:O} | 比赛日志写入缺口：场次 {match:N}，写入故障遗漏 {lost} 条。{Environment.NewLine}";
        File.AppendAllText(pending, prefix + line + Environment.NewLine);
        writeGaps.Remove(match);
        if (kind == "match-start")
            started.Add(match);
        else if (kind == "frame")
            observed.Add(match);
        if (complete.HasValue)
        {
            File.Move(pending, complete.Value ? finished : interrupted);
            active.Remove(match);
            started.Remove(match);
            observed.Remove(match);
            incomplete.Remove(match);
            try { Prune(complete.Value ? match : null); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                warn("整场日志已保留，容量清理暂未完成。");
            }
        }
        return true;
    }

    internal IEnumerable<string> ReadSnapshot()
    {
        if (retired.Count > 0)
            yield return $"整场日志清理：本次已清理 {retired.Count} 场，场次 {string.Join("、", retired.Select(match => match.ToString("N")))}。";
        foreach (var entry in Files().OrderBy(item => item.File.CreationTimeUtc).ThenBy(item => item.File.Name))
        {
            var status = entry.State == "complete" && !incomplete.Contains(entry.Match) ? "完整" :
                entry.State == "open" && active.Contains(entry.Match) && !incomplete.Contains(entry.Match) ? "进行中" : "未完成";
            yield return $"比赛日志状态：{status}，场次 {entry.Match:N}";
            if (entry.File.Length > maxBytes)
                yield return $"整场日志容量：场次 {entry.Match:N}，{entry.File.Length} 字节，单场超过目标并完整保留现有记录。";
            if (writeGaps.TryGetValue(entry.Match, out var lost))
                yield return $"比赛日志写入缺口：场次 {entry.Match:N}，尚未恢复的写入故障遗漏 {lost} 条。";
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
        // Historic text logs retain their previous retention policy. Only self-contained matches share this budget.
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
