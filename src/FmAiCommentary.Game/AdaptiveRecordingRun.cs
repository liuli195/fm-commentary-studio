using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class AdaptiveRecordingRun
{
    internal static async Task<BaseVoiceLine> WriteAsync(BaseVoiceCache cache, string voiceSignature, MissingRecording request,
        Func<MissingRecording, IReadOnlyList<string>, CancellationToken, Task<BaseVoiceLine>> write,
        CancellationToken cancellation, IEnumerable<string> existingStatements, string retired)
    {
        cancellation.ThrowIfCancellationRequested();
        cache.EnsureAdaptiveCapacity(voiceSignature, request.Position, retired);
        var known = ReadKnownStatements(cache, voiceSignature, request.Position, existingStatements, cancellation);
        var line = await write(request, known, cancellation).ConfigureAwait(false);
        if (line.Scene != request.Scene || line.Position != request.Position || string.IsNullOrWhiteSpace(line.Text) ||
            string.IsNullOrWhiteSpace(line.Direction) || !line.Delivery.IsValid)
            throw new InvalidDataException("补录台词与缺音位置不匹配。");
        var normalized = Normalize(line.Text);
        if (known.Any(statement => Normalize(statement) == normalized))
        {
            cache.ReportDuplicate(line, "与已有录音重复");
            throw new InvalidDataException("写词结果与已有录音重复。");
        }
        return line;
    }

    internal static string[] ReadKnownStatements(BaseVoiceCache cache, string voiceSignature, string position,
        IEnumerable<string> existingStatements, CancellationToken cancellation) =>
        (existingStatements ?? Array.Empty<string>())
            .Concat(cache.ReadAdaptiveStatements(voiceSignature, position, cancellation))
            .Distinct(StringComparer.Ordinal).ToArray();

    internal static string Normalize(string value) => string.Join(" ",
        value.Normalize(NormalizationForm.FormKC).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
}

internal sealed class AdaptiveStatus
{
    internal bool Paused { get; private set; }
    internal string Message { get; private set; }

    internal void Pause(string reason, Action<string> record = null)
    {
        Update($"已暂停通用补录。{reason}已有录音继续使用。", record);
        Paused = true;
    }

    internal void Update(string message, Action<string> record = null)
    {
        if (Paused || Message == message) return;
        Message = message;
        if (message != null) record?.Invoke(message);
    }

    internal void Reset()
    {
        Paused = false;
        Message = null;
    }
}

internal sealed class AdaptiveRetry
{
    internal const int DelaySeconds = 30;
    private const int Limit = 3;
    private int failures;
    private float nextAttempt;

    internal bool HasFailures => failures > 0;
    internal int Attempt => failures + 1;
    internal bool MayAttempt(float now) => failures < Limit && now >= nextAttempt;

    internal static string PauseReason(Exception failure) => failure switch
    {
        InvalidDataException when failure.Data["writingConfiguration"] is true => "请检查写词配置。",
        VoiceServiceException { Failure: VoiceServiceFailure.NoBalance } => "配音服务额度不足。",
        VoiceServiceException { Failure: VoiceServiceFailure.InvalidCredentials } => "请检查配音密钥。",
        VoiceServiceException { Failure: VoiceServiceFailure.InvalidRequest } => "请检查配音配置。",
        VoiceServiceException { Failure: VoiceServiceFailure.TranscriptUnavailable } => "请先启动本机原文核对服务。",
        TextModelRejection model when (int?)model.StatusCode is 400 or 401 or 402 or 403 or 404 or 422 => model.Message,
        HttpRequestException { StatusCode: { } status } when (int)status is 400 or 401 or 402 or 403 or 404 or 422 =>
            $"写词接口拒绝请求（状态码 {(int)status}）。请检查模型设置和额度。",
        _ => null,
    };

    internal bool Failed(float now)
    {
        nextAttempt = now + DelaySeconds;
        return ++failures >= Limit;
    }

    internal void Reset()
    {
        failures = 0;
        nextAttempt = 0;
    }
}

internal readonly record struct AdaptiveBatchTarget(CommentaryScene Scene, string Position, bool Rotation,
    string Retired, string SupersededStarter)
{
    internal static AdaptiveBatchTarget From(RepetitionPlanItem item) =>
        new(item.Scene, item.Position, item.Rotation, item.Retired, item.SupersededStarter);
}

internal readonly record struct AdaptiveDraftTask(string Voice, AdaptiveBatchTarget Target, bool Repeat, CalloutRole? Callout = null)
{
    internal static AdaptiveDraftTask Missing(MissingRecording item) =>
        new(item.VoiceKey, new(item.Scene, item.Position, false, null, null), false, item.Callout);
}

internal sealed class AdaptiveDraftRetries
{
    private readonly Dictionary<AdaptiveDraftTask, AdaptiveRetry> pending = new();
    // A repair keeps its retry budget when another event upgrades the same gap to a callout.
    private static AdaptiveDraftTask Key(AdaptiveDraftTask task) => task.Repeat ? task :
        new(task.Voice, new(default, task.Target.Position, false, null, null), false);

    internal bool Allows(AdaptiveDraftTask task, float now) => !pending.TryGetValue(Key(task), out var retry) || retry.MayAttempt(now);
    internal int Attempt(AdaptiveDraftTask task) => pending.GetValueOrDefault(Key(task))?.Attempt ?? 1;
    internal void Reset() => pending.Clear();

    internal bool FinishRepair(MissingAudio gaps, MissingRecording request, Recording recording, float now,
        MatchDiagnostics trace, Guid? writingRequest, Action<string> record)
    {
        if (!gaps.TryGet(request.VoiceKey, request.Position, out var current))
        {
            trace?.Repair(now, request.Position, "取消", failure: "缺口已由其他任务补齐");
            return false;
        }
        var filled = gaps.Complete(current.VoiceKey, current.Position, recording);
        var task = AdaptiveDraftTask.Missing(current);
        var stopped = Result(task, now, filled ? 1 : 0, 1, trace, writingRequest, record);
        trace?.Repair(now, current.Position, filled ? "完成" : "失败", recording,
            filled ? null : "点名正文缺口仍存在");
        if (!filled)
        {
            var status = stopped ? "已达重试上限，停止此项" : "等待重试";
            record($"补录未满足点名需求：{current.Position}，{status}。");
        }
        return filled;
    }

    internal bool Result(AdaptiveDraftTask task, float now, int accepted, int requested,
        MatchDiagnostics trace = null, Guid? request = null, Action<string> record = null)
    {
        var stopped = false;
        var attempt = Attempt(task);
        string stage;
        if (accepted == requested)
        {
            pending.Remove(Key(task));
            stage = attempt > 1 ? "恢复成功" : "成功";
        }
        else
        {
            if (!pending.TryGetValue(Key(task), out var retry)) pending.Add(Key(task), retry = new AdaptiveRetry());
            stopped = retry.Failed(now);
            stage = stopped ? "失败，停止" : $"失败，等待{AdaptiveRetry.DelaySeconds}秒";
        }
        var purpose = task.Target.Rotation ? "换新" : task.Repeat ? "补足" : task.Callout.HasValue ? "点名补录" : "缺音补录";
        if (attempt > 1) stage = "重试" + stage;
        var position = task.Target.Position;
        var reason = $"可用 {accepted}/{requested} 条";
        if (trace != null)
            trace.Add(now, "writing-draft", new { request, position, task = purpose, attempt, stage, reason,
                voice = task.Voice, retired = ReplayRecordingIdentity.For(task.Target.Retired) });
        else
            record?.Invoke($"写词诊断：请求 {request}，位置 {position}，{purpose}第 {attempt} 次，{stage}，{reason}");
        return stopped;
    }
}

internal sealed class AdaptiveBatchDrafts
{
    private readonly Dictionary<AdaptiveBatchTarget, Queue<BaseVoiceLine>> drafts = new();

    internal void Add(AdaptiveBatchTarget target, IEnumerable<BaseVoiceLine> lines)
    {
        foreach (var line in lines)
        {
            if (!drafts.TryGetValue(target, out var queue))
                drafts.Add(target, queue = new Queue<BaseVoiceLine>());
            queue.Enqueue(line);
        }
    }

    internal bool Has(AdaptiveBatchTarget target) => drafts.ContainsKey(target);

    internal BaseVoiceLine? Take(AdaptiveBatchTarget target)
    {
        if (!drafts.TryGetValue(target, out var queue))
            return null;
        var line = queue.Dequeue();
        if (queue.Count == 0)
            drafts.Remove(target);
        return line;
    }

    internal void Clear() => drafts.Clear();

    internal void Retain(IEnumerable<RepetitionPlanItem> plan)
    {
        var targets = plan.Select(AdaptiveBatchTarget.From).ToHashSet();
        foreach (var target in drafts.Keys.Where(key => !targets.Contains(key)).ToArray())
            drafts.Remove(target);
    }

    internal void Accept(string voice, AdaptiveBatchTarget target, int count, BaseVoiceLine[] lines,
        AdaptiveDraftRetries retries, float now, MatchDiagnostics trace = null, Guid? request = null, Action<string> record = null)
    {
        Add(target, lines);
        retries.Result(new(voice, target, true), now, lines.Length, count, trace, request, record);
    }

    internal (AdaptiveBatchTarget Target, int Count)[] Plan(IEnumerable<RepetitionPlanItem> items,
        AdaptiveDraftRetries retries = null, string voice = null, float now = 0)
    {
        var result = new List<(AdaptiveBatchTarget, int)>();
        var remaining = AdaptiveLineWriter.BackgroundLinesPerRequest;
        foreach (var item in items)
        {
            var target = AdaptiveBatchTarget.From(item);
            if (retries?.Allows(new(voice, target, true), now) == false) continue;
            var ready = drafts.TryGetValue(target, out var queue) ? queue.Count : 0;
            var count = Math.Min(remaining, item.Remaining - ready);
            if (count <= 0)
                continue;
            result.Add((target, count));
            remaining -= count;
            if (remaining == 0)
                break;
        }
        return result.ToArray();
    }
}

internal sealed class AdaptiveCapacity
{
    private readonly HashSet<(string Position, string Retired)> blocked = new();
    private readonly Dictionary<(string Position, string Retired), PreparedAdaptiveAudio> waiting = new();
    private (string Voice, string Endpoint, string Model) profile;
    private bool pauseAdditions;

    internal bool HasBlocked => blocked.Count > 0;

    internal void Reset(string voice, string endpoint, string model)
    {
        blocked.Clear();
        pauseAdditions = false;
        var next = (voice, endpoint, model);
        if (profile != next)
            waiting.Clear();
        profile = next;
    }

    internal bool Allows(string position, string retired) => (!pauseAdditions || retired != null) &&
        !blocked.Contains((position, retired));

    internal bool Defer((string Voice, string Endpoint, string Model) jobProfile, string position, string retired,
        PreparedAdaptiveAudio audio)
    {
        if (jobProfile != profile)
            return false;
        blocked.Add((position, retired));
        if (audio != null)
            waiting[(position, retired)] = audio;
        if (retired == null)
            pauseAdditions = true;
        return true;
    }

    internal PreparedAdaptiveAudio Waiting(string position, string retired) => waiting.GetValueOrDefault((position, retired));

    internal void Complete((string Voice, string Endpoint, string Model) jobProfile, string position, string retired)
    {
        if (jobProfile == profile)
            waiting.Remove((position, retired));
    }
}
