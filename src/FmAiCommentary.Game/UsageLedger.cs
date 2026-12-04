using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record UsageTotals(DateTime Start, DateTime End, long Matches = 0, long Input = 0, long Output = 0,
    long Voice = 0, long UnknownInput = 0, long UnknownOutput = 0, string Warning = "", bool Readable = true)
{
    internal static string Display(decimal n)
    {
        if (n >= 100000000) return (n / 100000000).ToString("0.##") + " 亿";
        if (n >= 10000) return (n / 10000).ToString("0.##") + " 万";
        return n.ToString("#,0.##");
    }
}

internal sealed record MatchModelUsage(string Kind, string Model, long Requests, long Input, long Output,
    long Voice, long MissingInput, long MissingOutput, long MissingVoice)
{
    internal string Amount(long known, long missing) => missing == Requests ? "未记录" :
        known.ToString("N0") + (missing == 0 ? "" : $"（另有 {missing} 笔未记录）");
}

internal sealed record MatchUsage(Guid Id, DateTime Start, string Home, string Away, string Score, MatchModelUsage[] Models)
{
    internal string ListTitle => Start.ToString("yyyy-MM-dd HH:mm") + "\n" + Opponents;
    internal string Opponents => (Home ?? "未记录") + " 对 " + (Away ?? "未记录");
}

internal sealed record MatchUsageHistory(MatchUsage[] Matches, string Warning)
{
    internal MatchUsage Find(Guid? selected) => selected.HasValue ? Array.Find(Matches, m => m.Id == selected.Value) : null;
}

// Append each completed request once, in its dispatch day's journal. Only the serial worker touches disk.
internal sealed class UsageLedger
{
    private sealed record Entry(Guid Id, DateTime Time, Guid? Match, string Kind, int? Input, int? Output, int? Voice,
        string Model = null, string Home = null, string Away = null, int? HomeScore = null, int? AwayScore = null);
    private readonly object gate = new();
    private readonly string directory;
    private readonly Func<DateTime> clock;
    private readonly Queue<Entry> unsaved = new();
    private readonly Dictionary<string, (long Size, DateTime Written, UsageTotals Total)> daysRead = new();
    private Task tail = Task.CompletedTask;
    private Guid? match;
    private int revision;
    internal int Revision => Volatile.Read(ref revision);

    internal UsageLedger(string directory, Func<DateTime> clock = null)
    {
        this.directory = directory;
        this.clock = clock ?? (() => DateTime.Now);
    }

    private enum LoadBoundary { None, Failed, OutsideAfterFailure, Confirmed }
    private LoadBoundary loadBoundary;

    internal void ObserveLoadResult(bool loaded)
    {
        lock (gate)
        {
            if (loaded) pendingTeams = default;
            if (match.HasValue)
                loadBoundary = loaded ? LoadBoundary.Confirmed : LoadBoundary.Failed;
        }
    }

    private long fixture;
    private int previousClock;
    private bool replay;
    private bool finished;

    private (int Home, int Away)? finalScore;
    private (string Home, string Away) teamNames;
    private (long Fixture, string Home, string Away) pendingTeams;

    internal void ObserveMatch(long fixtureId, int gameClock, int home, int away, MatchMode mode, bool kickoff, bool atFullTime = false)
    {
        lock (gate)
        {
            if (mode == MatchMode.Replay) { replay = true; return; }
            var lineup = pendingTeams;
            if (fixtureId > 0 && fixture > 0 && fixtureId != fixture) EndMatch();
            if (fixtureId > 0) fixture = fixtureId;
            if (gameClock <= 0 && !kickoff) return;
            // The previous fixture can remain visible after a load. Only a fresh opening consumes that notification.
            if (loadBoundary == LoadBoundary.Confirmed && !kickoff) return;
            var loadedOpening = loadBoundary == LoadBoundary.Confirmed;
            if (loadedOpening || (kickoff || finished && gameClock > 0) &&
                MatchCommentary.IsNewLiveOpening(gameClock, home, away, mode, previousClock, replay, finished))
            {
                match = null;
                finished = false;
                loadBoundary = LoadBoundary.None;
            }
            if (loadBoundary == LoadBoundary.OutsideAfterFailure) loadBoundary = LoadBoundary.None;
            finished |= atFullTime;
            previousClock = gameClock;
            replay = false;
            if (!match.HasValue)
            {
                match = Guid.NewGuid();
                teamNames = default;
                finalScore = null;
                Add(new(match.Value, clock(), match, "match", null, null, null));
                pendingTeams = default;
                if (fixtureId > 0 && lineup.Fixture == fixtureId)
                    ObserveTeams(fixtureId, lineup.Home, lineup.Away);
            }
            if (atFullTime) RecordFinalScore(home, away);
        }
    }

