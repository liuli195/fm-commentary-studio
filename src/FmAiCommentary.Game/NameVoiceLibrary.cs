using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal readonly record struct MatchPlayer(int Id, string Side, string Name)
{
    internal static string ReadSpokenName(string displayName, string shirtName)
    {
        var display = displayName?.Trim();
        var shirt = shirtName?.Trim();
        if (string.IsNullOrEmpty(display))
            return shirt;
        var latin = false;
        foreach (var rune in display.EnumerateRunes())
        {
            var character = rune.Value;
            if (character is >= 0x3400 and <= 0x9fff or >= 0x20000 and <= 0x323af)
                return display;
            if (Rune.IsLetter(rune) &&
                character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0x00c0 and <= 0x024f or >= 0x1e00 and <= 0x1eff)
                latin = true;
        }
        return latin ? shirt : display;
    }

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
}

internal enum PlayerNameUse { Possession, Attack, Goal, Penalty }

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
    private const string NumberPrefix = "named-fragments/number/";
    internal static readonly BaseVoiceLine[] Fragments = Enumerable.Range(0, 11)
        .Select(number => Line(number == 10 ? "十" : Digits[number].ToString(), Number(number)))
        .Concat(new[]
        {
            Line("至少补时", "named-fragments/added-time"), Line("分钟", "named-fragments/minutes"),
            Line("以", "named-fragments/score-lead-prefix"), Line("比", "named-fragments/score-connector"),
            Line("领先", "named-fragments/score-lead-end"), Line("把比分扳成", "named-fragments/score-level"),
        }).ToArray();

    internal static string[] Minutes(int count) => new[] { "named-fragments/added-time" }.Concat(Parts(count))
        .Append("named-fragments/minutes").ToArray();

    internal static string[] Score(string team, int goals, int opponent)
    {
        if (goals is < 0 or > 99 || opponent is < 0 or > 99)
            return null;
        var level = goals == opponent;
        var parts = new[] { team, level ? "named-fragments/score-level" : "named-fragments/score-lead-prefix" }
            .Concat(Parts(goals)).Append("named-fragments/score-connector").Concat(Parts(opponent));
        return (level ? parts : parts.Append("named-fragments/score-lead-end")).ToArray();
    }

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

    private static IEnumerable<string> Parts(int number)
    {
        if (number < 10)
        {
            yield return Number(number);
            yield break;
        }
        if (number >= 20)
            yield return Number(number / 10);
        yield return Number(10);
        if (number % 10 != 0)
            yield return Number(number % 10);
    }

    private static string Number(int number) => NumberPrefix + number.ToString(CultureInfo.InvariantCulture);

    private static BaseVoiceLine Line(string text, string position) => new(CommentaryScene.AddedTimeLevel, text, position,
        "清楚自然地播报比赛数字片段，收尾便于衔接后面的片段。");
}

internal sealed class NameVoiceLibrary
{
    internal static readonly VoiceDelivery PlayerDelivery = new(Speed: 1.10);
    private const string PlayerActionPrefix = "named-fragments/player-";
    internal const string InterceptionEvent = "EventGoodIntercept";
    internal BaseVoiceCache Cache { get; }

    internal NameVoiceLibrary(string root)
    {
        Cache = new BaseVoiceCache(Path.Combine(root, "shared-names"), boundedNames: true);
    }

    internal static PlayerNameUse? PlayerUseForEvent(string code, bool goal) => code switch
    {
        "EventDefaultShot" or "EventShotLowDrive" or "EventShotBanana" or "EventShotVolley" or "EventShotVolleyLeftFoot" or
            "EventShotVolleyRightFoot" or "EventShotHalfVolley" or "EventShotFromDistanceBanana" or
            "EventShotFromDistanceHope" => PlayerNameUse.Attack,
        "EventTakePenalty" => PlayerNameUse.Penalty,
        "EventRunPastOpponent" or "EventRunPastOpponentWithPace" or "EventCreateSpaceWithSkillMove" or
            "EventPlayBallAheadAndRunOntoWithSkillMoveBasic" or InterceptionEvent => PlayerNameUse.Possession,
        _ when goal && !code.Contains("OwnGoal", StringComparison.Ordinal) => PlayerNameUse.Goal,
        _ => null,
    };

    internal static bool CanBreakScoringAttribution(string code) =>
        code.StartsWith("EventShot", StringComparison.Ordinal) ||
        code.StartsWith("EventHeaderDeflected", StringComparison.Ordinal) ||
        code.StartsWith("EventBlockShot", StringComparison.Ordinal) ||
        code == "EventKeeperDropsBallToPreventHandlingOutOfArea" || MatchSignal.NeedsSaveDescription(code);

