using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record GameMatch(long Id, int Season, GameFixture Fixture, FixtureDisplayNames Names,
    int? HomeGoals = null, int? AwayGoals = null);

// A confirmed load gets its own branch. The game does not expose a proven career + revision key.
internal sealed class GameDataLibrary
{
    private readonly string branch = Guid.NewGuid().ToString("N");
    private readonly string root;
    private readonly Dictionary<long, GameMatch> matches = new();
    private readonly Dictionary<int, string> players = new(), teams = new(), competitions = new();
    private readonly Dictionary<(int Season, int Player), (string Date, SeasonLine Stats)> totals = new();
    private readonly Dictionary<string, byte[]> saved = new();
    private Task writes = Task.CompletedTask;
    private readonly Action<string> report;
    private long current;
    internal string Error { get; private set; }

    internal GameDataLibrary(string folder, Action<string> report = null)
    {
        root = Path.Combine(folder, branch);
        this.report = report;
    }

    internal GameMatch[] Previous(GameFixture fixture) => matches.Values.Where(m =>
        fixture.Valid && m.HomeGoals.HasValue && m.AwayGoals.HasValue &&
        string.CompareOrdinal(m.Fixture.Date, fixture.Date) < 0 &&
        (m.Fixture.Home == fixture.Home && m.Fixture.Away == fixture.Away ||
         m.Fixture.Home == fixture.Away && m.Fixture.Away == fixture.Home))
        .OrderByDescending(m => m.Fixture.Date, StringComparer.Ordinal).Take(3).ToArray();

    internal object[] Meetings(GameFixture fixture) => Previous(fixture).Select(game =>
        (object)new { 日期 = game.Fixture.Date, 主队 = game.Names.Home, 客队 = game.Names.Away,
            赛事 = game.Names.Competition, 主队进球 = game.HomeGoals, 客队进球 = game.AwayGoals }).ToArray();

    internal void Observe(GameMatch info, IReadOnlyList<MatchPlayer> roster, SeasonLine[] stats)
    {
        var key = info.Fixture;
        if (info.Id <= 0 || info.Season <= 0 || !key.Valid || info.HomeGoals.HasValue || info.AwayGoals.HasValue) return;
        if (matches.TryGetValue(info.Id, out var known) && (known.Fixture != key || known.HomeGoals.HasValue)) return;
        current = info.Id;
        var changed = known != info;
        matches[current] = info;
        teams[key.Home] = info.Names.Home;
        teams[key.Away] = info.Names.Away;
        competitions[key.Competition] = info.Names.Competition;
        foreach (var player in roster)
        {
            if (player.Id <= 0 || string.IsNullOrWhiteSpace(player.Name)) continue;
            changed |= players.GetValueOrDefault(player.Id) != player.Name;
            players[player.Id] = player.Name;
        }
        foreach (var row in stats)
        {
            if (!roster.Any(p => p.Id == row.PlayerId && key.Team(p.Side) == row.TeamId)) continue;
            var index = (info.Season, row.PlayerId);
            changed |= totals.GetValueOrDefault(index) != (key.Date, row);
            totals[index] = (key.Date, row);
        }
        if (changed) Save(info.Season);
    }

    internal void Finish(long id, int home, int away)
    {
        if (current != id || home < 0 || away < 0 || !matches.TryGetValue(id, out var game) || game.HomeGoals.HasValue) return;
        matches[id] = game with { HomeGoals = home, AwayGoals = away };
        Save(game.Season);
    }

    internal Task Flush() => writes;

    private void Save(int season)
    {
        // Only managed copies leave the game thread. The queue serializes changes in observation order.
        var names = new Dictionary<int, string>(players);
        var clubs = new Dictionary<int, string>(teams);
        var events = new Dictionary<int, string>(competitions);
        var games = matches.Values.Where(m => m.Season == season).ToArray();
        var stats = totals.Where(p => p.Key.Season == season).Select(p => new { p.Value.Date, p.Value.Stats }).ToArray();
        writes = writes.ContinueWith(_ =>
        {
            var folder = Path.Combine(root, "seasons", season.ToString(CultureInfo.InvariantCulture));
            Store(root, "career", new { Scope = "single-load", Branch = branch });
            Store(root, "players", names);
            Store(root, "teams", clubs);
            Store(root, "competitions", events);
            Store(folder, "fixtures", games);
            Store(folder, "player-stats", stats);
            Store(folder, "team-stats", games.Where(m => m.HomeGoals.HasValue).SelectMany(m => new[]
            {
                new { m.Id, m.Fixture.Date, Team = m.Fixture.Home, Scored = m.HomeGoals, Conceded = m.AwayGoals },
                new { m.Id, m.Fixture.Date, Team = m.Fixture.Away, Scored = m.AwayGoals, Conceded = m.HomeGoals }
            }).ToArray());
        }, TaskScheduler.Default);
    }

    private void Store(string folder, string category, object rows)
    {
        var path = Path.Combine(folder, category + ".json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Branch = branch, Category = category, Rows = rows });
            if (saved.TryGetValue(path, out var last) && bytes.AsSpan().SequenceEqual(last)) return;
            Directory.CreateDirectory(folder);
            var exists = File.Exists(path);
            var recover = exists && !Readable(path, category);
            if (recover && !Readable(path + ".previous", category)) throw new InvalidDataException();
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(bytes);
                    file.Flush(true);
                }
                if (exists) File.Replace(temp, path, recover ? null : path + ".previous");
                else File.Move(temp, path);
                saved[path] = bytes;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception e)
        {
            var message = $"游戏资料 {category} 保存失败，保留原文件：{e.GetType().Name}。";
            if (Error == null) report?.Invoke(message);
            Error = message;
        }
    }

    private bool Readable(string path, string category)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number)) return false;
            if (number != 1) throw new InvalidDataException();
            if (!root.TryGetProperty("Branch", out var id) || id.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("Category", out var kind) || kind.ValueKind != JsonValueKind.String) return false;
            if (id.GetString() != branch || kind.GetString() != category) throw new InvalidDataException();
            var expected = category is "fixtures" or "player-stats" or "team-stats" ? JsonValueKind.Array : JsonValueKind.Object;
            if (!root.TryGetProperty("Rows", out var rows) || rows.ValueKind != expected) return false;
            // This branch is single-writer. Never promote an externally damaged file to the last successful copy.
            return !saved.TryGetValue(path, out var original) || File.ReadAllBytes(path).AsSpan().SequenceEqual(original);
        }
        catch (JsonException) { return false; }
    }
}
