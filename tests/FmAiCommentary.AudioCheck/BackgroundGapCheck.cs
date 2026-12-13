using System;
using System.Collections.Generic;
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
        document["schemaVersion"] = 4;
        document.Remove("matchBackgroundMaxCharacters");
        File.WriteAllText(config, document.ToJsonString());
        Check(PluginConfiguration.Load(config).MatchBackgroundMaxCharacters == 500, "Existing configs without the new field must use 500.");

        var roster = new[] { new MatchPlayer(21, "Home", "同名"), new MatchPlayer(23, "Home", "同名"), new MatchPlayer(24, "Away", "特尔") { KnownRealPlayer = true } };
        var saved = new SavedMatchHistory("2026-09-01", new[] { new SavedLeagueAppearance(21, 31, "旧俱乐部", 8), new SavedLeagueAppearance(24, 32, "旧球队", 12, 2025) },
            new[] { new SavedPersonIdentity(24, "Mathys Tel", "2005-04-27") })
        {
            Season = JsonSerializer.SerializeToElement(new object[] { new { PlayerId = 24, Club = "甲俱乐部", Starts = 8, Subs = 4, Goals = 6, Assists = (int?)null, Rating = 7.25 },
                new { PlayerId = 24, Club = "乙俱乐部", Starts = 2, Subs = 1, Goals = 0, Assists = 1, Rating = (double?)null },
                new { PlayerId = 21, Goals = 1 } }),
            Meetings = JsonSerializer.SerializeToElement(new object[] { new { Date = "2026-08-28", Home = "主队", Away = "客队", HomeGoals = 0, AwayGoals = 1 },
                new { Date = "2026-08-13", Home = "主队", Away = "客队", HomeGoals = 1, AwayGoals = 2 }, new { Date = (string)null, Home = "客队", Away = "主队" } })
        };
        var scope = BackgroundScope.For(new FixtureDisplayNames("主队", "客队", "杯赛"), "2026-09-03", roster, saved) with { Career = "a", FixtureId = 100 };
        var verified = BackgroundScope.FromGame(null, "2026-09-03", roster, saved, null);
        var noBirth = BackgroundScope.FromGame(null, "2026-09-03", roster, saved with { People = null }, null);
        Check(verified.Roster.Single(p => p.KnownRealPlayer).Id == 24 && noBirth.Roster.All(p => !p.KnownRealPlayer),
            "Only a unique player with confirmed identity can receive web stories.");
        var unknown = new LibraryEntry("u", "team", "主队", "来源不明", "unknown", null, null, null, null, null, null, null, default, default, null);
        var oldGame = unknown with { Id = "old", Source = "game", Career = "old-career" };
        var untrustedLibrary = new BackgroundLibrary(new() { ["u"] = unknown, ["old"] = oldGame }, new());
        Check(!untrustedLibrary.Select(scope, 0, Array.Empty<string>()).Any(), "Old or unverified game facts leaked into new commentary.");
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
            Check(sent.RootElement.GetProperty("saved").GetArrayLength() == 2, "Current game evidence missing during organization.");
            var match = sent.RootElement.GetProperty("match");
            var archived = sent.RootElement.GetProperty("saved")[1];
            Check(!match.TryGetProperty("存档资料", out _) && match.GetProperty("已核实球员")[0].GetProperty("姓名").GetString() == "Mathys Tel" &&
                archived.GetProperty("归档年份标记_赛季起止未核实").GetInt32() == 2025 && archived.GetProperty("效力过的球队").GetString() == "旧球队" &&
                archived.GetProperty("该条历史记录的联赛出场数").GetInt32() == 12,
                "Send confirmed identity and the single canonical archive array, without duplicating saved rows in match.");
            var seasons = sent.RootElement.GetProperty("season");
            var season = seasons[0];
            Check(seasons.GetArrayLength() == 3 && seasons.EnumerateArray().All(row => row.GetProperty("存档截至").GetString() == saved.SavedDate &&
                    row.GetProperty("统计范围").GetString() == "本赛季各项赛事合计") &&
                season.GetProperty("球员编号").GetInt32() == 24 && season.GetProperty("球员").GetString() == "特尔" &&
                season.GetProperty("球队").GetString() == "甲俱乐部" && season.GetProperty("首发").GetInt32() == 8 &&
                season.GetProperty("替补出场").GetInt32() == 4 && season.GetProperty("平均评分").GetDouble() == 7.25 &&
                seasons[1].GetProperty("球队").GetString() == "乙俱乐部" && seasons[1].GetProperty("球员").GetString() == "特尔" &&
                seasons[1].GetProperty("进球").GetInt32() == 0 && seasons[1].GetProperty("平均评分").ValueKind == JsonValueKind.Null &&
                !seasons[2].TryGetProperty("球队", out _),
                "Each season row must carry its own identity, cutoff, scope and original club statistics.");
            var instructions = body.GetProperty("system").GetString();
            Check(instructions.Contains("不作为本场背景新增或选用") && instructions.Contains("仍可支持更早发生的事实"),
                "The organizer must distinguish future events from later reports about earlier events.");
            var seasonScope = sent.RootElement.GetProperty("seasonScope").GetString();
            var meetingScope = sent.RootElement.GetProperty("meetingScope").GetString();
            var meetings = sent.RootElement.GetProperty("meetings");
            var recordGroups = new[] { ("saved", "球员归档履历", "该条归档记录的联赛出场"),
                ("season", "球员赛季表现", "本赛季各项赛事合计"), ("meetings", "历史交锋", "该场比赛的主客队和比分") };
            if (calls == 1) Check(match.GetProperty("比赛日期").GetString() == scope.Date, "The fixture section must keep the current match date.");
            foreach (var (group, scene, coverage) in recordGroups)
                Check(sent.RootElement.GetProperty(group).EnumerateArray().All(row =>
                    row.GetProperty("来源").GetString().Contains("存档") && row.GetProperty("资料场景").GetString() == scene &&
                    row.GetProperty("统计范围").GetString() == coverage && row.GetProperty("存档截至").GetString() == saved.SavedDate &&
                    !row.TryGetProperty("本场参照日期", out _) &&
                    (group == "meetings" ? !row.TryGetProperty("事件日期", out _) : row.GetProperty("事件日期").ValueKind == JsonValueKind.Null)),
                    "Each record must retain its context and only its own event date, keeping the current fixture date out of the row.");
            Check(!archived.TryGetProperty("比赛日期", out _) && !season.TryGetProperty("比赛日期", out _) &&
                sent.RootElement.GetProperty("saved")[0].GetProperty("归档年份标记_赛季起止未核实").ValueKind == JsonValueKind.Null,
                "A cutoff, reference date or missing archive year must not become a historical event date.");
            Check(seasonScope.Contains("各项赛事合计") && seasonScope.Contains("球队缺失") && meetings[2].GetProperty("比赛日期").ValueKind == JsonValueKind.Null && !meetings[2].TryGetProperty("赛事", out _) && meetings[2].GetProperty("存档截至").GetString() == saved.SavedDate &&
                meetingScope.Contains("逐场日期和比分") && meetingScope.Contains("相隔天数") &&
                meetings[0].GetProperty("比赛日期").GetString() == "2026-08-28" && meetings[0].GetProperty("主队进球").GetInt32() == 0 &&
                meetings[1].GetProperty("比赛日期").GetString() == "2026-08-13" && meetings[1].GetProperty("客队进球").GetInt32() == 2,
                "The organizer needs all-competition scope and distinct dated scorelines without inferred intervals.");
            Check(season.GetProperty("进球").GetInt32() == 6 && season.GetProperty("助攻").ValueKind == JsonValueKind.Null,
                "Saved season and meeting evidence including missing fields must reach the organizer.");
            if (stage == 1) oldId = sent.RootElement.GetProperty("existing").EnumerateArray()
                .Single(e => e.GetProperty("text").GetString() == "队史0。").GetProperty("id").GetString();
            var teams = stage == 0 ? Enumerable.Range(0, 8).Select(i => (object)new
                { action = "add", id = "t" + i, subject = "主队", topic = "队史", text = $"队史{i}。", source = "web", freshness = "long", title = "球队史", url = "https://example.org/club", eventDate = "1992", publishedDate = "2026-10" }).ToArray()
                : stage == 1 ? new object[] { new { action = "replace", id = oldId, subject = "主队", topic = "队史", text = "新版队史。", source = "web", freshness = "long", title = "新版球队史", url = "https://example.org/new" } } : Array.Empty<object>();
            var player = stage == 0 ? new object[] { new { action = "add", id = "p", subject = "21", topic = "球员", text = "球员往事。", source = "game", saveDate = saved.SavedDate } } : Array.Empty<object>();
            if (stage == 3) teams = new object[] { new { action = "add", id = "unverified", subject = "主队", topic = "队史", text = "没有搜索的故事。", source = "web",
                title = "来源", url = "https://example.org/unsupported", freshness = "long" },
                new { action = "replace", id = oldId, subject = "客队", topic = "队史", text = "无网换对象及日期。", source = "web",
                    title = "编造来源", url = "https://example.org/unverified", eventDate = "1890", freshness = "recent" } };
            var general = stage == 3 ? new[] { "unverified" } : stage == 0 ? Enumerable.Range(0, 8).Select(i => "t" + i).ToArray() : new[] { oldId, "unknown-optional" };
            var byPlayer = new JsonObject();
            if (stage == 0) byPlayer["21"] = new JsonArray("p", "t0");
            if (stage == 5)
            {
                var retainedPlayer = sent.RootElement.GetProperty("existing").EnumerateArray().Single(e => e.GetProperty("text").GetString() == "球员往事。");
                byPlayer["21"] = new JsonArray(retainedPlayer.GetProperty("id").GetString());
                general = Array.Empty<string>();
            }
            if (stage == 6) general = Array.Empty<string>();
            if (stage is 7 or 8)
            {
                teams = new object[] { new { action = "add", id = "general", subject = "主队", topic = "队史", text = "新本场通用。",
                    source = stage == 7 ? "game" : "web", title = "球队史", url = "https://example.org/club", freshness = "long" } };
                player = new object[] { new { action = "add", id = "specific", subject = "21", topic = "球员", text = "新球员往事。",
                    source = stage == 7 ? "web" : "game", title = "球员史", url = "https://example.org/player", freshness = "long" } };
                general = stage == 7 ? new[] { "general" } : Array.Empty<string>();
                byPlayer["21"] = new JsonArray("specific");
            }
            var text = JsonSerializer.Serialize(new { players = player, teams, competitions = Array.Empty<object>(), general, byPlayer });
            if (stage == 4) text = new string('字', 4000) + text;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { type = "message", role = "assistant", content = (stage is 6 or 7 or 8 ? new object[] { new { type = "web_search_tool_result", content = new { type = "web_search_tool_result_error" } } } :
                    stage == 3 ? Array.Empty<object>() : new object[] {
                    new { type = "server_tool_use", name = "web_search" },
                    new { type = "web_search_tool_result", content = new[] { new { type = "web_search_result", url = "https://example.org/result" } } }
                }).Append(new { type = "text", text = "查阅资料后整理如下。\n```json\n" + text + "\n```" }).ToArray() })) };
        }));
        using var organizer = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue);
        organizer.Prepare(scope, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("本场背景整理完成")), "Initial library missing.");
        foreach (var shot in new[] { "EventShotFromAngleHope", "EventShotFromDistanceChip" })
        {
            var signals = new List<MatchSignal> { new(1, 249, shot, team: "Home", playerId: 23) };
            if (shot == "EventShotFromDistanceChip")
                signals.Add(new MatchSignal(2, 258, "EventShotHitsBar", team: "Home"));
            signals.Add(new MatchSignal(signals.Count + 1, signals.Count == 1 ? 251 : 267, "EventGoalkeeperHeld", team: "Home", playerId: 21));
            var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, signals.ToArray());
            var tactics = new TacticalCommentary();
            tactics.Observe(frame);
            var materials = tactics.BackgroundAtOpening(organizer, scope, frame, null, "上半场", roster, saved);
            Check(materials.Selected.SequenceEqual(organizer.ForWriting(scope, 0).Selected),
                $"A same-team save after {shot} cannot select player history when the shot is just outside the background window.");
        }
        foreach (var (mode, clock) in new[] { (MatchMode.Idle, 485), (MatchMode.Replay, 485),
            (MatchMode.Highlights, 481), (MatchMode.Highlights, 479) })
        {
            var tactics = new TacticalCommentary();
            var attempt = new MatchSignal(1, 480, "EventDefaultShot", team: "Home", playerId: 23);
            tactics.Observe(new MatchSnapshot(485, 0, 0, MatchMode.Highlights, new[] { attempt }));
            tactics.Observe(new MatchSnapshot(clock, 0, 0, mode, Array.Empty<MatchSignal>()));
            var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, new[]
            {
                attempt, new MatchSignal(2, 489, "EventGoalkeeperHeld", team: "Home", playerId: 21),
            });
            tactics.Observe(frame);
            var materials = tactics.BackgroundAtOpening(organizer, scope, frame, null, "上半场", roster, saved);
            Check(materials.Selected.SequenceEqual(organizer.ForWriting(scope, 21).Selected),
                $"A cut or rewind through {mode} at {clock} must detach a repeated earlier attempt from the keeper.");
        }
        foreach (var code in new[] { "EventBlockShot", "EventGoalieSpillsBall" })
        foreach (var parried in new[] { true, false })
        {
            var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, new[]
            {
                new MatchSignal(1, 480, "EventDefaultShot", team: "Home", playerId: 23),
                new MatchSignal(2, 484, code, parried ? "The goalkeeper parried the ball" : "", team: "Away", playerId: 24),
                new MatchSignal(3, 489, "EventGoalkeeperHeld", team: "Home", playerId: 21),
            });
            var tactics = new TacticalCommentary();
            tactics.Observe(frame);
            var materials = tactics.BackgroundAtOpening(organizer, scope, frame, null, "上半场", roster, saved);
            Check(materials.Selected.SequenceEqual(organizer.ForWriting(scope, 0).Selected),
                $"An uninterrupted hold after {code} must stay linked regardless of its description.");
        }
        var known = await BackgroundPlaybackCheck.Write(organizer, scope, 21);
        Check(known.StartsWith("\n可选背景：\n（存档截至2026-09-01）球员：球员往事。\n（现实资料）队史：队史0。") && known.Contains("队史7。") && known.Split("队史0。").Length == 2,
            "The writer must see the confirmed player's preferred story, followed by all eight distinct general stories.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21, code: "EventMissedPenaltyPlaced") == known,
            "A missed penalty must retain the confirmed taker's background.");
        var ambiguous = await BackgroundPlaybackCheck.Write(organizer, scope, 0);
        Check(!ambiguous.Contains("球员往事。") && ambiguous.Contains("队史7。"), "Ambiguous names must get general material.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21, 0) == "", "Zero must omit the entire optional block.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21, 31) == "\n可选背景：\n（存档截至2026-09-01）球员：球员往事。", "The heading and separator must fit the player's same limit.");
        Check((await BackgroundPlaybackCheck.Write(organizer, scope, 21, 30)) == "\n可选背景：\n（现实资料）队史：队史0。", "A whole item that does not fit must yield to a shorter one.");
        Check(calls == 1, "Opening the writer must never call the organizer.");
        string exact = new('界', 493);
        var exactMaterials = new MatchBackgroundMaterials(Array.Empty<SavedMatchFact>(), Array.Empty<BackgroundFact>())
            { Selected = new[] { exact + "界", exact } };
        Check(exactMaterials.Render(500) == "\n可选背景：\n" + exact, "A 501-character block must be skipped and an exact 500-character block must fit.");

        var late = new MatchPlayer(30, "Home", "替补甲");
        var expanded = scope with { Subjects = scope.Subjects.Concat(new[] { new BackgroundSubject("赛事", "晚到赛事", "", "赛事历史") }).ToArray(),
            Roster = roster.Append(late).ToArray(),
            Saved = new SavedMatchHistory(saved.SavedDate, saved.Rows.Append(new SavedLeagueAppearance(30, 42, "替补旧队", 3)).ToArray()) };
        organizer.Prepare(expanded, settings with { Model = "second" });
        var lateText = await BackgroundPlaybackCheck.Write(organizer, expanded, 30, name: late.Name);
        Check(lateText.IndexOf("替补旧队") >= 0 && lateText.IndexOf("替补旧队") < lateText.IndexOf("队史0。"),
            "A later confirmed substitute must receive local saved history before general material.");
        Check(!(await BackgroundPlaybackCheck.Write(organizer, expanded, 0, name: late.Name)).Contains("替补旧队"),
            "Even a unique spoken name without an event ID cannot identify a player for the writer.");
        Check(calls == 1, "Enriching a known fixture or changing the writer must not restart preparation.");
        var mixedFolder = Path.Combine(directory, "partial");
        Directory.CreateDirectory(mixedFolder);
        File.Copy(Path.Combine(directory, "library.json"), Path.Combine(mixedFolder, "library.json"));
        foreach (var mixed in new[] { 7, 8 })
        {
            stage = mixed;
            var mixedLog = new ConcurrentQueue<string>();
            using var partial = new MatchBackground(mixedFolder, new BackgroundSearchClient(http), mixedLog.Enqueue);
            partial.Prepare(scope, settings);
            await BackgroundPreparationCheck.Until(() => mixedLog.Any(m => m.Contains("本场背景整理完成")), "Partial update did not complete.");
            var material = await BackgroundPlaybackCheck.Write(partial, scope, 21);
            Check(material.Contains("新本场通用。") && (mixed == 7
                ? material.Contains("球员往事。") && material.Contains("队史0。") && !material.Contains("新球员往事。")
                : material.Contains("新球员往事。") && !material.Contains("队史0。")),
                "A successful group must be replaced while an unresolved group keeps its previous valid selections.");
        }
        stage = 1;
        var next = scope with { Date = "2026-09-04", FixtureId = 101 };
        organizer.Prepare(next, settings);
        await BackgroundPreparationCheck.Until(() => log.Count(m => m.Contains("本场背景整理完成")) == 2, "Replacement not persisted.");
        Check(await BackgroundPlaybackCheck.Write(organizer, scope, 21) == "", "Previous match scopes cannot read current materials.");
        Check((await BackgroundPlaybackCheck.Write(organizer, next, 0)).Contains("新版队史。"), "Unknown optional IDs must not discard valid changes.");
        Check(File.Exists(Path.Combine(directory, "library.json.previous")), "Replacement must keep the previous whole library.");
        stage = 2;
        var third = scope with { Date = "2026-09-05", FixtureId = 102 };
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
        var fourth = scope with { Date = "2026-09-06", FixtureId = 103 };
        var prior = File.ReadAllText(Path.Combine(directory, "library.json"));
        organizer.Prepare(fourth, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("背景整理失败")), "Failed save was not reported.");
        Check(prior == File.ReadAllText(Path.Combine(directory, "library.json")) &&
            (await BackgroundPlaybackCheck.Write(organizer, fourth, 0)).Contains("新版队史。"), "A failed write must retain the last usable library.");
        Directory.Delete(backup);
        File.Move(backup + ".test", backup);
        stage = 3;
        var noWeb = scope with { FixtureId = 104 };
        organizer.Prepare(noWeb, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("背景整理未取得结果")), "No-search fallback failed to finish.");
        Check(!(await BackgroundPlaybackCheck.Write(organizer, noWeb, 0)).Contains("没有搜索的故事。") &&
            !File.ReadAllText(Path.Combine(directory, "library.json")).Contains("没有搜索的故事。") &&
            !File.ReadAllText(Path.Combine(directory, "library.json")).Contains("无网换对象及日期。"),
            "Without an actual search result, a new web claim cannot reach the store or writer.");
        Check((await BackgroundPlaybackCheck.Write(organizer, noWeb, 0)).Contains("新版队史。"),
            "An ungrounded proposed web addition must not hide relevant local materials on a fresh fixture.");
        stage = 4;
        var failures = log.Count(m => m.Contains("背景整理失败"));
        organizer.Prepare(scope with { FixtureId = 105 }, settings);
        await BackgroundPreparationCheck.Until(() => log.Count(m => m.Contains("背景整理失败")) > failures,
            "The 4000-character limit must count the entire final answer including a prefix.");
        var finishedCalls = calls;
        organizer.Prepare(noWeb, settings);
        await Task.Delay(100);
        Check(calls == finishedCalls, "Returning to an already attempted fixture dispatched a second organizer.");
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
        var oldEntry = BackgroundLibrary.Load(oldFolder, log.Enqueue).Relevant(scope).Single(e => e.Text == oldFact.Text);
        Check(oldEntry.Title == oldFact.SourceTitle && oldEntry.Topic == null && oldEntry.EventDate == oldFact.EventDate && oldEntry.Url == oldFact.Url,
            "Converting an old archive must retain its publication title, date and URL without assigning a topic.");
        Check(File.ReadAllText(broken) == "incomplete", "A broken legacy row was overwritten.");
        stage = 0;
        var session = new SaveHistorySession();
        session.Loading(false);
        session.Observe(true, false);
        var pending = new BackgroundRosterWait();
        Check(pending.Wait(scope, 10) && pending.Wait(scope, 11) && !pending.Wait(scope, 13) &&
            pending.Wait(scope with { FixtureId = 101 }, 14), "Allow delayed game callbacks once per fixture.");
        var original = scope with { Career = session.Generation.ToString() };
        var initial = new BackgroundLibrary(new() { ["old"] = oldGame with { Career = original.MatchKey } }, new());
        Check(initial.Relevant(original).Length == 1, "Current game facts must be available.");
        Check(!initial.Relevant(original with { FixtureId = 101 }).Any(), "Same career leaked into another fixture.");
        session.Loading(true);
        session.Failed();
        Check(session.Generation.ToString() == original.Career, "Failed loads must retain the current match.");
        session.Loading(true);
        session.ConfirmLoaded();
        session.Observe(true, false);
        Check(initial.Relevant(original with { Career = session.Generation.ToString() }).Length == 0,
            "Reloaded fixtures must not reuse another session's game facts.");
        await CheckLateResponse(Path.Combine(directory, "late"), scope, settings);
        Console.WriteLine("Background: shared save, model changes and source dates, new and no-change selections, current player, defaults, complete block limits and offline reread.");
    }
    private static async Task CheckLateResponse(string directory, BackgroundScope scope, BackgroundSearchSettings settings)
    {
        var waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new ConcurrentQueue<string>();
        var calls = 0;
        HttpResponseMessage Reply(string statement)
        {
            var data = new { players = Array.Empty<object>(), teams = new[] { new { action = "add", id = "a", subject = "主队",
                topic = "赛况", text = statement, source = "game", title = "存档", saveDate = scope.Saved.SavedDate } },
                competitions = Array.Empty<object>(), general = new[] { "a" }, byPlayer = new { } };
            var reply = new { type = "message", role = "assistant", content = new[] { new { type = "text", text = JsonSerializer.Serialize(data) } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply)) };
        }
        using var http = new HttpClient(new TestHttpHandler(_ =>
        {
            if (System.Threading.Interlocked.Increment(ref calls) != 1) return Task.FromResult(Reply("新存档资料。"));
            started.TrySetResult(true);
            return waiting.Task;
        }));
        using var background = new MatchBackground(directory, new BackgroundSearchClient(http), log.Enqueue);
        background.Prepare(scope, settings);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var next = scope with { Career = "new-save", FixtureId = 200 };
        background.Prepare(next, settings);
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("本场背景整理完成")), "The new match waited for stale network work.");
        waiting.TrySetResult(Reply("绝不可带入旧资料。"));
        await BackgroundPreparationCheck.Until(() => log.Any(m => m.Contains("取消")), "The old match request was not cancelled.");
        var final = await BackgroundPlaybackCheck.Write(background, next, 0);
        Check(final.Contains("新存档资料。") && !File.ReadAllText(Path.Combine(directory, "library.json")).Contains("绝不可"),
            "A reply arriving after the save changed cannot publish its old library.");
    }

}
