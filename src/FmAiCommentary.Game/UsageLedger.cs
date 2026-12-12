using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal readonly record struct CacheUsage(long? Read, long? Missed, long? Written, long Measured, long Requests)
{
    internal decimal? HitRate => Read + Missed is > 0 ? (decimal?)Read / (Read + Missed) : null;

    internal static int? ValidRead(int? input, int? read) =>
        read is >= 0 && (!input.HasValue || read <= input) ? read : null;

    public static CacheUsage operator +(CacheUsage left, CacheUsage right) => new(
        Sum(left.Read, right.Read), Sum(left.Missed, right.Missed), Sum(left.Written, right.Written),
        left.Measured + right.Measured, left.Requests + right.Requests);

    private static long? Sum(long? left, long? right) =>
        left.HasValue && right.HasValue ? left.Value + right.Value : left ?? right;
}

internal sealed record UsageTotals(DateTime Start, DateTime End, long Matches = 0, long Input = 0, long Output = 0,
    long Voice = 0, long UnknownInput = 0, long UnknownOutput = 0, string Warning = "", bool Readable = true, long UnknownVoice = 0,
    IReadOnlyDictionary<string, long> MissingTextReasons = null, CacheUsage Cache = default, long VoiceRequests = 0)
{
    internal string MissingTextNote() => FormatMissingTextNote(MissingTextReasons);

    internal static string FormatMissingTextNote(IReadOnlyDictionary<string, long> reasons) => reasons is not { Count: > 0 } ? "" :
        "写词缺少用量的原因：" + string.Join("，", reasons.OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key} {pair.Value:N0} 笔")) + "。";

    internal static string Display(decimal value, int digits = 2)
    {
        // At this boundary rounding to two decimal places in 万 first reaches one 亿.
        var (scale, unit) = value switch
        {
            >= 99_999_950m => (100_000_000m, " 亿"),
            >= 10_000_000m => (10_000_000m, " 千万"),
            >= 1_000_000m => (1_000_000m, " 百万"),
            >= 10_000m => (10_000m, " 万"),
            _ => (1m, "")
        };
        var rounded = Math.Round(value / scale, digits, MidpointRounding.AwayFromZero);
        return rounded.ToString("#,0.##", CultureInfo.InvariantCulture) + unit;
    }

    internal static string Fit(decimal value, float width, Func<string, float> measure, string prefix = "", string suffix = "")
    {
        var exact = value.ToString("#,0.##", CultureInfo.InvariantCulture);
        if (measure(prefix + exact + suffix) <= width || value < 10_000m) return exact;
        var exactFitsAlone = measure(exact) <= width;
        if (value < 1_000_000m && exactFitsAlone) return exact;

        string fitsAlone = null;
        var compact = "";
        for (var digits = 2; digits >= 0; digits--)
        {
            var next = Display(value, digits);
            if (next == compact) continue;
            compact = next;
            if (measure(prefix + compact + suffix) <= width) return compact;
            if (fitsAlone == null && measure(compact) <= width) fitsAlone = compact;
        }
        return exactFitsAlone ? exact : fitsAlone ?? compact;
    }
}

internal sealed record MatchModelUsage(string Kind, string Model, long Requests, long Input, long Output,
    long Voice, long MissingInput, long MissingOutput, long MissingVoice, CacheUsage Cache = default)
{
    internal string Amount(long known, long missing) => missing == Requests ? "未记录" :
        known.ToString("N0") + (missing == 0 ? "" : $"（另有 {missing} 笔未记录）");
}

internal sealed record MatchUsage(Guid Id, DateTime Start, string Home, string Away, string Score, MatchModelUsage[] Models,
    IReadOnlyDictionary<string, long> MissingTextReasons = null)
{
    internal string ListTitle => Start.ToString("yyyy-MM-dd HH:mm") + "\n" + Opponents;
    internal string Opponents => (Home ?? "未记录") + " 对 " + (Away ?? "未记录");
}

internal sealed record MatchUsageHistory(MatchUsage[] Matches, string Warning, bool Retry = false)
{
    internal MatchUsage Find(Guid? selected) => selected.HasValue ? Array.Find(Matches, m => m.Id == selected.Value) : null;
}

