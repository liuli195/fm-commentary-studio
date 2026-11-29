using System;
using System.IO;
using System.Text.Json;

namespace FmAiCommentary;

internal sealed class MatchStreamingBudget
{
    internal const decimal YuanPerCharacter = 1.50m / 10000;
    internal const decimal MaxYuan = int.MaxValue * YuanPerCharacter;

    private readonly string path;
    private State state;
    private sealed record State(int Limit, int Used, bool Stopped);

    internal MatchStreamingBudget(string directory, string saveIdentity, long fixture, decimal yuan)
    {
        if (string.IsNullOrWhiteSpace(saveIdentity) || fixture <= 0 || yuan < 0 || yuan > MaxYuan)
            return;
        path = Path.Combine(directory, BaseVoiceCache.VoiceKey(saveIdentity) + "-" +
            fixture.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
        var limit = (int)decimal.Floor(yuan / YuanPerCharacter);
        Change(existing => existing ?? new State(limit, 0, limit == 0));
    }

    internal bool CanRequest => state is { Stopped: false } && state.Used < state.Limit;
    internal int Used => state?.Used ?? 0;
    internal int Limit => state?.Limit ?? 0;

    internal bool TryReserve(int characters)
    {
        if (!CanRequest || characters <= 0)
            return false;
        var allowed = false;
        var saved = Change(current =>
        {
            if (current == null)
                throw new IOException("缺少本场预算记录。");
            if (current.Stopped || current.Limit - current.Used < characters)
                return current with { Stopped = true };
            allowed = true;
            return current with { Used = current.Used + characters };
        });
        return saved && allowed;
    }

    private bool Change(Func<State, State> update)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var lease = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            State previous;
            try
            {
                using var stored = File.OpenRead(path);
                previous = JsonSerializer.Deserialize<State>(stored);
                if (previous == null || previous.Used < 0 || previous.Used > previous.Limit)
                    throw new IOException("本场预算记录无效。");
            }
            catch (FileNotFoundException)
            {
                previous = null;
            }
            var next = update(previous);
            if (next != previous)
            {
                var temporary = path + ".tmp";
                try
                {
                    using (var file = File.Create(temporary))
                    {
                        JsonSerializer.Serialize(file, next);
                        file.Flush(flushToDisk: true);
                    }
                    File.Move(temporary, path, overwrite: true);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            state = next;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            state = null;
            return false;
        }
    }
}
