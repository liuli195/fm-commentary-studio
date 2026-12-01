using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FmAiCommentary;

internal sealed class Recording
{
    internal string Name { get; }
    internal WavePcm Audio { get; }
    internal string NamePath { get; }
    internal bool Adaptive { get; }
    internal string SupersededStarter { get; }
    internal string SpeechKey { get; }

    internal Recording(string name, WavePcm audio, string namePath = null, bool adaptive = false,
        string supersededStarter = null, string text = null)
    {
        Name = name;
        Audio = audio;
        NamePath = namePath;
        Adaptive = adaptive;
        SupersededStarter = supersededStarter;
        SpeechKey = SpokenLine.TextKey(text) ?? "file:" + name;
    }
}

internal readonly record struct SpokenLine(string Full, string WithoutPlayer = null)
{
    internal static string TextKey(string text)
    {
        var words = text == null ? "" : string.Concat(text.Normalize().Where(ch => !char.IsPunctuation(ch) && !char.IsWhiteSpace(ch)))
            .ToUpperInvariant();
        return words.Length == 0 ? null : "text:" + words;
    }

    internal bool Repeats(SpokenLine other) => Full == other.Full ||
        (WithoutPlayer == null ? other.WithoutPlayer == Full :
            other.WithoutPlayer == null && WithoutPlayer == other.Full);
}

internal sealed record RecordingSelection(Recording Clip, (string Position, string Name, string NamePath)[] History,
    SpokenLine Speech = default);

internal sealed class RecentCommentary
{
    private const double GapAfterLine = 1;
    private SpokenLine? lastSpeech;
    internal double? EndedAt { get; private set; }

    internal RecordingSelection Reserve(RecordingCatalog catalog, CommentaryCue cue, bool allowSharedBodyName,
        double now, out Recording rejected)
    {
        var selection = catalog.Reserve(cue, allowSharedBodyName);
        rejected = null;
        if (selection == null || !WouldRepeat(selection.Speech, now))
            return selection;
        rejected = selection.Clip;
        return catalog.Reserve(cue, allowSharedBodyName, lastSpeech.Value);
    }

    internal bool WouldRepeat(SpokenLine speech, double now) =>
        lastSpeech is { } previous && speech.Repeats(previous) &&
        (EndedAt is not double ended || now - ended <= GapAfterLine);

    internal void MarkStarted(RecordingSelection selection) => MarkStarted(selection.Speech);

    internal void MarkStarted(SpokenLine speech)
    {
        lastSpeech = speech;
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
        EndedAt = null;
    }
}

internal sealed class RecordingCatalog
{
    private const int GlobalHistory = 20;
    private const int SceneHistory = 8;
    private readonly Random random;
    private readonly bool shareStarterRecordings;
    private readonly Dictionary<string, List<Recording>> byPosition = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<string>> positionHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> recent = new();
    internal Func<SpokenLine, int> MatchSentenceCount { get; set; }
    internal Func<SpokenLine, int> MatchSentenceExposure { get; set; }
    internal int MatchSentenceLimit { get; set; } = int.MaxValue;
    internal int Count { get; private set; }

    internal RecordingCatalog(Random random, bool shareStarterRecordings = false)
    {
        this.random = random;
        this.shareStarterRecordings = shareStarterRecordings;
    }

    private RecordingCatalog(RecordingCatalog source)
    {
        random = source.random;
        shareStarterRecordings = source.shareStarterRecordings;
        positionHistory = source.positionHistory;
        recent = source.recent;
        Count = source.Count;
        foreach (var item in source.byPosition)
            byPosition.Add(item.Key, new List<Recording>(item.Value));
    }

    internal RecordingCatalog Snapshot() => new(this);

    internal void RegisterPosition(string position)
    {
        if (!byPosition.ContainsKey(position))
            byPosition.Add(position, new List<Recording>());
    }

    internal void Add(CommentaryScene scene, string name, WavePcm audio, string position = null, string namePath = null) =>
        Add(scene, new Recording(name, audio, namePath), position);

    internal void Add(CommentaryScene scene, Recording recording, string position = null)
    {
        position ??= DefaultPosition(scene);
        RegisterPosition(position);
        byPosition[position].Add(recording);
        Count++;
    }

