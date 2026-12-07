using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FmAiCommentary;

internal sealed class MatchLogArchive
{
    private readonly string directory;
    private readonly string indexPath;
    private readonly int maxBytes;
    private readonly Action<string> warn;
    private readonly LogFileAppend fileAppend;
    private readonly HashSet<Guid> active = new();
    private readonly HashSet<Guid> incomplete = new();
    private readonly HashSet<Guid> started = new();
    private readonly HashSet<Guid> observed = new();
    private readonly Dictionary<Guid, int> writeGaps = new();
    private readonly HashSet<Guid> retired = new();
    private readonly Dictionary<Guid, (string Kind, int Count)> pendingIndex = new();
    private bool indexLoaded;

    internal MatchLogArchive(string legacyPath, int maxBytes, Action<string> warn, LogFileAppend fileAppend)
    {
        directory = Path.GetFullPath(legacyPath) + ".matches";
        indexPath = directory + ".index";
        this.maxBytes = maxBytes;
        this.warn = warn;
        this.fileAppend = fileAppend;
    }

    internal void MarkGap(Guid match) => incomplete.Add(match);

    internal void MarkWriteFailure(Guid match, int count)
    {
        MarkGap(match);
        writeGaps[match] = writeGaps.GetValueOrDefault(match) + count;
        RecordIndex("gap", match, writeGaps[match]);
    }

    internal bool CanFinish(Guid match) => started.Contains(match) && observed.Contains(match) && !incomplete.Contains(match);

    internal bool IsSealed(Guid match)
    {
        if (!indexLoaded || pendingIndex.Count > 0)
            LoadIndex();
        return retired.Contains(match) || File.Exists(FileFor(match, "complete")) || File.Exists(FileFor(match, "incomplete"));
    }

    private void LoadIndex()
    {
        if (!indexLoaded)
        {
            try
            {
                var entries = ReadIndexLines();
                foreach (var entry in entries)
                {
                    var parts = entry.Split(' ');
                    if (parts.Length != 3 || !Guid.TryParseExact(parts[1], "N", out var match) || pendingIndex.ContainsKey(match))
                        continue;
                    if (parts[0] == "retired")
                    {
                        retired.Add(match);
                        writeGaps.Remove(match);
                    }
                    else if (parts[0] == "gap" && int.TryParse(parts[2], out var count))
                    {
                        if (count > 0)
                        {
                            writeGaps[match] = count;
                            MarkGap(match);
                        }
                        else
                            writeGaps.Remove(match);
                    }
                }
                indexLoaded = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                warn("暂未能读取整场日志的清理和缺口记录。");
            }
        }
        foreach (var entry in Files().Where(entry => entry.State == "retired"))
        {
            if (retired.Add(entry.Match))
                pendingIndex[entry.Match] = ("retired", 0);
            else if (indexLoaded && !pendingIndex.ContainsKey(entry.Match))
                DeleteRetiredFile(entry.Match);
        }
        FlushIndex();
    }

    private void RecordIndex(string kind, Guid match, int count = 0)
    {
        pendingIndex[match] = (kind, count);
        FlushIndex();
    }

