using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace FmAiCommentary;

internal readonly record struct RepetitionPlay(string Position, string Statement, bool IsBody, CommentaryScene Scene = default,
    string Sentence = null);
internal readonly record struct RepetitionPlanItem(CommentaryScene Scene, string Position, int Remaining,
    double AverageRepeats, bool Rotation = false, string Retired = null, string SupersededStarter = null);
internal readonly record struct RotationCandidate(CommentaryScene Scene, string Position, string RepeatedStatement, double Share,
    string Sentence);
internal sealed record RepetitionDemand(CommentaryScene Scene, int Count, string[] Inventory, CalloutRole? Role = null);
internal sealed record RepetitionState(long FinishedTotal, RepetitionPlay[][] Matches,
    Dictionary<string, long> RotationMatches,
    Dictionary<string, RepetitionDemand> PendingDemand = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RepetitionPlay[][] SentenceMatches = null);

internal sealed class PlaybackRepetition
{
    private readonly Dictionary<string, long> rotationMatches = new(StringComparer.Ordinal);
    private List<RepetitionPlay> current = new();
    private readonly Queue<List<RepetitionPlay>> sentenceMatches = new();
    private readonly Dictionary<string, string> sentenceAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CommentaryScene Scene, int Count, CalloutRole? Role)> unmet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> shortageInventory = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Position, string Source, int Clock, int Index)> unmetEvents = new();
    private int crossMatchWindow = PluginConfiguration.DefaultCrossMatchWindow;

    internal int CrossMatchWindow
    {
        get => crossMatchWindow;
        set
        {
            crossMatchWindow = value;
            TrimMatches();
        }
    }
    internal int CompletedMatches => sentenceMatches.Count;
    internal long Revision { get; private set; }
    internal long FinishedTotal { get; private set; }

    internal void BeginMatch()
    {
        current = new List<RepetitionPlay>();
        unmetEvents.Clear();
        Revision++;
    }

    internal void Clear(bool preserveCurrent = false)
    {
        if (sentenceMatches.Count > 0)
            Revision++;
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

    internal void Played(RecordingSelection selection, CommentaryScene scene = default)
    {
        AppendPlay(new RepetitionPlay(selection.Position, selection.Clip.Name, IsBody: true, scene, selection.Speech.Full));
    }

    internal void Played(string position, string statement) =>
        AppendPlay(new RepetitionPlay(position, statement, IsBody: true));

    internal void Played(string position, string statement, SpokenLine speech) =>
        AppendPlay(new RepetitionPlay(position, statement, IsBody: true, Sentence: speech.Full));

    internal void RegisterSentence(string statement, string sentence)
    {
        if (!string.IsNullOrWhiteSpace(statement) && !string.IsNullOrWhiteSpace(sentence))
            sentenceAliases[statement] = sentence;
    }

    private string KnownSentence(RepetitionPlay play) => play.Sentence ?? sentenceAliases.GetValueOrDefault(play.Statement);
    private string SentenceOf(RepetitionPlay play) => KnownSentence(play) ?? "legacy:" + play.Statement;

    internal int SentenceCount(SpokenLine speech) => SentenceCount(speech.Full);

    internal int SentenceCount(string sentence) => sentence == null ? 0 :
        current.Count(play => play.IsBody && SentenceOf(play) == sentence);

    internal int SentenceExposure(SpokenLine speech) => sentenceMatches.Count(match =>
        match.Any(play => play.IsBody && SentenceOf(play) == speech.Full));

    internal RecordingSelection Reserve(RecentCommentary recent, RecordingCatalog catalog, CommentaryCue cue, double now,
        int limit, out RecordingSelection rejected, out string shortagePosition, Predicate<RecordingSelection> prefer = null,
        RecordingCatalog currentStock = null, bool replay = false)
    {
        catalog.MatchSentenceCount = SentenceCount;
        catalog.MatchSentenceExposure = SentenceExposure;
        catalog.MatchSentenceLimit = limit;
        var selection = recent.Reserve(catalog, cue, now, out rejected, prefer);
        shortagePosition = null;
        if (!replay && cue.Actor != null)
        {
            var stock = (currentStock ?? catalog).CalloutStock(cue, selection?.Position).ToArray();
            if (stock.Length > 0 && stock.All(pool => pool.Keys.All(key => SentenceCount(key) >= limit)))
            {
                var first = stock[0];
                if (RegisterUnserved(cue, first.Position, first.Keys, first.Scene, first.Role))
                    shortagePosition = first.Position;
            }
        }
        if (selection != null)
            return selection;

        if (MatchCommentary.IsRequiredPlayback(cue))
        {
            catalog.MatchSentenceLimit = int.MaxValue;
            Predicate<RecordingSelection> preferWithinLimit = prefer == null ? null :
                body => SentenceCount(body.Speech) < limit && prefer(body);
            selection = recent.Reserve(catalog, cue, now, out rejected, preferWithinLimit);
            if (selection == null && MatchCommentary.IsScoredGoal(cue.Scene))
            {
                for (var fallback = cue.PlaybackFallback; fallback != null && selection == null; fallback = fallback.PlaybackFallback)
                {
                    fallback.FailedRecordings = cue.FailedRecordings;
                    selection = recent.Reserve(catalog, fallback, now, out _, preferWithinLimit);
                }
                selection ??= rejected;
                rejected = null;
            }
        }

        var position = (selection ?? rejected)?.Position ?? catalog.PositionFor(cue);
        var sentences = catalog.SentenceKeys(position).ToArray();
        if (shortagePosition == null && (rejected == null || MatchCommentary.IsShotOutcome(cue.Scene)) &&
            sentences.Length > 0 && sentences.All(sentence => SentenceCount(sentence) >= limit) &&
            RegisterUnserved(cue, position, sentences, selection?.Scene))
            shortagePosition = position;
        return selection;
    }

    internal bool RegisterUnserved(CommentaryCue cue, string position, IEnumerable<string> existingSentences,
        CommentaryScene? selectionScene = null, CalloutRole? role = null)
    {
        // An exhausted callout and its audible fallback represent the same opportunity.
        var eventPosition = cue.Actor == null ? position : RecordingCatalog.DefaultPosition(cue.Scene);
        if (cue.DedicatedMissing && MissingAudio.CalloutFor(cue).HasValue ||
            MissingAudio.UsesExistingRecordingOnly(position) ||
            !unmetEvents.Add((eventPosition, cue.Source, cue.Clock, cue.SignalIndex)))
            return false;
        if (!shortageInventory.ContainsKey(position))
            shortageInventory[position] = new HashSet<string>(existingSentences, StringComparer.Ordinal);
        var previous = unmet.GetValueOrDefault(position);
        unmet[position] = (selectionScene ?? cue.RecordingScene ?? cue.Scene, previous.Count + 1, role ?? previous.Role);
        Revision++;
        return true;
    }

    internal int CurrentAdditionsNeeded(string position, RecordingCatalog catalog, int limit)
    {
        if (!unmet.TryGetValue(position, out var demand)) return 0;
        return CurrentAdditionsNeeded(position, catalog.SentenceKeys(position, demand.Scene, demand.Role), limit);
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
                unmet[position] = (unmet[position].Scene, demand, unmet[position].Role);
                baseline.UnionWith(supplied);
            }
        }
        return (demand + limit - 1) / limit;
    }

    internal RepetitionPlanItem[] PlanCurrent(RecordingCatalog catalog, int limit) => unmet.ToArray()
        .Where(pair => !pair.Key.StartsWith("live/", StringComparison.Ordinal))
        .Select(pair => new RepetitionPlanItem(pair.Value.Scene, pair.Key,
            CurrentAdditionsNeeded(pair.Key, catalog, limit), pair.Value.Count))
        .Where(item => item.Remaining > 0).OrderByDescending(item => item.AverageRepeats)
        .ThenBy(item => item.Position, StringComparer.Ordinal).ToArray();

    internal RotationCandidate[] SentenceRotations(double minimumShare)
    {
        if (sentenceMatches.Count < CrossMatchWindow)
            return Array.Empty<RotationCandidate>();
        var matches = sentenceMatches.ToArray();
        return matches.SelectMany(match => match.Where(play => play.IsBody && !MissingAudio.UsesExistingRecordingOnly(play.Position))
                .GroupBy(SentenceOf, StringComparer.Ordinal).Select(group => group.Last()))
            .GroupBy(SentenceOf, StringComparer.Ordinal)
            .Select(group => (Play: group.Last(), Share: (double)group.Count() / matches.Length))
            .Where(candidate => candidate.Share >= minimumShare)
            .Select(candidate => new RotationCandidate(candidate.Play.Scene, candidate.Play.Position,
                candidate.Play.Statement, candidate.Share, KnownSentence(candidate.Play)))
            .ToArray();
    }

    private void AppendPlay(RepetitionPlay play)
    {
        current.Add(play);
        if (current.Count == 1)
            RegisterCurrentEntry();
        Revision++;
    }

    private void RegisterCurrentEntry()
    {
        FinishedTotal++;
        sentenceMatches.Enqueue(current);
        TrimMatches();
    }

    private void TrimMatches()
    {
        while (sentenceMatches.Count > CrossMatchWindow)
            sentenceMatches.Dequeue();
    }

    internal void MarkRotated(string voice) => rotationMatches[voice] = FinishedTotal;

    internal bool CanRotate(string voice, int gap) => !rotationMatches.TryGetValue(voice, out var last) ||
        FinishedTotal - last >= gap;

    internal RepetitionPlay[] CurrentReplayPlays() => current.ToArray();

    internal void RestoreReplayHistory(RepetitionState history, RepetitionPlay[] plays, int window)
    {
        CrossMatchWindow = window;
        Restore(history);
        current = new List<RepetitionPlay>(plays);
    }

    internal RepetitionState Export() => new(FinishedTotal,
        sentenceMatches.Select(match => match.ToArray()).ToArray(),
        new Dictionary<string, long>(rotationMatches, StringComparer.Ordinal),
        unmet.ToDictionary(pair => pair.Key, pair => new RepetitionDemand(pair.Value.Scene, pair.Value.Count,
            shortageInventory[pair.Key].ToArray(), pair.Value.Role), StringComparer.OrdinalIgnoreCase));

    internal void Restore(RepetitionState state, bool preserveCurrent = false)
    {
        // Invalidate any plan prepared for the previous save, even if its window was empty.
        var nextRevision = Revision + 1;
        var recentEntries = preserveCurrent ? sentenceMatches.ToArray() : Array.Empty<List<RepetitionPlay>>();
        var recentCount = preserveCurrent ? FinishedTotal : 0;
        Clear(preserveCurrent);
        Revision = nextRevision;
        var history = state?.Matches ?? Array.Empty<RepetitionPlay[]>();
        var silentOrdinals = history.Select((match, index) => (match, index))
            .Where(entry => entry.match.Length == 0)
            .Select(entry => state.FinishedTotal - history.Length + entry.index + 1).ToArray();
        FinishedTotal = (state?.FinishedTotal ?? 0) - silentOrdinals.Length + recentCount;
        foreach (var match in history.Where(match => match.Length > 0).TakeLast(CrossMatchWindow))
            sentenceMatches.Enqueue(new List<RepetitionPlay>(match));
        foreach (var match in recentEntries)
            sentenceMatches.Enqueue(match);
        TrimMatches();
        if (state == null)
            return;
        foreach (var (voice, match) in state.RotationMatches)
            if (match >= 0 && match <= state.FinishedTotal)
                rotationMatches.Add(voice, match - silentOrdinals.Count(ordinal => ordinal <= match));
        foreach (var (position, demand) in state.PendingDemand ?? new Dictionary<string, RepetitionDemand>())
        {
            if (MissingAudio.UsesExistingRecordingOnly(position))
                continue;
            var pending = unmet.GetValueOrDefault(position);
            unmet[position] = (demand.Scene, demand.Count + pending.Count, demand.Role ?? pending.Role);
            if (shortageInventory.TryGetValue(position, out var pendingInventory))
                pendingInventory.UnionWith(demand.Inventory);
            else
                shortageInventory[position] = new HashSet<string>(demand.Inventory, StringComparer.Ordinal);
        }
    }

    internal PlaybackRepetition Snapshot()
    {
        var snapshot = new PlaybackRepetition { CrossMatchWindow = CrossMatchWindow };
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

}

internal sealed class RepeatBacklog
{
    private string voiceKey;
    private readonly List<RepetitionPlanItem> items = new();

    internal void Replace(string voiceKey, IEnumerable<RepetitionPlanItem> plan)
    {
        this.voiceKey = voiceKey;
        items.Clear();
        items.AddRange(plan.Where(item => !MatchIntroduction.IsLineupScene(item.Scene)));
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
