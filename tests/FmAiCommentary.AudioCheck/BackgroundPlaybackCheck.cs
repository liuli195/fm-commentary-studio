using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundPlaybackCheck
{
    internal static async Task<string> Write(MatchBackground background, BackgroundScope scope, int playerId, int limit = 500,
        string name = "同名", string reply = "球队还在寻找机会。", string code = "EventDefaultShot")
    {
        var signal = new MatchSignal(1, 500, code, team: "Home", playerText: name, playerId: playerId);
        var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, new[] { signal });
        var tactics = new TacticalCommentary();
        tactics.Observe(frame);
        var materials = tactics.BackgroundAtOpening(background, scope, frame, null, "上半场", scope.Roster, scope.Saved);
        string prompt = null;
        using var client = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            var content = JsonSerializer.Serialize(new { text = reply, direction = "平静", parameters = new { }, canDeferAcrossHighlight = true });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content } } } })) };
        }));
        var model = new ModelChoice("writer", "writer", new JsonObject { ["model"] = "writer", ["endpoint"] = "https://example.invalid/write" });
        var line = await tactics.WriteAsync(new TextModelClient(client), model, frame, "上半场", null, scope.Roster,
            materials: materials, backgroundMaxCharacters: limit);
        if (line?.Text != reply || prompt == null || prompt.Contains("backgroundIds"))
            throw new InvalidDataException("The ordinary writer must complete with its four existing reply fields.");
        var start = prompt.IndexOf("\n可选背景：", StringComparison.Ordinal);
        return start < 0 ? "" : prompt[start..prompt.IndexOf("\n\n【输出规范】", start, StringComparison.Ordinal)];
    }
}