    internal void RemoveNames()
    {
        foreach (var position in byPosition.Keys.Where(position => position.StartsWith("names/", StringComparison.Ordinal)).ToArray())
        {
            Count -= byPosition[position].Count;
            byPosition.Remove(position);
        }
    }

    internal bool HasRecording(CommentaryCue cue)
    {
        var position = ResolvePosition(cue.Scene, cue.AudioPosition);
        if (cue.ShotResultOnly)
            return byPosition.TryGetValue(position, out var outcomes) && outcomes.Exists(clip => IsResultOnly(cue, clip));
        return (cue.SharedBodyNamePosition == null
            ? CompatibleFormat(cue.AudioParts) != null
            : CompatibleFormat(new[] { cue.SharedBodyNamePosition, position }) != null) ||
            !cue.RequiresParts && HasRecordingAt(position);
    }

    internal bool HasRecordingAt(string position) => byPosition.TryGetValue(position, out var recordings) && recordings.Count > 0;

    internal bool ContainsRecording(string position, string name) =>
        byPosition.TryGetValue(position, out var clips) && clips.Exists(clip => clip.Name == name);

    internal int RecordingCount(string position) => byPosition.TryGetValue(position, out var clips)
        ? clips.Count(clip => !IsStandby(clips, clip)) : 0;

    internal string PositionFor(CommentaryCue cue) => ResolvePosition(cue.Scene, cue.AudioPosition);

    internal IEnumerable<string> SentenceKeys(string position) => byPosition.TryGetValue(position, out var clips)
        ? clips.Where(clip => !IsStandby(clips, clip)).Select(clip => clip.SpeechKey).Distinct(StringComparer.Ordinal)
        : Array.Empty<string>();

    internal void RegisterSentenceKeys(PlaybackRepetition repetition)
    {
        foreach (var clips in byPosition.Values)
            foreach (var clip in clips)
                repetition.RegisterSentence(clip.Name, clip.SpeechKey);
    }

