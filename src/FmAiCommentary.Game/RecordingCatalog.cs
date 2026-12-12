using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal sealed class Recording
{
    internal string Name { get; }
    internal WavePcm Audio { get; }
    internal bool Adaptive { get; }
    internal string SupersededStarter { get; }
    internal string SpeechKey { get; }
    internal string Text { get; }
    internal string OriginalText { get; }
    internal RecordedPrompt Prompt { get; init; }
    internal double? Seconds { get; }
    internal string RecentKey { get; }

    internal Recording(string name, WavePcm audio, bool adaptive = false,
        string supersededStarter = null, string text = null, double? seconds = null, string recentKey = null, string originalText = null)
    {
        Name = name;
        Audio = audio;
        Adaptive = adaptive;
        SupersededStarter = supersededStarter;
        Text = text;
        OriginalText = originalText;
        Seconds = seconds ?? (audio == null ? null : (double)audio.Samples.Length / audio.Channels / audio.SampleRate);
        RecentKey = recentKey ?? name;
        SpeechKey = SpokenLine.TextKey(text) ?? "file:" + name;
    }
}

internal readonly record struct SpokenLine(string Full)
{
    internal static string TextKey(string text)
    {
        var words = text == null ? "" : string.Concat(text.Normalize().Where(ch => !char.IsPunctuation(ch) && !char.IsWhiteSpace(ch)))
            .ToUpperInvariant();
        return words.Length == 0 ? null : "text:" + words;
    }

    internal bool Repeats(SpokenLine other) => Full == other.Full;
}

internal sealed record RecordingSelection(Recording Clip, string Position)
{
    internal SpokenLine Speech => new(Clip.SpeechKey);
    internal CommentaryScene? Scene { get; init; }
    internal CalloutRole? Subject => Scene is { } scene && CalloutScript.Role(scene, Position) is { } role &&
        Clip.OriginalText?.StartsWith(CalloutScript.Slot, StringComparison.Ordinal) == true &&
        AdaptiveLineWriter.NormalizeDraftText(Clip.OriginalText) == Clip.Text && CalloutScript.HasBodyAfterSlot(Clip.Text)
            ? role : null;
}

internal sealed class RecentCommentary
{
    private const double GapAfterLine = 1;
    private SpokenLine? lastSpeech;
    private SpokenLine? lastBody;
    internal double? EndedAt { get; private set; }
    internal double? RepeatUntil => EndedAt + GapAfterLine;

    internal RecordingSelection Reserve(RecordingCatalog catalog, CommentaryCue cue, double now, out RecordingSelection rejected,
        Predicate<RecordingSelection> prefer = null)
    {
        var selection = catalog.Reserve(cue, prefer: prefer);
        rejected = null;
        if (selection == null || !Repeats(selection.Speech, lastBody ?? lastSpeech, now))
            return selection;
        rejected = selection;
        return catalog.Reserve(cue, (lastBody ?? lastSpeech).Value, prefer);
    }

    internal bool WouldRepeat(SpokenLine speech, double now) => Repeats(speech, lastSpeech, now);

    private bool Repeats(SpokenLine speech, SpokenLine? last, double now) =>
        last is { } previous && speech.Repeats(previous) &&
        (RepeatUntil is not double until || now <= until);

    internal void MarkStarted(RecordingSelection selection, string text = null)
    {
        MarkStarted(new SpokenLine(SpokenLine.TextKey(text) ?? selection.Speech.Full));
        lastBody = selection.Speech;
    }

    internal void MarkStarted(SpokenLine speech)
    {
        lastSpeech = speech;
        lastBody = null;
        EndedAt = null;
    }

    internal void MarkEnded(double now)
    {
        if (lastSpeech.HasValue)
            EndedAt ??= now;
    }

    internal void Clear()
    {
        lastSpeech = null;
        lastBody = null;
        EndedAt = null;
    }
}

internal sealed record RotationReview(string Position, string Line, int Matches, int Window, int Applicable, string Reason, long QualifiedOrder = 0);

