using System;
using System.IO;
using System.Linq;
using FmAiCommentary;

internal static class FixedPlaybackCheck
{
    private static WavePcm Tone(int before, int after, short sound, int rate = 1000)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(new byte[before * 2]);
        writer.Write(sound);
        writer.Write(new byte[after * 2]);
        return WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(stream, rate)));
    }

    internal static void Run()
    {
        var actor = new CalloutActor(1, "Home", CalloutRole.Scorer, 2, "EventGoalScored");
        var decision = new CalloutDecision(Guid.NewGuid(), actor, new Recording("name", Tone(3, 100, 2000), text: "小林！"), null);
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(CommentaryScene.Goal, new Recording("goal", Tone(80, 5, -3000), text: "进了！", originalText: "{球员}进了！"));
        var body = catalog.Reserve(new CommentaryCue(CommentaryScene.Goal, actor.Code, 10, 1) { Actor = actor });
        var joined = new FixedPlayback(body, decision);
        if (joined.Text != "小林！进了！" || joined.NameSample != 3 || joined.BodySample != 74 || joined.Seconds != 0.080 ||
            !joined.Audio.Samples.SequenceEqual(decision.Name.Audio.Samples.Take(44).Concat(body.Clip.Audio.Samples.Skip(50))) ||
            joined.Body != body || body.Clip.Audio.Samples.Length != 86)
            throw new InvalidDataException("A joined recording must keep only 40 ms and 30 ms of existing silence.");
        var shortName = decision with { Name = new Recording("short", Tone(0, 6, 2000), text: "小林！") };
        var shortBody = new RecordingSelection(new Recording("quick", Tone(5, 0, 500), text: "进了！"), "goal");
        var quick = new FixedPlayback(shortBody, shortName);
        if (!quick.Audio.Samples.SequenceEqual(shortName.Name.Audio.Samples.Concat(shortBody.Clip.Audio.Samples)))
            throw new InvalidDataException("Short gaps must not be padded or altered.");
        foreach (var name in new Recording[] { null, new("silent", Tone(1, 3, 0), text: "小林！"),
                     new("wrong-rate", Tone(1, 2, 250, 24000), text: "小林！") })
        {
            var plain = new FixedPlayback(body, decision with { Name = name });
            if (plain.Audio != body.Clip.Audio || plain.NameSample != null || plain.BodySample != 80 || plain.Text != "进了！")
                throw new InvalidDataException("Missing or incompatible names must leave the entire original recording untouched.");
        }
        var silent = new RecordingSelection(new Recording("silent", Tone(3, 2, 0), text: "进了！"), "goal");
        if (new FixedPlayback(silent, decision).Audio != silent.Clip.Audio)
            throw new InvalidDataException("Never play a name on its own over a silent body.");
        CheckProgress(joined);
        CheckSkippedEnd(body, decision);
        CheckHighlight(joined, true);
        CheckHighlight(joined, false);
        CheckHighlight(new FixedPlayback(body, default), false);
        var recent = new RecentCommentary();
        recent.MarkStarted(body, joined.Text);
        if (!recent.WouldRepeat(new SpokenLine(SpokenLine.TextKey("小林！进了！")), 1) ||
            recent.WouldRepeat(new SpokenLine(SpokenLine.TextKey("小林！这球射得好！")), 1) ||
            recent.Reserve(catalog, new CommentaryCue(CommentaryScene.Goal, actor.Code, 10, 1), 1, out _) != null)
            throw new InvalidDataException("Recent speech must use the full heard line while recording selection still tracks the body.");
    }

    private static void CheckSkippedEnd(RecordingSelection body, CalloutDecision decision)
    {
        var policy = new CalloutPolicy();
        var player = new MatchPlayer(1, "Home", "小林");
        var cue = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 10, 1) { Actor = decision.Actor };
        CalloutDecision Choose(double now) => policy.Choose(decision.Match, cue, body, new[] { player }, _ => decision.Name,
            PromptSettings.Defaults.球员点名 with { 关键事件例外 = false }, now);
        var playback = new FixedPlayback(body, Choose(1));
        if (playback.CompletedSamples(true, 0, 10) != null)
            throw new InvalidDataException("An unstarted player cannot finish.");
        playback.Started(10);
        playback.Observe(20, 1.02, policy);
        if (!playback.NameHeard || playback.BodyHeard || playback.CompletedSamples(false, 0, 11) != null ||
            playback.CompletedSamples(true, 0, 10.03) != null || playback.CompletedSamples(true, 20, 11) != null)
            throw new InvalidDataException("Interruption, early stop and paused position cannot establish completion.");
        if (playback.CompletedSamples(true, 0, 11) is not { } end ||
            !playback.Observe(end.Samples, 2 - end.SecondsSinceEnd, policy) || !playback.BodyHeard ||
            playback.Observe(end.Samples, 2, policy) ||
            Choose(5.01).Name == null)
            throw new InvalidDataException("A confirmed natural end after a stalled frame must count the skipped body once.");
        var skipped = new FixedPlayback(body, Choose(7));
        skipped.Started(16);
        if (skipped.CompletedSamples(true, 0, 17) is not { } finished ||
            !skipped.Observe(finished.Samples, 8 - finished.SecondsSinceEnd, policy) || !skipped.NameHeard ||
            Choose(11).Name != null || Choose(11.01).Name == null)
            throw new InvalidDataException("When both onsets were skipped, keep the name interval tied to its original sample.");
    }

    private static void CheckHighlight(FixedPlayback playback, bool interrupted)
    {
        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        match.SetPlaybackIntervals(0, 0, 25);
        var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 1000, "EventShotHitsPost", team: "Home", playerText: "小林") });
        var cue = preparation.Observe(match, frame, 30, false, _ => true, _ => true, true, true, out _).Next;
        match.MarkPlaybackStarted(cue, 30);
        preparation.RememberHighlightText(cue, playback.Text);
        if (interrupted) preparation.EndOriginal(cue, 30.01, natural: false);
        string previous = null;
        var writing = new System.Threading.Tasks.TaskCompletionSource<LiveLine>();
        var started = preparation.TryStartWriting(match, frame, 30.02, 0, (topic, _) =>
        {
            previous = topic?.OriginalText;
            return writing.Task;
        });
        if (started == interrupted || previous != (interrupted ? null : playback.Text))
            throw new InvalidDataException("Only an uninterrupted original can start a follow-up with its actual spoken text.");
        if (started) preparation.EndOriginal(cue, 30.04, natural: false);
        writing.SetResult(null);
        if (preparation.IsWriting || preparation.HasFollowUp)
            throw new InvalidDataException("An interrupted phrase must drop its pending follow-up.");
    }

    private static void CheckProgress(FixedPlayback joined)
    {
        var decision = joined.Decision;
        var policy = new CalloutPolicy();
        var player = new MatchPlayer(1, "Home", "小林");
        var cue = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 10, 1) { Actor = decision.Actor };
        CalloutDecision Choose(double now) => policy.Choose(decision.Match, cue, joined.Body, new[] { player }, _ => decision.Name,
            PromptSettings.Defaults.球员点名 with { 关键事件例外 = false }, now);
        if (Choose(1).Name == null || joined.Observe(3, 1, policy) || joined.NameHeard || joined.BodyHeard || Choose(1).Name == null)
            throw new InvalidDataException("Playback before the first voiced sample must not count as heard.");
        if (joined.Observe(23, 1.02, policy) || !joined.NameHeard || joined.BodyHeard || Choose(4.99).Name != null)
            throw new InvalidDataException("Only the player was heard before the body began.");
        if (joined.Observe(74, 1.071, policy) || !joined.Observe(75, 1.072, policy) ||
            joined.Observe(76, 1.073, policy) || !joined.BodyHeard || Choose(5).Name == null)
            throw new InvalidDataException("Count each onset once, using the sample time rather than the polling time.");
        var plain = new FixedPlayback(joined.Body, default);
        if (plain.Observe(80, 7, policy) || !plain.Observe(81, 7.001, policy) || plain.NameHeard || Choose(7.1).Name == null)
            throw new InvalidDataException("A body-only playback must not start the player interval.");
    }
}
