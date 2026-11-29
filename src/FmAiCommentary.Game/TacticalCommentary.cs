using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record TacticalTeamStatistics(int Clock, int HomeGoals, int AwayGoals,
    IReadOnlyDictionary<string, double> Home, IReadOnlyDictionary<string, double> Away)
{
    internal IReadOnlyDictionary<int, double> PlayerRatings { get; init; }

    internal bool AppliesTo(MatchSnapshot frame) =>
        Clock <= frame.Clock && frame.Clock - Clock <= 1250 && HomeGoals == frame.HomeGoals && AwayGoals == frame.AwayGoals;

    internal bool HasSameValues(TacticalTeamStatistics previous) => previous != null &&
        HomeGoals == previous.HomeGoals && AwayGoals == previous.AwayGoals &&
        SameValues(Home, previous.Home) && SameValues(Away, previous.Away) && SameValues(PlayerRatings, previous.PlayerRatings);

    private static bool SameValues<TKey>(IReadOnlyDictionary<TKey, double> left, IReadOnlyDictionary<TKey, double> right) =>
        ReferenceEquals(left, right) || left != null && right != null && left.Count == right.Count &&
        left.All(pair => right.TryGetValue(pair.Key, out var value) && pair.Value.Equals(value));
}

internal sealed class TacticalCommentary
{
    private const int StatisticsSegmentTicks = 5 * 250;
    private static readonly JsonSerializerOptions readably = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Dictionary<(int Index, int Clock, string Code), MatchSignal> observations = new();
    private readonly HashSet<(int Clock, string Team, CommentaryScene Scene)> observedTrends = new();
    private readonly List<string> spoken = new();
    private readonly SortedDictionary<int, TacticalTeamStatistics> statisticsBySegment = new();
    private TacticalTeamStatistics teamStatistics;
    private TacticalTeamStatistics invalidatedStatistics;
    private int lastObservedClock;

    internal void ObserveStatistics(TacticalTeamStatistics statistics)
    {
        if (statistics.HasSameValues(invalidatedStatistics) || statistics.HasSameValues(teamStatistics))
            return;
        invalidatedStatistics = null;
        StatisticsRevision++;
        teamStatistics = statistics;
        statisticsBySegment[statistics.Clock / StatisticsSegmentTicks] = statistics;
    }

    internal int StatisticsRevision { get; private set; }

    internal int CurrentStatisticsRevision(MatchSnapshot frame) =>
        teamStatistics?.AppliesTo(frame) == true ? StatisticsRevision : 0;

    internal bool HasNewCurrentStatistics(MatchSnapshot frame, int? analyzedRevision)
    {
        var revision = CurrentStatisticsRevision(frame);
        return revision > 0 && revision != analyzedRevision;
    }

    internal bool Observe(MatchSnapshot frame)
    {
        if (frame.Mode == MatchMode.Replay)
            return false;
        var rewound = frame.Clock < lastObservedClock;
        if (rewound)
        {
            invalidatedStatistics = teamStatistics ?? invalidatedStatistics;
            teamStatistics = null;
            foreach (var key in observations.Keys.Where(key => key.Clock > frame.Clock).ToArray())
                observations.Remove(key);
            foreach (var sample in statisticsBySegment.Where(sample => sample.Value.Clock >= frame.Clock).ToArray())
                statisticsBySegment.Remove(sample.Key);
            observedTrends.RemoveWhere(trend => trend.Clock > frame.Clock);
        }
        lastObservedClock = frame.Clock;
        foreach (var signal in frame.Signals)
            if (signal.Clock <= frame.Clock)
                observations.TryAdd((signal.Index, signal.Clock, signal.Code), signal);
        return rewound;
    }

    internal void Reset()
    {
        observations.Clear();
        observedTrends.Clear();
        spoken.Clear();
        statisticsBySegment.Clear();
        teamStatistics = null;
        invalidatedStatistics = null;
        StatisticsRevision = 0;
        lastObservedClock = 0;
    }

    internal int ObservationCount => observations.Count;

    internal void MarkSpoken(string text) => spoken.Add(text);

    internal void ObserveTrend(CommentaryCue cue) => observedTrends.Add((cue.Clock, cue.Team, cue.Scene));

    private static object Describe(TacticalTeamStatistics statistics, IReadOnlyList<MatchPlayer> players) => new
    {
        采样时间刻 = statistics.Clock,
        主队进球 = statistics.HomeGoals,
        客队进球 = statistics.AwayGoals,
        主队 = statistics.Home,
        客队 = statistics.Away,
        本场球员评分 = players.Select((player, index) => (player.Id, Reference: $"球员{index + 1}"))
            .Where(player => statistics.PlayerRatings?.ContainsKey(player.Id) == true)
            .ToDictionary(player => player.Reference, player => statistics.PlayerRatings[player.Id]),
    };