    internal BaseVoiceLine Player(MatchPlayer player, PlayerNameUse use)
    {
        var (scene, direction) = use switch
        {
            PlayerNameUse.Possession or PlayerNameUse.Penalty => (CommentaryScene.ShortPass, "像场上动作突然变精彩时叫出球员姓名，起音提亮、重读清楚，语速轻快，像一句还在往下说的现场解说。"),
            PlayerNameUse.Attack => (CommentaryScene.Shot, "像看到球员要起脚时立刻叫出姓名，声音提起来，跟上进攻速度，名字一口说完，后面紧接动作。"),
            PlayerNameUse.Goal => (CommentaryScene.Goal, "像亲眼看见球进后兴奋地叫出进球球员的姓名。名字是最响亮、最亮的地方，语速紧凑，像后面马上还要接着报进球。"),
            _ => throw new ArgumentOutOfRangeException(nameof(use)),
        };
        var voiceUse = use == PlayerNameUse.Penalty ? PlayerNameUse.Possession : use;
        return new BaseVoiceLine(scene, player.Name, $"names/player/{voiceUse}/{Hash(player.Name)}", direction, PlayerDelivery);
    }

    internal BaseVoiceLine[] PrepareRoster(IEnumerable<MatchPlayer> players) => players
        .SelectMany(player => new[]
        {
            Player(player, PlayerNameUse.Possession),
            Player(player, PlayerNameUse.Attack),
            Player(player, PlayerNameUse.Goal),
        })
        .Append(PenaltyFragment).Distinct().ToArray();

    internal BaseVoiceLine Team(string name) => new(CommentaryScene.NamedFixtureIntroduction, name,
        $"names/team/{Hash(name)}", "清楚报出球队名，留出与下一个片段衔接的空间。");

    internal BaseVoiceLine Competition(string name) => new(CommentaryScene.NamedFixtureIntroduction, name,
        $"names/competition/{Hash(name)}", "自然报出赛事名，像赛前介绍一样清楚。");

    internal BaseVoiceCache CacheFor(BaseVoiceLine line, BaseVoiceCache shared) =>
        line.Position?.StartsWith("names/", StringComparison.Ordinal) == true ? Cache : shared;

    internal (BaseVoiceCache Cache, BaseVoiceLine[] Lines) TakePreparationBatch(
        List<BaseVoiceLine> pending, BaseVoiceCache shared)
    {
        var first = pending.MinBy(PreparationPriority);
        var priority = PreparationPriority(first);
        var cache = CacheFor(first, shared);
        bool InBatch(BaseVoiceLine line) => PreparationPriority(line) == priority &&
            ReferenceEquals(CacheFor(line, shared), cache);
        var lines = pending.Where(InBatch).ToArray();
        pending.RemoveAll(InBatch);
        return (cache, lines);
    }

    private static int PreparationPriority(BaseVoiceLine line) => line.Scene == CommentaryScene.NamedFixtureIntroduction
        ? 0 : line.Position.StartsWith("names/player/", StringComparison.Ordinal) ? 1 : 2;

    internal static readonly BaseVoiceLine[] FixtureFragments =
    {
        new(CommentaryScene.NamedFixtureIntroduction, "欢迎收看", "named-fragments/intro-welcome", "像赛前介绍一样自然起句。"),
        new(CommentaryScene.NamedFixtureIntroduction, "本场由", "named-fragments/intro-fixture", "简短承接赛事介绍，紧接主队名称。"),
        new(CommentaryScene.NamedFixtureIntroduction, "对阵", "named-fragments/versus", "自然连接两队队名。"),
    };

    internal static readonly BaseVoiceLine PenaltyFragment = new(CommentaryScene.PenaltyTaken, "来主罚这个点球。",
        PlayerActionPrefix + "penalty", "紧接前面的球员名起句，别停顿，按场上动作自然说完。");

    internal static bool IsPlayerPhrase(IReadOnlyList<string> parts) =>
        parts?.Any(part => part?.StartsWith(PlayerActionPrefix, StringComparison.Ordinal) == true) == true;

    internal static string[] BindPenalty(string namePosition) =>
        CommentaryTemplate.Bind("{球员}" + PenaltyFragment.Text,
            part => part == "{球员}" ? namePosition : part == PenaltyFragment.Text ? PenaltyFragment.Position : null);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
