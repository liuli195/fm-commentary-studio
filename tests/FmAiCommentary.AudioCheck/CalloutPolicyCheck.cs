using System;
using System.IO;
using System.Linq;
using FmAiCommentary;

internal static class CalloutPolicyCheck
{
    private static readonly MatchPlayer[] Roster = { new(1, "Home", "小林"), new(2, "Home", "小王"), new(3, "Away", "小林") };
    private static readonly Guid Match = Guid.NewGuid();
    private static readonly Recording Name = new("name", null);
    private static RecordingSelection Body(CommentaryScene scene) =>
        new(new Recording("body", null, text: "现场！", originalText: "{球员}现场！"), RecordingCatalog.DefaultPosition(scene)) { Scene = scene };

    private static CalloutDecision Choose(CommentaryCue cue, CommentaryScene? body = null) =>
        new CalloutPolicy().Choose(Match, cue ?? throw new InvalidDataException("Missing cue."), Body(body ?? cue.Scene), Roster,
            _ => Name, PromptSettings.Defaults.球员点名, 0);

    private static MatchSignal Signal(string code, int id = 1, int index = 1, int clock = 400) =>
        MatchReplaySignal.From(new MatchSignal(index, clock, code, team: id == 3 ? "Away" : "Home", playerId: id)).ToSignal();

    private static CommentaryCue Play(params MatchSignal[] signals)
    {
        var frame = new MatchSnapshot(signals.Last().Clock, 0, 0, MatchMode.Highlights, signals);
        var engine = new MatchCommentary();
        return engine.Observe(frame, 1, false, _ => true).Next ?? engine.Observe(frame, 1.8, false, _ => true).Next;
    }

