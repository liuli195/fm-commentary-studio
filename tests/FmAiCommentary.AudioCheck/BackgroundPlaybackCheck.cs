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
    private static JsonElement[] FactsInRequest(string prompt)
    {
        var start = prompt.LastIndexOf('{', prompt.IndexOf("\"现场来源\"", StringComparison.Ordinal));
        var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(prompt[start..]));
        using var evidence = JsonDocument.ParseValue(ref reader);
        return evidence.RootElement.GetProperty("现实资料").EnumerateArray().Select(row => row.Clone()).ToArray();
    }

    internal static async Task SameWordsDifferentClubs(BackgroundFact[] facts)
    {
        var writer = new TacticalCommentary();
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        foreach (var club in new[] { "南岸", "北城" })
        {
            using var http = new HttpClient(new TestHttpHandler(async request =>
            {
                using var body = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
                var prompt = body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                var id = FactsInRequest(prompt).Single(f => f.GetProperty("对象").GetString() == club).GetProperty("资料编号").GetInt32();
                var content = JsonSerializer.Serialize(new { text = club + "这支球队在当天启用了新球场。", direction = "平静", parameters = new { }, backgroundIds = new[] { id } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })) };
            }));
            var line = await writer.WriteAsync(new TextModelClient(http), model, frame, "上半场", new("南岸", "北城", "示例杯"),
                Array.Empty<MatchPlayer>(), matchDate: "2026-10-10", materials: new(Array.Empty<SavedMatchFact>(), facts));
            if (line?.QuotedBackground.Length != 1 || line.QuotedBackground[0].Subject.Name != club)
                throw new InvalidDataException("An explicit source ID must mark only its own club, leaving the other club available.");
            writer.MarkSpoken(line);
        }
    }

    internal static async Task Run(string directory, ModelChoice voice, string speechResponse)
    {
        var fixture = new FixtureDisplayNames("南岸", "北城", "示例杯");
        var players = new[] { new MatchPlayer(42, "Home", "林海") { KnownRealPlayer = true } };
        var eventRoster = players.Append(new MatchPlayer(93, "Home", "江川")).ToArray();
        var participants = new[] { 93, 42 };
        var entering = MatchPlayer.IncomingSubstitutes("Home", participants, eventRoster, "江川下场，换上 林海。").SingleOrDefault().Name;
        if (!MatchSignal.NeedsDisplayText("EventSubstitution") || entering != "林海" ||
            MatchPlayer.IncomingSubstitutes("Home", participants, eventRoster, "林海、江川换人。").Length != 0 ||
            MatchPlayer.IncomingSubstitutes("Home", new[] { 93 }, eventRoster, "换上 林海。").Length != 0)
            throw new InvalidDataException("Only the event participant explicitly named as coming on can be attributed.");
        var english = new[] { "Alice", "Bob", "Carol", "Dave", "Eve", "Frank" }.Select((name, i) => new MatchPlayer(i + 1, "Home", name)).ToArray();
        var englishIds = english.Select(p => p.Id).ToArray();
        var chinese = MatchPlayer.IncomingSubstitutes("Home", participants, eventRoster, "第60分钟林海替补登场");
        var replacements = MatchPlayer.IncomingSubstitutes("Home", englishIds, english, "Alice replaces Bob and Carol replaces Dave");
        if (chinese is not [{ Id: 42 }] || !replacements.Select(p => p.Name).SequenceEqual(new[] { "Alice", "Carol" }))
            throw new InvalidDataException($"Substitution clauses lost or misassigned players: Chinese [{string.Join(",", chinese)}]; English [{string.Join(",", replacements)}].");
        var chineseRoster = new[] { "林海", "江川", "李青", "刘成" }.Select((name, i) => new MatchPlayer(101 + i, "Home", name)).ToArray();
        var chineseIds = chineseRoster.Select(p => p.Id).ToArray();
        var pairedIds = MatchPlayer.IncomingSubstitutes("Home", chineseIds, chineseRoster, "林海上场换下江川和李青上场换下刘成。").Select(p => p.Id).ToArray();
        var listIds = MatchPlayer.IncomingSubstitutes("Home", englishIds, english, "Alice, Bob and Carol replace Dave, Eve and Frank.").Select(p => p.Id).ToArray();
        var oxfordIds = MatchPlayer.IncomingSubstitutes("Home", new[] { 1, 3, 4, 5, 6 }, english,
            "Alice, Bob, and Carol replace Dave, Eve, and Frank.").Select(p => p.Id);
        if (!pairedIds.SequenceEqual(new[] { 101, 103 }) || !listIds.SequenceEqual(new[] { 1, 2, 3 }) || !oxfordIds.SequenceEqual(new[] { 1, 3 }))
            throw new InvalidDataException($"Replacement subjects were wrong: Chinese [{string.Join(",", pairedIds)}]; English [{string.Join(",", listIds)}].");
        var terminated = MatchPlayer.IncomingSubstitutes("Home", participants, eventRoster, "换上林海、随后比赛恢复。").Select(p => p.Id).ToArray();
        var halfIds = MatchPlayer.IncomingSubstitutes("Home", englishIds, english, "At half-time, Alice and Bob replace Carol and Dave.").Select(p => p.Id).ToArray();
        var doubleIds = MatchPlayer.IncomingSubstitutes("Home", englishIds, english, "Double substitution: Alice and Bob replace Carol and Dave.").Select(p => p.Id).ToArray();
        var originalPlayer = MatchPlayer.IncomingSubstitute("Home", participants, eventRoster, "换上林海、江川。");
        if (terminated is not [42] || halfIds is not [1, 2] || doubleIds is not [1, 2] || originalPlayer?.Id != 42)
            throw new InvalidDataException($"Substitution wording regression: [{string.Join(",", terminated)}], [{string.Join(",", halfIds)}], [{string.Join(",", doubleIds)}], original single ID {originalPlayer?.Id}.");
        var fragments = Enumerable.Repeat("比赛继续。", 8).Append("换上林海和江川。").ToArray();
        var (originalDisplay, fullSubstitution) = MatchSignal.JoinDisplayParts(fragments);
        if (originalDisplay != string.Join(" ", fragments.Take(8)) ||
            MatchPlayer.IncomingSubstitute("Home", participants, eventRoster, originalDisplay) != null ||
            MatchPlayer.IncomingSubstitutes("Home", participants, eventRoster, fullSubstitution).Length != 2)
            throw new InvalidDataException("Only background substitution matching should receive names beyond the eighth display fragment.");
        var saved = new SavedMatchHistory("2026-10-08", Array.Empty<SavedLeagueAppearance>(),
            new[] { new SavedPersonIdentity(42, "Hai Lin", "1990-01-02") });
        var scope = BackgroundScope.For(fixture, "2026-10-10", Array.Empty<MatchPlayer>(), null) with { KnownPeople = new[] { BackgroundScope.Person(players[0], players, saved) } };
        var eventTexts = new[]
        {
            ("是否曾效力对手", "这名球员曾经效力于北城。"),
            ("近期新闻", "这名球员本月在杯赛完成首秀。"),
            ("双方交锋往事", "两队曾经在杯赛决赛相遇。"),
            ("本场比赛的赛前背景", "这是两队在这项赛事的第三次碰面。"),
        };
        using var external = new HttpClient(new TestHttpHandler(async req =>
        {
            using var body = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
            using var q = BackgroundPreparationCheck.ReadQuery(body.RootElement);
            var name = q.RootElement.GetProperty("名称").GetString();
            var question = q.RootElement.GetProperty("问题").GetString();
            var story = eventTexts.FirstOrDefault(x => x.Item1 == question).Item2 ?? (name + "的球场在开幕日正式启用。");
            return BackgroundPreparationCheck.Cited(name, name == "Hai Lin" ? "1990-01-02" : "-", statement: question == "是否曾效力对手" ? "北城" : story,
                eventDate: question == "近期新闻" ? "2026-10-01" : "1998-10-10");
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());

        foreach (var (question, story) in eventTexts)
        {
            var log = new ConcurrentQueue<string>();
            using var research = new MatchBackground(Path.Combine(directory, "three-kinds-" + question), new BackgroundSearchClient(external), log.Enqueue);
            research.Prepare(scope, new("example", "key", "https://example.invalid/v1/responses", ModelChoice.Responses));
            await BackgroundPreparationCheck.Until(() => research.Ready(scope).Length == 2, "Initial preparation failed.");
            var playerTopic = question == eventTexts[0].Item1;
            var news = question == "近期新闻";
            var half = question == "本场比赛的赛前背景";
            if (news)
            {
                research.Opening(scope, scope.Team("Home"), "earlier-team-story");
                await BackgroundPreparationCheck.Until(() => research.Ready(scope).Length == 3, "Earlier club story missing.");
            }
            var writer = new TacticalCommentary();
            var prior = new MatchSnapshot(820, 0, 0, MatchMode.Highlights, playerTopic
                ? new[] { new MatchSignal(0, 820, "EventSubstitution", "江川下场，换上 林海。", "Home", playerText: entering) }
                : Array.Empty<MatchSignal>());
            MatchSnapshot Source(int index) => half
                ? new MatchSnapshot(index == 1 ? 11500 : 23000, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>())
                : new MatchSnapshot(1000 * index + 1, 0, 0, MatchMode.Highlights,
                    playerTopic ? new[] {
                        new MatchSignal(index * 2, 1000 * index, "EventDefaultShot", team: "Home", playerText: entering),
                        new MatchSignal(index * 2 + 1, 1000 * index + 1, "EventShotHitsPost", team: "Home") }
                    : new[] { new MatchSignal(index, 1000 * index + 1, "EventShotHitsPost", team: "Home") });
            var preparation = new TacticalPreparation();
            var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
            var budget = new MatchStreamingBudget(0.10m);
            for (var pass = 0; pass < 2; pass++)
            {
                // The second shot is outside the substitution window. Only the first shot should register the old-club question.
                var source = Source(playerTopic && pass == 1 ? 3 : pass + 1);
                if (news && pass == 0)
                {
                    source = new MatchSnapshot(1249, 0, 0, MatchMode.Highlights, new[] {
                        new MatchSignal(2, 1000, "EventDefaultShot", team: "Home", playerText: entering) });
                    preparation.OfferWhole();
                }
                var opening = 31d + pass * 31;
                CommentaryCue Select(MatchSnapshot frame, double now) => preparation.Observe(match, frame, now, false,
                    cue => cue.Scene == CommentaryScene.Woodwork, _ => true, true, true, out _).Next;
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
                var original = Select(source, opening);
                if (original != null)
                {
                    match.MarkPlaybackStarted(original, opening);
                    preparation.RememberHighlightText(original, "射门打在门柱上。");
                }
                Task<LiveLine> draft = null;
                var hasSource = false;
                using var localWriter = new HttpClient(new TestHttpHandler(async req =>
                {
                    using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
                    var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                    var factsInRequest = FactsInRequest(prompt);
                    hasSource = factsInRequest.Any(f => f.GetProperty("事实").GetString() == story);
                    if (news && pass == 1 && (!hasSource || factsInRequest.Length < 4))
                        throw new InvalidDataException("The next unrelated highlight did not receive all four verified match facts.");
                    if (playerTopic && pass == 1 && !factsInRequest.Any(f => f.GetProperty("主题").GetString() == "近期新闻"))
                        throw new InvalidDataException("The next writing opportunity did not receive both player topics.");
                    var line = hasSource && pass == 1 ? (playerTopic ? "对面的北城，也是他以前穿过的球衣。" : story) : "无";
                    var output = playerTopic && hasSource
                        ? JsonSerializer.Serialize(new { text = line, direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true, backgroundIds = new[] { factsInRequest.Single(f => f.GetProperty("事实").GetString() == story).GetProperty("资料编号").GetInt32(), 99 } })
                        : JsonSerializer.Serialize(new { text = line, direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true });
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                        new { choices = new[] { new { message = new { content = output } } } })) };
                }));
                if (!preparation.TryStartWriting(match, source, opening, 0, (topic, token) =>
                {
                    var phase = match.TacticalPhase(source);
                    var facts = writer.BackgroundAtOpening(research, scope, source, topic?.Cue, phase, players, saved);
                    return draft = writer.WriteAsync(new TextModelClient(localWriter), model, source, phase, fixture, players, token,
                        highlight: topic, matchDate: scope.Date, materials: facts);
                })) throw new InvalidDataException("The real opening did not accept " + question + " pass " + pass);
                var line = await draft;
                if (pass == 0)
                {
                    if (line != null || (playerTopic || news) && hasSource) throw new InvalidDataException("A pending lookup was injected into an already submitted request.");
                    preparation.AdvanceWriting(match, source, opening, 0, _ => throw new InvalidDataException(), _ => { });
                    await BackgroundPreparationCheck.Until(() => log.Any(x => x.Contains("已就绪") && x.Contains(question)),
                        "The real opening failed to register " + question);
                    if (Select(source, opening + 1) != null || preparation.TryStartWriting(match, source, opening + 1, 0,
                        (_, _) => throw new InvalidDataException("Late facts revived an old opening."))) throw new InvalidDataException("Late result opened a new slot.");
                    if (playerTopic)
                    {
                        var nextShot = new MatchSnapshot(1850, 0, 0, MatchMode.Highlights, new[] {
                            new MatchSignal(7, 1800, "EventDefaultShot", team: "Home", playerText: entering) });
                        writer.Observe(nextShot);
                        writer.BackgroundAtOpening(research, scope, nextShot, null, "上半场", players, saved);
                        await BackgroundPreparationCheck.Until(() => research.Ready(scope).Any(f => f.Subject.IsNews),
                            "An unused former-club fact kept replacing the next player's genuine news question.");
                    }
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
                if (original != null)
                    preparation.EndOriginal(original, opening + 0.5, natural: true);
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
                    matchDate: scope.Date, materials: new(Array.Empty<SavedMatchFact>(), line.QuotedBackground)) != null)
                    throw new InvalidDataException("Repeating the same already-spoken fact under a different opening was allowed.");
            }
            if (news)
            {
                var nextMatch = scope with { Date = "2026-10-11" };
                research.Prepare(nextMatch, null);
                await BackgroundPreparationCheck.Until(() => research.Ready(nextMatch).Any(f => f.Subject.IsNews), "Next match did not load its initial facts.");
                var opening = new TacticalCommentary();
                var shot = new MatchSnapshot(1300, 0, 0, MatchMode.Highlights, new[] {
                    new MatchSignal(1, 1051, "EventDefaultShot", team: "Home", playerText: entering) });
                opening.Observe(shot);
                opening.BackgroundAtOpening(research, nextMatch, shot, null, "上半场", players, saved);
                var next = new MatchSnapshot(2000, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
                var ready = opening.BackgroundAtOpening(research, nextMatch, next, null, "上半场", players, saved);
                var expectTwoDates = false;
                using var check = new HttpClient(new TestHttpHandler(async req =>
                {
                    using var json = JsonDocument.Parse(await req.Content.ReadAsStringAsync());
                    var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
                    if (expectTwoDates && !FactsInRequest(prompt).Any(f => f.GetProperty("发生日期").GetString() == "2026-09-25"))
                        throw new InvalidDataException("An older valid cached story for the same subject was lost at the real writer.");
                    if (!FactsInRequest(prompt).Any(f => f.GetProperty("事实").GetString() == story))
                        throw new InvalidDataException("News reused by this match was missing at its next writing request.");
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                        new { choices = new[] { new { message = new { content = "{\"text\":\"无\",\"direction\":\"平静\",\"parameters\":{}}" } } } })) };
                }));
                await opening.WriteAsync(new TextModelClient(check), model, next, "上半场", fixture, players, matchDate: nextMatch.Date, materials: ready);
                var cache = Path.Combine(directory, "three-kinds-" + question);
                var latest = Directory.EnumerateFiles(cache, "2026-10-01*.json", SearchOption.AllDirectories).Single();
                var row = JsonSerializer.Deserialize<BackgroundFact>(File.ReadAllText(latest));
                var old = row with { EventDate = "2026-09-25", Text = "这名球员九月首次戴上队长袖标。" };
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(latest), old.EventDate + ".json"), JsonSerializer.Serialize(old));
                var reloadLog = new ConcurrentQueue<string>();
                using var reload = new MatchBackground(cache, new BackgroundSearchClient(external), reloadLog.Enqueue);
                reload.Prepare(nextMatch, null);
                opening.BackgroundAtOpening(reload, nextMatch, shot, null, "上半场", players, saved);
                await BackgroundPreparationCheck.Until(() => reloadLog.Any(entry => entry.Contains("复用：球员，近期新闻")), "News cache did not reload offline.");
                expectTwoDates = true;
                ready = opening.BackgroundAtOpening(reload, nextMatch, next, null, "上半场", players, saved);
                await opening.WriteAsync(new TextModelClient(check), model, next, "上半场", fixture, players, matchDate: nextMatch.Date, materials: ready);
            }
        }
        Console.WriteLine("Background playback: a confirmed substitution followed by a shot, pair of clubs and half-time fixture contexts all reached the shared speech selector; no late opening or repeated fact.");
    }
}
