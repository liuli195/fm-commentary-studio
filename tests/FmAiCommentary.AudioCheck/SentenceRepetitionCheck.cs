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
        history.Played("live/tactics", "live-id", phrase);
        if (history.SentenceCount(phrase) != 3)
            throw new InvalidDataException("A whole identical line must count across every playback source.");

        history.Restore(new PlaybackRepetition().Export(), preserveCurrent: true);
        if (history.SentenceCount(phrase) != 3)
            throw new InvalidDataException("Loading history after a read retry must retain this fixture's heard lines.");
        var delayed = new PlaybackRepetition();
        delayed.Played("shot", "first");
        delayed.BeginMatch();
        delayed.Played("shot", "second");
        delayed.Restore(history.Export(), preserveCurrent: true);
        delayed.Played("shot", "third");
        if (delayed.Export() is not { FinishedTotal: 3, Matches: [[_, _, _], [_], [_, _]] })
            throw new InvalidDataException("Recovery must combine all heard entries and extend the active entry.");
        delayed.Restore(new RepetitionState(3, new[] { Array.Empty<RepetitionPlay>(), history.Export().Matches[0],
            Array.Empty<RepetitionPlay>() }, new()));
        if (delayed.CompletedMatches != 1)
            throw new InvalidDataException("Historical silent entries must not displace audible entries.");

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
        var stoppage = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        const string exactMinute = "addedtime/minutes2";
        const string genericMinute = "addedtimelevel";
        const CommentaryScene stoppageScene = CommentaryScene.AddedTimeLevel;
        stoppage.Add(stoppageScene, new Recording("two-minutes.wav", audio, text: "至少补时两分钟！"), exactMinute);
        stoppage.Add(stoppageScene, new Recording("any-minutes.wav", audio, text: "比赛进入补时！"), genericMinute);
        var exactTime = new CommentaryCue(stoppageScene, "EventTimeAddedOn", 22600, 1, exactMinute);
        var genericTime = new CommentaryCue(stoppageScene, "EventTimeAddedOn", 22601, 2);
        var stoppageHistory = new PlaybackRepetition();
        for (var match = 0; match < stoppageHistory.CrossMatchWindow; match++)
        {
            stoppageHistory.BeginMatch();
            stoppageHistory.Played(stoppage.Reserve(exactTime), stoppageScene);
            stoppageHistory.Played(stoppage.Reserve(genericTime), stoppageScene);
        }
        if (!stoppage.SentenceRotations(stoppageHistory, 2, 1).Select(item => item.Position).SequenceEqual(new[] { genericMinute }))
            throw new InvalidDataException("Only the generic stoppage line may be renewed after repeated matches.");
        stoppageHistory.BeginMatch();
        for (var count = 0; count < 2; count++)
            stoppageHistory.Played(stoppage.Reserve(exactTime), stoppageScene);
        if (stoppageHistory.Reserve(new RecentCommentary(), stoppage, exactTime, 4, 2, out _, out var minuteShortage)?.Position != exactMinute ||
            minuteShortage != null || stoppageHistory.RegisterUnserved(exactTime, exactMinute, stoppage.SentenceKeys(exactMinute)))
            throw new InvalidDataException("Repeating an available exact minute does not commission a replacement.");
        var oldMinutes = stoppageHistory.Export() with
        {
            PendingDemand = new()
            {
                [exactMinute] = new(stoppageScene, 1, stoppage.SentenceKeys(exactMinute).ToArray()),
                [genericMinute] = new(stoppageScene, 1, stoppage.SentenceKeys(genericMinute).ToArray()),
            },
        };
        stoppageHistory.Restore(oldMinutes);
        if (!stoppageHistory.PlanCurrent(stoppage, 2).Select(item => item.Position).SequenceEqual(new[] { genericMinute }) ||
            stoppageHistory.Export().PendingDemand.ContainsKey(exactMinute))
            throw new InvalidDataException("An old exact-minute demand must be dropped and the ordinary whole line retained.");

        var resultCatalog = new RecordingCatalog(new Random(0));
        var saved = new CommentaryCue(CommentaryScene.BlockedShot, "EventBlockShot", 400, 6);
        resultCatalog.Add(saved.Scene, new Recording("blocked.wav", audio, text: "射门被挡住了！"));
        var resultHistory = new PlaybackRepetition();
        resultCatalog.MatchSentenceCount = resultHistory.SentenceCount;
        var originalResult = resultCatalog.Reserve(saved);
        resultHistory.Played(originalResult, saved.Scene);
        resultHistory.Played(originalResult, saved.Scene);
        var previousSpeech = new RecentCommentary();
        var savedSelection = resultHistory.Reserve(previousSpeech, resultCatalog, saved, 6, 2, out _, out var shortagePosition);
        if (savedSelection?.Clip.Name != "blocked.wav" || shortagePosition != resultCatalog.PositionFor(saved) ||
            resultHistory.CurrentAdditionsNeeded(shortagePosition, resultCatalog.SentenceKeys(shortagePosition), 2) != 1)
            throw new InvalidDataException("An independent blocked shot needs its result after two uses and registers new stock.");
        if (resultHistory.Reserve(previousSpeech, resultCatalog, saved, 6.1, 2, out _, out shortagePosition) == null ||
            shortagePosition != null)
            throw new InvalidDataException("The same shortage is only registered once.");

        var nearbySaveHistory = new PlaybackRepetition();
        nearbySaveHistory.Played(originalResult, saved.Scene);
        nearbySaveHistory.Played(originalResult, saved.Scene);
        previousSpeech.MarkStarted(originalResult);
        if (nearbySaveHistory.Reserve(previousSpeech, resultCatalog, saved, 6, 2, out var adjacent, out shortagePosition) != null ||
            adjacent == null || shortagePosition != resultCatalog.PositionFor(saved))
            throw new InvalidDataException("The third independent result must record its shortage even while the last copy is playing.");
        previousSpeech.MarkEnded(6.5);
        if (nearbySaveHistory.Reserve(previousSpeech, resultCatalog, saved, 7.5, 2, out _, out shortagePosition) != null ||
            shortagePosition != null ||
            nearbySaveHistory.Reserve(previousSpeech, resultCatalog, saved, 7.51, 2, out _, out shortagePosition)?.Clip.Name != "blocked.wav" ||
            shortagePosition != null)
            throw new InvalidDataException("The repeated recording must wait for the existing gap and register only one shortage.");
        previousSpeech.Clear();

        var goals = new RecordingCatalog(new Random(0));
        var firstGoal = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 400, 6);
        var secondGoal = new CommentaryCue(CommentaryScene.Goal, "EventGoalScored", 500, 6.8);
        goals.Add(CommentaryScene.Goal, new Recording("only-goal.wav", audio, text: "球进了！"));
        var goalHistory = new PlaybackRepetition();
        var onlyGoal = goals.Reserve(firstGoal);
        goalHistory.Played(onlyGoal, firstGoal.Scene);
        previousSpeech.MarkStarted(onlyGoal);
        if (goalHistory.Reserve(previousSpeech, goals, secondGoal, 6.8, 1, out _, out _)?.Clip.Name != "only-goal.wav")
            throw new InvalidDataException("A newly confirmed goal cannot be lost because the only suitable recording is already playing.");
        previousSpeech.Clear();


        var blockFrame = new MatchSnapshot(400, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 400, "EventBlockShot") });
        foreach (var retryAt in new[] { 7.6, 10.01 })
        {
            var match = new MatchCommentary();
            var block = match.Observe(blockFrame, 6, false, resultCatalog.HasRecording).Next;
            if (block?.Scene != CommentaryScene.BlockedShot)
                throw new InvalidDataException("An independent block must enter the regular playback queue.");
            match.DeferPlayback(block, retryAt);
            match.MarkPlaybackFailed(stillPlaying: false);
            if (match.Observe(blockFrame, 7.5, false, resultCatalog.HasRecording).Next != null ||
                match.Observe(blockFrame, retryAt, false, resultCatalog.HasRecording).Next != (retryAt < 10 ? block : null))
                throw new InvalidDataException("A deferred outcome must use its original queue lifetime and the new retry time.");
        }

        var catalog = new RecordingCatalog(new Random(4));
        var balancing = new PlaybackRepetition();
        catalog.MatchSentenceCount = balancing.SentenceCount;
        catalog.MatchSentenceLimit = 2;
        for (var i = 0; i < 9; i++)
            catalog.Add(CommentaryScene.ShortPass, new Recording($"variant-{i}.wav", audio, text: $"说法{i}"), position);
        for (var i = 0; i < 18; i++)
        {
            var selected = catalog.Reserve(opportunity);
            if (selected == null)
                throw new InvalidDataException("Nine distinct sentences must provide eighteen plays at a two-play target.");
            catalog.MarkPlayed(selected);
            balancing.Played(selected, opportunity.Scene);
        }
        if (balancing.Reserve(previousSpeech, catalog, opportunity, 10, 2, out _, out var ordinaryShortage) != null ||
            ordinaryShortage != position ||
            catalog.SentenceKeys(position).Any(sentence => balancing.SentenceCount(sentence) != 2))
            throw new InvalidDataException("The two-play limit is per sentence, not the sum for its category.");
        catalog.Add(CommentaryScene.ShortPass, new Recording("new-same-match.wav", audio, text: "当场新句"), position);
        if (catalog.Reserve(opportunity)?.Clip.Name != "new-same-match.wav")
            throw new InvalidDataException("A newly published sentence must be usable in the same match.");

        var across = new PlaybackRepetition();
        for (var match = 0; match < 6; match++)
        {
            across.BeginMatch();
            across.Played(match % 2 == 0 ? "one" : "two", "same", phrase);
        }
        var restored = new PlaybackRepetition();
        restored.Restore(across.Export());
        if (restored.SentenceRotations(1).Length != 1 || restored.SentenceExposure(phrase) != 6)
            throw new InvalidDataException("Cross-match repeats must share a sentence key across scenes and survive persistence.");
        restored.BeginMatch();
        if (restored.SentenceExposure(phrase) != 6)
            throw new InvalidDataException("A silent entry must not displace a heard match.");
        restored.Played("other", "different.wav");
        if (restored.SentenceRotations(1).Length != 0 || restored.SentenceRotations(0.8).Length != 1)
            throw new InvalidDataException("An entry with different commentary must count in the window and honor the configured share.");
        var frequent = new PlaybackRepetition();
        for (var match = 0; match < 6; match++)
        {
            frequent.BeginMatch();
            for (var play = 0; play <= match % 4; play++)
                frequent.Played(position, "same.wav", phrase);
        }
        if (frequent.SentenceRotations(1) is not [{ Share: 1 }])
            throw new InvalidDataException("A sentence present in all six matches must renew even if played more than once in a match.");

        var frequentCatalog = new RecordingCatalog(new Random(0));
        frequentCatalog.Add(CommentaryScene.ShortPass, new Recording("same.wav", audio, text: "这球断得漂亮！"), position);
        if (frequentCatalog.SentenceRotations(frequent, 2, 1).Count() != 1)
            throw new InvalidDataException("A six-match repeat must create a renewal when no new sentence is available.");
        frequent.RegisterUnserved(opportunity, position, frequentCatalog.SentenceKeys(position));
        if (frequent.PlanCurrent(frequentCatalog, 2).Length != 1 || frequentCatalog.SentenceRotations(frequent, 2, 1).Any())
            throw new InvalidDataException("A proven demand for the same position must be filled before renewing.");
        frequentCatalog.Add(CommentaryScene.ShortPass, new Recording("fresh.wav", audio, text: "提前站住位置，把球断了。"), position);
        if (frequent.PlanCurrent(frequentCatalog, 2).Length != 0 || frequentCatalog.SentenceRotations(frequent, 2, 1).Any())
            throw new InvalidDataException("The new sentence supplies variety without commissioning a further renewal.");
        Console.WriteLine("Sentence repetition: global body keys, per-sentence two-play balance, deduplicated demand, supplied-stock credit, live publication, and six-match persistence verified.");
    }
}
