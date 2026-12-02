using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FmAiCommentary;

internal readonly record struct RepetitionMeasurement(int Matches, int Appeared, int MaxPlays, double AverageRepeats);
internal readonly record struct RepetitionPlay(string Position, string Statement, bool IsBody, CommentaryScene Scene = default,
    string Sentence = null);
internal readonly record struct RepetitionPlanItem(CommentaryScene Scene, string Position, int Remaining,
    double AverageRepeats, bool Rotation = false, string Retired = null, string SupersededStarter = null);
internal readonly record struct RotationCandidate(CommentaryScene Scene, string Position, string RepeatedStatement, double Share);
internal sealed record RepetitionDemand(CommentaryScene Scene, int Count, string[] Inventory);
internal sealed record RepetitionState(long FinishedTotal, RepetitionPlay[][] Matches,
    Dictionary<string, RepetitionPlay?[]> Appearances, Dictionary<string, long> RotationMatches,
    RepetitionPlay[][] SentenceMatches = null, Dictionary<string, RepetitionDemand> PendingDemand = null, string[] CompletedFixtures = null);

internal sealed class PlaybackRepetition
{
    private readonly Queue<List<RepetitionPlay>> finished = new();
    private readonly Dictionary<string, List<RepetitionPlay?>> appearances = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> rotationMatches = new(StringComparer.Ordinal);
    private List<RepetitionPlay> current = new();
    private readonly Queue<List<RepetitionPlay>> sentenceMatches = new();
    private readonly Dictionary<string, string> sentenceAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CommentaryScene Scene, int Count)> unmet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> shortageInventory = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Position, string Source, int Clock, int Index)> unmetEvents = new();
    private readonly HashSet<string> completedFixtures = new(StringComparer.Ordinal);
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
        unmetEvents.Clear();
        counted = false;
        Revision++;
    }

    internal void Clear(bool preserveCurrent = false)
    {
        if (finished.Count > 0)
            Revision++;
        finished.Clear();
        completedFixtures.Clear();
        appearances.Clear();
        rotationMatches.Clear();
        sentenceMatches.Clear();
        FinishedTotal = 0;
        if (!preserveCurrent)
        {
            unmet.Clear();
            shortageInventory.Clear();
            BeginMatch();
        }
    }

    internal bool Played(RecordingSelection selection, CommentaryScene scene = default)
    {
        var statements = selection.History.Where(part => !part.Position.StartsWith("names/", StringComparison.Ordinal))
            .Take(2).ToArray();
        var body = statements.Length == 1 && !statements[0].Position.StartsWith("named-fragments/", StringComparison.Ordinal)
            ? statements[0] : default;
        foreach (var matchPart in selection.History)
            AppendPlay(new RepetitionPlay(matchPart.Position, matchPart.Name, matchPart == body, scene,
                matchPart == body ? SentenceKey(selection.Speech) : null));
        return IsRecordedMatch && statements.Length > 0;
    }

    internal void Played(string position, string statement) =>
        AppendPlay(new RepetitionPlay(position, statement, IsBody: true));

    internal void Played(string position, string statement, SpokenLine speech) =>
        AppendPlay(new RepetitionPlay(position, statement, IsBody: true, Sentence: SentenceKey(speech)));

    internal static string SentenceKey(SpokenLine speech) => speech.WithoutPlayer ?? speech.Full;

    internal void RegisterSentence(string statement, string sentence)
    {
        if (!string.IsNullOrWhiteSpace(statement) && !string.IsNullOrWhiteSpace(sentence))
            sentenceAliases[statement] = sentence;
    }

    private string SentenceOf(RepetitionPlay play) => play.Sentence ??
        sentenceAliases.GetValueOrDefault(play.Statement) ?? "legacy:" + play.Statement;

    internal int SentenceCount(SpokenLine speech) => SentenceCount(SentenceKey(speech));

    internal int SentenceCount(string sentence) => sentence == null ? 0 :
        current.Count(play => play.IsBody && SentenceOf(play) == sentence);

    internal int SentenceExposure(SpokenLine speech) => sentenceMatches.Count(match =>
        match.Any(play => play.IsBody && SentenceOf(play) == SentenceKey(speech)));

    internal int SelectionScore(SpokenLine speech) => SentenceCount(speech) * (CrossMatchWindow + 1) + SentenceExposure(speech);

    internal bool RegisterUnserved(CommentaryCue cue, string position, IEnumerable<string> existingSentences)
    {
        if (!unmetEvents.Add((position, cue.Source, cue.Clock, cue.SignalIndex)))
            return false;
        if (!shortageInventory.ContainsKey(position))
            shortageInventory[position] = new HashSet<string>(existingSentences, StringComparer.Ordinal);
        var previous = unmet.GetValueOrDefault(position);
        unmet[position] = (cue.Scene, previous.Count + 1);
        Revision++;
        return true;
    }

    internal int CurrentAdditionsNeeded(string position, IEnumerable<string> sentences, int limit)
    {
        var demand = unmet.GetValueOrDefault(position).Count;
        if (demand == 0)
            return 0;
        var baseline = shortageInventory[position];
        var supplied = sentences.Distinct(StringComparer.Ordinal).Where(sentence => !baseline.Contains(sentence)).ToArray();
        if (supplied.Length > 0)
        {
            // Credit only capacity that was actually still usable when published; the credit
            // then stays fixed even after this new sentence is heard later in the match.
            demand = Math.Max(0, demand - supplied.Sum(sentence => Math.Max(0, limit - SentenceCount(sentence))));
            if (demand == 0)
            {
                unmet.Remove(position);
                shortageInventory.Remove(position);
            }
            else
            {
                unmet[position] = (unmet[position].Scene, demand);
                baseline.UnionWith(supplied);
            }
        }
        return (demand + limit - 1) / limit;
    }

    internal RepetitionPlanItem[] PlanCurrent(RecordingCatalog catalog, int limit) => unmet.ToArray()
        .Where(pair => !pair.Key.StartsWith("live/", StringComparison.Ordinal))
        .Select(pair => new RepetitionPlanItem(pair.Value.Scene, pair.Key,
            CurrentAdditionsNeeded(pair.Key, catalog.SentenceKeys(pair.Key), limit), pair.Value.Count))
        .Where(item => item.Remaining > 0).OrderByDescending(item => item.AverageRepeats)
        .ThenBy(item => item.Position, StringComparer.Ordinal).ToArray();

    internal RotationCandidate[] SentenceRotations(double minimumShare)
    {
        if (sentenceMatches.Count < CrossMatchWindow)
            return Array.Empty<RotationCandidate>();
        var matches = sentenceMatches.TakeLast(CrossMatchWindow).ToArray();
        return matches.SelectMany(match => match).Where(play => play.IsBody)
            .GroupBy(SentenceOf, StringComparer.Ordinal)
            .Where(group => matches.All(match => match.Count(play => play.IsBody && SentenceOf(play) == group.Key) <= 1))
            .Where(group => (double)matches.Count(match => match.Any(play => play.IsBody && SentenceOf(play) == group.Key)) /
                matches.Length >= minimumShare)
            .Select(group => group.Last()).Select(play => new RotationCandidate(play.Scene, play.Position, play.Statement,
                (double)matches.Count(match => match.Any(item => item.IsBody && SentenceOf(item) == SentenceOf(play))) / matches.Length))
            .ToArray();
    }

    private bool IsRecordedMatch => counted && finished.Count > 0 && ReferenceEquals(finished.Last(), current);

    private void AppendPlay(RepetitionPlay play)
    {
        current.Add(play);
        Revision++;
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

    internal bool FinishMatch(string fixture = null)
    {
        if (counted)
            return false;
        counted = true;
        if (fixture != null && !completedFixtures.Add(fixture))
            return false;
        FinishedTotal++;
        finished.Enqueue(current);
        sentenceMatches.Enqueue(current);
        while (sentenceMatches.Count > CrossMatchWindow)
            sentenceMatches.Dequeue();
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

    internal int LiveAdditionsNeeded(string position, int variants, double target)
    {
        var counts = finished.TakeLast(Window).Select(match => match.Count(play => play.IsBody && play.Position == position)).ToArray();
        if (counts.Length == 0 || Measure(position).AverageRepeats < target)
            return 0;
        var capacity = variants;
        while (counts.Average(count => Math.Max(0, count - capacity)) >= target)
            capacity++;
        return capacity - variants;
    }

    internal void MarkRotated(string voice) => rotationMatches[voice] = FinishedTotal;

    internal bool CanRotate(string voice, int gap) => !rotationMatches.TryGetValue(voice, out var last) ||
        FinishedTotal - last >= gap;

    internal RepetitionState Export() => new(FinishedTotal,
        finished.Select(match => match.Where(IsGeneralPlay).ToArray()).ToArray(),
        appearances.ToDictionary(item => item.Key, item => item.Value.ToArray(), StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, long>(rotationMatches, StringComparer.Ordinal),
        sentenceMatches.Select(match => match.Where(IsGeneralPlay).ToArray()).ToArray(),
        unmet.ToDictionary(pair => pair.Key, pair => new RepetitionDemand(pair.Value.Scene, pair.Value.Count,
            shortageInventory[pair.Key].ToArray()), StringComparer.OrdinalIgnoreCase), completedFixtures.ToArray());

    private static bool IsGeneralPlay(RepetitionPlay play) =>
        !play.Position.StartsWith("names/", StringComparison.Ordinal);

    internal void Restore(RepetitionState state, bool preserveCurrent = false)
    {
        // Invalidate any plan prepared for the previous save, even if its window was empty.
        var nextRevision = Revision + 1;
        Clear(preserveCurrent);
        Revision = nextRevision;
        if (state == null)
            return;
        FinishedTotal = state.FinishedTotal;
        if (state.CompletedFixtures != null)
            foreach (var key in state.CompletedFixtures)
            {
                var legacy = key != null && System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[0-9a-fA-F]{64}-[0-9]+\.json\z");
                completedFixtures.Add(legacy ? key.Substring(65) : key);
            }
        foreach (var match in state.Matches.TakeLast(Window))
            finished.Enqueue(new List<RepetitionPlay>(match));
        foreach (var match in (state.SentenceMatches ?? state.Matches).TakeLast(CrossMatchWindow))
            sentenceMatches.Enqueue(new List<RepetitionPlay>(match));
        foreach (var (position, history) in state.Appearances)
            appearances[position] = history.TakeLast(CrossMatchWindow).ToList();
        foreach (var (voice, match) in state.RotationMatches)
            if (match >= 0 && match <= FinishedTotal)
                rotationMatches.Add(voice, match);
        foreach (var (position, demand) in state.PendingDemand ?? new Dictionary<string, RepetitionDemand>())
        {
            unmet[position] = (demand.Scene, demand.Count + unmet.GetValueOrDefault(position).Count);
            if (shortageInventory.TryGetValue(position, out var pendingInventory))
                pendingInventory.UnionWith(demand.Inventory);
            else
                shortageInventory[position] = new HashSet<string>(demand.Inventory, StringComparer.Ordinal);
        }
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
        foreach (var match in sentenceMatches)
            snapshot.sentenceMatches.Enqueue(new List<RepetitionPlay>(match));
        foreach (var (key, value) in sentenceAliases)
            snapshot.sentenceAliases[key] = value;
        snapshot.current = new List<RepetitionPlay>(current);
        foreach (var (key, value) in unmet)
            snapshot.unmet[key] = value;
        foreach (var (key, value) in shortageInventory)
            snapshot.shortageInventory[key] = new HashSet<string>(value, StringComparer.Ordinal);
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
