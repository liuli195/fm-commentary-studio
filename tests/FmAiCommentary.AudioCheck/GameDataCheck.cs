using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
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
            session.Data = game;
            var original = session.Generation;
            session.Loading(true);
            session.Failed();
            if (session.Generation != original || session.Data.Previous(next).Length != 1) throw new Exception("A failed load lost history.");
            session.Loading(true);
            session.ConfirmLoaded();
            session.Observe(true, false);
            if (session.Data != null || session.Generation == original) throw new Exception("Reload did not isolate the game library.");
            session.Data = game;
            session.Observe(false, true);
            if (session.Data != null) throw new Exception("Menu retained a previous library.");
            if (session.Generation == original) throw new Exception("Menu should isolate the next branch.");
            var branch = session.Data = new GameDataLibrary(root);
            if (branch.Previous(next).Any()) throw new Exception("A load cannot inherit unverified history.");
            branch.Observe(info, players, Array.Empty<SeasonLine>());
            branch.Finish(1, 1, 2);
            await branch.Flush();
            if (Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).Any(x => Path.GetFileName(x) != Path.GetFileName(x).ToLowerInvariant()))
                throw new Exception("Use lowercase names.");
            if (branch.Previous(next).Single().AwayGoals != 2 || game.Previous(next).Single().HomeGoals != 3)
                throw new Exception("Cross-load result leak.");
            var lastCopy = File.ReadAllBytes(path + ".previous");
            var damaged = JsonNode.Parse(File.ReadAllText(path));
            damaged["Rows"] = null;
            File.WriteAllText(path, damaged.ToJsonString());
            game.Observe(info with { Id = 2, Fixture = next }, players, Array.Empty<SeasonLine>());
            await game.Flush();
            if (!File.ReadAllBytes(path + ".previous").SequenceEqual(lastCopy) ||
                JsonNode.Parse(File.ReadAllText(path))["Rows"].AsArray().Count != 2) throw new Exception("Recovery failed.");
            File.WriteAllText(path, "{}");
            game.Finish(2, 2, 0);
            await game.Flush();
            if (!File.ReadAllBytes(path + ".previous").SequenceEqual(lastCopy) || File.ReadAllText(path) == "{}")
                throw new Exception("Missing version did not recover.");
            var calls = 0;
            using var http = new HttpClient(new TestHttpHandler(_ =>
            {
                calls++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("""{"choices":[{"message":{"content":"{\"text\":\"无\",\"direction\":\"自然\",\"parameters\":{}}"}}]}""") });
            }));
            var model = new ModelChoice("test", "test", JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
            await new TacticalCommentary().WriteAsync(new TextModelClient(http), model,
                new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()), "赛前", names, players,
                prematchFacts: new { 已完场交锋 = session.Data.Meetings(next) }, reportWritingInput: (facts, _) =>
                {
                    var result = facts["赛前资料"]["比赛背景"]["已完场交锋"].AsArray().Single();
                    if (result["主队进球"].GetValue<int>() != 1 || result["客队进球"].GetValue<int>() != 2)
                        throw new Exception("Stale 3-0 score reached writing after a late completion.");
                });
            if (calls != 1) throw new Exception("Expected one writing request.");
            File.WriteAllText(path, "{\"Version\":99}");
            game.Observe(info with { Id = 3, Fixture = next with { Date = "2027-01-02" } }, players, Array.Empty<SeasonLine>());
            await game.Flush();
            if (!File.ReadAllText(path).Contains("99") || game.Error == null) throw new Exception("Unknown format overwritten.");
            var moved = Path.Combine(root, "迁移");
            Directory.CreateDirectory(moved);
            var source = Path.GetDirectoryName(playersPath);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(moved, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(file, copy);
                if (!File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(copy)) || File.ReadAllText(copy).Contains(root))
                    throw new Exception("Relative storage must be portable.");
            }
            var blocked = new GameDataLibrary(path);
            blocked.Observe(info, players, Array.Empty<SeasonLine>());
            await blocked.Flush();
            if (blocked.Error == null) throw new Exception("Write failure should be reported.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
