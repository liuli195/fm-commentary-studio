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

    internal static string FixtureScope(int season, int competition, int division, int home, int away) =>
        season > 0 && home > 0 && away > 0 && home != away
            ? FormattableString.Invariant($"{season}/{competition}/{division}/{home}/{away}") : null;

    internal static string KeyFor(string scope, long fixture) =>
        BaseVoiceCache.VoiceKey(scope) + "-" + fixture.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json";

    internal MatchStreamingBudget(string directory, string fixtureScope, long fixture, decimal yuan)
    {
        if (string.IsNullOrWhiteSpace(fixtureScope) || fixture <= 0 || yuan < 0 || yuan > MaxYuan)
            return;
        var suffix = "-" + fixture.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json";
        FixtureKey = KeyFor(fixtureScope, fixture);
        path = Path.Combine(directory, "fixtures", FixtureKey);
        var limit = (int)decimal.Floor(yuan / YuanPerCharacter);
        Change(existing =>
        {
            if (existing != null)
                return existing;
            // Older files identify the save only by a hash and carry no fixture facts.
            // A matching fixture number alone cannot establish ownership of that allowance.
            foreach (var legacy in Directory.EnumerateFiles(directory, "*" + suffix))
            {
                using var stored = File.OpenRead(legacy);
                var prior = JsonSerializer.Deserialize<State>(stored);
                if (prior == null || prior.Used != 0 || prior.Stopped || prior.Limit != limit)
                {
                    UnavailableReason = "旧额度归属尚未确认。";
                    throw new IOException(UnavailableReason);
                }
            }
            return new State(limit, 0, limit == 0);
        });
    }

    internal string FixtureKey { get; }
    internal bool CanRequest => state is { Stopped: false } && state.Used < state.Limit;
    internal int Used => state?.Used ?? 0;
    internal int Limit => state?.Limit ?? 0;
    internal string UnavailableReason { get; private set; }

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
            UnavailableReason = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            state = null;
            UnavailableReason ??= "无法读写本场额度记录。";
            return false;
        }
    }
}
