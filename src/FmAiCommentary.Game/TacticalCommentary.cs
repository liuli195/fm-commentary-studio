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

internal sealed partial class TacticalCommentary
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
                if (signal.Index >= 0 && !observations.ContainsKey(key))
                {
                    foreach (var stale in observations.Keys.Where(k => k.Index == signal.Index &&
                        (IsRuling(k.Code) || IsRuling(signal.Code))).ToArray())
                    {
                        observations.Remove(stale);
                        if (shotBoundaries.Remove(stale)) shotBoundaries.Add(key);
                    }
                }
                if (observations.TryAdd(key, signal))
                {
                    // 重新读到回退前的记录时保留原分界，等真正的新动作再断开。
                    if (rewoundSignals.Remove(key)) continue;
                    if (awaitingCut) shotBoundaries.Add(key);
                    awaitingCut = false;
                    continue;
                }
                var old = observations[key];
                if (IsRuling(signal.Code) ||
                    old.Team == signal.Team && (old.IncomingPlayers.Length == 0 && old.PlayerId <= 0 && signal.PlayerId > 0 ||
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

    private readonly record struct Fact(string Source, string Role, string Action, string Result, bool OmitPlayer, bool Ruling);
    private static readonly Dictionary<string, Fact> Rules = LoadRules();

    private static Dictionary<string, Fact> LoadRules()
    {
        using var reader = new StreamReader(typeof(TacticalCommentary).Assembly.GetManifestResourceStream("FmAiCommentary.EventFacts"));
        reader.ReadLine();
        var rules = new Dictionary<string, Fact>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split('\t');
            if (row.Length != 9 || row[1] is not ("当前" or "判给" or "未知" or "犯规" or "纪律" or "回判" or "判点" or "罚球"))
                throw new InvalidDataException($"比赛事实定义无效 {row[0]}");
            rules.Add(row[0], new(row[1], NullIfEmpty(row[2]), NullIfEmpty(row[4]), NullIfEmpty(row[5]), row[3] == "无", row[8] != "常规"));
        }
        return rules;
        static string NullIfEmpty(string value) => value.Length == 0 ? null : value;
    }

    private static bool IsRuling(string code) => Rules.TryGetValue(code, out var rule) && rule.Ruling;

    internal static bool NeedsRulingPlayers(string code) =>
        Rules.TryGetValue(code, out var rule) && rule.Source is "犯规" or "回判" or "罚球" or "判点";

    private static Fact EventFacts(MatchSignal signal)
    {
        var code = signal.Code;
        if (string.IsNullOrEmpty(code)) return default;
        if (Rules.TryGetValue(code, out var rule))
        {
            if (signal.NativeSendingOff && rule.Ruling && !code.StartsWith("EventSecondYellowCard", StringComparison.Ordinal))
                return Rules["@Red"];
            return rule;
        }
        if (MatchSignal.IsSave(code))
        {
            if (MatchSignal.IsUnheldSave(code))
                return Rules["@Save"] with { Result = "未抱住" };
            var save = SaveResult(signal);
            if (save == CommentaryScene.TippedSave && code.EndsWith("TippedOver", StringComparison.Ordinal))
                return Rules["@TippedOver"];
            if (save == CommentaryScene.TippedSave && code.EndsWith("TippedWide", StringComparison.Ordinal))
                return Rules["@TippedWide"];
            return Rules.GetValueOrDefault("@" + save, Rules["@Save"]);
        }
        if (MatchCommentary.DirectScoringScene(code, signal.NativeAnyGoal) is { } goal)
            return Rules[goal == CommentaryScene.OwnGoal ? "@Own" : "@Goal"];
        if (MatchSignal.IsPenaltyMiss(code)) return Rules["@Penalty"];
        if (ShotResult(code) is { } outcome)
            return Rules[code.StartsWith("EventHeader", StringComparison.Ordinal) ? "@Header" : "@Shot"] with { Result = outcome };
        if (code.StartsWith("EventShot", StringComparison.Ordinal) && code.Contains("Header", StringComparison.Ordinal))
            return Rules["@Header"];
        if (code.StartsWith("EventShotFromDistance", StringComparison.Ordinal) || code.StartsWith("EventShotDistance", StringComparison.Ordinal))
            return Rules["@Distance"];
        if (code.StartsWith("EventShotFromAngle", StringComparison.Ordinal)) return Rules["@Angle"];
        if (MatchCommentary.ShotSequence.IsAttempt(code)) return Rules["@Shot"];
        if (code.StartsWith("EventSecondYellowCard", StringComparison.Ordinal)) return Rules["@SecondYellow"];
        if (signal.NativeSendingOff || code.StartsWith("EventSentOff", StringComparison.Ordinal)) return Rules["@Red"];
        if (code.Contains("Booked", StringComparison.Ordinal) || code.Contains("Booking", StringComparison.Ordinal)) return Rules["@Yellow"];
        if (code.StartsWith("EventFoul", StringComparison.Ordinal)) return Rules["@Foul"];
        if (signal.NativeCornerTaken) return Rules["@Corner"];
        if (signal.NativeFreeKickTaken) return Rules["@Free"];
        if (MatchSignal.IsKickoff(code)) return Rules["@Kick"];
        if (MatchSignal.IsConfirmedSubstitution(code)) return Rules["@Sub"];
        if (MatchSignal.IsGoalVerdictOrReview(code)) return Rules["@Review"];
        if (code.StartsWith("EventPassShort", StringComparison.Ordinal)) return Rules["@Short"];
        if (code.StartsWith("EventPassMedium", StringComparison.Ordinal)) return Rules["@Medium"];
        if (code.StartsWith("EventPassLong", StringComparison.Ordinal)) return Rules["@Long"];
        if (MatchCommentary.IsCrossEvent(code))
            return Rules.GetValueOrDefault("@" + MatchCommentary.CrossScene(code), Rules["@Cross"]);
        return MatchSignal.IsPass(code) ? Rules["@Pass"] : default;
    }

    // Work on the visible prefix only. Never cache a later verdict on the original signal.
    internal MatchSignal[] ResolveRulings(IEnumerable<MatchSignal> signals, IReadOnlyList<MatchPlayer> players)
    {
        var visible = signals.OrderBy(s => s.Clock).ThenBy(s => s.Index).ToArray();
        for (int i = 0; i < visible.Length; i++)
        {
            var item = visible[i];
            var rule = EventFacts(item);
            if (rule.Source == null) continue;
            var anonymous = item with { PlayerId = 0, PlayerText = null };
            var ids = item.RulingPlayers;
            visible[i] = rule.Source switch
            {
                "未知" => anonymous with { Team = null },
                "判给" => anonymous,
                "判点" => anonymous with { Team = AwardedTeam(visible, i, players) },
                "回判" when ids is { Length: >= 2 } && ids[1] > 0 &&
                    MatchPlayer.Resolve("Home", new[] { ids[1] }, players) is { } home =>
                    anonymous with { Team = home.Side, PlayerId = home.Id },
                "回判" when ids is { Length: >= 2 } && ids[1] > 0 &&
                    MatchPlayer.Resolve("Away", new[] { ids[1] }, players) is { } away =>
                    anonymous with { Team = away.Side, PlayerId = away.Id },
                "回判" => anonymous with { Team = null },
                "犯规" or "罚球" when ids != null => anonymous with { PlayerId = ids.FirstOrDefault() },
                _ when rule.OmitPlayer => anonymous,
                _ => item,
            };
        }
        return visible;
    }

    private string AwardedTeam(MatchSignal[] visible, int start, IReadOnlyList<MatchPlayer> players)
    {
        var decision = visible[start];
        if (decision.Index < 0) return null;
        string awarded = null;
        for (int i = start + 1; i < visible.Length; i++)
        {
            var item = visible[i];
            if (item.Index != visible[i - 1].Index + 1 || shotBoundaries.Contains((item.Index, item.Clock, item.Code)) ||
                EventFacts(item) is not { Source: not null } rule) break;
            if (rule.Source == "纪律") continue;
            if (rule.Source == "犯规" && awarded == null && item.Team is "Home" or "Away" &&
                item.RulingPlayers is { Length: >= 2 } ids && ids[0] > 0 && ids[1] > 0 && ids[0] != ids[1])
            {
                var target = decision.RulingPlayers?.FirstOrDefault() ?? decision.PlayerId;
                if (target > 0 && target != ids[0] && target != ids[1]) break;
                var opposite = item.Team == "Home" ? "Away" : "Home";
                if (MatchPlayer.Resolve(item.Team, new[] { ids[0] }, players) == null ||
                    MatchPlayer.Resolve(opposite, new[] { ids[1] }, players) == null) break;
                awarded = opposite;
                continue;
            }
            if (rule.Source == "罚球" && item.Team == awarded && awarded != null &&
                MatchPlayer.Resolve(awarded, new[] { item.RulingPlayers?.FirstOrDefault() ?? item.PlayerId }, players) != null)
                return awarded;
            break;
        }
        return null;
    }

    private IEnumerable<(MatchSignal Signal, string ShotSide)> InMatchOrder(IEnumerable<MatchSignal> signals, IReadOnlyList<MatchPlayer> players)
    {
        var shots = new MatchCommentary.ShotSequence();
        foreach (var signal in ResolveRulings(signals, players))
        {
            if (shotBoundaries.Contains((signal.Index, signal.Clock, signal.Code))) shots.Reset();
            var shot = shots.Observe(signal).Attempt;
            var role = EventFacts(signal).Role;
            var defendingShot = role == "扑救方" || signal.Code is "EventBlockShot" or "EventBlockShotHeader" or
                "EventClearedOffLine" or "EventBlockedOnLine";
            var defending = defendingShot || MatchSignal.IsPenaltySave(signal.Code) || signal.Code is
                "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or
                "EventKeeperDropsBallToPreventHandlingOutOfArea" or "EventGoalkeeperGivesBallAway" or "EventKeyClearance";
            var conflict = shot is { } attempt && (defending ? signal.Team == attempt.Team :
                role == "射门方" && MatchCommentary.ShotSequence.Conflicts(
                    attempt.PlayerId, attempt.Team, signal.PlayerId, signal.Team));
            var side = conflict || signal.Team is not ("Home" or "Away") ? null :
                role == "射门方" ? signal.Team : defendingShot ? Opponent(signal.Team) : null;
            yield return (conflict ? signal with { PlayerId = 0, PlayerText = null } : signal, side);
        }
    }

    private static string Opponent(string side) => side switch { "Home" => "Away", "Away" => "Home", _ => null };

    private static object DescribeObservation(MatchSignal signal, string shotSide, string home, string away, IReadOnlyList<MatchPlayer> players)
    {
        var (_, role, action, result, _, _) = EventFacts(signal);
        if (signal.Team is not ("Home" or "Away")) role = null;
        var knownName = !string.IsNullOrWhiteSpace(signal.PlayerText);
        return new
        {
            时间刻 = signal.Clock, 比赛时间 = MatchTime(signal.Clock), 事件编号 = signal.Index >= 0 ? signal.Index : (int?)null,
            事件 = signal.Code, 球队 = EventTeam(signal.Team, home, away), 球队角色 = role,
            球员 = role == null && !knownName ? null : signal.PlayerId <= 0 && knownName && signal.IncomingPlayers.Length == 0
                ? signal.PlayerText : EventPlayer(signal, players)?.Name,
            动作 = action, 结果 = result,
            射门方 = EventTeam(shotSide, home, away), 防守方 = EventTeam(Opponent(shotSide), home, away),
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
        var observed = InMatchOrder(recent, players).Select(item => item.Signal).Where(s => frame.Clock - s.Clock <= 250).LastOrDefault(s => s.NativeAnyGoal ||
            EventFacts(s).Role is "换人方" or "主罚方" or "射门方" or "防守方" or "扑救方" or "门将方" or "游戏报告的进球队");
        return background.ForWriting(scope, EventPlayer(observed, players)?.Id ?? 0);
    }

    private static MatchPlayer? EventPlayer(MatchSignal signal, IReadOnlyList<MatchPlayer> players)
    {
        if (signal.IncomingPlayers is { Length: > 1 }) return null;
        var id = signal.IncomingPlayers is { Length: 1 } incoming ? incoming[0].Id : signal.PlayerId;
        return id > 0 ? MatchPlayer.Resolve(signal.Team, new[] { id }, players) : null;
    }

    private MatchSignal? HighlightRuling(CommentaryCue cue, MatchSnapshot frame, IReadOnlyList<MatchPlayer> players)
    {
        if (cue.Source == null || !IsRuling(cue.Source)) return null;
        var key = (cue.SignalIndex, cue.Clock, cue.Source);
        var recent = observations.Values.Concat(frame.Signals.Where(s => !observations.ContainsKey((s.Index, s.Clock, s.Code))));
        foreach (var item in ResolveRulings(recent.Where(s => s.Clock <= frame.Clock), players))
            if ((item.Index, item.Clock, item.Code) == key) return item;
        return Rules[cue.Source].Source == "当前" && !Rules[cue.Source].OmitPlayer
            ? null : new MatchSignal(cue.SignalIndex, cue.Clock, cue.Source, team: null);
    }

    private MatchPlayer? HighlightPlayer(CommentaryCue cue, MatchSnapshot frame, IReadOnlyList<MatchPlayer> players)
    {
        if (cue.ConflictingShooter) return null;
        if (HighlightRuling(cue, frame, players) is { } ruling) return EventPlayer(ruling, players);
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
        var ruling = highlight is { } h ? HighlightRuling(h.Cue, frame, players) : null;
        var evidence = JsonSerializer.Serialize(new
        {
            现场来源 = "当前比赛画面与已播记录", 比赛日期 = matchDate,
            场次编号 = frame.Identity?.Match, 赛季 = frame.Identity?.Season > 0 ? frame.Identity?.Season : null,
            赛事编号 = frame.Identity?.Competition > 0 ? frame.Identity?.Competition : null,
            比赛阶段 = phase,
            当前时间刻 = frame.Clock, 当前比赛时间 = MatchTime(frame.Clock),
            本次确认镜头 = highlight is { } item ? new
            {
                时间刻 = item.Cue.Clock, 事件编号 = item.Cue.SignalIndex >= 0 ? item.Cue.SignalIndex : (int?)null, 事件 = item.Cue.Source, 球队 = ruling.HasValue ? ruling.Value.Team : item.Cue.Team,
                球员 = ruling.HasValue ? EventPlayer(ruling.Value, players)?.Name : HighlightPlayer(item.Cue, frame, players)?.Name ?? (item.Cue.ConflictingShooter || item.Cue.Actor?.Id > 0 ? null : item.Cue.Player), 原播报 = item.OriginalText,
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
            精彩画面观察 = InMatchOrder(observations.Values.Where(signal => signal.Clock <= frame.Clock), players)
                .Select(item => DescribeObservation(item.Signal, item.ShotSide, fixture?.Home, fixture?.Away, players)),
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
        var requestEvidence = JsonNode.Parse(evidence).AsObject();
        // 诊断保留原始事件名，普通和分段请求共用同一份中文资料。
        playerRows = playerRows.Select(p => p with { 球队 = EventTeam(p.球队, null, null) }).ToArray();
        WritingFacts.Prepare(requestEvidence, playerRows, highlight?.Cue, fixture?.Home, fixture?.Away);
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
        var prompt = FormatWritingPrompt(style, cacheable ? null : requestEvidence.ToJsonString(readably),
            background, characterLimit, highlight.HasValue, settings);
        if (cacheable && playerRows.Length > 0) promptRoster ??= playerRows;
        var promptParts = cacheable ? CacheablePrompt(prompt, requestEvidence, background,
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

    private static IReadOnlyList<string> CacheablePrompt(string prompt, JsonObject current, string background,
        PlayerIdentity[] initialRoster, PlayerIdentity[] currentRoster, string task)
    {
        var fixedFacts = new JsonObject();
        foreach (var name in new[] { "现场来源", "比赛日期", "场次编号", "赛季", "赛事编号", "主队", "客队", "赛事" })
            if (current.Remove(name, out var value)) fixedFacts[name] = value;
        current.Remove("球员");

        var observationColumns = new[] { "时间刻", "比赛时间", "事件编号", "事件", "球队", "球队角色", "球员", "动作", "结果", "上场球员", "射门方", "防守方" };
        var statisticsColumns = new[] { "采样时间刻", "主队进球", "客队进球", "主队", "客队", "本场球员评分", "采样比赛时间" };
        var highlightColumns = new[] { "时间刻", "事件", "球队", "球员", "事件编号", "比赛时间", "球队角色", "动作", "结果", "射门方", "防守方" };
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
        foreach (var name in new[] { "当前比赛分钟", "本阶段补时已过", "资料说明" })
            if (current.Remove(name, out var value)) current[name] = value;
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
            "【固定球员资料】\n" + JsonSerializer.Serialize(initialRoster.OrderBy(player => player.球队 == "主队" ? 0 : 1)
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
