using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FmAiCommentary;

internal readonly record struct RepetitionMeasurement(int Matches, int Appeared, int MaxPlays, double AverageRepeats);
internal readonly record struct RepetitionPlay(string Position, string Statement, bool IsBody, CommentaryScene Scene = default);
internal readonly record struct RepetitionPlanItem(CommentaryScene Scene, string Position, int Remaining,
    double AverageRepeats, bool Rotation = false, string Retired = null, string SupersededStarter = null);
internal readonly record struct RotationCandidate(CommentaryScene Scene, string Position, string RepeatedStatement, double Share);
internal sealed record RepetitionState(long FinishedTotal, RepetitionPlay[][] Matches,
    Dictionary<string, RepetitionPlay?[]> Appearances, Dictionary<string, long> RotationMatches, long[] RecentMatchIds = null);

internal sealed class PlaybackRepetition
{
    private const int RememberedMatchIds = 64;
    private readonly Queue<List<RepetitionPlay>> finished = new();
    private readonly Queue<long> recentMatchIds = new();
    private readonly Dictionary<string, List<RepetitionPlay?>> appearances = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> rotationMatches = new(StringComparer.Ordinal);
    private List<RepetitionPlay> current = new();
    private bool counted;

    internal int Window { get; set; } = 5;
    internal int CrossMatchWindow { get; set; } = 6;
    internal int CompletedMatches => finished.Count;
    internal bool HasCountedCurrent => counted;
    internal long Revision { get; private set; }
    internal long FinishedTotal { get; private set; }

    internal void BeginMatch()
    {
        current = new List<RepetitionPlay>();
        counted = false;
    }

    internal void Clear()
    {
        if (finished.Count > 0)
            Revision++;
        finished.Clear();
        recentMatchIds.Clear();
        appearances.Clear();
        rotationMatches.Clear();
        FinishedTotal = 0;
        BeginMatch();
    }

    internal bool Played(RecordingSelection selection, CommentaryScene scene = default)
    {
        var statements = selection.History.Where(part => !part.Position.StartsWith("names/", StringComparison.Ordinal))
            .Take(2).ToArray();
        var body = statements.Length == 1 && !statements[0].Position.StartsWith("named-fragments/", StringComparison.Ordinal)
            ? statements[0] : default;
        foreach (var matchPart in selection.History)
            AppendPlay(new RepetitionPlay(matchPart.Position, matchPart.Name, matchPart == body, scene));
        return IsRecordedMatch && statements.Length > 0;
    }

    internal void Played(string position, string statement) =>
        AppendPlay(new RepetitionPlay(position, statement, IsBody: true));

    private bool IsRecordedMatch => counted && finished.Count > 0 && ReferenceEquals(finished.Last(), current);

    private void AppendPlay(RepetitionPlay play)
    {
        current.Add(play);
        if (!IsRecordedMatch || !IsGeneralPlay(play))
            return;
        if (play.IsBody)
        {
            var repeated = current.Count(item => item.IsBody && string.Equals(item.Position, play.Position,
                StringComparison.OrdinalIgnoreCase)) > 1;
            if (repeated)
                appearances[play.Position][^1] = null;
            else
                NoteAppearance(play.Position, play);
        }
        Revision++;
    }

    private void NoteAppearance(string position, RepetitionPlay? play)
    {
        if (!appearances.TryGetValue(position, out var history))
            appearances.Add(position, history = new List<RepetitionPlay?>());
        history.Add(play);
        if (history.Count > CrossMatchWindow)
            history.RemoveRange(0, history.Count - CrossMatchWindow);
    }

