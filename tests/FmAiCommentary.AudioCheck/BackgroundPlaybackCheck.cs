using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class BackgroundPlaybackCheck
{
    internal static async Task Run(string directory, ModelChoice voice, string speechResponse)
    {
        var fixture = new FixtureDisplayNames("南岸", "北城", "示例杯");
        var players = new[] { new MatchPlayer(42, "Home", "林海") { KnownRealPlayer = true } };
        var eventRoster = players.Append(new MatchPlayer(93, "Home", "江川")).ToArray();
        var participants = new[] { 93, 42 };
        var entering = MatchPlayer.IncomingSubstitute("Home", participants, eventRoster, "江川下场，换上 林海。");
        if (!MatchSignal.NeedsDisplayText("EventSubstitution") || entering?.Id != 42 ||
            MatchPlayer.IncomingSubstitute("Home", participants, eventRoster, "林海、江川换人。") != null ||
            MatchPlayer.IncomingSubstitute("Home", new[] { 93 }, eventRoster, "换上 林海。") != null)
            throw new InvalidDataException("Only the event participant explicitly named as coming on can be attributed.");
        var saved = new SavedMatchHistory("2026-10-08", Array.Empty<SavedLeagueAppearance>(),
            new[] { new SavedPersonIdentity(42, "Hai Lin", "1990-01-02") });
        var scope = BackgroundScope.For(fixture, "2026-10-10", Array.Empty<MatchPlayer>(), null);
        var eventTexts = new[]
        {
            ("是否曾效力对手", "他曾经为北城踢过联赛。"),
            ("双方交锋往事", "两队曾经在杯赛决赛相遇。"),
            ("本场比赛的赛前背景", "这是两队在这项赛事的第三次碰面。"),
        };
        var log = new ConcurrentQueue<string>();
        using var external = new HttpClient(new TestHttpHandler(async req =>
        {
            using var body = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            using var q = BackgroundPreparationCheck.ReadQuery(body.RootElement);
            var name = q.RootElement.GetProperty("名称").GetString();
            var question = q.RootElement.GetProperty("问题").GetString();
            var story = eventTexts.FirstOrDefault(x => x.Item1 == question).Item2 ?? "球场在开幕日正式启用。";
            return BackgroundPreparationCheck.Cited(name, name == "Hai Lin" ? "1990-01-02" : "-", statement: story);
        }));
        using var research = new MatchBackground(Path.Combine(directory, "three-kinds"), new BackgroundSearchClient(external), log.Enqueue);
        research.Prepare(scope, new("example", "key", "https://example.invalid/v1/responses", ModelChoice.Responses));
        await BackgroundPreparationCheck.Until(() => research.Ready(scope).Length == 3, "Initial preparation failed.");
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());

        foreach (var (question, story) in eventTexts)
        {
            var playerTopic = question == eventTexts[0].Item1;
            var half = question == eventTexts[2].Item1;
            var writer = new TacticalCommentary();
            var prior = new MatchSnapshot(820, 0, 0, MatchMode.Highlights, playerTopic
                ? new[] { new MatchSignal(0, 820, "EventSubstitution", "江川下场，换上 林海。", "Home", playerText: entering.Value.Name) }
                : Array.Empty<MatchSignal>());
            MatchSnapshot Source(int index) => half
                ? new MatchSnapshot(index == 1 ? 11500 : 23000, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>())
                : new MatchSnapshot(1000 * index + 1, 0, 0, MatchMode.Highlights,
                    playerTopic ? new[] {
                        new MatchSignal(index * 2, 1000 * index, "EventDefaultShot", team: "Home", playerText: entering.Value.Name),
                        new MatchSignal(index * 2 + 1, 1000 * index + 1, "EventShotHitsPost", team: "Home") }
                    : new[] { new MatchSignal(index, 1000 * index + 1, "EventShotHitsPost", team: "Home") });
            var preparation = new TacticalPreparation();
            var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
            var budget = new MatchStreamingBudget(0.10m);
            for (var pass = 0; pass < 2; pass++)
            {
                // The second shot is outside the substitution window. Only the first shot should register the old-club question.
                var source = Source(playerTopic && pass == 1 ? 3 : pass + 1);
                var opening = 31d + pass * 31;
                CommentaryCue Select(MatchSnapshot frame, double now) => preparation.Observe(match, frame, now, false,
                    _ => false, _ => true, true, true, out _).Next;
                if (pass == 0)
                {
                    writer.Observe(prior);
                    Select(prior, 0);
                    if (playerTopic && preparation.TryStartWriting(match, prior, 30, 0,
                        (_, _) => throw new InvalidDataException("The substitution created an extra writing opportunity.")))
                        throw new InvalidDataException("A substitution alone opened a new slot.");
                }
                if (half)
                {
                    Select(new MatchSnapshot(source.Clock, 0, 0, MatchMode.Highlights, new[]
                    {
                        new MatchSignal(30 + pass, source.Clock, pass == 0 ? "EventHalfTimeWhistle" : "EventFinalWhistle")
                    }), opening - 1);
                    preparation.OfferWhole();
                }
                writer.Observe(source);
                Select(source, opening);
                Task<LiveLine> draft = null;
                var hasSource = false;
                using var localWriter = new HttpClient(new TestHttpHandler(async req =>
                {
                    using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
                    var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                    hasSource = prompt.Contains(story);
                    var line = hasSource ? (playerTopic ? "对面的北城，也是他以前穿过的球衣。" : story) : "无";
                    var output = playerTopic && hasSource
                        ? JsonSerializer.Serialize(new { text = line, direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true, backgroundIds = new[] { 1, 99 } })
                        : JsonSerializer.Serialize(new { text = line, direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true });
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                        new { choices = new[] { new { message = new { content = output } } } })) };
                }));
                if (!preparation.TryStartWriting(match, source, opening, 0, (topic, token) =>
                {
                    var phase = match.TacticalPhase(source);
                    var facts = writer.BackgroundAtOpening(research, scope, source, topic?.Cue, phase, players, saved);
                    return draft = writer.WriteAsync(new TextModelClient(localWriter), model, source, phase, fixture, players, token,
                        highlight: topic, matchDate: scope.Date, saved: saved, real: facts);
                })) throw new InvalidDataException("The real opening did not accept " + question);
                var line = await draft;
                if (pass == 0)
                {
                    if (line != null || hasSource) throw new InvalidDataException("A pending lookup was injected into an already submitted request.");
                    preparation.AdvanceWriting(match, source, opening, 0, _ => throw new InvalidDataException(), _ => { });
                    await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("已就绪") && x.Contains(question)),
                        "The real opening failed to register " + question);
                    if (Select(source, opening + 1) != null || preparation.TryStartWriting(match, source, opening + 1, 0,
                        (_, _) => throw new InvalidDataException("Late facts revived an old opening."))) throw new InvalidDataException("Late result opened a new slot.");
                    continue;
                }
                if (line?.Text != (playerTopic ? "对面的北城，也是他以前穿过的球衣。" : story) || !hasSource) throw new InvalidDataException("The next valid opening missed the source: " + question);
                using var audioHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(speechResponse) })));
                var speech = new DoubaoSpeechClient(audioHttp);
                preparation.AdvanceWriting(match, source, opening, 0, cue => new LiveSpeechAudio(speech, voice, cue, cue.LiveLine,
                    allowDispatch: n => preparation.ReserveSpeech(cue.LiveLine.Speech, budget, n), requestedAt: opening),
                    error => throw error);
                using var sound = preparation.Speech;
                if (sound == null) throw new InvalidDataException("No audio prepared: " + question);
                await sound.Response.WaitAsync(TimeSpan.FromSeconds(3));
                var chosen = Select(source, opening + 0.5);
                if (chosen != sound.Cue) throw new InvalidDataException("The regular selector missed the completed " + question);
                match.MarkPlaybackStarted(chosen, opening + 0.5);
                writer.MarkSpoken(chosen.LiveLine);
                if (line.QuotedBackground.Length != 1) throw new InvalidDataException("No trace of the spoken source.");
                using var repeatHttp = new HttpClient(new TestHttpHandler(_ =>
                {
                    var repeated = JsonSerializer.Serialize(new { text = "再说一句，" + story, direction = "平静。", parameters = new { } });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                        new { choices = new[] { new { message = new { content = repeated } } } })) });
                }));
                if (await writer.WriteAsync(new TextModelClient(repeatHttp), model, source, "上半场", fixture, players,
                    matchDate: scope.Date, real: line.QuotedBackground) != null)
                    throw new InvalidDataException("Repeating the same already-spoken fact under a different opening was allowed.");
            }
        }
        Console.WriteLine("Background playback: a confirmed substitution followed by a shot, pair of clubs and half-time fixture contexts all reached the shared speech selector; no late opening or repeated fact.");
    }
}
