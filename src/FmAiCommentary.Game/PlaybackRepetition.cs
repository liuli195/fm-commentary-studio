using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace FmAiCommentary;

internal readonly record struct RepetitionPlay(string Position, string Statement, bool IsBody, CommentaryScene Scene = default,
    string Sentence = null);
internal readonly record struct RepetitionPlanItem(CommentaryScene Scene, string Position, int Remaining,
    double AverageRepeats, bool Rotation = false, string Retired = null, string SupersededStarter = null, string TargetSentence = null);
internal readonly record struct RotationCandidate(CommentaryScene Scene, string Position, string RepeatedStatement, double Share,
    string Sentence, long QualifiedOrder);
internal sealed record SentenceTotal(RepetitionPlay Play, int Matches, long LastMatch, long LastOrder, long QualifiedOrder,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<long, long> LegacyEntries = null);
internal sealed record RepetitionDemand(CommentaryScene Scene, int Count, string[] Inventory, CalloutRole? Role = null);
internal sealed record RepetitionState(long FinishedTotal, RepetitionPlay[][] Matches,
    Dictionary<string, long> RotationMatches,
    Dictionary<string, RepetitionDemand> PendingDemand = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RepetitionPlay[][] SentenceMatches = null,
    SentenceTotal[] Totals = null);