    internal bool FinishMatch(long matchId = 0)
    {
        if (counted)
            return false;
        counted = true;
        if (matchId > 0)
        {
            if (recentMatchIds.Contains(matchId))
                return false;
            recentMatchIds.Enqueue(matchId);
            if (recentMatchIds.Count > RememberedMatchIds)
                recentMatchIds.Dequeue();
        }
        FinishedTotal++;
        finished.Enqueue(current);
        foreach (var group in current.Where(play => play.IsBody).GroupBy(play => play.Position, StringComparer.OrdinalIgnoreCase))
            NoteAppearance(group.Key, group.Count() == 1 ? group.First() : null);
        Revision++;
        while (finished.Count > Window)
            finished.Dequeue();
        return true;
    }

    internal RepetitionMeasurement Measure(string position)
    {
        var matches = finished.TakeLast(Window).ToArray();
        var appeared = 0;
        var maxPlays = 0;
        var repeats = 0;
        foreach (var match in matches)
        {
            var plays = match.Where(play => play.IsBody &&
                string.Equals(play.Position, position, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (plays.Length == 0)
                continue;
            appeared++;
            maxPlays = Math.Max(maxPlays, plays.Length);
            repeats += plays.Length - plays.Select(play => play.Statement).Distinct(StringComparer.Ordinal).Count();
        }
        return new RepetitionMeasurement(matches.Length, appeared, maxPlays,
            matches.Length == 0 ? 0 : (double)repeats / matches.Length);
    }

    internal void MarkRotated(string voice) => rotationMatches[voice] = FinishedTotal;

    internal bool CanRotate(string voice, int gap) => !rotationMatches.TryGetValue(voice, out var last) ||
        FinishedTotal - last >= gap;

    internal RepetitionState Export() => new(FinishedTotal,
        finished.Select(match => match.Where(IsGeneralPlay).ToArray()).ToArray(),
        appearances.ToDictionary(item => item.Key, item => item.Value.ToArray(), StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, long>(rotationMatches, StringComparer.Ordinal), recentMatchIds.ToArray());

    private static bool IsGeneralPlay(RepetitionPlay play) =>
        !play.Position.StartsWith("names/", StringComparison.Ordinal);

    internal void Restore(RepetitionState state)
    {
        // Invalidate any plan prepared for the previous save, even if its window was empty.
        var nextRevision = Revision + 1;
        Clear();
        Revision = nextRevision;
        if (state == null)
            return;
        FinishedTotal = state.FinishedTotal;
        foreach (var match in state.Matches.TakeLast(Window))
            finished.Enqueue(new List<RepetitionPlay>(match));
        foreach (var id in (state.RecentMatchIds ?? Array.Empty<long>()).Where(id => id > 0).Distinct().TakeLast(RememberedMatchIds))
            recentMatchIds.Enqueue(id);
        foreach (var (position, history) in state.Appearances)
            appearances[position] = history.TakeLast(CrossMatchWindow).ToList();
        foreach (var (voice, match) in state.RotationMatches)
            if (match >= 0 && match <= FinishedTotal)
                rotationMatches.Add(voice, match);
    }

    internal int AdditionsNeeded(string position, RecordingCatalog catalog, double target, int alreadyPreparing = 0,
        CancellationToken cancellation = default)
    {
        var sample = Measure(position);
        if (sample.AverageRepeats < target || !catalog.HasRecordingAt(position))
            return 0;
        var matches = finished.TakeLast(Window).ToArray();
        // Recent-play avoidance can still select a repeat after the pool outgrows one match's play count.
        for (var alternatives = alreadyPreparing; ; alternatives = checked(alternatives + 1))
        {
            cancellation.ThrowIfCancellationRequested();
            if (catalog.PredictRepeats(matches, position, alternatives, cancellation) < target)
                return alternatives - alreadyPreparing;
        }
    }

    internal PlaybackRepetition Snapshot()
    {
        var snapshot = new PlaybackRepetition { Window = Window, CrossMatchWindow = CrossMatchWindow };
        foreach (var match in finished.TakeLast(Window))
            snapshot.finished.Enqueue(new List<RepetitionPlay>(match));
        foreach (var (position, history) in appearances)
            snapshot.appearances.Add(position, history.TakeLast(CrossMatchWindow).ToList());
        return snapshot;
    }

    internal RotationCandidate[] RotationCandidates(double target, double minimumShare)
    {
        var candidates = new List<RotationCandidate>();
        foreach (var (position, history) in appearances)
        {
            var sample = Measure(position);
            var recent = history.TakeLast(CrossMatchWindow).ToArray();
            if (sample.AverageRepeats >= target || sample.Appeared < 2 || sample.MaxPlays > 1 ||
                recent.Length != CrossMatchWindow || recent.Any(play => !play.HasValue))
                continue;
            var dominant = recent.Select(play => play.Value).GroupBy(play => play.Statement, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).First();
            var share = (double)dominant.Count() / recent.Length;
            if (share >= minimumShare)
                candidates.Add(new RotationCandidate(dominant.Last().Scene, position, dominant.Key, share));
        }
        return candidates.OrderByDescending(item => item.Share).ThenBy(item => item.Position, StringComparer.Ordinal).ToArray();
    }

    internal IEnumerable<RepetitionPlanItem> PlanRotations(RecordingCatalog catalog, double target, double minimumShare)
    {
        foreach (var candidate in RotationCandidates(target, minimumShare))
        {
            var (scene, position, repeated, _) = candidate;
            if (!catalog.IsRegularCandidate(position, repeated))
                continue;
            if (catalog.RecordingCount(position) == 1)
                yield return new RepetitionPlanItem(scene, position, 1, 0, Rotation: true);
            else if (catalog.IsAdaptive(position, repeated))
                yield return new RepetitionPlanItem(scene, position, 1, 0, Rotation: true, Retired: repeated,
                    SupersededStarter: catalog.SupersededStarter(position, repeated));
            else
                yield return new RepetitionPlanItem(scene, position, 1, 0, Rotation: true, SupersededStarter: repeated);
        }
    }

    internal RepetitionPlanItem[] Plan(RecordingCatalog catalog, double target,
        CancellationToken cancellation = default) => finished
        .TakeLast(Window).SelectMany(match => match).Where(play => play.IsBody)
        .GroupBy(play => play.Position, StringComparer.OrdinalIgnoreCase)
        .Select(group =>
        {
            var scene = Enum.TryParse<CommentaryScene>(group.Key, true, out var direct) ? direct : group.Last().Scene;
            return new RepetitionPlanItem(scene, group.Key, AdditionsNeeded(group.Key, catalog, target, cancellation: cancellation),
                Measure(group.Key).AverageRepeats);
        })
        .Where(item => item.Remaining > 0)
        .OrderByDescending(item => item.AverageRepeats).ThenBy(item => item.Position, StringComparer.Ordinal)
        .ToArray();
}

internal sealed class RepeatBacklog
{
    private string voiceKey;
    private readonly List<RepetitionPlanItem> items = new();

    internal void Replace(string voiceKey, IEnumerable<RepetitionPlanItem> plan)
    {
        this.voiceKey = voiceKey;
        items.Clear();
        items.AddRange(plan);
    }

    internal RepetitionPlanItem? Next(string voice, Func<RepetitionPlanItem, bool> allowed = null)
    {
        if (voiceKey != voice)
            return null;
        foreach (var item in items)
            if (allowed == null || allowed(item))
                return item;
        return null;
    }

    internal IEnumerable<RepetitionPlanItem> Pending(string voice) =>
        voiceKey == voice ? items : Array.Empty<RepetitionPlanItem>();

    internal HashSet<string> RotatePositions(string voice) => voiceKey == voice
        ? items.Where(item => item.Rotation).Select(item => item.Position).ToHashSet(StringComparer.OrdinalIgnoreCase)
        : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    internal void Complete(string voice, string position)
    {
        if (voiceKey != voice)
            return;
        var index = items.FindIndex(item => string.Equals(item.Position, position, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return;
        var item = items[index];
        if (item.Remaining == 1)
            items.RemoveAt(index);
        else
            items[index] = item with { Remaining = item.Remaining - 1 };
    }
}
