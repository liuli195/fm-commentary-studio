using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using FmAiCommentary;

internal static class SentenceRepetitionCheck
{
    internal static void Run()
    {
        var rejected = new HttpRequestException("response", null, HttpStatusCode.Unauthorized);
        if (AdaptiveRetry.PauseReason(rejected) != "写词接口拒绝请求（状态码 401）。请检查模型设置和额度。")
            throw new InvalidDataException("A paused real writer must leave the specific rejection code without exposing credentials.");

        var history = new PlaybackRepetition();
        var phrase = new SpokenLine(SpokenLine.TextKey("这球断得漂亮！"));
        history.Played("interception", "first.wav", phrase);
        history.Played("tackle", "second.wav", phrase);
        if (history.SentenceCount(phrase) != 2)
            throw new InvalidDataException("The same spoken words across scenes must share the match count.");
        history.Played("live/Interception", "live-id", new SpokenLine("named-player-and-body", phrase.Full));
        if (history.SentenceCount(phrase) != 3)
            throw new InvalidDataException("Player names must not hide repeated words in live speech.");

        history.Restore(new PlaybackRepetition().Export(), preserveCurrent: true);
        if (history.SentenceCount(phrase) != 3)
            throw new InvalidDataException("Loading history after a read retry must retain this fixture's heard lines.");

        var position = "test/pass";
        var shortage = new PlaybackRepetition();
        var original = new[] { SpokenLine.TextKey("原有说法") };
        var opportunity = new CommentaryCue(CommentaryScene.ShortPass, "pass", 10, 1, position) { SignalIndex = 1 };
        shortage.RegisterUnserved(opportunity, position, original);
        shortage.RegisterUnserved(opportunity, position, original);
        if (shortage.CurrentAdditionsNeeded(position, original, 2) != 1)
            throw new InvalidDataException("One proven shortage must be recorded once, not every poll.");
        var supplied = original.Append(SpokenLine.TextKey("新说法")).ToArray();
        if (shortage.CurrentAdditionsNeeded(position, supplied, 2) != 0)
            throw new InvalidDataException("Published stock must immediately satisfy the pending shortage.");
        shortage.Played(position, "fresh", new SpokenLine(supplied[1]));
        shortage.Played(position, "fresh", new SpokenLine(supplied[1]));
        if (shortage.CurrentAdditionsNeeded(position, supplied, 2) != 0)
            throw new InvalidDataException("Using new stock must not resurrect an already supplied shortage.");
        shortage.RegisterUnserved(new CommentaryCue(CommentaryScene.ShortPass, "pass", 11, 2, position), position, supplied);
        shortage.RegisterUnserved(new CommentaryCue(CommentaryScene.ShortPass, "pass", 12, 3, position), position, supplied);
        if (shortage.CurrentAdditionsNeeded(position, supplied, 2) != 1 ||
            shortage.Snapshot().CurrentAdditionsNeeded(position, supplied, 2) != 1)
            throw new InvalidDataException("The whole proven deficit must be planned, deducting supplied capacity.");
        var pendingRestore = new PlaybackRepetition();
        pendingRestore.Restore(shortage.Export());
        pendingRestore.BeginMatch();
        if (pendingRestore.CurrentAdditionsNeeded(position, supplied, 2) != 1)
            throw new InvalidDataException("An unfinished proven shortage must survive both restart and the next match.");
        var fullySupplied = supplied.Append(SpokenLine.TextKey("再补一句")).ToArray();
        pendingRestore.CurrentAdditionsNeeded(position, fullySupplied, 2);
        pendingRestore.BeginMatch();
        if (pendingRestore.CurrentAdditionsNeeded(position, fullySupplied, 2) != 0)
            throw new InvalidDataException("A fulfilled shortage must never return at the next match.");

        var globallySpent = new PlaybackRepetition();
        globallySpent.RegisterUnserved(opportunity, position, original);
        globallySpent.RegisterUnserved(new CommentaryCue(CommentaryScene.ShortPass, "pass", 11, 2, position), position, original);
        globallySpent.Played("other/position", "other-file", new SpokenLine(supplied[1]));
        globallySpent.Played("other/position", "other-file", new SpokenLine(supplied[1]));
        if (globallySpent.CurrentAdditionsNeeded(position, supplied, 2) != 1)
            throw new InvalidDataException("A sentence exhausted in another scene must not be credited as new usable capacity.");
        globallySpent.BeginMatch();
        if (globallySpent.CurrentAdditionsNeeded(position, supplied, 2) != 1)
            throw new InvalidDataException("A previously rejected capacity credit must not reappear after the next match resets counts.");

        var audio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[4800]), 24000)));
        var catalog = new RecordingCatalog(new Random(4));
        var balancing = new PlaybackRepetition();
        catalog.MatchSentenceCount = balancing.SentenceCount;
        catalog.MatchSentenceLimit = 2;
        for (var i = 0; i < 9; i++)
            catalog.Add(CommentaryScene.ShortPass, new Recording($"variant-{i}.wav", audio, text: $"说法{i}"), position);
        for (var i = 0; i < 18; i++)
        {
            var selected = catalog.Reserve(opportunity, false);
            if (selected == null)
                throw new InvalidDataException("Nine distinct sentences must provide eighteen plays at a two-play target.");
            catalog.MarkPlayed(selected);
            balancing.Played(selected, opportunity.Scene);
        }
        if (catalog.Reserve(opportunity, false) != null ||
            catalog.SentenceKeys(position).Any(sentence => balancing.SentenceCount(sentence) != 2))
            throw new InvalidDataException("The two-play limit is per sentence, not the sum for its category.");
        catalog.Add(CommentaryScene.ShortPass, new Recording("new-same-match.wav", audio, text: "当场新句"), position);
        if (catalog.Reserve(opportunity, false)?.Clip.Name != "new-same-match.wav")
            throw new InvalidDataException("A newly published sentence must be usable in the same match.");

        var across = new PlaybackRepetition();
        for (var match = 0; match < 6; match++)
        {
            across.BeginMatch();
            across.Played(match % 2 == 0 ? "one" : "two", "same", phrase);
            across.FinishMatch();
        }
        var restored = new PlaybackRepetition();
        restored.Restore(across.Export());
        if (restored.SentenceRotations(1).Length != 1 || restored.SentenceExposure(phrase) != 6)
            throw new InvalidDataException("Cross-match repeats must share a sentence key across scenes and survive persistence.");
        restored.BeginMatch();
        restored.FinishMatch();
        if (restored.SentenceRotations(1).Length != 0)
            throw new InvalidDataException("Cross-match repetition must include a silent match in the six-match window.");
        var frequent = new PlaybackRepetition();
        for (var match = 0; match < 6; match++)
        {
            frequent.BeginMatch();
            frequent.Played("one", "same", phrase);
            frequent.Played("one", "same", phrase);
            frequent.FinishMatch();
        }
        if (frequent.SentenceRotations(1).Length != 0)
            throw new InvalidDataException("Repeated-within-match sentences must be handled by capacity before low-frequency renewal.");
        Console.WriteLine("Sentence repetition: global body keys, per-sentence two-play balance, deduplicated demand, supplied-stock credit, live publication, and six-match persistence verified.");
    }
}
