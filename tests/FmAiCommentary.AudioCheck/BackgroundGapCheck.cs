using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundGapCheck
{
    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidDataException(message);
    }

    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var config = Path.Combine(directory, "config.json");
        var defaultConfig = PluginConfiguration.Load(config);
        Check(defaultConfig.MatchBackgroundMaxCharacters == 500, "Missing settings must default to 500.");
        var document = JsonNode.Parse(File.ReadAllText(config)).AsObject();
        foreach (var value in new[] { 0, 11, 500 })
        {
            document["matchBackgroundMaxCharacters"] = value;
            File.WriteAllText(config, document.ToJsonString());
            Check(PluginConfiguration.Load(config).MatchBackgroundMaxCharacters == value, "Stored background settings were ignored.");
        }
        document.Remove("matchBackgroundMaxCharacters");
        File.WriteAllText(config, document.ToJsonString());
        Check(PluginConfiguration.Load(config).MatchBackgroundMaxCharacters == 500, "Existing configs without the new field must use 500.");

        var roster = new[] { new MatchPlayer(21, "Home", "同名"), new MatchPlayer(23, "Home", "同名") };
        var saved = new SavedMatchHistory("2026-09-01", new[] { new SavedLeagueAppearance(21, 31, "旧俱乐部", 8) });
        var scope = BackgroundScope.For(new FixtureDisplayNames("主队", "客队", "杯赛"), "2026-09-03", roster, saved) with { Career = "a" };
        var log = new ConcurrentQueue<string>();
        var calls = 0;
        var settings = new BackgroundSearchSettings("pro", "test", "https://example.invalid/exact/messages", ModelChoice.AnthropicMessages);
        var stage = 0;
        var oldId = "";
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            calls++;
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var body = json.RootElement;
            Check(request.RequestUri.AbsoluteUri == settings.WriterEndpoint, "Must use the entire configured endpoint.");
            using var sent = JsonDocument.Parse(body.GetProperty("messages")[0].GetProperty("content").GetString());
            Check(sent.RootElement.GetProperty("saved").GetArrayLength() == 1, "Current game evidence missing during organization.");
            if (stage == 1) oldId = sent.RootElement.GetProperty("existing").EnumerateArray()
                .Single(e => e.GetProperty("text").GetString() == "队史0。").GetProperty("id").GetString();
            var teams = stage == 0 ? Enumerable.Range(0, 8).Select(i => (object)new
                { action = "add", id = "t" + i, subject = "主队", text = $"队史{i}。", source = "web", freshness = "long", title = "球队史", url = "https://example.org/club", eventDate = "1992" }).ToArray()
                : stage == 1 ? new object[] { new { action = "replace", id = oldId, subject = "主队", text = "新版队史。", source = "web", freshness = "long" } } : Array.Empty<object>();
            var player = stage == 0 ? new object[] { new { action = "add", id = "p", subject = "21", text = "球员往事。", source = "game", saveDate = saved.SavedDate } } : Array.Empty<object>();
            var general = stage == 0 ? Enumerable.Range(0, 8).Select(i => "t" + i).ToArray() : new[] { oldId, "unknown-optional" };
            var byPlayer = new JsonObject();
            if (stage == 0) byPlayer["21"] = new JsonArray("p", "t0");
            var text = JsonSerializer.Serialize(new { players = player, teams, competitions = Array.Empty<object>(), general, byPlayer });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { type = "message", role = "assistant", content = new[] { new { type = "text", text = "查阅资料后整理如下。\n```json\n" + text + "\n```" } } })) };
        }));
        using var organizer = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue);
        organizer.Prepare(scope, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("本场背景整理完成")), "Initial library missing.");
        var known = await BackgroundPlaybackCheck.Write(organizer, scope, 21);
        Check(known.StartsWith("\n可选背景：\n球员往事。\n队史0。") && known.Contains("队史7。") && known.Split("队史0。").Length == 2,
            "The writer must see the confirmed player's preferred story, followed by all eight distinct general stories.");
        var ambiguous = await BackgroundPlaybackCheck.Write(organizer, scope, 0);
        Check(!ambiguous.Contains("球员往事。") && ambiguous.Contains("队史7。"), "Ambiguous names must get general material.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21, 0) == "", "Zero must omit the entire optional block.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21, 12) == "\n可选背景：\n球员往事。", "The heading and separator must fit the player's same limit.");
        Check((await BackgroundPlaybackCheck.Write(organizer, scope, 21, 11)) == "\n可选背景：\n队史0。", "A whole item that does not fit must yield to a shorter one.");
        Check(calls == 1, "Opening the writer must never call the organizer.");
        string exact = new('界', 493);
        var exactMaterials = new MatchBackgroundMaterials(Array.Empty<SavedMatchFact>(), Array.Empty<BackgroundFact>())
            { Selected = new[] { exact + "界", exact } };
        Check(exactMaterials.Render(500) == "\n可选背景：\n" + exact, "A 501-character block must be skipped and an exact 500-character block must fit.");

        stage = 1;
        var next = scope with { Date = "2026-09-04" };
        organizer.Prepare(next, settings);
        await BackgroundPreparationCheck.Until(() => log.Count(m => m.Contains("本场背景整理完成")) == 2, "Replacement not persisted.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21) == "", "Previous match scopes cannot read current materials.");
        Check((await BackgroundPlaybackCheck.Write(organizer, next, 0)).Contains("新版队史。"), "Unknown optional IDs must not discard valid changes.");
        Check(File.Exists(Path.Combine(directory, "library.json.previous")), "Replacement must keep the previous whole library.");
        stage = 2;
        var third = scope with { Date = "2026-09-05" };
        organizer.Prepare(third, settings);
        await BackgroundPreparationCheck.Until(() => log.Count(m => m.Contains("本场背景整理完成")) == 3, "No-change selection did not persist.");
        using var offline = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue);
        offline.Prepare(third, null);
        await BackgroundPreparationCheck.Until(() => offline.ForWriting(third, 0).Render(500).Contains("新版队史。"), "Reopening did not restore no-change selections.");
        var restored = await BackgroundPlaybackCheck.Write(offline, third, 21);
        Check(restored.Contains("新版队史。") && !restored.Contains("队史0。"), "Writer must only see the replaced version.");
        // Block the destination backup path so a complete replacement cannot be installed.
        var backup = Path.Combine(directory, "library.json.previous");
        File.Move(backup, backup + ".test");
        Directory.CreateDirectory(backup);
        var fourth = scope with { Date = "2026-09-06" };
        var prior = File.ReadAllText(Path.Combine(directory, "library.json"));
        organizer.Prepare(fourth, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("背景整理失败")), "Failed save was not reported.");
        Check(prior == File.ReadAllText(Path.Combine(directory, "library.json")) &&
            (await BackgroundPlaybackCheck.Write(organizer, fourth, 0)).Contains("新版队史。"), "A failed write must retain the last usable library.");
        Directory.Delete(backup);
        File.Move(backup + ".test", backup);
        var foreign = scope with { Career = "other", Date = "2026-10-03" };
        offline.Prepare(foreign, null);
        Check(!(await BackgroundPlaybackCheck.Write(offline, foreign, 21)).Contains("球员往事。"), "Game-player evidence leaked into another save.");

        var oldFolder = Path.Combine(directory, "old");
        var subjectFolder = Path.Combine(oldFolder, new string('A', 64));
        Directory.CreateDirectory(subjectFolder);
        var oldFact = new BackgroundFact(scope.Team("Home"), "1992-01-01", "上世纪的旧主场。", "史料", "https://example.org/old", DateTime.UtcNow);
        File.WriteAllText(Path.Combine(subjectFolder, "1992-01-01.json"), JsonSerializer.Serialize(oldFact));
        var broken = Path.Combine(subjectFolder, "2000-01-01.json");
        File.WriteAllText(broken, "incomplete");
        using var migrated = new MatchBackground(oldFolder, new BackgroundSearchClient(http), log.Enqueue);
        migrated.Prepare(scope, null);
        await BackgroundPreparationCheck.Until(() => migrated.ForWriting(scope, 0).Render(500).Contains(oldFact.Text), "Usable legacy rows were not recovered.");
        Check(File.ReadAllText(broken) == "incomplete", "A broken legacy row was overwritten.");
        Console.WriteLine("Background: shared save, model changes and source dates, new and no-change selections, current player, defaults, complete block limits and offline reread.");
    }
}