    internal void ConfirmFullTime(long fixtureId, int home, int away)
    {
        lock (gate)
        {
            if (fixtureId <= 0 || fixtureId != fixture || !RequestMatch.HasValue || replay) return;
            finished = true;
            RecordFinalScore(home, away);
        }
    }

    private void RecordFinalScore(int home, int away)
    {
        if (home < 0 || away < 0 || finalScore == (home, away)) return;
        finalScore = (home, away);
        Add(new(Guid.NewGuid(), clock(), match, "details", null, null, null, HomeScore: home, AwayScore: away));
    }

    internal void ObserveTeams(long fixtureId, string home, string away)
    {
        lock (gate)
        {
            if (fixtureId <= 0 || string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(away) || home == away) return;
            if (fixtureId != fixture || !match.HasValue)
            {
                pendingTeams = (fixtureId, home, away);
                return;
            }
            if (!RequestMatch.HasValue || replay || teamNames == (home, away)) return;
            teamNames = (home, away);
            Add(new(Guid.NewGuid(), clock(), match, "details", null, null, null, Home: home, Away: away));
        }
    }

    internal void ObserveExit(bool outsideMatch, bool loadingSave, bool atMainMenu = false)
    {
        if (!outsideMatch || loadingSave) return;
        lock (gate)
        {
            if (!atMainMenu && loadBoundary == LoadBoundary.Confirmed) return;
            if (!atMainMenu && loadBoundary is LoadBoundary.Failed or LoadBoundary.OutsideAfterFailure)
                loadBoundary = LoadBoundary.OutsideAfterFailure;
            else EndMatch();
        }
    }

    // Called while holding gate.
    private void EndMatch()
    {
        match = null;
        loadBoundary = LoadBoundary.None;
        fixture = 0;
        pendingTeams = default;
        previousClock = 0;
        replay = false;
        finished = false;
    }

    private Guid? RequestMatch => loadBoundary is LoadBoundary.OutsideAfterFailure or LoadBoundary.Confirmed ? null : match;

    internal Guid? MatchForFixture(long fixtureId)
    {
        lock (gate) return fixtureId > 0 && fixtureId == fixture ? RequestMatch : null;
    }

    internal Action<int?, int?> BeginText(bool explicitMatch, string model = null, Guid? matchId = null)
    {
        Entry entry;
        lock (gate) entry = new(Guid.NewGuid(), clock(), explicitMatch ? matchId : RequestMatch, "text", null, null, null, model);
        int completed = 0;
        return (input, output) =>
        {
            if (Interlocked.Exchange(ref completed, 1) == 0) Add(entry with { Input = input, Output = output });
        };
    }

    internal Action BeginSpeech(SpeechRequestUsage usage)
    {
        Entry entry;
        lock (gate)
        {
            var owner = usage.Purpose switch
            {
                SpeechPurpose.ConnectionTest or SpeechPurpose.Starter => null,
                SpeechPurpose.Adaptive => usage.MatchId,
                _ => RequestMatch,
            };
            entry = new(usage.RequestId, clock(), owner, "voice", null, null, usage.Characters, usage.Model);
        }
        return () => { if (usage.Result == null) Add(entry); };
    }

    private void Add(Entry entry)
    {
        lock (gate)
        {
            tail = tail.ContinueWith(_ =>
            {
                unsaved.Enqueue(entry);
                SavePending();
            }, TaskScheduler.Default);
            Interlocked.Increment(ref revision);
        }
    }

