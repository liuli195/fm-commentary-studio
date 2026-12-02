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
        var cue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 400, 1);
        const string text = "右路还有推进的空间。";
        var line = new LiveLine("tactics/sample", text, "", default, new SpokenLine("text:" + text));
        var pcm = Enumerable.Repeat((byte)8, 2 * DoubaoSpeechClient.SampleRate * 312 / 1000).ToArray();
        using var response = new HeldSpeechResponse(pcm, new byte[] { 0, 16 });
        using var http = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(response) })));
        using var next = new LiveSpeechAudio(new DoubaoSpeechClient(http), voice, cue, line);
        await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (var tries = 0; tries < 300 && next.PlaybackCounts(0).ReceivedSamples == 0; tries++)
            await Task.Delay(10);
        if (LiveSpeechTransition.Inspect(next, 1.4, _ => true) != LiveSpeechReadiness.Waiting)
            throw new InvalidDataException("Tactical audio must buffer more than the first short block.");
        response.Finish();
        await next.Response.WaitAsync(TimeSpan.FromSeconds(3));
        if (LiveSpeechTransition.Inspect(next, 1.6, _ => true) != LiveSpeechReadiness.Ready ||
            LiveSpeechTransition.Inspect(next, 1.6, _ => false) != LiveSpeechReadiness.Repeated ||
            LiveSpeechTransition.Inspect(next, 6, _ => true) != LiveSpeechReadiness.Expired)
            throw new InvalidDataException("Only ready, timely, nonrepeating tactical audio may start.");
        using var failedHttp = new HttpClient(new TestHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
        using var failed = new LiveSpeechAudio(new DoubaoSpeechClient(failedHttp), voice, cue, line);
        try { await failed.Response; }
        catch (VoiceServiceException) { }
        if (LiveSpeechTransition.Inspect(failed, 1.6, _ => true) != LiveSpeechReadiness.Unavailable)
            throw new InvalidDataException("A failed speech request cannot start playback.");
        Console.WriteLine("Tactical playback: verified startup buffering and skipping failed, expired and repeated audio.");
    }
}