internal delegate void RecordTextCompletion(int? input, int? output, string reason = null, int? cacheRead = null, int? cacheWrite = null);
internal sealed record TextReceipt(int Status, string RequestId, string ResponseId = null, bool? Stored = null,
    int? Input = null, int? Output = null, int? CacheRead = null, int? CacheWrite = null);
internal sealed record RecordTextDispatch(Guid Id, Func<RecordTextCompletion> Sent, Action<TextReceipt> Receipt, Guid? MatchId = null);

// Append dispatch and completion in the dispatch day's journal. Only the serial worker touches disk.
internal sealed class UsageLedger
{
    private sealed record Entry(Guid Id, DateTime Time, Guid? Match, string Kind, int? Input, int? Output, int? Voice,
        string Model = null, string Home = null, string Away = null, int? HomeScore = null, int? AwayScore = null,
        string UsageReason = null, TextReceipt Receipt = null, int? CacheRead = null, int? CacheWrite = null);
    private readonly object gate = new();
    private readonly string directory;
    private readonly Func<DateTime> clock;
    private readonly Action<string> reportTextUsage;
    private readonly Queue<Entry> unsaved = new();
    private sealed record JournalDay(long Size, DateTime Written, UsageTotals Total, Entry[] Entries);
    private readonly Dictionary<string, JournalDay> daysRead = new();
    private Task tail = Task.CompletedTask;
    private int pendingTextCount;
    private TaskCompletionSource pendingTextFinished;
    private Guid? match;
    private int revision;
    internal int Revision => Volatile.Read(ref revision);

    internal UsageLedger(string directory, Func<DateTime> clock = null, Action<string> reportTextUsage = null)
    {
        this.directory = directory;
        this.clock = clock ?? (() => DateTime.Now);
        this.reportTextUsage = reportTextUsage;
    }

    private enum LoadBoundary { None, Failed, OutsideAfterFailure, Confirmed }
    private LoadBoundary loadBoundary;

    internal bool RetainingFailedLoad
    {
        get { lock (gate) return loadBoundary is LoadBoundary.Failed or LoadBoundary.OutsideAfterFailure; }
    }

    internal void ObserveLoadResult(bool loaded)
    {
        lock (gate)
        {
            if (loaded) pendingTeams = default;
            if (match.HasValue || pendingTeams.Match != Guid.Empty && !loaded)
                loadBoundary = loaded ? LoadBoundary.Confirmed : LoadBoundary.Failed;
            else if (loaded)
                loadBoundary = LoadBoundary.None;
        }
    }

    private long fixture;
    private int previousClock;
    private bool replay;
    private bool finished;

    private (int Home, int Away)? finalScore;
    private (string Home, string Away) teamNames;
    private (long Fixture, Guid Match, string Home, string Away) pendingTeams;

