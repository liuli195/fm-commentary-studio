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
    private readonly Dictionary<Guid, FileStream> active = new();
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
                var entries = ReadIndexLines(indexPath);
                foreach (var entry in entries)
                {
                    if (!TryReadIndexEntry(entry, out var kind, out var match, out var count) || pendingIndex.ContainsKey(match))
                        continue;
                    if (kind == "retired")
                    {
                        retired.Add(match);
                        writeGaps.Remove(match);
                    }
                    else if (kind == "gap")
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
            var existing = ReadIndexLines(indexPath);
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

    private static bool TryReadIndexEntry(string line, out string kind, out Guid match, out int count)
    {
        var parts = line.Split(' ');
        kind = parts[0];
        match = default;
        count = 0;
        return parts.Length == 3 && Guid.TryParseExact(parts[1], "N", out match) && int.TryParse(parts[2], out count);
    }

    private static string[] ReadIndexLines(string indexPath)
    {
        try
        {
            using var file = OpenSharedRead(indexPath);
            using var reader = new StreamReader(file);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
                lines.Add(line);
            return lines.ToArray();
        }
        catch (FileNotFoundException) { return Array.Empty<string>(); }
        catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
    }

    internal static int ReadPendingWriteGap(string openPath, Guid match)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(openPath));
        var count = 0;
        foreach (var line in ReadIndexLines(directory + ".index"))
            if (TryReadIndexEntry(line, out var kind, out var indexedMatch, out var lost) && indexedMatch == match)
                count = kind == "gap" ? lost : 0;
        return count;
    }

    internal void ReleaseActiveMatches()
    {
        foreach (var owner in active.Values)
            owner?.Dispose();
        active.Clear();
    }

    private FileStream TryMarkActive(Guid match)
    {
        try
        {
            return new FileStream(CaptureMarker(directory, match), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.Read | FileShare.Delete, bufferSize: 1, FileOptions.DeleteOnClose);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warn("无法记录比赛日志的运行状态，比赛记录仍会继续写入。");
            return null;
        }
    }

    private static string CaptureMarker(string directory, Guid match) => Path.Combine(directory, $"{match:N}.active");

    internal static bool IsBeingCaptured(string openPath, Guid match)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(openPath));
        // The separate marker lets readers check ownership without taking a restrictive handle on the log.
        try
        {
            using var handle = File.Open(CaptureMarker(directory, match), FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete);
            return false;
        }
        catch (IOException error) when (OperatingSystem.IsWindows() && (error.HResult & 0xffff) == 32)
        {
            return true;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static IEnumerable<string> ReadLogLines(FileStream stream, bool open)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        string line = null;
        while (reader.ReadLine() is { } next)
        {
            if (line != null)
                yield return line;
            line = next;
        }
        // Use the end we actually read. The writer may already have appended to the file since then.
        if (line != null && (!open || stream.Seek(-1, SeekOrigin.Current) >= 0 && stream.ReadByte() == '\n'))
            yield return line;
    }

    internal static FileStream OpenSharedRead(string path) =>
        File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static string PendingGapDetail(int lost) => $"尚未恢复的写入故障遗漏 {lost} 条。";

    internal static string GapLine(Guid match, int lost) => $"比赛日志写入缺口：场次 {match:N}，{PendingGapDetail(lost)}";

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
        if (!active.ContainsKey(match))
            active.Add(match, TryMarkActive(match));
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
            if (active.Remove(match, out var owner))
                owner?.Dispose();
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

    internal IEnumerable<string> ReadSnapshot(bool sealedOnly = false)
    {
        LoadIndex();
        if (retired.Count > 0)
            yield return $"整场日志清理：已清理 {retired.Count} 场，场次 {string.Join("、", retired.Select(match => match.ToString("N")))}。";
        var files = MatchFiles().OrderBy(item => item.File.CreationTimeUtc).ThenBy(item => item.File.Name).ToArray();
        var stored = files.Select(item => item.Match).ToHashSet();
        foreach (var (match, lost) in writeGaps)
            if (!sealedOnly && !stored.Contains(match) && !retired.Contains(match))
            {
                yield return $"比赛日志状态：未完成，场次 {match:N}";
                yield return $"比赛日志写入缺口：场次 {match:N}，没有可读正文，写入故障遗漏 {lost} 条。";
            }
        foreach (var entry in files)
        {
            if (sealedOnly && entry.State == "open")
                continue;
            var status = entry.State == "complete" ? "完整" :
                entry.State == "open" && active.GetValueOrDefault(entry.Match) != null && !incomplete.Contains(entry.Match) ? "进行中" : "未完成";
            yield return $"比赛日志状态：{status}，场次 {entry.Match:N}";
            if (entry.File.Length > maxBytes)
                yield return $"整场日志容量：场次 {entry.Match:N}，{entry.File.Length} 字节，单场超过目标并完整保留现有记录。";
            if (writeGaps.TryGetValue(entry.Match, out var lost))
                yield return GapLine(entry.Match, lost);
            using var file = OpenSharedRead(entry.File.FullName);
            foreach (var line in ReadLogLines(file, entry.State == "open"))
                yield return line;
        }
    }

    private string FileFor(Guid match, string status) => PathFor(directory, match, status);

    internal static string PathFor(string directory, Guid match, string state) =>
        Path.Combine(directory, $"{match:N}.{state}.log");

    internal static bool TryParseName(string file, out Guid match, out string state)
    {
        var name = Path.GetFileName(file).Split('.');
        match = default;
        state = name.Length == 3 ? name[1] : null;
        return name.Length == 3 && name[2] == "log" && Guid.TryParseExact(name[0], "N", out match) &&
            state is "open" or "complete" or "incomplete" or "retired";
    }

    private IEnumerable<(FileInfo File, Guid Match, string State)> Files()
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.log"))
        {
            if (TryParseName(file.Name, out var match, out var state))
                yield return (file, match, state);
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
        var sealedMatches = files.Where(entry => entry.State != "open" || !active.ContainsKey(entry.Match))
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