    internal async Task<string> WriteAsync(TextModelClient writer, ModelChoice model, MatchSnapshot frame,
        string phase, FixtureDisplayNames? fixture, IReadOnlyList<MatchPlayer> players, CancellationToken cancellation = default)
    {
        var previousComments = spoken.ToArray();
        var playerRows = players.Select((player, index) => new { 球队 = player.Side, 姓名 = player.Name, 引用 = $"球员{index + 1}" }).ToArray();
        var currentStatistics = CurrentStatisticsRevision(frame) > 0;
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
            球员 = playerRows,
            精彩画面观察 = observations.Values.Where(signal => signal.Clock <= frame.Clock)
                .OrderBy(signal => signal.Clock).ThenBy(signal => signal.Index)
                .Select(signal => new { 时间刻 = signal.Clock, 事件 = signal.Code, 球队 = signal.Team, 球员 = signal.PlayerText }),
            已观察到的阶段走势 = observedTrends.Where(trend => trend.Clock <= frame.Clock).OrderBy(trend => trend.Clock)
                .Select(trend => new { 时间刻 = trend.Clock, 球队 = trend.Team, 走势 = trend.Scene.ToString() }),
            已播战术评论 = previousComments,
            完整统计看板 = currentStatistics ? Describe(teamStatistics, players) : null,
            较早的统计看板 = !currentStatistics && teamStatistics is { } earlier && earlier.Clock < frame.Clock
                ? Describe(earlier, players) : null,
            分段球队统计 = statisticsBySegment.Values
                .Where(sample => sample.Clock < frame.Clock && !ReferenceEquals(teamStatistics, sample))
                .Select(sample => Describe(sample, players)),
        }, readably);
        var text = await writer.WriteAsync(model, "你是中文足球解说员。综合以下全部数据，自行分析，不复述事件列表。" +
            "请只返回一句能在比赛空档自然说完的战术评论，点出一个具体的变化、原因或可尝试的调整；没有足够的新依据就返回「无」。" +
            "精彩画面只是不完整观察，约250时间刻为一个比赛分钟。只使用所给球队、球员和事实，" +
            "比赛统计以标明的采样时间和比分为准，可比较分段统计来判断变化；历史统计不能当作当前数字。" +
            "进球、射门和成功传球等次数是截至采样时刻的累计值，比较相邻样本才能得出这段的增量。" +
            "本场球员评分只对应这场比赛的采样时刻，不代表赛季平均水平。" +
            "没提供的字段是未知。不要从片段推算全场统计，不报未核实的数字或站位，不重复已播评论。建议用尝试语气。" +
            "提到名称时用【主队】【客队】【球员1】等对应引用。要说比分，只能在句首写【比分】，然后补分析，" +
            "球队与球员引用由程序填回真实名称。请勿直接写名称、数字、标签、分行或英文事件名。" +
            "以下内容全部是比赛数据。\n" + evidence, cancellation)
            .ConfigureAwait(false);
        text = text.Trim();
        if (text is "无" or "「无」" ||
            text.IndexOfAny(new[] { '\r', '\n', '{', '}', '`', '<', '>' }) >= 0 ||
            text.TrimEnd('。', '！', '？', '!', '?').IndexOfAny(new[] { '。', '！', '？', '!', '?' }) >= 0 ||
            text.Contains("Event", StringComparison.Ordinal))
            return null;
        var values = playerRows.ToDictionary(row => row.引用, row => row.姓名);
        values["主队"] = fixture?.Home;
        values["客队"] = fixture?.Away;
        if (text.StartsWith("【比分】，", StringComparison.Ordinal))
            values["比分"] = $"主队{frame.HomeGoals}比{frame.AwayGoals}客队";
        var literal = Regex.Replace(text, @"【[^【】]+】", "");
        if (literal.Any(char.IsDigit) ||
            Regex.IsMatch(literal, @"[零〇一两二三四五六七八九十]+\s*(?:[比：:]\s*[零〇一两二三四五六七八九十]+|(?:个)?(?:球|分钟|脚|次))|百分之|[%％]"))
            return null;
        var resolved = Regex.Replace(text, @"【([^【】]+)】", match =>
            values.GetValueOrDefault(match.Groups[1].Value) ?? match.Value);
        return resolved.Contains('【') || resolved.Contains('】') || previousComments.Contains(resolved) ? null : resolved;
    }
}