internal sealed class RecordingCatalog
{
    internal const int GlobalHistory = 20;
    internal const int SceneHistory = 8;
    private readonly Random random;
    private readonly bool shareStarterRecordings;
    private readonly Dictionary<string, List<Recording>> byPosition = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<string>> positionHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> recent = new();
    internal Func<SpokenLine, int> MatchSentenceCount { get; set; }
    internal Func<string, string, int> RecentSentenceRank { get; set; }
    internal Func<SpokenLine, int> MatchSentenceExposure { get; set; }
    internal int MatchSentenceLimit { get; set; } = int.MaxValue;
    internal int Count { get; private set; }

    internal RecordingCatalog(Random random, bool shareStarterRecordings = false)
    {
        this.random = random;
        this.shareStarterRecordings = shareStarterRecordings;
    }

    private RecordingCatalog(RecordingCatalog source, Random selectionRandom)
    {
        random = selectionRandom ?? source.random;
        shareStarterRecordings = source.shareStarterRecordings;
        positionHistory = source.positionHistory;
        recent = source.recent;
        Count = source.Count;
        foreach (var item in source.byPosition)
            byPosition.Add(item.Key, new List<Recording>(item.Value));
    }

    internal RecordingCatalog Snapshot(Random selectionRandom = null) => new(this, selectionRandom);

    internal RecordingReplayInventory ReplayInventory()
    {
        var comparisonKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string KeyFor(string name)
        {
            if (!comparisonKeys.TryGetValue(name, out var key))
                comparisonKeys.Add(name, key = ReplayRecordingIdentity.For(name));
            return key;
        }

        var clips = byPosition.SelectMany(pair => pair.Value.Select(clip => new RecordingReplayClip(
            pair.Key, ReplayRecordingIdentity.For(clip.Name), clip.Text, clip.Adaptive,
            ReplayRecordingIdentity.For(clip.SupersededStarter),
            (double)clip.Audio.Samples.Length / clip.Audio.Channels / clip.Audio.SampleRate, KeyFor(clip.Name), clip.OriginalText))).ToArray();
        return new RecordingReplayInventory(shareStarterRecordings, clips, recent.Select(ReplayRecordingIdentity.For).ToArray(),
            positionHistory.ToDictionary(pair => pair.Key, pair => pair.Value.Select(ReplayRecordingIdentity.For).ToArray()),
            recent.Select(KeyFor).ToArray(),
            positionHistory.ToDictionary(pair => pair.Key, pair => pair.Value.Select(KeyFor).ToArray()), byPosition.Keys.ToArray());
    }

    internal static RecordingCatalog FromReplay(RecordingReplayInventory inventory, Random random)
    {
        var catalog = new RecordingCatalog(random, inventory.ShareStarterRecordings);
        foreach (var position in inventory.Positions ?? Array.Empty<string>())
            catalog.RegisterPosition(position);
        foreach (var clip in inventory.Clips)
            catalog.Add(default, new Recording(clip.Name, null, clip.Adaptive, clip.SupersededStarter,
                clip.Text, clip.Seconds, clip.ComparisonKey, clip.OriginalText), clip.Position);
        foreach (var name in inventory.RecentComparisonKeys)
            catalog.recent.Enqueue(name);
        foreach (var (position, keys) in inventory.PositionComparisonKeys)
            catalog.positionHistory.Add(position, new Queue<string>(keys));
        return catalog;
    }

    internal void RegisterPosition(string position)
    {
        if (!byPosition.ContainsKey(position))
            byPosition.Add(position, new List<Recording>());
    }

    internal void Add(CommentaryScene scene, string name, WavePcm audio, string position = null) =>
        Add(scene, new Recording(name, audio), position);

    internal void Add(CommentaryScene scene, Recording recording, string position = null)
    {
        if (recording.Text?.Contains('{') == true || recording.Text?.Contains('}') == true) return;
        position ??= DefaultPosition(scene);
        RegisterPosition(position);
        byPosition[position].Add(recording);
        Count++;
    }

    internal bool HasRecording(CommentaryCue cue) => HasRecordingAt(PositionFor(cue));