    internal void ObserveMatch(long fixtureId, int gameClock, int home, int away, MatchMode mode, bool kickoff, bool atFullTime = false)
    {
        lock (gate)
        {
            if (mode == MatchMode.Replay) { replay = true; return; }
            if (atFullTime && (fixtureId <= 0 || match.HasValue && fixtureId != fixture)) return;
            var lineup = pendingTeams;
            if (fixtureId > 0 && fixture > 0 && fixtureId != fixture)
            {
                EndMatch();
                if (lineup.Fixture == fixtureId) pendingTeams = lineup;
            }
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
                match = fixtureId > 0 && lineup.Fixture == fixtureId ? lineup.Match : Guid.NewGuid();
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
            // Both callers verified a live terminal result; the preceding frame may have been a replay.
            if (fixtureId <= 0 || fixtureId != fixture || !RequestMatch.HasValue) return;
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

    internal void ObserveTeams(long fixtureId, string home, string away, bool beforeKickoff = false)
    {
        lock (gate)
        {
            if (fixtureId <= 0 || string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(away) || home == away) return;
            if (fixtureId != fixture || !match.HasValue || beforeKickoff && (finished || loadBoundary == LoadBoundary.Confirmed))
            {
                var reserved = pendingTeams.Fixture == fixtureId ? pendingTeams.Match : Guid.NewGuid();
                pendingTeams = (fixtureId, reserved, home, away);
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
        lock (gate)
        {
            if (fixtureId <= 0) return null;
            if (fixtureId == pendingTeams.Fixture) return pendingTeams.Match;
            return fixtureId == fixture ? RequestMatch : null;
        }
    }

    internal RecordTextDispatch BeginText(bool explicitMatch, string model = null, Guid? matchId = null)
        => BeginTextRequest(explicitMatch, model, matchId, "写词用量");

    internal RecordTextDispatch BeginBackgroundSearch(bool explicitMatch, string model, Guid? matchId)
        => BeginTextRequest(explicitMatch, model, matchId, "背景搜索词元用量");

    private RecordTextDispatch BeginTextRequest(bool explicitMatch, string model, Guid? matchId, string logLabel)
    {
        Entry entry;
        lock (gate) entry = new(Guid.NewGuid(), clock(), explicitMatch ? matchId : RequestMatch, "textSent", null, null, null, model);
        var diagnostics = MatchDiagnostics.Current;
        return new(entry.Id, () =>
        {
            lock (gate)
            {
                if (pendingTextCount++ == 0)
                    pendingTextFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Add(entry);
            }
            Entry completed = null;
            var pendingResult = diagnostics?.TrackRequest();
            return (input, output, reason, cacheRead, cacheWrite) =>
            {
                var missingReason = input.HasValue && output.HasValue ? null : reason ?? "服务未返回完整用量";
                var report = entry with { Kind = "textUsage", Input = input, Output = output, UsageReason = missingReason,
                    CacheRead = cacheRead, CacheWrite = cacheWrite };
                lock (gate)
                {
                    var first = completed == null;
                    var merged = first ? report : MergeTextUsage(completed, report);
                    if (merged == completed) return;
                    Add(completed = merged);
                    diagnostics?.Result(entry.Id, merged.UsageReason ?? "已返回用量", merged.Input, merged.Output, merged.CacheRead, merged.CacheWrite);
                    if (!first) return;
                }
                try
                {
                    var status = missingReason == null ? "" : $"，原因：{missingReason}";
                    var match = entry.Match.HasValue ? $"，场次 {entry.Match}" : "";
                    var cache = cacheRead.HasValue || cacheWrite.HasValue
                        ? $"，缓存读取 {cacheRead?.ToString() ?? "未知"} 词元，缓存写入 {cacheWrite?.ToString() ?? "未知"} 词元" : "";
                    reportTextUsage?.Invoke($"{logLabel}：请求 {entry.Id}，发出时间 {entry.Time:O}{match}，输入 {input?.ToString() ?? "未知"} 词元，输出 {output?.ToString() ?? "未知"} 词元{cache}{status}。");
                }
                finally
                {
                    pendingResult?.Dispose();
                    lock (gate)
                        if (--pendingTextCount == 0)
                        {
                            pendingTextFinished.TrySetResult();
                            pendingTextFinished = null;
                        }
                }
            };
        }, receipt =>
        {
            Add(entry with { Kind = "textReceipt", Receipt = receipt });
            reportTextUsage?.Invoke($"{logLabel}：请求 {entry.Id}，收到服务回包，状态 {receipt.Status}" +
                (receipt.RequestId == null ? "" : $"，服务请求号 {receipt.RequestId}") +
                (receipt.ResponseId == null ? "" : $"，服务结果号 {receipt.ResponseId}") + "。");
        }, entry.Match);
    }

    internal Action BeginSpeech(SpeechRequestUsage usage)
    {
        Entry entry;
        lock (gate)
        {
            var owner = usage.Purpose switch
            {
                SpeechPurpose.ConnectionTest or SpeechPurpose.Starter => null,
                SpeechPurpose.Adaptive or SpeechPurpose.PlayerName => usage.MatchId,
                SpeechPurpose.Streaming => usage.MatchId ?? RequestMatch,
                _ => RequestMatch,
            };
            entry = new(usage.RequestId, clock(), owner, "voice", null, null, usage.Characters, usage.Model);
        }
        return () =>
        {
            if (usage.Result != null) return;
            Add(entry);
            if (MatchDiagnostics.Current is { } job) job.SpeechOwner = entry.Match;
        };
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

    internal async Task<(bool Saved, int Pending)> FlushOnExitAsync(TimeSpan completionWait)
    {
        Task pending;
        lock (gate) pending = pendingTextFinished?.Task;
        if (pending != null)
            await Task.WhenAny(pending, Task.Delay(completionWait)).ConfigureAwait(false);

        Task<bool> save;
        int remaining;
        lock (gate)
        {
            remaining = pendingTextCount;
            save = FlushAsync();
        }
        return (await save.ConfigureAwait(false), remaining);
    }

    internal Task<bool> FlushAsync()
    {
        lock (gate)
        {
            var flush = tail.ContinueWith(_ => SavePending(), TaskScheduler.Default);
            tail = flush;
            return flush;
        }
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
        var reasons = new Dictionary<string, long>();
        var total = new UsageTotals(days == 0 ? today : start, today, MissingTextReasons: reasons);
        var saved = SavePending();
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl"))
            {
                if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date < start || date > today) continue;
                var counts = ReadDay(file, date).Total;
                foreach (var (reason, count) in counts.MissingTextReasons)
                    reasons[reason] = reasons.GetValueOrDefault(reason) + count;
                total = total with { Start = date < total.Start ? date : total.Start,
                    Matches = total.Matches + counts.Matches, Input = total.Input + counts.Input,
                    Output = total.Output + counts.Output, Voice = total.Voice + counts.Voice,
                    UnknownInput = total.UnknownInput + counts.UnknownInput, UnknownOutput = total.UnknownOutput + counts.UnknownOutput,
                    UnknownVoice = total.UnknownVoice + counts.UnknownVoice, VoiceRequests = total.VoiceRequests + counts.VoiceRequests,
                    Cache = total.Cache + counts.Cache,
                    Warning = counts.Warning.Length > 0 ? counts.Warning : total.Warning };
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            total = total with { Readable = false, Warning = "用量账暂时无法完整读取，请检查插件目录权限。" };
        }
        return saved ? total : total with { Readable = false, Warning = "部分用量尚未保存，请检查磁盘空间和插件目录权限。" };
    }

    private JournalDay ReadDay(string file, DateTime date)
    {
        var info = new FileInfo(file);
        if (daysRead.TryGetValue(file, out var cached) && cached.Size == info.Length && cached.Written == info.LastWriteTimeUtc)
            return cached;
        long matches = 0, input = 0, output = 0, voice = 0, unknownInput = 0, unknownOutput = 0, unknownVoice = 0;
        long voiceRequests = 0;
        CacheUsage cache = default;
        var warning = "";
        var entries = ReadEntries(file, date, () => warning = DamageWarning).ToArray();
        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case "match": matches++; break;
                case "voice":
                    voiceRequests++;
                    if (entry.Voice.HasValue) voice += entry.Voice.Value;
                    else unknownVoice++;
                    break;
                case "text":
                    cache += ReadCache(entry);
                    if (entry.Input.HasValue) input += entry.Input.Value;
                    else unknownInput++;
                    if (entry.Output.HasValue) output += entry.Output.Value;
                    else unknownOutput++;
                    break;
            }
        }
        var total = new UsageTotals(date, date, matches, input, output, voice, unknownInput, unknownOutput, warning,
            UnknownVoice: unknownVoice, MissingTextReasons: MissingTextReasons(entries), Cache: cache, VoiceRequests: voiceRequests);
        return daysRead[file] = new(info.Length, info.LastWriteTimeUtc, total,
            entries.Where(e => e.Match.HasValue || e.Kind == "match").ToArray());
    }

    private const string DamageWarning = "部分记录受损，下方为可读取的用量。";

    private static CacheUsage ReadCache(Entry entry)
    {
        if (entry.Kind != "text") return default;
        var written = entry.CacheWrite is >= 0 ? entry.CacheWrite : null;
        var read = CacheUsage.ValidRead(entry.Input, entry.CacheRead);
        return entry.Input.HasValue && read.HasValue
            ? new(read, entry.Input - read, written, 1, 1) : new(read == 0 ? 0 : null, null, written, 0, 1);
    }

    private static Entry MergeTextUsage(Entry known, Entry incoming)
    {
        var input = known.Input ?? incoming.Input;
        var output = known.Output ?? incoming.Output;
        var sameInput = !known.Input.HasValue || !incoming.Input.HasValue || known.Input == incoming.Input;
        return known with { Input = input, Output = output,
            CacheRead = CacheUsage.ValidRead(input, known.CacheRead) ??
                (sameInput ? CacheUsage.ValidRead(input, incoming.CacheRead) : null),
            CacheWrite = known.CacheWrite is >= 0 ? known.CacheWrite : sameInput && incoming.CacheWrite is >= 0 ? incoming.CacheWrite : null,
            UsageReason = input.HasValue && output.HasValue ? null : incoming.UsageReason ?? known.UsageReason };
    }

    private static Dictionary<string, long> MissingTextReasons(IEnumerable<Entry> entries) => entries
        .Where(e => e.Kind == "text" && (!e.Input.HasValue || !e.Output.HasValue))
        .GroupBy(e => e.UsageReason ?? "旧记录未注明原因").ToDictionary(reason => reason.Key, reason => reason.LongCount());

    private static IEnumerable<Entry> ReadEntries(string file, DateTime date, Action damaged)
    {
        var seen = new Dictionary<Guid, Entry>();
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            Entry entry;
            try { entry = JsonSerializer.Deserialize<Entry>(line); }
            catch (JsonException) { entry = null; }
            if (entry == null || entry.Id == Guid.Empty || entry.Time.Date != date || entry.Input < 0 || entry.Output < 0 ||
                entry.Receipt?.Input < 0 || entry.Receipt?.Output < 0 ||
                entry.Kind is not ("text" or "textSent" or "textReceipt" or "textUsage" or "match" or "voice" or "details") || entry.Voice < 0 ||
                entry.Kind == "details" && (entry.Match == null || entry.HomeScore < 0 || entry.AwayScore < 0))
            {
                damaged();
                continue;
            }
            if (entry.Kind is "textUsage" or "textReceipt")
            {
                if (!seen.TryGetValue(entry.Id, out var sent) || sent.Time != entry.Time || sent.Match != entry.Match ||
                    sent.Model != entry.Model || sent.Kind is not ("text" or "textSent"))
                {
                    damaged();
                    continue;
                }
                if (entry.Kind == "textReceipt")
                    seen[entry.Id] = MergeTextUsage(sent, entry with
                    {
                        Input = entry.Receipt?.Input, Output = entry.Receipt?.Output, CacheRead = entry.Receipt?.CacheRead,
                        CacheWrite = entry.Receipt?.CacheWrite
                    }) with { Receipt = entry.Receipt };
                else
                    seen[entry.Id] = MergeTextUsage(sent, entry) with { Kind = "text" };
            }
            else seen.TryAdd(entry.Id, entry);
        }
        foreach (var entry in seen.Values)
            yield return entry.Kind == "textSent" ? entry with
            {
                Kind = "text",
                UsageReason = entry.Receipt == null ? "没有结束记录（旧账或仍在等待）" : "已收到服务回包，用量仍待核对"
            } : entry;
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
        var retry = !SavePending();
        var warning = !retry ? "" : "部分用量尚未保存，请检查磁盘空间和插件目录权限。";
        var entries = new List<Entry>();
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl"))
            {
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                {
                    var day = ReadDay(file, date);
                    if (!retry && day.Total.Warning.Length > 0) warning = day.Total.Warning;
                    entries.AddRange(day.Entries);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            retry = true;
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
                    g.LongCount(e => !e.Input.HasValue), g.LongCount(e => !e.Output.HasValue), g.LongCount(e => !e.Voice.HasValue),
                    g.Aggregate(default(CacheUsage), (cache, entry) => cache + ReadCache(entry))))
                .ToArray();
            matches.Add(new(group.Key, opening.Time, details.LastOrDefault(e => e.Home != null)?.Home,
                details.LastOrDefault(e => e.Away != null)?.Away, score == null ? "未记录" : $"{score.HomeScore} 比 {score.AwayScore}",
                models, MissingTextReasons(group)));
        }
        return new(matches.OrderByDescending(m => m.Start).ThenBy(m => m.Id).ToArray(), warning, retry);
    }
}
