using System;
using System.Collections.Generic;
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
    private static readonly DateTime Now = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
    private const string EmptyRevision = """{"players":[],"teams":[],"competitions":[],"general":[],"byPlayer":{}}""";
    private const string WriterAnswer = """{"text":"南岸正在调整节奏。","direction":"自然","parameters":{},"canDeferAcrossHighlight":false}""";

    internal static async Task Run(bool optimized)
    {
        var roster = Enumerable.Range(1, 22).Select(id => new MatchPlayer(id, id <= 11 ? "Home" : "Away",
            new[] { "陈澄", "许安", "周淮", "季平", "方宁", "林松", "杜卓", "赵青", "陆远", "严嘉", "吴白",
                "孔宜", "秦旭", "姜恒", "孟行", "邵明", "白凡", "段含", "金扬", "莫东", "顾南", "唐哲" }[id - 1])).ToArray();
        var teams = new FixtureDisplayNames("远湾联合", "峰林竞技", "滨海挑战杯");
        var saved = new SavedMatchHistory("2026-11-03", roster.Select(p =>
            new SavedLeagueAppearance(p.Id, p.Id <= 11 ? 71 : 72, p.Id <= 11 ? "东港队" : "临海队", p.Id + 4, 2025)).ToArray(),
            roster.Select(p => new SavedPersonIdentity(p.Id, p.Name, "2000-01-02")).ToArray());
        var background = new MatchBackgroundMaterials(saved.For("2026-11-07", roster), Array.Empty<BackgroundFact>())
        {
            Selected = new[] { "远湾联合在上赛季联赛收官时换了主教练。", "陈澄曾为东港队在联赛出场5次。",
                "峰林竞技的球迷在本地旧码头一带设有常年开放的俱乐部展览。" }
        };
        foreach (var format in new[] { ModelChoice.ChatCompletions, ModelChoice.Responses, ModelChoice.AnthropicMessages })
        {
            var endpoint = optimized ? "https://api.deepseek.com/replay" : "https://example.invalid/replay";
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
            for (var i = 0; i < events.Length; i++)
            {
                var e = events[i];
                var player = roster[e.Player - 1];
                var signal = new MatchSignal(i + 1, e.Clock, e.Code, team: e.Side, playerText: player.Name, playerId: player.Id);
                var frame = new MatchSnapshot(e.Clock, e.HomeGoals, e.AwayGoals, MatchMode.Highlights, new[] { signal },
                    competition: teams.Competition);
                tactical.Observe(frame);
                tactical.ObserveStatistics(new(e.Clock, e.HomeGoals, e.AwayGoals,
                    new Dictionary<string, double> { ["shots"] = i == events.Length - 1 ? 2 : i + 2 },
                    new Dictionary<string, double> { ["shots"] = i == events.Length - 1 ? 0 : i + 1 }));
                using var http = Capture("写词", format, i, WriterAnswer);
                var scene = e.Code is "EventGoal" or "EventGoalDisallowed" ? CommentaryScene.Goal : CommentaryScene.ShotMissSequence;
                var original = e.Code == "EventGoalDisallowed" ? $"裁判认定，{player.Name}的进球无效。" :
                    e.Code == "EventGoal" ? $"球进了！{player.Name}破门！" : $"{player.Name}起脚！";
                var cue = new CommentaryCue(scene, e.Code, e.Clock, 0) { Team = e.Side, Player = player.Name };
                await tactical.WriteAsync(new TextModelClient(http), choice, frame, e.Clock < 11250 ? "上半场" : "下半场", teams, roster,
                    highlight: (cue, original),
                    matchDate: "2026-11-07", materials: background);
            }

            for (var i = 0; i < 8; i++)
            {
                var date = $"2026-11-{7 + i:00}";
                var scope = BackgroundScope.For(teams, date, roster, saved) with
                {
                    Career = "cache-replay", SavedFacts = saved.For(date, roster)
                };
                var existing = BackgroundLibrary.Objects(scope).Where(group => group.Key != "player")
                    .SelectMany(group => group.Value.Select(subject => new LibraryEntry(
                        group.Key + "/" + subject, group.Key, subject, group.Key == "competition" ? "首届杯赛仅邀请滨海城镇球队。" :
                            subject == teams.Home ? "老主场的看台由志愿者参与修建。" : "球队青训曾与附近学校合办训练营。",
                        "web", "球迷文化", "https://example.org/history", "球队档案", null, null, null, "long", Now, Now, null))).ToArray();
                using var http = Capture("背景整理", format, i, EmptyRevision);
                await new BackgroundSearchClient(http).Organize(scope, existing, new("deepseek-flash", "sample-only",
                    endpoint, format), Now, _ => { }, CancellationToken.None);
            }
        }
    }

    private static HttpClient Capture(string kind, string format, int index, string answer) => new(new TestHttpHandler(async request =>
    {
        var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
        Console.WriteLine(JsonSerializer.Serialize(new { kind, format, index, body }, Json));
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
