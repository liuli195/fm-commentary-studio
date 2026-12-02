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
        void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        MatchSnapshot Frame(int clock, int index = 0, string code = null, bool fast = false) =>
            new(clock, 0, 0, MatchMode.Highlights, code == null ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(index, clock, code) }) { FastForwarding = fast };

        foreach (var scenario in new[] { "ready", "late", "new highlight", "unresolved shot", "fade", "fast", "early", "missing" })
        {
            var preparation = new TacticalPreparation();
            var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
            var shot = Frame(1000, 1, "EventShotHitsPost");
            var original = preparation.Observe(match, shot, 30, false, _ => scenario != "missing", null,
                false, true, true, out _).Next;
            if (scenario == "missing")
            {
                Check(original == null && preparation.Original == null, "A missing original must never trigger preparation.");
                continue;
            }

            Check(original?.Scene == CommentaryScene.Woodwork && ReferenceEquals(original, preparation.Original),
                "Only the original selected result can own its follow-up.");
            if (scenario == "early")
            {
                match.MarkPlaybackStarted(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 900, 10), 10);
                Check(!match.TacticalIntervalElapsed(34.99) && match.TacticalIntervalElapsed(35),
                    "The estimated end must use the same interval as actual opening.");
            }
            match.MarkPlaybackStarted(original, 30);
            preparation.BeginOriginal(original, "射门击中立柱。", 34);
            Check(preparation.CanPrepareHighlight(match, original, 30) == (scenario != "early") &&
                !preparation.CanPrepareHighlight(match, original, 33.9),
                "Preparation must wait for an available slot with enough time before the original ends.");
            var waiting = new CommentaryCue(CommentaryScene.TacticalAnalysis, "highlight-tactics", original.Clock, 31)
                { AnalysisOriginal = original };
            preparation.FinishOriginal(original, scenario != "fade");

            var next = scenario switch
            {
                "new highlight" => Frame(1200, 2, "EventShotHitsBar"),
                "unresolved shot" => new MatchSnapshot(1200, 0, 0, MatchMode.Highlights, new[]
                {
                    new MatchSignal(2, 1199, "EventDefaultShot"),
                    new MatchSignal(3, 1200, "EventPassShortLeft"),
                }),
                "fast" => Frame(1200, fast: true),
                _ => Frame(1200, 2, "EventPassShortLeft"),
            };
            var result = preparation.Observe(match, next, 34, false, cue => cue.Scene != CommentaryScene.Shot, waiting,
                scenario != "late", scenario != "fast", false, out var open);
            Check(open == (scenario == "ready"), $"Unexpected decision for the {scenario} follow-up.");
            if (scenario == "ready")
            {
                Check(result.Next == null, "An ordinary queued line must yield to a ready follow-up.");
                match.MarkPlaybackStarted(waiting, 34);
                Check(!match.TacticalIntervalElapsed(58.99) && match.TacticalIntervalElapsed(59),
                    "A highlight analysis must start the same clock used by whole-match analysis.");
            }
            if (scenario == "new highlight")
            {
                Check(result.Next?.Source == "EventShotHitsBar" && ReferenceEquals(result.Next, preparation.Original),
                    "New highlights take over without losing their own follow-up opportunity.");
            }
            if (scenario == "unresolved shot")
                Check(result.Next?.Source == "EventPassShortLeft",
                    $"Rejecting a follow-up must release ordinary playback in the same frame: {result.Next?.Scene}.");
            preparation.Observe(match, Frame(1220), 34.1, false, _ => true, waiting, true, true, false, out open);
            Check(!open, "A follow-up may only open at its original playback ending.");
        }

        var deferred = new TacticalPreparation();
        var deferredMatch = new MatchCommentary(reportHighlightQueued: deferred.OfferHighlight);
        deferredMatch.Observe(Frame(1100, 1, "EventIllegalGoalScored"), 0, false, _ => true);
        deferredMatch.Observe(Frame(1101, 2, "EventGoalDisallowed"), 1, false, _ => true);
        var verdict = deferredMatch.Observe(Frame(1101), 6.5, false, _ => true).Next;
        Check(verdict?.Scene == CommentaryScene.DisallowedGoal && verdict.SignalIndex == 2 &&
            ReferenceEquals(verdict, deferred.Original), "A delayed confirmed verdict must retain its source identity.");

        var order = new TacticalPreparation();
        var cue = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 1000, 30) { SignalIndex = 10 };
        order.OfferWhole();
        order.OfferHighlight(cue);
        Check(order.CanPrepareWhole && !order.HighlightComesFirst,
            "Early whole-match preparation must keep its place without replacing an in-flight write.");
        order.ConsumeWhole();
        Check(order.HighlightComesFirst, "The next still-relevant candidate may take over.");
        order.OfferWhole();
        Check(order.HighlightComesFirst && !order.WholeComesFirst, "Late whole-match preparation must not take over.");
        var replacement = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsBar", 1000, 30.5) { SignalIndex = 10 };
        order.OfferHighlight(replacement);
        Check(ReferenceEquals(order.Original, replacement) && order.HighlightComesFirst,
            "Replacing an unplayed original must preserve the same event's place.");
        order.BeginOriginal(replacement, "射门击中横梁。", 35);
        order.ForgetHighlight();
        order.OfferHighlight(cue);
        Check(order.Original == null && order.WholeComesFirst, "Duplicate reports must not reopen the analysis opportunity.");
        var failedOriginal = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 1350, 40) { SignalIndex = 12 };
        order.ConsumeWhole();
        order.OfferHighlight(failedOriginal);
        order.OfferWhole();
        order.FinishOriginal(failedOriginal, false);
        Check(order.CanPrepareWhole, "A failed original must immediately release the opportunity to the next eligible event.");

        var line = new SpokenLine("射门受到压迫。");
        var budget = new MatchStreamingBudget(0.15m);
        Check(order.ReserveSpeech(line, budget, 100) &&
            !order.ReserveSpeech(new SpokenLine("射门受到压迫！"), budget, 100) && budget.Used == 100,
            "An already paid line must not charge again across the two kinds.");
        Check(order.ReserveSpeech(new SpokenLine("主队找到了空间。"), budget, 900) && budget.Used == 1000 &&
            !order.ReserveSpeech(new SpokenLine("后卫位置很深。"), budget, 1), "Both kinds must share the same match cap.");
        order.Reset();
        Check(order.CanDispatch(line), "A new match entry must use a fresh charge history.");
        var flow = new TacticalPreparation();
        flow.OfferWhole();
        var fixtureMatch = new MatchCommentary(reportHighlightQueued: flow.OfferHighlight);
        var originalCue = fixtureMatch.Observe(Frame(1000, 1, "EventShotHitsPost"), 30, false, _ => true).Next;
        fixtureMatch.MarkPlaybackStarted(originalCue, 30);
        flow.BeginOriginal(originalCue, "射门击中立柱。", 34);
        var modelReply = new TaskCompletionSource<LiveLine>();
        var writes = 0;
        CancellationToken departedMatch = default;
        Check(flow.TryStartWriting(token =>
        {
            departedMatch = token;
            writes++;
            return modelReply.Task;
        }), "The earliest whole-match request must get the preparation slot.");
        flow.ConsumeWhole();
        Check(!flow.TryStartWriting(_ => { writes++; return modelReply.Task; }, originalCue) &&
            !flow.TryStartSpeech(() => throw new InvalidOperationException("Speech started while writing.")) &&
            !flow.CanPrepareWhole && !flow.CanPrepareHighlight(fixtureMatch, originalCue, 31) && writes == 1,
            "A slow writer must prevent a second write or synthesis, regardless of the new event type.");
        modelReply.SetResult(null);
        Check(flow.DiscardUnusableWholeWriting() == modelReply.Task && departedMatch.IsCancellationRequested && flow.Writing == null,
            "A completed empty analysis must release the position while the original is playing.");
        var fakeLine = new LiveLine("tactics/sample", "防线退得太深。", "", default, new SpokenLine("防线退得太深。"));
        Check(flow.CanPrepareHighlight(fixtureMatch, originalCue, 31) &&
            flow.TryStartWriting(_ => { writes++; return Task.FromResult(fakeLine); }, originalCue),
            "A legitimate later highlight can take the released position before its deadline.");
        var written = await flow.Writing;
        flow.CancelWriting(keepHighlight: true);

        using var handler = new LocalSpeech(response);
        using var http = new HttpClient(handler);
        var speech = new DoubaoSpeechClient(http);
        var fixtureBudget = new MatchStreamingBudget(0.15m);
        var analysisCue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "highlight-tactics", originalCue.Clock, 31)
            { AnalysisOriginal = originalCue, LiveLine = written };
        Check(!flow.CanSendHighlight(fixtureMatch, originalCue, 31, false) &&
            flow.CanSendHighlight(fixtureMatch, originalCue, 31, true), "A fading original must not permit paid synthesis.");
        Check(flow.TryStartSpeech(() => new LiveSpeechAudio(speech, voice, analysisCue, written,
            allowDispatch: characters => flow.ReserveSpeech(written.Speech, fixtureBudget, characters))),
            "The prepared candidate must use the existing speech path.");
        Check(!flow.TryStartWriting(_ => { writes++; return Task.FromResult(fakeLine); }) && writes == 2,
            "The reserved synthesis must keep competing writers out until playback is decided.");
        using var prepared = flow.Speech;
        await prepared.Response;
        flow.FinishOriginal(originalCue, true);
        flow.Observe(fixtureMatch, Frame(1100), 34, false, _ => true, analysisCue, prepared.Ready, true, false,
            out var speak);
        Check(speak && handler.Calls == 1 && prepared.Dispatched?.RequestId == handler.RequestId &&
            fixtureBudget.Used == prepared.Dispatched?.Characters,
            "Playback readiness and the actual charge must refer to one simulated request.");
        flow.DetachSpeech();
        Console.WriteLine("Tactical follow-up: original identity, event order, opening deadline, frequency, replay protection and dispatch deduplication verified.");
    }

    private sealed class LocalSpeech(string response) : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        internal Guid RequestId { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            RequestId = Guid.Parse(request.Headers.GetValues("X-Request-Id").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) });
        }
    }
}
