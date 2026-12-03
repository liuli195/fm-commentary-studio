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
                new[] { new MatchSignal(index, clock, code, team: "Home") }) { FastForwarding = fast };

        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        match.SetPlaybackIntervals(0, 0, 25);
        using var handler = new LocalSpeech();
        using var http = new HttpClient(handler);
        var speech = new DoubaoSpeechClient(http);
        const string text = "刚才那脚打中立柱，起脚前已经甩开了盯防。";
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
        Check(preparation.TryStartWriting(match, source, 30, 0, (topic, _) =>
        {
            Check(topic?.Cue.Source == "EventShotHitsPost" && topic.Value.Cue.SignalIndex == 1,
                "A confirmed highlight can offer facts without a fixed recording.");
            writes++;
            return written.Task;
        }), "A confirmed highlight should enter the unified preparation path.");

        var throwIn = Select(Frame(1080, 2, "EventRestartThrowIn"), 34);
        Check(throwIn?.Scene == CommentaryScene.ThrowInAwarded, "Writing must not block ordinary playback.");
        match.MarkPlaybackStarted(throwIn, 34);
        written.SetResult(line);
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
