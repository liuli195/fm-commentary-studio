using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class TacticalCommentaryCheck
{
    private static void CheckRulings()
    {
        var data = new TacticalCommentary();
        var players = new[] { new MatchPlayer(1, "Home", "甲"), new MatchPlayer(2, "Away", "乙") };
        foreach (var (side, other, id, victim) in new[] { ("Home", "Away", 1, 2), ("Away", "Home", 2, 1) })
        {
            var decision = new MatchSignal(811, 100, "EventVarResultRefIsPenalty", team: side, playerId: id);
            var foul = new MatchSignal(812, 101, "EventFoulTripPastTense", team: side) { RulingPlayers = new[] { id, victim } };
            var warning = new MatchSignal(813, 101, "EventTickingOff", team: side);
            var kick = new MatchSignal(814, 180, "EventTakePenalty", team: other, playerId: victim);
            var full = data.ResolveRulings(new[] { decision, foul, warning, kick }, players);
            if (full[0].Team != other || full[0].PlayerId != 0 || full[1].PlayerId != id ||
                data.ResolveRulings(new[] { decision, foul }, players)[0].Team != null ||
                data.ResolveRulings(new[] { decision, foul, kick }, players)[0].Team != null ||
                data.ResolveRulings(new[] { decision, foul, warning, kick with { Team = side } }, players)[0].Team != null ||
                data.ResolveRulings(new[] { decision, foul, new MatchSignal(813, 101, "EventKickOff"), kick }, players)[0].Team != null)
                throw new InvalidDataException("Penalty award requires a continuous, corroborated sequence.");
            var recall = new MatchSignal(815, 182, "EventRefereePlayedAdvantageButBroughtBack", team: other)
                { RulingPlayers = new[] { -1, id } };
            if (data.ResolveRulings(new[] { recall }, players)[0].Team != side)
                throw new InvalidDataException("The recalled foul must use the second participant and that participant’s team.");
        }
    }

    internal static async Task Run(ModelChoice testVoice, string speechResponse)
    {
        CheckRulings();
        var shot = new MatchSignal(7, 1880, "EventDefaultShot", team: "Home", playerId: 1);
        var frame = new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[] { shot });
        var data = new TacticalCommentary();
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights,
            new[]
            {
                shot,
                new MatchSignal(8, 1890, "EventGoalieCatchBall", team: "Away"),
                new MatchSignal(9, 1893, "EventRestartGoalKick", team: "Away"),
                new MatchSignal(10, 1896, "EventTakeGoalKick", team: "Away"),
                new MatchSignal(11, 1897, "EventGoalkeeperParryUsingHands", team: "Home"),
                new MatchSignal(12, 1898, "EventGoalkeeperHeld", "The goalkeeper held it", team: "Home"),
                new MatchSignal(13, 1899, "EventHeaderOver", team: "Away"),
                new MatchSignal(14, 1899, "EventGoodSaveHeld", "The goalkeeper spilled it", team: "Home"),
                new MatchSignal(15, 1899, "EventGoodSaveHeld", team: "Home"),
                new MatchSignal(16, 1899, "EventGreatSaveTippedOver", team: "Away", playerId: 2),
                new MatchSignal(17, 1899, "EventBlockShot", team: "Away", playerId: 2),
                new MatchSignal(18, 1899, "EventSoloGoalMissed", team: "Home", playerId: 1),
                new MatchSignal(19, 1900, "EventShotClipsPost", team: "Home", playerId: 1),
            }));
        var names = Enumerable.Range(1, 25).Select(id => new MatchPlayer(id, id is >= 12 and <= 22 ? "Away" : "Home",
            "同名", id == 23 ? "新援" : "同名") { Starter = id <= 22 }).ToArray();
        var calls = new PlayerCallouts(null, null, null);
        var fixtureId = Guid.NewGuid();
        calls.Observe(new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()) { Stage = OpeningStage.Lineup },
            names, null, fixtureId, Guid.Empty);
        var change = new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[]
        {
            new MatchSignal(20, 1900, "EventSubstitution", team: "Home") { SubstitutionIds = new[] { 23, 1 } },
            new MatchSignal(21, 1900, "EventDoubleSubstitutionAtHalfTime", team: "Home") { SubstitutionIds = new[] { 2, 24, 25, 3 } },
            new MatchSignal(22, 1900, "EventShotOver", team: "Home"),
            new MatchSignal(23, 1900, "EventShotFromDistanceFreeKick", team: "Home", playerId: 1),
            new MatchSignal(24, 1900, "EventGreatSaveHeld", team: "Home", playerId: 2),
            new MatchSignal(25, 1900, "EventDefaultShot", team: "Home", playerText: "布莱恩·希尔"),
            new MatchSignal(26, 1900, "EventGreatMove", team: "Home", playerId: 1),
            new MatchSignal(27, 1900, "EventBlockShotHeader", team: "Home", playerId: 1),
            new MatchSignal(28, 1900, "EventGreatSaveTippedOver", team: "Home", playerId: 1),
            new MatchSignal(29, 1900, "EventYellowCard", team: "Home", playerId: 1),
            new MatchSignal(30, 1900, "EventSecondYellowCardForAbusingOfficial", team: "Away", playerId: 2),
            new MatchSignal(31, 1900, "EventHandBallPastTense", team: "Home", playerId: 1),
            new MatchSignal(32, 1900, "EventFoulTrip", team: "Home", playerId: 1),
            new MatchSignal(33, 1900, "EventDelivery", team: "Home", nativeCornerTaken: true, playerId: 1),
            new MatchSignal(34, 1900, "EventDelivery", team: "Home", nativeFreeKickTaken: true, playerId: 1),
            new MatchSignal(35, 1900, "EventShotFromAngleHope", team: "Away", playerId: 2),
            new MatchSignal(43, 1900, "EventCrossLowNearPostFromLeftFirstTime", team: "Away", playerId: 2),
            new MatchSignal(44, 1900, "EventFindsAGap", team: "Away", playerId: 5),
            new MatchSignal(45, 1900, "EventSilentClearCutChance", team: "Away", playerId: 5),
            new MatchSignal(46, 1900, "EventGoalScored", team: "Away"),
            new MatchSignal(49, 1900, "EventGreatAssist", team: "Away", playerId: 2),
            new MatchSignal(50, 1900, "EventSilentHalfChance", team: "Away", playerId: 5),
            new MatchSignal(51, 1900, "EventHeadIt", team: "Away", playerId: 5),
            new MatchSignal(52, 1900, "EventHeaderPass", team: "Away", playerId: 2),
            new MatchSignal(53, 1900, "EventStartMatchOneObservingManagerAtMatch", team: "Away", playerId: 2),
            new MatchSignal(54, 1900, "EventInterceptThroughBall", team: "Away", playerId: 2),
            new MatchSignal(55, 1900, "EventWait", team: "Away", playerId: 5),
            new MatchSignal(56, 1900, "EventVarResultRefIsPenalty", team: "Home", playerId: 1),
            new MatchSignal(110, 1900, "EventGreatSaveNotHeld", team: "Home"),
            new MatchSignal(111, 1900, "EventGoodSaveNotHeld", "Not held", team: "Away"),
            new MatchSignal(112, 1900, "EventGoodSaveTippedWide", team: "Home"),
            new MatchSignal(113, 1900, "EventGoodSave", team: "Home"),
        });
        calls.Observe(change, names, null, fixtureId, Guid.Empty);
        data.Observe(change);
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(22, 1900, "EventShotOver", team: "Home", playerId: 23),
                new MatchSignal(21, 1900, "EventDoubleSubstitutionAtHalfTime", team: "Home", playerId: 24, incomingPlayers: names[23..24]) }));
        data.ObserveTrend(new CommentaryCue(CommentaryScene.RepeatedChances, "sample", 1885, 0) { Team = "Home" });
        var responseText = "巴塞罗那可以让亚马尔更早接球。";
        var speed = 1.12;
        var expectCurrentStatistics = true;
        var verifiedInitialEvents = false;
        var verifiedOrdinaryEvents = false;
        (int Clock, int AwayGoals)? expectedHistory = null;
        int? expectedEarlierSegment = 500;
        var withBackground = true;
        var savedSample = new SavedMatchHistory("2026-10-08", new[] { new SavedLeagueAppearance(1, 11, "示例青年队", 8) });
        var realSample = new BackgroundFact(new("赛事", "示例赛事", "", "赛事历史"), "2024-10-01",
            "示例赛事首次采用主客场赛制。", "示例赛事资料", "https://example.org/cup", new DateTime(2026, 10, 8, 0, 0, 0, DateTimeKind.Utc));
        string style = null;
        (CommentaryCue Cue, string OriginalText)? highlight = null;
        const string original = "射门击中门柱。";
        System.Text.Json.Nodes.JsonNode writingFacts = null;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var payload = await request.Content.ReadAsStringAsync();
            using var json = System.Text.Json.JsonDocument.Parse(payload);
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!prompt.Contains("canDeferAcrossHighlight"))
                throw new InvalidDataException("The tactical writer must mark whether the unchanged line can follow another highlight.");
            if (!prompt.Contains("巴塞罗那") || !prompt.Contains("杜罗") || !prompt.Contains("射门方") ||
                expectCurrentStatistics && !prompt.Contains("连续创造机会"))
                throw new InvalidDataException("The tactical request must carry both team rosters and observed events.");
            var sceneAt = prompt.IndexOf("\n\n【场景描述】\n\n", StringComparison.Ordinal);
            var rulesAt = prompt.IndexOf("\n\n【输出规范】\n\n", StringComparison.Ordinal);
            if (!prompt.StartsWith("【解说风格】\n\n" + (style ?? "你是一名有鲜明个人风格的中文足球直播解说员。")) || sceneAt < 0 || rulesAt <= sceneAt)
                throw new InvalidDataException("Both writing opportunities must retain the selected style and three sections.");
            const string sceneOpening = "\n\n【场景描述】\n\n你是这场比赛的中文直播解说员，按照上面的风格自然地解说比赛。";
            var factsAt = prompt.IndexOf("\n\n{", sceneAt, StringComparison.Ordinal);
            if (factsAt < sceneAt || factsAt >= rulesAt || !prompt.AsSpan(sceneAt, factsAt - sceneAt).StartsWith(sceneOpening, StringComparison.Ordinal))
                throw new InvalidDataException("Ordinary and highlight requests must introduce the live commentator before the match data.");
            const string taskMarker = "\n\n【本次写词任务】\n";
            var taskAt = prompt.IndexOf(taskMarker, rulesAt, StringComparison.Ordinal);
            var expectedTask = highlight.HasValue
                ? $"请针对这个精彩镜头写一段能自然接在「{highlight.Value.OriginalText}」后面的战术分析或点评。不要用类似的解说台词复述已播台词的内容，要求已播台词+战术分析整段衔接流程自然。"
                : "根据当前比赛数据和走势进行战术分析和点评，写一段符合解说风格的中文解说词。" +
                    (withBackground ? "可选背景用不用、用哪条，由你决定。" : "");
            if (taskAt < 0 || prompt[(taskAt + taskMarker.Length)..] != expectedTask ||
                highlight.HasValue && prompt.Split(highlight.Value.OriginalText, StringSplitOptions.None).Length != 2)
                throw new InvalidDataException("Both requests must use the agreed task, with the fixed line appearing only in the highlight task.");
            var output = prompt[rulesAt..taskAt];
            if (!output.Contains("正文最多 60 个字符，汉字、数字、字母、空格和标点各算 1 个。") ||
                !output.Contains("text：") || !output.Contains("direction：") ||
                !output.Contains("parameters：") || !output.Contains("canDeferAcrossHighlight：") || output.Contains("backgroundIds") ||
                output.Contains("统计") || output.Contains("镜头或走势") || output.Contains("风格") || output.Contains("只用有依据") ||
                output.Contains("一句自然") || output.Contains("点名") || output.Contains("猜测"))
                throw new InvalidDataException("The output section must contain only delivery fields, limits and technical instructions.");
            var optional = prompt.IndexOf("\n可选背景：", sceneAt, StringComparison.Ordinal);
            if ((optional >= 0) != withBackground || withBackground && (!prompt.Contains("示例青年队") || !prompt.Contains(realSample.Text)))
                throw new InvalidDataException("Optional prose must include available material without source numbers.");
            using var matchData = System.Text.Json.JsonDocument.Parse(prompt[(factsAt + 2)..(optional < 0 ? rulesAt : optional)]);
            var events = matchData.RootElement.GetProperty("精彩画面观察");
            if (!verifiedOrdinaryEvents && (events[1].GetProperty("射门方").GetString() != null ||
                events[10].GetProperty("射门方").GetString() != "巴塞罗那" ||
                events[10].GetProperty("防守方").GetString() != "瓦伦西亚" ||
                events[37].GetProperty("事件").GetString() != "比赛开始" ||
                matchData.RootElement.GetProperty("当前比赛分钟").GetInt32() < 1))
                throw new InvalidDataException("Keep unrelated actions distinct and use one clock in both request formats.");
            if (!verifiedOrdinaryEvents && (events[12].GetProperty("防守方").GetString() != "瓦伦西亚" ||
                events[12].GetProperty("射门方").GetString() != "巴塞罗那" ||
                matchData.RootElement.GetProperty("球员")[0].GetProperty("球队").GetString() != "主队"))
                throw new InvalidDataException("Wrong team relationship on a shot off the post.");
            if (!verifiedOrdinaryEvents && (
                events.GetArrayLength() != 45 ||
                events[41].GetProperty("动作").GetString() != "门将扑救" ||
                events[41].GetProperty("结果").GetString() != "未抱住" ||
                events[42].GetProperty("结果").GetString() != "未抱住" ||
                events[43].GetProperty("结果").GetString() != "托出底线" ||
                events[44].GetProperty("结果").GetString() != null ||
                events[40].GetProperty("球队").GetString() != null || events[40].GetProperty("球员").GetString() != null ||
                events[40].GetProperty("动作").GetString() != "确认点球" ||
                events[29].GetProperty("球员").GetString() != "杜罗" || events[29].GetProperty("动作").GetString() != "从左路第一时间低球传向前点" ||
                events[30].GetProperty("球员").GetString() != "佩雷斯" || events[30].GetProperty("动作").GetString() != "发现空当" ||
                events[31].GetProperty("球员").GetString() != "佩雷斯" || events[31].GetProperty("动作").GetString() != "获得绝佳机会" ||
                events[32].GetProperty("球员").GetString() != null || events[33].GetProperty("球员").GetString() != "杜罗" ||
                events[33].GetProperty("球队角色").GetString() != "助攻方" || events[34].GetProperty("动作").GetString() != "获得机会" ||
                events[35].GetProperty("动作").GetString() != "头球触球" || events[36].GetProperty("球员").GetString() != "杜罗" ||
                events[37].GetProperty("球员").GetString() != null ||
                events[38].GetProperty("动作").GetString() != "拦截直塞球" || events[39].GetProperty("动作").GetString() != "持球观察"))
                throw new InvalidDataException("The attack must retain each verified participant without inferring the scorer.");
            if (!verifiedInitialEvents && (
                events[22].GetProperty("结果").GetString() != "黄牌" || events[23].GetProperty("结果").GetString() != "两黄变一红" ||
                events[24].GetProperty("动作").GetString() != "手球" || events[25].GetProperty("球队角色").GetString() != "犯规方" ||
                events[26].GetProperty("动作").GetString() != "开出角球" || events[27].GetProperty("动作").GetString() != "开出任意球" ||
                events[28].GetProperty("动作").GetString() != "斜角射门" || events[28].GetProperty("球员").GetString() != "杜罗" ||
                events[20].GetProperty("球员").GetString() != null || events[21].GetProperty("球员").GetString() != null ||
                events[16].GetProperty("动作").GetString() != "任意球射门" ||
                events[17].GetProperty("球员").GetString() != null || events[17].GetProperty("结果").GetString() != "抱住" ||
                events[18].GetProperty("球员").GetString() != "布莱恩·希尔" || events[19].GetProperty("球员").GetString() != null ||
                events[13].GetProperty("球员").GetString() != "新援" || events[13].GetProperty("上场球员")[0].GetString() != "新援" ||
                events[14].GetProperty("球员").GetString() != null || events[14].GetProperty("上场球员").GetArrayLength() != 2 ||
                events[15].GetProperty("球员").GetString() != "新援" ||
                !events[0].TryGetProperty("事件编号", out var shotIndex) || shotIndex.GetInt32() != 7 ||
                events[0].GetProperty("比赛时间").GetString() != "07:31" ||
                events[0].GetProperty("球队").GetString() != "巴塞罗那" ||
                events[0].GetProperty("球队角色").GetString() != "射门方" ||
                events[0].GetProperty("球员").GetString() != "亚马尔" ||
                events[0].GetProperty("结果").ValueKind != System.Text.Json.JsonValueKind.Null ||
                events[1].GetProperty("球队").GetString() != "瓦伦西亚" ||
                events[1].GetProperty("球队角色").GetString() != "接球方" ||
                events[1].GetProperty("球员").ValueKind != System.Text.Json.JsonValueKind.Null ||
                events[1].GetProperty("动作").GetString() != "门将抱住球" ||
                events[2].GetProperty("动作").GetString() != "获得球门球" ||
                events[2].GetProperty("球队角色").GetString() != "获判方" ||
                events[3].GetProperty("动作").GetString() != "开出球门球" ||
                events[4].GetProperty("动作").GetString() != "门将挡出射门" ||
                events[5].GetProperty("动作").GetString() != "门将抱住射门来球" ||
                events[6].GetProperty("动作").GetString() != "头球射门" ||
                events[6].GetProperty("结果").GetString() != "高出" ||
                events[7].GetProperty("动作").GetString() != "门将扑救后脱手" ||
                events[8].GetProperty("结果").GetString() != "抱住" ||
                events[9].GetProperty("结果").GetString() != "托出横梁" || events[9].GetProperty("球员").GetString() != "杜罗" ||
                events[10].GetProperty("球队角色").GetString() != "防守方" || events[10].GetProperty("球员").GetString() != "杜罗" ||
                events[11].GetProperty("结果").GetString() != "错失良机" || events[12].GetProperty("结果").GetString() != "击中门柱" ||
                matchData.RootElement.GetProperty("本次确认镜头").GetProperty("球员").GetString() != "亚马尔"))
                throw new InvalidDataException("Observed actions must carry their own time, team role, actor and known result.");
            verifiedInitialEvents = true;
            if (!highlight.HasValue) verifiedOrdinaryEvents = true;
            if ((matchData.RootElement.GetProperty("本次确认镜头").ValueKind == System.Text.Json.JsonValueKind.Object) != highlight.HasValue)
                throw new InvalidDataException("Confirmed highlights must be passed in the match data.");
            var board = matchData.RootElement.GetProperty("完整统计看板");
            if (expectCurrentStatistics && (board.ValueKind != System.Text.Json.JsonValueKind.Object ||
                board.GetProperty("采样时间刻").GetInt32() != 1800 ||
                board.GetProperty("采样比赛时间").GetString() != "07:12" ||
                board.GetProperty("主队").GetProperty("角球（个）").GetInt32() != 6 ||
                board.GetProperty("主队").GetProperty("黄牌（张）").GetInt32() != 1 ||
                board.GetProperty("主队").GetProperty("成功传球（次）").GetInt32() != 15 ||
                board.GetProperty("客队").GetProperty("成功传球（次）").GetInt32() != 11 ||
                board.GetProperty("主队").GetProperty("射门（次）").GetInt32() != 0 ||
                board.GetProperty("客队").TryGetProperty("射门（次）", out _)))
                throw new InvalidDataException("The tactical request must carry the time, both teams and the difference between zero and unknown.");
            if (expectCurrentStatistics)
            {
                var ratings = board.GetProperty("本场球员评分");
                if (ratings.GetArrayLength() != 2 || ratings[0].GetProperty("姓名").GetString() != "亚马尔" ||
                    ratings[0].GetProperty("评分").GetDouble() != 7.3 || ratings[1].GetProperty("姓名").GetString() != "杜罗" ||
                    ratings[1].GetProperty("评分").GetDouble() != 6.8)
                    throw new InvalidDataException("Ratings must belong to the matching player references on both teams.");
            }
            var trend = matchData.RootElement.GetProperty("分段球队统计");
            if (expectedEarlierSegment is int earlier && (trend.GetArrayLength() != 1 ||
                trend[0].GetProperty("采样时间刻").GetInt32() != earlier || trend[0].GetProperty("客队进球").GetInt32() != 0 ||
                trend[0].GetProperty("主队").GetProperty("成功传球（次）").GetInt32() != 4) ||
                !expectedEarlierSegment.HasValue && trend.GetArrayLength() != 0)
                throw new InvalidDataException("The model must receive only retained and time-ordered earlier team data.");
            if (!expectCurrentStatistics && board.ValueKind != System.Text.Json.JsonValueKind.Null)
                throw new InvalidDataException("A future, stale or score-mismatched snapshot must be absent from the request.");
            var history = matchData.RootElement.GetProperty("较早的统计看板");
            if (expectedHistory is { } expected && (history.GetProperty("采样时间刻").GetInt32() != expected.Clock ||
                history.GetProperty("客队进球").GetInt32() != expected.AwayGoals ||
                history.GetProperty("客队").GetProperty("成功传球（次）").GetInt32() != 11) ||
                !expectedHistory.HasValue && history.ValueKind != System.Text.Json.JsonValueKind.Null)
                throw new InvalidDataException("A trustworthy past board must retain its own time and score, and must not return after rewinding.");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                    new { choices = new[] { new { message = new { content = System.Text.Json.JsonSerializer.Serialize(new { text = responseText, canDeferAcrossHighlight = true, direction = responseText == "无" ? "" : "平静地说出判断。", parameters = new { speed, volume = 0.9, pitch = -1 } }) } } } })),
            };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
            """{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        await CheckTextLimits(model, testVoice, speechResponse);
        var statistics = new TacticalTeamStatistics(1800, 0, 1,
            new Dictionary<string, double> { ["成功传球"] = 15, ["射门"] = 0, ["控球率"] = 63, ["Corners"] = 6, ["YellowCards"] = 1 },
            new Dictionary<string, double> { ["成功传球"] = 11 })
        {
            PlayerRatings = new Dictionary<int, double> { [1] = 7.3, [2] = 6.8, [99] = 9.9 },
        };
        (string Text, string Reason) rejection = default;
        var writingNotes = new List<string>();
        Task<LiveLine> Write() => data.WriteAsync(new TextModelClient(http, report: writingNotes.Add), model, frame, "上半场",
            new FixtureDisplayNames("巴塞罗那", "瓦伦西亚", "示例赛事"),
            new[] { new MatchPlayer(1, "Home", "拉明·亚马尔", "亚马尔"), new MatchPlayer(2, "Away", "杜罗"), new MatchPlayer(5, "Away", "佩雷斯"), new MatchPlayer(3, "Home", "替补"), names[22], names[23], names[24] }, style: style, highlight: highlight, matchDate: "2026-10-10",
            materials: withBackground ? new(savedSample.For("2026-10-10", new[] { new MatchPlayer(1, "Home", "亚马尔") }), new[] { realSample }) : null,
            reportWritingInput: (facts, _) => writingFacts = facts,
            reportRejectedText: (text, reason) => rejection = (text, reason));
        data.ObserveStatistics(statistics with
        {
            Clock = 500,
            AwayGoals = 0,
            Home = new Dictionary<string, double> { ["成功传球"] = 4 },
        });
        data.ObserveStatistics(statistics);
        if (!data.HasNewCurrentStatistics(frame, null) || data.HasNewCurrentStatistics(frame, data.StatisticsRevision))
            throw new InvalidDataException("A fresh team board alone must qualify for the existing quiet slot, once for each revision.");
        foreach (var selectedStyle in new[] { null, "测试解说风格" })
        {
            style = selectedStyle;
            var highlightCue = new CommentaryCue(CommentaryScene.Woodwork, "EventShotClipsPost", 1900, 1) { Team = "Home", SignalIndex = 19 };
            highlight = (highlightCue, original);
            data.MarkFixedSpoken(highlightCue, original);
            await Write();
            if (writingFacts?["本次确认镜头"]?["原播报"]?.GetValue<string>() != original ||
                !writingFacts["近期已开播固定解说"].AsArray().Any(entry => entry["台词"].GetValue<string>() == original))
                throw new InvalidDataException("The match diagnostic must retain the full original evidence.");
            highlight = null;
            await Write();
        }
        highlight = (new CommentaryCue(CommentaryScene.GreatSave, "EventGreatSaveNotHeld", 1900, 1)
            { Team = "Home", SignalIndex = 110 }, "门将扑出来了！");
        await Write();
        if ((string)writingFacts["本次确认镜头"]["事件"] != "EventGreatSaveNotHeld" ||
            (string)writingFacts["精彩画面观察"].AsArray().Single(item => (int?)item["事件编号"] == 110)["结果"] != "未抱住")
            throw new InvalidDataException("The current save and its unheld result must reach the follow-up together.");
        highlight = (new CommentaryCue(CommentaryScene.Woodwork, "EventVarResultRefIsPenalty", 1900, 1)
            { Team = "Home", SignalIndex = 56 }, original);
        await Write();
        if (writingFacts["本次确认镜头"]["球队"] != null || writingFacts["本次确认镜头"]["球员"] != null)
            throw new InvalidDataException("An isolated decision cannot identify a beneficiary.");
        var kick = new MatchSignal(58, 1900, "EventTakePenalty", team: "Away", playerId: 2);
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[] {
            new MatchSignal(57, 1900, "EventFoulTripPastTense", team: "Home") { RulingPlayers = new[] { 1, 2 } }, kick }));
        await Write();
        if ((string)writingFacts["本次确认镜头"]["球队"] != "Away" || writingFacts["本次确认镜头"]["球员"] != null ||
            (string)writingFacts["精彩画面观察"][40]["球队"] != "瓦伦西亚" ||
            (string)writingFacts["精彩画面观察"][41]["球员"] != "亚马尔" ||
            (string)writingFacts["精彩画面观察"][42]["球员"] != "杜罗")
            throw new InvalidDataException("The decision, foul and taker must describe their own sides.");
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[] { kick with { Team = "Home" } }));
        await Write();
        if (writingFacts["本次确认镜头"]["球队"] != null || writingFacts["精彩画面观察"][40]["球队"] != null)
            throw new InvalidDataException("Corrections must invalidate the inferred beneficiary.");
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[] {
            new MatchSignal(59, 1900, "EventVarResultRefIsGoal", team: "Away") }));
        data.Observe(new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[] {
            new MatchSignal(59, 1900, "EventVarResultRefIsNotGoalOffside", team: "Away"),
            new MatchSignal(60, 1900, "EventYellowCard", team: "Home", nativeSendingOff: true, playerId: 1),
            new MatchSignal(61, 1900, "EventPlayerInjuredSentOff", team: "Away", nativeSendingOff: true, playerId: 2) }));
        await Write();
        var corrected = writingFacts["精彩画面观察"].AsArray();
        if (corrected.Count(row => (int?)row["事件编号"] == 59) != 1 ||
            (string)corrected[43]["结果"] != "越位，进球无效" || (string)corrected[44]["结果"] != "红牌" ||
            (string)corrected[45]["球员"] != "杜罗")
            throw new InvalidDataException("Only the corrected verdict and the confirmed dismissal may survive.");
        var conflicting = new MatchSnapshot(1900, 0, 1, MatchMode.Highlights, new[]
        {
            new MatchSignal(97, 1900, "EventShotHeader", team: "Home", playerId: 1),
            new MatchSignal(98, 1900, "EventShotWellOverHeader", team: "Home", playerId: 23, playerText: "新援"),
        });
        data.Observe(conflicting);
        highlight = (new MatchCommentary().Observe(conflicting, 1, false, _ => true).Next, original);
        await Write();
        var observations = writingFacts["精彩画面观察"].AsArray();
        if (writingFacts["本次确认镜头"]["球员"] != null ||
            observations.Single(item => (int?)item["事件编号"] == 98)["球员"] != null ||
            (string)observations.Single(item => (int?)item["事件编号"] == 97)["球员"] != "亚马尔")
            throw new InvalidDataException("A conflicting shooter must be absent from the result and the confirmed highlight.");
        highlight = null;
        withBackground = false;
        var line = await Write();
        foreach (var optionalFlag in new[] { "", ",\"canDeferAcrossHighlight\":false", ",\"canDeferAcrossHighlight\":\"true\"" })
        {
            var reply = """{"text":"双方还没射门。","direction":"平静地说。","parameters":{"speed":1,"volume":1,"pitch":0}""" + optionalFlag + "}";
            AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tacticalanalysis", reply, out var mayWait);
            if (mayWait)
                throw new InvalidDataException("Only an explicit true can authorize playing the same sentence after a highlight.");
        }
        if (line?.Text != responseText || !line.CanDeferAcrossHighlight || line.Direction != "平静地说出判断。" || line.Delivery != new VoiceDelivery(1.12, 0.9))
            throw new InvalidDataException("A single qualified tactical response must reach playback.");
        responseText = "无";
        if (await Write() != null) throw new InvalidDataException("A silent model reply must finish without a spoken line.");
        responseText = "门柱！亚马尔跟上了，巴塞罗那还有机会。";
        if ((await Write())?.Text != responseText)
            throw new InvalidDataException("A short live line with natural internal punctuation must reach playback.");
        foreach (var numeric in new[] { "控球率到了63%，但巴塞罗那还得把球送进危险区域。", "百分之六十三的控球，巴塞罗那还有提速的空间。", "15次成功传球给了巴塞罗那重新组织的机会。", "评分7.3的亚马尔是巴塞罗那值得利用的接应点。", "0比1落后的巴塞罗那需要更有耐心。" })
        {
            responseText = numeric;
            if ((await Write())?.Text != numeric)
                throw new InvalidDataException("A tactical line can freely quote figures from its evidence.");
        }
        foreach (var invalid in new[] { "【主队】以【客队进球】比【主队进球】领先。",
            "【球员50】可以前插。" })
        {
            responseText = invalid;
            if (await Write() != null)
                throw new InvalidDataException("Unknown score and player references must not reach playback.");
        }
        responseText = "无";
        if (await Write() != null)
            throw new InvalidDataException("An empty opportunity must not open a speech request.");
        responseText = "亚马尔可以更早接球。";
        speed = 3;
        try
        {
            await Write();
            throw new Exception("The shared delivery validation must reject invalid tactical speed.");
        }
        catch (InvalidDataException) { }
        if (!writingNotes.Any(note => note.Contains("普通战术分析") && note.Contains("speed") && note.Contains("配音参数")))
            throw new InvalidDataException("Include the specific delivery field in live writing diagnostics.");
        if (rejection != (responseText, "写词格式或配音参数无效"))
            throw new InvalidDataException("A rejected delivery must still report the original generated text and the reason.");
        speed = 1.12;
        expectCurrentStatistics = false;
        expectedEarlierSegment = null;
        foreach (var stale in new[] { statistics with { Clock = 1901 }, statistics with { Clock = 649 }, statistics with { AwayGoals = 0 } })
        {
            expectedHistory = stale.Clock <= frame.Clock ? (stale.Clock, stale.AwayGoals) : null;
            data.Reset();
            data.Observe(frame);
            data.ObserveStatistics(stale);
            if (data.HasNewCurrentStatistics(frame, null))
                throw new InvalidDataException("Unavailable current data must not create a new tactical opportunity.");
            await Write();
        }
        expectedHistory = null;
        data.Reset();
        data.Observe(frame);
        data.ObserveStatistics(statistics with
        {
            Clock = 800,
            AwayGoals = 0,
            Home = new Dictionary<string, double> { ["成功传球"] = 4 },
        });
        data.ObserveStatistics(statistics);
        var expires = new MatchSnapshot(3100, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        data.ObserveStatistics(statistics with { Clock = 3100 });
        if (data.HasNewCurrentStatistics(expires, null))
            throw new InvalidDataException("A clock change alone must not revive already analyzed statistics.");
        data.ObserveStatistics(statistics);
        data.Observe(new MatchSnapshot(1750, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>()));
        data.Observe(frame);
        expectedEarlierSegment = 800;
        await Write();
        data.ObserveStatistics(statistics with { Clock = 1810 });
        await Write();
        var isolated = new MatchCommentary();
        var gap = new MatchSnapshot(1900, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        isolated.Observe(gap, 0, false, _ => true);
        isolated.QueueTactical(line, gap, "上半场", 2);
        var unplayed = isolated.Observe(gap, 2, false, _ => true).Next;
        if (unplayed?.LiveLine != line || !isolated.CanQueueTactical(3))
            throw new InvalidDataException("Selecting a tactical line without starting it must not consume the interval.");
        isolated.MarkPlaybackStarted(unplayed, 3);
        if (isolated.CanQueueTactical(47.99) || !isolated.CanQueueTactical(48))
            throw new InvalidDataException("The default tactical interval starts at actual opening.");
        var trendFrame = new MatchSnapshot(1910, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(90, 1910, "EventSittingBack") });
        if (isolated.Observe(trendFrame, 4, false, _ => true).Next?.Scene != CommentaryScene.SittingBack)
            throw new InvalidDataException("Tactical speech must not postpone a fixed trend.");
        var configPath = Path.GetTempFileName();
        try
        {
            void LoadIntervals(string json)
            {
                File.WriteAllText(configPath, json);
                var config = PluginConfiguration.Load(configPath);
                isolated.SetPlaybackIntervals(config.RoutineCommentaryIntervalSeconds, config.StateOfPlayIntervalSeconds,
                    config.TacticalAnalysisIntervalSeconds);
            }

            LoadIntervals("""{"stateOfPlayIntervalSeconds":45,"tacticalAnalysisIntervalSeconds":10.5}""");
            if (isolated.CanStartPreparedTactical(unplayed, 13.49) || !isolated.CanStartPreparedTactical(unplayed, 13.5))
                throw new InvalidDataException("Reload must apply the fractional tactical interval to actual opening.");
            LoadIntervals("""{"tacticalAnalysisIntervalSeconds":0}""");
            if (!isolated.CanStartPreparedTactical(unplayed, 4))
                throw new InvalidDataException("Zero must disable the tactical opening interval.");
            try
            {
                LoadIntervals("""{"tacticalAnalysisIntervalSeconds":-1}""");
                throw new Exception("Invalid tactical interval accepted.");
            }
            catch (InvalidDataException) { }
            if (!isolated.CanStartPreparedTactical(unplayed, 4))
                throw new InvalidDataException("Rejected configuration must preserve the effective tactical interval.");
            LoadIntervals("""{"stateOfPlayIntervalSeconds":45}""");
            if (isolated.CanStartPreparedTactical(unplayed, 47.99) || !isolated.CanStartPreparedTactical(unplayed, 48))
                throw new InvalidDataException("Legacy configurations missing the tactical interval must use the separate 45-second default.");
        }
        finally { File.Delete(configPath); }

        isolated.Reset();
        if (!isolated.CanQueueTactical(4))
            throw new InvalidDataException("A new entry must clear the tactical opening interval.");

        var match = new MatchCommentary();
        var slowWriter = new MatchCommentary();
        var quietAfterShot = new MatchSnapshot(1980, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        slowWriter.Observe(quietAfterShot, 0, false, _ => false);
        slowWriter.QueueTactical(line, quietAfterShot, "上半场", queuedAt: 6);
        if (slowWriter.Observe(quietAfterShot, 6.1, false, _ => false).Next?.Scene != CommentaryScene.TacticalAnalysis)
            throw new InvalidDataException("A fresh reply can enter the queue after six seconds of model writing.");
        match.QueueTactical(line, frame, "上半场", 1);
        var resultFrame = new MatchSnapshot(frame.Clock, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(1, frame.Clock, "EventShotHitsPost") });
        var cue = match.Observe(resultFrame, 1, false, _ => true).Next;
        if (cue?.Scene != CommentaryScene.Woodwork)
            throw new InvalidDataException("The live shot must come before a tactical response.");
        var quiet = new MatchSnapshot(1901, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var tacticalCue = match.Observe(quiet, 2, false, _ => true).Next;
        if (tacticalCue?.LiveLine != line)
            throw new InvalidDataException("The shared queue must offer the tactical response in the next gap.");
        match.MarkPlaybackStarted(tacticalCue, 2);
        var missingHighlight = new MatchSnapshot(1910, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(2, 1910, "EventShotHitsBar") });
        var keepSpeech = match.Observe(missingHighlight, 2.1, true, _ => false, tacticalCue);
        if (keepSpeech.Next != null || keepSpeech.StopCurrent || keepSpeech.FadeCurrent)
            throw new InvalidDataException("A highlight without a fixed recording must leave the current tactical line playing.");
        if (!MatchCommentary.IsFastForwarding(MatchMode.Idle, 20, null) ||
            !MatchCommentary.IsFastForwarding(MatchMode.Idle, 40, null) ||
            !MatchCommentary.IsFastForwarding(MatchMode.Highlights, 3, 1.5f) ||
            MatchCommentary.IsFastForwarding(MatchMode.Highlights, 1.5f, 1.5f) ||
            MatchCommentary.IsFastForwarding(MatchMode.Idle, 0, null) ||
            MatchCommentary.IsFastForwarding(MatchMode.Replay, 3, null))
            throw new InvalidDataException("Fast forward includes both speeds between highlights, but excludes a halted clock and replay.");
        var fastMatch = new MatchCommentary();
        fastMatch.QueueTactical(line, quiet, "上半场", 1);
        var startedCue = fastMatch.Observe(quiet, 2, false, _ => true).Next
            ?? throw new InvalidDataException("The tactical line must start before fast forward.");
        fastMatch.MarkPlaybackStarted(startedCue, 2);
        var betweenHighlights = new MatchSnapshot(1919, 0, 1, MatchMode.Idle, Array.Empty<MatchSignal>())
            { FastForwarding = true };
        var replay = new MatchSnapshot(1919, 0, 1, MatchMode.Replay, Array.Empty<MatchSignal>());
        if (!fastMatch.CanContinueTactical(startedCue, betweenHighlights, normalTacticalTiming: false) ||
            fastMatch.CanContinueTactical(startedCue, replay, normalTacticalTiming: false))
            throw new InvalidDataException("A started tactical line may finish in fast forward, but must stop for a replay.");
        var longHalf = new MatchCommentary();
        longHalf.Observe(new MatchSnapshot(1, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true);
        var addedTime = new MatchSnapshot(49 * 250, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        longHalf.Observe(addedTime, 1, false, _ => true);
        if (longHalf.TacticalContentPhase(addedTime) != "上半场")
            throw new InvalidDataException("Four minutes of added time do not prove the second half started.");
        var missingRestart = new MatchSnapshot(70 * 250, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        longHalf.Observe(missingRestart, 2, false, _ => true);
        if (longHalf.TacticalContentPhase(missingRestart) != "阶段未确认")
            throw new InvalidDataException("Do not extend first-half stoppage time indefinitely when transition data is missing.");
        var halftime = new MatchSnapshot(12000, 0, 1, MatchMode.Idle,
            new[] { new MatchSignal(4, 12000, "EventHalfTimeWhistle") });
        if (fastMatch.CanContinueTactical(startedCue, halftime, normalTacticalTiming: true))
            throw new InvalidDataException("The first confirmed halftime frame must preserve the existing tactical playback transition.");
        var intervalMatch = new MatchCommentary();
        intervalMatch.Observe(halftime, 3, false, _ => true);
        var restart = new MatchSnapshot(12001, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(5, 12001, "EventKickOff") });
        intervalMatch.Observe(restart, 4, false, _ => true);
        var secondHalf = new MatchSnapshot(12600, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        intervalMatch.QueueTactical(line, secondHalf, "下半场", 5);
        var secondHalfCue = intervalMatch.Observe(secondHalf, 6, false, _ => true).Next
            ?? throw new InvalidDataException("The next tactical sentence must be ready after halftime.");
        intervalMatch.MarkPlaybackStarted(secondHalfCue, 6);
        var staleInterval = new MatchSnapshot(12601, 0, 1, MatchMode.Idle,
            new[] { new MatchSignal(6, 12000, "EventHalfTimeWhistle") });
        if (!intervalMatch.CanContinueTactical(secondHalfCue, staleInterval, normalTacticalTiming: true))
            throw new InvalidDataException("A late halftime notification must not stop a second-half sentence.");
        var fastHighlight = new MatchSnapshot(1920, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(3, 1920, "EventShotHitsPost") }) { FastForwarding = true };
        var duringFastForward = fastMatch.Observe(fastHighlight, 2.2, true, _ => true);
        if (duringFastForward.Next != null || duringFastForward.StopCurrent || duringFastForward.FadeCurrent)
            throw new InvalidDataException("Fast forward must leave the started tactical line playing and must not start a highlight.");
        var afterTacticalEnds = fastMatch.Observe(
            new MatchSnapshot(1925, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>()) { FastForwarding = true },
            2.3, false, _ => true);
        if (afterTacticalEnds.Next != null)
            throw new InvalidDataException("Fast forward must stay quiet after the tactical line ends.");
        var resumed = fastMatch.Observe(
            new MatchSnapshot(1926, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>()), 2.4, false, _ => true);
        if (resumed.Next?.Scene != CommentaryScene.Woodwork)
            throw new InvalidDataException("Normal playback must resume with an eligible highlight.");

        foreach (var fastForwarding in new[] { true, false })
        {
            var scoringMatch = new MatchCommentary();
            scoringMatch.Observe(quiet, 2, false, _ => true);
            var goal = new MatchSnapshot(1930, 1, 1, MatchMode.Highlights,
                new[] { new MatchSignal(1, 1930, "EventGoalScored", team: "Home", nativeAnyGoal: true) })
                { FastForwarding = fastForwarding };
            var goalCall = scoringMatch.ObserveAfterGoalDetails(goal, 3, false, _ => true).Next;
            if (fastForwarding ? goalCall != null : goalCall?.Scene == null)
                throw new InvalidDataException("A confirmed goal can open a call only outside fast forward.");
        }

        var waitingMatch = new MatchCommentary();
        waitingMatch.QueueTactical(line, quiet, "上半场", 1);
        var fastQuiet = new MatchSnapshot(1920, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>())
            { FastForwarding = true };
        if (waitingMatch.Observe(fastQuiet, 2, false, _ => true).Next != null)
            throw new InvalidDataException("Fast forward must not start a waiting tactical line.");

        var recordedHighlight = new MatchSnapshot(1950, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(3, 1950, "EventShotHitsPost") });
        var replaceSpeech = match.Observe(recordedHighlight, 2.2, true, _ => true, tacticalCue);
        if (replaceSpeech.Next?.Scene != CommentaryScene.Woodwork)
            throw new InvalidDataException("A playable highlight can replace the current tactical line.");
        using var speechHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var settings = body.RootElement.GetProperty("voice_settings");
            if (body.RootElement.GetProperty("text").GetString() != "巴塞罗那可以让亚马尔更早接球。" ||
                settings.GetProperty("instructions")[0].GetString() != BaseVoiceLine.CommentaryBackground + " 平静地说出判断。" ||
                settings.GetProperty("speed").GetDouble() != 1.12 || settings.GetProperty("volume").GetDouble() != 0.9 ||
                settings.TryGetProperty("pitch", out _))
                throw new InvalidDataException("Tactical names and expression must reach the streaming voice request intact.");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(speechResponse) };
        }));
        using (var audio = new LiveSpeechAudio(new DoubaoSpeechClient(speechHttp), testVoice, tacticalCue, tacticalCue.LiveLine))
            await audio.Response;
        var review = new MatchCommentary();
        review.QueueTactical(line, frame, "上半场", 1);
        var checkingScore = new MatchSnapshot(1901, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(8, 1901, "EventVarPreDecisionWasItOffside") });
        if (review.Observe(checkingScore, 2, false, _ => false).Next?.Scene == CommentaryScene.TacticalAnalysis)
            throw new InvalidDataException("A pending review invalidates tactical commentary even without a local review clip.");
        var changedPhase = new MatchCommentary();
        changedPhase.QueueTactical(line, frame, "上半场", 1);
        var nextHalf = new MatchSnapshot(12500, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        if (changedPhase.Observe(nextHalf, 2, false, _ => true).Next?.Scene == CommentaryScene.TacticalAnalysis)
            throw new InvalidDataException("A queued sentence must not cross into the next half.");
        var late = new MatchCommentary();
        late.QueueTactical(line, frame, "上半场", 1);
        if (late.Observe(frame, 6, false, _ => false).Next?.Scene == CommentaryScene.TacticalAnalysis ||
            MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Highlights, 3, 1.5f) ||
            MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Highlights, 3, null) ||
            MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Idle, 12, 1.5f))
            throw new InvalidDataException("Late replies and sustained fast playback must not create tactical audio.");

        var directory = Path.Combine(Path.GetTempPath(), "fm-budget-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (PluginConfiguration.Load(Path.Combine(directory, "old.json")).MatchStreamingBudgetCharacters != 1000)
                throw new InvalidDataException("Old configurations must use the default match budget.");
            Directory.CreateDirectory(directory);
            var budget = new MatchStreamingBudget(0.15m);
            if (!budget.TryReserve(91) || budget.Used != 91)
                throw new InvalidDataException("Reserve the first sentence in this visit.");
            budget.SetLimit(2000);
            if (budget.Limit != 2000 || budget.Used != 91)
                throw new InvalidDataException("Changing settings must preserve usage within the visit.");
            var next = new MatchStreamingBudget(0.15m);
            if (next.Used != 0 || !next.TryReserve(1000) || next.CanRequest ||
                new MatchStreamingBudget(0).CanRequest || budget.Used != 91)
                throw new InvalidDataException("Each entry must have its own full allowance.");
            var attempts = await Task.WhenAll(Task.Run(() => budget.TryReserve(1200)),
                Task.Run(() => budget.TryReserve(1200)));
            if (attempts[0] == attempts[1] || budget.Used != 1291 || budget.CanRequest)
                throw new InvalidDataException("Concurrent sentences must share the current allowance.");
            var custom = Path.Combine(directory, "config.json");
            File.WriteAllText(custom, """{"matchStreamingBudgetYuan":0.10}""");
            if (PluginConfiguration.Load(custom).MatchStreamingBudgetCharacters != 666)
                throw new InvalidDataException("A custom amount must load as a decimal.");
            var closed = new HttpClient(new TestHttpHandler(_ => throw new Exception("No request expected.")));
            closed.Dispose();
            var unsent = new MatchStreamingBudget(20);
            var preparation = new TacticalPreparation();
            var sentence = new SpokenLine("测试。");
            try
            {
                await new DoubaoSpeechClient(closed).SynthesizeAsync(testVoice, "测试。", default,
                    allowDispatch: n => preparation.ReserveSpeech(sentence, unsent, n),
                    onUndispatched: n => preparation.ReleaseUnsentSpeech(sentence, unsent, n));
                throw new Exception("Disposed transport accepted the request.");
            }
            catch (ObjectDisposedException) { }
            if (unsent.Used != 0 || !preparation.CanDispatch(sentence))
                throw new InvalidDataException("Speech rejected before dispatch must release its budget and allow a retry.");
            using var deniedHttp = new HttpClient(new TestHttpHandler(_ =>
                throw new InvalidDataException("A request rejected by the match budget must never reach the service.")));
            var voice = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
                """{"provider":"doubao-voice","model":"doubao-seed-tts-3.0","voice":"test","apiKey":"test-key"}""").AsObject());
            try
            {
                await new DoubaoSpeechClient(deniedHttp).SynthesizeAsync(voice, "不发这句", default,
                    audioChunk: _ => { }, allowDispatch: next.TryReserve);
                throw new InvalidDataException("The exhausted budget must cancel the request.");
            }
            catch (OperationCanceledException)
            {
            }
            var suppressed = new MatchCommentary();
            suppressed.QueueTactical(line, frame, "上半场", 1);
            if (suppressed.Observe(quiet, 2, false, _ => true, allowTactics: false).Next != null)
                throw new InvalidDataException("An exhausted budget must remove an unplayed tactical cue.");
            var fixedTrend = new MatchSnapshot(1920, 0, 1, MatchMode.Highlights,
                new[] { new MatchSignal(4, 1920, "EventSittingBack") });
            if (suppressed.Observe(fixedTrend, 30, false, _ => true, allowTactics: false).Next?.Scene != CommentaryScene.SittingBack)
                throw new InvalidDataException("Exhausting streaming credit must still allow a fixed trend recording.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task CheckTextLimits(ModelChoice model, ModelChoice voice, string speechResponse)
    {
        static string Reply(string text) =>
            System.Text.Json.JsonSerializer.Serialize(new { text, direction = "平静地说。", parameters = new { } });

        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"schemaVersion":1}""");
            var legacy = PluginConfiguration.Load(path);
            if (legacy.TacticalAnalysisMaxCharacters != 120)
                throw new InvalidDataException("The default tactical limit must be 120 billable characters.");
            foreach (var invalid in new[] { "-5", "2.5", "\"60\"", "null", "2147483648" })
            {
                File.WriteAllText(path, "{\"tacticalAnalysisMaxCharacters\":" + invalid + "}");
                try { PluginConfiguration.Load(path); throw new Exception("Invalid tactical limit accepted."); }
                catch (InvalidDataException) { }
            }

            File.WriteAllText(path, """{"tacticalAnalysisMaxCharacters":91}""");
            var configured = PluginConfiguration.Load(path);
            File.WriteAllText(path, """{"tacticalAnalysisMaxCharacters":12}""");
            var shorter = PluginConfiguration.Load(path);
            var fixedLine = AdaptiveLineWriter.Parse(CommentaryScene.ThrowInAwarded, "throwin", Reply(new string('球', 90)));
            if (fixedLine.Text.Length != 90)
                throw new InvalidDataException("Fixed recordings must retain their original limit.");

            File.WriteAllText(path, """{"tacticalAnalysisMaxBillableCharacters":120}""");
            var local = PluginConfiguration.Load(path);
            File.WriteAllText(path, """{"tacticalAnalysisMaxBillableCharacters":119}""");
            var nonRound = PluginConfiguration.Load(path);
            foreach (var (configuration, expectedLimit, promptLimit, sendLimit) in new[]
            {
                (legacy, 120, 60, 120), (local, 120, 60, 120), (local, 120, 60, 116), (nonRound, 119, 59, 119),
                (configured, 182, 91, 182), (shorter, 24, 12, 24), (configured, 182, 91, 24),
            })
            {
                var preparation = new TacticalPreparation();
                var match = new MatchCommentary();
                var frame = new MatchSnapshot(1500, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
                match.Observe(frame, 1, false, _ => true);
                foreach (var length in sendLimit == 120 ? new[] { 131, 121, 120 } : new[] { sendLimit + 1, sendLimit })
                {
                    var text = new string('球', (length - 1) / 2) + (length % 2 == 0 ? "！！" : "。");
                    var writingRequests = 0;
                    var responseText = new TaskCompletionSource<string>();
                    using var textHttp = new HttpClient(new TestHttpHandler(async request =>
                    {
                        using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                        var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                        writingRequests++;
                        if (!prompt.Contains($"正文最多 {promptLimit} 个字符，汉字、数字、字母、空格和标点各算 1 个。", StringComparison.Ordinal))
                            throw new InvalidOperationException("The tactical writing prompt must use half of the configured length, rounding down.");
                        var jsonReply = System.Text.Json.JsonSerializer.Serialize(
                            new { choices = new[] { new { message = new { content = Reply(await responseText.Task) } } } });
                        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(jsonReply) };
                    }));

                    var speechRequests = 0;
                    using var speechHttp = new HttpClient(new TestHttpHandler(async request =>
                    {
                        using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                        if (json.RootElement.GetProperty("text").GetString() != text)
                            throw new InvalidDataException("A legal tactical line must reach speech intact.");
                        speechRequests++;
                        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(speechResponse) };
                    }));

                    preparation.OfferWhole();
                    Task<LiveLine> draft = null;
                    string rejectionReason = null;
                    if (!preparation.TryStartWriting(match, frame, 1, 0, (_, token) =>
                        draft = new TacticalCommentary().WriteAsync(new TextModelClient(textHttp), model, frame,
                            "上半场", null, Array.Empty<MatchPlayer>(), token, maxCharacters: configuration.TacticalAnalysisMaxCharacters,
                            reportRejectedText: (_, reason) => rejectionReason = reason)))
                        throw new InvalidDataException("The tactical request did not reach the writer.");
                    File.WriteAllText(path, $@"{{""tacticalAnalysisMaxBillableCharacters"":{sendLimit}}}");
                    var reloaded = PluginConfiguration.Load(path);
                    responseText.SetResult(text);
                    LiveLine accepted = null;
                    try { accepted = await draft; }
                    catch (InvalidDataException) when (length > expectedLimit && rejectionReason == "正文超过计费字数上限") { }
                    if (length <= expectedLimit ? accepted?.Text != text : accepted != null || rejectionReason != "正文超过计费字数上限")
                        throw new InvalidDataException("The writer must enforce the configured limit before the speech preparation check.");
                    var budget = new MatchStreamingBudget(0.15m);
                    preparation.AdvanceWriting(match, frame, 1.1, 0,
                        cue => new LiveSpeechAudio(new DoubaoSpeechClient(speechHttp), voice, cue, cue.LiveLine,
                            allowDispatch: budget.TryReserve),
                        error =>
                        {
                            if (length <= sendLimit || error is not InvalidDataException)
                                throw new InvalidDataException("Unexpected tactical rejection.", error);
                        }, maxCharacters: reloaded.TacticalAnalysisMaxCharacters);
                    using var audio = preparation.DetachSpeech();
                    if (audio != null)
                        await audio.Response;
                    if (writingRequests != 1 || speechRequests != (length == sendLimit ? 1 : 0) || (length > sendLimit && budget.Used != 0))
                        throw new InvalidDataException("The tactical limit must decide whether the full sentence reaches speech and uses budget.");
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
        Console.WriteLine("Tactical text length: checked old and reloaded configuration, exact limits and zero speech for overlong lines.");
    }
}
