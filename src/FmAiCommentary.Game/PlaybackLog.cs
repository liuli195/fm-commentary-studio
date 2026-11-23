using System;
using System.IO;

namespace FmAiCommentary;

internal sealed class PlaybackLog
{
    private readonly string path;
    private readonly Action<string> warn;
    private bool unavailable;

    internal PlaybackLog(string path, Action<string> warn)
    {
        this.path = path;
        this.warn = warn;
    }

    internal void Write(string message, bool overwrite = false)
    {
        if (unavailable)
            return;
        try
        {
            var line = message + Environment.NewLine;
            if (overwrite)
                File.WriteAllText(path, line);
            else
                File.AppendAllText(path, line);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            unavailable = true;
            warn("无法写入本场播报日志，解说继续运行。");
        }
    }
}