    internal IEnumerable<RepetitionPlanItem> SentenceRotations(PlaybackRepetition repetition, int limit, double share)
    {
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in repetition.SentenceRotations(share))
        {
            if (planned.Contains(candidate.Position) ||
                repetition.CurrentAdditionsNeeded(candidate.Position, SentenceKeys(candidate.Position), limit) > 0)
                continue;
            if (!byPosition.TryGetValue(candidate.Position, out var pool))
                continue;
            var clip = pool.Find(item => item.Name == candidate.RepeatedStatement && !IsStandby(pool, item));
            if (clip == null || pool.Any(item => !IsStandby(pool, item) && item.SpeechKey != clip.SpeechKey &&
                repetition.SentenceExposure(new SpokenLine(item.SpeechKey)) < Math.Ceiling(repetition.CrossMatchWindow * share)))
                continue;
            planned.Add(candidate.Position);
            yield return new RepetitionPlanItem(candidate.Scene, candidate.Position, 1, 0, Rotation: true,
                Retired: clip.Adaptive ? clip.Name : null, SupersededStarter: clip.Adaptive ? clip.SupersededStarter : clip.Name);
        }
    }

    internal bool IsRegularCandidate(string position, string name) => byPosition.TryGetValue(position, out var clips) &&
        clips.Exists(clip => clip.Name == name && !IsStandby(clips, clip));

    internal bool IsAdaptive(string position, string name) => byPosition.TryGetValue(position, out var clips) &&
        clips.Exists(clip => clip.Name == name && clip.Adaptive);

    internal string SupersededStarter(string position, string name) => byPosition.TryGetValue(position, out var clips)
        ? clips.Find(clip => clip.Name == name)?.SupersededStarter : null;

    private static bool IsStandby(List<Recording> clips, Recording clip) => !clip.Adaptive &&
        clips.Exists(replacement => replacement.SupersededStarter == clip.Name);

    internal void RemoveAdaptive(string position, string name)
    {
        if (name != null && byPosition.TryGetValue(position, out var clips))
            Count -= clips.RemoveAll(clip => clip.Name == name && clip.Adaptive);
    }

    internal bool References(CommentaryCue cue, string position, string name) => ContainsRecording(position, name) &&
        (string.Equals(ResolvePosition(cue.Scene, cue.AudioPosition), position, StringComparison.OrdinalIgnoreCase) ||
         cue.AudioParts?.Contains(position, StringComparer.OrdinalIgnoreCase) == true ||
         string.Equals(cue.SharedBodyNamePosition, position, StringComparison.OrdinalIgnoreCase));

    internal Recording Select(CommentaryCue cue)
    {
        var selection = Reserve(cue);
        if (selection == null)
            return null;
        MarkPlayed(selection);
        return selection.Clip;
    }

    internal RecordingSelection Reserve(CommentaryCue cue, bool allowSharedBodyName = true, SpokenLine? excludedSpeech = null)
    {
        if (cue.ShotResultOnly || cue.SharedBodyNamePosition != null || CompatibleFormat(cue.AudioParts) is not { } format)
            return ReserveBody(cue, allowSharedBodyName, excludedSpeech);
        bool Fits(WavePcm audio) => (audio.Channels, audio.SampleRate) == format;
        var parts = cue.AudioParts.Select(position => (Position: position, Clip: Choose(position, Fits))).ToArray();
        if (parts.Any(part => part.Clip == null))
            return null;
        if (excludedSpeech is { } previous && IdentifySpeech(parts).Repeats(previous))
        {
            for (var index = parts.Length - 1; index >= 0; index--)
            {
                var part = parts[index];
                var alternate = Choose(part.Position, Fits, recording =>
                    !IdentifySpeech(parts.Select((item, i) => i == index ? (item.Position, recording) : item).ToArray())
                        .Repeats(previous));
                if (alternate == null)
                    continue;
                parts[index] = (part.Position, alternate);
                return JoinParts(parts, NameVoiceLibrary.IsPlayerPhrase(cue.AudioParts));
            }
            return null;
        }
        return JoinParts(parts, NameVoiceLibrary.IsPlayerPhrase(cue.AudioParts));
    }

    private RecordingSelection ReserveBody(CommentaryCue cue, bool allowSharedBodyName, SpokenLine? excludedSpeech)
    {
        var position = ResolvePosition(cue.Scene, cue.AudioPosition);
        var namePosition = allowSharedBodyName && !cue.ShotResultOnly ? cue.SharedBodyNamePosition : null;
        var format = cue.RequiresParts && namePosition != null ? CompatibleFormat(new[] { namePosition, position }) : null;
        if (cue.RequiresParts && format == null)
            return null;
        var body = Choose(position, format == null ? null : audio => (audio.Channels, audio.SampleRate) == format.Value,
            cue.ShotResultOnly ? recording => IsResultOnly(cue, recording) : null);
        if (body == null)
            return null;
        var name = namePosition == null ? null : Choose(namePosition,
            audio => audio.Channels == body.Audio.Channels && audio.SampleRate == body.Audio.SampleRate);
        (string Position, Recording Clip)[] Parts(Recording candidate) =>
            name == null ? new[] { (position, candidate) } : new[] { (namePosition, name), (position, candidate) };
        if (excludedSpeech is { } previous && IdentifySpeech(Parts(body)).Repeats(previous))
        {
            body = Choose(position, name == null ? null : audio =>
                (audio.Channels, audio.SampleRate) == (name.Audio.Channels, name.Audio.SampleRate),
                recording => (!cue.ShotResultOnly || IsResultOnly(cue, recording)) &&
                    !IdentifySpeech(Parts(recording)).Repeats(previous));
            if (body == null)
                return null;
        }
        return JoinParts(Parts(body), spokenName: name != null);
    }

    private static bool IsResultOnly(CommentaryCue cue, Recording recording)
    {
        var spoken = recording.SpeechKey;
        if (!spoken.StartsWith("text:", StringComparison.Ordinal) ||
            Mentions("起脚", "射门", "打门", "攻门", "远射", "抽射", "来一脚"))
            return false;
        return cue.Scene switch
        {
            CommentaryScene.Woodwork => Mentions("门框", "横梁", "立柱", "门柱") &&
                (!cue.Source.Contains("Post", StringComparison.OrdinalIgnoreCase) || !Mentions("横梁")) &&
                (!cue.Source.Contains("Bar", StringComparison.OrdinalIgnoreCase) || !Mentions("立柱", "门柱")),
            CommentaryScene.ShotJustOver => Mentions("高出", "打高", "飞高", "越过横梁") &&
                (!cue.Source.Contains("WellOver", StringComparison.OrdinalIgnoreCase) || !Mentions("稍稍", "一点", "擦着")),
            CommentaryScene.ShotJustWide => Mentions("偏出", "打偏", "偏了", "擦柱") &&
                (!cue.Source.Contains("WellWide", StringComparison.OrdinalIgnoreCase) || !Mentions("稍稍", "一点", "擦柱")),
            CommentaryScene.GoalKickAfterMiss => Mentions("门球"),
            _ => Mentions("挡", "扑", "封", "抱住", "没进", "没打进", "打偏", "高出", "边网", "门线", "漏球"),
        };

        bool Mentions(params string[] words) => words.Any(word => spoken.Contains(word, StringComparison.Ordinal));
    }

    private static SpokenLine IdentifySpeech((string Position, Recording Clip)[] parts)
    {
        if (parts.Length == 1)
            return new SpokenLine(parts[0].Clip.SpeechKey);
        var full = CombineSpeechKeys(parts.Select(part => part.Clip.SpeechKey).ToArray());
        var body = parts.Where(part => !part.Position.StartsWith("names/player/", StringComparison.Ordinal)).ToArray();
        return new SpokenLine(full, body.Length == parts.Length - 1
            ? CombineSpeechKeys(body.Select(part => part.Clip.SpeechKey).ToArray()) : null);
    }

    private static string CombineSpeechKeys(string[] keys) =>
        keys.All(key => key.StartsWith("text:", StringComparison.Ordinal))
            ? "text:" + string.Concat(keys.Select(key => key[5..]))
            : string.Join("\u001f", keys);

    private static RecordingSelection JoinParts((string Position, Recording Clip)[] parts, bool spokenName)
    {
        var clip = parts[0].Clip;
        if (parts.Length > 1)
        {
            var audio = parts.Select(part => part.Clip.Audio).ToArray();
            spokenName |= parts.Any(part => part.Position.StartsWith("names/", StringComparison.Ordinal));
            clip = new Recording(string.Join(" + ", parts.Select(part => part.Clip.Name)),
                spokenName ? WavePcm.JoinSpeech(audio) : WavePcm.Join(audio));
        }
        return new RecordingSelection(clip, parts.Select(part => (part.Position, part.Clip.Name, part.Clip.NamePath)).ToArray(),
            IdentifySpeech(parts));
    }

    internal void MarkPlayed(RecordingSelection selection)
    {
        foreach (var (position, name, _) in selection.History)
            RememberPlayed(position, name);
    }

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

    internal double PredictRepeats(IReadOnlyList<List<RepetitionPlay>> matches, string position, int additional,
        CancellationToken cancellation = default)
    {
        var repeats = 0;
        const int trials = 8;
        for (var trial = 0; trial < trials; trial++)
        {
            cancellation.ThrowIfCancellationRequested();
            var simulation = new RecordingCatalog(new Random(trial));
            var virtualPool = new List<Recording>(byPosition[position]);
            simulation.byPosition.Add(position, virtualPool);
            var format = virtualPool[0].Audio;
            for (var index = 0; index < additional; index++)
                virtualPool.Add(new Recording("\u0001" + index, format));
            foreach (var match in matches)
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var play in match)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var statement = play.Statement;
                    if (play.IsBody && string.Equals(position, play.Position, StringComparison.OrdinalIgnoreCase))
                    {
                        statement = simulation.Choose(position).Name;
                        if (!used.Add(statement))
                            repeats++;
                    }
                    simulation.RememberPlayed(play.Position, statement);
                }
            }
        }
        return (double)repeats / (trials * matches.Count);
    }

    private (int Channels, int SampleRate)? CompatibleFormat(IReadOnlyList<string> parts)
    {
        if (parts == null || parts.Count == 0 || !byPosition.TryGetValue(parts[0], out var first))
            return null;
        foreach (var format in first.OrderBy(recording => IsStandby(first, recording))
            .Select(recording => (recording.Audio.Channels, recording.Audio.SampleRate)).Distinct())
            if (parts.All(position => byPosition.TryGetValue(position, out var recordings) &&
                                      recordings.Exists(recording => (recording.Audio.Channels, recording.Audio.SampleRate) == format)))
                return format;
        return null;
    }

    internal Recording Select(CommentaryScene scene, string position = null) =>
        Select(new CommentaryCue(scene, "", 0, 0, position));

    private Recording Choose(string selectedPosition, Predicate<WavePcm> compatible = null, Predicate<Recording> available = null)
    {
        if (!byPosition.TryGetValue(selectedPosition, out var pool) || pool.Count == 0)
            return null;
        var recordings = compatible == null ? pool : pool.FindAll(recording => compatible(recording.Audio));
        if (recordings.Count == 0)
            return null;
        if (pool.Exists(clip => clip.SupersededStarter != null))
        {
            var ordinary = recordings.FindAll(clip => !IsStandby(pool, clip));
            if (ordinary.Count > 0)
                recordings = ordinary;
        }
        if (available != null)
            recordings = recordings.FindAll(available);
        if (recordings.Count == 0)
            return null;
        if (MatchSentenceCount != null && !selectedPosition.StartsWith("names/", StringComparison.Ordinal) &&
            !selectedPosition.StartsWith("named-fragments/", StringComparison.Ordinal))
        {
            var minimum = recordings.Min(recording => MatchSentenceCount(new SpokenLine(recording.SpeechKey)));
            if (minimum >= MatchSentenceLimit)
                return null;
            recordings = recordings.FindAll(recording => MatchSentenceCount(new SpokenLine(recording.SpeechKey)) == minimum);
            if (MatchSentenceExposure != null)
            {
                var exposure = recordings.Min(recording => MatchSentenceExposure(new SpokenLine(recording.SpeechKey)));
                recordings = recordings.FindAll(recording => MatchSentenceExposure(new SpokenLine(recording.SpeechKey)) == exposure);
            }
        }
        var avoid = new HashSet<string>(recent, StringComparer.OrdinalIgnoreCase);
        if (positionHistory.TryGetValue(selectedPosition, out var recentInScene))
            avoid.UnionWith(recentInScene);
        var candidates = recordings.FindAll(recording => !avoid.Contains(recording.Name));
        if (candidates.Count == 0 && recordings.Count > 1)
        {
            var last = recentInScene?.LastOrDefault();
            candidates = recordings.FindAll(recording => !string.Equals(recording.Name, last, StringComparison.OrdinalIgnoreCase));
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
        return DefaultPosition(SharedStarterScene(scene));
    }

    private bool HasClips(string position) =>
        byPosition.TryGetValue(position, out var recordings) && recordings.Count > 0;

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

    internal RecordingCatalog ForMatch(string requested)
    {
        versionInUse = true;
        if (locked != null)
            return locked;
        if (string.IsNullOrEmpty(requested))
            return locked = testRecordings.Snapshot();
        var hasRequested = available.TryGetValue(requested, out var candidate) && candidate.Catalog.Count > 0;
        if (hasRequested && PrefersRequested(requested, candidate))
        {
            return LockVoice(requested, candidate);
        }
        if (previous != null && available.TryGetValue(previous, out var existing) && existing.Catalog.Count > 0)
        {
            lockedVoice = previous;
            return locked = existing.Catalog.Snapshot();
        }
        if (!hasRequested)
        {
            if (testRecordings.Count == 0)
                lockedVoice = requested;
            return locked = testRecordings.Snapshot();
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
        return locked = candidate.Catalog.Snapshot();
    }

    internal RecordingCatalog ForCue(CommentaryCue cue, string requested) =>
        cue.Recordings ??= ForMatch(requested);

    internal void ReadFallbackParts(string requested, BaseVoiceCache cache, IReadOnlyList<BaseVoiceLine> lines)
    {
        if (locked == null && available.TryGetValue(requested, out var candidate) && candidate.Catalog.Count > 0 &&
            PrefersRequested(requested, candidate))
            return;
        var voice = locked == null ? previous : lockedVoice;
        if (voice == null || !available.TryGetValue(voice, out var fallback))
            return;
        var key = LibraryKey(voice);
        if (key == BaseVoiceCache.VoiceKey(requested))
            return;
        var missing = lines.Where(line => !fallback.Catalog.HasRecordingAt(line.Position)).Distinct().ToArray();
        cache.ReadAvailableByKey(key, missing, (line, recording) =>
        {
            if (recording.NamePath != null)
                cache.ProtectNamePath(recording.NamePath);
            fallback.Catalog.Add(line.Scene, recording, line.Position);
            PublishRecordingByKey(key, line, recording);
        });
    }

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

    internal void ReleaseNames()
    {
        foreach (var voice in available.Values)
            voice.Catalog.RemoveNames();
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
