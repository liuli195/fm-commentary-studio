using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class SaveHistoryReader
{
    private readonly string directory;
    private SaveFileVersion requested;
    private int[] ids = Array.Empty<int>();
    private Task<SavedMatchHistory> reading;
    private CancellationTokenSource stop;

    internal SaveHistoryReader(string pluginDirectory) => directory = Path.Combine(pluginDirectory, "save-reader");

    internal void Prepare(SaveFileVersion file, MatchPlayer[] roster)
    {
        if (file == null || roster.Length == 0)
            return;
        var selected = roster.Select(p => p.Id).Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
        if (selected.Length == 0 || (requested == file && ids.SequenceEqual(selected)))
            return;
        Reset();
        requested = file;
        ids = selected;
        stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = stop.Token;
        reading = Task.Run(() => Read(file, selected, token), token);
    }

    internal SavedMatchHistory Ready(SaveFileVersion file) =>
        file != null && file == requested && reading?.IsCompletedSuccessfully == true ? reading.Result : null;

    internal void Reset()
    {
        stop?.Cancel();
        stop?.Dispose();
        stop = null;
        reading = null;
        requested = null;
    }

    private async Task<SavedMatchHistory> Read(SaveFileVersion file, int[] selected, CancellationToken token)
    {
        try
        {
            var options = new ProcessStartInfo(Path.Combine(directory, "python.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            options.ArgumentList.Add(Path.Combine(directory, "read_history.py"));
            options.ArgumentList.Add(file.Path);
            options.ArgumentList.Add(string.Join(",", selected));
            if (SaveFileVersion.Read(file.Path) != file)
                return null;
            using var process = Process.Start(options);
            using var cancellation = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(); } catch (Exception) { }
            });
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await Task.WhenAll(output, errors, process.WaitForExitAsync()).ConfigureAwait(false);
            if (process.ExitCode != 0 || token.IsCancellationRequested || SaveFileVersion.Read(file.Path) != file)
                return null;
            return JsonSerializer.Deserialize<SavedMatchHistory>(await output.ConfigureAwait(false));
        }
        catch (Exception) { return null; }
    }
}
