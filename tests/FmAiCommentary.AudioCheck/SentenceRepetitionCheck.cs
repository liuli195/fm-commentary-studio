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

        var pending = new PlaybackRepetition { CrossMatchWindow = 2 };
        for (var i = 0; i < 5; i++)
        {
            pending.BeginMatch();
            pending.Played("shot", "latest", phrase);
        }
        pending.Restore(history.Export(), preserveCurrent: true);
        pending.Played("shot", "latest", phrase);
        if (pending.SentenceExposure(phrase) != 6 || pending.FinishedTotal != 6 || pending.CompletedMatches != 2)
            throw new InvalidDataException("Recover more pending entries than the recent window and extend the current one once.");
        var beforeFailure = new PlaybackRepetition();
        var secondPhrase = new SpokenLine(SpokenLine.TextKey("另一句"));
        for (var i = 0; i < 5; i++)
        {
            beforeFailure.BeginMatch();
            beforeFailure.Played("shot", "a", phrase);
            beforeFailure.Played("shot", "b", secondPhrase);
        }
        var duringFailure = new PlaybackRepetition();
        duringFailure.Played("shot", "a", phrase);
        duringFailure.Played("shot", "b", secondPhrase);
        duringFailure.Played("shot", "a", phrase);
        duringFailure.Restore(beforeFailure.Export(), preserveCurrent: true);
        duringFailure.Restore(duringFailure.Export());
        if (duringFailure.SentenceRotations(1).First().RepeatedStatement != "a")
            throw new InvalidDataException("Preserve the first qualifying play, not the last play, after delayed recovery.");
        var aliases = new PlaybackRepetition();
        aliases.Restore(new RepetitionState(1, new[] { new[] { new RepetitionPlay("shot", "first", true),
            new RepetitionPlay("shot", "second", true) } }, new()));
        aliases.RegisterSentence("first", phrase.Full);
        aliases.RegisterSentence("second", phrase.Full);
        if (aliases.SentenceExposure(phrase) != 1)
            throw new InvalidDataException("Legacy file identifiers must resolve to one matching body per entry.");

        var oldMatches = Enumerable.Range(0, 6).Select(i =>
            new[] { new RepetitionPlay("shot", i < 3 ? "a" : "b", true) }).ToArray();
        var migrated = new PlaybackRepetition { CrossMatchWindow = 2 };
        migrated.Restore(new RepetitionState(6, oldMatches, new()), preserveCurrent: true);
        var interrupted = System.Text.Json.JsonSerializer.Serialize(migrated.Export());
        migrated = new PlaybackRepetition { CrossMatchWindow = 2 };
        migrated.Restore(System.Text.Json.JsonSerializer.Deserialize<RepetitionState>(interrupted));
        migrated.RegisterSentence("a", phrase.Full);
        var partial = migrated.Export();
        migrated = new PlaybackRepetition { CrossMatchWindow = 2 };
        migrated.Restore(partial);
        migrated.RegisterSentence("b", phrase.Full);
        migrated.Restore(migrated.Export());
        if (migrated.SentenceExposure(phrase) != 6 || migrated.CompletedMatches != 2 ||
            migrated.Export().Totals.Single().LegacyEntries != null)
            throw new InvalidDataException("Resolve all known legacy entries before trimming recent detail.");

        var redacted = ReplayRecordingIdentity.History(partial);
        var replayed = new PlaybackRepetition();
        replayed.RestoreReplayHistory(redacted, Array.Empty<RepetitionPlay>(), 2);
        replayed.RegisterSentence(ReplayRecordingIdentity.For("b"), phrase.Full);
        if (replayed.SentenceExposure(phrase) != 6 ||
            redacted.Totals.Any(total => total.Play.Statement == "a" || total.Play.Statement == "b"))
            throw new InvalidDataException("Redacted recovery must retain entry overlap without exposing file names.");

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

        var rotated = new PlaybackRepetition();
        for (var i = 0; i < 5; i++)
        {
            rotated.BeginMatch();
            rotated.Played(position, "older", new SpokenLine(SpokenLine.TextKey("早先的说法")));
        }
        rotated.BeginMatch();
        rotated.Played(position, "recent", new SpokenLine(SpokenLine.TextKey("刚用过的说法")));
        var resumed = new PlaybackRepetition();
        resumed.Restore(rotated.Export());
        var alternatives = new RecordingCatalog(new Random(0));
        alternatives.Add(opportunity.Scene, new Recording("other-copy", audio, text: "刚用过的说法"), position);
        alternatives.Add(opportunity.Scene, new Recording("older", audio, text: "早先的说法"), position);
        if (resumed.Reserve(previousSpeech, alternatives, opportunity, 11, 2, out _, out _)?.Clip.Name != "older")
            throw new InvalidDataException("Avoid the recently heard body before comparing exposure, even across files and restarts.");

        var repeated = new PlaybackRepetition();
        for (var i = 1; i <= 11; i++)
        {
            repeated.BeginMatch();
            repeated.Played("live/tactics", "analysis", phrase);
            if (i % 2 == 1)
            {
                repeated.Played(position, "first", phrase);
                repeated.Played(position, "second", phrase);
            }
            if (i == 9)
            {
                var fifth = repeated.Export();
                repeated.Restore(fifth);
                repeated.Restore(fifth);
                if (repeated.SentenceExposure(phrase) != 5 || repeated.SentenceRotations(1).Any() ||
                    repeated.SentenceRotations(0.8).Length != 1)
                    throw new InvalidDataException("Count only fixed bodies once per entry, across missed matches and repeated restores.");
            }
        }
        if (repeated.Snapshot().SentenceRotations(1).Single().RepeatedStatement != "second")
            throw new InvalidDataException("The sixth nonconsecutive entry must qualify in the background snapshot.");
        CheckRotationStock(audio);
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
        if (restored.SentenceRotations(1).Length != 1 || restored.SentenceRotations(0.8).Length != 1)
            throw new InvalidDataException("An entry with different commentary must preserve earlier progress.");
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
        if (frequent.PlanCurrent(frequentCatalog, 2).Length != 0 || !frequentCatalog.SentenceRotations(frequent, 2, 1).Any())
            throw new InvalidDataException("Adding a body must release the shortage without retiring the old body.");
        Console.WriteLine("Sentence repetition: global body keys, per-sentence two-play balance, deduplicated demand, supplied-stock credit, live publication, and six-match persistence verified.");
    }

    private static void CheckRotationStock(WavePcm audio)
    {
        const string position = RecordingCatalog.GeneralSavePosition;
        const CommentaryScene scene = CommentaryScene.TippedSave;
        var old = new Recording("old", audio, text: "救下来了！");
        var dual = new Recording("dual", audio, adaptive: true, supersededStarter: "starter",
            text: "扑出了射门！", originalText: "{球员}扑出了射门！");
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(scene, old, position);
        catalog.Add(scene, dual, position);
        catalog.Add(scene, new Recording("starter", audio, text: "飞身一扑！", originalText: "{球员}飞身一扑！"), position);
        catalog.Add(scene, new Recording("duplicate", audio, text: dual.Text, originalText: dual.OriginalText), position);
        PlaybackRepetition Heard(params Recording[] clips)
        {
            var history = new PlaybackRepetition();
            for (var match = 0; match < 6; match++)
            {
                history.BeginMatch();
                foreach (var clip in clips) history.Played(new RecordingSelection(clip, position), scene);
            }
            return history;
        }
        var saves = Heard(dual);
        var lastOld = new Recording("last-old", audio, text: dual.Text);
        var sameBody = new RecordingCatalog(new Random(0));
        sameBody.Add(scene, lastOld, position);
        sameBody.Add(scene, dual, position);
        var lastOldHistory = Heard(dual, lastOld);
        foreach (var inventory in new[] { sameBody, catalog })
            if (inventory.SentenceRotations(lastOldHistory, 2, 1).SingleOrDefault().Retired != dual.Name)
                throw new InvalidDataException("A last-heard old copy, even if removed, cannot hide the same keeper body.");
        var changed = new RecordingCatalog(new Random(0));
        changed.Add(scene, new Recording(lastOld.Name, audio, text: "另一种说法。"), position);
        if (changed.SentenceRotations(lastOldHistory, 2, 1).Any())
            throw new InvalidDataException("A reused file name cannot retire a different body.");
        var legacy = new RecordingCatalog(new Random(0));
        legacy.Add(scene, old, position);
        legacy.Add(scene, new Recording("other", audio, text: "精彩！"), position);
        if (legacy.SentenceRotations(Heard(old), 2, 1).SingleOrDefault() is not
            { Scene: scene, SupersededStarter: "old", Remaining: 1 } replacement ||
            CalloutScript.Role(replacement.Scene, replacement.Position) != CalloutRole.Keeper)
            throw new InvalidDataException("A repeated old save must be replaced with a keeper script.");
        if (catalog.SentenceRotations(Heard(old, dual), 2, 1).SingleOrDefault().Retired != dual.Name)
            throw new InvalidDataException("Prefer the repeated dual body when both saves qualify.");
        var reviews = new System.Collections.Generic.List<RotationReview>();
        if (catalog.SentenceRotations(saves, 2, 1, reviews).SingleOrDefault() is not
            { Rotation: true, Retired: "dual", SupersededStarter: "starter", Position: position })
            throw new InvalidDataException("Old, standby and duplicate saves cannot replace a repeated keeper body.");
        if (reviews.Single() is not { Matches: 6, Window: 6, Applicable: 1, Reason: "计划换新" })
            throw new InvalidDataException("Record the applicable stock and heard matches for the planned replacement.");
        var pending = new System.Collections.Generic.HashSet<string>();
        reviews.Clear();
        if (catalog.SentenceRotations(saves, 2, 1, reviews, pending).Any() || reviews.Single().Reason != "换新间隔未到")
            throw new InvalidDataException("A new renewal cannot start during the gap.");
        pending.Add(position);
        if (!catalog.SentenceRotations(saves, 2, 1, pendingOnly: pending).Any())
            throw new InvalidDataException("Finish an already pending position during the gap.");
        var missing = new MissingAudio();
        var first = new CommentaryCue(scene, "EventGoalkeeperTippedWide", 100, 1, position, true)
            { Actor = new CalloutActor(1, "Home", CalloutRole.Keeper, 1, "EventGoalkeeperTippedWide") };
        missing.Record("voice", first);
        var retry = new AdaptiveDraftRetries();
        retry.Result(AdaptiveDraftTask.Missing(missing.Next("voice").Value), 0, 0, 1);
        if (missing.Next("voice", eligible: entry => retry.Allows(AdaptiveDraftTask.Missing(entry), 1)) != null)
            throw new InvalidDataException("The first body must still be waiting to retry.");
        var waiting = new RecordingCatalog(new Random(0));
        waiting.Add(scene, old, position);
        waiting.Add(CommentaryScene.ShortPass, dual, "shortpass");
        var combined = new PlaybackRepetition();
        for (var i = 0; i < 6; i++)
        {
            combined.BeginMatch();
            combined.Played(new RecordingSelection(old, position), scene);
            combined.Played(new RecordingSelection(dual, "shortpass"), CommentaryScene.ShortPass);
        }
        reviews.Clear();
        var before = missing.Revision;
        var blocked = missing.PendingPositions("voice");
        var plan = waiting.SentenceRotations(combined, 2, 1, reviews, missing: blocked).ToArray();
        if (plan.Length != 1 || plan.Single().Position != "shortpass" ||
            reviews.Single(item => item.Position == position).Reason != "先补首次缺口")
            throw new InvalidDataException("A renewal must not bypass a waiting first request or stall another position.");
        var backlog = new RepeatBacklog();
        var drafts = new AdaptiveBatchDrafts();
        var inFlight = waiting.SentenceRotations(combined, 2, 1).Single(item => item.Position == position);
        var queued = AdaptiveBatchTarget.From(inFlight);
        for (var attempt = 0; attempt < 4; attempt++)
            if (combined.RotationDelay(inFlight, "voice", 1, 1, waiting, 2, blocked) != "先补首次缺口")
                throw new InvalidDataException("A missing recording postpones an in-flight replacement without a draft failure.");
        drafts.Add(queued, new[] { new BaseVoiceLine(scene, "门前救险！", position, "自然。") });
        backlog.Replace("voice", plan);
        drafts.Retain(plan);
        if (drafts.Has(queued) || backlog.Next("voice")?.Position != "shortpass" ||
            drafts.Plan(backlog.Pending("voice"), retry, "voice", 1).Single().Target.Position != "shortpass")
            throw new InvalidDataException("Queued or batched renewals must not bypass the first repair.");
        var published = new Recording("ready", audio, text: "门前救险！", originalText: "{球员}门前救险！");
        if (waiting.SentenceRotations(combined, 2, 1, missing: missing.PendingPositions("other")).Count() != 2 ||
            !missing.Complete("voice", position, published) || missing.Revision == before ||
            !blocked.Contains(position) || missing.PendingPositions("voice").Contains(position))
            throw new InvalidDataException("Pending repairs must invalidate the plan and stay scoped to one voice.");
        waiting.Add(scene, published, position);
        if (combined.RotationDelay(inFlight, "voice", 1, 1, waiting, 2, missing.PendingPositions("voice")) != null)
            throw new InvalidDataException("The postponed renewal must remain eligible after first publication.");
        reviews.Clear();
        if (waiting.SentenceRotations(combined, 2, 1, reviews, missing: missing.PendingPositions("voice")).Count() != 2 ||
            reviews.Single(item => item.Position == position).Reason != "计划换新")
            throw new InvalidDataException("Recheck the new first body before renewing the old one.");
        var cue = new CommentaryCue(scene, "EventGoalkeeperTippedWide", 500, 1);
        var renewing = catalog.SentenceRotations(saves, 2, 1).Single();
        saves.RegisterUnserved(cue, position, catalog.SentenceKeys(position, scene, CalloutRole.Keeper), scene, CalloutRole.Keeper);
        reviews.Clear();
        if (saves.RotationDelay(renewing, "voice", 1, 1, catalog, 2, pending: null) != "先补单场缺口" ||
            catalog.SentenceRotations(saves, 2, 1, reviews).Any() || reviews.Single().Reason != "先补单场缺口")
            throw new InvalidDataException("Fill the single-match request first.");
        catalog.Add(scene, new Recording("new", audio, text: "稳稳拿到！", originalText: "{球员}稳稳拿到！"), position);
        reviews.Clear();
        if (saves.RotationDelay(renewing, "voice", 1, 1, catalog, 2, pending: null) != null ||
            saves.PlanCurrent(catalog, 2).Length != 0 || catalog.SentenceRotations(saves, 2, 1, reviews).Single().Retired != dual.Name ||
            reviews.Single() is not { Applicable: 2, Reason: "计划换新" })
            throw new InvalidDataException("Adding a fresh keeper body leaves the old one due for renewal.");
        var endings = new RecordingCatalog(new Random(0));
        const CommentaryScene closing = CommentaryScene.FullTimeSignoff;
        const string end = "fulltimesignoff";
        endings.Add(closing, old);
        var closingHistory = new PlaybackRepetition();
        var alternating = new PlaybackRepetition();
        for (var i = 0; i < 6; i++)
        {
            closingHistory.BeginMatch();
            alternating.BeginMatch();
            closingHistory.Played(new RecordingSelection(old, end), closing);
            alternating.Played(new RecordingSelection(i % 2 == 0 ? dual : old, end), closing);
        }
        if (closingHistory.PlanCurrent(endings, 2).Length != 0 ||
            endings.SentenceRotations(closingHistory, 2, 1).SingleOrDefault().SupersededStarter != old.Name ||
            endings.SentenceRotations(alternating, 2, 1).Any())
            throw new InvalidDataException("Only the closing repeated in all six matches should rotate.");
        endings.Add(closing, dual);
        for (var i = 6; i < 11; i++)
        {
            alternating.BeginMatch();
            alternating.Played(new RecordingSelection(i % 2 == 0 ? dual : old, end), closing);
        }
        if (endings.SentenceRotations(alternating, 2, 1).Single().Retired != dual.Name)
            throw new InvalidDataException("The first closing qualifies independently on entry eleven.");
        alternating.BeginMatch();
        alternating.Played(new RecordingSelection(old, end), closing);
        alternating.Played(new RecordingSelection(dual, end), closing);
        alternating.Restore(alternating.Export());
        if (endings.SentenceRotations(alternating, 2, 1).Single().Retired != dual.Name)
            throw new InvalidDataException("The first qualified closing retains priority after a reload.");
        var replacementPlan = endings.SentenceRotations(alternating, 2, 1).Single();
        alternating.CrossMatchWindow = 8;
        if (alternating.RotationDelay(replacementPlan, "voice", 1, 1, endings, 2, null) != "尚未达到换新门槛")
            throw new InvalidDataException("Raising the threshold while preparing a replacement must postpone publication.");
        alternating.MinimumShare = 0.75;
        alternating.MarkRotated("voice");
        alternating.BeginMatch();
        alternating.Played("other", "entry");
        if (alternating.RotationDelay(replacementPlan, "voice", 1, 2, endings, 2, null) != "换新间隔未到" ||
            alternating.RotationDelay(replacementPlan, "voice", 1, 1, endings, 2, null) != null)
            throw new InvalidDataException("Recheck an extended rotation interval before publishing a pending job.");
        alternating.CrossMatchWindow = 6;
        alternating.MinimumShare = 1;
        var nextClosing = new Recording("next", audio, adaptive: true, text: "下次再会！");
        if (endings.CanReplace(replacementPlan, dual.Text) || !endings.CanReplace(replacementPlan, nextClosing.Text))
            throw new InvalidDataException("Only a different, unpublished body can replace a current recording.");
        endings.RemoveAdaptive(end, dual.Name);
        endings.Add(closing, nextClosing);
        if (endings.CanReplace(replacementPlan, "再见！"))
            throw new InvalidDataException("Recheck an in-flight replacement against active stock.");
        alternating.MarkRotated("voice", replacementPlan, endings);
        if (alternating.CanRotate("voice", 1) || alternating.SentenceExposure(new(dual.SpeechKey)) != 0 ||
            alternating.SentenceExposure(new(nextClosing.SpeechKey)) != 0 ||
            endings.SentenceRotations(alternating, 2, 1).Single().SupersededStarter != old.Name)
            throw new InvalidDataException("Only the replaced body leaves the cumulative record after publication.");
        closingHistory.BeginMatch();
        closingHistory.Played("other", "different");
        if (!endings.SentenceRotations(closingHistory, 2, 1).Any() ||
            !endings.SentenceRotations(closingHistory, 2, 5d / 6).Any())
            throw new InvalidDataException("A missed closing must honor the configured share.");
    }
}
