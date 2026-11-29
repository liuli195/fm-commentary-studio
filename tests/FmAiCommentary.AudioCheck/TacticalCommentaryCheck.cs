using System;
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
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var payload = await request.Content.ReadAsStringAsync();
            using var json = System.Text.Json.JsonDocument.Parse(payload);
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            if (!prompt.Contains("示例主队") || !prompt.Contains("乙球员") || !prompt.Contains("EventDefaultShot"))
                throw new InvalidDataException("The tactical request must carry both team rosters and observed events.");
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"【主队】这段时间可以更快把球送到门前。"}}]}"""),
            };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
            """{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var line = await data.WriteAsync(new TextModelClient(http), model, frame, "下半场",
            new FixtureDisplayNames("示例主队", "示例客队", "示例赛事"),
            new[] { new MatchPlayer(1, "Home", "甲球员"), new MatchPlayer(2, "Away", "乙球员") });
        if (line != "示例主队这段时间可以更快把球送到门前。")
            throw new InvalidDataException("A single qualified tactical response must reach playback.");
        var match = new MatchCommentary();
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
            MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Idle, 12, 1.5f))
            throw new InvalidDataException("Late replies and sustained fast playback must not create tactical audio.");

        var directory = Path.Combine(Path.GetTempPath(), "fm-budget-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (PluginConfiguration.Load(Path.Combine(directory, "old.json")).MatchStreamingBudgetYuan != 0.15m)
                throw new InvalidDataException("Old configurations must use the default match budget.");
            var budget = new MatchStreamingBudget(directory, "save", 3, 0.15m);
            if (!budget.TryReserve(999) || !budget.CanRequest)
                throw new InvalidDataException("The default budget must admit just below 1,000 billable characters.");
            var reopened = new MatchStreamingBudget(directory, "save", 3, 1m);
            if (reopened.TryReserve(2) || reopened.CanRequest)
                throw new InvalidDataException("The same fixture must retain its original balance and stop if one character short.");
            var next = new MatchStreamingBudget(directory, "save", 4, 0.15m);
            if (!next.TryReserve(1000) || next.CanRequest ||
                new MatchStreamingBudget(directory, "save", 5, 0).CanRequest)
                throw new InvalidDataException("A new fixture gets its own budget and a zero setting suppresses commentary.");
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