    private IEnumerable<string> CalloutPositions(CommentaryCue cue, string selectedPosition)
    {
        foreach (var position in CandidatePositions(cue))
        {
            yield return position;
            // A shared pool can cover this result only if selection reached it.
            if (position == selectedPosition || selectedPosition == null && position == MissingAudio.Position(cue) &&
                AdaptiveSceneDescription.HasDedicatedFacts(cue.Scene, cue.AudioPosition)) yield break;
        }
    }

    internal bool HasCallout(CommentaryCue cue, CalloutRole role, string selectedPosition) =>
        CalloutPositions(cue, selectedPosition).Any(position =>
            SentenceKeys(position, ActualRecordingScene(cue, position), role).Any());

    internal bool HasRetryRecording(CommentaryCue cue) => CandidatePositions(cue)
        .Any(position => byPosition.TryGetValue(position, out var clips) &&
            clips.Exists(clip => cue.FailedRecordings?.Contains(clip.Name) != true));

    internal bool HasRecordingAt(string position) => byPosition.TryGetValue(position, out var recordings) && recordings.Count > 0;

    internal bool ContainsRecording(string position, string name) =>
        byPosition.TryGetValue(position, out var clips) && clips.Exists(clip => clip.Name == name);

    internal int RecordingCount(string position) => byPosition.TryGetValue(position, out var clips)
        ? clips.Count(clip => !IsStandby(clips, clip)) : 0;

    internal string PositionFor(CommentaryCue cue) => cue.ExactPositionOnly ? cue.AudioPosition ?? DefaultPosition(cue.Scene) : ResolvePosition(cue.Scene, cue.AudioPosition);

    internal IEnumerable<string> SentenceKeys(string position, CommentaryScene scene = default, CalloutRole? role = null) =>
        byPosition.TryGetValue(position, out var clips)
        ? clips.Where(clip => !IsStandby(clips, clip) && (role == null ||
            new RecordingSelection(clip, position) { Scene = scene }.Subject == role))
            .Select(clip => clip.SpeechKey).Distinct(StringComparer.Ordinal)
        : Array.Empty<string>();

    internal IEnumerable<(string Position, CommentaryScene Scene, CalloutRole Role, string[] Keys)> CalloutStock(
        CommentaryCue cue, string selectedPosition)
    {
        if (cue.Actor is not { } actor || cue.ReplayOf != null || cue.DedicatedMissing ||
            actor.Role is CalloutRole.Keeper or CalloutRole.Defender && cue.Shooter is { } shooter && shooter.Team == actor.Team)
            yield break;
        foreach (var position in CalloutPositions(cue, selectedPosition))
        {
            var scene = ActualRecordingScene(cue, position);
            if (CalloutScript.Role(scene, position) is { } role &&
                (role == actor.Role || role == CalloutRole.Shooter && cue.Shooter?.Role == role && actor.Team is "Home" or "Away" &&
                    cue.Scene is CommentaryScene.BlockedShot or CommentaryScene.ShotBlockedSequence) &&
                !(cue.ShootoutKick.HasValue && scene == CommentaryScene.ShootoutMatchPoint))
            {
                var keys = SentenceKeys(position, scene, role).ToArray();
                if (keys.Length > 0) yield return (position, scene, role, keys);
            }
        }
    }

    internal void RegisterSentenceKeys(PlaybackRepetition repetition)
    {
        foreach (var clips in byPosition.Values)
            foreach (var clip in clips)
                repetition.RegisterSentence(clip.Name, clip.SpeechKey);
    }

