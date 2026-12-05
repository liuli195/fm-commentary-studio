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
    private string homeIds, awayIds;
    private int[] ids = Array.Empty<int>();
    private Task<SavedMatchHistory> reading;
    private SavedMatchHistory previous;
    private CancellationTokenSource stop;
    private string lastStatus;

    private readonly Func<SaveFileVersion, int[], CancellationToken, Task<SavedMatchHistory>> read;
    internal SaveHistoryReader(string pluginDirectory, Func<SaveFileVersion, int[], CancellationToken, Task<SavedMatchHistory>> read = null)
    {
        directory = Path.Combine(pluginDirectory, "save-reader");
        this.read = read;
    }

    internal void Prepare(SaveFileVersion file, MatchPlayer[] roster, SaveFileVersion previousSavedVersion = null)
    {
        if (file == null || roster.Length == 0)
        {
            if (requested != null) Reset();
            return;
        }
        var selected = roster.Select(p => p.Id).Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
        var home = string.Join(",", roster.Where(p => p.Side == "Home" && p.Id > 0).Select(p => p.Id).Distinct().OrderBy(i => i));
        var away = string.Join(",", roster.Where(p => p.Side == "Away" && p.Id > 0).Select(p => p.Id).Distinct().OrderBy(i => i));
        if (selected.Length == 0 || (requested == file && ids.SequenceEqual(selected) && home == homeIds && away == awayIds))
            return;
        var retained = requested != null && (requested == file || requested == previousSavedVersion && string.Equals(requested.Path, file.Path, StringComparison.OrdinalIgnoreCase)) && ids.All(selected.Contains)
            ? Ready(requested) : null;
        Reset();
        previous = retained;
        requested = file;
        ids = selected;
        homeIds = home;
        awayIds = away;
        stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = stop.Token;
        reading = Task.Run(() => read == null ? Read(file, selected, home, away, token) : read(file, selected, token), token);
    }

    internal void PauseForSave()
    {
        if (reading == null || reading.IsCompleted) return;
        previous = Ready(requested);
        stop?.Cancel();
        reading = null;
        ids = Array.Empty<int>();
    }

    internal bool Reading(SaveFileVersion file) => file != null && requested == file && reading?.IsCompleted == false;

    internal SavedMatchHistory Ready(SaveFileVersion file) =>
        file != null && file == requested ? (reading?.IsCompletedSuccessfully == true ? reading.Result : null) ?? previous : null;

    internal void ReportStatus(SaveFileVersion file, int players, string date, Action<string> report)
    {
        var history = Ready(file);
        string status = file == null ? "等待已确认存档" : players == 0 ? "等待本场名单" :
            history != null && reading?.IsCompletedSuccessfully == true && reading.Result != null ? $"读取成功，球员身份 {history.People?.Length ?? 0} 条，联赛履历 {history.Rows?.Length ?? 0} 条" :
            reading?.IsCompleted == true ? "读取未成功" : "正在读取";
        if (previous != null && file == requested && (reading?.IsCompletedSuccessfully != true || reading.Result == null))
            status += "，仍使用已就绪履历";
        status += BackgroundScope.ValidDate(date) ? "，比赛日期已确认。" : "，比赛日期待确认。";
        if (status == lastStatus) return;
        lastStatus = status;
        report("存档资料：" + status);
    }

    internal void Reset()
    {
        lastStatus = null;
        stop?.Cancel();
        stop?.Dispose();
        stop = null;
        reading = null;
        previous = null;
        requested = null;
    }

    private async Task<SavedMatchHistory> Read(SaveFileVersion file, int[] selected, string home, string away, CancellationToken token)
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
            options.ArgumentList.Add(home);
            options.ArgumentList.Add(away);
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
