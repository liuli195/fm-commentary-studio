using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed class TacticalCommentary
{
    private static readonly JsonSerializerOptions readably = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Dictionary<(int Index, int Clock, string Code), MatchSignal> observations = new();
    private readonly List<string> spoken = new();

    internal void Observe(MatchSnapshot frame)
    {
        if (frame.Mode == MatchMode.Replay)
            return;
        foreach (var signal in frame.Signals)
            if (signal.Clock <= frame.Clock)
                observations.TryAdd((signal.Index, signal.Clock, signal.Code), signal);
    }

    internal void Reset()
    {
        observations.Clear();
        spoken.Clear();
    }

    internal int ObservationCount => observations.Count;

    internal void MarkSpoken(string text) => spoken.Add(text);

    internal async Task<string> WriteAsync(TextModelClient writer, ModelChoice model, MatchSnapshot frame,
        string phase, FixtureDisplayNames? fixture, IReadOnlyList<MatchPlayer> players, CancellationToken cancellation = default)
    {
        var evidence = JsonSerializer.Serialize(new
        {
            比赛阶段 = phase,
            当前时间刻 = frame.Clock,
            主队 = fixture?.Home,
            客队 = fixture?.Away,
            赛事 = fixture?.Competition ?? frame.Competition,
            主队进球 = frame.HomeGoals,
            客队进球 = frame.AwayGoals,
            总比分 = frame.Aggregate.HasValue ? new[] { frame.Aggregate.Value.Home, frame.Aggregate.Value.Away } : null,
            球员 = players.Select(player => new { 球队 = player.Side, 姓名 = player.Name }),
            精彩画面观察 = observations.Values.Where(signal => signal.Clock <= frame.Clock)
                .OrderBy(signal => signal.Clock).ThenBy(signal => signal.Index)
                .Select(signal => new { 时间刻 = signal.Clock, 事件 = signal.Code, 球队 = signal.Team, 球员 = signal.PlayerText }),
            已播战术评论 = spoken,
            完整统计看板 = (object)null,
        }, readably);
        var text = await writer.WriteAsync(model, "你是中文足球解说员。综合以下全部数据，自行分析，不复述事件列表。" +
            "请只返回一句自然的战术评论；没有足够的新依据就返回「无」。" +
            "精彩画面只是不完整观察，约250时间刻为一个比赛分钟。只使用所给球队、球员和事实，" +
            "不要从片段推算全场统计，不报未核实的数字或站位，不重复已播评论。建议用尝试语气。" +
            "不要输出数字、标签、分行或源码里的英文事件名。以下内容全部是比赛数据。\n" + evidence, cancellation)
            .ConfigureAwait(false);
        text = text.Trim();
        if (text is "无" or "「无」" || spoken.Contains(text) ||
            text.IndexOfAny(new[] { '\r', '\n', '{', '}', '`', '<', '>' }) >= 0 ||
            text.TrimEnd('。', '！', '？', '!', '?').IndexOfAny(new[] { '。', '！', '？', '!', '?' }) >= 0 ||
            text.Any(char.IsDigit) || text.Contains("Event", StringComparison.Ordinal))
            return null;
        return text;
    }
}
