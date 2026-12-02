using System;

namespace FmAiCommentary;

internal static class TacticalFollowUpCheck
{
    internal static void Run()
    {
        void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        MatchSnapshot Frame(int clock, int index = 0, string code = null, bool fast = false) =>
            new(clock, 0, 0, MatchMode.Highlights, code == null ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(index, clock, code) }) { FastForwarding = fast };

        foreach (var scenario in new[] { "ready", "late", "new highlight", "fade", "fast", "early", "missing" })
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
            preparation.BeginOriginal(original, "射门击中立柱。", 34, match.TacticalHighlightRevision);
            Check(preparation.CanPrepareHighlight(match, original, 30, false) == (scenario != "early") &&
                !preparation.CanPrepareHighlight(match, original, 30, true) &&
                !preparation.CanPrepareHighlight(match, original, 33.9, false),
                "Preparation must wait for an available slot with enough time before the original ends.");
            var waiting = new CommentaryCue(CommentaryScene.TacticalAnalysis, "highlight-tactics", original.Clock, 31)
                { AnalysisOriginal = original };
            preparation.FinishOriginal(original, scenario != "fade");

            var next = scenario switch
            {
                "new highlight" => Frame(1200, 2, "EventShotHitsBar"),
                "fast" => Frame(1200, fast: true),
                _ => Frame(1200, 2, "EventPassShortLeft"),
            };
            var result = preparation.Observe(match, next, 34, false, _ => true, waiting,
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
            preparation.Observe(match, Frame(1220), 34.1, false, _ => true, waiting, true, true, false, out open);
            Check(!open, "A follow-up may only open at its original playback ending.");
        }

        var order = new TacticalPreparation();
        var cue = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 1000, 30) { SignalIndex = 10 };
        order.OfferWhole();
        order.OfferHighlight(cue);
        Check(order.WholeComesFirst && !order.HighlightComesFirst, "Early whole-match preparation must keep its place.");
        order.ConsumeWhole();
        Check(order.HighlightComesFirst, "The next still-relevant candidate may take over.");
        order.OfferWhole();
        Check(order.HighlightComesFirst && !order.WholeComesFirst, "Late whole-match preparation must not take over.");
        order.ForgetHighlight();
        order.OfferHighlight(cue);
        Check(order.Original == null && order.WholeComesFirst, "Duplicate reports must not reopen the analysis opportunity.");

        var line = new SpokenLine("射门受到压迫。");
        var budget = new MatchStreamingBudget(0.15m);
        Check(order.ReserveSpeech(line, budget, 100) &&
            !order.ReserveSpeech(new SpokenLine("射门受到压迫！"), budget, 100) && budget.Used == 100,
            "An already paid line must not charge again across the two kinds.");
        Check(order.ReserveSpeech(new SpokenLine("主队找到了空间。"), budget, 900) && budget.Used == 1000 &&
            !order.ReserveSpeech(new SpokenLine("后卫位置很深。"), budget, 1), "Both kinds must share the same match cap.");
        order.Reset();
        Check(order.CanDispatch(line), "A new match entry must use a fresh charge history.");
        Console.WriteLine("Tactical follow-up: original identity, event order, opening deadline, frequency, replay protection and dispatch deduplication verified.");
    }
}
