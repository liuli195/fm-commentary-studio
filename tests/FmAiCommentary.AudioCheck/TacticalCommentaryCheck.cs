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
                Content = new StringContent("""{"choices":[{"message":{"content":"主队这段时间可以更快把球送到门前。"}}]}"""),
            };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse(
            """{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var line = await data.WriteAsync(new TextModelClient(http), model, frame, "下半场",
            new FixtureDisplayNames("示例主队", "示例客队", "示例赛事"),
            new[] { new MatchPlayer(1, "Home", "甲球员"), new MatchPlayer(2, "Away", "乙球员") });
        if (line != "主队这段时间可以更快把球送到门前。")
            throw new InvalidDataException("A single qualified tactical response must reach playback.");
        var match = new MatchCommentary();
        match.QueueTactical(line, frame.Clock, 1);
        var cue = match.Observe(frame, 1, false, _ => true).Next;
        if (cue?.Scene != CommentaryScene.Shot)
            throw new InvalidDataException("The live shot must come before a tactical response.");
        var quiet = new MatchSnapshot(1901, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        if (match.Observe(quiet, 2, false, _ => true).Next?.LiveLine?.Detail != line)
            throw new InvalidDataException("The shared queue must offer the tactical response in the next gap.");
    }
}