    internal IEnumerable<RepetitionPlanItem> SentenceRotations(PlaybackRepetition repetition, int limit, double share,
        List<RotationReview> reviews = null, HashSet<string> pendingOnly = null, HashSet<string> missing = null)
    {
        foreach (var group in repetition.SentenceRotations(share).GroupBy(item => item.Position, StringComparer.OrdinalIgnoreCase))
        {
            byPosition.TryGetValue(group.Key, out var pool);
            var (candidate, clip) = group.SelectMany(item => pool?.Where(recording =>
                    (item.Sentence != null ? recording.SpeechKey == item.Sentence : recording.Name == item.RepeatedStatement) &&
                    !IsStandby(pool, recording)) ?? Enumerable.Empty<Recording>(), (item, recording) => (Candidate: item, Clip: recording))
                .OrderByDescending(item => new RecordingSelection(item.Clip, group.Key) { Scene = item.Candidate.Scene }.Subject.HasValue)
                .FirstOrDefault();
            if (clip == null) candidate = group.First();
            var role = CalloutScript.Role(candidate.Scene, candidate.Position);
            var keys = SentenceKeys(candidate.Position, candidate.Scene, role).ToArray();
            var window = repetition.CrossMatchWindow;
            var skip = clip == null ? "原录音已退出候选" :
                missing?.Contains(group.Key) == true ? "先补首次缺口" :
                repetition.CurrentAdditionsNeeded(group.Key, this, limit) > 0 ? "先补单场缺口" :
                pendingOnly != null && !pendingOnly.Contains(group.Key) ? "换新间隔未到" : null;
            reviews?.Add(new RotationReview(group.Key, ReplayRecordingIdentity.For(clip?.Name ?? candidate.RepeatedStatement),
                (int)Math.Round(candidate.Share * window), window, keys.Length, skip ?? "计划换新", candidate.QualifiedOrder));
            if (skip != null) continue;
            yield return new RepetitionPlanItem(candidate.Scene, candidate.Position, 1, 0, Rotation: true,
                Retired: clip.Adaptive ? clip.Name : null, SupersededStarter: clip.Adaptive ? clip.SupersededStarter : clip.Name,
                TargetSentence: clip.SpeechKey);
        }
    }

    internal bool HasActiveSentence(string key) => byPosition.Values.Any(pool =>
        pool.Exists(clip => clip.SpeechKey == key && !IsStandby(pool, clip)));

    internal bool CanReplace(RepetitionPlanItem plan, string text) =>
        plan.Rotation && byPosition.TryGetValue(plan.Position, out var clips) &&
        clips.Exists(clip => clip.Name == (plan.Retired ?? plan.SupersededStarter) &&
            clip.SpeechKey == plan.TargetSentence && !IsStandby(clips, clip)) &&
        SpokenLine.TextKey(text) is { } key && !clips.Exists(clip => clip.SpeechKey == key);

    internal bool IsRegularCandidate(string position, string name) => byPosition.TryGetValue(position, out var clips) &&
        clips.Exists(clip => clip.Name == name && !IsStandby(clips, clip));

    private static bool IsStandby(List<Recording> clips, Recording clip) => !clip.Adaptive &&
        clips.Exists(replacement => replacement.SupersededStarter == clip.Name);

    internal void RemoveAdaptive(string position, string name)
    {
        if (name != null && byPosition.TryGetValue(position, out var clips))
            Count -= clips.RemoveAll(clip => clip.Name == name && clip.Adaptive);
    }

    internal bool References(CommentaryCue cue, string position, string name) => ContainsRecording(position, name) &&
        string.Equals(PositionFor(cue), position, StringComparison.OrdinalIgnoreCase);

    internal Recording Select(CommentaryCue cue)
    {
        var selection = Reserve(cue);
        if (selection == null)
            return null;
        MarkPlayed(selection);
        return selection.Clip;
    }

    internal RecordingSelection Reserve(CommentaryCue cue, SpokenLine? excludedSpeech = null,
        Predicate<RecordingSelection> prefer = null)
    {
        foreach (var position in CandidatePositions(cue))
        {
            var scene = ActualRecordingScene(cue, position);
            if (Choose(position, scene, cue.FailedRecordings, excludedSpeech, prefer) is { } clip)
                return new RecordingSelection(clip, position) { Scene = scene };
        }
        return null;
    }

    private static CommentaryScene ActualRecordingScene(CommentaryCue cue, string position)
    {
        if (cue.RecordingScene is { } preferred)
            return preferred;
        var shared = SharedStarterScene(cue.Scene);
        if (position == DefaultPosition(shared) || position == GeneralSavePosition)
            return shared;
        return cue.Scene;
    }

