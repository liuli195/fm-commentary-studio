using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class GameDataCheck
{
    internal static async Task Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "球赛-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = new GameDataLibrary(root);
            var fixture = new GameFixture("2026-11-27", 1775, 1708, 67);
            var next = new GameFixture("2026-12-01", 1708, 1775, 67);
            var names = new FixtureDisplayNames("主队", "客队", "联赛");
            var players = new[] { new MatchPlayer(9, "Home", "同名"), new MatchPlayer(6, "Away", "同名") };
            var info = new GameMatch(1, 2026, fixture, names);
            game.Observe(info, players, new[] { new SeasonLine(9, 1775, 14, 10, 6, 5, 7.88m) });
            if (game.Previous(next).Any()) throw new Exception("A fixture has no result.");
            game.Finish(1, 3, 0);
            game.Finish(1, 3, 0);
            if (game.Previous(next).Single().HomeGoals != 3 || game.Previous(fixture).Any())
                throw new Exception("Reuse only confirmed earlier results.");
            await game.Flush();
            var path = Directory.GetFiles(root, "fixtures.json", SearchOption.AllDirectories).Single();
            if (!File.Exists(path + ".previous") || Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Length != 7)
                throw new Exception("Missing categories or last successful copy.");
            var interrupted = path + ".unfinished.tmp";
            File.WriteAllText(interrupted, "{");
            var playersPath = Directory.GetFiles(root, "players.json", SearchOption.AllDirectories).Single();
            using (var file = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(playersPath)))
            {
                var rows = file.RootElement.GetProperty("Rows");
                if (rows.GetProperty("9").GetString() != "同名" || rows.GetProperty("6").GetString() != "同名")
                    throw new Exception("Chinese names must be keyed by player identity.");
            }
            var session = new SaveHistorySession();
            session.Loading(false);
            session.ConfirmLoaded();
            session.Observe(true, false);
            var original = session.Generation;
            session.Loading(true);
            session.Failed();
            if (session.Generation != original || game.Previous(next).Length != 1) throw new Exception("A failed load lost history.");
            session.Observe(false, true);
            if (session.Generation == original) throw new Exception("Menu should isolate the next branch.");
            var branch = new GameDataLibrary(root);
            if (branch.Previous(next).Any()) throw new Exception("A load cannot inherit unverified history.");
            branch.Observe(info, players, Array.Empty<SeasonLine>());
            branch.Finish(1, 1, 2);
            await branch.Flush();
            if (Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Any(x => Path.GetFileName(x) != Path.GetFileName(x).ToLowerInvariant()))
                throw new Exception("Use lowercase names.");
            if (branch.Previous(next).Single().AwayGoals != 2 || game.Previous(next).Single().HomeGoals != 3)
                throw new Exception("Cross-load result leak.");
            File.WriteAllText(path, "{");
            game.Observe(info with { Id = 2, Fixture = next }, players, Array.Empty<SeasonLine>());
            await game.Flush();
            if (File.ReadAllText(path) == "{" || !File.Exists(path + ".previous")) throw new Exception("Recovery failed.");
            File.WriteAllText(path, "{\"Version\":99}");
            game.Finish(2, 1, 0);
            await game.Flush();
            if (!File.ReadAllText(path).Contains("99") || game.Error == null) throw new Exception("Unknown format overwritten.");
            var moved = Path.Combine(root, "迁移");
            Directory.CreateDirectory(moved);
            File.Copy(playersPath, Path.Combine(moved, "players.json"));
            if (!File.ReadAllBytes(playersPath).SequenceEqual(File.ReadAllBytes(Path.Combine(moved, "players.json"))) ||
                File.ReadAllText(playersPath).Contains(root)) throw new Exception("Relative storage must be portable.");
            var blocked = new GameDataLibrary(path);
            blocked.Observe(info, players, Array.Empty<SeasonLine>());
            await blocked.Flush();
            if (blocked.Error == null) throw new Exception("Write failure should be reported.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
