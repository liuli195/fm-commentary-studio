using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal readonly record struct MatchPlayer(int Id, string Side, string Name)
{
    internal bool Starter { get; init; } = false;
    internal bool Captain { get; init; } = false;
    internal bool KnownRealPlayer { get; init; } = false;
    internal string DisplayName { get; init; } = Name;
    internal string ShirtName { get; init; } = null;
    internal string NameSource => Name == null ? "无有效姓名" : ValidName(ShirtName) != null ? "球衣名" : "显示名";

    internal MatchPlayer(int id, string side, string displayName, string shirtName)
        : this(id, side, ReadSpokenName(displayName, shirtName))
    {
        DisplayName = displayName;
        ShirtName = shirtName;
    }

    internal static bool ConfirmedLineup(IReadOnlyList<MatchPlayer> players) =>
        players.Select(p => p.Id).Distinct().Count() == players.Count &&
        players.Count(p => p.Starter && p.Side == "Home") == 11 &&
        players.Count(p => p.Starter && p.Side == "Away") == 11;

    private static string ValidName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        foreach (var rune in value.EnumerateRunes())
            if (Rune.IsLetter(rune)) return value.Trim();
        return null;
    }

    internal static string ReadSpokenName(string displayName, string shirtName) =>
        ValidName(shirtName) ?? ValidName(displayName);

    internal static MatchPlayer? Resolve(string side, IEnumerable<int> eventPlayers, IReadOnlyList<MatchPlayer> roster,
        bool requireSingleParticipant = false)
    {
        if (side is not ("Home" or "Away"))
            return null;
        MatchPlayer? found = null;
        var participants = 0;
        foreach (var id in eventPlayers.Where(id => id > 0).Distinct())
        {
            if (requireSingleParticipant && ++participants > 1)
                return null;
            var matches = roster.Where(player => player.Id == id).ToArray();
            if (matches.Length != 1)
                return null;
            var player = matches[0];
            if (player.Side != side)
                continue;
            if (found.HasValue || string.IsNullOrWhiteSpace(player.Name))
                return null;
            found = player;
        }
        return found;
    }

    internal static MatchPlayer[] UpdateRoster(IEnumerable<MatchPlayer> current, IEnumerable<MatchPlayer> added) =>
        current.Concat(added).GroupBy(player => (player.Id, player.Side)).Select(group => group.Last()).ToArray();

    internal static MatchPlayer? ResolvePrimaryScorer(string side, IReadOnlyList<int> goalSlots, IReadOnlyList<MatchPlayer> roster)
    {
        if (goalSlots.Count == 0 || goalSlots[0] <= 0)
            return null;
        var player = Resolve(side, goalSlots, roster);
        return player?.Id == goalSlots[0] ? player : null;
    }

    internal static MatchPlayer? ConfirmScorer(string side, IReadOnlyList<int> goalPlayers, IReadOnlyList<MatchPlayer> roster,
        MatchPlayer? precedingShooter, long slicesSinceShot)
    {
        if (precedingShooter is not { } shooter || shooter.Side != side || slicesSinceShot is < 0 or > 8 ||
            goalPlayers.Count != 2 || goalPlayers[0] != shooter.Id || goalPlayers[1] == shooter.Id ||
            Resolve(side, new[] { goalPlayers[1] }, roster) == null)
            return null;
        return Resolve(side, new[] { goalPlayers[0] }, roster);
    }

    private string EventName => ValidName(DisplayName)?.Replace("\u200b", "");

    internal static MatchPlayer? ResolveSave(string team, IEnumerable<int> ids, IReadOnlyList<MatchPlayer> roster, string display)
    {
        var player = Resolve(team, ids, roster, requireSingleParticipant: true);
        var text = FixtureDisplayNames.ReadName(display)?.Replace("\u200b", "");
        if (player?.EventName is not { } name || text == null || !text.Contains(name, StringComparison.OrdinalIgnoreCase))
            return null;
        return roster.Any(other => other.Id != player.Value.Id && other.EventName is { } full && full.Length > name.Length &&
            full.Contains(name, StringComparison.OrdinalIgnoreCase) && text.Contains(full, StringComparison.OrdinalIgnoreCase))
            ? null : player;
    }

    internal static MatchPlayer? IncomingSubstitute(string team, IEnumerable<int> ids, IReadOnlyList<MatchPlayer> roster, string display)
    {
        var incoming = IncomingSubstitutes(team, ids, roster, display);
        return incoming.Length == 1 ? incoming[0] : null;
    }

    internal static MatchPlayer[] IncomingSubstitutes(string team, IEnumerable<int> ids, IReadOnlyList<MatchPlayer> roster, string display)
    {
        var text = FixtureDisplayNames.ReadName(display)?.Replace("\u200b", "");
        if (string.IsNullOrWhiteSpace(text) || ids == null || team is not ("Home" or "Away")) return Array.Empty<MatchPlayer>();
        var mentioned = roster.Where(p => !string.IsNullOrWhiteSpace(p.EventName) && text.Contains(p.EventName, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.EventName).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(name => name.Length).Select(Regex.Escape).ToArray();
        if (mentioned.Length == 0) return Array.Empty<MatchPlayer>();
        var name = "(?<incoming>" + string.Join("|", mentioned) + ")";
        var chineseList = name + @"(?:\s*(?:、|和|与|及)\s*" + name + ")*";
        var englishList = name + @"(?:(?:\s*,\s*(?:and\s+)?|\s+and\s+)" + name + ")*";
        // After 换下 the first names can be outgoing. Only attribute the name immediately before the next incoming verb.
        var chineseSubject = @"(?:(?<!换下[^，。！？；,!.;?]*)" + chineseList + "|" + name + ")";
        var pattern = @"(?:换上|派上)\s*" + chineseList + @"(?=[\s，。！；、,!.;]|$)|" +
            chineseSubject + @"\s*(?:替补登场|替补上场|上场换下)|(?<![\p{L}\p{N}])" + name + @"\s+(?:comes on for|replaces)\b|" +
            @"(?:^|[.;!])\s*(?:at half[- ]time,\s*|double substitution:\s*)?" + englishList + @"\s+(?:come on for|replace)\b";
        var incoming = Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .SelectMany(match => match.Groups["incoming"].Captures.Select(capture => capture.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var participants = roster.Where(p => p.Side == team && ids.Contains(p.Id)).ToArray();
        return participants.Where(p => incoming.Contains(p.EventName) && roster.Count(other => other.Id == p.Id) == 1 &&
            participants.Count(other => string.Equals(other.EventName, p.EventName, StringComparison.OrdinalIgnoreCase)) == 1).ToArray();
    }

    internal const string InterceptionEvent = "EventGoodIntercept";

    internal static PlayerNameUse? PlayerUseForEvent(string code, bool goal) => code switch
    {
        "EventDefaultShot" or "EventShotLowDrive" or "EventShotBanana" or "EventShotVolley" or "EventShotVolleyLeftFoot" or
            "EventShotVolleyRightFoot" or "EventShotHalfVolley" or "EventShotFromDistanceBanana" or
            "EventShotFromDistanceHope" => PlayerNameUse.Attack,
        "EventTakePenalty" => PlayerNameUse.Penalty,
        "EventRunPastOpponent" or "EventRunPastOpponentWithPace" or "EventCreateSpaceWithSkillMove" or
            "EventPlayBallAheadAndRunOntoWithSkillMoveBasic" or InterceptionEvent or "EventPerfectSlideTackle" => PlayerNameUse.Possession,
        _ when MatchSignal.IsLiveSave(code) => PlayerNameUse.Possession,
        _ when goal && !code.Contains("OwnGoal", StringComparison.Ordinal) => PlayerNameUse.Goal,
        _ => null,
    };

    internal static bool CanBreakScoringAttribution(string code) =>
        code.StartsWith("EventShot", StringComparison.Ordinal) ||
        code.StartsWith("EventHeaderDeflected", StringComparison.Ordinal) ||
        code.StartsWith("EventBlockShot", StringComparison.Ordinal) ||
        code == "EventKeeperDropsBallToPreventHandlingOutOfArea" || MatchSignal.NeedsSaveDescription(code);
}

internal enum PlayerNameUse { Possession, Attack, Goal, Penalty }

internal enum CalloutRole { Scorer, Shooter, Keeper, Defender, Attacker, PenaltyTaker, OwnGoal, SentOff }

internal static class CalloutScript
{
    internal const string Slot = "{球员}";

    private static readonly Regex ExtraSubject = new(
        @"[a-zA-Z·•]|^(?:他|她|这名|那名|这位|那位|球员|队员|门将|守门员|前锋|后卫|射手|主罚者|进攻球员|防守球员)|" +
        @"(?:^|[，。！？、；])\s*(?:又是|是|来自)(?!一|个|这|那|好球)[\u3400-\u9fff]{2,7}(?:[！。]|$)",
        RegexOptions.CultureInvariant);

    // A short subject before an action or an isolated shout can introduce a second player.
    // Distinguish shot types, movement and modifiers from subjects before rejecting a clause.
    private static readonly Regex PossibleSubject = new(
        @"(?:^|[，。！？、；,!;?])\s*(?<prefix>[\u3400-\u9fff]{2,7}?)(?=" +
        @"起脚|打门|射门|破门|进球了|进了|扑出|扑住|得分|主罚|带球|过人|铲断|拦截|完成|绝杀|打进|[！!]\s*(?:球|皮球|起脚|打门|射门|进了|破门|\w射))",
        RegexOptions.CultureInvariant);
    private static readonly Regex FootballExpression = new(
        @"^(?:[这那一球扑挡抱封救托进断抢铲跃冲绕过打没未被遭把将]|面对|皮球|化解|直接|果断|冷静|轻松|及时|迅速|迎球|转身|跟上|突然|起脚|头球|禁区|门前|凌空|精彩|漂亮|完成|稳稳|成功|门将|对方|" +
        @"[\u3400-\u9fff](?:射|脚|身|力|速|步|跃|压|球|门)|[\u3400-\u9fff]{2,4}地$)",
        RegexOptions.CultureInvariant);

    // A shot used as the object of a save may describe the ball or the opposing side, not a specific player.
    private static readonly Regex GenericShot = new(
        @"^(?:(?:对方|对手|进攻方|对面)(?:球员|前锋|队员)?的?)?(?:这|那)?(?:一)?(?:脚|次|记)?(?:来自)?(?:禁区外|禁区内|门前|近距离|远距离|正面|左侧|右侧)?" +
        @"(?:势大力沉|角度刁钻|极具威胁|有威胁|突然|危险|强劲|强有力|大力|低平|迎面而来|近在咫尺|头球|凌空|直接)?的?$",
        RegexOptions.CultureInvariant);

    // Match in reading order. A later save or rebound belongs to a different participant.
    private static readonly Regex FirstAction = new(
        @"(?:把|(?<!门)将|面对)(?<object>[^，。！？、；,.!?;]{0,24}?)(?:射门|攻门|远射|抽射|推射|补射|点球)|" +
        @"(?<attack>(?:被|遭)[^，。！？、；,.!?;]{0,10}?(?:扑|封堵|挡|抱住|拦截|铲断)|" +
        @"起脚|打门|射门|攻门|[推抽低劲远补扫挑搓垫弹怒爆]射|破门|打进|主罚|带球|过人)|" +
        @"(?<keeper>扑出|扑住|扑到|扑救|扑下|扑开|扑走|抱住|托出|托开|没抱稳|脱手)|" +
        @"(?<defence>封堵|铲断|拦截|解围|断下)|(?<block>挡出|挡住)",
        RegexOptions.CultureInvariant);

    internal static bool ValidBody(string text, CalloutRole role)
    {
        if (string.IsNullOrEmpty(text) || !char.IsLetter(text, 0) || ExtraSubject.IsMatch(text)) return false;
        foreach (Match match in PossibleSubject.Matches(text))
            if (!FootballExpression.IsMatch(match.Groups["prefix"].Value)) return false;
        Match action = null;
        foreach (Match match in FirstAction.Matches(text))
        {
            var obj = match.Groups["object"];
            if (!obj.Success) action ??= match;
            else if (!GenericShot.IsMatch(obj.Value)) return false;
        }
        var firstClause = Regex.Match(text, "^[^，。！？、；,.!?;]*?(?=[，。！？、；,.!?;]|对方|对手|$)").Value;
        var ownGoal = Regex.Match(firstClause, "自摆乌龙|(?:[打踢][进入]|送上|送出|酿成)了?(?:一[粒个记])?乌龙|(?:[打踢挡送顶]?[进入]|攻破)了?(?:自家|自己|本方)的?球门");
        if (ownGoal.Success)
            return role == CalloutRole.OwnGoal &&
                !Regex.IsMatch(firstClause[..ownGoal.Index], "(?:没[有能]?|未能?|避免了?|险些|差点儿?|几乎|疑似|可能)$");
        // An uncertain own goal must not fall through to a normal goal or clearance.
        if (role == CalloutRole.OwnGoal || firstClause.Contains("乌龙") &&
            !Regex.IsMatch(firstClause, "(?<!没|没有|未|未能)避免了?(?:一[粒个记])?乌龙")) return false;
        var sentOff = Regex.IsMatch(firstClause, "^红牌|被(?:直接)?(?:红牌)?罚下|(?:吃到|领到|拿到)了?(?:一张)?红牌|染红|两黄变一红");
        if (role == CalloutRole.SentOff || sentOff) return role == CalloutRole.SentOff && sentOff;
        if (action == null) return true;
        if (action.Groups["keeper"].Success) return role == CalloutRole.Keeper;
        if (action.Groups["defence"].Success) return role == CalloutRole.Defender;
        if (action.Groups["block"].Success) return role is CalloutRole.Keeper or CalloutRole.Defender;
        return role is CalloutRole.Shooter or CalloutRole.Scorer or CalloutRole.Attacker or CalloutRole.PenaltyTaker;
    }

    // This is the subject of the recording. Shared pools still need an eligible event and a verified player.
    internal static CalloutRole? Role(CommentaryScene scene, string position) =>
        SubjectFor(AdaptiveSceneDescription.PoolScene(scene, position));

    private static CalloutRole? SubjectFor(CommentaryScene scene) => scene switch
    {
        CommentaryScene.OwnGoal => CalloutRole.OwnGoal,
        _ when MatchCommentary.IsScoredGoal(scene) => CalloutRole.Scorer,
        _ when MatchCommentary.IsShotAction(scene) => CalloutRole.Shooter,
        CommentaryScene.ShotMissSequence or CommentaryScene.ShotJustWide or CommentaryScene.ShotJustOver or
            CommentaryScene.WaywardShot or CommentaryScene.SideNetting or CommentaryScene.Woodwork or
            CommentaryScene.DeflectedShot or CommentaryScene.ShotBlockedSequence or CommentaryScene.MissedChance or
            CommentaryScene.BigMiss or CommentaryScene.LateBigMiss => CalloutRole.Shooter,
        CommentaryScene.HeldSave or CommentaryScene.TippedSave or CommentaryScene.ParriedSave or CommentaryScene.GreatSave or
            CommentaryScene.DifficultSave or CommentaryScene.ShotSaved or CommentaryScene.ShotSaveSequence or
            CommentaryScene.KeeperSpill or CommentaryScene.GoalkeeperError or CommentaryScene.PenaltySave => CalloutRole.Keeper,
        CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.Tackle or
            CommentaryScene.RunStopped or CommentaryScene.GoalLineClearance or CommentaryScene.BlockedShot => CalloutRole.Defender,
        CommentaryScene.Run or CommentaryScene.Dribble or CommentaryScene.RunAtPace or CommentaryScene.RoundsKeeper or
            CommentaryScene.OneOnOneChance => CalloutRole.Attacker,
        _ when MatchCommentary.IsPenaltySetup(scene) => CalloutRole.PenaltyTaker,
        CommentaryScene.PenaltyMissWoodwork or CommentaryScene.ShootoutFirstKick or CommentaryScene.ShootoutKick or
            CommentaryScene.ShootoutMustScoreKick or CommentaryScene.ShootoutDecidingKick or CommentaryScene.ShootoutMatchPoint or
            CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed or CommentaryScene.ShootoutFirstMiss => CalloutRole.PenaltyTaker,
        CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning => CalloutRole.SentOff,
        _ => null,
    };

    internal static string Subject(CalloutRole role) => role switch
    {
        CalloutRole.Scorer => "进球者",
        CalloutRole.Shooter => "射门者",
        CalloutRole.Keeper => "门将",
        CalloutRole.Defender => "完成防守动作的球员",
        CalloutRole.Attacker => "持球进攻者",
        CalloutRole.PenaltyTaker => "点球主罚者",
        CalloutRole.OwnGoal => "打进乌龙球的球员",
        CalloutRole.SentOff => "被罚下的球员",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}

internal readonly record struct FixtureDisplayNames(string Home, string Away, string Competition)
{
    private static readonly Regex RichText = new(@"</?(?:link|style|color|b|i|size)(?:=[^<>]*)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string ReadName(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return null;
        var name = RichText.Replace(label, "").Trim();
        return name.Length == 0 ? null : name;
    }

    internal static FixtureDisplayNames? ReadHeader(Func<string, string> read)
    {
        return ReadPair("HomeTeamName", "AwayTeamName") ??
            ReadPair("ClubHomeTeamText", "ClubAwayTeamText") ??
            ReadPair("NationHomeTeamText", "NationAwayTeamText");

        FixtureDisplayNames? ReadPair(string homeKey, string awayKey)
        {
            if (read(homeKey) is not { } home || read(awayKey) is not { } away || home == away) return null;
            return new(home, away, read("CompetitionName"));
        }
    }

    internal static bool TryMerge(ref FixtureDisplayNames? current, FixtureDisplayNames next)
    {
        if (current is { } previous)
        {
            if (previous.Home != next.Home || previous.Away != next.Away ||
                previous.Competition != null && next.Competition != null && previous.Competition != next.Competition)
                return false;
            next = next with { Competition = next.Competition ?? previous.Competition };
        }
        current = next;
        return true;
    }
}

internal static class CommentaryNumbers
{
    private const string Digits = "零一二三四五六七八九";

    internal static int ReadChinese(string text)
    {
        static int Digit(string value) => value.Length != 1 ? -1 : value[0] switch
        {
            '两' => 2,
            '〇' => 0,
            _ => Digits.IndexOf(value[0]),
        };

        var digits = text.Split('十');
        if (digits.Length == 1)
            return Digit(text);
        if (digits.Length != 2)
            return -1;
        var tens = digits[0].Length == 0 ? 1 : Digit(digits[0]);
        var ones = digits[1].Length == 0 ? 0 : Digit(digits[1]);
        return tens >= 1 && ones >= 0 ? tens * 10 + ones : -1;
    }

}