    private IEnumerable<string> CandidatePositions(CommentaryCue cue)
    {
        var position = PositionFor(cue);
        yield return position;
        if (cue.ExactPositionOnly)
            yield break;
        var original = DefaultPosition(cue.Scene);
        if (cue.FailedRecordings != null && position != original && HasClips(original))
            yield return original;
        if (shareStarterRecordings && position != GeneralSavePosition && SharedStarterScene(cue.Scene) == CommentaryScene.ShotSaved)
            yield return GeneralSavePosition;
    }

    internal void MarkPlayed(RecordingSelection selection) => RememberPlayed(selection.Position, selection.Clip.RecentKey);

    private void RememberPlayed(string position, string name)
    {
        if (!positionHistory.TryGetValue(position, out var recentInScene))
        {
            recentInScene = new Queue<string>();
            positionHistory.Add(position, recentInScene);
        }
        Remember(recent, name, GlobalHistory);
        Remember(recentInScene, name, SceneHistory);
    }

    internal Recording Select(CommentaryScene scene, string position = null) =>
        Select(new CommentaryCue(scene, "", 0, 0, position));

    private Recording Choose(string selectedPosition, CommentaryScene scene, HashSet<string> failed,
        SpokenLine? excludedSpeech, Predicate<RecordingSelection> prefer)
    {
        if (!byPosition.TryGetValue(selectedPosition, out var pool) || pool.Count == 0)
            return null;
        var recordings = failed == null ? pool : pool.FindAll(clip => !failed.Contains(clip.Name));
        if (pool.Exists(clip => clip.SupersededStarter != null))
        {
            var ordinary = recordings.FindAll(clip => !IsStandby(pool, clip));
            if (ordinary.Count > 0)
                recordings = ordinary;
        }
        if (excludedSpeech is { } excluded)
            recordings = recordings.FindAll(clip => clip.SpeechKey != excluded.Full);
        if (recordings.Count == 0)
            return null;
        if (prefer != null)
        {
            var preferred = recordings.FindAll(clip =>
                (MatchSentenceCount == null || MatchSentenceCount(new SpokenLine(clip.SpeechKey)) < MatchSentenceLimit) &&
                prefer(new RecordingSelection(clip, selectedPosition) { Scene = scene }));
            if (preferred.Count > 0)
                recordings = preferred;
        }
        if (MatchSentenceCount != null)
        {
            var minimum = recordings.Min(recording => MatchSentenceCount(new SpokenLine(recording.SpeechKey)));
            if (minimum >= MatchSentenceLimit)
                return null;
            recordings = recordings.FindAll(recording => MatchSentenceCount(new SpokenLine(recording.SpeechKey)) == minimum);
            if (recordings.Count > 1 && RecentSentenceRank != null)
            {
                var oldest = recordings.Max(clip => RecentSentenceRank(selectedPosition, clip.SpeechKey));
                recordings = recordings.FindAll(clip => RecentSentenceRank(selectedPosition, clip.SpeechKey) == oldest);
            }
            if (MatchSentenceExposure != null)
            {
                var exposure = recordings.Min(recording => MatchSentenceExposure(new SpokenLine(recording.SpeechKey)));
                recordings = recordings.FindAll(recording => MatchSentenceExposure(new SpokenLine(recording.SpeechKey)) == exposure);
            }
        }
        if (RecentSentenceRank != null)
        {
            var bodies = recordings.GroupBy(clip => clip.SpeechKey).ToArray();
            return bodies[random.Next(bodies.Length)].First();
        }
        var avoid = new HashSet<string>(recent, StringComparer.OrdinalIgnoreCase);
        if (positionHistory.TryGetValue(selectedPosition, out var recentInScene))
            avoid.UnionWith(recentInScene);
        var candidates = recordings.FindAll(recording => !avoid.Contains(recording.RecentKey));
        if (candidates.Count == 0 && recordings.Count > 1)
        {
            var last = recentInScene?.LastOrDefault();
            candidates = recordings.FindAll(recording => !string.Equals(recording.RecentKey, last, StringComparison.OrdinalIgnoreCase));
        }
        if (candidates.Count == 0)
            candidates = recordings;

        return candidates[random.Next(candidates.Count)];
    }