    internal void FlushIndex()
    {
        if (pendingIndex.Count == 0)
            return;
        try
        {
            var existing = ReadIndexLines();
            var temporary = indexPath + $".{Guid.NewGuid():N}.new";
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew))
                {
                    using var writer = new StreamWriter(output, new UTF8Encoding(false), bufferSize: 1024, leaveOpen: true);
                    foreach (var entry in existing)
                        writer.WriteLine(entry);
                    foreach (var (match, entry) in pendingIndex)
                        writer.WriteLine($"{entry.Kind} {match:N} {entry.Count}");
                    writer.Flush();
                    output.Flush(flushToDisk: true);
                }
                File.Move(temporary, indexPath, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn($"整场日志缺口或清理记录暂未能保存，涉及场次 {string.Join("、", pendingIndex.Keys.Select(match => match.ToString("N")))}。");
            return;
        }
        foreach (var entry in pendingIndex.Where(entry => entry.Value.Kind == "retired"))
            DeleteRetiredFile(entry.Key);
        pendingIndex.Clear();
    }

    private string[] ReadIndexLines()
    {
        try { return File.ReadAllLines(indexPath); }
        catch (FileNotFoundException) { return Array.Empty<string>(); }
        catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
    }

    private void DeleteRetiredFile(Guid match)
    {
        try { File.Delete(FileFor(match, "retired")); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("已保留整场清理记录，暂未能回收对应文件。");
        }
    }

    internal bool Append(Guid match, string line, string kind, bool? complete)
    {
        if (IsSealed(match))
            return false;
        Directory.CreateDirectory(directory);

        var pending = FileFor(match, "open");
        active.Add(match);
        var lost = writeGaps.GetValueOrDefault(match);
        var prefix = lost == 0 ? "" :
            $"{DateTimeOffset.UtcNow:O} | 比赛日志写入缺口：场次 {match:N}，写入故障遗漏 {lost} 条。{Environment.NewLine}";
        var entry = prefix + line + Environment.NewLine;
        if (complete.HasValue)
            Publish(pending, FileFor(match, complete.Value ? "complete" : "incomplete"), entry);
        else
            fileAppend.Write(pending, entry);
        if (writeGaps.Remove(match))
            RecordIndex("gap", match);
        if (kind == "match-start")
            started.Add(match);
        else if (kind == "frame")
            observed.Add(match);
        if (complete.HasValue)
        {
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

    private void Publish(string pending, string finished, string entry)
    {
        fileAppend.Repair(pending);
        var temporary = Path.Combine(directory, Path.GetRandomFileName() + ".new");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew))
            {
                if (File.Exists(pending))
                {
                    using var input = File.OpenRead(pending);
                    input.CopyTo(output);
                }
                output.Write(Encoding.UTF8.GetBytes(entry));
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, finished);
        }
        finally { File.Delete(temporary); }
        try { File.Delete(pending); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("整场日志已保留，暂未移除相同比赛的临时文件。");
        }
    }

    internal IEnumerable<string> ReadSnapshot()
    {
        LoadIndex();
        if (retired.Count > 0)
            yield return $"整场日志清理：已清理 {retired.Count} 场，场次 {string.Join("、", retired.Select(match => match.ToString("N")))}。";
        var files = MatchFiles().OrderBy(item => item.File.CreationTimeUtc).ThenBy(item => item.File.Name).ToArray();
        var stored = files.Select(item => item.Match).ToHashSet();
        foreach (var (match, lost) in writeGaps)
            if (!stored.Contains(match) && !retired.Contains(match))
            {
                yield return $"比赛日志状态：未完成，场次 {match:N}";
                yield return $"比赛日志写入缺口：场次 {match:N}，没有可读正文，写入故障遗漏 {lost} 条。";
            }
        foreach (var entry in files)
        {
            var status = entry.State == "complete" ? "完整" :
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
                name[1] is "open" or "complete" or "incomplete" or "retired")
                yield return (file, match, name[1]);
        }
    }

    private IEnumerable<(FileInfo File, Guid Match, string State)> MatchFiles() =>
        Files().Where(entry => entry.State != "retired").GroupBy(entry => entry.Match)
            .Select(group => group.OrderBy(entry => entry.State == "open").First());

    private void Prune(Guid? newestComplete = null)
    {
        var files = MatchFiles().ToArray();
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
            if (entry.State != "open")
                File.Delete(FileFor(entry.Match, "open"));
            // The whole file is the recovery marker until its removal has a durable index entry.
            File.Move(entry.File.FullName, FileFor(entry.Match, "retired"));
            retired.Add(entry.Match);
            RecordIndex("retired", entry.Match);
            incomplete.Remove(entry.Match);
            writeGaps.Remove(entry.Match);
            total -= length;
        }
    }
}
