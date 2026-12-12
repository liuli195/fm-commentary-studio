using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class LiveSpeechTransitionCheck
{
    internal static async Task Run()
    {
        var shot = new CommentaryCue(CommentaryScene.Woodwork, "EventShotHitsPost", 3252, 2);
        var recordings = new RecordingCatalog(new Random(1));
        var originalAudio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[4800]), 24000)));
        var repetition = new PlaybackRepetition();
        recordings.MatchSentenceCount = repetition.SentenceCount;
        recordings.MatchSentenceLimit = 2;
        recordings.Add(shot.Scene, new Recording("post.wav", originalAudio, text: "皮球打在立柱上！"));
        for (var play = 0; play < 2; play++)
        {
            var selected = recordings.Reserve(shot);
            recordings.MarkPlayed(selected);
            repetition.Played(selected, shot.Scene);
        }
        if (!recordings.HasRecording(shot) || new RecentCommentary().Reserve(recordings, shot, 2, out _) != null)
            throw new InvalidDataException("The shot result must have a recording on disk but no sentence left to play.");

        var timeline = new PlaybackTimeline();
        var at = new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
        var timelineCue = new CommentaryCue(CommentaryScene.ShortPass, "pass", 400, 1) { SignalIndex = 73 };
        var opened = timeline.Begin(timelineCue, 1, at, "日常");
        var ended = timeline.End(3.25, at.AddSeconds(2.25), "播完");
        var nextStart = timeline.Begin(timelineCue, 10, at.AddSeconds(9), "日常");
        var stopped = timeline.End(10.25, at.AddSeconds(9.25), "中断");
        if (!ended.Contains("已播 2.250 秒，结果 播完") || !stopped.Contains("已播 0.250 秒，结果 中断") ||
            !nextStart.Contains("距上句开口 9.000 秒") ||
            !nextStart.Contains("距上句结束 6.750 秒") || !nextStart.Contains("2026-11-28T00:00:09"))
            throw new InvalidDataException("Playback timing must expose actual starts, endings and elapsed gaps.");
        if (!opened.Contains("事件 73") || !ended.Contains("事件 73") ||
            !opened.Contains("候选 ") || !ended.Contains("候选 "))
            throw new InvalidDataException("The same original event and candidate must be visible from opening to ending.");
        var sameClockCue = new CommentaryCue(CommentaryScene.ShortPass, "pass", 400, 1) { SignalIndex = 74 };
        var nextEvent = timeline.Note(sameClockCue, 1, at, "入队", "");
        if (!nextEvent.Contains("事件 74") || nextEvent.Contains($"候选 {timelineCue.DiagnosticId}，") ||
            PlaybackTimeline.SentenceFingerprint("传向身后！", default) !=
            PlaybackTimeline.SentenceFingerprint(null, new SpokenLine(SpokenLine.TextKey("传向身后。"))))
            throw new InvalidDataException("Same-clock events stay distinct and matching fixed and live words share a fingerprint.");
        var voice = new ModelChoice("sample", "示例", new JsonObject
        {
            ["provider"] = "doubao-voice",
            ["model"] = "doubao-seed-tts-3.0",
            ["voice"] = "sample-voice",
            ["apiKey"] = "sample-key"
        });
        var cue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 400, 1);
        const string text = "右路还有推进的空间。";
        var line = new LiveLine("tactics/sample", text, "", default, new SpokenLine("text:" + text))
        {
            CanDeferAcrossHighlight = true
        };
        var match = new MatchCommentary();
        var beforeFreeKick = new MatchSnapshot(4417, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        match.Observe(beforeFreeKick, 1, false, _ => true);
        match.QueueTactical(line, beforeFreeKick, "上半场", 1);
        var freeKick = new MatchSnapshot(4421, 1, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(400, 4419, "EventShotFreeKick"),
            new MatchSignal(401, 4420, "EventHeadClear"),
            new MatchSignal(402, 4421, "EventPlayerLooksToLatchOntoLongBall"),
        });
        if (match.Observe(freeKick, 1.5, false, _ => true).Next?.Scene == CommentaryScene.TacticalAnalysis)
            throw new InvalidDataException("An already observed shot must delay the first tactical speech request.");
        var noShots = line with { Text = "双方还没射门。", CanDeferAcrossHighlight = false };
        var levelBeforeShot = new MatchSnapshot(4417, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var stillLevel = new MatchSnapshot(4421, 0, 0, MatchMode.Highlights, freeKick.Signals);
        var volatileMatch = new MatchCommentary();
        volatileMatch.Observe(levelBeforeShot, 1, false, _ => true);
        volatileMatch.QueueTactical(noShots, levelBeforeShot, "上半场", 1, (4417, volatileMatch.TacticalHighlightRevision, 4));
        var volatileCue = volatileMatch.Observe(levelBeforeShot, 1, false, _ => true).Next;
        var durableStatsMatch = new MatchCommentary();
        durableStatsMatch.Observe(levelBeforeShot, 1, false, _ => true);
        durableStatsMatch.QueueTactical(line, levelBeforeShot, "上半场", 1, (4417, durableStatsMatch.TacticalHighlightRevision, 4));
        var durableStatsCue = durableStatsMatch.Observe(levelBeforeShot, 1, false, _ => true).Next;
        if (!volatileMatch.TacticalContentApplies(volatileCue, levelBeforeShot, 4) ||
            volatileMatch.TacticalContentApplies(volatileCue, levelBeforeShot, 5) ||
            !durableStatsMatch.TacticalContentApplies(durableStatsCue, levelBeforeShot, 5))
            throw new InvalidDataException("A board update invalidates live-only lines without discarding durable ones.");
        volatileMatch.Observe(stillLevel, 1.5, false, _ => true, volatileCue);
        if (volatileCue?.LiveLine != noShots || !volatileMatch.TacticalContentApplies(volatileCue, stillLevel) ||
            !volatileMatch.TacticalLineObsolete(volatileCue, 1.5) ||
            volatileMatch.TacticalLineObsolete(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 4417, 1)
            { LiveLine = line }, 1.5))
            throw new InvalidDataException("A known shot makes 'no shots yet' stale but can defer a durable observation.");
        var paidMatch = new MatchCommentary();
        paidMatch.Observe(beforeFreeKick, 1, false, _ => true);
        paidMatch.QueueTactical(line, beforeFreeKick, "上半场", 1);
        var paidCue = paidMatch.Observe(beforeFreeKick, 1, false, _ => true).Next;
        if (paidCue?.LiveLine != line)
            throw new InvalidDataException("A first tactical line can reserve a quiet opening.");
        paidMatch.Observe(freeKick, 1.5, false, _ => true, paidCue, allowTactics: false);
        if (paidMatch.CanStartPreparedTactical(paidCue, 1.5) || !paidMatch.TacticalContentApplies(paidCue, freeKick))
            throw new InvalidDataException("The shot blocks new speech without making the already prepared analysis stale.");
        var saveFrame = new MatchSnapshot(4432, 1, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(404, 4429, "EventShotHalfVolleyLeftFoot"),
            new MatchSignal(405, 4432, "EventGoalkeeperTippedWide"),
        });
        var save = paidMatch.Observe(saveFrame, 3, false, _ => true, paidCue, allowTactics: false).Next;
        if (save?.Scene != CommentaryScene.TippedSave)
            throw new InvalidDataException("The save must win the prepared tactical line's opening.");
        paidMatch.MarkPlaybackStarted(save, 3);
        var nextGap = new MatchSnapshot(4470, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var firstSave = match.Observe(saveFrame, 3, false, _ => true).Next;
        if (firstSave?.Scene != CommentaryScene.TippedSave)
            throw new InvalidDataException("The first tactical request must continue to wait for the save.");
        match.MarkPlaybackStarted(firstSave, 3);
        if (match.Observe(nextGap, 8, false, _ => true).Next?.LiveLine != line)
            throw new InvalidDataException("A written line can request speech for the first time after the save, past its old four-second queue limit.");
        paidMatch.Observe(nextGap, 8, false, _ => true, paidCue, allowTactics: false);
        if (!paidMatch.CanStartPreparedTactical(paidCue, 8))
            throw new InvalidDataException("An already reserved line must be allowed after the save even if the budget is spent.");
        paidMatch.MarkPlaybackStarted(paidCue, 8);
        var newShot = new MatchSnapshot(4480, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(406, 4479, "EventDefaultShot"), new MatchSignal(407, 4480, "EventShotHitsPost") });
        if (paidMatch.Observe(newShot, 8.7, true, _ => true, allowTactics: false).Next?.Scene != CommentaryScene.Woodwork ||
            paidMatch.Observe(nextGap, 10, false, _ => true, allowTactics: false).Next?.Scene == CommentaryScene.TacticalAnalysis)
            throw new InvalidDataException("A played tactical line yields to a new shot and must never return to the queue.");
        var equaliser = new MatchSnapshot(4471, 1, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var nextHalf = new MatchSnapshot(12000, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
        var replay = new MatchSnapshot(3000, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
        if (paidMatch.TacticalContentApplies(paidCue, equaliser) || paidMatch.TacticalContentApplies(paidCue, nextHalf) ||
            !paidMatch.TacticalContentApplies(paidCue, beforeFreeKick) ||
            !paidMatch.TacticalContentApplies(paidCue, replay))
            throw new InvalidDataException("Only live score and phase changes invalidate the prepared line.");
        var sameClock = new MatchCommentary();
        var twoShots = new MatchSnapshot(4480, 1, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(407, 4480, "EventShotHitsPost"),
            new MatchSignal(408, 4480, "EventDefaultShot"),
        });
        sameClock.Observe(twoShots, 1, false, _ => true);
        sameClock.Observe(new MatchSnapshot(4482, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 3, false, _ => true);
        if (sameClock.CanStartPreparedTactical(paidCue, 3))
            throw new InvalidDataException("A same-clock result for the previous shot must not clear the next shot.");
        var delayedWriter = new MatchCommentary();
        delayedWriter.Observe(beforeFreeKick, 1, false, _ => true);
        var writingRevision = delayedWriter.TacticalHighlightRevision;
        var shotWhileWriting = new MatchSnapshot(4417, 1, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(409, 4417, "EventDefaultShot"),
            new MatchSignal(410, 4417, "EventGoalkeeperHeld"),
        });
        var playedWhileWriting = delayedWriter.Observe(shotWhileWriting, 2, false, _ => true).Next;
        delayedWriter.MarkPlaybackStarted(playedWhileWriting, 2);
        delayedWriter.Observe(beforeFreeKick, 6, false, _ => true);
        delayedWriter.QueueTactical(noShots, beforeFreeKick, "上半场", 6, (4417, writingRevision, null));
        if (delayedWriter.Observe(beforeFreeKick, 6, false, _ => true).Next != null)
            throw new InvalidDataException("A same-clock highlight that finished during writing invalidates a live-only reply before speech is requested.");
        delayedWriter.QueueTactical(line, beforeFreeKick, "上半场", 6, (4417, writingRevision, null));
        if (delayedWriter.Observe(beforeFreeKick, 6, false, _ => true).Next?.LiveLine != line)
            throw new InvalidDataException("A durable reply prepared before the same highlight is still eligible.");
        var pcm = Enumerable.Repeat((byte)8, 2 * DoubaoSpeechClient.SampleRate * 312 / 1000).ToArray();
        using var response = new HeldSpeechResponse(pcm, new byte[] { 0, 16 });
        var requests = 0;
        var reservations = 0;
        using var http = new HttpClient(new TestHttpHandler(_ =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(response) });
        }));
        var exhausted = new MatchStreamingBudget(
            DoubaoSpeechClient.EstimateBillableCharacters(noShots.Text) * MatchStreamingBudget.YuanPerCharacter);
        var lateAnalysis = new TacticalPreparation();
        var lateMatch = new MatchCommentary();
        lateMatch.Observe(beforeFreeKick, 7, false, _ => true);
        lateAnalysis.OfferWhole();
        if (!lateAnalysis.TryStartWriting(lateMatch, beforeFreeKick, 7, 0, (_, _) => Task.FromResult(noShots)))
            throw new InvalidDataException("The sample must start an overall analysis.");
        lateAnalysis.AdvanceWriting(lateMatch, beforeFreeKick, 7, 0,
            candidate => new LiveSpeechAudio(new DoubaoSpeechClient(http), voice, candidate, noShots,
                allowDispatch: characters => ++reservations == 1 && exhausted.TryReserve(characters)),
            error => throw new InvalidDataException("Unexpected tactical writing error.", error));
        using var next = lateAnalysis.Speech ?? throw new InvalidDataException("The sample must request tactical speech.");
        CommentaryDecision SelectLateAnalysis(double now, out LiveSpeechReadiness? readiness) =>
            lateAnalysis.Observe(lateMatch, beforeFreeKick, now, false, _ => true, _ => true, true, true, out readiness);
        await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (var tries = 0; tries < 300 && next.PlaybackCounts(0).ReceivedSamples == 0; tries++)
            await Task.Delay(10);
        if (SelectLateAnalysis(7.4, out var earlyReadiness).Next != null || earlyReadiness != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("Tactical audio must buffer more than the first short block.");
        if (SelectLateAnalysis(12, out var lateReadiness).Next != null || lateReadiness != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("Overall analysis must keep buffering after four seconds even when playback is idle.");
        response.Finish();
        await next.Response.WaitAsync(TimeSpan.FromSeconds(3));
        if (SelectLateAnalysis(12.1, out var ready).Next != next.Cue || ready != LiveSpeechReadiness.Ready ||
            LiveSpeechTransition.Inspect(next, _ => false) != LiveSpeechReadiness.Repeated)
            throw new InvalidDataException("Ready, nonrepeating overall analysis must not have a four-second audio deadline.");
        var canStartDuringSlowerFastForward = MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Idle, 20, null);
        var canStartDuringFasterFastForward = MatchCommentary.CanUseTacticalPlaybackSpeed(MatchMode.Idle, 40, null);
        if (LiveSpeechTransition.Inspect(next, _ => true, canStart: canStartDuringFasterFastForward) != LiveSpeechReadiness.Deferred ||
            LiveSpeechTransition.Inspect(next, _ => true, canStart: canStartDuringSlowerFastForward) != LiveSpeechReadiness.Deferred ||
            LiveSpeechTransition.Inspect(next, _ => true) != LiveSpeechReadiness.Ready ||
            requests != 1 || reservations != 1)
            throw new InvalidDataException("Prepared tactical audio must wait through both fast-forward speeds and reuse the same response.");
        if (exhausted.CanRequest || exhausted.Used != exhausted.Limit ||
            !LiveSpeechTransition.NeedsStatisticsRefresh(exhausted, next) ||
            LiveSpeechTransition.NeedsStatisticsRefresh(exhausted, null))
            throw new InvalidDataException("An exhausted budget must still refresh the board for a paid live-only line awaiting playback.");
        next.Started = true;
        if (LiveSpeechTransition.NeedsStatisticsRefresh(exhausted, next))
            throw new InvalidDataException("Once the paid line starts with no budget remaining, the board no longer needs refreshing.");
        using var failedHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        using var failed = new LiveSpeechAudio(new DoubaoSpeechClient(failedHttp), voice, cue, line);
        try { await failed.Response; }
        catch (VoiceServiceException) { }
        if (LiveSpeechTransition.Inspect(failed, _ => true) != LiveSpeechReadiness.Unavailable)
            throw new InvalidDataException("A failed speech request cannot start playback.");
        Console.WriteLine("Tactical playback: verified late overall analysis, startup buffering, and skipping failed or repeated audio.");
    }
}