    private string ResolvePosition(CommentaryScene scene, string position)
    {
        var original = DefaultPosition(scene);
        if (!shareStarterRecordings)
            return position != null && byPosition.ContainsKey(position) ? position : original;

        if (position != null && HasClips(position))
            return position;
        if (HasClips(original))
            return original;
        return SharedStarterScene(scene) == CommentaryScene.ShotSaved ? GeneralSavePosition : DefaultPosition(SharedStarterScene(scene));
    }

    private bool HasClips(string position) =>
        byPosition.TryGetValue(position, out var recordings) && recordings.Count > 0;

    internal const string GeneralSavePosition = "shotsaved/general";

    internal static CommentaryScene SharedStarterScene(CommentaryScene scene) => scene switch
    {
        _ when MatchCommentary.IsShotAction(scene) => CommentaryScene.Shot,
        CommentaryScene.FirstTimeCross => CommentaryScene.Cross,
        _ when MatchCommentary.IsCross(scene) => CommentaryScene.Cross,
        CommentaryScene.RestartLevel or CommentaryScene.RestartOneNil or CommentaryScene.RestartTwoNil or
            CommentaryScene.RestartTwoOne or CommentaryScene.RestartComfortableLead => CommentaryScene.RestartWithLead,
        CommentaryScene.SecondHalfRestartOneGoal or CommentaryScene.SecondHalfRestartComfortableLead => CommentaryScene.SecondHalfRestartLevel,
        CommentaryScene.HalfTimeScoreless or CommentaryScene.HalfTimeOneGoalLead or
            CommentaryScene.HalfTimeComfortableLead => CommentaryScene.HalfTimeLevel,
        CommentaryScene.AddedTimeOneGoal or CommentaryScene.AddedTimeComfortable => CommentaryScene.AddedTimeLevel,
        CommentaryScene.FullTimeHomeOneGoalWin => CommentaryScene.FullTimeHomeComfortableWin,
        CommentaryScene.FullTimeAwayOneGoalWin => CommentaryScene.FullTimeAwayComfortableWin,
        CommentaryScene.FullTimeChampionsLeagueLevel or CommentaryScene.FullTimePremierLeagueLevel or
            CommentaryScene.FullTimeCupLevel or CommentaryScene.FullTimeLeagueLevel => CommentaryScene.FullTimeLevel,
        CommentaryScene.FullTimeChampionsLeagueSignoff or CommentaryScene.FullTimePremierLeagueSignoff or
            CommentaryScene.FullTimeEuropaLeagueSignoff or CommentaryScene.FullTimeConferenceLeagueSignoff or
            CommentaryScene.FullTimeInternationalSignoff or CommentaryScene.FullTimeLaLigaSignoff or
            CommentaryScene.FullTimeBundesligaSignoff or CommentaryScene.FullTimeSerieASignoff or
            CommentaryScene.FullTimeLigue1Signoff or CommentaryScene.FullTimeMlsSignoff or
            CommentaryScene.FullTimeCupSignoff => CommentaryScene.FullTimeSignoff,
        CommentaryScene.HeaderGoal or CommentaryScene.OwnGoal or CommentaryScene.LongRangeGoal or
            CommentaryScene.VolleyGoal or CommentaryScene.SoloRunGoal or CommentaryScene.CrossGoal or
            CommentaryScene.ReboundGoal or CommentaryScene.ThroughBallGoal or CommentaryScene.LongPassGoal => CommentaryScene.Goal,
        CommentaryScene.VolleyGoalReplay or CommentaryScene.SoloRunGoalReplay or CommentaryScene.OwnGoalReplay or
            CommentaryScene.HeaderGoalReplay or CommentaryScene.LongRangeGoalReplay or CommentaryScene.CounterAttackGoalReplay or
            CommentaryScene.PenaltyGoalReplay or CommentaryScene.VarGoalReplay or CommentaryScene.EarlyGoalReplay or
            CommentaryScene.EqualiserGoalReplay or CommentaryScene.LateGoalReplay or CommentaryScene.LateComebackGoalReplay or
            CommentaryScene.LateComfortableGoalReplay or CommentaryScene.LateTwoGoalLeadReplay or
            CommentaryScene.HatTrickReplay or CommentaryScene.WinningGoalReplay or CommentaryScene.QuickGoalsReplay or
            CommentaryScene.SecondGoalReplay or CommentaryScene.FirstGoalForClubReplay or CommentaryScene.LandmarkGoalReplay or
            CommentaryScene.GreatTeamGoalReplay or CommentaryScene.CrossGoalReplay or CommentaryScene.ReboundGoalReplay or
            CommentaryScene.ThroughBallGoalReplay or CommentaryScene.LongPassGoalReplay => CommentaryScene.GoalReplay,
        CommentaryScene.HeldSave or CommentaryScene.ParriedSave or CommentaryScene.GreatSave or
            CommentaryScene.DifficultSave or CommentaryScene.ShotSaveSequence or CommentaryScene.TippedSave or
            CommentaryScene.PenaltySave => CommentaryScene.ShotSaved,
        CommentaryScene.BlockedShot => CommentaryScene.ShotBlockedSequence,
        CommentaryScene.PassRunsOutForThrowIn => CommentaryScene.ThrowInAwarded,
        CommentaryScene.FirstHalfLateCorner or CommentaryScene.LateCornerEqualiser or CommentaryScene.LateCornerTakeLead
            => CommentaryScene.CornerAwarded,
        CommentaryScene.GoalKickAfterMiss => CommentaryScene.GoalKickAwarded,
        CommentaryScene.SubstitutionPreparation or CommentaryScene.HalfTimeSubstitution or CommentaryScene.EarlySubstitution or
            CommentaryScene.DoubleSubstitution or CommentaryScene.TripleSubstitution or CommentaryScene.LateSubstitutionProtecting or
            CommentaryScene.LateSubstitutionChasing => CommentaryScene.Substitution,
        CommentaryScene.ShootoutAdvances or CommentaryScene.ShootoutTournamentWon => CommentaryScene.ShootoutWon,
        CommentaryScene.RefereeRedAfterWarning => CommentaryScene.RedCard,
        CommentaryScene.CloseOffside => CommentaryScene.OffsideFlag,
        _ => scene,
    };

