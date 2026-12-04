using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class TacticalFollowUpCheck
{
    internal static async Task Run(ModelChoice voice, string response)
    {
        static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static MatchSnapshot Frame(int clock, int index = 0, string code = null, int home = 0,
            MatchMode mode = MatchMode.Highlights, bool fast = false) =>
            new MatchSnapshot(clock, home, 0, mode, code == null ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(index, clock, code, team: "Home", playerText: "林海") }) { FastForwarding = fast };

        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        match.SetPlaybackIntervals(0, 0, 25);
        using var handler = new LocalSpeech();
        using var http = new HttpClient(handler);
        var speech = new DoubaoSpeechClient(http);
        const string text = "林海这脚打中立柱，他曾经为海港踢过联赛。";
        var line = new LiveLine("tactics/sample", text, "", default, new SpokenLine(text), true);
        var budget = new MatchStreamingBudget(DoubaoSpeechClient.EstimateBillableCharacters(text) * MatchStreamingBudget.YuanPerCharacter);

        CommentaryCue Select(MatchSnapshot frame, double now, bool playing = false, bool recordings = true, bool timing = true) =>
            preparation.Observe(match, frame, now, playing, _ => recordings, _ => true,
                timing, budget.CanRequest, out _).Next;

        LiveSpeechAudio Send(CommentaryCue cue) => new(speech, voice, cue, cue.LiveLine,
            allowDispatch: characters => preparation.ReserveSpeech(cue.LiveLine.Speech, budget, characters),
            requestedAt: cue.QueuedAt);

        var source = Frame(1000, 1, "EventShotHitsPost");
        Check(Select(source, 30, recordings: false) == null, "A missing fixed recording should remain silent.");
        var written = new TaskCompletionSource<LiveLine>();
        var writes = 0;
        (CommentaryCue Cue, string OriginalText)? offered = null;
        Check(preparation.TryStartWriting(match, source, 30, 0, (topic, _) =>
        {
            Check(topic?.Cue.Source == "EventShotHitsPost" && topic.Value.Cue.SignalIndex == 1,
                "A confirmed highlight can offer facts without a fixed recording.");
            offered = topic;
            writes++;
            return written.Task;
        }), "A confirmed highlight should enter the unified preparation path.");

        var throwIn = Select(Frame(1080, 2, "EventRestartThrowIn"), 34);
        Check(throwIn?.Scene == CommentaryScene.ThrowInAwarded, "Writing must not block ordinary playback.");
        match.MarkPlaybackStarted(throwIn, 34);
        var sample = new SavedLeagueAppearance(42, 73, "海港", 2);
        var saved = new SavedMatchHistory("2027-02-02", new[] { sample });
        var names = new[] { new MatchPlayer(42, "Home", "林海") };
        var offlineRoster = MatchPlayer.UpdateRoster(Array.Empty<MatchPlayer>(), names);
        Check(offlineRoster.Length == 1 && saved.For("2027-02-03", offlineRoster).Length == 1,
            "With no selected voice the live roster did not reach saved match history.");
        Check(saved.For(null, names).Length == 0 && saved.For("2027-02-01", names).Length == 0 &&
            saved.For("2027-02-03", names.Append(new MatchPlayer(42, "Away", "同编号")).ToArray()).Length == 0 &&
            saved.For("2027-02-03", Array.Empty<MatchPlayer>()).Length == 0 &&
            saved.For("2027-02-03", new[] { new MatchPlayer(81, "Home", "林海") }).Length == 0,
            "Missing date, rewind, duplicate IDs, empty roster and another identity must omit saved history.");
        using var temp = new TemporarySaveForCommentary();
        var reader = new SaveHistoryReader(System.IO.Path.Combine(temp.Path, "absent"));
        var expanded = new TaskCompletionSource<SavedMatchHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = new SaveHistoryReader(temp.Path, (_, selected, _) => selected.Length == 1 ? Task.FromResult(saved) : expanded.Task);
        var version = SaveFileVersion.Read(temp.Path);
        previous.Prepare(version, names);
        await BackgroundPreparationCheck.Until(() => previous.Ready(version) == saved, "The initial saved roster did not finish.");
        var extra = new MatchPlayer(81, "Away", "迟到球员");
        previous.Prepare(version, names.Append(extra).ToArray());
        Check(previous.Ready(version) == saved, "Expanding the same save's squad dropped the already verified history while rereading.");
        var progress = new System.Collections.Generic.List<string>();
        previous.ReportStatus(version, 2, "2027-02-03", progress.Add);
        Check(progress.Single().Contains("正在读取，仍使用已就绪履历"), "The pending roster extension was reported as a successful new read.");
        var replacement = saved with { Rows = new[] { sample, new SavedLeagueAppearance(extra.Id, 77, "另一队", 1) } };
        expanded.SetResult(replacement);
        await BackgroundPreparationCheck.Until(() => previous.Ready(version) == replacement, "The expanded result did not replace the previous history.");
        previous.Reset();
        Check(previous.Ready(version) == null, "A reset kept private saved history.");
        var statuses = new System.Collections.Generic.List<string>();
        var file = SaveFileVersion.Read(temp.Path);
        reader.Prepare(file, offlineRoster);
        await BackgroundPreparationCheck.Until(() =>
        {
            reader.ReportStatus(file, offlineRoster.Length, null, statuses.Add);
            return statuses.Any(status => status.Contains("读取未成功"));
        }, "An offline reader without a tool must report the degraded outcome, even while the game date is pending.");
        var count = statuses.Count;
        reader.ReportStatus(file, offlineRoster.Length, null, statuses.Add);
        Check(statuses.Count == count && statuses.All(status => !status.Contains(temp.Path) && !status.Contains("林海")),
            "Offline read diagnostics must be deduplicated and omit private names and paths.");
        reader.Reset();
        var session = new SaveHistorySession();
        session.Loading(temp.Path, false);
        Check(session.CurrentFile == null, "A load request alone cannot authorize reading the file.");
        session.Observe(true, false);
        Check(session.CurrentFile?.Path == temp.Path, "The loaded career should establish a versioned file.");
        Check(!session.ShouldPollCommentary(false, false, true) && session.ShouldPollCommentary(true, true, false) &&
            session.CurrentFile == null, "Re-enabling after creating a new career retained the previous save.");
        session.Loading(temp.Path, false);
        session.Observe(true, false);
        session.Loading(null, true);
        Check(session.CurrentFile == null, "Suppress the old career as soon as another load starts.");
        session.ConfirmLoaded();
        session.Observe(true, false);
        Check(session.CurrentFile == null, "A different, unidentified career cannot use the old file.");
        session.Loading(temp.Path, false);
        System.IO.File.AppendAllText(temp.Path, "changed");
        session.Observe(true, false);
        Check(session.CurrentFile == null, "A save rewritten during load must never supply stale facts.");
        var expectSaved = true;
        using var writerHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            Check(prompt.Contains("海港") && prompt.Contains("2027-02-02") &&
                prompt.Contains("2027-02-03") &&
                prompt.Contains("游戏内信息和现实信息有冲突时，以游戏内信息为准。"), "Every normal writing request receives the current match history.");
            var reply = System.Text.Json.JsonSerializer.Serialize(new { text = expectSaved ? text : "无", direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content = reply } } } })) };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var writing = new TacticalCommentary();
        var generated = await writing.WriteAsync(new TextModelClient(writerHttp), model, source, "上半场", null, names,
            highlight: offered, matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>()));
        Check(generated?.Text == text, "Saved history should be playable using the original slot.");
        var recentShot = Frame(1002, 9, "EventDefaultShot");
        writing.Observe(recentShot);
        Check((await writing.WriteAsync(new TextModelClient(writerHttp), model, recentShot, "上半场", null, names,
            matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>())))?.Text == text, "A whole-match opportunity can follow a recent named shot.");
        expectSaved = false;
        var touch = Frame(1400, 10, "EventRunPastOpponent");
        writing.Observe(touch);
        Check(await writing.WriteAsync(new TextModelClient(writerHttp), model, touch, "上半场", null, names,
            matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>())) == null, "An unrelated touch cannot revive the old subject and may stay silent.");
        written.SetResult(generated);
        preparation.AdvanceWriting(match, Frame(1080), 34, 0, Send, _ => throw new InvalidOperationException());
        using var paid = preparation.Speech;
        Check(paid != null && !paid.Ready && handler.Calls == 1 && !budget.CanRequest,
            "One request can consume the full budget while its audio is still waiting.");

        var nextOrdinary = Select(Frame(1100, 3, "EventRestartThrowIn"), 37);
        Check(nextOrdinary?.Scene == CommentaryScene.ThrowInAwarded,
            "Waiting for tactical sound must not hold an otherwise playable throw-in.");
        match.MarkPlaybackStarted(nextOrdinary, 37);
        handler.Complete(response);
        await paid.Response.WaitAsync(TimeSpan.FromSeconds(3));
        Check(Select(Frame(1101), 37.5, playing: true) == null, "A ready tactic must not interrupt an ordinary line.");

        var anotherHighlight = Select(Frame(1110, 4, "EventShotHitsBar"), 38);
        Check(anotherHighlight?.Scene == CommentaryScene.Woodwork, "A newly eligible highlight keeps its priority.");
        match.MarkPlaybackStarted(anotherHighlight, 38);
        Check(Select(Frame(1120, 5, "EventRestartThrowIn"), 40, timing: false)?.Scene == CommentaryScene.ThrowInAwarded,
            "When timing prevents tactical playback, ordinary playback retains its existing rules.");
        var selected = Select(Frame(1140, 6, "EventRestartThrowIn"), 41);
        Check(ReferenceEquals(selected, paid.Cue) && Select(Frame(1140), 41, playing: true) == null &&
            paid.Dispatched?.RequestId == handler.RequestId && handler.Calls == 1,
            "Pick the ready paid tactic before ordinary playback after the original scene, even with no remaining budget.");
        match.MarkPlaybackStarted(selected, 41);
        preparation.DetachSpeech();
        Check(Select(Frame(1140), 41.3)?.Scene == CommentaryScene.ThrowInAwarded,
            "The unselected ordinary cue remains available to the same queue.");
        Check(!match.TacticalIntervalElapsed(65.99) && match.TacticalIntervalElapsed(66),
            "The actual tactical opening starts the unchanged interval.");
        Check(!preparation.ReserveSpeech(line.Speech, budget, 1), "A paid sentence must not be charged again.");

        var invalidated = new TacticalPreparation();
        var invalidatedMatch = new MatchCommentary(reportHighlightQueued: invalidated.OfferHighlight);
        invalidated.OfferWhole();
        var stale = new TaskCompletionSource<LiveLine>();
        Check(invalidated.TryStartWriting(invalidatedMatch, Frame(1400), 70, 0, (topic, _) =>
        {
            Check(topic == null, "Whole-match evidence uses the same preparation entrance.");
            writes++;
            return stale.Task;
        }), "Whole-match writing must still work.");
        stale.SetResult(line);
        invalidated.AdvanceWriting(invalidatedMatch, Frame(1410, home: 1), 71, 0,
            _ => throw new InvalidOperationException("A changed score cannot request speech for a stale draft."), _ => { });
        Check(invalidated.Speech == null && writes == 2 && handler.Calls == 1,
            "Stale replies must not charge or prevent later legitimate work.");

        var review = new TacticalPreparation();
        var reviewMatch = new MatchCommentary(reportHighlightQueued: review.OfferHighlight);
        MatchSnapshot awardedFrame = Frame(1500, 20, "EventVarResultRefIsPenalty");
        var award = review.Observe(reviewMatch, awardedFrame, 72, false, _ => true, _ => true, true, true, out _).Next;
        Check(award?.Scene == CommentaryScene.VarPenaltyConfirmed, "The confirmed penalty must supply a topic.");
        reviewMatch.MarkPlaybackStarted(award, 72);
        var pendingPenalty = new TaskCompletionSource<LiveLine>();
        Check(review.TryStartWriting(reviewMatch, awardedFrame, 72, 0, (topic, _) =>
        {
            Check(topic?.Cue == award, "The penalty's source should be preserved.");
            return pendingPenalty.Task;
        }), "Start preparing the confirmed penalty.");
        review.OfferWhole();
        var denied = new MatchSnapshot(1511, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(21, 1504, "EventVarResultFoulNotInTheBox"),
            new MatchSignal(22, 1510, "EventRestartFreekick"),
            new MatchSignal(23, 1511, "EventVarResultRefIsPenalty"),
        });
        var nextPenalty = review.Observe(reviewMatch, denied, 74, false, _ => true, _ => true, true, true, out _).Next;
        Check(nextPenalty?.SignalIndex == 23 && nextPenalty.Scene == CommentaryScene.VarPenaltyConfirmed,
            "The next confirmed penalty must stay eligible while the old decision is invalidated.");
        pendingPenalty.SetResult(line);
        review.AdvanceWriting(reviewMatch, denied, 74, 0,
            _ => throw new InvalidOperationException("A reversed penalty cannot request speech."), _ => { });
        review.Observe(reviewMatch, Frame(1512), 75, false, _ => true, _ => true, true, true, out _);
        Check(review.TryStartWriting(reviewMatch, Frame(1512), 75, 0, (topic, _) =>
        {
            Check(topic == null, "The earlier highlight must leave the waiting whole-match topic intact.");
            return Task.FromResult<LiveLine>(null);
        }), "A second topic should still advance when the first becomes obsolete.");

        var interval = new TacticalPreparation();
        var intervalMatch = new MatchCommentary();
        var ready = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 1600, 80)
        {
            LiveLine = line,
            TacticalContext = ("上半场", 0, 0, 1600, 0, 0),
        };
        intervalMatch.MarkPlaybackStarted(ready, 80);
        var intervalFrame = Frame(1640);
        interval.OfferWhole();
        Check(!interval.TryStartWriting(intervalMatch, intervalFrame, 104.99, 0,
            (_, _) => throw new InvalidOperationException("Writing must still use the existing interval.")),
            "The same existing interval governs preparation, even if the queue is empty.");
        Check(intervalMatch.Observe(intervalFrame, 104.99, false, _ => true, ready).Next == null &&
            ReferenceEquals(intervalMatch.Observe(intervalFrame, 105, false, _ => true, ready).Next, ready),
            "The production selector chooses a ready line only when the actual interval elapses.");
        intervalMatch.MarkPlaybackFailed(false);
        Check(ReferenceEquals(intervalMatch.Observe(intervalFrame, 105.01, false, _ => true, ready).Next, ready),
            "A failed start does not reset the interval.");

        var resetFlow = new TacticalPreparation();
        var resetMatch = new MatchCommentary(reportHighlightQueued: resetFlow.OfferHighlight);
        var lateDraft = new TaskCompletionSource<LiveLine>();
        CancellationToken pendingToken = default;
        resetFlow.OfferWhole();
        Check(resetFlow.TryStartWriting(resetMatch, intervalFrame, 106, 0, (_, token) =>
        {
            pendingToken = token;
            return lateDraft.Task;
        }), "A write may still be pending when the player leaves.");
        resetFlow.Reset();
        lateDraft.SetResult(line);
        resetFlow.AdvanceWriting(resetMatch, intervalFrame, 107, 0,
            _ => throw new InvalidOperationException("A prior match cannot be billed."), _ => { });
        Check(pendingToken.IsCancellationRequested && resetFlow.Speech == null,
            "Leaving the match cancels writing and ignores late results.");

        Console.WriteLine("Tactical playback: shared topic preparation, normal queue priority, real opening interval and paid speech verified.");
    }

    private sealed class TemporarySaveForCommentary : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".fm");
        internal TemporarySaveForCommentary() => System.IO.File.WriteAllText(Path, "sample");
        public void Dispose() => System.IO.File.Delete(Path);
    }

    private sealed class LocalSpeech : HttpMessageHandler
    {
        private readonly TaskCompletionSource<HttpResponseMessage> response = new();
        internal int Calls { get; private set; }
        internal Guid RequestId { get; private set; }

        internal void Complete(string json) =>
            response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            RequestId = Guid.Parse(request.Headers.GetValues("X-Request-Id").Single());
            return response.Task;
        }
    }
}
