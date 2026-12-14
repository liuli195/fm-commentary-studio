using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class CalloutInventoryCheck
{
    private static CommentaryCue Event(string code, int id, RecordingCatalog catalog)
    {
        var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(10, 500, code, team: "Home", playerId: id)
        });
        var engine = new MatchCommentary();
        return engine.Observe(frame, 1, false, catalog.HasRecording).Next ??
            engine.Observe(frame, 1.8, false, catalog.HasRecording).Next ??
            throw new InvalidDataException("No cue for " + code);
    }

    private static void CheckSharedPositions(string key, Recording legacy)
    {
        var scenes = Enum.GetValues<CommentaryScene>();
        var pools = scenes.GroupBy(RecordingCatalog.SharedStarterScene).Where(group => group.Count() > 1).ToArray();
        var pairs = 0;
        void Check(string position, IEnumerable<CommentaryScene> group)
        {
            foreach (var first in group)
            foreach (var second in group)
            {
                var gaps = new MissingAudio();
                var ordinary = new CommentaryCue(first, "ordinary", 1, 0, position);
                var role = CalloutScript.Role(second, position);
                var next = new CommentaryCue(second, "detail", 2, 1, position)
                {
                    Actor = role.HasValue ? new CalloutActor(1, "Home", role.Value, 2, "detail") : null
                };
                foreach (var reverse in new[] { false, true })
                {
                    gaps.Record(key, reverse ? next : ordinary);
                    gaps.Record(key, reverse ? ordinary : next);
                    var pending = gaps.Entries.Single();
                    if (pending.Callout != role || role.HasValue && CalloutScript.Role(pending.Scene, position) != role)
                        throw new InvalidDataException($"Inconsistent role at {position}: {first}, {second}.");
                    var clip = role.HasValue ? new Recording("body", legacy.Audio, text: "测试", originalText: "{球员}测试") : legacy;
                    if (!gaps.Complete(key, position, clip) || gaps.Entries.Count != 0)
                        throw new InvalidDataException($"Unresolved shared position {position}.");
                    pairs++;
                }
            }
        }
        foreach (var group in pools)
            Check(group.Key == CommentaryScene.ShotSaved ? RecordingCatalog.GeneralSavePosition :
                RecordingCatalog.DefaultPosition(group.Key), group);
        Check("penalty/final-late", scenes.Where(scene => scene == CommentaryScene.PenaltyAwarded || MatchCommentary.IsPenaltySetup(scene)));
        Check("latesave/level", pools.Single(group => group.Key == CommentaryScene.ShotSaved));
        Check("latesave/one-goal", pools.Single(group => group.Key == CommentaryScene.ShotSaved));
        Check("yellowcard/early", new[] { CommentaryScene.YellowCard, CommentaryScene.RefereeYellowAfterWarning });
        Check("redcard/early", new[] { CommentaryScene.RedCard, CommentaryScene.RefereeRedAfterWarning });
        Check("restart/pulls-one-back", pools.Single(group => group.Key == CommentaryScene.RestartWithLead));
        Check("interception", new[] { CommentaryScene.Interception, CommentaryScene.PassInterceptedSequence });
        foreach (var position in new[] { "shootoutfirstadvantage/result-scored", "shootoutlevel/result-scored",
            "shootoutreprieve/result-missed", "shootoutreprieve/result-saved", PenaltyShootout.FirstSave,
            PenaltyShootout.LegacyFirstSave, "shootoutmatchpoint/result-scored", "shootoutmatchpoint/result-missed",
            "shootoutmatchpoint/result-saved" })
            Check(position, new[] { CommentaryScene.ShootoutScored, CommentaryScene.ShootoutMissed, CommentaryScene.PenaltySave });
        // Other dynamic positions derive their subject from the event. Stress every possible pair,
        // including combinations which the game does not currently emit.
        var routed = pairs;
        Check("test/shared", scenes.Where(scene => !MatchIntroduction.IsLineupScene(scene)).ToArray());
        Console.WriteLine($"Shared repairs: {pools.Length} starter pools, {routed} ordered checks, {pairs - routed} synthetic checks.");
    }

    private static async Task CheckSharedPenalty(string key, Recording legacy, string signature, string folder, byte[] bytes)
    {
        const string position = "penalty/final-late";
        var gaps = new MissingAudio();
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(CommentaryScene.PenaltyAwarded, legacy);
        catalog.Add(CommentaryScene.PenaltyTaken, legacy);
        var game = new MatchCommentary(reportDedicatedMissing: (cue, fallback) => gaps.Record(key, cue, fallback));
        void Observe(int index, string code)
        {
            var clock = 21997 + index * 122;
            var frame = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights,
                new[] { new MatchSignal(index + 1, clock, code, team: "Home", playerId: 17) }, "DomesticCup Final");
            game.Observe(frame, 1 + index * 11, false, catalog.HasRecording);
        }
        Observe(0, "EventRestartPenalty");
        if (gaps.Next(key) is not { Scene: CommentaryScene.PenaltyAwarded, Position: position })
            throw new InvalidDataException("Missing final penalty award.");
        var old = gaps.Next(key).Value;
        Observe(1, "EventTakePenalty");
        if (gaps.Next(key) is not { Callout: CalloutRole.PenaltyTaker } job ||
            CalloutScript.Role(job.Scene, job.Position) != job.Callout)
            throw new InvalidDataException($"The merged penalty job cannot fulfill its callout: {gaps.Next(key)}");

        var cache = new BaseVoiceCache(folder, TimeSpan.Zero);
        var retries = new AdaptiveDraftRetries();
        var log = new List<string>();
        MissingRecording? Next(float now) => gaps.Next(key,
            eligible: entry => retries.Allows(AdaptiveDraftTask.Missing(entry), now));
        var writes = 0;
        var voices = 0;
        async Task<Recording> Prepare(MissingRecording request, string retired = null)
        {
            var (_, clip) = await AdaptiveRecordingCheck.PrepareAsync(cache, signature, request,
                (item, _, _) =>
                {
                    var prefix = item.Callout.HasValue ? "{球员}" : "";
                    var output = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        text = $"{prefix}准备主罚第{++writes}次。", direction = "紧张。", parameters = new { }
                    });
                    return Task.FromResult(AdaptiveLineWriter.Parse(item.Scene, item.Position, output));
                }, (_, _) => { voices++; return Task.FromResult(bytes); }, default, retired: retired);
            return clip;
        }

        Recording first = null;
        foreach (var now in new[] { 0, 29, 30, 59, 60, 90, 120, 3600 })
        {
            if ((now == 0 ? old : Next(now)) is not { } request) continue;
            var clip = await Prepare(request);
            first ??= clip;
            // Simulate a published clip whose original callout metadata was unavailable.
            var incomplete = new Recording(clip.Name, clip.Audio, text: clip.Text);
            if (retries.FinishRepair(gaps, request, incomplete, now, null, null, log.Add))
                throw new InvalidDataException("A missing callout was reported as ready.");
            gaps.Record(key, new CommentaryCue(CommentaryScene.PenaltyAwarded, "repeat", 1, 0, position), true, Guid.NewGuid());
            if (Next(now + 29) != null)
                throw new InvalidDataException("An unresolved recording was immediately requested again.");
        }
        if (writes != 3 || voices != 3 || Next(3600) != null || !log.Any(message => message.Contains("停止")))
            throw new InvalidDataException("An unresolved repair must stop before request four.");
        gaps.Record(key, new CommentaryCue(CommentaryScene.Cross, "cross", 1, 0));
        if (Next(3600) is not { Scene: CommentaryScene.Cross } other ||
            !retries.Allows(AdaptiveDraftTask.Missing(job with { VoiceKey = "other" }), 3600))
            throw new InvalidDataException("Stopped repair blocked another job.");
        var cross = await Prepare(other);
        if (!retries.FinishRepair(gaps, other, cross, 3600, null, null, log.Add))
            throw new InvalidDataException("The unrelated gap did not finish.");
        catalog.Add(other.Scene, cross, other.Position);
        catalog.Add(old.Scene, first, position);
        var history = new PlaybackRepetition();
        for (int i = 0; i < history.CrossMatchWindow; i++)
        {
            history.BeginMatch();
            history.Played(new RecordingSelection(first, position), old.Scene);
            history.Played(new RecordingSelection(cross, other.Position), other.Scene);
        }
        var pending = gaps.PendingPositions(key);
        var rotation = catalog.SentenceRotations(history, 2, 1, missing: pending).Single();
        if (rotation.Position != other.Position || rotation.Retired != cross.Name ||
            !retries.Allows(new(key, AdaptiveBatchTarget.From(rotation), true), 3600) ||
            history.RotationDelay(rotation, key, 1, 1, catalog, 2, pending) != null)
            throw new InvalidDataException("Only the unrelated position should rotate.");
        var replacement = await Prepare(other, rotation.Retired);
        catalog.RemoveAdaptive(other.Position, rotation.Retired);
        catalog.Add(other.Scene, replacement, other.Position);
        history.MarkRotated(key, rotation, catalog);
        if (catalog.ContainsRecording(other.Position, cross.Name) ||
            !catalog.ContainsRecording(other.Position, replacement.Name) || Next(3600) != null)
            throw new InvalidDataException("Rotation must finish without restarting the stopped repair.");
        retries.Reset();
        var before = (writes, voices);
        if (Next(3600) is not { } repair ||
            !retries.FinishRepair(gaps, repair, await Prepare(repair), 3600, null, null, log.Add) ||
            writes != before.writes + 1 || voices != before.voices + 1 || Next(3601) != null || gaps.Entries.Count != 0)
            throw new InvalidDataException("The corrected penalty must finish in one request pair.");
        var messages = log.Count;
        if (retries.FinishRepair(gaps, old, legacy, 3601, null, null, log.Add))
            throw new InvalidDataException("Late result falsely reported completion.");
        if (messages != log.Count || Next(3602) != null)
            throw new InvalidDataException("A late result reopened a completed job.");
    }

    internal static async Task Run()
    {
        const string signature = "callout-library";
        var key = BaseVoiceCache.VoiceKey(signature);
        var match = Guid.NewGuid();
        var gaps = new MissingAudio();
        var library = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        using var pcm = new MemoryStream(new byte[] { 40, 1, 100, 1 });
        var bytes = WavePcm.WrapMono16(pcm, 24000);
        var legacy = new Recording("old.wav", WavePcm.Read(new MemoryStream(bytes)), text: "断得漂亮！");
        CheckSharedPositions(key, legacy);
        CheckShootout(key, match, legacy.Audio);
        CheckGoalDetails(key, match, legacy);
        library.Add(CommentaryScene.Tackle, legacy);
        var voices = new MatchVoiceLock(library);
        voices.Offer(signature, library, true);
        var active = voices.ForMatch(signature);
        var ordinary = Event("EventTackle", 1, active);
        if (active.Reserve(ordinary)?.Clip != legacy || gaps.RecordCallout(key, ordinary, active, match) || gaps.Entries.Count != 0)
            throw new InvalidDataException("A regular tackle triggered callout preparation.");
        var cue = Event("EventPerfectSlideTackle", 1, active);
        if (active.Reserve(cue)?.Clip != legacy || !gaps.RecordCallout(key, cue, active, match) ||
            gaps.RecordCallout(key, cue, active, match) || gaps.Entries.Count != 1 ||
            gaps.Next(key) is not { Position: "tackle", HasFallback: true } request || request.MatchId != match ||
            gaps.Next("other") != null)
            throw new InvalidDataException("One legacy body must remain playable and register one voice-specific callout gap.");
        if (gaps.Record(key, cue, true, match) || gaps.Complete(key, request.Position, legacy) ||
            gaps.Complete(request) || gaps.Entries.Count != 1)
            throw new InvalidDataException("Ordinary publication or a second encounter cleared a callout gap.");

        var folder = Directory.CreateTempSubdirectory("fm-callout-stock-");
        try
        {
            await CheckSharedPenalty(key, legacy, signature, folder.FullName, bytes);
            await CheckFirstSave(folder.FullName, key, match, legacy.Audio);
            var cache = new BaseVoiceCache(folder.FullName, TimeSpan.Zero);
            var written = 0;
            var spoken = 0;
            Task<(BaseVoiceLine Line, Recording Recording)> Prepare() =>
                AdaptiveRecordingCheck.PrepareAsync(cache, signature, gaps.Next(key).Value,
                    (job, _, _) =>
                    {
                        written++;
                        return Task.FromResult(AdaptiveLineWriter.Parse(job.Scene, job.Position,
                            """{"text":"{球员}漂亮的铲断！","direction":"干脆。","parameters":{}}"""));
                    }, (line, _) =>
                    {
                        spoken++;
                        if (line.Text != "漂亮的铲断！") throw new InvalidDataException("The name entered the body recording.");
                        if (spoken == 1) throw new VoiceServiceException(VoiceServiceFailure.TryAgain);
                        return Task.FromResult(bytes);
                    }, default, new[] { legacy.Text });
            cache.SetGeneralCapacity(1);
            try
            {
                await Prepare();
                throw new InvalidDataException("Capacity should prevent a request.");
            }
            catch (VoiceServiceException failure) when (failure.Failure == VoiceServiceFailure.Capacity) { }
            if (written != 0 || gaps.Next(key) == null) throw new InvalidDataException("Capacity failure lost pending demand.");
            cache.SetGeneralCapacity(100000);
            var (line, clip) = await Prepare();
            if (written != 1 || spoken != 2 || gaps.Complete("other", line.Position, clip) ||
                !gaps.Complete(key, line.Position, clip) || gaps.Entries.Count != 0)
                throw new InvalidDataException("The retry must fill only the matching voice's gap.");
            voices.PublishRecording(signature, line, clip);
            var current = voices.ForMatch(signature);
            var next = Event("EventPerfectSlideTackle", 2, current);
            next.FailedRecordings = new() { legacy.Name };
            if (current.Reserve(next)?.Subject != CalloutRole.Defender || gaps.RecordCallout(key, next, current, match) ||
                gaps.RecordCallout(key, Event("EventPerfectSlideTackle", 0, current), current, match) ||
                current.RecordingCount(line.Position) != 2 || active.RecordingCount(line.Position) != 1)
                throw new InvalidDataException("A fresh body must be playable immediately and stop further callout requests.");
            CheckRepetition(folder.FullName, key, clip);
            CheckSharedSave(key, match, clip.Audio);
            CheckSpentSave(folder.FullName, key, clip.Audio);
            CheckDedicatedSave(key, match, clip.Audio);
        }
        finally { folder.Delete(true); }
    }

    private static void CheckGoalDetails(string key, Guid match, Recording legacy)
    {
        foreach (var (code, team, id, eligible) in new[]
        {
            ("EventGoalScored", "Home", 1, true), ("EventGoalScored", "Home", 0, true),
            ("EventGoalScored", null, 2, false), ("EventOwnGoal", "Away", 2, false)
        })
        {
            var stock = new RecordingCatalog(new Random(0));
            stock.Add(CommentaryScene.GoAheadGoal, legacy);
            var requests = new MissingAudio();
            long? candidate = null;
            var engine = new MatchCommentary(reportDedicatedMissing: (cue, fallback) =>
            {
                requests.Record(key, cue, fallback, match);
                candidate = cue.DiagnosticId;
            });
            engine.Observe(new MatchSnapshot(18999, 1, 1, MatchMode.Highlights, Array.Empty<MatchSignal>()),
                0, false, stock.HasRecording);
            var goal = new MatchSnapshot(19000, 2, 1, MatchMode.Highlights,
                new[] { new MatchSignal(1, 19000, code, team: team, playerId: id) });
            var played = engine.ObserveAfterGoalDetails(goal, 1, false, stock.HasRecording).Next;
            if (played?.AudioPosition != "goaheadgoal" ||
                requests.Entries.Single() is not { Position: "goaheadgoal/late", HasFallback: true } request ||
                request.Callout != (eligible ? CalloutRole.Scorer : null) || eligible && candidate != played.DiagnosticId)
                throw new InvalidDataException($"Late lead repair: {code}, {team}, {id}, {played?.AudioPosition}, {requests.Next(key)}, {candidate}, {played?.DiagnosticId}.");
        }
        foreach (var (scene, position) in new[]
        {
            (CommentaryScene.QuickEqualiser, "quickequaliser"),
            (CommentaryScene.EarlyEqualiser, "earlyequaliser"),
            (CommentaryScene.MidFirstHalfEqualiser, "midfirsthalfequaliser"),
            (CommentaryScene.FirstHalfEqualiser, "firsthalfequaliser"),
            (CommentaryScene.SecondHalfEqualiser, "secondhalfequaliser"),
            (CommentaryScene.LateEqualiser, "lateequaliser"),
            (CommentaryScene.GoAheadGoal, "goaheadgoal"),
            (CommentaryScene.GoAheadGoal, "goaheadgoal/late"),
            (CommentaryScene.AggregateGoalContext, "aggregategoalcontext/level")
        })
        {
            var signal = new MatchSignal(1, 20000, "EventGoalScored", team: "Home", playerId: 1);
            if (CalloutActor.From(signal, scene) != null)
                throw new InvalidDataException("A score announcement alone cannot identify a scorer.");
            var cue = new CommentaryCue(CommentaryScene.Goal, signal.Code, signal.Clock, 1, position, true)
                { Actor = CalloutActor.From(signal, CommentaryScene.Goal), RecordingScene = scene };
            var own = new CommentaryCue(CommentaryScene.OwnGoal, "EventOwnGoal", signal.Clock, 1, position, true)
                { Actor = new CalloutActor(2, "Away", CalloutRole.OwnGoal, 1, "EventOwnGoal"), RecordingScene = scene };
            var catalog = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
            catalog.Add(scene, legacy, position);
            var gaps = new MissingAudio();
            if (catalog.Reserve(cue)?.Subject != null || gaps.RecordCallout(key, own, catalog, match) ||
                !gaps.RecordCallout(key, cue, catalog, match) || gaps.Next(key)?.Callout != CalloutRole.Scorer)
                throw new InvalidDataException("Only the confirmed scorer needs a new goal body at " + position);
            var dual = new Recording("dual", legacy.Audio, text: "进球了！", originalText: "{球员}进球了！");
            catalog.Add(scene, dual, position);
            cue.FailedRecordings = new() { legacy.Name };
            if (!gaps.Complete(key, position, dual) || catalog.Reserve(cue)?.Subject != CalloutRole.Scorer)
                throw new InvalidDataException("Missing scorer at " + position);
        }
    }

    private static void CheckShootout(string key, Guid match, WavePcm audio)
    {
        foreach (var (scene, target, role) in new[]
        {
            (CommentaryScene.ShootoutFirstAdvantage, "shootoutfirstadvantage/result-scored", CalloutRole.PenaltyTaker),
            (CommentaryScene.ShootoutLevel, "shootoutlevel/result-scored", CalloutRole.PenaltyTaker),
            (CommentaryScene.ShootoutReprieve, "shootoutreprieve/result-missed", CalloutRole.PenaltyTaker),
            (CommentaryScene.ShootoutReprieve, "shootoutreprieve/result-saved", CalloutRole.Keeper),
            (CommentaryScene.ShootoutFirstMiss, "shootoutfirstmiss/result-saved-keeper", CalloutRole.Keeper)
        })
        {
            var outcome = role == CalloutRole.Keeper ? CommentaryScene.PenaltySave :
                scene == CommentaryScene.ShootoutReprieve ? CommentaryScene.ShootoutMissed : CommentaryScene.ShootoutScored;
            var cue = new CommentaryCue(outcome, "shootout", 30011, 1, target, true)
                { ShootoutKick = 1, RecordingScene = scene, Actor = new CalloutActor(1, "Home", role, 1, "shootout") };
            var stock = new RecordingCatalog(new Random(0));
            var requests = new MissingAudio();
            if (!requests.RecordCallout(key, cue, stock, match) || requests.Next(key)?.Callout != role)
                throw new InvalidDataException("Missing shootout body request at " + target);
            var dual = new Recording("dual", audio, text: "关键一罚！", originalText: "{球员}关键一罚！");
            stock.Add(scene, dual, target);
            if (!requests.Complete(key, target, dual) || stock.Reserve(cue)?.Subject != role)
                throw new InvalidDataException("Wrong shootout subject at " + target);
            foreach (var result in new[] { "scored", "missed", "saved" })
                if (new RecordingSelection(dual, "shootoutmatchpoint/result-" + result)
                    { Scene = CommentaryScene.ShootoutMatchPoint }.Subject != null)
                    throw new InvalidDataException("A match point describes the next kick.");
        }
        const string position = "shootoutmatchpoint/result-scored";
        var previous = new CommentaryCue(CommentaryScene.ShootoutScored, "EventShootoutScored", 30011, 1, position, true)
        {
            ShootoutKick = 8, RecordingScene = CommentaryScene.ShootoutMatchPoint,
            Actor = new CalloutActor(1, "Home", CalloutRole.PenaltyTaker, 10, "EventShootoutScored")
        };
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(CommentaryScene.ShootoutMatchPoint, new Recording("old.wav", audio, text: "下一罚可能决定胜负。"), position);
        var gaps = new MissingAudio();
        if (gaps.RecordCallout(key, previous, catalog, match) || gaps.Entries.Count != 0)
            throw new InvalidDataException("A match-point announcement must not request the previous kicker's callout.");
        if (!gaps.Record(key, previous, matchId: match) || gaps.Entries.Single().Callout != null)
            throw new InvalidDataException("Missing match-point audio must remain an ordinary request.");
        var current = new CommentaryCue(CommentaryScene.ShootoutDecidingKick, "EventScoreToWin", 30015, 2)
        {
            ShootoutKick = 9, Actor = new CalloutActor(2, "Away", CalloutRole.PenaltyTaker, 11, "EventScoreToWin")
        };
        if (!gaps.RecordCallout(key, current, catalog, match) ||
            !gaps.Entries.Any(entry => entry.Callout == CalloutRole.PenaltyTaker))
            throw new InvalidDataException("A confirmed deciding kick must still allow callout preparation.");
    }

    private static async Task CheckFirstSave(string folder, string key, Guid match, WavePcm audio)
    {
        const string old = "shootoutfirstmiss/result-saved";
        const string current = "shootoutfirstmiss/result-saved-keeper";
        var stock = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        stock.Add(CommentaryScene.ShootoutFirstMiss,
            new Recording("old", audio, text: "罚丢了！", originalText: "{球员}罚丢了！"), old);
        var log = new PlaybackLog(Path.Combine(folder, "save.log"), _ => { }, wholeMatches: true);
        var diagnostics = new MatchDiagnostics(log, match);
        var gaps = new MissingAudio();
        var keeper = new Recording("new", audio, text: "扑出来了！", originalText: "{球员}扑出来了！");
        long original = 0;
        foreach (var ready in new[] { false, true })
        {
            var engine = new MatchCommentary(reportDedicatedMissing: (cue, fallback) =>
                gaps.Record(key, cue, fallback, match, diagnostics: diagnostics, now: 1));
            engine.Observe(new MatchSnapshot(30000, 1, 1, MatchMode.Idle,
                new[] { new MatchSignal(1, 30000, "EventAnnouncePenalties") }), 0, false, stock.HasRecording);
            var frame = new MatchSnapshot(30002, 1, 1, MatchMode.Idle,
                new[] { new MatchSignal(2, 30002, "EventSavesPenalty", team: "Away", playerId: 3) });
            var save = engine.Observe(frame, 1, false, stock.HasRecording).Next ??
                engine.Observe(frame, 1.3, false, stock.HasRecording).Next;
            if (save?.Actor is not { Role: CalloutRole.Keeper, Id: 3 } ||
                save.AudioPosition != (ready ? current : old) ||
                stock.Reserve(save)?.Subject != (ready ? CalloutRole.Keeper : null) ||
                gaps.RecordCallout(key, save, stock, match) || ready && gaps.Entries.Count != 0)
                throw new InvalidDataException("Keep the old first miss unnamed until the keeper body is ready.");
            if (ready) continue;
            original = save.DiagnosticId;
            if (gaps.Entries.Single() is not { Position: current, HasFallback: true, Callout: CalloutRole.Keeper } ||
                diagnostics.RepairCue(current) != original || gaps.Complete(key, old, stock.Reserve(save).Clip))
                throw new InvalidDataException("The keeper's repair must refer to the actual first-save cue.");
            diagnostics.Repair(1.5, current, "开始");
            diagnostics.Repair(2, current, "失败", failure: "retry");
            diagnostics.Repair(2.5, current, "开始");
            if (!gaps.Complete(key, current, keeper)) throw new InvalidDataException("Missing keeper repair.");
            diagnostics.Repair(3, current, "完成", keeper);
            stock.Add(CommentaryScene.ShootoutFirstMiss, keeper, current);
        }
        log.FinishMatch(match, 4, true, "完成");
        var repairs = MatchLogReplay.Read(await log.ExportAsync(folder)).Evidence(match).Where(e => e.Kind == "repair").ToArray();
        if (!repairs.Select(e => e.Data.String("stage")).SequenceEqual(new[] { "触发", "登记", "开始", "失败", "开始", "完成" }) ||
            repairs.Any(e => e.Data.GetProperty("cue").GetInt64() != original))
            throw new InvalidDataException("First save repair history must stay with one candidate.");
    }

    private static void CheckRepetition(string folder, string key, Recording body)
    {
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(CommentaryScene.Tackle, body);
        var roster = new[] { new MatchPlayer(1, "Home", "小林"), new MatchPlayer(2, "Home", "小王") };
        var policy = new CalloutPolicy();
        var repetition = new PlaybackRepetition();
        var gaps = new MissingAudio();
        var match = Guid.NewGuid();
        var plays = 0;
        RecordingSelection Play(int id, bool expectName)
        {
            var cue = Event("EventPerfectSlideTackle", id, catalog);
            var selection = catalog.Reserve(cue);
            var now = ++plays;
            var pick = policy.Choose(match, cue, selection, roster,
                player => new Recording(player.Name, body.Audio), PromptSettings.Defaults.球员点名, now);
            if (pick.Name?.Name != (expectName ? roster[id - 1].Name : null) ||
                gaps.RecordCallout(key, cue, catalog, match))
                throw new InvalidDataException("Changing the player or waiting on the interval must not request more bodies.");
            if (expectName) policy.NameAudible(pick, now);
            repetition.Played(selection, cue.Scene);
            return selection;
        }
        var first = Play(1, true);
        Play(2, true);
        var next = Event("EventPerfectSlideTackle", 2, catalog);
        if (repetition.SentenceCount(first.Speech) != 2 ||
            repetition.Reserve(new RecentCommentary(), catalog, next, 3, 2, out _, out var shortage) != null ||
            shortage != first.Position || repetition.PlanCurrent(catalog, 2).Length != 1 ||
            repetition.Reserve(new RecentCommentary(), catalog, next, 3, 3, out _, out _) == null)
            throw new InvalidDataException("Two names must share one body limit and respect a custom limit.");
        Play(2, false);
        if (repetition.SentenceCount(first.Speech) != 3)
            throw new InvalidDataException("An unnamed use must count against the same sentence.");
        for (var i = 1; i < 6; i++)
        {
            match = Guid.NewGuid();
            repetition.BeginMatch();
            Play(i % 2 + 1, true);
        }
        repetition.MarkRotated(key);
        var store = new RepetitionStore(folder);
        store.Write(key, repetition.Export());
        repetition = new PlaybackRepetition();
        repetition.Restore(store.Read(key));
        if (repetition.SentenceRotations(1).Length != 1 || repetition.CanRotate(key, 1))
            throw new InvalidDataException("The six-match threshold and rotation gap must survive restart.");
        repetition.BeginMatch();
        repetition.Played("other", "different.wav");
        if (!repetition.CanRotate(key, 1) || repetition.CanRotate(key, 2) ||
            repetition.SentenceRotations(1).Length != 1 || repetition.SentenceRotations(0.8).Length != 1)
            throw new InvalidDataException("A skipped match must preserve a qualified body.");
    }

    private static void CheckSpentSave(string folder, string key, WavePcm audio)
    {
        var stock = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        var scene = CommentaryScene.TippedSave;
        var dual = new Recording("dual", audio, text: "托出去了！", originalText: "{球员}托出去了！");
        stock.Add(scene, dual);
        stock.Add(scene, new Recording("old", audio, text: "球出界了。"));
        stock.Add(scene, new Recording("older", audio, text: "化险为夷。"));
        stock.Add(CommentaryScene.ShotSaved, new Recording("plain", audio, text: "漂亮！"), RecordingCatalog.GeneralSavePosition);
        var history = new PlaybackRepetition();
        RecordingSelection Pick(int index, out string shortage, bool ready = true, int limit = 2)
        {
            var cue = new CommentaryCue(scene, "EventGoalkeeperTippedWide", index, index)
            {
                SignalIndex = index, Actor = new CalloutActor(index, "Home", CalloutRole.Keeper, index, "EventGoalkeeperTippedWide")
            };
            return history.Reserve(new RecentCommentary(), stock, cue, index, limit, out _, out shortage,
                body => ready && body.Subject == CalloutRole.Keeper);
        }
        Pick(33, out var notReady, false);
        foreach (var index in new[] { 34, 46 })
        {
            var picked = Pick(index, out var early);
            if (picked?.Clip != dual || early != null) throw new InvalidDataException("Use the existing save twice.");
            history.Played(picked);
        }
        Pick(53, out var higherLimit, limit: 3);
        if (notReady != null || higherLimit != null || history.PlanCurrent(stock, 2).Length != 0)
            throw new InvalidDataException("No eligible callout shortage yet.");
        if (Pick(67, out var position) is not { Subject: null } || position != "tippedsave")
            throw new InvalidDataException("A legacy save must still play and report spent callout stock.");
        Pick(67, out var duplicate);
        Pick(212, out _, false);
        if (duplicate != null || history.PlanCurrent(stock, 2).Single() is not
            { Position: "tippedsave", Scene: CommentaryScene.TippedSave, Remaining: 1, AverageRepeats: 2 })
            throw new InvalidDataException("Two distinct opportunities need one additional save.");
        var store = new RepetitionStore(folder);
        store.Write(key, history.Export());
        var restored = new PlaybackRepetition();
        restored.Restore(store.Read(key));
        stock.Add(scene, new Recording("plain-later", audio, text: "球被扑出。"));
        stock.Add(scene, new Recording("reserve", audio, text: "飞身一扑！", originalText: "{球员}飞身一扑！"));
        stock.Add(scene, new Recording("replacement", audio, adaptive: true, supersededStarter: "reserve", text: "过关。"));
        if (restored.PlanCurrent(stock, 2).Single().Remaining != 1 || history.Snapshot().PlanCurrent(stock, 2).Single().Remaining != 1)
            throw new InvalidDataException("Legacy and standby recordings must not clear restored callout demand.");
        var queued = stock.Snapshot();
        var fresh = new Recording("fresh", audio, text: "单掌一托！", originalText: "{球员}单掌一托！");
        stock.Add(scene, fresh);
        if (restored.PlanCurrent(stock, 2).Length != 0 || history.PlanCurrent(stock, 2).Length != 0 ||
            Pick(220, out var filled)?.Clip != fresh || filled != null)
            throw new InvalidDataException("A new save must cover the existing demand and be preferred immediately.");
        var waiting = new CommentaryCue(scene, "EventGoalkeeperTippedWide", 219, 219)
            { Actor = new CalloutActor(3, "Away", CalloutRole.Keeper, 219, "EventGoalkeeperTippedWide") };
        if (history.Reserve(new RecentCommentary(), queued, waiting, 219, 2, out _, out var stale,
                currentStock: stock)?.Clip == fresh || stale != null)
            throw new InvalidDataException("A queued save must keep its original audio without reopening a filled request.");
        history.Played(new RecordingSelection(fresh, position));
        history.Played(new RecordingSelection(fresh, position));
        if (history.Reserve(new RecentCommentary(), stock, waiting, 220, 2, out _, out var replay, replay: true) == null ||
            replay != null || history.PlanCurrent(stock, 2).Length != 0)
            throw new InvalidDataException("A replay must not request another callout.");
        stock.Add(CommentaryScene.ShotSaved, new Recording("shared", audio, text: "扑救成功！",
            originalText: "{球员}扑救成功！"), RecordingCatalog.GeneralSavePosition);
        if (Pick(221, out var specific)?.Position != position || specific != position)
            throw new InvalidDataException("A shared save cannot displace a specific result or hide its callout shortage.");
        var exhausted = new CommentaryCue(scene, "EventGoalkeeperTippedWide", 221, 221)
            { SignalIndex = 221, Actor = waiting.Actor };
        if (history.RegisterUnserved(exhausted, RecordingCatalog.GeneralSavePosition,
                stock.SentenceKeys(RecordingCatalog.GeneralSavePosition)))
            throw new InvalidDataException("One event cannot register another shortage on its fallback position.");
    }

    private static void CheckDedicatedSave(string key, Guid match, WavePcm audio)
    {
        foreach (var (spentDual, spentOld) in new[] { (false, false), (true, false), (true, true) })
        foreach (var ready in new[] { false, true })
        {
            var stock = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
            var tipBody = new Recording("tip", audio, text: "托出横梁！");
            var dual = new Recording("dual", audio, text: "扑了出来！", originalText: "{球员}扑了出来！");
            var plain = new Recording("plain", audio, text: "好球！");
            stock.Add(CommentaryScene.TippedSave, tipBody);
            stock.Add(CommentaryScene.ShotSaved, dual, RecordingCatalog.GeneralSavePosition);
            stock.Add(CommentaryScene.ShotSaved, plain, RecordingCatalog.GeneralSavePosition);
            var cue = Event("EventGoalkeeperTippedWide", 1, stock);
            var history = new PlaybackRepetition();
            for (var i = 0; i < 2; i++)
            {
                history.Played(new RecordingSelection(tipBody, "tippedsave"));
                if (i == 0 || spentDual) history.Played(new RecordingSelection(dual, RecordingCatalog.GeneralSavePosition));
                if (spentOld) history.Played(new RecordingSelection(plain, RecordingCatalog.GeneralSavePosition));
            }
            var gaps = new MissingAudio();
            var selected = history.Reserve(new RecentCommentary(), stock, cue, 2, 2, out _, out var extra,
                body => ready && body.Subject == CalloutRole.Keeper);
            gaps.RecordCallout(key, cue, stock, match, selection: selected, shortagePosition: extra);
            if (history.SentenceCount(selected.Speech) >= 2)
                history.RegisterUnserved(cue, selected.Position, stock.SentenceKeys(selected.Position), selected.Scene);
            if (!spentOld && selected.Clip != (spentDual || !ready ? plain : dual) ||
                gaps.Entries.Count + history.PlanCurrent(stock, 2).Length != (spentDual ? 1 : 0))
                throw new InvalidDataException($"Shared fallback: ready={ready}, spentDual={spentDual}, spentOld={spentOld}, extra={extra}.");
        }
        foreach (var (dedicated, spentOld) in new[] { (true, false), (false, false), (false, true) })
        {
            var stock = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
            var shared = new Recording("shared", audio, text: "扑了出来！", originalText: "{球员}扑了出来！");
            stock.Add(CommentaryScene.ShotSaved, shared, RecordingCatalog.GeneralSavePosition);
            var old = new Recording("old", audio, text: "好球！");
            stock.Add(CommentaryScene.ShotSaved, old, RecordingCatalog.GeneralSavePosition);
            if (dedicated) stock.Add(CommentaryScene.TippedSave, new Recording("tip", audio, text: "托出横梁！"));
            var gaps = new MissingAudio();
            var engine = new MatchCommentary(reportDedicatedMissing: (cue, fallback) => gaps.Record(key, cue, fallback, match));
            var frame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(10, 500, "EventGoalkeeperTippedWide", team: "Home", playerId: 1) });
            var cue = engine.Observe(frame, 1, false, stock.HasRecording).Next ??
                engine.Observe(frame, 1.8, false, stock.HasRecording).Next;
            var history = new PlaybackRepetition();
            history.Played(new RecordingSelection(shared, RecordingCatalog.GeneralSavePosition));
            history.Played(new RecordingSelection(shared, RecordingCatalog.GeneralSavePosition));
            if (spentOld)
            {
                history.Played(new RecordingSelection(old, RecordingCatalog.GeneralSavePosition));
                history.Played(new RecordingSelection(old, RecordingCatalog.GeneralSavePosition));
            }
            var selected = history.Reserve(new RecentCommentary(), stock, cue, 2, 2, out _, out var extra);
            gaps.RecordCallout(key, cue, stock, match, selection: selected, shortagePosition: extra);
            if (history.SentenceCount(selected.Speech) >= 2)
                history.RegisterUnserved(cue, selected.Position, stock.SentenceKeys(selected.Position), selected.Scene);
            if (!spentOld && selected.Clip.Name != (dedicated ? "tip" : "old") || extra != null || history.PlanCurrent(stock, 2).Length != 0 ||
                gaps.Entries.Count != 1 || gaps.Next(key) is not { Position: "tippedsave", Callout: CalloutRole.Keeper })
                throw new InvalidDataException($"Expected one dedicated keeper request, legacy tip present={dedicated}, extra={extra}.");
        }
        var available = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        var used = new Recording("tip", audio, text: "托出去了！", originalText: "{球员}托出去了！");
        available.Add(CommentaryScene.TippedSave, used);
        available.Add(CommentaryScene.ShotSaved, new Recording("unused", audio, text: "救下来了！",
            originalText: "{球员}救下来了！"), RecordingCatalog.GeneralSavePosition);
        var tip = Event("EventGoalkeeperTippedWide", 1, available);
        var counted = new PlaybackRepetition();
        counted.Played(new RecordingSelection(used, "tippedsave"));
        if (counted.Reserve(new RecentCommentary(), available, tip, 2, 1, out _, out var shortage)?.Clip.Name != "unused" ||
            shortage != null || counted.PlanCurrent(available, 1).Length != 0)
            throw new InvalidDataException("An available shared callout was selected but a shortage was still registered.");
    }

    private static void CheckSharedSave(string key, Guid match, WavePcm audio)
    {
        var catalog = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
        var old = new Recording("plain.wav", audio, text: "救下来了！");
        catalog.Add(CommentaryScene.ShotSaved, old, RecordingCatalog.GeneralSavePosition);
        var cue = Event("EventGreatSaveHeldWindy", 1, catalog);
        var gaps = new MissingAudio();
        if (!gaps.Record(key, cue, true, match) || gaps.RecordCallout(key, cue, catalog, match) ||
            gaps.Entries.Single().Callout != CalloutRole.Keeper || gaps.Complete(key, "greatsave", old))
            throw new InvalidDataException("Dedicated and callout requests should merge without being cleared by legacy clips.");
        var eligible = new Recording("dual.wav", audio, text: "扑出了射门！", originalText: "{球员}扑出了射门！");
        catalog.Add(CommentaryScene.ShotSaved, eligible, RecordingCatalog.GeneralSavePosition);
        var fresh = new MissingAudio();
        if (fresh.RecordCallout(key, cue, catalog, match) || fresh.Entries.Count != 0)
            throw new InvalidDataException("An eligible shared save body should not start a separate request.");
        var history = new PlaybackRepetition();
        for (var i = 0; i < 4; i++)
        {
            var picked = history.Reserve(new RecentCommentary(), catalog, cue, i, 2, out _, out _);
            history.Played(picked, cue.Scene);
        }
        var nextSave = new CommentaryCue(cue.Scene, cue.Source, 600, 5) { Actor = cue.Actor, SignalIndex = 11 };
        if (history.Reserve(new RecentCommentary(), catalog, nextSave, 5, 2, out _, out var position) == null ||
            position != RecordingCatalog.GeneralSavePosition || fresh.RecordCallout(key, cue, catalog, match))
            throw new InvalidDataException("Keep playing important saves and use normal sentence shortage handling.");
    }
}
