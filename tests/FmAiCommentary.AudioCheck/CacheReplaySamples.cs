using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class CacheReplaySamples
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly string[] Formats = { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages };
    private static readonly DateTime Now = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
    private const string EmptyRevision = """{"players":[],"teams":[],"competitions":[],"general":[],"byPlayer":{}}""";
    private const string WriterAnswer = """{"text":"南岸正在调整节奏。","direction":"自然","parameters":{},"canDeferAcrossHighlight":false}""";

    internal static async Task CheckPromptOrder()
    {
        var teams = new FixtureDisplayNames("远湾联合", "峰林竞技", "滨海挑战杯");
        var nextTeams = new FixtureDisplayNames("远湾联合", "海湾竞技", "滨海挑战杯");
        var roster = new[] { new MatchPlayer(1, "Home", "陈澄"), new MatchPlayer(2, "Away", "许安") };
        var nextRoster = roster.Append(new MatchPlayer(3, "Home", "周淮")).ToArray();
        const string general = "远湾联合的老看台由志愿者修建。";
        const string career = "周淮曾为东港队在联赛出场七次。";
        var materials = new MatchBackgroundMaterials(Array.Empty<SavedMatchFact>(), Array.Empty<BackgroundFact>())
        { Selected = new[] { general, career } };
        var saved = new SavedMatchHistory("2026-11-03",
            new[] { new SavedLeagueAppearance(3, 71, "东港队", 7, 2025),
                new SavedLeagueAppearance(2, 72, "临海队", 12, 2025), new SavedLeagueAppearance(4, 73, "石港队", 15, 2025) },
            new[] { new SavedPersonIdentity(3, "周淮", "2000-01-02") });

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        foreach (var format in Formats)
        {
            var endpoint = format switch
            {
                ModelChoice.ChatCompletions => "https://api.deepseek.com/chat/completions",
                ModelChoice.Responses => "https://api.deepseek.com/responses",
                _ => "https://api.deepseek.com/anthropic/v1/messages"
            };
            var choice = new ModelChoice("replay", "replay", new JsonObject
            { ["model"] = "deepseek-flash", ["apiType"] = format, ["endpoint"] = endpoint, ["apiKey"] = "sample-only" });
            var tactical = new TacticalCommentary();
            var signals = Enumerable.Range(1, 255).Select(i => new MatchSignal(i, i * 10,
                i == 255 ? "EventGoal" : "EventDefaultShot", team: "Home", playerText: "陈澄", playerId: 1)).ToArray();
            signals[1] = new MatchSignal(2, 12, "EventGreatSaveHeld", team: "Home", playerId: 1, playerText: "陈澄");
            signals[2] = new MatchSignal(3, 13, "EventBlockShot", team: "Home", playerId: 1);
            signals[3] = new MatchSignal(4, 14, "EventGreatSaveHeld", team: "Away", playerId: 2);
            signals[4] = new MatchSignal(5, 50, "EventCrossLowNearPostFromLeftFirstTime", team: "Away", playerId: 2);
            signals[5] = new MatchSignal(6, 60, "EventSilentClearCutChance", team: "Away", playerId: 2);
            signals[6] = new MatchSignal(7, 70, "EventGoalScored", team: "Away");
            signals[7] = new MatchSignal(8, 80, "EventGreatAssist", team: "Away", playerId: 2);
            signals[8] = new MatchSignal(9, 90, "EventHeadIt", team: "Away", playerId: 2);
            signals[9] = new MatchSignal(10, 100, "EventDefaultShot", team: "Away", playerId: 2);
            signals[10] = new MatchSignal(11, 101, "EventGreatSaveHeld", team: "Away", playerId: 2);
            signals[11] = new MatchSignal(12, 102, "EventBlockShot", team: "Home", playerId: 1);
            var kickoff = new MatchSnapshot(2600, 1, 0, MatchMode.Highlights, signals);
            tactical.Observe(kickoff);
            tactical.MarkFixedSpoken(new CommentaryCue(CommentaryScene.Goal, "EventGoal", 2550, 0), "固定录音样例。");
            tactical.MarkSpoken("智能实播样例。");
            tactical.ObserveStatistics(new(2600, 1, 0, new Dictionary<string, double> { ["shots"] = 255, ["UnknownMetric"] = 8 },
                new Dictionary<string, double> { ["shots"] = 0 }));

            string[] CheckWritingPrompt(JsonNode body)
            {
                const string reminder = "请注意同音字可能造成的听觉歧义，避免听众仅凭声音误解比赛事实。";
                var parts = (body["input"] ?? body["messages"]).AsArray()
                    .Select(message => message["content"] is JsonArray content ? content[0]["text"].GetValue<string>() : message["content"].GetValue<string>()).ToArray();
                var rules = parts[0].IndexOf("【输出规范】\n\n", StringComparison.Ordinal);
                Check(rules >= 0 && parts[0][rules..].Contains("\n\n" + reminder + "\n\n只返回一个 JSON ") &&
                    string.Concat(parts).Split(reminder).Length == 2,
                    $"{format}: include the homophone reminder once in the shared output rules before the response format.");
                return parts;
            }

            async Task<string[]> Write(MatchSnapshot frame, FixtureDisplayNames names, MatchPlayer[] players,
                (CommentaryCue, string)? highlight = null)
            {
                JsonNode body = null;
                using var http = Capture("写词", format, 0, WriterAnswer, null, request => body = request);
                var line = await tactical.WriteAsync(new TextModelClient(http), choice, frame, "上半场", names, players,
                    highlight: highlight, matchDate: "2026-11-07", materials: materials);
                Check(line?.Text == "南岸正在调整节奏。", $"{format}: the existing reply must still reach the writer.");
                return CheckWritingPrompt(body);
            }

            var beforeRosterArrives = await Write(kickoff, teams, Array.Empty<MatchPlayer>());
            var before = await Write(kickoff, teams, roster);
            var substitution = new MatchSignal(256, 3790, "EventSubstitution", team: "Home", incomingPlayers: new[] { nextRoster[2] });
            var corrected = new MatchSignal(257, 3800, "EventGoalDisallowed", team: "Home", playerText: "陈澄", playerId: 1);
            var current = new MatchSnapshot(3800, 0, 0, MatchMode.Highlights, new[] { substitution, corrected });
            tactical.Observe(current);
            tactical.ObserveStatistics(new(3800, 0, 0, new Dictionary<string, double> { ["shots"] = 256 },
                new Dictionary<string, double> { ["shots"] = 0 }));
            var cue = new CommentaryCue(CommentaryScene.Goal, corrected.Code, current.Clock, 0) { Team = "Home", Player = "陈澄" };
            const string original = "裁判判定，陈澄进球无效。";
            tactical.MarkFixedSpoken(cue, original);
            tactical.MarkSpoken(original);
            var after = await Write(current, teams, nextRoster, (cue, original));
            var correctedRoster = new[] { roster[0], new MatchPlayer(4, "Away", "莫平") };
            var withRemoval = await Write(current, teams, correctedRoster, (cue, original));
            tactical.Reset();
            var nextMatch = new MatchSnapshot(300, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
            tactical.Observe(nextMatch);
            var next = await Write(nextMatch, nextTeams, correctedRoster);
            Check(before[0] == after[0] && after[0] == next[0] && before[0].Contains("改判后的旧进球") &&
                !before[0].Contains("峰林竞技"), $"{format}: rules must survive roster changes, opponents and the history boundary.");
            Check(before[^1].EndsWith("【本次写词任务】\n根据当前比赛数据和走势进行战术分析和点评，写一段符合解说风格的中文解说词。可选背景用不用、用哪条，由你决定。") &&
                after[^1].EndsWith($"【本次写词任务】\n请针对这个精彩镜头写一段能自然接在「{original}」后面的战术分析或点评。不要用类似的解说台词复述已播台词的内容，要求已播台词+战术分析整段衔接流程自然。") &&
                after.Sum(part => part.Split(original, StringSplitOptions.None).Length - 1) == 1,
                $"{format}: the current task must use the agreed wording, with the previous line only in the highlight task.");
            Check(before[^1].Contains("{\"对应事件时间刻\":2550,\"对应事件时间\":\"10:12\",\"台词\":\"固定录音样例。\"}") &&
                before[^1].Contains("{\"时间刻\":2600,\"比赛时间\":\"10:24\",\"台词\":\"智能实播样例。\"}"),
                $"{format}: distinguish the fixed clip's event time from the latest live observation at commentary playback.");
            Check(before[0].Contains("【输出规范】\n\n正文最多 60 个字符，汉字、数字、字母、空格和标点各算 1 个。") &&
                string.Concat(before).Split("正文最多").Length == 2 && string.Concat(after).Split("正文最多").Length == 2,
                $"{format}: state the converted limit in ordinary characters in the shared output rules.");
            Check(before[1] == after[1] && before[1].Contains("陈澄") && !before[1].Contains("峰林竞技") &&
                after[^1].Contains("\"球员编号\":3"), $"{format}: stable player identifiers must precede fixture facts and a lineup change belongs in the current scene.");
            Check(beforeRosterArrives[1].EndsWith("[]") && before[1].Contains("许安") &&
                next[1].Contains("莫平") && !next[1].Contains("许安") &&
                next[^1].Split('\n')[1].EndsWith(",null]"),
                $"{format}: allow the roster to arrive late and reset initial identities for the next match.");
            Check(withRemoval[1] == before[1] &&
                withRemoval[^1].Contains("\"移除\":[{\"球队\":\"客队\",\"球员编号\":2,\"姓名\":\"许安\"}]") &&
                withRemoval[^1].Contains("\"补充\":[{\"球队\":\"客队\",\"球员编号\":4,\"姓名\":\"莫平\"}]"),
                $"{format}: send both removal and replacement against the initial list.");
            var afterHistory = after.Skip(3).SkipLast(1).ToArray();
            Check(afterHistory[10].EndsWith(",null,null,null]") &&
                afterHistory[11].EndsWith(",\"峰林竞技\",\"远湾联合\"]") &&
                after.Any(part => part.Contains("\"未确认统计（项目和单位未知）\":[8]")) &&
                afterHistory[1].EndsWith(",null,null,null]") &&
                afterHistory[3].EndsWith(",\"远湾联合\",\"峰林竞技\"]") &&
                after[^1].Contains("\"进球无效\""), $"{format}: omit conflicting sides, retain verified sides and the ruling result.");
            Check(afterHistory[4].EndsWith("\"传球方\",\"许安\",\"从左路第一时间低球传向前点\",null,null,null,null]") &&
                afterHistory[5].EndsWith("\"机会方\",\"许安\",\"获得绝佳机会\",null,null,null,null]") &&
                afterHistory[6].EndsWith("\"游戏报告的进球队\",null,\"游戏报告进球\",\"报告进球\",null,null,null]") &&
                afterHistory[7].EndsWith("\"助攻方\",\"许安\",\"精彩助攻\",null,null,null,null]") &&
                afterHistory[8].EndsWith("\"触球方\",\"许安\",\"头球触球\",null,null,null,null]"),
                $"{format}: keep the verified actors separate from the unknown scorer.");
            Check(afterHistory.Take(255).SequenceEqual(before.Skip(3).SkipLast(1)),
                $"{format}: keep earlier history in the same positions past 256 records.");
            Check(afterHistory.Length == 257 && afterHistory.Take(256).All(part => !part.Contains('\n')) &&
                afterHistory[^1].Split('\n').Length == 2, $"{format}: retain 256 individual rows and one continuation.");
            Check(afterHistory.SelectMany(part => part.Split('\n'))
                .Count(row => row.StartsWith("[\"镜头\",")) == 257, $"{format}: keep all 257 observations.");
            Check(string.Join('\n', after).Contains("\"统计\",2600,1,0,{\"射门（次）\":255,\"未确认统计（项目和单位未知）\":[8]}") &&
                after.Any(part => part.Contains("[\"镜头\",2550,\"10:12\",255,\"进球提示\",\"远湾联合\",null,\"陈澄\",\"进球提示\",null,null,null,null]")) &&
                after.Any(part => part.Contains("[\"镜头\",10,\"00:02\",1,\"射门\",\"远湾联合\",\"射门方\",\"陈澄\",\"射门\",null,null,\"远湾联合\",\"峰林竞技\"]")) &&
                after.Any(part => part.Contains("\"门将抱住射门来球\",\"远湾联合\",\"扑救方\",null,")) &&
                after.Any(part => part.Contains("\"封堵射门\",\"远湾联合\",\"防守方\",null,")) &&
                after.Any(part => part.Contains("\"门将抱住射门来球\",\"峰林竞技\",\"扑救方\",\"许安\",")) &&
                after.Any(part => part.Contains("\"换人\",\"远湾联合\",\"换人方\",\"周淮\",\"换人\",null,[\"周淮\"]")) &&
                after[^1].Contains("[\"上半场\",3800,\"15:12\",0,0,") && after[^1].Contains(original) &&
                after[^1].Contains("进球判罚") && after[^1].Contains(general) && after[^1].Contains(career) &&
                next[2].Contains("海湾竞技") && !next[2].Contains("峰林竞技") && next.Length == 4,
                $"{format}: keep statistics, substitution, corrected score, real names and both kinds of background.");

            void CheckSceneOnly(JsonObject request, string use)
            {
                var payload = request.ToJsonString(Json);
                Check(!request.ContainsKey("tools") && !request.ContainsKey("tool_choice") && !payload.Contains("背景") &&
                    !payload.Contains(general) && !payload.Contains(career) && !payload.Contains("网页"),
                    $"{format}/{use}: a formal request must not contain background guidance, facts, or search tools.");
            }

            foreach (var modelName in new[] { "deepseek-flash", "plain-writer" })
            foreach (var sceneMaterials in new[] { null, new MatchBackgroundMaterials(Array.Empty<SavedMatchFact>(), Array.Empty<BackgroundFact>()) })
            {
                var sceneModel = new ModelChoice("scene", "scene", new JsonObject
                { ["model"] = modelName, ["apiType"] = format, ["endpoint"] = endpoint, ["apiKey"] = "sample-only" });
                JsonObject request = null;
                using var http = Capture("写词", format, 0, WriterAnswer, null, body => request = body.AsObject());
                var scene = new TacticalCommentary();
                scene.Observe(kickoff);
                scene.Observe(current);
                var line = await scene.WriteAsync(new TextModelClient(http), sceneModel, current, "上半场", teams, nextRoster,
                    highlight: (cue, original), matchDate: "2026-11-07", materials: sceneMaterials);
                var payload = request.ToJsonString(Json);
                Check(line?.Text == "南岸正在调整节奏。" && payload.Contains(original) &&
                    payload.Contains("进球判罚") && payload.Contains("周淮"),
                    $"{format}/{modelName}: keep the current scene and deliver the reply.");
                CheckSceneOnly(request, modelName);
            }

            const string recordingAnswer = """{"text":"{球员}精彩进球！","direction":"兴奋","parameters":{}}""";
            using (var http = Capture("单条固定录音写词", format, 0, recordingAnswer, null, body => CheckSceneOnly(body.AsObject(), "single recording")))
            {
                var line = await AdaptiveLineWriter.WriteAsync(new TextModelClient(http), choice, CommentaryScene.Goal, "goal", default);
                Check(line.Text == "精彩进球！", $"{format}: a formally requested recording must still accept the reply.");
            }
            const string batchAnswer = """[{"taskId":"01","text":"{球员}精彩进球！","direction":"兴奋","parameters":{}}]""";
            var folder = Directory.CreateTempSubdirectory("fm-prompt-writer-");
            try
            {
                var versions = new List<string>();
                var settings = new PromptSettingsFile(folder.FullName, versions.Add);
                var path = Path.Combine(folder.FullName, "prompts.json");
                string sent = null;
                void CapturePrompt(JsonNode body)
                {
                    CheckWritingPrompt(body);
                    sent = body.ToJsonString(Json);
                }
                using var single = Capture("单条", format, 0, recordingAnswer, null, CapturePrompt);
                using var batch = Capture("打底", format, 0, batchAnswer, null, CapturePrompt);
                var singleWriter = new TextModelClient(single, prompts: settings);
                File.WriteAllText(path, """{"精彩镜头写词":"亮点专用","点名正文衔接":"点名专用{球员}"}""");
                await AdaptiveLineWriter.WriteAsync(singleWriter, choice, CommentaryScene.Goal, "goal", default, "整体风格");
                Check(sent.Split("点名专用{球员}").Length == 2, $"{format}: a goal must request the configured dual-use script once.");
                Check(sent.Contains("亮点专用") && sent.Contains("整体风格") && !sent.Contains("精彩镜头：") &&
                    sent.Contains("正文最多 90 个字符"), $"{format}: edited single highlight prompt missing.");
                File.WriteAllText(path, """{"普通镜头写词":"常规专用","写词情绪":{"固定解说":"固定语气","智能解说":"智能语气"}}""");
                await AdaptiveLineWriter.WriteAsync(new TextModelClient(batch, prompts: settings), choice,
                    new[] { new AdaptiveWritingTask(CommentaryScene.ImportantChallenge, "importantchallenge", 1, null, Initial: true),
                        new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 1, null) }, default);
                Check(sent.Split("{球员}").Length == 2 && sent.IndexOf("{球员}", StringComparison.Ordinal) > sent.IndexOf("任务 02：", StringComparison.Ordinal),
                    $"{format}: only the goal in this mixed batch should request a callout.");
                Check(sent.Contains("常规专用") && sent.Contains("精彩镜头：") && sent.Contains("正文最多 22 个字符") &&
                    sent.Contains("固定语气") && !sent.Contains("智能语气") && !sent.Contains("亮点专用"),
                    $"{format}: mixed batch should keep scene rules separate.");
                await AdaptiveLineWriter.WriteAsync(singleWriter, choice, CommentaryScene.Goal, "goal", default);
                Check(sent.Contains("固定语气") && !sent.Contains("常规专用"), $"{format}: edits must apply on the next request.");
                using var shot = Capture("射门被挡", format, 0, recordingAnswer.Replace("精彩进球！", "起脚打门被挡！"), null, CapturePrompt);
                await AdaptiveLineWriter.WriteAsync(new TextModelClient(shot, prompts: settings), choice, CommentaryScene.BlockedShot, "shotblockedsequence", default);
                Check(sent.Contains("点名对象是射门者"), $"{format}: shared blocked-shot pool must describe the shooter.");
                using var block = Capture("封堵", format, 0, recordingAnswer.Replace("精彩进球！", "封堵了射门！"), null, CapturePrompt);
                await AdaptiveLineWriter.WriteAsync(new TextModelClient(block, prompts: settings), choice, CommentaryScene.BlockedShot, "blockedshot", default);
                Check(sent.Contains("点名对象是完成防守动作的球员"), $"{format}: dedicated block should name the defender.");
                Check(versions.Any(note => note.Contains("固定写词") && note.Contains(settings.Read().Version)),
                    $"{format}: missing settings version for the actual writing task.");
                using var live = Capture("智能解说", format, 0, WriterAnswer, null, CapturePrompt);
                var liveWriter = new TextModelClient(live, prompts: settings);
                foreach (var modelName in new[] { "deepseek-flash", "plain-writer" })
                {
                    var model = new ModelChoice("test", "test", new JsonObject
                    { ["model"] = modelName, ["apiType"] = format, ["endpoint"] = endpoint, ["apiKey"] = "sample-only" });
                    File.WriteAllText(path, """{"赛前介绍":"开场专用","普通战术分析":"定时专用","精彩镜头点评":"点评专用","写词情绪":{"固定解说":"固定语气","智能解说":"智能语气"}}""");
                    var scene = new TacticalCommentary();
                    await scene.WriteAsync(liveWriter, model, kickoff, "赛前", teams, roster);
                    Check(sent.Contains("开场专用") && !sent.Contains("定时专用") && !sent.Contains("点评专用") &&
                        sent.Contains("首发名单") && sent.Contains("智能语气") && !sent.Contains("固定语气"),
                        $"{format}/{modelName}: edited introduction missing or mixed with another task.");
                    await scene.WriteAsync(liveWriter, model, current, "上半场", teams, roster);
                    Check(sent.Contains("定时专用") && !sent.Contains("开场专用") && !sent.Contains("点评专用") &&
                        sent.Contains("智能语气") && sent.Contains("canDeferAcrossHighlight"), $"{format}: tactical prompt missing.");
                    Check(versions.Any(note => note.Contains("普通战术分析") && note.Contains(settings.Read().Version)),
                        $"{format}: missing tactical settings version.");
                    foreach (var edit in new[] { "点评专用", "点评专用「{原播报}」" })
                    {
                        File.WriteAllText(path, new JsonObject { ["精彩镜头点评"] = edit }.ToJsonString());
                        await scene.WriteAsync(liveWriter, model, current, "上半场", teams, roster, highlight: (cue, original));
                        Check(sent.Contains("点评专用") && sent.Split(original).Length == 2 && !sent.Contains("{原播报}") &&
                            !sent.Contains("定时专用") && !sent.Contains("智能语气"), $"{format}: keep actual previous speech exactly once.");
                    }
                }
            }
            finally { folder.Delete(true); }
            using (var http = Capture("批量固定录音写词", format, 0, batchAnswer, null, body => CheckSceneOnly(body.AsObject(), "batch recording")))
            {
                var lines = await AdaptiveLineWriter.WriteAsync(new TextModelClient(http), choice,
                    new[] { new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 1, null) }, default);
                Check(lines.Single().Single().Text == "精彩进球！", $"{format}: a formally requested batch must still accept the reply.");
            }
            using (var http = Capture("连接测试", format, 0, "好", null, body => CheckSceneOnly(body.AsObject(), "connection test")))
            {
                var connection = new ModelConnectionTest(ModelChoices.Text, new TextModelClient(http), null);
                await connection.TestAsync(new JsonObject
                { ["model"] = "deepseek-flash", ["apiType"] = format, ["endpoint"] = endpoint, ["apiKey"] = "sample-only" });
                Check(connection.Status == "连接成功", $"{format}: the connection test must still succeed.");
            }

            async Task<(string Rules, JsonObject Input)> Organize(FixtureDisplayNames names, MatchPlayer[] players)
            {
                JsonNode body = null;
                var scope = BackgroundScope.For(names, "2026-11-07", players.Select(p => p with { KnownRealPlayer = true }).ToArray(), saved)
                    with { SavedFacts = saved.For("2026-11-07", players) };
                var existing = BackgroundLibrary.Objects(scope).Where(group => group.Key is "team" or "competition")
                    .SelectMany(group => group.Value.Select(subject => new LibraryEntry(group.Key + "/" + subject, group.Key,
                        subject, "已查证资料", "web", "球队档案", "https://example.org/archive", null, null, null, null, "long", Now, Now, null))).ToArray();
                using var http = Capture("背景整理", format, 0, EmptyRevision, null, request => body = request, nativeBackground: true);
                await new BackgroundSearchClient(http).Organize(scope, existing,
                    new BackgroundSearchSettings("deepseek-flash", "sample-only", endpoint, format), Now, _ => { }, CancellationToken.None);
                var input = format == ModelChoice.Responses ? body["input"][0]["content"][0]["text"] : body["messages"].AsArray().Last()["content"];
                var rules = format == ModelChoice.Responses ? body["instructions"] : format == ModelChoice.AnthropicMessages
                    ? body["system"] : body["messages"][0]["content"];
                return (rules.GetValue<string>(), JsonNode.Parse(input.GetValue<string>()).AsObject());
            }

            var firstBackground = await Organize(teams, nextRoster);
            var nextBackground = await Organize(nextTeams, correctedRoster.Append(nextRoster[^1]).ToArray());
            Check(firstBackground.Rules == nextBackground.Rules && firstBackground.Rules.Contains("本场名单中的球员为曾效力") &&
                !firstBackground.Input["organizingGuidance"].GetValue<string>().Contains("本场名单中的球员为曾效力") &&
                firstBackground.Input.Last().Key == "match", $"{format}: keep standing guidance ahead of varying match and web facts.");
            Check(firstBackground.Input.Take(4).Select(field => field.Key).SequenceEqual(new[] { "seasonScope", "meetingScope", "homeSaved", "sharedExisting" }) &&
                JsonNode.DeepEquals(firstBackground.Input["homeSaved"], nextBackground.Input["homeSaved"]) &&
                nextBackground.Input["homeSaved"].AsArray().Any(row => row["球员"].GetValue<string>() == "周淮"),
                $"{format}: keep unchanged archive data before the opponent.");
            Check(firstBackground.Input["sharedExisting"].AsArray().Count == 2 &&
                JsonNode.DeepEquals(firstBackground.Input["sharedExisting"], nextBackground.Input["sharedExisting"]) &&
                firstBackground.Input["existing"].AsArray().Single()["subject"].GetValue<string>() == "峰林竞技" &&
                nextBackground.Input["existing"].AsArray().Single()["subject"].GetValue<string>() == "海湾竞技" &&
                firstBackground.Input["saved"].AsArray().Single()["球员"].GetValue<string>() == "许安" &&
                nextBackground.Input["saved"].AsArray().Single()["球员"].GetValue<string>() == "莫平",
                $"{format}: keep stable and changing library facts once, attached to their original subjects.");
            var backgroundInput = nextBackground.Input.ToJsonString(Json);
            Check(backgroundInput.Contains("海湾竞技") && backgroundInput.Contains("周淮"), $"{format}: keep opponent and roster.");
            Check(backgroundInput.Contains("东港队"), $"{format}: keep saved history.");
            Check(backgroundInput.Contains("https://example.org/native-team-story") &&
                nextBackground.Input["organizingGuidance"].GetValue<string>().Contains("网页部分的完整格式示例"),
                $"{format}: keep web source and example.");
            Console.WriteLine($"{format}: substitution, overturned goal, opponent change, 257 observations, saved and web background passed.");
        }
    }

    internal static Task CheckReplies(string path, bool requireBackgroundPreservation, bool fixtureSwitch = false)
    {
        using var replies = JsonDocument.Parse(File.ReadAllText(path));
        var recorded = replies.RootElement.EnumerateArray().ToDictionary(
            row => (row.GetProperty("kind").GetString(), row.GetProperty("format").GetString(), row.GetProperty("index").GetInt32()),
            row => row.TryGetProperty("answer", out var answer) ? answer.GetString() : null);
        if (requireBackgroundPreservation && (recorded.Count != Formats.Length ||
            Formats.Any(format => !recorded.ContainsKey(("背景整理", format, 3)))))
            throw new InvalidDataException("Pass the three recorded background replies for fixture index 3.");
        return Run(true, recorded, requireBackgroundPreservation, nativeBackground: fixtureSwitch, fixtureSwitch: fixtureSwitch);
    }

    internal static async Task Run(bool optimized,
        IReadOnlyDictionary<(string Kind, string Format, int Index), string> replies = null, bool requireBackgroundPreservation = false,
        bool nativeBackground = false, bool fixtureSwitch = false)
    {
        var roster = Enumerable.Range(1, 22).Select(id => new MatchPlayer(id, id <= 11 ? "Home" : "Away",
            new[] { "陈澄", "许安", "周淮", "季平", "方宁", "林松", "杜卓", "赵青", "陆远", "严嘉", "吴白",
                "孔宜", "秦旭", "姜恒", "孟行", "邵明", "白凡", "段含", "金扬", "莫东", "顾南", "唐哲" }[id - 1])).ToArray();
        var teams = new FixtureDisplayNames("远湾联合", "峰林竞技", "滨海挑战杯");
        var nextTeams = new FixtureDisplayNames(teams.Home, "海湾竞技", teams.Competition);
        var nextRoster = roster.Take(11).Concat(new[] { "齐云", "柯东", "梁川", "冯远", "郑石", "徐望",
            "黎青", "苏涛", "钟林", "高晨", "贺远" }.Select((name, i) => new MatchPlayer(112 + i, "Away", name))).ToArray();
        var updatedRoster = nextRoster.Take(21).Append(new MatchPlayer(123, "Away", "高越")).ToArray();
        var recordedPlayers = roster.Concat(updatedRoster.Skip(11)).Append(nextRoster[^1]).ToArray();
        var saved = new SavedMatchHistory("2026-11-03", recordedPlayers.Select(p =>
            new SavedLeagueAppearance(p.Id, p.Id <= 11 ? 71 : 72, p.Id <= 11 ? "东港队" : "临海队", p.Id + 4, 2025)).ToArray(),
            recordedPlayers.Select(p => new SavedPersonIdentity(p.Id, p.Name, "2000-01-02")).ToArray());
        var background = new MatchBackgroundMaterials(saved.For("2026-11-07", roster), Array.Empty<BackgroundFact>())
        {
            Selected = new[] { "远湾联合在上赛季联赛收官时换了主教练。", "陈澄曾为东港队在联赛出场5次。",
                "峰林竞技的球迷在本地旧码头一带设有常年开放的俱乐部展览。" }
        };
        foreach (var format in Formats)
        {
            var endpoint = !optimized ? "https://example.invalid/replay" : format switch
            {
                ModelChoice.ChatCompletions => "https://api.deepseek.com/chat/completions",
                ModelChoice.Responses => "https://api.deepseek.com/responses",
                _ => "https://api.deepseek.com/anthropic/v1/messages"
            };
            var choice = new ModelChoice("replay", "replay", new JsonObject { ["model"] = "deepseek-flash", ["apiType"] = format,
                ["endpoint"] = endpoint, ["apiKey"] = "sample-only" });
            var tactical = new TacticalCommentary();
            var events = new (int Clock, int HomeGoals, int AwayGoals, string Code, string Side, int Player)[]
            {
                (500, 0, 0, "EventDefaultShot", "Home", 1),
                (1250, 0, 0, "EventDefaultShot", "Away", 20),
                (2625, 1, 0, "EventGoal", "Home", 11),
                (3125, 0, 0, "EventGoalDisallowed", "Home", 11),
                (6200, 0, 1, "EventGoal", "Away", 19),
                (8600, 0, 1, "EventDefaultShot", "Home", 7),
                (10800, 1, 1, "EventGoal", "Home", 5),
                (12250, 1, 1, "EventDefaultShot", "Home", 1),
                (13375, 1, 1, "EventDefaultShot", "Away", 15),
                (14650, 1, 2, "EventGoal", "Away", 20),
                (15500, 1, 2, "EventDefaultShot", "Home", 4),
                (17000, 2, 2, "EventGoal", "Home", 6),
                (18500, 1, 2, "EventGoalDisallowed", "Home", 6),
                (20000, 2, 2, "EventGoal", "Home", 8),
                (21750, 2, 2, "EventDefaultShot", "Away", 22),
                (1100, 0, 0, "EventDefaultShot", "Home", 9)
            };
            var eventOrder = fixtureSwitch ? new[] { 0, 1, 2, 0, 1, 2, 2, 3 } : Enumerable.Range(0, events.Length).ToArray();
            var switchReplayIndex = new[] { 0, -1, 1, 2, -1, 3, 4, 5 };
            for (var step = 0; step < eventOrder.Length; step++)
            {
                var i = eventOrder[step];
                var replayIndex = fixtureSwitch ? switchReplayIndex[step] : i;
                var changedOpponent = fixtureSwitch && step >= 3;
                var changedRoster = fixtureSwitch && step >= 6;
                if (fixtureSwitch && step == 3) tactical.Reset();
                var currentTeams = changedOpponent ? nextTeams : teams;
                var players = changedRoster ? updatedRoster : changedOpponent ? nextRoster : roster;
                var e = events[i];
                var player = players[e.Player - 1];
                var signal = new MatchSignal(i + 1, e.Clock, e.Code, team: e.Side, playerText: player.Name, playerId: player.Id);
                var frame = new MatchSnapshot(e.Clock, e.HomeGoals, e.AwayGoals, MatchMode.Highlights, new[] { signal },
                    competition: teams.Competition);
                tactical.Observe(frame);
                tactical.ObserveStatistics(new(e.Clock, e.HomeGoals, e.AwayGoals,
                    new Dictionary<string, double> { ["shots"] = i == events.Length - 1 ? 2 : i + 2 },
                    new Dictionary<string, double> { ["shots"] = i == events.Length - 1 ? 0 : i + 1 }));
                var scene = e.Code is "EventGoal" or "EventGoalDisallowed" ? CommentaryScene.Goal : CommentaryScene.ShotMissSequence;
                var original = e.Code == "EventGoalDisallowed" ? $"裁判认定，{player.Name}的进球无效。" :
                    e.Code == "EventGoal" ? $"球进了！{player.Name}破门！" : $"{player.Name}起脚！";
                var cue = new CommentaryCue(scene, e.Code, e.Clock, 0) { Team = e.Side, Player = player.Name };
                (CommentaryCue, string)? highlight = i is 0 or 5 or 7 or 14 ? null : (cue, original);
                if (i == 6)
                    tactical.ObserveTrend(new CommentaryCue(CommentaryScene.RepeatedChances, "sample", e.Clock, 0) { Team = "Home" });
                if (highlight.HasValue && (!fixtureSwitch || step != 6)) tactical.MarkFixedSpoken(cue, original);
                var materials = background with { Selected = background.Selected.Where(text => !text.Contains("陈澄")).Concat(
                    saved.For("2026-11-07", players).Where(fact => fact.球员编号 == player.Id)
                        .Select(fact => $"{fact.球员}曾为{fact.效力过的球队}在联赛出场{fact.该条历史记录的联赛出场数}次。")) };
                if (changedOpponent)
                    materials = materials with { Selected = materials.Selected.Select(text => text.StartsWith("峰林竞技")
                        ? "海湾竞技的青训队曾与海湾公立学校合办训练营。" : text) };
                if (replayIndex < 0 || replies != null && !replies.ContainsKey(("写词", format, replayIndex))) continue;
                using var http = Capture("写词", format, replayIndex, WriterAnswer, replies);
                try
                {
                    var written = await tactical.WriteAsync(new TextModelClient(http), choice, frame, e.Clock < 11250 ? "上半场" : "下半场",
                        currentTeams, players, highlight: highlight, matchDate: changedOpponent ? "2026-11-14" : "2026-11-07", materials: materials);
                    if (replies != null)
                        Console.WriteLine(JsonSerializer.Serialize(new { kind = "写词", format, index = replayIndex, usable = written != null, text = written?.Text }, Json));
                }
                catch (InvalidDataException error) when (replies != null)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { kind = "写词", format, index = replayIndex, usable = false, error = error.Message }, Json));
                }
            }

            for (var i = 0; i < 8; i++)
            {
                var date = $"2026-11-{7 + i:00}";
                var backgroundTeams = fixtureSwitch && i >= 2 ? nextTeams : teams;
                var backgroundRoster = !fixtureSwitch || i < 2 ? roster : i < 4 ? nextRoster : updatedRoster;
                var matchRoster = nativeBackground ? backgroundRoster.Select(player => player with { KnownRealPlayer = true }).ToArray() : backgroundRoster;
                var scope = BackgroundScope.For(backgroundTeams, date, matchRoster, saved) with
                {
                    Career = "cache-replay", SavedFacts = saved.For(date, matchRoster)
                };
                var existing = BackgroundLibrary.Objects(scope).Where(group => group.Key != "player")
                    .SelectMany(group => group.Value.Select(subject => new LibraryEntry(
                        group.Key + "/" + subject, group.Key, subject, group.Key == "competition" ? "首届杯赛仅邀请滨海城镇球队。" :
                            subject == teams.Home ? "老主场的看台由志愿者参与修建。" : subject == nextTeams.Away
                            ? "海湾竞技的青训队曾与海湾公立学校合办训练营。" : "球队青训曾与附近学校合办训练营。",
                        "web", "球迷文化", "https://example.org/history", "球队档案", null, null, null, "long", Now, Now, null))).ToArray();
                if (replies != null && !replies.ContainsKey(("背景整理", format, i))) continue;
                using var http = Capture("背景整理", format, i, EmptyRevision, replies, nativeBackground: nativeBackground);
                try
                {
                    var settings = new BackgroundSearchSettings("deepseek-flash", "sample-only", endpoint, format);
                    if (replies == null)
                    {
                        await new BackgroundSearchClient(http).Organize(scope, existing, settings, Now, _ => { }, CancellationToken.None);
                        continue;
                    }
                    await ReplayBackground(scope, backgroundTeams, existing, http, settings, choice, i, null, requireBackgroundPreservation);
                    if (requireBackgroundPreservation)
                    {
                        await ReplayBackground(scope, backgroundTeams, existing, http, settings, choice, i, existing, true);
                        await ReplayBackground(scope, backgroundTeams, existing, http, settings, choice, i, existing.Skip(1).ToArray(), true);
                        await ReplayBackground(scope, backgroundTeams, existing, http, settings, choice, i, Array.Empty<LibraryEntry>(), true);
                    }
                }
                catch (InvalidDataException error) when (replies != null && !requireBackgroundPreservation)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { kind = "背景整理", format, index = i, usable = false, error = error.Message }, Json));
                }
            }
        }
    }

    private static async Task ReplayBackground(BackgroundScope scope, FixtureDisplayNames teams, LibraryEntry[] existing,
        HttpClient organizer, BackgroundSearchSettings settings, ModelChoice writerChoice, int index, LibraryEntry[] priorSelection,
        bool requireBackgroundPreservation)
    {
        var folder = Directory.CreateTempSubdirectory("fm-background-replay-").FullName;
        try
        {
            var matches = new Dictionary<string, BackgroundSelection>();
            if (priorSelection != null) matches[scope.MatchKey] = new(priorSelection.Select(row => row.Id).ToArray(), new());
            new BackgroundLibrary(existing.ToDictionary(row => row.Id), matches).Save(folder, publish => publish());
            var log = new ConcurrentQueue<string>();
            using var background = new MatchBackground(folder, new BackgroundSearchClient(organizer), log.Enqueue, () => Now);
            background.Prepare(scope, settings);
            await BackgroundPreparationCheck.Until(() => log.Any(line => line.StartsWith("本场背景整理完成") || line.StartsWith("背景整理失败")),
                "The recorded background reply did not finish preparation.");
            var failure = log.FirstOrDefault(line => line.StartsWith("背景整理失败"));
            if (failure != null) throw new InvalidDataException(failure);
            var rows = BackgroundLibrary.Load(folder, log.Enqueue).Relevant(scope);
            var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
            var tactics = new TacticalCommentary();
            tactics.Observe(frame);
            var materials = tactics.BackgroundAtOpening(background, scope, frame, null, "上半场", scope.Roster, scope.Saved);
            string writerRequest = null;
            using var writer = Capture("写词", settings.ApiType, index, WriterAnswer, null, body => writerRequest = body.ToJsonString(Json));
            var line = await tactics.WriteAsync(new TextModelClient(writer), writerChoice, frame, "上半场", teams, scope.Roster,
                matchDate: scope.Date, materials: materials);
            if (line?.Text != "南岸正在调整节奏。" || writerRequest == null)
                throw new InvalidDataException("The ordinary writer did not send its request and parse the fixture reply.");
            var usable = rows.Any(row => row.Source == "game");
            var sharedInWriterRequest = existing.Where(row => writerRequest.Contains(row.Text, StringComparison.Ordinal)).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new { kind = "背景整理", format = settings.ApiType, index,
                priorSelectionCount = priorSelection?.Length, usable, retained = existing.All(row => rows.Any(value => value.Id == row.Id)),
                sharedInWriterRequest = sharedInWriterRequest.Select(row => row.Text) }, Json));
            if (requireBackgroundPreservation && (!usable || !sharedInWriterRequest.SequenceEqual(priorSelection ?? existing)))
                throw new InvalidDataException($"{settings.ApiType}: the player's archive history or the expected shared background was lost.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static HttpClient Capture(string kind, string format, int index, string answer,
        IReadOnlyDictionary<(string Kind, string Format, int Index), string> replies, Action<JsonNode> captureRequest = null,
        bool nativeBackground = false) => new(new TestHttpHandler(async request =>
    {
        if (replies == null || nativeBackground)
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            if (nativeBackground && body["tools"] != null)
            {
                const string url = "https://example.org/native-team-story";
                var sources = new[] { new { type = "url", url, title = "俱乐部档案" } };
                var summary = "远湾联合的旧看台由球迷协力修建。";
                object searchResponse = format switch
                {
                    ModelChoice.Responses => new { status = "completed", output = new object[] {
                        new { type = "web_search_call", status = "completed", action = new { type = "search", sources } },
                        new { type = "message", status = "completed", role = "assistant",
                            content = new[] { new { type = "output_text", text = summary } } } } },
                    ModelChoice.AnthropicMessages => new { type = "message", role = "assistant", stop_reason = "end_turn",
                        content = new object[] { new { type = "server_tool_use", name = "web_search" },
                            new { type = "web_search_tool_result", content = new[] { new { type = "web_search_result", url } } },
                            new { type = "text", text = summary } } },
                    _ => new { choices = new[] { new { finish_reason = "stop", message = new { content = summary,
                        server_tool_calls = new[] { new { calls = new[] {
                            new { type = "deepseek_web_search", kind = "search", status = "completed", sources } } } } } } } }
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(searchResponse, Json)) };
            }
            if (replies == null)
            {
                if (nativeBackground && kind == "背景整理")
                    answer = """{"players":[],"teams":[{"action":"add","id":"w1","subject":"远湾联合","topic":"老看台","text":"远湾联合的旧看台由球迷协力修建。","source":"web","url":"https://example.org/native-team-story","freshness":"long"}],"competitions":[],"general":["w1"],"byPlayer":{}}""";
                if (captureRequest != null) captureRequest(body);
                else Console.WriteLine(JsonSerializer.Serialize(new { kind, format, index, body }, Json));
            }
        }
        if (replies != null) answer = replies[(kind, format, index)];
        object response = format switch
        {
            ModelChoice.Responses => new { status = "completed", output = new[] { new { type = "message", status = "completed",
                role = "assistant", content = new[] { new { type = "output_text", text = answer } } } } },
            ModelChoice.AnthropicMessages => new { type = "message", role = "assistant", stop_reason = "end_turn",
                content = new[] { new { type = "text", text = answer } } },
            _ => new { choices = new[] { new { message = new { content = answer }, finish_reason = "stop" } } }
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response, Json)) };
    }));
}
