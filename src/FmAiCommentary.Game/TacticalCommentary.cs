using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    private const int IndividuallyCachedHistoryRows = 256;
    private static readonly JsonSerializerOptions readably = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Dictionary<(int Index, int Clock, string Code), MatchSignal> observations = new();
    private readonly HashSet<(int Clock, string Team, CommentaryScene Scene)> observedTrends = new();
    private readonly List<(int Clock, string Text)> spoken = new();
    private readonly Queue<(int Clock, string Text)> fixedSpoken = new();
    private readonly SortedDictionary<int, TacticalTeamStatistics> statisticsBySegment = new();
    private TacticalTeamStatistics teamStatistics;
    private TacticalTeamStatistics invalidatedStatistics;
    private int lastObservedClock;
    private MatchMode lastMode;
    private bool awaitingCut;
    private readonly HashSet<(int Index, int Clock, string Code)> shotBoundaries = new();
    private readonly HashSet<(int Index, int Clock, string Code)> rewoundSignals = new();
    private PlayerIdentity[] promptRoster;

    private sealed record PlayerIdentity(string 球队, int 球员编号, string 姓名);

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
        awaitingCut |= frame.Mode != lastMode || frame.Clock < lastObservedClock;
        lastMode = frame.Mode;
        if (frame.Mode == MatchMode.Replay)
            return false;
        var rewound = frame.Clock < lastObservedClock;
        if (rewound)
        {
            invalidatedStatistics = teamStatistics ?? invalidatedStatistics;
            teamStatistics = null;
            foreach (var key in observations.Keys.Where(key => key.Clock > frame.Clock).ToArray())
            {
                rewoundSignals.Add(key);
                observations.Remove(key);
            }
            foreach (var sample in statisticsBySegment.Where(sample => sample.Value.Clock >= frame.Clock).ToArray())
                statisticsBySegment.Remove(sample.Key);
            observedTrends.RemoveWhere(trend => trend.Clock > frame.Clock);
            fixedSpoken.Clear();
        }
        lastObservedClock = frame.Clock;
        foreach (var signal in frame.Signals.OrderBy(s => s.Clock).ThenBy(s => s.Index))
            if (signal.Clock <= frame.Clock)
            {
                var key = (signal.Index, signal.Clock, signal.Code);
                if (observations.TryAdd(key, signal))
                {
                    // 重新读到回退前的记录时保留原分界，等真正的新动作再断开。
                    if (rewoundSignals.Remove(key)) continue;
                    if (awaitingCut) shotBoundaries.Add(key);
                    awaitingCut = false;
                    continue;
                }
                var old = observations[key];
                if (old.Team == signal.Team && (old.IncomingPlayers.Length == 0 && old.PlayerId <= 0 && signal.PlayerId > 0 ||
                    signal.IncomingPlayers.Length > old.IncomingPlayers.Length))
                    observations[key] = signal;
            }
        return rewound;
    }

    internal void Reset()
    {
        observations.Clear();
        shotBoundaries.Clear();
        rewoundSignals.Clear();
        awaitingCut = false;
        lastMode = MatchMode.Idle;
        observedTrends.Clear();
        spoken.Clear();
        fixedSpoken.Clear();
        statisticsBySegment.Clear();
        teamStatistics = null;
        invalidatedStatistics = null;
        promptRoster = null;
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

    internal void MarkSpoken(string text) => spoken.Add((lastObservedClock, text));

    internal void MarkSpoken(LiveLine line)
    {
        MarkSpoken(line.Text);
    }

    internal void ObserveTrend(CommentaryCue cue) => observedTrends.Add((cue.Clock, cue.Team, cue.Scene));

    private static string MatchTime(int clock)
    {
        var seconds = (long)clock * 60 / 250;
        return FormattableString.Invariant($"{seconds / 60:00}:{seconds % 60:00}");
    }

    private static string EventTeam(string side, string home, string away) => side switch
    {
        "Home" => string.IsNullOrWhiteSpace(home) ? "主队" : home,
        "Away" => string.IsNullOrWhiteSpace(away) ? "客队" : away,
        _ => null,
    };

    private static (string Role, string Action, string Result) EventFacts(MatchSignal signal) =>
        signal.Code switch
        {
            "EventGoalieCatchBall" => ("接球方", "门将抱住球", (string)null),
            "EventGoalkeeperPunch" or "EventKeeperPunchesBallAway" => ("解围方", "门将用拳击球解围", null),
            _ when MatchSignal.IsPenaltySave(signal.Code) => ("扑救方", "门将扑救点球", "扑出"),
            _ when MatchSignal.IsSave(signal.Code) => DescribeSave(signal),
            "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or
                "EventKeeperDropsBallToPreventHandlingOutOfArea" => ("门将方", "门将处理球", "脱手"),
            "EventGoalkeeperGivesBallAway" => ("门将方", "门将处理球", "丢失球权"),
            "EventBlockShot" or "EventBlockShotHeader" => ("防守方", "封堵射门", "挡出"),
            "EventClearedOffLine" or "EventBlockedOnLine" => ("防守方", "门线解围", "挡出"),
            "EventKeyClearance" => ("防守方", "关键解围", null),
            "EventPerfectSlideTackle" => ("防守方", "铲球", "抢断"),
            "EventRestartGoalKick" => ("获判方", "获得球门球", null),
            "EventRestartThrowIn" => ("获判方", "获得界外球", null),
            "EventRestartCorner" => ("获判方", "获得角球", null),
            "EventRestartFreekick" or "EventRestartIndirectFreekick" => ("获判方", "获得任意球", null),
            "EventRestartOffside" => (null, "越位判罚", null),
            "EventTakeGoalKick" => ("开球方", "开出球门球", null),
            "EventTakeThrowIn" or "EventTakeThrowInNoDest" => ("掷球方", "掷出界外球", null),
            "EventTakeFreeKick" or "EventShortFreeKick" => ("主罚方", "开出任意球", null),
            "EventShotFromAngleVolley" => ("射门方", "从斜角凌空射门", null),
            "EventShotHeader" => ("射门方", "头球射门", null),
            _ when MatchCommentary.DirectScoringScene(signal.Code, signal.NativeAnyGoal) == CommentaryScene.OwnGoal =>
                ("乌龙球方", "打入乌龙球", "乌龙球"),
            _ when MatchCommentary.DirectScoringScene(signal.Code, signal.NativeAnyGoal) != null =>
                ("游戏报告的进球队", "游戏报告进球", "报告进球"),
            "EventMissedEasyChanceClose" or "EventMissedEasyChanceNotClose" or "EventMissedHatTrickEasyChance" or
                "EventSoloGoalMissed" or "EventPlayerMissesBigChance" => ("射门方", "射门", "错失良机"),
            "EventIntoSideNetting" => ("射门方", "射门", "击中边网"),
            "EventPenaltyHitsBar" => ("主罚方", "主罚点球", "击中横梁"),
            _ when MatchSignal.IsPenaltyMiss(signal.Code) => ("主罚方", "主罚点球", "罚失"),
            "EventDefaultShot" or "EventShotLowDrive" or "EventShotBanana" or "EventShotHopeRightFoot" => ("射门方", "射门", null),
            "EventShotVolley" or "EventShotVolleyLeftFoot" or "EventShotVolleyRightFoot" => ("射门方", "凌空射门", null),
            "EventShotHalfVolley" => ("射门方", "半凌空射门", null),
            "EventShotFreeKick" or "EventShotFromDistanceFreeKick" or "EventShotFromAngleFreeKick" => ("主罚方", "任意球射门", null),
            var code when ShotResult(code) is { } outcome =>
                ("射门方", code.StartsWith("EventHeader", StringComparison.Ordinal) ? "头球射门" : "射门", outcome),
            var code when code.StartsWith("EventShot", StringComparison.Ordinal) && code.Contains("Header", StringComparison.Ordinal) =>
                ("射门方", "头球射门", null),
            var code when code.StartsWith("EventShotFromDistance", StringComparison.Ordinal) ||
                code.StartsWith("EventShotDistance", StringComparison.Ordinal) => ("射门方", "远射", null),
            "EventRestartPenalty" => ("获判方", "获得点球", null),
            "EventGoalDisallowed" or "EventIllegalGoalScored" or "EventScoredIllegalPenalty" => (null, "进球判罚", "进球无效"),
            var code when code.StartsWith("EventShotFromAngle", StringComparison.Ordinal) => ("射门方", "斜角射门", null),
            var code when code.StartsWith("EventSecondYellowCard", StringComparison.Ordinal) => ("受罚方", "领到第二张黄牌", "两黄变一红"),
            _ when signal.NativeSendingOff || signal.Code.StartsWith("EventSentOff", StringComparison.Ordinal) =>
                ("受罚方", "被罚下", "红牌"),
            "EventPlayerBookedMissesNextMatch" => (null, "下场停赛", null),
            "EventYellowCard" or "EventPlayerDoneForDiving" => ("受罚方", "被警告", "黄牌"),
            var code when code.Contains("Booked", StringComparison.Ordinal) || code.Contains("Booking", StringComparison.Ordinal) =>
                ("受罚方", "被警告", "黄牌"),
            "EventHandBall" or "EventHandBallPastTense" => ("犯规方", "手球", "犯规"),
            var code when code.StartsWith("EventFoul", StringComparison.Ordinal) => ("犯规方", MatchCommentary.FoulScene(code) switch
            {
                CommentaryScene.TripFoul => "绊人",
                CommentaryScene.ShirtPullFoul => "拉球衣",
                CommentaryScene.TwoFootedFoul => "双脚铲球",
                CommentaryScene.SlidingTackleFoul => "滑铲",
                CommentaryScene.HighFootFoul => "抬脚过高",
                CommentaryScene.PushFoul => "推人",
                CommentaryScene.ObstructionFoul => "阻挡",
                _ => "犯规",
            }, "犯规"),
            _ when signal.NativeCornerTaken => ("主罚方", "开出角球", null),
            _ when signal.NativeFreeKickTaken => ("主罚方", "开出任意球", null),
            "EventGoodIntercept" => ("拦截方", "拦截来球", null),
            "EventClearBall" => ("解围方", "解围", null),
            "EventHeadClear" => ("解围方", "头球解围", null),
            "EventRunPastOpponent" or "EventRunPastOpponentWithPace" => ("带球方", "带球越过对手", null),
            "EventCreateSpaceWithSkillMove" => ("持球方", "用脚下动作拉开空间", null),
            "EventAttemptPassFloor" => ("传球方", "尝试地面传球", null),
            "EventOneTwoPass" => ("传球方", "二过一配合", null),
            "EventPassMediumForwardFirstTimeIntoPath" => ("传球方", "第一时间向前中距离传球，送到队友跑动路线上", null),
            "EventPassBallDownLine" => ("传球方", "沿边线送球", null),
            "EventCrossIt" or "EventCrossToPlayer" => ("传球方", "传中", null),
            "EventCrossHighFarPostFromRight" => ("传球方", "从右路高球传向后点", null),
            "EventCrossLowNearPostFromRight" => ("传球方", "从右路低球传向前点", null),
            "EventTakeCorner" => ("主罚方", "开出角球", null),
            "EventPlayBallAheadAndRunOntoWithSkillMoveBasic" => ("持球方", "向前趟球", null),
            "EventGoalkeeperClearBall" or "EventGoalkeeperClearanceFromHeld" => ("解围方", "门将解围", null),
            "EventGoalkeeperThrowPass" => ("传球方", "门将手抛球", null),
            _ when MatchSignal.IsKickoff(signal.Code) => ("开球方", "开球", null),
            _ when MatchSignal.IsConfirmedSubstitution(signal.Code) => ("换人方", "换人", null),
            _ when MatchSignal.IsGoalVerdictOrReview(signal.Code) => (null, "进球或判罚复核记录", null),
            _ when MatchSignal.IsPenaltyTaken(signal.Code) => ("主罚方", "主罚点球", null),
            var code when code.StartsWith("EventPassShort", StringComparison.Ordinal) => ("传球方", "短传", null),
            var code when code.StartsWith("EventPassMedium", StringComparison.Ordinal) => ("传球方", "中距离传球", null),
            var code when code.StartsWith("EventPassLong", StringComparison.Ordinal) => ("传球方", "长传", null),
            "EventGreatAssist" => ("助攻方", "精彩助攻", null),
            "EventFindsAGap" => ("进攻方", "发现空当", null),
            "EventSilentClearCutChance" => ("机会方", "获得绝佳机会", null),
            "EventSilentHalfChance" => ("机会方", "获得机会", null),
            "EventHeadIt" => ("触球方", "头球触球", null),
            "EventInterceptThroughBall" => ("拦截方", "拦截直塞球", null),
            "EventWait" => ("持球方", "持球观察", null),
            "EventCrossLowNearPostFromLeftFirstTime" => ("传球方", "从左路第一时间低球传向前点", null),
            var code when MatchCommentary.IsCrossEvent(code) => ("传球方", MatchCommentary.CrossScene(code) switch
            {
                CommentaryScene.HighCrossLeft => "从左路高球传中",
                CommentaryScene.HighCrossRight => "从右路高球传中",
                CommentaryScene.LowCrossLeft => "从左路低球传中",
                CommentaryScene.LowCrossRight => "从右路低球传中",
                CommentaryScene.FirstTimeCross => "第一时间传中",
                _ => "传中",
            }, null),
            var code when MatchSignal.IsPass(code) => ("传球方", "传球", null),
            _ => (null, (string)null, null),
        };

    private IEnumerable<MatchSignal> InMatchOrder(IEnumerable<MatchSignal> signals)
    {
        var shots = new MatchCommentary.ShotSequence();
        foreach (var signal in signals.OrderBy(s => s.Clock).ThenBy(s => s.Index))
        {
            if (shotBoundaries.Contains((signal.Index, signal.Clock, signal.Code))) shots.Reset();
            var shot = shots.Observe(signal).Attempt;
            var defending = MatchSignal.IsSave(signal.Code) || MatchSignal.IsPenaltySave(signal.Code) ||
                signal.Code is "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or
                    "EventKeeperDropsBallToPreventHandlingOutOfArea" or "EventGoalkeeperGivesBallAway" or
                    "EventBlockShot" or "EventBlockShotHeader" or "EventClearedOffLine" or "EventBlockedOnLine" or "EventKeyClearance";
            if (shot is { } attempt && (defending ? signal.Team == attempt.Team :
                EventFacts(signal).Role == "射门方" && MatchCommentary.ShotSequence.Conflicts(
                    attempt.PlayerId, attempt.Team, signal.PlayerId, signal.Team)))
                yield return signal with { PlayerId = 0, PlayerText = null };
            else
                yield return signal;
        }
    }

    private static object DescribeObservation(MatchSignal signal, string home, string away, IReadOnlyList<MatchPlayer> players)
    {
        var (role, action, result) = EventFacts(signal);
        var knownName = !string.IsNullOrWhiteSpace(signal.PlayerText);
        return new
        {
            时间刻 = signal.Clock, 比赛时间 = MatchTime(signal.Clock), 事件编号 = signal.Index >= 0 ? signal.Index : (int?)null,
            事件 = signal.Code, 球队 = EventTeam(signal.Team, home, away), 球队角色 = role,
            球员 = role == null && !knownName ? null : signal.PlayerId <= 0 && knownName && signal.IncomingPlayers.Length == 0
                ? signal.PlayerText : EventPlayer(signal, players)?.Name,
            动作 = action, 结果 = result,
            上场球员 = signal.IncomingPlayers is { Length: > 0 } incoming
                ? incoming.Select(player => MatchPlayer.Resolve(signal.Team, new[] { player.Id }, players)?.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray() : null,
        };
    }

    private static string ShotResult(string code)
    {
        if (MatchCommentary.WoodworkPosition(code) is { } position)
            return position == "woodwork/bar" ? "击中横梁" : "击中门柱";
        if (code.Contains("Woodwork", StringComparison.Ordinal)) return "击中门框";
        if (!code.StartsWith("EventShot", StringComparison.Ordinal) && !code.StartsWith("EventHeader", StringComparison.Ordinal))
            return null;
        if (code.Contains("Deflected", StringComparison.Ordinal)) return "变向";
        if (code.Contains("Wide", StringComparison.Ordinal)) return "偏出";
        if (code.Contains("Over", StringComparison.Ordinal)) return "高出";
        return null;
    }

    private static CommentaryScene SaveResult(MatchSignal signal)
    {
        var code = signal.Code;
        var initial = code.Contains("Tipped", StringComparison.Ordinal) ? CommentaryScene.TippedSave :
            code.Contains("Parry", StringComparison.Ordinal) ? CommentaryScene.ParriedSave :
            code.EndsWith("Held", StringComparison.Ordinal) ? CommentaryScene.HeldSave : CommentaryScene.ShotSaved;
        return MatchCommentary.AlignSaveWithDescription(initial, signal.DisplayText);
    }

    private static (string, string, string) DescribeSave(MatchSignal signal)
    {
        var code = signal.Code;
        return SaveResult(signal) switch
        {
            CommentaryScene.ParriedSave => ("扑救方", "门将挡出射门", "挡出"),
            CommentaryScene.HeldSave => ("扑救方", "门将抱住射门来球", "抱住"),
            CommentaryScene.KeeperSpill => ("扑救方", "门将扑救后脱手", "脱手"),
            CommentaryScene.TippedSave => ("扑救方", "门将把射门托开",
                code.EndsWith("TippedOver", StringComparison.Ordinal) ? "托出横梁" :
                code.EndsWith("TippedWide", StringComparison.Ordinal) ? "托出底线" : "托开"),
            _ => ("扑救方", "门将扑救", null),
        };
    }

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

    internal MatchBackgroundMaterials BackgroundAtOpening(MatchBackground background, BackgroundScope scope, MatchSnapshot frame,
        CommentaryCue highlight, string phase, IReadOnlyList<MatchPlayer> players, SavedMatchHistory saved)
    {
        if (background == null) return null;
        if (frame.Mode == MatchMode.Replay || frame.FastForwarding || highlight != null && !MatchCommentary.IsConfirmedHighlight(highlight))
            return background.ForWriting(scope, 0);
        if (highlight != null) return background.ForWriting(scope, HighlightPlayer(highlight, frame, players)?.Id ?? 0);
        var recent = observations.Values.Concat(frame.Signals.Where(s => !observations.ContainsKey((s.Index, s.Clock, s.Code))))
            .Where(s => s.Clock <= frame.Clock);
        var observed = InMatchOrder(recent).Where(s => frame.Clock - s.Clock <= 250).LastOrDefault(s => s.NativeAnyGoal ||
            EventFacts(s).Role is "换人方" or "主罚方" or "射门方" or "防守方" or "扑救方" or "门将方" or "游戏报告的进球队");
        return background.ForWriting(scope, EventPlayer(observed, players)?.Id ?? 0);
    }

    private static MatchPlayer? EventPlayer(MatchSignal signal, IReadOnlyList<MatchPlayer> players)
    {
        if (signal.IncomingPlayers is { Length: > 1 }) return null;
        var id = signal.IncomingPlayers is { Length: 1 } incoming ? incoming[0].Id : signal.PlayerId;
        return id > 0 ? MatchPlayer.Resolve(signal.Team, new[] { id }, players) : null;
    }

    private MatchPlayer? HighlightPlayer(CommentaryCue cue, MatchSnapshot frame, IReadOnlyList<MatchPlayer> players)
    {
        if (cue.ConflictingShooter) return null;
        if (cue.Actor is { } actor)
        {
            if (actor.Team != cue.Team || actor.Role is CalloutRole.Defender or CalloutRole.Keeper && cue.Shooter?.Team == actor.Team)
                return null;
            if (actor.Id > 0) return MatchPlayer.Resolve(actor.Team, new[] { actor.Id }, players);
        }
        var key = (cue.SignalIndex, cue.Clock, cue.Source);
        if (!observations.TryGetValue(key, out var signal))
            signal = frame.Signals.FirstOrDefault(s => (s.Index, s.Clock, s.Code) == key);
        return signal.Team == cue.Team ? EventPlayer(signal, players) : null;
    }

    internal async Task<LiveLine> WriteAsync(TextModelClient writer, ModelChoice model, MatchSnapshot frame,
        string phase, FixtureDisplayNames? fixture, IReadOnlyList<MatchPlayer> players, CancellationToken cancellation = default, string style = null,
        (CommentaryCue Cue, string OriginalText)? highlight = null,
        int? maxCharacters = null, string matchDate = null,
        MatchBackgroundMaterials materials = null, Func<string> explainCancellation = null, Func<bool> finishSentRequest = null,
        int? backgroundMaxCharacters = null, Action<JsonNode, string> reportWritingInput = null,
        Action<string, string> reportRejectedText = null, object prematchFacts = null, Guid? usageMatch = null)
    {
        var characterLimit = maxCharacters ?? PluginConfiguration.DefaultTacticalAnalysisMaxCharacters;
        var prematch = phase == "赛前";
        var previousComments = spoken.ToArray();
        var playerRows = players.Select(player => new PlayerIdentity(player.Side, player.Id, player.Name)).ToArray();
        var currentStatistics = CurrentStatisticsRevision(frame) > 0;
        var evidence = JsonSerializer.Serialize(new
        {
            现场来源 = "当前比赛画面与已播记录", 比赛日期 = matchDate,
            场次编号 = frame.Identity?.Match, 赛季 = frame.Identity?.Season > 0 ? frame.Identity?.Season : null,
            赛事编号 = frame.Identity?.Competition > 0 ? frame.Identity?.Competition : null,
            比赛阶段 = phase,
            当前时间刻 = frame.Clock, 当前比赛时间 = MatchTime(frame.Clock),
            本次确认镜头 = highlight is { } item ? new
            {
                时间刻 = item.Cue.Clock, 事件 = item.Cue.Source, 球队 = item.Cue.Team,
                球员 = HighlightPlayer(item.Cue, frame, players)?.Name ?? (item.Cue.ConflictingShooter || item.Cue.Actor?.Id > 0 ? null : item.Cue.Player), 原播报 = item.OriginalText,
            } : null,
            主队 = fixture?.Home,
            客队 = fixture?.Away,
            赛事 = fixture?.Competition ?? frame.Competition,
            主队进球 = frame.HomeGoals,
            客队进球 = frame.AwayGoals,
            总比分 = frame.Aggregate.HasValue ? new[] { frame.Aggregate.Value.Home, frame.Aggregate.Value.Away } : null,
            赛前资料 = prematch ? new
            {
                首发名单 = players.Where(player => player.Starter).Select(player =>
                    new { 球队 = player.Side, 球员编号 = player.Id, 球员 = player.Name, 当场队长 = player.Captain }),
                天气 = frame.Weather,
                决赛 = frame.IsFinal ? "决赛" : null,
                比赛背景 = prematchFacts,
            } : null,
            球员 = playerRows,
            精彩画面观察 = InMatchOrder(observations.Values.Where(signal => signal.Clock <= frame.Clock))
                .Select(signal => DescribeObservation(signal, fixture?.Home, fixture?.Away, players)),
            已观察到的阶段走势 = observedTrends.Where(trend => trend.Clock <= frame.Clock).OrderBy(trend => trend.Clock)
                .Select(trend => new { 时间刻 = trend.Clock, 比赛时间 = MatchTime(trend.Clock),
                    球队 = EventTeam(trend.Team, fixture?.Home, fixture?.Away), 走势 = trend.Scene.ToString() }),
            近期已开播固定解说 = fixedSpoken.Where(entry => entry.Clock <= frame.Clock)
                .Select(entry => new { 对应事件时间刻 = entry.Clock, 对应事件时间 = MatchTime(entry.Clock), 台词 = entry.Text }),
            已播智能解说 = previousComments.Where(entry => entry.Clock <= frame.Clock)
                .Select(entry => new { 时间刻 = entry.Clock, 比赛时间 = MatchTime(entry.Clock), 台词 = entry.Text }),
            完整统计看板 = currentStatistics ? Describe(teamStatistics, players) : null,
            较早的统计看板 = !currentStatistics && teamStatistics is { } earlier && earlier.Clock < frame.Clock
                ? Describe(earlier, players) : null,
            分段球队统计 = statisticsBySegment.Values
                .Where(sample => sample.Clock < frame.Clock && !ReferenceEquals(teamStatistics, sample))
                .Select(sample => Describe(sample, players)),
        }, readably);
        var background = materials?.Render(backgroundMaxCharacters ?? PluginConfiguration.DefaultMatchBackgroundMaxCharacters);
        if (background?.Length == 0) background = null;
        reportWritingInput?.Invoke(JsonNode.Parse(evidence), background);
        var cacheable = TextModelClient.UsesDeepSeekFlashCache(model?.Model, model?.Endpoint, model?.ApiType);
        var requestEvidence = highlight.HasValue || cacheable ? JsonNode.Parse(evidence).AsObject() : null;
        var purpose = prematch ? "赛前介绍" : highlight.HasValue ? "精彩镜头点评" : "普通战术分析";
        var settings = writer.Prompts?.ForTask(purpose)
            ?? PromptSettings.Defaults;
        var task = WritingTask(settings, prematch, highlight?.OriginalText, highlight.HasValue, background != null);
        if (highlight is { } confirmed)
        {
            requestEvidence["本次确认镜头"].AsObject().Remove("原播报");
            foreach (var name in new[] { "近期已开播固定解说", "已播智能解说" })
            {
                var spokenLines = requestEvidence[name].AsArray();
                foreach (var duplicate in spokenLines.Where(entry => (string)entry["台词"] == confirmed.OriginalText).ToArray())
                    spokenLines.Remove(duplicate);
            }
        }
        var prompt = FormatWritingPrompt(style, cacheable ? null : requestEvidence?.ToJsonString(readably) ?? evidence,
            background, characterLimit, highlight.HasValue, settings);
        if (cacheable && playerRows.Length > 0) promptRoster ??= playerRows;
        var promptParts = cacheable ? CacheablePrompt(prompt, requestEvidence, background, frame.Clock,
            promptRoster ?? playerRows, playerRows, task) : null;
        if (!cacheable)
            prompt += task;
        var trace = new TextModelClient.WritingTrace(writer, model, settings.Version, promptParts ?? new[] { prompt });
        var output = await trace.Receive(writer.WriteAsync(model, prompt, cancellation, matchId: usageMatch, explainCancellation: explainCancellation,
            finishSentRequest: finishSentRequest, promptParts: promptParts, trace: trace),
            purpose, "tactics", cancellation).ConfigureAwait(false);
        BaseVoiceLine draft;
        bool canDeferAcrossHighlight;
        string candidateText = null;
        try
        {
            draft = AdaptiveLineWriter.Parse(CommentaryScene.TacticalAnalysis, "tactics", output, out canDeferAcrossHighlight,
                characterLimit, content => candidateText = content);
        }
        catch (InvalidDataException error)
        {
            trace.Rejected(error, purpose, "tactics");
            var reason = candidateText != null &&
                DoubaoSpeechClient.EstimateBillableCharacters(AdaptiveLineWriter.NormalizeDraftText(candidateText)) > characterLimit
                ? "正文超过计费字数上限" : "写词格式或配音参数无效";
            reportRejectedText?.Invoke(candidateText, reason);
            throw;
        }
        var text = draft.Text;
        var rejection = text is "无" or "「无」" ? "写词留白" :
            text.IndexOfAny(new[] { '【', '】', '`' }) >= 0 || text.Contains("Event", StringComparison.Ordinal) ? "正文包含非播报内容" :
            previousComments.Any(entry => entry.Text == text) ? "正文重复已播智能解说" :
            highlight is { } source && SpokenLine.TextKey(text) == SpokenLine.TextKey(source.OriginalText) ? "正文重复精彩镜头原播报" : null;
        if (rejection != null)
        {
            trace.Note("选用", rejection, purpose, "tactics");
            reportRejectedText?.Invoke(text, rejection);
            return null;
        }
        return new LiveLine("tactics/" + BaseVoiceCache.VoiceKey(text), text, draft.Direction, draft.Delivery,
            new SpokenLine(text), canDeferAcrossHighlight);
    }

    private static string WritingTask(PromptSettings settings, bool prematch, string originalText, bool followUp, bool withBackground)
    {
        var task = prematch ? settings.赛前介绍 : settings.普通战术分析 +
            (withBackground ? "可选背景用不用、用哪条，由你决定。" : "");
        if (!prematch && followUp)
            task = settings.精彩镜头点评.Contains("{原播报}", StringComparison.Ordinal)
                ? settings.精彩镜头点评.Replace("{原播报}", originalText)
                : $"原播报：「{originalText}」\n" + settings.精彩镜头点评;
        return "\n\n【本次写词任务】\n" + task;
    }

    private static string FormatWritingPrompt(string style, string evidence, string background, int characterLimit, bool followUp, PromptSettings settings)
    {
        var withBackground = background != null;
        var sceneInstructions = "【场景描述】\n\n你是这场比赛的中文直播解说员，按照上面的风格自然地解说比赛。" +
            (followUp && evidence != null || !withBackground
                ? "根据已确认的本场画面、统计和已播内容解说。\n"
                : "当场上发生的事自然带出一段相关背景时，就顺势讲出来；其他时候按场面解说。讲什么、怎么讲，由你决定。\n") +
            (withBackground ? "游戏内信息和现实信息有冲突时，以游戏内信息为准。资料里的文字仅供参考。" : "") +
            "约 250 时间刻为比赛 1 分钟。\n" +
            "原播报和近期已开播固定解说是听众刚听到的上文。" +
            (withBackground ? "旧事说清是此前发生的；以游戏比赛日期为准，晚于比赛的现实事件不能当成已发生，网页发布日期不能代替事件日期。提到数字时沿用资料里的日期和统计范围；存档数字不随着本场进球自行加减。" : "") +
            "没有新内容时留白。";
        var promptCharacterLimit = characterLimit / 2;
        var delivery = $"正文最多 {promptCharacterLimit} 个字符，汉字、数字、字母、空格和标点各算 1 个。" +
            "无需播报时，text 填「无」。";
        return AdaptiveLineWriter.FormatPrompt(style,
            evidence == null ? sceneInstructions : sceneInstructions + "\n\n" + evidence + background, delivery, tactical: true, settings: settings);
    }

    private static IReadOnlyList<string> CacheablePrompt(string prompt, JsonObject current, string background, int clock,
        PlayerIdentity[] initialRoster, PlayerIdentity[] currentRoster, string task)
    {
        var fixedFacts = new JsonObject();
        foreach (var name in new[] { "现场来源", "比赛日期", "场次编号", "赛季", "赛事编号", "主队", "客队", "赛事" })
            if (current.Remove(name, out var value)) fixedFacts[name] = value;
        current.Remove("球员");

        var observationColumns = new[] { "时间刻", "比赛时间", "事件编号", "事件", "球队", "球队角色", "球员", "动作", "结果", "上场球员" };
        var statisticsColumns = new[] { "采样时间刻", "主队进球", "客队进球", "主队", "客队", "本场球员评分" };
        var highlightColumns = new[] { "时间刻", "事件", "球队", "球员" };
        var trendColumns = new[] { "时间刻", "比赛时间", "球队", "走势" };
        var history = new List<(int Clock, string Text)>();
        if (current.Remove("精彩画面观察", out var observations))
            foreach (var observation in observations.AsArray())
                history.Add((observation["时间刻"].GetValue<int>(),
                    JsonSerializer.Serialize(new object[] { "镜头" }.Concat(observationColumns.Select(name => (object)observation[name])), readably)));
        if (current.Remove("分段球队统计", out var segments))
            foreach (var sample in segments.AsArray())
                history.Add((sample["采样时间刻"].GetValue<int>(),
                    JsonSerializer.Serialize(new object[] { "统计" }.Concat(statisticsColumns.Select(name => (object)sample[name])), readably)));

        foreach (var name in new[] { "完整统计看板", "较早的统计看板" })
            if (current.Remove(name, out var sample))
                current[name] = sample is null ? null : TakeColumns(sample.AsObject(), statisticsColumns);
        if (current.Remove("本次确认镜头", out var highlight))
            current["本次确认镜头"] = highlight is null ? null : TakeColumns(highlight.AsObject(), highlightColumns);
        if (current.Remove("已观察到的阶段走势", out var trends))
            current["已观察到的阶段走势"] = new JsonArray(trends.AsArray().Select(row => (JsonNode)TakeColumns(row.AsObject(), trendColumns)).ToArray());
        current["当前比赛分钟"] = Math.Max(1, clock / 250 + 1);
        var removed = initialRoster.Except(currentRoster).ToArray();
        var added = currentRoster.Except(initialRoster).ToArray();
        current["名单变化"] = removed.Length == 0 && added.Length == 0 ? null :
            JsonSerializer.SerializeToNode(new { 移除 = removed, 补充 = added }, readably);
        var columns = JsonSerializer.Serialize(current.Select(field => field.Key), readably);
        var statistics = JsonSerializer.Serialize(statisticsColumns, readably);
        var observationHeader = JsonSerializer.Serialize(observationColumns, readably);
        var parts = new List<string>(Math.Min(history.Count, IndividuallyCachedHistoryRows) + 5)
        {
            prompt + "\n\n最后一条是当前现场。比分和时间以当前现场为准，有确认镜头就从原播报接话。" +
                "旧镜头只供理解前情，改判后的旧进球不能当成有效进球。" +
                "只记录起脚的射门不补写射门结果。可自然点评。" +
                (background != null ? "可使用有依据的背景。\n" : "\n") +
                "固定球员资料只用于辨认身份。当前名单按最新的名单变化先移除、再补充，空值表示沿用固定资料；名单不能证明球员在场，换人以镜头或原播报为准。\n" +
                "【当前现场列名】" + columns + "\n统计列：" + statistics +
                "\n确认镜头列：" + JsonSerializer.Serialize(highlightColumns, readably) +
                "\n阶段走势列：" + JsonSerializer.Serialize(trendColumns, readably),
            "【固定球员资料】\n" + JsonSerializer.Serialize(initialRoster.OrderBy(player => player.球队 == "Home" ? 0 : 1)
                .ThenBy(player => player.球员编号), readably),
            "【本场固定资料】\n" + fixedFacts.ToJsonString(readably) +
                "\n\n【比赛镜头与统计记录】镜头列：" + observationHeader + "\n统计列：" + statistics
        };
        var orderedHistory = history.OrderBy(entry => entry.Clock).Select(entry => entry.Text).ToArray();
        parts.AddRange(orderedHistory.Take(IndividuallyCachedHistoryRows));
        if (orderedHistory.Length > IndividuallyCachedHistoryRows)
            parts.Add(string.Join("\n", orderedHistory.Skip(IndividuallyCachedHistoryRows)));
        parts.Add("【当前现场】\n" + JsonSerializer.Serialize(current.Select(field => field.Value), readably) + background + task);
        return parts;
    }

    private static JsonArray TakeColumns(JsonObject row, IEnumerable<string> columns) =>
        new(columns.Select(column => row.Remove(column, out var value) ? value : null).ToArray());
}