    private bool SavePending()
    {
        try
        {
            while (unsaved.TryPeek(out var entry))
            {
                Directory.CreateDirectory(directory);
                var file = Path.Combine(directory, entry.Time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
                // A leading newline isolates a previous partial write, including after an unclean exit.
                File.AppendAllText(file, "\n" + JsonSerializer.Serialize(entry) + "\n");
                unsaved.Dequeue();
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal Task<UsageTotals> ReadAsync(int days)
    {
        lock (gate)
        {
            var today = clock().Date;
            var read = tail.ContinueWith(_ => Read(days, today), TaskScheduler.Default);
            tail = read;
            return read;
        }
    }

    private UsageTotals Read(int days, DateTime today)
    {
        var start = days == 0 ? DateTime.MinValue : today.AddDays(1 - days);
        var total = new UsageTotals(days == 0 ? today : start, today);
        var saved = SavePending();
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl"))
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date < start || date > today) continue;
                var info = new FileInfo(file);
                if (!daysRead.TryGetValue(file, out var day) || day.Size != info.Length || day.Written != info.LastWriteTimeUtc)
                {
                    day = (info.Length, info.LastWriteTimeUtc, ReadDay(file, date));
                    daysRead[file] = day;
                }
                var counts = day.Total;
                total = total with { Start = date < total.Start ? date : total.Start,
                    Matches = total.Matches + counts.Matches, Input = total.Input + counts.Input,
                    Output = total.Output + counts.Output, Voice = total.Voice + counts.Voice,
                    UnknownInput = total.UnknownInput + counts.UnknownInput, UnknownOutput = total.UnknownOutput + counts.UnknownOutput,
                    Warning = counts.Warning.Length > 0 ? counts.Warning : total.Warning };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            total = total with { Readable = false, Warning = "用量账暂时无法完整读取，请检查插件目录权限。" };
        }
        return saved ? total : total with { Readable = false, Warning = "部分用量尚未保存，请检查磁盘空间和插件目录权限。" };
    }

    private static UsageTotals ReadDay(string file, DateTime date)
    {
        long matches = 0, input = 0, output = 0, voice = 0, unknownInput = 0, unknownOutput = 0;
        var warning = "";
        foreach (var entry in ReadEntries(file, date, () => warning = DamageWarning))
        {
            switch (entry.Kind)
            {
                case "match": matches++; break;
                case "voice": voice += entry.Voice ?? 0; break;
                case "text":
                    if (entry.Input.HasValue) input += entry.Input.Value;
                    else unknownInput++;
                    if (entry.Output.HasValue) output += entry.Output.Value;
                    else unknownOutput++;
                    break;
            }
        }
        return new(date, date, matches, input, output, voice, unknownInput, unknownOutput, warning);
    }

    private const string DamageWarning = "部分记录受损，下方为可读取的用量。";

    private static IEnumerable<Entry> ReadEntries(string file, DateTime date, Action damaged)
    {
        var seen = new HashSet<Guid>();
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            Entry entry;
            try { entry = JsonSerializer.Deserialize<Entry>(line); }
            catch (JsonException) { entry = null; }
            if (entry == null || entry.Id == Guid.Empty || entry.Time.Date != date || entry.Input < 0 || entry.Output < 0 ||
                entry.Kind is not ("text" or "match" or "voice" or "details") || entry.Voice < 0 ||
                entry.Kind == "details" && (entry.Match == null || entry.HomeScore < 0 || entry.AwayScore < 0))
            {
                damaged();
                continue;
            }
            if (entry.Kind == "voice" && !entry.Voice.HasValue) damaged();
            if (seen.Add(entry.Id)) yield return entry;
        }
    }

    internal Task<MatchUsageHistory> ReadMatchesAsync()
    {
        lock (gate)
        {
            var read = tail.ContinueWith(_ => ReadMatches(), TaskScheduler.Default);
            tail = read;
            return read;
        }
    }

    private MatchUsageHistory ReadMatches()
    {
        var warning = SavePending() ? "" : "部分用量尚未保存，请检查磁盘空间和插件目录权限。";
        var entries = new List<Entry>();
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl"))
            {
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                    entries.AddRange(ReadEntries(file, date, () => warning = DamageWarning));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warning = "用量账暂时无法完整读取，请检查插件目录权限。";
        }
        var matches = new List<MatchUsage>();
        foreach (var group in entries.Where(e => e.Match.HasValue || e.Kind == "match")
            .DistinctBy(e => e.Id).GroupBy(e => e.Kind == "match" ? e.Id : e.Match.Value))
        {
            var opening = group.FirstOrDefault(e => e.Kind == "match");
            if (opening == null) continue;
            var details = group.Where(e => e.Kind == "details").OrderBy(e => e.Time).ToArray();
            var score = details.LastOrDefault(e => e.HomeScore.HasValue && e.AwayScore.HasValue);
            var models = group.Where(e => e.Kind is "text" or "voice")
                .GroupBy(e => (e.Kind, Model: string.IsNullOrWhiteSpace(e.Model) ? null : e.Model))
                .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Model, StringComparer.Ordinal)
                .Select(g => new MatchModelUsage(g.Key.Kind, g.Key.Model, g.LongCount(),
                    g.Sum(e => (long)(e.Input ?? 0)), g.Sum(e => (long)(e.Output ?? 0)), g.Sum(e => (long)(e.Voice ?? 0)),
                    g.LongCount(e => !e.Input.HasValue), g.LongCount(e => !e.Output.HasValue), g.LongCount(e => !e.Voice.HasValue)))
                .ToArray();
            matches.Add(new(group.Key, opening.Time, details.LastOrDefault(e => e.Home != null)?.Home,
                details.LastOrDefault(e => e.Away != null)?.Away, score == null ? "未记录" : $"{score.HomeScore} 比 {score.AwayScore}", models));
        }
        return new(matches.OrderByDescending(m => m.Start).ThenBy(m => m.Id).ToArray(), warning);
    }
}