    internal static string DefaultPosition(CommentaryScene scene) => scene.ToString().ToLowerInvariant();

    private static void Remember(Queue<string> history, string name, int limit)
    {
        history.Enqueue(name);
        if (history.Count > limit)
            history.Dequeue();
    }
}

internal sealed class MatchVoiceLock
{
    private readonly RecordingCatalog testRecordings;
    private readonly Dictionary<string, (RecordingCatalog Catalog, bool Complete)> available = new(StringComparer.Ordinal);
    private readonly Action<string> remember;
    private RecordingCatalog locked;
    private string lockedVoice;
    private bool versionInUse;
    private Random selectionRandom;
    private string previous;
    private string remembered;
    private long matchId;
    internal long MatchId => matchId;

    internal string ActiveVoiceKey => lockedVoice == null ? null : LibraryKey(lockedVoice);

    internal bool HasLockedRecordingsFor(string voiceKey) =>
        locked?.Count > 0 && !string.IsNullOrEmpty(voiceKey) && ActiveVoiceKey == voiceKey;

    internal MatchVoiceLock(RecordingCatalog testRecordings, Action<string> remember = null)
    {
        this.testRecordings = testRecordings;
        this.remember = remember;
    }

    internal void Offer(string voiceSignature, RecordingCatalog catalog, bool complete)
    {
        if (!complete && available.TryGetValue(voiceSignature, out var current) && current.Complete)
            return;
        available[voiceSignature] = (catalog, complete);
    }

