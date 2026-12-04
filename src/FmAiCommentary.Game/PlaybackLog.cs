using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class PlaybackLog
{
    private readonly string path;
    private readonly Action<string> warn;
    private readonly int maxBytes;
    private bool unavailable;
    private readonly ConcurrentQueue<string> pending = new();
    private int pendingCount, dropped, draining;

    internal PlaybackLog(string path, Action<string> warn, int maxBytes = 10 * 1024 * 1024)
    {
        this.path = path;
        this.warn = warn;
        this.maxBytes = maxBytes;
    }

    internal void Enqueue(string message)
    {
        if (Interlocked.Increment(ref pendingCount) <= 4096)
            pending.Enqueue(message);
        else
        {
            Interlocked.Decrement(ref pendingCount);
            Interlocked.Increment(ref dropped);
        }
        StartDrain();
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
                while (pending.TryDequeue(out var message))
                {
                    Interlocked.Decrement(ref pendingCount);
                    Write(message);
                }
                var lost = Interlocked.Exchange(ref dropped, 0);
                if (lost > 0)
                    Write($"日志暂存已满，遗漏 {lost} 条记录。");
            } while (!pending.IsEmpty);
        }
        finally
        {
            Volatile.Write(ref draining, 0);
            if (!pending.IsEmpty || Volatile.Read(ref dropped) != 0)
                StartDrain();
        }
    }

    internal bool TryFlush(TimeSpan timeout) =>
        SpinWait.SpinUntil(() => pending.IsEmpty && Volatile.Read(ref draining) == 0, timeout);

    internal void Write(string message)
    {
        if (unavailable)
            return;
        try
        {
            var line = message + Environment.NewLine;
            var lineBytes = Encoding.UTF8.GetByteCount(line);
            if (lineBytes > maxBytes)
                return;
            var file = new FileInfo(path);
            if (file.Exists && file.Length + lineBytes > maxBytes)
                KeepRecentLines(line, lineBytes);
            else
                File.AppendAllText(path, line);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            unavailable = true;
            warn("无法写入本场播报日志，解说继续运行。");
        }
    }

    private void KeepRecentLines(string line, int lineBytes)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
        try
        {
            using (var previous = File.OpenRead(path))
            using (var compacted = File.Open(temporary, FileMode.CreateNew))
            {
                // Leave room for new entries and start the retained tail on a complete line.
                var keepBytes = Math.Max(0, maxBytes - maxBytes / 5 - lineBytes);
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
}
