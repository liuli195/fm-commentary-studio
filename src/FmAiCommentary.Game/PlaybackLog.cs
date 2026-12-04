using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class PlaybackLog
{
    internal const int CapacityBytes = 32 * 1024 * 1024;
    private const string Rollover = "较早日志已按容量上限淘汰。";
    private const string TimestampSeparator = " | ";
    private static readonly Regex PrivateValue = new(
        @"(?i)(?:[a-z][a-z0-9+.-]*://|[a-z]:[\\/]|\\\\)[^，；\r\n]+|(?:bearer\s+|(?:api[-_ ]?key|access[-_ ]?token|authorization|密钥|令牌)\s*[:=：]\s*)[^，；\s""']+|(?<![\w])/(?:home|Users|tmp|var|mnt|private)/[^，；\r\n]+",
        RegexOptions.CultureInvariant);
    private static readonly Regex LegacyEvent = new(
        @"^已读到比赛事件：[A-Za-z0-9_]+，-?\d+，编号 \d+$", RegexOptions.CultureInvariant);
    private static readonly Regex LegacyState = new(
        @"^(?:比赛播放状态：[A-Za-z0-9_]+，速度 [0-9.,]+，\d+|现场比分：\d+ 比 \d+，比赛时刻 \d+，[A-Za-z0-9_]+|插件已加载，[0-9T:+.\-]+)$",
        RegexOptions.CultureInvariant);

    private static readonly Regex LegacyPlayback = new(
        @"^(?:播放时序：[0-9T:+.\-]+，运行秒 [0-9.]+，(?:开播|结束|入队|淡出|延后|声音就绪|请求|取消|配音已发出)，[A-Za-z0-9_]+，[A-Za-z0-9_\-]+，比赛时刻 -?\d+|已开播：[A-Za-z0-9_\-.]+\.wav，[A-Za-z0-9_]+，[A-Za-z0-9_\-]+，\d+)",
        RegexOptions.CultureInvariant);

    private readonly string path;
    private readonly Action<string> warn;
    private readonly int maxBytes;
    private readonly TimeSpan writeRetry;
    private readonly object fileGate = new();
    private DateTimeOffset retryAt;
    private int unwritten;
    private string startupLine, fixtureLine;
    private readonly ConcurrentQueue<(string Message, TaskCompletionSource<string[]> Snapshot)> pending = new();
    private int pendingCount, dropped, draining;

    internal PlaybackLog(string path, Action<string> warn, int maxBytes = CapacityBytes, TimeSpan? writeRetry = null)
    {
        this.path = path;
        this.warn = warn;
        this.maxBytes = maxBytes;
        this.writeRetry = writeRetry ?? TimeSpan.FromSeconds(2);
    }

    internal void Enqueue(string message)
    {
        if (Interlocked.Increment(ref pendingCount) <= 4096)
            pending.Enqueue(($"{DateTimeOffset.UtcNow:O}{TimestampSeparator}{SingleLine(message)}", null));
        else
        {
            Interlocked.Decrement(ref pendingCount);
            Interlocked.Increment(ref dropped);
        }
        StartDrain();
    }

    internal static string NewExportFileName() => $"解说诊断-{DateTime.Now:yyyy-MM-dd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}.log";

    internal async Task<string> ExportAsync(string directory, string fileName = null)
    {
        var requestedName = fileName ?? NewExportFileName();
        if (Path.GetFileName(requestedName) != requestedName || !requestedName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("诊断日志文件名无效。", nameof(fileName));
        var request = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.Enqueue((null, request));
        StartDrain();
        var source = await request.Task.ConfigureAwait(false);
        return await Task.Run(() => SaveExport(directory, requestedName, source)).ConfigureAwait(false);
    }

    private void StartDrain()
    {
        if (Interlocked.CompareExchange(ref draining, 1, 0) == 0)
            _ = Task.Run(Drain);
    }

    private void Drain()
    {
        try
        {
            do
            {
                while (pending.TryDequeue(out var item))
                {
                    if (item.Snapshot != null)
                    {
                        ReadSnapshot(item.Snapshot);
                        continue;
                    }
                    Interlocked.Decrement(ref pendingCount);
                    Write(item.Message, includeMetadata: true);
                }
                ReportDropped();
            } while (!pending.IsEmpty);
        }
        finally
        {
            Volatile.Write(ref draining, 0);
            if (!pending.IsEmpty || Volatile.Read(ref dropped) != 0)
                StartDrain();
        }
    }

    private void ReportDropped()
    {
        var lost = Interlocked.Exchange(ref dropped, 0);
        if (lost > 0)
            Write($"日志暂存已满，遗漏 {lost} 条记录。", includeMetadata: true);
    }

    private void ReadSnapshot(TaskCompletionSource<string[]> completion)
    {
        try
        {
            ReportDropped();
            lock (fileGate)
            {
                // Verify access with the read itself. File.Exists would hide permission failures.
                string[] lines;
                try { lines = File.ReadAllLines(path); }
                catch (FileNotFoundException) when (unwritten == 0) { lines = Array.Empty<string>(); }
                if (unwritten > 0)
                    lines = lines.Append($"当前日志写入受阻，已知遗漏 {unwritten} 条记录。").ToArray();
                completion.SetResult(lines);
            }
        }
        catch (Exception error)
        {
            completion.SetException(error);
        }
    }

    internal bool TryFlush(TimeSpan timeout) =>
        SpinWait.SpinUntil(() => pending.IsEmpty && Volatile.Read(ref draining) == 0, timeout);

    internal void Write(string message) => Write(message, includeMetadata: false);

    private void Write(string message, bool includeMetadata)
    {
        lock (fileGate)
        {
            if (DateTimeOffset.UtcNow < retryAt)
            {
                unwritten++;
                return;
            }
            try
            {
                var safe = includeMetadata ? PrivateValue.Replace(message, "［已隐藏］") : message;
                if (includeMetadata)
                {
                    if (safe.Contains($"{TimestampSeparator}插件开始加载：")) startupLine = safe;
                    if (safe.Contains($"{TimestampSeparator}比赛资料：")) fixtureLine = safe;
                }
                if (unwritten > 0)
                    Append($"日志恢复，写入故障期间遗漏 {unwritten} 条记录。", includeMetadata);
                Append(safe, includeMetadata);
                unwritten = 0;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                var firstFailure = unwritten++ == 0;
                retryAt = DateTimeOffset.UtcNow + writeRetry;
                if (firstFailure)
                    warn("无法写入本场播报日志，解说继续运行。");
            }
        }
    }

    private void Append(string message, bool includeMetadata)
    {
        var line = message + Environment.NewLine;
        var lineBytes = Encoding.UTF8.GetByteCount(line);
        if (lineBytes > maxBytes)
            return;
        var file = new FileInfo(path);
        if (file.Exists && file.Length + lineBytes > maxBytes)
            KeepRecentLines(line, lineBytes, includeMetadata);
        else
            File.AppendAllText(path, line);
    }

    private void KeepRecentLines(string line, int lineBytes, bool includeMetadata)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
        var metadata = includeMetadata ? string.Join(Environment.NewLine,
            new[] { Rollover, startupLine, fixtureLine }.Where(item => item != null && item + Environment.NewLine != line)) + Environment.NewLine : "";
        var prefix = Encoding.UTF8.GetBytes(metadata);
        if (prefix.Length > maxBytes - lineBytes)
            prefix = Array.Empty<byte>();
        try
        {
            using (var previous = File.OpenRead(path))
            using (var compacted = File.Open(temporary, FileMode.CreateNew))
            {
                compacted.Write(prefix);
                var keepBytes = Math.Max(0, maxBytes - Math.Max(maxBytes / 5, prefix.Length) - lineBytes);
                var start = Math.Max(0, previous.Length - keepBytes);
                if (start > 0)
                {
                    previous.Position = start - 1;
                    int next;
                    while ((next = previous.ReadByte()) >= 0 && next != '\n') { }
                }
                previous.CopyTo(compacted);
                compacted.Write(Encoding.UTF8.GetBytes(line));
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string SaveExport(string directory, string fileName, string[] source)
    {
        var lines = new List<string>();
        var earliest = DateTimeOffset.MaxValue;
        var latest = DateTimeOffset.MinValue;
        var limitedLegacy = 0;
        foreach (var line in source)
        {
            var separator = line.IndexOf(TimestampSeparator, StringComparison.Ordinal);
            if (separator > 0 && DateTimeOffset.TryParse(line[..separator], out var time))
            {
                if (time < earliest) earliest = time;
                if (time > latest) latest = time;
                lines.Add(PrivateValue.Replace(line, "［已隐藏］"));
            }
            else if (line == Rollover || line.StartsWith("日志恢复，", StringComparison.Ordinal) ||
                line.StartsWith("日志暂存已满，", StringComparison.Ordinal) ||
                line.StartsWith("当前日志写入受阻，", StringComparison.Ordinal) ||
                LegacyEvent.IsMatch(line) || LegacyState.IsMatch(line))
                lines.Add(line);
            else if (LegacyPlayback.Match(line) is { Success: true } legacy)
            {
                lines.Add(legacy.Value);
                if (legacy.Length != line.Length) limitedLegacy++;
            }
        }

        Directory.CreateDirectory(directory);
        var result = Path.Combine(directory, fileName);
        var temporary = Path.Combine(directory, Path.GetRandomFileName() + ".tmp");
        var created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(file);
                writer.WriteLine($"足球经理解说诊断 · 导出时间 {DateTimeOffset.Now:O}");
                writer.WriteLine(earliest == DateTimeOffset.MaxValue ? "记录时间：未取得。" : $"记录时间：{earliest:O} 至 {latest:O}。");
                writer.WriteLine($"保留 {lines.Count} 条记录。仍在进行的播报可能尚无结局。");
                if (limitedLegacy > 0)
                    writer.WriteLine($"有 {limitedLegacy} 条旧记录仅保留可确认的时间、场景和事件字段。");
                if (source.Length != lines.Count)
                    writer.WriteLine($"未导出 {source.Length - lines.Count} 条无法辨识为可分享内容的旧记录。");
                foreach (var line in lines)
                    writer.WriteLine(line);
            }
            File.Move(temporary, result);
            return result;
        }
        finally
        {
            if (created) File.Delete(temporary);
        }
    }

    private static string SingleLine(string message) => message.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
}
