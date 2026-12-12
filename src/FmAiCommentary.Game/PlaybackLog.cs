using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class PlaybackLog
{
    internal const int CapacityBytes = 32 * 1024 * 1024;
    private const string Rollover = "较早日志已按容量上限淘汰。";
    private const string TimestampSeparator = " | ";
    internal const string DraftPrefix = "写词文稿：";
    internal const string EvidencePrefix = "重放证据：";
    internal static readonly JsonSerializerOptions EvidenceJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    private static readonly Regex PrivateProperty = new(
        @"^(?:authorization|bearer|api[-_ ]?key|access[-_ ]?token|client[-_ ]?secret|密钥|令牌)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PrivateField = new(
        @"(?i)://|\\|[a-z]:/|/(?:users|home|tmp|mnt|var|private)/|(?:authorization|bearer|api[-_ ]?key|access[-_ ]?token|client[-_ ]?secret)\s*[""':=： ]|(?:密钥|令牌)\s*[:=：]",
        RegexOptions.CultureInvariant);
    private static readonly Regex RecordCategory = new(@"^[\p{IsCJKUnifiedIdeographs}]{1,20}(?=：)", RegexOptions.CultureInvariant);
    private static readonly Regex LegacyEvent = new(
        @"^已读到比赛事件：[A-Za-z0-9_]+，-?\d+，编号 \d+(?:，场次 [0-9a-f]{32}，[0-9T:+.\-]+，运行秒 [0-9.]+，模式 [A-Za-z0-9_]+，快进 (?:True|False))?$",
        RegexOptions.CultureInvariant);
    private static readonly Regex LegacyState = new(
        @"^(?:比赛播放状态：[A-Za-z0-9_]+，速度 [0-9.,]+，\d+|现场比分：\d+ 比 \d+，比赛时刻 \d+，[A-Za-z0-9_]+|插件已加载，[0-9T:+.\-]+)(?:，场次 [a-f0-9]{32})?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex LegacyPlayback = new(
        @"^(?:播放时序：[0-9T:+.\-]+，运行秒 [0-9.]+，[^\s，]{1,12}，[A-Za-z0-9_]+，[A-Za-z0-9_\-]+，比赛时刻 -?\d+(?:，候选 \d+，(?:回放)?事件 (?:未取得|\d+)(?:，原候选 \d+)?，场次 [0-9a-f]{32})?|已开播：[A-Za-z0-9_\-.]+\.wav，[A-Za-z0-9_]+，[A-Za-z0-9_\-]+，\d+)",
        RegexOptions.CultureInvariant);

    private static readonly Regex LegacyMetadata = new(
        @"^(?:比赛资料：场次 [a-f0-9]{32}，游戏场次 (?:未取得|\d+)，日期 (?:未取得|[\d\-]+)，主队 [\p{L}\p{N} .&()（）·'’\-]{1,96}，客队 [\p{L}\p{N} .&()（）·'’\-]{1,96}，赛事 [\p{L}\p{N} .&()（）·'’\-]{1,96}|插件开始加载：[0-9T:+.\-]+，插件 [\da-zA-Z.\-]+，加载器 [\da-zA-Z.\-]+，应用版本 (?:未取得|[\da-zA-Z.\-]+)，引擎 (?:未取得|[\da-zA-Z.\-]+)|游戏版本：[\da-zA-Z.+\-]+)$",
        RegexOptions.CultureInvariant);

    private readonly string path;
    private readonly Action<string> warn;
    private readonly int maxBytes;
    private readonly MatchLogArchive archive;
    private readonly Dictionary<Guid, int> droppedMatchEntries = new();
    private readonly Dictionary<Guid, int> matchActivities = new();
    private readonly Dictionary<Guid, (double Second, bool Complete, string Reason)> pendingMatchEnds = new();
    private readonly HashSet<Guid> queuedMatchEnds = new();
    private readonly TimeSpan writeRetry;
    private readonly int pendingLimit;
    private readonly object fileGate = new();
    private readonly CancellationTokenSource shutdownRetry = new();
    private readonly LogFileAppend fileAppend = new();
    private const int SnapshotWaitSeconds = 5;
    private const int PendingSnapshotLimit = 8;
    private int unwritten;
    private readonly object submissionGate = new();
    private sealed record Evidence(Guid Match, long Order, double Second, string Kind, object Data, bool? Complete = null);
    private sealed record QueuedRecord(string Message, TaskCompletionSource<string[]> Snapshot, int Entries,
        Evidence Evidence, bool CountsTowardLimit, bool GapNotice = false, bool SealedOnly = false);
    private readonly LinkedList<QueuedRecord> pending = new();
    private int pendingCount, dropped, draining, pendingSnapshots, queuedGapNotices;
    private bool abandonedAtExit;
    private long evidenceOrder;

    internal PlaybackLog(string path, Action<string> warn, int maxBytes = CapacityBytes, TimeSpan? writeRetry = null,
        int pendingLimit = 4096, bool wholeMatches = false)
    {
        this.path = path;
        this.warn = warn;
        this.maxBytes = maxBytes;
        this.writeRetry = writeRetry ?? TimeSpan.FromSeconds(2);
        this.pendingLimit = pendingLimit;
        if (wholeMatches)
            archive = new MatchLogArchive(path, maxBytes, warn, fileAppend);
    }

    internal void Enqueue(string message) => EnqueueMessage(SingleLine(message));

    internal void EnqueueEvidence(Guid match, double second, string kind, object data) =>
        EnqueueMessage(EvidencePrefix, match, second, kind, data);

    internal IDisposable TrackMatchActivity(Guid match)
    {
        lock (submissionGate)
            matchActivities[match] = matchActivities.GetValueOrDefault(match) + 1;
        return new MatchActivity(() => FinishActivity(match));
    }

    internal void FinishMatch(Guid match, double second, bool complete, string reason)
    {
        lock (submissionGate)
        {
            if (matchActivities.ContainsKey(match))
                pendingMatchEnds[match] = (second, complete, reason);
            else
                EnqueueMessage(EvidencePrefix, match, second, "match-end", new { complete, reason }, complete);
        }
    }

    private void FinishActivity(Guid match)
    {
        lock (submissionGate)
        {
            if (matchActivities[match] > 1)
                matchActivities[match]--;
            else
            {
                matchActivities.Remove(match);
                if (pendingMatchEnds.Remove(match, out var end))
                    FinishMatch(match, end.Second, end.Complete, end.Reason);
            }
        }
    }

    private sealed class MatchActivity : IDisposable
    {
        private Action onClose;
        internal MatchActivity(Action close) => onClose = close;
        public void Dispose() => Interlocked.Exchange(ref onClose, null)?.Invoke();
    }

    internal void EnqueueMatchText(Guid match, string message) => EnqueueMessage(SingleLine(message), match);

    private void EnqueueMessage(string message, Guid match = default, double second = 0, string kind = null, object data = null,
        bool? complete = null)
    {
        var utc = DateTimeOffset.UtcNow;
        lock (submissionGate)
        {
            if (complete.HasValue && !queuedMatchEnds.Add(match))
                return;
            if (complete.HasValue || pendingCount < pendingLimit)
            {
                QueueDropNotice();
                var evidence = kind == null && match == Guid.Empty ? null :
                    new Evidence(match, ++evidenceOrder, second, kind, data, complete);
                QueueLine($"{utc:O}{TimestampSeparator}{message}", evidence: evidence, countsTowardLimit: !complete.HasValue);
            }
            else if (archive != null && match != Guid.Empty)
                droppedMatchEntries[match] = droppedMatchEntries.GetValueOrDefault(match) + 1;
            else
                dropped++;
        }
        StartDrain();
    }

    private void WriteEvidence(string prefix, Evidence evidence)
    {
        if (evidence.Kind == null)
        {
            Write(prefix, match: evidence.Match);
            return;
        }
        var record = new JsonObject
        {
            ["version"] = 1, ["match"] = evidence.Match, ["order"] = evidence.Order,
            ["second"] = evidence.Second, ["kind"] = evidence.Kind,
        };
        try
        {
            record["data"] = JsonSerializer.SerializeToNode(evidence.Data, EvidenceJson);
            var complete = evidence.Complete;
            if (archive != null && complete == true && !archive.CanFinish(evidence.Match))
            {
                complete = false;
                record["data"]["complete"] = false;
                record["data"]["reason"] = "比赛日志缺少起止记录或部分内容";
            }
            RemovePrivateEvidence(record);
            Write(prefix + record.ToJsonString(EvidenceJson), alreadyFiltered: true,
                match: evidence.Match, complete: complete, gap: evidence.Kind == "capture-gap", kind: evidence.Kind);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            // Keep the field and ordering gap attached to the match without writing the failed payload.
            record.Remove("data");
            record["error"] = error.GetType().Name;
            if (!double.IsFinite(evidence.Second))
                record.Remove("second");
            Write(prefix + record.ToJsonString(EvidenceJson), alreadyFiltered: true,
                match: evidence.Match, complete: evidence.Complete.HasValue ? false : null, gap: true, kind: evidence.Kind);
        }
    }

    internal static string NewExportFileName() => $"解说诊断-{DateTime.Now:yyyy-MM-dd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..8]}.log";

    internal async Task<string> ExportAsync(string directory, string fileName = null)
    {
        var requestedName = fileName ?? NewExportFileName();
        if (Path.GetFileName(requestedName) != requestedName || !requestedName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("诊断日志文件名无效。", nameof(fileName));
        var request = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        LinkedListNode<QueuedRecord> snapshot;
        lock (submissionGate)
        {
            if (pendingSnapshots >= PendingSnapshotLimit)
                throw new IOException("已有诊断日志正在等待导出，请在写入恢复后再试。");
            var newGapNotices = droppedMatchEntries.Count + (dropped > 0 ? 1 : 0);
            var sealedOnly = newGapNotices > 0 && queuedGapNotices + newGapNotices > pendingLimit;
            if (!sealedOnly)
                QueueDropNotice();
            pendingSnapshots++;
            snapshot = pending.AddLast(new QueuedRecord(null, request, 0, null, false, SealedOnly: sealedOnly));
        }
        StartDrain();
        if (snapshot.Value.SealedOnly ||
            await Task.WhenAny(request.Task, Task.Delay(TimeSpan.FromSeconds(SnapshotWaitSeconds))).ConfigureAwait(false) != request.Task)
        {
            await Task.Run(() => ReadSnapshot(request, sealedOnly: true)).ConfigureAwait(false);
            RemovePending(snapshot);
        }
        var source = await request.Task.ConfigureAwait(false);
        return await Task.Run(() => SaveExport(directory, requestedName, source)).ConfigureAwait(false);
    }

    private void StartDrain()
    {
        if (Interlocked.CompareExchange(ref draining, 1, 0) == 0)
            _ = Task.Run(Drain);
    }

    private async Task Drain()
    {
        var writeBlocked = false;
        try
        {
            do
            {
                while (FirstPending() is { } node)
                {
                    var item = node.Value;
                    if (item.Snapshot != null)
                    {
                        ReadSnapshot(item.Snapshot, item.SealedOnly);
                        RemovePending(node);
                        continue;
                    }

                    try
                    {
                        lock (fileGate)
                        {
                            if (item.Evidence != null)
                                WriteEvidence(item.Message, item.Evidence);
                            else
                                Write(item.Message);
                        }
                        writeBlocked = false;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        if (!writeBlocked)
                        {
                            warn($"{DateTimeOffset.Now:O} 无法写入播报日志，步骤 {item.Evidence?.Kind ?? "文字记录"}，" +
                                $"{error.GetType().Name}，系统错误码 {error.HResult & 0xffff}。");
                            writeBlocked = true;
                        }
                        if (writeRetry > TimeSpan.Zero && !shutdownRetry.IsCancellationRequested)
                        {
                            try { await Task.Delay(writeRetry, shutdownRetry.Token).ConfigureAwait(false); }
                            catch (OperationCanceledException) { }
                            continue;
                        }
                        abandonedAtExit |= shutdownRetry.IsCancellationRequested;
                        lock (fileGate)
                        {
                            if (archive != null && item.Evidence is { } evidence && evidence.Match != Guid.Empty)
                                archive.MarkWriteFailure(evidence.Match, item.Entries);
                            else
                                unwritten += item.Entries;
                        }
                    }

                    RemovePending(node);
                }
                lock (submissionGate)
                    QueueDropNotice();
            } while (FirstPending() != null);
        }
        finally
        {
            Volatile.Write(ref draining, 0);
            if (FirstPending() != null)
                StartDrain();
        }
    }

    private LinkedListNode<QueuedRecord> FirstPending()
    {
        lock (submissionGate)
            return pending.First;
    }

    private void RemovePending(LinkedListNode<QueuedRecord> node)
    {
        lock (submissionGate)
        {
            if (node.List == null)
                return;
            pending.Remove(node);
            if (node.Value.Snapshot != null)
                pendingSnapshots--;
            if (node.Value.CountsTowardLimit)
                pendingCount--;
            if (node.Value.GapNotice)
                queuedGapNotices--;
            if (node.Value.Evidence is { Complete: not null } terminal)
                queuedMatchEnds.Remove(terminal.Match);
        }
    }

    private void QueueLine(string line, int entries = 1, Evidence evidence = null, bool countsTowardLimit = false,
        bool gapNotice = false)
    {
        if (countsTowardLimit)
            pendingCount++;
        if (gapNotice)
            queuedGapNotices++;
        pending.AddLast(new QueuedRecord(line, null, entries, evidence, countsTowardLimit, gapNotice));
    }

    private void QueueDropNotice()
    {
        if (dropped > 0)
        {
            QueueLine($"日志暂存已满，遗漏 {dropped} 条记录。", dropped, gapNotice: true);
            dropped = 0;
        }
        foreach (var (match, count) in droppedMatchEntries)
        {
            var evidence = new Evidence(match, ++evidenceOrder, 0, "capture-gap", new { count, reason = "日志暂存已满" });
            QueueLine($"{DateTimeOffset.UtcNow:O}{TimestampSeparator}{EvidencePrefix}", entries: count, evidence: evidence, gapNotice: true);
        }
        droppedMatchEntries.Clear();
    }

    private void ReadSnapshot(TaskCompletionSource<string[]> completion, bool sealedOnly = false)
    {
        try
        {
            lock (fileGate)
            {
                // Until this request completes, the writer cannot move past its position in the queue.
                if (completion.Task.IsCompleted)
                    return;
                string[] lines;
                if (sealedOnly)
                {
                    lines = (archive?.ReadSnapshot(sealedOnly: true) ?? Enumerable.Empty<string>())
                        .Prepend("当前日志写入受阻，尚未写完，此次只导出已封存的比赛。").ToArray();
                }
                else
                {
                    // Verify access with the read itself. File.Exists would hide permission failures.
                    try { lines = File.ReadAllLines(path); }
                    catch (FileNotFoundException) { lines = Array.Empty<string>(); }
                    if (archive != null)
                        lines = lines.Concat(archive.ReadSnapshot()).ToArray();
                }
                if (unwritten > 0)
                    lines = lines.Append($"当前日志写入受阻，已知遗漏 {unwritten} 条记录。").ToArray();
                completion.TrySetResult(lines);
            }
        }
        catch (Exception error)
        {
            completion.TrySetException(error);
        }
    }

    internal bool TryFlush(TimeSpan timeout, bool exiting = false)
    {
        if (exiting)
            shutdownRetry.CancelAfter(TimeSpan.FromTicks(timeout.Ticks / 2));
        var drained = SpinWait.SpinUntil(() => Volatile.Read(ref draining) == 0 && FirstPending() == null, timeout);
        if (exiting && drained)
        {
            lock (fileGate)
                archive?.ReleaseActiveMatches();
        }
        return drained && (!exiting || !abandonedAtExit);
    }

    private void Write(string message, bool alreadyFiltered = false,
        Guid match = default, bool? complete = null, bool gap = false, string kind = null)
    {
        var whole = archive != null && match != Guid.Empty;
        if (whole && archive.IsSealed(match))
            return;
        if (whole && gap)
            archive.MarkGap(match);
        archive?.FlushIndex();
        var safe = alreadyFiltered ? message : WithoutPrivateFields(message);
        if (unwritten > 0)
        {
            Append($"日志恢复，写入故障期间遗漏 {unwritten} 条记录。");
            unwritten = 0;
        }
        if (whole)
        {
            if (!archive.Append(match, safe, kind, complete))
                Append($"{DateTimeOffset.UtcNow:O}{TimestampSeparator}比赛日志已封存，跳过迟到记录，场次 {match:N}。");
        }
        else
            Append(safe);
    }

    private void Append(string message)
    {
        var line = message + Environment.NewLine;
        var lineBytes = Encoding.UTF8.GetByteCount(line);
        if (lineBytes > maxBytes)
            return;
        fileAppend.Repair(path);
        var file = new FileInfo(path);
        if (file.Exists && file.Length + lineBytes > maxBytes)
            KeepRecentLines(line, lineBytes);
        else
            fileAppend.Write(path, line);
    }

    private void KeepRecentLines(string line, int lineBytes)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
        var existing = File.ReadAllLines(path);
        var keepBytes = Math.Max(0, maxBytes - maxBytes / 5 - lineBytes);
        var start = existing.Length;
        while (start > 0 && ByteCount(existing[start - 1]) <= keepBytes)
            keepBytes -= ByteCount(existing[--start]);

        var headers = start > 0
            ? HeadersForRetainedMatches(existing, start, line)
            : Array.Empty<string>();
        var metadataBudget = Math.Min(keepBytes + maxBytes / 5, maxBytes - lineBytes);
        var currentFixture = headers.LastOrDefault(item => item.Contains("比赛资料：", StringComparison.Ordinal));
        if (currentFixture != null && ByteCount(currentFixture) <= metadataBudget)
            metadataBudget -= ByteCount(currentFixture);
        else
            currentFixture = null;
        try
        {
            using (var compacted = new StreamWriter(new FileStream(temporary, FileMode.CreateNew)))
            {
                foreach (var header in headers)
                {
                    if (header == currentFixture)
                        continue;
                    if (ByteCount(header) > metadataBudget)
                        continue;
                    compacted.WriteLine(header);
                    metadataBudget -= ByteCount(header);
                }
                if (currentFixture != null) compacted.WriteLine(currentFixture);
                foreach (var previous in existing.Skip(start))
                    if (previous != Rollover) compacted.WriteLine(previous);
                compacted.Write(line);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static readonly Regex MatchId = new(@"场次 ([a-f0-9]{32})", RegexOptions.CultureInvariant);
    private static readonly Regex LegacyTimestamp = new(@"\d{4}-\d{2}-\d{2}T[0-9:.]+(?:Z|[+-]\d{2}:\d{2})", RegexOptions.CultureInvariant);
    private static readonly Regex CueStage = new(
        @"播放时序：[^，]+，运行秒 [^，]+，(?<stage>入队|开始写词|写词返回|配音已发出|请求|声音就绪|交给播放器|延后|开播|流式开播|淡出|被接管|结束|取消|未播放|流式结束|开播失败)，.*?候选 (?<id>\d+)，.*?场次 (?<match>[a-f0-9]{32})",
        RegexOptions.CultureInvariant);

    private static string[] HeadersForRetainedMatches(string[] records, int cutoff, string newest)
    {
        var retainedMatches = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records.Skip(cutoff).Append(newest))
            if (MatchId.Match(record) is { Success: true } id) retainedMatches.Add(id.Value);
        var fixtures = new Dictionary<string, string>(StringComparer.Ordinal);
        string startup = null, version = null, latestFixture = null;
        foreach (var record in records.Take(cutoff))
        {
            if (record.Contains("插件开始加载：", StringComparison.Ordinal))
            {
                startup = record;
                version = null;
            }
            if (record.Contains("游戏版本：", StringComparison.Ordinal)) version = record;
            if (record.Contains("比赛资料：", StringComparison.Ordinal) && MatchId.Match(record) is { Success: true } id)
            {
                latestFixture = record;
                if (retainedMatches.Contains(id.Value)) fixtures[id.Value] = record;
            }
        }
        return new[] { Rollover, startup, version }.Concat(fixtures.Values.Where(item => item != latestFixture))
            .Append(latestFixture).Where(item => item != null).ToArray();
    }

    private static int ByteCount(string line) => Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

    internal static string ShareableText(string text) => text == null ? null :
        text.Contains("［已隐藏］", StringComparison.Ordinal) || PrivateField.IsMatch(text) ? "未取得（含隐私字段）" : text;

    private static string ShareableDraft(string text)
    {
        // Inspect escapes even when the surrounding document is incomplete. Keep the original for the log.
        if (!text.Contains('\\') || text.Contains(":\\", StringComparison.Ordinal)) return ShareableText(text);
        try
        {
            var decoded = Regex.Unescape(text);
            return ShareableText(decoded) == decoded ? text : "未取得（含隐私字段）";
        }
        catch (ArgumentException) { return ShareableText(text); }
    }

    private static void RemovePrivateEvidence(JsonNode value, bool draft = false)
    {
        if (value is JsonObject fields)
        {
            foreach (var (name, child) in fields.ToArray())
            {
                if (PrivateProperty.IsMatch(name))
                    fields[name] = "未取得（含隐私字段）";
                else if (child is JsonValue scalar && scalar.TryGetValue<string>(out var text))
                    fields[name] = draft && name == "content" ? ShareableDraft(text) : ShareableText(text);
                else
                    RemovePrivateEvidence(child, name == "data" && fields["kind"]?.ToString() == "writing-draft");
            }
        }
        else if (value is JsonArray values)
        {
            for (var i = 0; i < values.Count; i++)
                if (values[i] is JsonValue scalar && scalar.TryGetValue<string>(out var text))
                    values[i] = ShareableText(text);
                else
                    RemovePrivateEvidence(values[i]);
        }
    }

    private static string WithoutPrivateFields(string record)
    {
        var offset = record.IndexOf(TimestampSeparator, StringComparison.Ordinal) + TimestampSeparator.Length;
        var draft = offset >= TimestampSeparator.Length && record.AsSpan(offset).StartsWith(DraftPrefix.AsSpan(), StringComparison.Ordinal);
        if (draft || offset >= TimestampSeparator.Length && record.AsSpan(offset).StartsWith(EvidencePrefix.AsSpan(), StringComparison.Ordinal))
        {
            var payload = offset + (draft ? DraftPrefix : EvidencePrefix).Length;
            try
            {
                var evidence = JsonNode.Parse(record[payload..]);
                if (evidence is JsonObject)
                {
                    RemovePrivateEvidence(evidence, draft);
                    return record[..payload] + evidence.ToJsonString(EvidenceJson);
                }
            }
            catch (JsonException) { }
            return record[..offset] + "重放证据无法读取，已省略。";
        }
        if (!record.Contains("［已隐藏］", StringComparison.Ordinal) && !PrivateField.IsMatch(record))
            return record;
        var separator = record.IndexOf(TimestampSeparator, StringComparison.Ordinal);
        if (separator < 0)
            return "含隐私字段的记录已省略。";
        var timestamp = record[..(separator + TimestampSeparator.Length)];
        var category = RecordCategory.Match(record[timestamp.Length..]).Value;
        return $"{timestamp}{(category.Length == 0 ? "" : category + "：")}含隐私字段的记录已省略。";
    }

    private static string SaveExport(string directory, string fileName, string[] source)
    {
        var lines = new List<string>();
        var earliest = DateTimeOffset.MaxValue;
        var latest = DateTimeOffset.MinValue;
        var limitedLegacy = 0;
        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in source)
        {
            var included = lines.Count;
            var separator = line.IndexOf(TimestampSeparator, StringComparison.Ordinal);
            var timestamp = separator > 0 ? line[..separator] : LegacyTimestamp.Match(line).Value;
            if (separator > 0 && DateTimeOffset.TryParseExact(timestamp, "O", null,
                    System.Globalization.DateTimeStyles.None, out _))
                lines.Add(WithoutPrivateFields(line));
            else if (line == Rollover || line.StartsWith("比赛日志状态：", StringComparison.Ordinal) ||
                line.StartsWith("整场日志", StringComparison.Ordinal) || line.StartsWith("比赛日志写入缺口：", StringComparison.Ordinal) ||
                line.StartsWith("日志恢复，", StringComparison.Ordinal) ||
                line.StartsWith("日志暂存已满，", StringComparison.Ordinal) ||
                line.StartsWith("当前日志写入受阻，", StringComparison.Ordinal) ||
                LegacyEvent.IsMatch(line) || LegacyState.IsMatch(line) || LegacyMetadata.IsMatch(line))
                lines.Add(WithoutPrivateFields(line));
            else if (LegacyPlayback.Match(line) is { Success: true } legacy)
            {
                lines.Add(WithoutPrivateFields(legacy.Value));
                if (legacy.Length != line.Length) limitedLegacy++;
            }
            if (lines.Count > included && DateTimeOffset.TryParse(timestamp, out var time))
            {
                if (time < earliest) earliest = time;
                if (time > latest) latest = time;
            }
            if (lines.Count > included && CueStage.Match(lines[^1]) is { Success: true } cue)
            {
                var key = $"场次 {cue.Groups["match"].Value}，候选 {cue.Groups["id"].Value}";
                var stage = cue.Groups["stage"].Value;
                if (stage is "结束" or "取消" or "未播放" or "流式结束" or "开播失败") active.Remove(key);
                else active[key] = stage;
            }
        }

        Directory.CreateDirectory(directory);
        var result = Path.Combine(directory, fileName);
        var temporary = Path.Combine(directory, Path.GetRandomFileName() + ".tmp");
        var created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(file);
                writer.WriteLine($"足球经理解说诊断 · 导出时间 {DateTimeOffset.Now:O}");
                writer.WriteLine(earliest == DateTimeOffset.MaxValue ? "记录时间：未取得。" : $"记录时间：{earliest:O} 至 {latest:O}。");
                writer.WriteLine($"保留 {lines.Count} 条记录。按保留记录查到 {active.Count} 条候选尚无结局。");
                foreach (var (candidate, stage) in active.Take(20))
                    writer.WriteLine($"尚无结局：{candidate}，最后一步 {stage}");
                if (limitedLegacy > 0)
                    writer.WriteLine($"有 {limitedLegacy} 条旧记录仅保留可确认的时间、场景和事件字段。");
                if (source.Length != lines.Count)
                    writer.WriteLine($"未导出 {source.Length - lines.Count} 条无法辨识为可分享内容的旧记录。");
                foreach (var line in lines)
                    writer.WriteLine(line);
            }
            File.Move(temporary, result);
            return result;
        }
        finally
        {
            if (created) File.Delete(temporary);
        }
    }

    private static string SingleLine(string message) => message.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
}

internal sealed class LogFileAppend
{
    private readonly Dictionary<string, long> interruptedAppends = new();

    internal void Repair(string path)
    {
        if (!interruptedAppends.TryGetValue(path, out var length))
            return;
        using var file = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete);
        file.SetLength(length);
        interruptedAppends.Remove(path);
    }

    internal void Write(string path, string line)
    {
        Repair(path);
        var bytes = Encoding.UTF8.GetBytes(line);
        using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read | FileShare.Delete, bufferSize: 1);
        var length = file.Seek(0, SeekOrigin.End);
        try
        {
            file.Write(bytes);
        }
        catch (IOException)
        {
            // Remove any partially written bytes before retrying or sealing this file.
            interruptedAppends[path] = length;
            throw;
        }
    }
}
