using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class TacticalCommentaryCheck
{
    internal static async Task Run()
    {
        var frame = new MatchSnapshot(1900, 0, 1, MatchMode.Highlights,
            new[] { new MatchSignal(7, 1880, "EventDefaultShot", team: "Home", playerText: "甲球员") });
        var data = new TacticalCommentary();
        data.Observe(frame);
        data.ObserveTrend(new CommentaryCue(CommentaryScene.RepeatedChances, "sample", 1885, 0) { Team = "Home" });
        var responseText = "【主队】这段时间可以更快把球送到门前。";
        var expectCurrentStatistics = true;
        (int Clock, int AwayGoals)? expectedHistory = null;
        int? expectedEarlierSegment = 500;
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var payload = await request.Content.ReadAsStringAsync();
            using var json = System.Text.Json.JsonDocument.Parse(payload);
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!prompt.Contains("示例主队") || !prompt.Contains("乙球员") || !prompt.Contains("EventDefaultShot") ||
                expectCurrentStatistics && !prompt.Contains("RepeatedChances"))
                throw new InvalidDataException("The tactical request must carry both team rosters and observed events.");
            if (!prompt.Contains("截至采样时刻的累计值"))
                throw new InvalidDataException("The tactical prompt must distinguish cumulative totals from each segment's increment.");
            using var matchData = System.Text.Json.JsonDocument.Parse(prompt[prompt.IndexOf('\n')..].Trim());
            var board = matchData.RootElement.GetProperty("完整统计看板");
            if (expectCurrentStatistics && (board.ValueKind != System.Text.Json.JsonValueKind.Object ||
                board.GetProperty("采样时间刻").GetInt32() != 1800 ||
                board.GetProperty("主队").GetProperty("成功传球").GetInt32() != 15 ||
                board.GetProperty("客队").GetProperty("成功传球").GetInt32() != 11 ||
                board.GetProperty("主队").GetProperty("射门").GetInt32() != 0 ||
                board.GetProperty("客队").TryGetProperty("射门", out _)))
                throw new InvalidDataException("The tactical request must carry the time, both teams and the difference between zero and unknown.");
            if (expectCurrentStatistics)
            {
                var ratings = board.GetProperty("本场球员评分");
                if (ratings.GetProperty("球员1").GetDouble() != 7.3 || ratings.GetProperty("球员2").GetDouble() != 6.8 ||
                    ratings.TryGetProperty("球员3", out _) || ratings.TryGetProperty("球员99", out _))
                    throw new InvalidDataException("Ratings must belong to the matching player references on both teams.");
            }
            var trend = matchData.RootElement.GetProperty("分段球队统计");
            if (expectedEarlierSegment is int earlier && (trend.GetArrayLength() != 1 ||
                trend[0].GetProperty("采样时间刻").GetInt32() != earlier || trend[0].GetProperty("客队进球").GetInt32() != 0 ||
                trend[0].GetProperty("主队").GetProperty("成功传球").GetInt32() != 4) ||
                !expectedEarlierSegment.HasValue && trend.GetArrayLength() != 0)
                throw new InvalidDataException("The model must receive only retained and time-ordered earlier team data.");
            if (!expectCurrentStatistics && board.ValueKind != System.Text.Json.JsonValueKind.Null)
                throw new InvalidDataException("A future, stale or score-mismatched snapshot must be absent from the request.");
            var history = matchData.RootElement.GetProperty("较早的统计看板");
            if (expectedHistory is { } expected && (history.GetProperty("采样时间刻").GetInt32() != expected.Clock ||
                history.GetProperty("客队进球").GetInt32() != expected.AwayGoals ||
                history.GetProperty("客队").GetProperty("成功传球").GetInt32() != 11) ||
                !expectedHistory.HasValue && history.ValueKind != System.Text.Json.JsonValueKind.Null)
                throw new InvalidDataException("A trustworthy past board must retain its own time and score, and must not return after rewinding.");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                    new { choices = new[] { new { message = new { content = responseText } } } })),
            };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
            """{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var statistics = new TacticalTeamStatistics(1800, 0, 1,
            new Dictionary<string, double> { ["成功传球"] = 15, ["射门"] = 0 },
            new Dictionary<string, double> { ["成功传球"] = 11 })
        {
            PlayerRatings = new Dictionary<int, double> { [1] = 7.3, [2] = 6.8, [99] = 9.9 },
        };
        Task<string> Write() => data.WriteAsync(new TextModelClient(http), model, frame, "上半场",
            new FixtureDisplayNames("示例主队", "示例客队", "示例赛事"),
            new[] { new MatchPlayer(1, "Home", "甲球员"), new MatchPlayer(2, "Away", "乙球员"), new MatchPlayer(3, "Home", "替补") });
        data.ObserveStatistics(statistics with
        {
            Clock = 500,
            AwayGoals = 0,
            Home = new Dictionary<string, double> { ["成功传球"] = 4 },
        });
        data.ObserveStatistics(statistics);
        if (!data.HasNewCurrentStatistics(frame, null) || data.HasNewCurrentStatistics(frame, data.StatisticsRevision))
            throw new InvalidDataException("A fresh team board alone must qualify for the existing quiet slot, once for each revision.");
        var line = await Write();
        if (line != "示例主队这段时间可以更快把球送到门前。")
            throw new InvalidDataException("A single qualified tactical response must reach playback.");
        foreach (var invalid in new[] { "【主队】已经领先三球，可以稳住节奏。", "【主队】以【客队进球】比【主队进球】领先。",
            "【球员50】可以前插。" })
        {
            responseText = invalid;
            if (await Write() != null)
                throw new InvalidDataException("A model cannot invent a margin, swap the score, or refer to an unknown player.");
        }
        responseText = "【比分】，主队还能加强进攻。";
        if (await Write() != "主队0比1客队，主队还能加强进攻。")
            throw new InvalidDataException("A requested score line must use its canonical orientation.");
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
        var match = new MatchCommentary();
        if (match.CanQueueTactical(24.99, lastAnalysisRequest: 0) || !match.CanQueueTactical(25, lastAnalysisRequest: 0))
            throw new InvalidDataException("An unanswered model request must reuse the existing tactical interval.");
        match.QueueTactical(line, frame, "上半场", 1);
        var cue = match.Observe(frame, 1, false, _ => true).Next;
        if (cue?.Scene != CommentaryScene.Shot)
            throw new InvalidDataException("The live shot must come before a tactical response.");
        var quiet = new MatchSnapshot(1901, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        if (match.Observe(quiet, 2, false, _ => true).Next?.LiveLine?.Detail != line)
            throw new InvalidDataException("The shared queue must offer the tactical response in the next gap.");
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
            if (PluginConfiguration.Load(Path.Combine(directory, "old.json")).MatchStreamingBudgetYuan != 0.15m)
                throw new InvalidDataException("Old configurations must use the default match budget.");
            Directory.CreateDirectory(directory);
            var legacy = Path.Combine(directory, BaseVoiceCache.VoiceKey("old-save") + "-9.json");
            File.WriteAllText(legacy, """{"Limit":1000,"Used":950,"Stopped":false}""");
            var ambiguous = new MatchStreamingBudget(directory, "season-and-teams", 9, 0.15m);
            if (ambiguous.CanRequest || ambiguous.TryReserve(51))
                throw new InvalidDataException("An unattributed legacy ledger must not issue another fixture allowance.");
            if (ambiguous.UnavailableReason != "旧额度归属尚未确认。")
                throw new InvalidDataException("A blocked legacy balance must be distinguishable from a spent allowance.");
            var scope = MatchStreamingBudget.FixtureScope(2026, 7, 0, 12, 34);
            if (scope == null || scope == MatchStreamingBudget.FixtureScope(2026, 7, 0, 34, 12) ||
                MatchStreamingBudget.FixtureScope(2026, 7, 0, 0, 34) != null)
                throw new InvalidDataException("A fixture uses stable home and away IDs, never a screen label.");
            var budget = new MatchStreamingBudget(directory, scope, 3, 0.15m);
            if (!budget.TryReserve(999) || !budget.CanRequest)
                throw new InvalidDataException("The default budget must admit just below 1,000 billable characters.");
            var reopened = new MatchStreamingBudget(directory, scope, 3, 1m);
            if (reopened.TryReserve(2) || reopened.CanRequest)
                throw new InvalidDataException("The same fixture must retain its original balance and stop if one character short.");
            var next = new MatchStreamingBudget(directory, "save", 4, 0.15m);
            if (!next.TryReserve(1000) || next.CanRequest ||
                new MatchStreamingBudget(directory, "save", 5, 0).CanRequest)
                throw new InvalidDataException("A new fixture gets its own budget and a zero setting suppresses commentary.");
            var reverse = MatchStreamingBudget.FixtureScope(2026, 7, 0, 34, 12);
            var other = new MatchStreamingBudget(directory, reverse, 3, 0.15m);
            if (!other.TryReserve(100) || reopened.CanRequest)
                throw new InvalidDataException("A different fixture sharing a number must not consume the original allowance.");

            var contender = new MatchStreamingBudget(directory, reverse, 3, 0.15m);
            var reservations = await Task.WhenAll(Task.Run(() => other.TryReserve(700)),
                Task.Run(() => contender.TryReserve(700)));
            var restored = new MatchStreamingBudget(directory, reverse, 3, 1m);
            if (reservations[0] == reservations[1] || restored.Used != 800 || restored.Limit != 1000)
                throw new InvalidDataException("Two callers must never reserve more than one fixture allowance.");
            var lockFile = Path.Combine(directory, "fixtures", BaseVoiceCache.VoiceKey(reverse) + "-3.json.lock");
            using (File.Open(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (new MatchStreamingBudget(directory, reverse, 3, 1m).CanRequest)
                    throw new InvalidDataException("An unreadable allowance must block dispatch.");
            }
            if (new MatchStreamingBudget(directory, reverse, 3, 1m).Used != 800)
                throw new InvalidDataException("Retrying after a lock releases must retain all usage.");
            var custom = Path.Combine(directory, "config.json");
            File.WriteAllText(custom, """{"matchStreamingBudgetYuan":0.10}""");
            if (PluginConfiguration.Load(custom).MatchStreamingBudgetYuan != 0.10m)
                throw new InvalidDataException("A custom amount must load as a decimal.");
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
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
