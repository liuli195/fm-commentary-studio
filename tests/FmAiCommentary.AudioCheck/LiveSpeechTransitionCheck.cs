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
        var tactics = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 3246, 1);
        var shot = new CommentaryCue(CommentaryScene.Shot, "EventDefaultShot", 3252, 2);
        var recordings = new RecordingCatalog(new Random(1));
        var originalAudio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[4800]), 24000)));
        var repetition = new PlaybackRepetition();
        recordings.MatchSentenceCount = repetition.SentenceCount;
        recordings.MatchSentenceLimit = 2;
        recordings.Add(shot.Scene, new Recording("shot.wav", originalAudio, text: "他起脚了！"));
        for (var play = 0; play < 2; play++)
        {
            var selected = recordings.Reserve(shot, false);
            recordings.MarkPlayed(selected);
            repetition.Played(selected, shot.Scene);
        }
        if (!recordings.HasRecording(shot) || new RecentCommentary().Reserve(recordings, shot, false, 2, out _) != null)
            throw new InvalidDataException("The shot must have a recording on disk but no sentence left to play.");
        if (LiveSpeechTransition.ShouldEndForDecision(tactics, new CommentaryDecision(shot), false))
            throw new InvalidDataException("Selecting a shot with exhausted recordings cannot interrupt tactical audio.");
        if (!LiveSpeechTransition.ShouldEndForDecision(tactics, new CommentaryDecision(shot, stopCurrent: true), false) ||
            !LiveSpeechTransition.ShouldEndForDecision(tactics, new CommentaryDecision(null, fadeCurrent: true), false))
            throw new InvalidDataException("An explicit match stop or fade still ends tactical audio immediately.");

        var timeline = new PlaybackTimeline();
        var at = new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero);
        var timelineCue = new CommentaryCue(CommentaryScene.ShortPass, "pass", 400, 1);
        timeline.Begin(timelineCue, 1, at, "日常");
        var ended = timeline.End(3.25, at.AddSeconds(2.25), "播完");
        var nextStart = timeline.Begin(timelineCue, 10, at.AddSeconds(9), "日常");
        var stopped = timeline.End(10.25, at.AddSeconds(9.25), "中断");
        if (!ended.Contains("已播 2.250 秒，结果 播完") || !stopped.Contains("已播 0.250 秒，结果 中断") ||
            !nextStart.Contains("距上句开口 9.000 秒") ||
            !nextStart.Contains("距上句结束 6.750 秒") || !nextStart.Contains("2026-11-28T00:00:09"))
            throw new InvalidDataException("Playback timing must expose actual starts, endings and elapsed gaps.");
        var voice = new ModelChoice("sample", "示例", new JsonObject
        {
            ["provider"] = "doubao-voice",
            ["model"] = "doubao-seed-tts-3.0",
            ["voice"] = "sample-voice",
            ["apiKey"] = "sample-key"
        });
        var cue = new CommentaryCue(CommentaryScene.Interception, "EventGoodIntercept", 400, 1)
        {
            LiveLine = new LiveLineFacts(LiveScene.Interception, "甲")
        };
        var line = LiveCommentaryLines.Choose(cue.LiveLine, null);
        var pcm = Enumerable.Repeat((byte)8, 2 * DoubaoSpeechClient.SampleRate * 312 / 1000).ToArray();
        using var response = new HeldSpeechResponse(pcm, new byte[] { 0, 16 });
        using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(response) })));
        using var next = new LiveSpeechAudio(new DoubaoSpeechClient(http), voice, cue, line);
        await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (var tries = 0; tries < 300 && next.PlaybackCounts(0).ReceivedSamples == 0; tries++)
            await Task.Delay(10);
        if (LiveSpeechTransition.Inspect(next, 1.4, _ => true) != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("A replacement must leave the current line playing while only its first block has arrived.");
        response.Finish();
        await next.Response.WaitAsync(TimeSpan.FromSeconds(3));
        if (LiveSpeechTransition.Inspect(next, 1.6, _ => true) != LiveSpeechReadiness.Ready ||
            LiveSpeechTransition.Inspect(next, 1.6, _ => false) != LiveSpeechReadiness.Repeated ||
            LiveSpeechTransition.Inspect(next, 6, _ => true) != LiveSpeechReadiness.Expired)
            throw new InvalidDataException("Only a ready, timely, nonrepeating replacement may switch the current audio.");
        using var failedHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        using var failed = new LiveSpeechAudio(new DoubaoSpeechClient(failedHttp), voice, cue, line);
        try { await failed.Response; }
        catch (VoiceServiceException) { }
        if (LiveSpeechTransition.Inspect(failed, 1.6, _ => true) != LiveSpeechReadiness.Unavailable)
            throw new InvalidDataException("A failed replacement must leave the current audio untouched.");
        var currentCue = new CommentaryCue(CommentaryScene.Interception, "EventGoodIntercept", 399, 0)
        {
            LiveLine = cue.LiveLine
        };
        using var currentResponse = new HeldSpeechResponse(pcm, new byte[] { 0, 16 });
        using var currentHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(currentResponse) })));
        using var current = new LiveSpeechAudio(new DoubaoSpeechClient(currentHttp), voice, currentCue, line);
        await currentResponse.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (var tries = 0; tries < 300 && current.PlaybackCounts(0).ReceivedSamples == 0; tries++)
            await Task.Delay(10);
        current.Read(new float[DoubaoSpeechClient.SampleRate * 800 / 1000]);
        if (LiveSpeechTransition.Inspect(next, 1.6, _ => true, current, 9600) != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("A ready same-tier successor must not cut a short 312ms head followed by network silence.");
        if (LiveSpeechTransition.Inspect(failed, 1.6, _ => true, current, 9600) != LiveSpeechReadiness.Unavailable ||
            LiveSpeechTransition.Inspect(next, 6, _ => true, current, 9600) != LiveSpeechReadiness.Expired ||
            LiveSpeechTransition.Inspect(next, 1.6, _ => false, current, 9600) != LiveSpeechReadiness.Repeated)
            throw new InvalidDataException("Failed, expired and repeated candidates must be rejected even while the current sentence continues.");

        var goalCue = new CommentaryCue(CommentaryScene.Goal, "EventGoal", 400, 1)
        {
            LiveLine = new LiveLineFacts(LiveScene.Goal, "甲")
        };
        using var goalResponse = new HeldSpeechResponse(pcm);
        goalResponse.Finish();
        using var goalHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(goalResponse) })));
        using var goal = new LiveSpeechAudio(new DoubaoSpeechClient(goalHttp), voice, goalCue,
            LiveCommentaryLines.Choose(goalCue.LiveLine, null));
        await goal.Response.WaitAsync(TimeSpan.FromSeconds(3));
        if (LiveSpeechTransition.Inspect(goal, 1.6, _ => true, current, 9600) != LiveSpeechReadiness.Ready)
            throw new InvalidDataException("A confirmed goal must still interrupt immediately without waiting for the current sentence to finish.");

        currentResponse.Finish();
        await current.Response.WaitAsync(TimeSpan.FromSeconds(3));
        var tailStart = DoubaoSpeechClient.SampleRate * 800 / 1000;
        current.Read(new float[1024]);
        if (LiveSpeechTransition.Inspect(next, 4.99999, _ => true, current, tailStart) != LiveSpeechReadiness.Expired)
            throw new InvalidDataException("A successor that cannot start before its deadline should be abandoned immediately.");
        if (LiveSpeechTransition.Inspect(next, 1.6, _ => true, current, tailStart) != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("Receiving and buffering the last word is insufficient until the player has actually played it.");
        if (LiveSpeechTransition.Inspect(next, 1.6, _ => true, current, tailStart + 1) != LiveSpeechReadiness.Ready)
            throw new InvalidDataException("An eligible successor must start at the real playback end without any additional timed delay.");
        if (current.EndReason(tailStart, "更新的精彩事件接管") != "更新的精彩事件接管" ||
            current.EndReason(tailStart + 1, "更新的精彩事件接管") != "播完")
            throw new InvalidDataException("The log must distinguish interruption from handing off after the last sample.");
        Console.WriteLine("Live handoff: 312ms head and network silence cannot cut speech; actual playback end releases the successor; goals interrupt; failed, expired and repeated candidates are rejected.");
    }
}