    internal void RestoreFallback(string key, RecordingCatalog catalog, bool complete)
    {
        if (catalog.Count == 0 ||
            previous != null && available.TryGetValue(previous, out var existing) &&
            existing.Catalog.Count > 0 && (existing.Complete || !complete))
            return;
        previous = "restored:" + key;
        available[previous] = (catalog, complete);
    }

    internal void UseSelectionSeed(int seed)
    {
        selectionRandom = new Random(seed);
        if (locked != null)
            locked = locked.Snapshot(selectionRandom);
    }

    internal RecordingCatalog ForMatch(string requested)
    {
        versionInUse = true;
        if (locked != null)
            return locked;
        if (string.IsNullOrEmpty(requested))
            return locked = testRecordings.Snapshot(selectionRandom);
        var hasRequested = available.TryGetValue(requested, out var candidate) && candidate.Catalog.Count > 0;
        if (hasRequested && PrefersRequested(requested, candidate))
        {
            return LockVoice(requested, candidate);
        }
        if (previous != null && available.TryGetValue(previous, out var existing) && existing.Catalog.Count > 0)
        {
            lockedVoice = previous;
            return locked = existing.Catalog.Snapshot(selectionRandom);
        }
        if (!hasRequested)
        {
            if (testRecordings.Count == 0)
                lockedVoice = requested;
            return locked = testRecordings.Snapshot(selectionRandom);
        }
        return LockVoice(requested, candidate);
    }

    private RecordingCatalog LockVoice(string requested, (RecordingCatalog Catalog, bool Complete) candidate)
    {
        if (candidate.Complete && remembered != requested)
        {
            remember?.Invoke(requested);
            remembered = requested;
        }
        previous = requested;
        lockedVoice = requested;
        return locked = candidate.Catalog.Snapshot(selectionRandom);
    }

    internal RecordingCatalog ForCue(CommentaryCue cue, string requested) =>
        cue.Recordings ??= ForMatch(requested);

    private bool PrefersRequested(string requested, (RecordingCatalog Catalog, bool Complete) candidate) =>
        candidate.Complete || previous == requested;

    private static string LibraryKey(string voice) => voice.StartsWith("restored:", StringComparison.Ordinal)
        ? voice["restored:".Length..] : BaseVoiceCache.VoiceKey(voice);

    internal void PublishRecording(string signature, BaseVoiceLine line, Recording recording, string retired = null)
    {
        if (signature == null)
            return;
        var key = BaseVoiceCache.VoiceKey(signature);
        if (recording.Adaptive)
        {
            foreach (var (library, entry) in available)
            {
                if (LibraryKey(library) != key || entry.Catalog.ContainsRecording(line.Position, recording.Name))
                    continue;
                entry.Catalog.RemoveAdaptive(line.Position, retired);
                entry.Catalog.Add(line.Scene, recording, line.Position);
            }
        }
        PublishRecordingByKey(key, line, recording, retired);
    }

    private void PublishRecordingByKey(string key, BaseVoiceLine line, Recording recording, string retired = null)
    {
        var position = line.Position ?? RecordingCatalog.DefaultPosition(line.Scene);
        if (lockedVoice == null || LibraryKey(lockedVoice) != key ||
            locked.ContainsRecording(position, recording.Name))
            return;
        if (versionInUse)
        {
            // Queued events keep their candidates. Both versions share the actual playback history.
            locked = locked.Snapshot();
            versionInUse = false;
        }
        locked.RemoveAdaptive(position, retired);
        locked.Add(line.Scene, recording, line.Position);
    }

    internal void ResetMatch()
    {
        locked = null;
        lockedVoice = null;
        versionInUse = false;
    }

    internal bool ObserveMatch(long id, bool startsAgain)
    {
        if (id <= 0)
        {
            if (!startsAgain)
                return false;
            matchId = 0;
            ResetMatch();
            return true;
        }
        if (matchId == id)
            return false;
        var changed = matchId > 0;
        matchId = id;
        if (changed)
            ResetMatch();
        return changed;
    }
}
