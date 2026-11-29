using System;
using System.IO;
using System.Text;

namespace FmAiCommentary;

internal sealed class PlaybackLog
{
    private readonly string path;
    private readonly Action<string> warn;
    private readonly int maxBytes;
    private bool unavailable;

    internal PlaybackLog(string path, Action<string> warn, int maxBytes = 10 * 1024 * 1024)
    {
        this.path = path;
        this.warn = warn;
        this.maxBytes = maxBytes;
    }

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