    internal static void Run()
    {
        CheckGoals();
        CheckShootout();
        CheckInterval();
        CheckSavePreference();
        CheckSaveRetry();
        CheckConflictingShooters();
        foreach (var participants in new[] { new[] { 1, 3 }, new[] { 1, 2 }, new[] { 99 }, new[] { 3 }, Array.Empty<int>() })
        {
            var id = MatchPlayer.EventPlayerId("Home", participants, Roster);
            if (Choose(Play(Signal("EventSentOff", id))).Name != null)
                throw new InvalidDataException("An ambiguous or opposing red-card participant was named.");
        }
        if (MatchPlayer.EventPlayerId("Home", new[] { 0, 1, 1 }, Roster) != 1)
            throw new InvalidDataException("Repeated player IDs refer to one participant.");
        var miss = Play(Signal("EventMissedEasyChanceClose", 1, 1, 22100));
        if (miss?.Scene != CommentaryScene.LateBigMiss || Choose(miss).Name != Name)
            throw new InvalidDataException("A late missed chance lost its shooter.");
        var cue = Play(Signal("EventRunPastOpponent"));
        var pick = Choose(cue);
        if (pick.Name != Name || pick.Actor is not { Id: 1, Team: "Home", Role: CalloutRole.Attacker, Index: 1 })
            throw new InvalidDataException("A confirmed dribble lost the attacking player on replay.");

        foreach (var (role, events) in new[]
        {
            (CalloutRole.Attacker, new[] { "EventRunPastOpponentWithPace", "EventCreateSpaceWithSkillMove", "EventCleanThrough", "EventGoRoundKeeper" }),
            (CalloutRole.Defender, new[] { "EventPerfectSlideTackle", "EventGoodIntercept", "EventClearedOffLine", "EventBlockedOnLine", "EventBlockShot" }),
            (CalloutRole.Keeper, new[] { "EventGoalkeeperHeld", "EventGoalkeeperTippedWide", "EventGoalkeeperParry", "EventGreatSaveHeldWindy",
                "EventGoalkeeperStrugglesToMakeSave", "EventGoalieSpillsBall", "EventGoalkeeperGivesBallAway", "EventSavesPenalty" }),
            (CalloutRole.Shooter, new[] { "EventShotWide", "EventShotOver", "EventShotJustWide", "EventShotJustOver", "EventShotWellWide",
                "EventIntoSideNetting", "EventShotHitsBar", "EventHeaderClipsPost", "EventShotDeflectedWide", "EventMissedEasyChanceClose" }),
            (CalloutRole.SentOff, new[] { "EventSentOff", "EventSecondYellowCard" }),
            (CalloutRole.PenaltyTaker, new[] { "EventTakePenalty", "EventPenaltyHitsBar" })
        })
            foreach (var code in events)
            {
                var action = Play(Signal(code));
                if (action == null || Choose(action) is not { Name: not null, Actor: { Id: 1 } subject } || subject.Role != role)
                    throw new InvalidDataException($"Missing event subject: {code}, {action?.Scene}.");
            }
        foreach (var code in new[] { "EventTackle", "EventIntercept", "EventPassMediumForward", "EventWait", "EventOneTwoPass",
                     "EventYellowCard", "EventVarDecisionRefIsConsultingWithTheVar", "EventRestartPenalty", "EventTeamKeepPossession" })
            if (Play(Signal(code)) is { } ordinary && Choose(ordinary).Name != null)
                throw new InvalidDataException("An ordinary action gained a name: " + code);

        foreach (var code in new[] { "EventShotMadeSure", "EventShotHope", "EventShotHopeLeftFoot",
            "EventShotHalfVolleyRightFoot", "EventShotHalfVolleyLeftFoot", "EventShotFromAngleHalfVolley",
            "EventShotFromAngleBanana", "EventShotFromAngleChip", "EventShotChip", "EventShotChipGoalie" })
        {
            foreach (var id in new[] { 0, 2 })
            {
                var block = Play(Signal("EventDefaultShot", 1, 150), Signal("EventLooseBallInArea", 1, 154),
                    Signal(code, id, 155), Signal("EventSilentHalfChance", 1, 156), Signal("EventBlockShot", 3, 157));
                var selection = Choose(block, CommentaryScene.ShotBlockedSequence);
                if (block.ShotAttempt != (155, 400) || (id == 0 ? selection.Name != null :
                    selection.Name == null || selection.Actor?.Id != id))
                    throw new InvalidDataException($"A rebound from {code} cannot borrow the earlier shooter or chance participant.");
            }
        }

        foreach (var code in new[] { "EventDefaultShot", "EventShotFromDistanceBanana", "EventShotHeader", "EventShotVolley", "EventShotHalfVolley" })
        {
            var shot = Signal(code);
            var block = Play(shot, Signal("EventBlockShot", 3, 2, 404));
            if (Play(shot) != null || Choose(block) is not { Actor: { Id: 1, Role: CalloutRole.Shooter }, Name: not null } ||
                Choose(block, CommentaryScene.BlockedShot) is not { Actor: { Id: 3, Role: CalloutRole.Defender }, Name: not null })
                throw new InvalidDataException("A block must follow the selected recording's subject: " + code);
            var save = Play(shot, Signal("EventGoalkeeperHeld", 3, 2, 404));
            if (Choose(save) is not { Actor: { Id: 3, Role: CalloutRole.Keeper }, Name: not null } ||
                Choose(Play(shot, Signal("EventGoalkeeperHeld", 1, 2, 404))).Name != null ||
                Choose(Play(shot, Signal("EventGoalkeeperHeld", 0, 2, 404))).Name != null ||
                Choose(Play(shot, Signal("EventBlockShot", 2, 2, 404)), CommentaryScene.BlockedShot).Name != null ||
                Choose(Play(shot, Signal("EventBlockShot", 2, 2, 404))).Name != null)
                throw new InvalidDataException("Do not guess the keeper or a same-side block.");
        }
    }
    private static void CheckConflictingShooters()
    {
        var audio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 60 }), 24000)));
        var name = new Recording("name", audio, text: "小王");
        var clip = new Recording("body", audio, text: "顶高了！", originalText: "{球员}顶高了！");
        var result = Signal("EventShotWellOverHeader", 2, 98, 401);
        foreach (var (attempt, named) in new (MatchSignal?, bool)[]
        {
            (Signal("EventShotHeader", 1, 97), false),
            (new MatchSignal(97, 400, "EventShotHeader", team: "Away", playerId: 2), false),
            (Signal("EventShotHeader", 2, 97), true),
            (null, true),
        })
        {
            var cue = attempt is { } shot ? Play(shot, result) : Play(result);
            var body = new RecordingSelection(clip, RecordingCatalog.DefaultPosition(cue.Scene)) { Scene = cue.Scene };
            var decision = new CalloutPolicy().Choose(Match, cue, body, Roster, _ => name, PromptSettings.Defaults.球员点名, 0);
            var playback = new FixedPlayback(body, decision);
            if (playback.NameSample.HasValue != named || !playback.BodySample.HasValue ||
                !attempt.HasValue && cue.Shooter.HasValue)
                throw new InvalidDataException($"The result must use only an uncontested shooter, attempt {attempt?.Team}/{attempt?.PlayerId}.");
        }
    }

    private static void CheckSavePreference()
    {
        var cue = Play(Signal("EventGoalkeeperHeld"));
        var catalog = new RecordingCatalog(new Random(1), shareStarterRecordings: true);
        var dual = Body(CommentaryScene.ShotSaved) with { Position = RecordingCatalog.GeneralSavePosition };
        var old = new Recording("old", null, text: "门将稳稳抱住。");
        catalog.Add(dual.Scene.Value, dual.Clip, dual.Position);
        catalog.Add(dual.Scene.Value, old, dual.Position);
        var recent = new RecentCommentary();
        var repetition = new PlaybackRepetition();
        for (var i = 0; i < 5; i++)
        {
            repetition.BeginMatch();
            repetition.Played(dual);
        }
        var policy = new CalloutPolicy();
        var settings = PromptSettings.Defaults.球员点名;
        CalloutDecision Decide(RecordingSelection body, double now, bool ready) =>
            policy.Choose(Match, cue, body, Roster, _ => ready ? Name : null, settings, now);
        Recording Pick(double now, bool ready = true) =>
            repetition.Reserve(recent, catalog, cue, now, 2, out _, out _,
                body => Decide(body, now, ready).Name != null)?.Clip;

        policy.NameAudible(Decide(dual, 1, true), 1);
        if (Pick(5.99) != old || Pick(6, false) != old || Pick(6) != dual.Clip || repetition.SentenceCount(dual.Speech) != 1)
            throw new InvalidDataException("A shared save needs a ready same-voice name and a completed interval before preference.");
        recent.MarkStarted(dual, "小林！现场！");
        if (Pick(7) != old) throw new InvalidDataException("Callout preference repeated an adjacent body.");
        recent.Clear();
        cue.FailedRecordings = new() { dual.Clip.Name };
        if (Pick(8) != old) throw new InvalidDataException("A failed recording was selected again.");
        cue.FailedRecordings = null;
        repetition.Played(dual);
        if (repetition.SentenceExposure(dual.Speech) != 5 || Pick(10) != old) throw new InvalidDataException("A callout exceeded the sentence limit.");
        var legacy = new RecordingSelection(old, dual.Position);
        repetition.Played(legacy);
        repetition.Played(legacy);
        repetition.Played(dual);
        if (Pick(11) != old) throw new InvalidDataException("A required save must retain the least-played fallback after exhaustion.");
        var specific = new Recording("specific", null, text: "稳稳拿住。");
        catalog.Add(cue.Scene, specific, cue.AudioPosition);
        if (Pick(12) != specific) throw new InvalidDataException("A shared callout displaced the specific save result.");
    }

    private static void CheckSaveRetry()
    {
        var cue = Play(Signal("EventGoalkeeperHeld"));
        var catalog = new RecordingCatalog(new Random(1), shareStarterRecordings: true);
        var old = new Recording("starter", null, text: "门将稳稳抱住。");
        var replacement = new Recording("new", null, adaptive: true, supersededStarter: old.Name,
            text: "接住了！", originalText: "{球员}接住了！");
        const string position = RecordingCatalog.GeneralSavePosition;
        catalog.Add(CommentaryScene.ShotSaved, old, position);
        catalog.Add(CommentaryScene.ShotSaved, replacement, position);
        var recent = new RecentCommentary();
        var repetition = new PlaybackRepetition();
        Recording Pick() => repetition.Reserve(recent, catalog, cue, 1, 2, out _, out _,
            body => body.Subject == CalloutRole.Keeper)?.Clip;
        if (Pick() != replacement) throw new InvalidDataException("A standby starter displaced a ready replacement.");
        cue.FailedRecordings = new() { replacement.Name };
        if (!catalog.HasRetryRecording(cue) || Pick() != old)
            throw new InvalidDataException("A failed callout replacement left a usable standby silent.");
        recent.MarkStarted(new RecordingSelection(old, position));
        if (Pick() != null) throw new InvalidDataException("Retry repeated the adjacent standby.");
        recent.Clear();
        var ordinary = new Recording("other", null, text: "稳稳接住。");
        catalog.Add(CommentaryScene.ShotSaved, ordinary, position);
        recent.MarkStarted(new RecordingSelection(ordinary, position));
        if (Pick() != null) throw new InvalidDataException("An adjacent repeat alone activated the standby.");
        cue.FailedRecordings.Add(ordinary.Name);
        if (Pick() != old) throw new InvalidDataException("The last available starter was not recovered.");
        cue.FailedRecordings.Add(old.Name);
        if (catalog.HasRetryRecording(cue) || Pick() != null)
            throw new InvalidDataException("A failed standby was retried.");
    }

    private static void CheckGoals()
    {
        foreach (var (buildUp, goal, scene) in new[]
        {
            ("EventWait", "EventGoalScored", CommentaryScene.Goal),
            ("EventDefaultShot", "EventGoalScored", CommentaryScene.ShotGoalSequence),
            ("EventCrossToPlayer", "EventGoalScored", CommentaryScene.CrossGoal),
            ("EventGreatThroughBall", "EventGoalScored", CommentaryScene.ThroughBallGoal),
            ("EventLongBallForward", "EventGoalScored", CommentaryScene.LongPassGoal),
            ("EventGoalkeeperParry", "EventGoalScored", CommentaryScene.ReboundGoal),
            // 射手与进球者不同，保留进球者姓名，不借用先前的凌空动作。
            ("EventShotVolley", "EventGoalScored", CommentaryScene.ShotGoalSequence),
            ("EventDefaultShot", "EventHeaderDistanceGoal", CommentaryScene.HeaderGoal),
            ("EventDefaultShot", "EventShotDistanceGoal", CommentaryScene.LongRangeGoal),
            ("EventDefaultShot", "EventCounterAttackGoal", CommentaryScene.CounterAttackGoal),
            ("EventDefaultShot", "EventGreatSoloGoal", CommentaryScene.SoloRunGoal),
            ("EventTakePenalty", "EventScoredPenalty", CommentaryScene.PenaltyGoal),
            ("EventDefaultShot", "EventOwnGoal", CommentaryScene.OwnGoal),
        })
        {
            var own = scene == CommentaryScene.OwnGoal;
            var id = own ? 3 : 2;
            var engine = new MatchCommentary();
            engine.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
                new[] { Signal(buildUp, 1, 1, 14000) }), 0, false, _ => true);
            var frame = new MatchSnapshot(14004, 1, 0, MatchMode.Highlights, new[] { Signal(goal, id, 2, 14004) });
            var cue = engine.ObserveAfterGoalDetails(frame, 1, false, _ => true).Next;
            if (cue?.Scene != scene || Choose(cue) is not { Name: not null, Actor: { } actor } ||
                actor.Id != id || actor.Role != (own ? CalloutRole.OwnGoal : CalloutRole.Scorer))
                throw new InvalidDataException($"Goal event must own its identity: {buildUp}, {goal}, {cue?.Scene}.");
            if (own && Choose(cue, CommentaryScene.Goal).Name != null)
                throw new InvalidDataException("A generic scoring script cannot name an own-goal player.");
            var replay = engine.Observe(new MatchSnapshot(14004, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>()), 2, false, _ => true).Next;
            if (replay != null && Choose(replay, scene).Name != null) throw new InvalidDataException("Goal replay was named.");
        }
        foreach (var (code, id) in new[] { ("EventGoalScored", 0), ("EventOwnGoal", 1) })
        {
            var frame = new MatchSnapshot(404, 1, 0, MatchMode.Highlights, new[] { Signal("EventDefaultShot"), Signal(code, id, 2, 404) });
            var cue = new MatchCommentary().ObserveAfterGoalDetails(frame, 0, false, _ => true).Next;
            if (Choose(cue).Name != null) throw new InvalidDataException("An unknown scorer or wrong own-goal team received a callout.");
        }
    }

    private static void CheckShootout()
    {
        foreach (var shootout in new[] { false, true })
        foreach (var keeper in new[] { 2, 3 })
        {
            var engine = new MatchCommentary();
            var clock = shootout ? 30000 : 400;
            var mode = shootout ? MatchMode.Idle : MatchMode.Highlights;
            if (shootout)
                engine.Observe(new MatchSnapshot(clock, 1, 1, mode, new[] { Signal("EventAnnouncePenalties", 0, 1, clock) }), 0, false, _ => true);
            engine.Observe(new MatchSnapshot(clock + 1, 1, 1, mode, new[] { Signal("EventTakePenalty", 1, 2, clock + 1) }), 1, false, _ => true);
            var result = new MatchSnapshot(clock + 4, 1, 1, mode, new[] { Signal("EventSavesPenalty", keeper, 3, clock + 4) });
            var save = engine.Observe(result, 2, false, _ => true).Next ?? engine.Observe(result, 2.3, false, _ => true).Next;
            if (save?.Scene != CommentaryScene.PenaltySave || (Choose(save).Name != null) != (keeper == 3))
                throw new InvalidDataException($"Penalty save must oppose its taker: shootout={shootout}, keeper={keeper}, scene={save?.Scene}.");
        }
        foreach (var code in new[] { "EventNeedsToScore", "EventScoreToWin", "EventTakePenalty", "EventShootoutScored",
                     "EventMissedInShootout", "EventSavesPenalty" })
        {
            var engine = new MatchCommentary();
            var intro = new MatchSnapshot(30000, 1, 1, MatchMode.Idle, new[] { Signal("EventAnnouncePenalties", 0, 1, 30000) });
            engine.Observe(intro, 0, false, _ => true);
            var saved = code == "EventSavesPenalty";
            var frame = new MatchSnapshot(30002, 1, 1, MatchMode.Idle, new[] { Signal(code, saved ? 3 : 2, 2, 30002) });
            var cue = engine.Observe(frame, 1, false, _ => true).Next ?? engine.Observe(frame, 1.3, false, _ => true).Next;
            if (Choose(cue) is not { Name: not null, Actor: { } player } || player.Id != (saved ? 3 : 2) ||
                player.Role != (saved ? CalloutRole.Keeper : CalloutRole.PenaltyTaker))
                throw new InvalidDataException($"Shootout lost the identity on {code}.");
            if (cue.Scene == CommentaryScene.ShootoutScored && Choose(cue, CommentaryScene.ShootoutMatchPoint).Name != null)
                throw new InvalidDataException("The previous kicker cannot be named as the next match-point taker.");
        }
        var setup = Play(new MatchSignal(1, 400, "EventWait", team: "Home", nativePenaltyContext: true, playerId: 2));
        if (Choose(setup).Actor is not { Role: CalloutRole.PenaltyTaker, Id: 2 })
            throw new InvalidDataException("A confirmed penalty setup must keep the taker.");
    }

    private static void CheckInterval()
    {
        var policy = new CalloutPolicy();
        var settings = PromptSettings.Defaults.球员点名;
        var normal = Play(Signal("EventRunPastOpponent"));
        var other = Play(Signal("EventRunPastOpponent", 3));
        var save = Play(Signal("EventGreatSaveHeldWindy"));
        var goal = new MatchCommentary().ObserveAfterGoalDetails(new MatchSnapshot(400, 1, 0, MatchMode.Highlights,
            new[] { Signal("EventGoalScored") }), 0, false, _ => true).Next;
        CalloutDecision Try(CommentaryCue cue, double now, bool available = true, Guid? match = null) =>
            policy.Choose(match ?? Match, cue, Body(cue.Scene), Roster, _ => available ? Name : null, settings, now);
        var cancelled = Try(normal, 7);
        var failed = Try(normal, 8, false);
        policy.NameAudible(failed, 9);
        var heard = Try(normal, 10);
        if (cancelled.Name == null || failed.Name != null || heard.Name == null)
            throw new InvalidDataException("A queued, failed or unnamed line charged the interval.");
        policy.NameAudible(heard, 10);
        if (Try(normal, 14.99).Name != null || Try(normal, 15).Name == null || Try(other, 10).Name == null)
            throw new InvalidDataException("Intervals must begin at audible onset and apply per player ID.");
        settings = settings with { 间隔秒数 = 7 };
        if (Try(normal, 15).Name != null || Try(normal, 17).Name == null)
            throw new InvalidDataException("Updated interval was ignored.");
        var tipped = Play(Signal("EventDefaultShot", 3), Signal("EventGreatSaveTippedWide", 1, 2, 404));
        var clearance = Play(Signal("EventKeyClearance"));
        if (Try(clearance, 11).Name != null || Try(tipped, 11).Name == null)
            throw new InvalidDataException("A key clearance is not a goal-line clearance, and a great tip remains a great save.");
        foreach (var exempt in new[] { goal, save, tipped, Play(Signal("EventSavesPenalty")), Play(Signal("EventClearedOffLine")),
                     Play(Signal("EventBlockedOnLine")) })
        {
            if (Try(exempt, 11) is not { Bypass: true, SinceLast: 1 } ||
                Try(exempt, 17).Bypass || Try(exempt, 11, false).Bypass)
                throw new InvalidDataException("Only record a bypass when the actual interval would prevent this callout.");
            if (Try(exempt, 11).Name == null || Try(exempt, 11, false).Name != null ||
                policy.Choose(Match, exempt, Body(CommentaryScene.Run), Roster, _ => Name, settings, 11).Name != null ||
                policy.Choose(Match, exempt, Body(exempt.Scene), Array.Empty<MatchPlayer>(), _ => Name, settings, 11).Name != null)
                throw new InvalidDataException("An interval exception bypassed identity, recording or script checks.");
            settings = settings with { 关键事件例外 = false };
            if (Try(exempt, 11).Name != null) throw new InvalidDataException("Exception switch ignored: " + exempt.Scene);
            settings = settings with { 关键事件例外 = true };
        }
        if (Try(Play(Signal("EventShotWide")), 11).Name != null || Try(Play(Signal("EventGoalkeeperHeld")), 11).Name != null)
            throw new InvalidDataException("A routine shot or save bypassed the interval.");
        var nextMatch = Guid.NewGuid();
        if (Try(normal, 11, match: nextMatch).Name == null) throw new InvalidDataException("Interval leaked across fixtures.");
        policy.NameAudible(heard, 11);
        if (Try(normal, 12, match: nextMatch).Name == null) throw new InvalidDataException("Late audible signal leaked across fixtures.");
    }
}
