using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class MatchLogWritingTape
{
    private sealed record Recording(MatchLogEntry Start, MatchLogEntry Result, string Rejection,
        MatchLogEntry Request, MatchLogEntry Ready, MatchLogEntry End);
    private sealed record Writing(Recording Recording, double Started, TaskCompletionSource<LiveLine> Completion);
    private sealed record Voice(MatchLogEntry End, double Ends, TaskCompletionSource<byte[]> Completion);

    private readonly Recording[] recordings;
    private readonly HashSet<long> claimed = new();
    private readonly Dictionary<long, Recording> selected = new();
    private readonly List<Writing> writing = new();
    private readonly List<Voice> voices = new();
    private readonly Dictionary<long, double?> durations = new();
    private readonly Dictionary<long, double> failures = new();
    private readonly HashSet<string> missing;
    private double now;

    internal MatchLogWritingTape(MatchLogEntry[] records, HashSet<string> missing)
    {
        this.missing = missing;
        var byCue = records.Where(record => record.Data.Long("cue").HasValue)
            .ToLookup(record => record.Data.Long("cue").Value);
        recordings = records.Where(record => HasAction(record, "开始写词") && record.Data.Long("cue").HasValue)
            .Select(start =>
            {
                var sameCue = byCue[start.Data.Long("cue").Value].ToArray();
                var result = sameCue.FirstOrDefault(record => record.Kind == "writing-return");
                var rejection = result == null ? sameCue.LastOrDefault(record => record.Kind == "writing-rejected" &&
                    record.Data.String("reason") == "正文超过计费字数上限") : null;
                if (rejection != null)
                    result = sameCue.FirstOrDefault(record => record.Order > rejection.Order && HasAction(record, "未播放") &&
                        record.Data.String("detail")?.StartsWith("写词失败或取消", StringComparison.Ordinal) == true) ?? rejection;
                return new Recording(start, result, rejection?.Data.String("reason"),
                    sameCue.FirstOrDefault(record => HasAction(record, "请求")),
                    sameCue.FirstOrDefault(record => HasAction(record, "声音就绪")),
                    sameCue.FirstOrDefault(record => record.Kind == "voice-result"));
            }).ToArray();
    }

    private static bool HasAction(MatchLogEntry item, string action) =>
        item.Kind == "cue" && item.Data.String("action") == action;

    internal Task<LiveLine> Request(CommentaryCue candidate, CommentaryCue original, double second)
    {
        var signal = original?.DiagnosticEventIndex ?? original?.SignalIndex;
        var source = recordings.FirstOrDefault(item => !claimed.Contains(item.Start.Order) &&
            (signal is >= 0 ? item.Start.Data.Int("signalIndex") == signal :
                item.Start.Data.Int("signalIndex") == null && item.Start.Data.Int("clock") == candidate.Clock));
        if (source?.Result == null)
        {
            missing.Add($"比赛时刻 {candidate.Clock} 缺少可复用的写词结果。");
            return Task.FromResult<LiveLine>(null);
        }
        claimed.Add(source.Start.Order);
        selected.Add(candidate.DiagnosticId, source);
        var completion = new TaskCompletionSource<LiveLine>();
        writing.Add(new Writing(source, second, completion));
        Advance(second);
        return completion.Task;
    }

    internal LiveSpeechAudio Prepare(CommentaryCue cue, double second)
    {
        if (!selected.TryGetValue(cue.DiagnosticId, out var source) || source.Request == null || source.End == null)
        {
            missing.Add($"比赛时刻 {cue.Clock} 缺少可复用的配音结果。");
            return null;
        }
        var completion = new TaskCompletionSource<byte[]>();
        var ready = source.Ready == null ? (double?)null : second + Math.Max(0, source.Ready.Second - source.Request.Second);
        var end = second + Math.Max(0, source.End.Second - source.Request.Second);
        if (source.End.Data.String("response") is "已收完" or "失败" or "取消")
            voices.Add(new Voice(source.End, end, completion));
        if (source.End.Data.String("response") is "失败" or "取消")
            failures[cue.DiagnosticId] = end;
        durations[cue.DiagnosticId] = source.End.Data.Number("playableSeconds");
        return new LiveSpeechAudio(cue, second, completion.Task, () => ready is double at && now >= at);
    }

    internal double? Duration(CommentaryCue cue) => durations.GetValueOrDefault(cue.DiagnosticId);

    internal double? FailureTime(CommentaryCue cue) =>
        failures.TryGetValue(cue.DiagnosticId, out var second) ? second : null;

    internal void Advance(double second)
    {
        now = second;
        for (var i = writing.Count - 1; i >= 0; i--)
        {
            var draft = writing[i];
            if (now < draft.Started + Math.Max(0, draft.Recording.Result.Second - draft.Recording.Start.Second))
                continue;
            if (draft.Recording.Rejection is { } reason)
                draft.Completion.TrySetException(new InvalidDataException(reason));
            else
            {
                var data = draft.Recording.Result.Data;
                var text = data.String("text");
                draft.Completion.TrySetResult(text == null ? null : new LiveLine(data.String("line") ?? text, text, "", default,
                    new SpokenLine(text), data.Bool("canDefer") == true));
            }
            writing.RemoveAt(i);
        }
        for (var i = voices.Count - 1; i >= 0; i--)
        {
            var voice = voices[i];
            if (now < voice.Ends)
                continue;
            if (voice.End.Data.String("response") == "已收完")
                voice.Completion.TrySetResult(Array.Empty<byte>());
            else
                voice.Completion.TrySetCanceled();
            voices.RemoveAt(i);
        }
    }
}