internal sealed class PlaybackRepetition
{
    private readonly Dictionary<string, long> rotationMatches = new(StringComparer.Ordinal);
    private List<RepetitionPlay> current = new();
    private readonly Queue<List<RepetitionPlay>> sentenceMatches = new();
    private readonly Dictionary<string, string> sentenceAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CommentaryScene Scene, int Count, CalloutRole? Role)> unmet = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> shortageInventory = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string Position, string Source, int Clock, int Index)> unmetEvents = new();
    private readonly Dictionary<string, SentenceTotal> totals = new(StringComparer.Ordinal);
    // Before a delayed read, any one of the first N distinct entries could cross the threshold.
    // Remember their first plays only in memory, never the full sequence of repeated plays.
    private readonly Dictionary<string, List<long>> entryOrders = new(StringComparer.Ordinal);
    // Old saves can predate body keys. Keep their entry ordinals until the catalog supplies aliases.
    private Dictionary<string, Dictionary<long, long>> legacyEntries;
    private long order;
    private double minimumShare = 1;
    internal double MinimumShare
    {
        get => minimumShare;
        set
        {
            if (minimumShare == value) return;
            minimumShare = value;
            RecheckThreshold();
        }
    }

    private void RecheckThreshold()
    {
        foreach (var (key, total) in totals.OrderBy(pair => pair.Value.LastOrder).ToArray())
        {
            var qualifies = (double)total.Matches / CrossMatchWindow >= MinimumShare;
            if (qualifies != (total.QualifiedOrder > 0))
                totals[key] = total with { QualifiedOrder = qualifies ? ++order : 0 };
        }
    }

    private int crossMatchWindow = PluginConfiguration.DefaultCrossMatchWindow;

    internal int CrossMatchWindow
    {
        get => crossMatchWindow;
        set
        {
            if (crossMatchWindow == value) return;
            crossMatchWindow = value;
            RecheckThreshold();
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
        totals.Clear();
        legacyEntries = null;
        if (!preserveCurrent) entryOrders.Clear();
        order = 0;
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
        if (string.IsNullOrWhiteSpace(statement) || string.IsNullOrWhiteSpace(sentence)) return;
        sentenceAliases[statement] = sentence;
        if (!totals.Remove("legacy:" + statement, out var legacy)) return;
        var previous = totals.GetValueOrDefault(sentence);
        var known = sentenceMatches.Count(match => match.Any(play => play.IsBody &&
            !play.Position.StartsWith("live/", StringComparison.Ordinal) && SentenceOf(play) == sentence));
        long firstQualified = 0;
        if (legacyEntries != null && legacyEntries.Remove("legacy:" + statement, out var entries))
        {
            if (legacyEntries.TryGetValue(sentence, out var existing))
                foreach (var (entry, first) in existing)
                    entries[entry] = Math.Min(first, entries.GetValueOrDefault(entry, long.MaxValue));
            legacyEntries[sentence] = entries;
            // Plays after migration are disjoint from the old ordinals, even after another restart.
            var later = (previous?.Matches ?? 0) - (existing?.Count ?? 0);
            known = Math.Max(known, entries.Count + later);
            firstQualified = entries.Values.OrderBy(value => value)
                .Where((_, index) => (double)(index + 1) / CrossMatchWindow >= MinimumShare).FirstOrDefault();
            if (!legacyEntries.Keys.Any(key => key.StartsWith("legacy:", StringComparison.Ordinal))) legacyEntries = null;
        }
        var matches = Math.Max(known, Math.Max(legacy.Matches, previous?.Matches ?? 0));
        var latest = previous != null && previous.LastOrder > legacy.LastOrder ? previous : legacy;
        var qualified = new[] { firstQualified, legacy.QualifiedOrder, previous?.QualifiedOrder ?? 0 }.Where(value => value > 0)
            .DefaultIfEmpty().Min();
        if (qualified == 0 && (double)matches / CrossMatchWindow >= MinimumShare) qualified = latest.LastOrder;
        totals[sentence] = latest with { Play = latest.Play with { Sentence = sentence },
            Matches = matches, QualifiedOrder = qualified };
    }

    private string KnownSentence(RepetitionPlay play) => play.Sentence ?? sentenceAliases.GetValueOrDefault(play.Statement);
    private string SentenceOf(RepetitionPlay play) => KnownSentence(play) ?? "legacy:" + play.Statement;

    internal int SentenceCount(SpokenLine speech) => SentenceCount(speech.Full);

    internal int SentenceCount(string sentence) => sentence == null ? 0 :
        current.Count(play => play.IsBody && SentenceOf(play) == sentence);

    internal int SentenceExposure(SpokenLine speech) => totals.GetValueOrDefault(speech.Full)?.Matches ?? 0;

    internal long? QualifiedOrder(SpokenLine speech) =>
        totals.GetValueOrDefault(speech.Full)?.QualifiedOrder is > 0 and var qualified ? qualified : null;

    internal int RecentSentenceRank(string position, string sentence)
    {
        var global = 0;
        var local = 0;
        foreach (var match in sentenceMatches.Reverse())
        {
            for (var i = match.Count - 1; i >= 0; i--)
            {
                var play = match[i];
                if (!play.IsBody || play.Position.StartsWith("live/", StringComparison.Ordinal)) continue;
                var samePosition = string.Equals(position, play.Position, StringComparison.OrdinalIgnoreCase);
                if ((global < RecordingCatalog.GlobalHistory || samePosition && local < RecordingCatalog.SceneHistory) && SentenceOf(play) == sentence)
                    return global;
                if (samePosition) local++;
                global++;
                if (global >= RecordingCatalog.GlobalHistory && local >= RecordingCatalog.SceneHistory) return int.MaxValue;
            }
        }
        return int.MaxValue;
    }

    internal RecordingSelection Reserve(RecentCommentary recent, RecordingCatalog catalog, CommentaryCue cue, double now,
        int limit, out RecordingSelection rejected, out string shortagePosition, Predicate<RecordingSelection> prefer = null,
        RecordingCatalog currentStock = null, bool replay = false)
    {
        catalog.MatchSentenceCount = SentenceCount;
        catalog.MatchSentenceExposure = SentenceExposure;
        catalog.RecentSentenceRank = RecentSentenceRank;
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
        if (!replay && shortagePosition == null && (rejected == null || MatchCommentary.IsShotOutcome(cue.Scene)) &&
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
        return totals.Values.Where(total => (double)total.Matches / CrossMatchWindow >= minimumShare &&
                !MissingAudio.UsesExistingRecordingOnly(total.Play.Position))
            .OrderBy(total => total.QualifiedOrder == 0 ? total.LastOrder : total.QualifiedOrder)
            .Select(total => new RotationCandidate(total.Play.Scene, total.Play.Position, total.Play.Statement,
                (double)total.Matches / CrossMatchWindow, KnownSentence(total.Play), total.QualifiedOrder))
            .ToArray();
    }

    private void CountEntry(RepetitionPlay play, long entry, bool restoring = false)
    {
        if (!play.IsBody || play.Position.StartsWith("live/", StringComparison.Ordinal)) return;
        var key = SentenceOf(play);
        var prior = totals.GetValueOrDefault(key);
        var matches = (prior?.Matches ?? 0) + (prior?.LastMatch == entry ? 0 : 1);
        var qualified = prior?.QualifiedOrder ?? 0;
        order++;
        if (restoring && legacyEntries != null)
        {
            if (!legacyEntries.TryGetValue(key, out var entries)) legacyEntries[key] = entries = new();
            entries.TryAdd(entry, order);
        }
        if (!restoring && prior?.LastMatch != entry && matches <= CrossMatchWindow)
        {
            if (!entryOrders.TryGetValue(key, out var starts)) entryOrders[key] = starts = new List<long>();
            starts.Add(order);
        }
        if (qualified == 0 && (double)matches / CrossMatchWindow >= MinimumShare) qualified = order;
        totals[key] = new SentenceTotal(play, matches, entry, order, qualified);
    }

    private void AppendPlay(RepetitionPlay play)
    {
        current.Add(play);
        if (current.Count == 1)
            RegisterCurrentEntry();
        CountEntry(play, FinishedTotal);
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

    internal void MarkRotated(string voice, RepetitionPlanItem plan, RecordingCatalog published)
    {
        if (published.IsRegularCandidate(plan.Position, plan.Retired ?? plan.SupersededStarter)) return;
        if (!published.HasActiveSentence(plan.TargetSentence))
        {
            totals.Remove(plan.TargetSentence);
            entryOrders.Remove(plan.TargetSentence);
        }
        MarkRotated(voice);
    }

    internal string RotationDelay(RepetitionPlanItem plan, string voice, int plannedGap, int currentGap,
        RecordingCatalog catalog, int limit, HashSet<string> pending)
    {
        if (pending?.Contains(plan.Position) == true) return "先补首次缺口";
        if (CurrentAdditionsNeeded(plan.Position, catalog, limit) > 0) return "先补单场缺口";
        if (!totals.TryGetValue(plan.TargetSentence, out var target) || (double)target.Matches / CrossMatchWindow < MinimumShare)
            return "尚未达到换新门槛";
        // An unchanged gap still allows the remaining positions in the same batch.
        return currentGap > plannedGap && !CanRotate(voice, currentGap) ? "换新间隔未到" : null;
    }

    internal bool CanRotate(string voice, int gap) => !rotationMatches.TryGetValue(voice, out var last) ||
        FinishedTotal - last >= gap;

    internal RepetitionPlay[] CurrentReplayPlays() => current.ToArray();

    internal void RestoreReplayHistory(RepetitionState history, RepetitionPlay[] plays, int window)
    {
        CrossMatchWindow = window;
        Restore(history);
        current = plays.Length == 0 ? new List<RepetitionPlay>() : sentenceMatches.LastOrDefault() ?? new List<RepetitionPlay>(plays);
    }

    internal RepetitionState Export() => new(FinishedTotal,
        sentenceMatches.Select(match => match.ToArray()).ToArray(),
        new Dictionary<string, long>(rotationMatches, StringComparer.Ordinal),
        unmet.ToDictionary(pair => pair.Key, pair => new RepetitionDemand(pair.Value.Scene, pair.Value.Count,
            shortageInventory[pair.Key].ToArray(), pair.Value.Role), StringComparer.OrdinalIgnoreCase),
        // Keep migration evidence on each body, so replay needs no extra file identifiers.
        Totals: totals.Select(pair => legacyEntries != null && legacyEntries.TryGetValue(pair.Key, out var entries)
            ? pair.Value with { LegacyEntries = new Dictionary<long, long>(entries) } : pair.Value).ToArray());

    internal void Restore(RepetitionState state, bool preserveCurrent = false)
    {
        // Invalidate any plan prepared for the previous save, even if its window was empty.
        var nextRevision = Revision + 1;
        var recentEntries = preserveCurrent ? sentenceMatches.ToArray() : Array.Empty<List<RepetitionPlay>>();
        var recentCount = preserveCurrent ? FinishedTotal : 0;
        var pendingTotals = preserveCurrent ? totals.Values.ToArray() : Array.Empty<SentenceTotal>();
        Clear(preserveCurrent);
        Revision = nextRevision;
        var history = state?.Matches ?? Array.Empty<RepetitionPlay[]>();
        var silentOrdinals = history.Select((match, index) => (match, index))
            .Where(entry => entry.match.Length == 0)
            .Select(entry => state.FinishedTotal - history.Length + entry.index + 1).ToArray();
        FinishedTotal = (state?.FinishedTotal ?? 0) - silentOrdinals.Length + recentCount;
        var completed = FinishedTotal - recentCount;
        var audible = history.Where(match => match.Length > 0).ToArray();
        if (state?.Totals != null)
        {
            foreach (var total in state.Totals)
            {
                var key = SentenceOf(total.Play);
                if (total.LegacyEntries != null)
                {
                    key = total.Play.Sentence ?? "legacy:" + total.Play.Statement;
                    legacyEntries ??= new(StringComparer.Ordinal);
                    legacyEntries[key] = new Dictionary<long, long>(total.LegacyEntries);
                }
                totals[key] = total with { LegacyEntries = null };
                order = Math.Max(order, Math.Max(total.LastOrder, total.QualifiedOrder));
            }
            if (legacyEntries != null)
                foreach (var total in state.Totals)
                    if (total.Play.Sentence == null && sentenceAliases.TryGetValue(total.Play.Statement, out var sentence))
                        RegisterSentence(total.Play.Statement, sentence);
        }
        else
        {
            // The old windows already overlap. Only their merged, audible entries are evidence.
            if (audible.Any(match => match.Any(play => play.IsBody && KnownSentence(play) == null)))
                legacyEntries = new(StringComparer.Ordinal);
            var entry = completed - audible.Length;
            foreach (var match in audible)
            {
                entry++;
                foreach (var play in match) CountEntry(play, entry, restoring: true);
            }
        }
        var offset = order;
        foreach (var pending in pendingTotals)
        {
            var key = SentenceOf(pending.Play);
            var prior = totals.GetValueOrDefault(key);
            var qualified = prior?.QualifiedOrder ?? 0;
            if (qualified == 0 && entryOrders.TryGetValue(key, out var starts))
            {
                for (var i = 0; i < starts.Count; i++)
                {
                    if ((double)((prior?.Matches ?? 0) + i + 1) / CrossMatchWindow < MinimumShare) continue;
                    qualified = offset + starts[i];
                    break;
                }
            }
            if (qualified == 0 && pending.QualifiedOrder > 0) qualified = offset + pending.QualifiedOrder;
            totals[key] = pending with { Matches = pending.Matches + (prior?.Matches ?? 0),
                LastMatch = completed + pending.LastMatch, LastOrder = offset + pending.LastOrder, QualifiedOrder = qualified };
            order = Math.Max(order, Math.Max(offset + pending.LastOrder, qualified));
        }
        RecheckThreshold();
        foreach (var match in audible.TakeLast(CrossMatchWindow))
            sentenceMatches.Enqueue(new List<RepetitionPlay>(match));
        foreach (var match in recentEntries)
            sentenceMatches.Enqueue(match);
        TrimMatches();
        if (state == null)
            return;
        entryOrders.Clear();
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
        var snapshot = new PlaybackRepetition { CrossMatchWindow = CrossMatchWindow, MinimumShare = MinimumShare,
            FinishedTotal = FinishedTotal, order = order };
        foreach (var (key, value) in totals) snapshot.totals.Add(key, value);
        snapshot.legacyEntries = legacyEntries?.ToDictionary(pair => pair.Key, pair => new Dictionary<long, long>(pair.Value));
        foreach (var (key, value) in rotationMatches) snapshot.rotationMatches.Add(key, value);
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
