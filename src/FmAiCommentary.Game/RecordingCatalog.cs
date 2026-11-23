using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal sealed class Recording
{
    internal string Name { get; }
    internal WavePcm Audio { get; }

    internal Recording(string name, WavePcm audio)
    {
        Name = name;
        Audio = audio;
    }
}

internal sealed record RecordingSelection(Recording Clip, (string Position, string Name)[] History);

internal sealed class RecordingCatalog
{
    private const int GlobalHistory = 20;
    private const int SceneHistory = 8;
    private readonly Random random;
    private readonly bool shareStarterRecordings;
    private readonly Dictionary<string, List<Recording>> byPosition = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<string>> positionHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> recent = new();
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

    internal void Add(CommentaryScene scene, string name, WavePcm audio, string position = null)
    {
        position ??= DefaultPosition(scene);
        RegisterPosition(position);
        byPosition[position].Add(new Recording(name, audio));
        Count++;
    }

    internal bool HasRecording(CommentaryCue cue) =>
        CompatibleFormat(cue.AudioParts) != null ||
        !cue.RequiresParts && byPosition.TryGetValue(ResolvePosition(cue.Scene, cue.AudioPosition), out var recordings) && recordings.Count > 0;

    internal Recording Select(CommentaryCue cue)
    {
        var selection = Reserve(cue);
        if (selection == null)
            return null;
        MarkPlayed(selection);
        return selection.Clip;
    }

    internal RecordingSelection Reserve(CommentaryCue cue)
    {
        if (CompatibleFormat(cue.AudioParts) is not { } format)
        {
            if (cue.RequiresParts)
                return null;
            var position = ResolvePosition(cue.Scene, cue.AudioPosition);
            var recording = Choose(position);
            return recording == null ? null : new RecordingSelection(recording, new[] { (position, recording.Name) });
        }
        var parts = cue.AudioParts.Select(position => (Position: position, Clip: Choose(position, audio =>
            (audio.Channels, audio.SampleRate) == format))).ToArray();
        var name = string.Join(" + ", parts.Select(part => part.Clip.Name));
        var clip = parts.Length == 1 ? parts[0].Clip : new Recording(name, WavePcm.Join(parts.Select(part => part.Clip.Audio).ToArray()));
        return new RecordingSelection(clip, parts.Select(part => (part.Position, part.Clip.Name)).ToArray());
    }

    internal void MarkPlayed(RecordingSelection selection)
    {
        foreach (var (position, name) in selection.History)
        {
            if (!positionHistory.TryGetValue(position, out var recentInScene))
            {
                recentInScene = new Queue<string>();
                positionHistory.Add(position, recentInScene);
            }
            Remember(recent, name, GlobalHistory);
            Remember(recentInScene, name, SceneHistory);
        }
    }

    private (int Channels, int SampleRate)? CompatibleFormat(IReadOnlyList<string> parts)
    {
        if (parts == null || parts.Count == 0 || !byPosition.TryGetValue(parts[0], out var first))
            return null;
        foreach (var format in first.Select(recording => (recording.Audio.Channels, recording.Audio.SampleRate)).Distinct())
            if (parts.All(position => byPosition.TryGetValue(position, out var recordings) &&
                                      recordings.Exists(recording => (recording.Audio.Channels, recording.Audio.SampleRate) == format)))
                return format;
        return null;
    }

    internal Recording Select(CommentaryScene scene, string position = null) =>
        Select(new CommentaryCue(scene, "", 0, 0, position));

    private Recording Choose(string selectedPosition, Predicate<WavePcm> compatible = null)
    {
        if (!byPosition.TryGetValue(selectedPosition, out var recordings) || recordings.Count == 0)
            return null;
        if (compatible != null)
            recordings = recordings.FindAll(recording => compatible(recording.Audio));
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

    private static CommentaryScene SharedStarterScene(CommentaryScene scene) => scene switch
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
    private string previous;
    private string remembered;
    private long matchId;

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
        if (locked != null)
            return locked;
        if (string.IsNullOrEmpty(requested))
            return locked = testRecordings.Snapshot();
        var hasRequested = available.TryGetValue(requested, out var candidate) && candidate.Catalog.Count > 0;
        if (hasRequested && (candidate.Complete || previous == requested))
        {
            return LockVoice(requested, candidate);
        }
        if (previous != null && available.TryGetValue(previous, out var existing) && existing.Catalog.Count > 0)
            return locked = existing.Catalog.Snapshot();
        if (!hasRequested)
            return locked = testRecordings.Snapshot();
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
        return locked = candidate.Catalog.Snapshot();
    }

    internal void ResetMatch() => locked = null;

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
