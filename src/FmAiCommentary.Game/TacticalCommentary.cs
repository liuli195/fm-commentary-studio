using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record TacticalTeamStatistics(int Clock, int HomeGoals, int AwayGoals,
    IReadOnlyDictionary<string, double> Home, IReadOnlyDictionary<string, double> Away)
{
    internal const int MaximumAge = 5 * 250;
    internal IReadOnlyDictionary<int, double> PlayerRatings { get; init; }

    internal bool AppliesTo(MatchSnapshot frame) =>
        Clock <= frame.Clock && frame.Clock - Clock <= MaximumAge && HomeGoals == frame.HomeGoals && AwayGoals == frame.AwayGoals;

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
    private readonly Queue<(int Clock, string Text)> fixedSpoken = new();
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
            fixedSpoken.Clear();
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
        fixedSpoken.Clear();
        statisticsBySegment.Clear();
        teamStatistics = null;
        invalidatedStatistics = null;
        StatisticsRevision = 0;
        lastObservedClock = 0;
    }

    internal int ObservationCount => observations.Count;

    internal void MarkFixedSpoken(CommentaryCue cue, string text)
    {
        if (cue.ReplayOf.HasValue || string.IsNullOrWhiteSpace(text))
            return;
        if (fixedSpoken.Count == 5)
            fixedSpoken.Dequeue();
        fixedSpoken.Enqueue((cue.Clock, text));
    }

    internal void MarkSpoken(string text) => spoken.Add(text);

    internal void MarkSpoken(LiveLine line)
    {
        MarkSpoken(line.Text);
    }

    internal void ObserveTrend(CommentaryCue cue) => observedTrends.Add((cue.Clock, cue.Team, cue.Scene));

    private static object Describe(TacticalTeamStatistics statistics, IReadOnlyList<MatchPlayer> players) => new
    {
        采样时间刻 = statistics.Clock,
        主队进球 = statistics.HomeGoals,
        客队进球 = statistics.AwayGoals,
        主队 = statistics.Home,
        客队 = statistics.Away,
        本场球员评分 = players.Where(player => statistics.PlayerRatings?.ContainsKey(player.Id) == true)
            .Select(player => new { 球队 = player.Side, 姓名 = player.Name, 评分 = statistics.PlayerRatings[player.Id] }),
    };

    internal (string Side, string Name) BackgroundPlayer(MatchSnapshot frame, CommentaryCue topic)
    {
        if (!string.IsNullOrWhiteSpace(topic?.Player))
            return (topic.Team, topic.Player);
        IEnumerable<MatchSignal> relevant = observations.Values;
        if (topic != null)
        {
            if (topic.ShotAttempt is not { } shot)
                return default;
            relevant = relevant.Where(s => s.Clock == shot.Clock && s.Index == shot.Index && s.Team == topic.Team);
        }
        var latest = relevant.Where(s => s.Clock <= frame.Clock && frame.Clock - s.Clock <= 250 &&
            !string.IsNullOrWhiteSpace(s.PlayerText) && (s.NativeAnyGoal || MatchSignal.IsConfirmedSubstitution(s.Code) || MatchSignal.IsLiveSave(s.Code) ||
                MatchPlayer.PlayerUseForEvent(s.Code, false) is PlayerNameUse.Attack or PlayerNameUse.Penalty))
            .OrderByDescending(s => s.Clock).ThenByDescending(s => s.Index).FirstOrDefault();
        return (latest.Team, latest.PlayerText);
    }

    internal MatchBackgroundMaterials BackgroundAtOpening(MatchBackground background, BackgroundScope scope, MatchSnapshot frame,
        CommentaryCue highlight, string phase, IReadOnlyList<MatchPlayer> players, SavedMatchHistory saved)
    {
        if (!background.UsesLegacyFlash)
        {
            if (frame.Mode == MatchMode.Replay || frame.FastForwarding || highlight != null && !MatchCommentary.IsConfirmedHighlight(highlight))
                return background.ForWriting(scope, 0);
            var observed = observations.Values.Concat(frame.Signals).Where(s =>
                highlight != null ? s.Index == (highlight.ShotAttempt?.Index ?? highlight.SignalIndex) &&
                    s.Clock == (highlight.ShotAttempt?.Clock ?? highlight.Clock) && (string.IsNullOrEmpty(highlight.Team) || highlight.Team == s.Team) :
                    s.Clock <= frame.Clock && frame.Clock - s.Clock <= 250 && (s.NativeAnyGoal || MatchSignal.IsConfirmedSubstitution(s.Code) ||
                    MatchSignal.IsLiveSave(s.Code) || MatchPlayer.PlayerUseForEvent(s.Code, false) is PlayerNameUse.Attack or PlayerNameUse.Penalty))
                .OrderByDescending(s => s.Clock).ThenByDescending(s => s.Index).FirstOrDefault();
            var id = observed.PlayerId;
            if (id <= 0 && observed.IncomingPlayers is { Length: 1 }) id = observed.IncomingPlayers[0].Id;
            var name = highlight?.Player ?? observed.PlayerText;
            var side = highlight?.Team ?? observed.Team;
            var candidates = players.Where(p => (id > 0 ? p.Id == id : !string.IsNullOrWhiteSpace(name) && p.Name == name) &&
                (string.IsNullOrEmpty(side) || p.Side == side)).Take(2).ToArray();
            return background.ForWriting(scope, candidates.Length == 1 ? candidates[0].Id : 0);
        }
        if (scope?.SaveStillCurrent != true || frame.Mode == MatchMode.Replay || frame.FastForwarding ||
            highlight != null && !MatchCommentary.IsConfirmedHighlight(highlight)) return background.ForWriting(scope);
        var topic = BackgroundPlayer(frame, highlight);
        var player = players.FirstOrDefault(p => p.Name == topic.Name && p.Side == topic.Side);
        var person = saved != null && BackgroundScope.ValidDate(saved.SavedDate) && string.CompareOrdinal(saved.SavedDate, scope.Date) <= 0
            ? BackgroundScope.Person(player, players, saved) : null;
        var trend = observedTrends.Where(t => t.Clock <= frame.Clock && frame.Clock - t.Clock <= 250 &&
            t.Scene != CommentaryScene.QuietSpell).OrderByDescending(t => t.Clock).FirstOrDefault();
        string signal = null;
        BackgroundSubject question = null;
        var opponent = person == null ? null : scope.Team(player.Side == "Home" ? "Away" : "Home");
        var formerClub = opponent == null ? null : person with { Question = "是否曾效力对手", Hint = opponent.Name, Context = opponent.Key };
        var savedFormer = formerClub != null && saved.FormerClub(player.Id, opponent.Name, opponent.GameId).HasValue;
        if (highlight != null)
        {
            signal = $"镜头/{highlight.SignalIndex}/{highlight.Clock}";
            if (MatchCommentary.IsScoredGoal(highlight.Scene)) return background.ForWriting(scope);
            if (person != null)
            {
                var justCameOn = observations.Values.Any(s => MatchSignal.IsConfirmedSubstitution(s.Code) &&
                    s.Team == player.Side && s.PlayerText == player.Name && s.Clock <= highlight.Clock &&
                    (s.Clock < highlight.Clock || s.Index < highlight.SignalIndex) &&
                    frame.Clock - s.Clock <= TacticalTeamStatistics.MaximumAge);
                if (formerClub != null && justCameOn)
                    question = savedFormer ? null : formerClub;
                else question = person;
            }
            else if (string.IsNullOrWhiteSpace(topic.Name))
                question = scope.Opponents();
        }
        else if (phase is "中场" or "加时中场" or "终场")
        {
            question = scope.Fixture();
            signal = phase;
        }
        else if (person != null)
        {
            var shot = observations.Values.Where(s => s.PlayerText == player.Name && s.Team == player.Side && s.Clock <= frame.Clock &&
                frame.Clock - s.Clock <= 250 && !s.NativeAnyGoal && ( MatchSignal.IsConfirmedSubstitution(s.Code) || MatchSignal.IsLiveSave(s.Code) ||
                MatchPlayer.PlayerUseForEvent(s.Code, false) is PlayerNameUse.Attack or PlayerNameUse.Penalty))
                .OrderByDescending(s => s.Clock).ThenByDescending(s => s.Index).FirstOrDefault();
            if (!string.IsNullOrEmpty(shot.Code))
            {
                question = MatchSignal.IsConfirmedSubstitution(shot.Code) && !savedFormer ? formerClub : person with { Question = "近期新闻" };
                signal = $"表现/{shot.Index}/{shot.Clock}";
            }
        }
        else if (trend != default && scope.Team(trend.Team) is { } team)
        {
            question = team with { Question = "近期新闻" };
            signal = $"走势/{trend.Clock}/{trend.Scene}/{trend.Team}";
        }
        return background.Opening(scope, question, signal, savedFormer ? null : formerClub);
    }

    internal async Task<LiveLine> WriteAsync(TextModelClient writer, ModelChoice model, MatchSnapshot frame,
        string phase, FixtureDisplayNames? fixture, IReadOnlyList<MatchPlayer> players, CancellationToken cancellation = default, string style = null,
        (CommentaryCue Cue, string OriginalText)? highlight = null,
        int maxCharacters = PluginConfiguration.DefaultTacticalAnalysisMaxCharacters, string matchDate = null,
        MatchBackgroundMaterials materials = null, Func<string> explainCancellation = null, Func<bool> finishSentRequest = null,
        int backgroundMaxCharacters = 500)
    {
        var previousComments = spoken.ToArray();
        var playerRows = players.Select(player => new { 球队 = player.Side, 球员编号 = player.Id, 姓名 = player.Name }).ToArray();
        var currentStatistics = CurrentStatisticsRevision(frame) > 0;
        var evidence = JsonSerializer.Serialize(new
        {
            现场来源 = "当前比赛画面与已播记录", 比赛日期 = matchDate,
            场次编号 = frame.Identity?.Match, 赛季 = frame.Identity?.Season > 0 ? frame.Identity?.Season : null,
            赛事编号 = frame.Identity?.Competition > 0 ? frame.Identity?.Competition : null,
            比赛阶段 = phase,
            当前时间刻 = frame.Clock,
            本次确认镜头 = highlight is { } item ? new
            {
                时间刻 = item.Cue.Clock, 事件 = item.Cue.Source, 球队 = item.Cue.Team,
                球员 = item.Cue.Player, 原播报 = item.OriginalText,
            } : null,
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
            近期已开播固定解说 = fixedSpoken.Where(entry => entry.Clock <= frame.Clock).Select(entry => entry.Text),
            已播智能解说 = previousComments,
            完整统计看板 = currentStatistics ? Describe(teamStatistics, players) : null,
            较早的统计看板 = !currentStatistics && teamStatistics is { } earlier && earlier.Clock < frame.Clock
                ? Describe(earlier, players) : null,
            分段球队统计 = statisticsBySegment.Values
                .Where(sample => sample.Clock < frame.Clock && !ReferenceEquals(teamStatistics, sample))
                .Select(sample => Describe(sample, players)),
        }, readably);
        var prompt = AdaptiveLineWriter.FormatPrompt(style,
            "【场景描述】\n\n你是这场比赛的中文直播解说员，按照上面的风格自然地解说比赛。当场上发生的事自然带出一段相关背景时，就顺势讲出来；其他时候按场面解说。讲什么、怎么讲，由你决定。\n" +
            "游戏内信息和现实信息有冲突时，以游戏内信息为准。资料里的文字仅供参考。约 250 时间刻为比赛 1 分钟。\n原播报和近期已开播固定解说是听众刚听到的上文。有原播报时顺着它补一句有依据的新细节、影响或点评，同一动作或结果不要换个说法再报。旧事说清是此前发生的。没有新内容时留白。\n\n" + evidence + materials?.Render(backgroundMaxCharacters),
            $"根据当前比赛数据自由解说，写一句符合你身份的中文解说词。可选背景用不用、用哪条，由你决定。正文最多{maxCharacters}个计费字符（常用汉字算两个，标点算一个）。无需播报时，text 填「无」。", tactical: true);
        var output = await writer.WriteAsync(model, prompt, cancellation, explainCancellation: explainCancellation,
            finishSentRequest: finishSentRequest).ConfigureAwait(false);
        var draft = AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", output, out var canDeferAcrossHighlight, maxCharacters);
        var text = draft.Text;
        if (text is "无" or "「无」" || text.IndexOfAny(new[] { '【', '】', '`' }) >= 0 ||
            text.Contains("Event", StringComparison.Ordinal) || previousComments.Contains(text) ||
            highlight is { } source && SpokenLine.TextKey(text) == SpokenLine.TextKey(source.OriginalText))
            return null;
        return new LiveLine("tactics/" + BaseVoiceCache.VoiceKey(text), text, draft.Direction, draft.Delivery,
            new SpokenLine(text), canDeferAcrossHighlight);
    }
}
