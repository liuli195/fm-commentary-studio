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

// Append each completed request once, in its dispatch day's journal. Only the serial worker touches disk.
internal sealed class UsageLedger
{
    private sealed record Entry(Guid Id, DateTime Time, Guid? Match, string Kind, int? Input, int? Output, int? Voice);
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
            if (match.HasValue)
                loadBoundary = loaded ? LoadBoundary.Confirmed : LoadBoundary.Failed;
    }

    private long fixture;
    private int previousClock;
    private bool replay;
    private bool finished;

    internal void ObserveMatch(long fixtureId, int gameClock, int home, int away, MatchMode mode, bool kickoff, bool atFullTime = false)
    {
        lock (gate)
        {
            if (mode == MatchMode.Replay) { replay = true; return; }
            if (fixtureId > 0 && fixture > 0 && fixtureId != fixture) EndMatch();
            if (fixtureId > 0) fixture = fixtureId;
            if (gameClock <= 0 && !kickoff) return;
            // The previous fixture can remain visible after a load. Only a fresh opening consumes that notification.
            if (loadBoundary == LoadBoundary.Confirmed && !kickoff) return;
            var loadedOpening = loadBoundary == LoadBoundary.Confirmed;
            var restartedAfterExit = loadBoundary == LoadBoundary.OutsideAfterFailure && kickoff;
            if (loadedOpening || restartedAfterExit || (kickoff || finished && gameClock > 0) &&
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
            if (match.HasValue) return;
            match = Guid.NewGuid();
            Add(new(match.Value, clock(), match, "match", null, null, null));
        }
    }

    internal void ConfirmFullTime() { lock (gate) finished = true; }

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
        previousClock = 0;
        replay = false;
        finished = false;
    }

    private Guid? RequestMatch => loadBoundary is LoadBoundary.OutsideAfterFailure or LoadBoundary.Confirmed ? null : match;

    internal Action<int?, int?> BeginText(bool test)
    {
        Entry entry;
        lock (gate) entry = new(Guid.NewGuid(), clock(), test ? null : RequestMatch, "text", null, null, null);
        int completed = 0;
        return (input, output) =>
        {
            if (Interlocked.Exchange(ref completed, 1) == 0) Add(entry with { Input = input, Output = output });
        };
    }

    internal Action BeginSpeech(SpeechRequestUsage usage)
    {
        Entry entry;
        lock (gate) entry = new(usage.RequestId, clock(), usage.Purpose == SpeechPurpose.ConnectionTest ? null : RequestMatch,
            "voice", null, null, usage.Characters);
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
        var seen = new HashSet<Guid>();
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            Entry entry;
            try { entry = JsonSerializer.Deserialize<Entry>(line); }
            catch (JsonException) { entry = null; }
            if (entry == null || entry.Id == Guid.Empty || entry.Time.Date != date || entry.Input < 0 || entry.Output < 0 ||
                entry.Kind is not ("text" or "match" or "voice") || entry.Kind == "voice" && !(entry.Voice >= 0))
            {
                warning = "部分记录受损，下方为可读取的用量。";
                continue;
            }
            if (!seen.Add(entry.Id)) continue;
            switch (entry.Kind)
            {
                case "match": matches++; break;
                case "voice": voice += entry.Voice.Value; break;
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
}
