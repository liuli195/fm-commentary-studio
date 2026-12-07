using System;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal static class MatchLogClaims
{
    internal sealed record Result(bool Conflict, string Reason);
    private const string ScoreNumber = "[0-9零〇一二两三四五六七八九十]+";
    private static readonly Regex Score = new($@"(?:^|[，。！；])\s*(?:现在|目前|场上|最终)?(?:的)?比分\s*(?:是|为|来到|变成|定格在|[：:])\s*(?<home>{ScoreNumber})\s*[比:：]\s*(?<away>{ScoreNumber})(?![0-9零〇一二两三四五六七八九十])",
        RegexOptions.CultureInvariant);
    private static readonly Regex ContextDependent = new(@"(?:如果|假如|要是|以为|差点|险些|刚才|此前|一度|上次|回想|上一场|曾经|还以为|有望|可能|似乎|慢镜头[^。！？]*(?:实际|原来)|(?:实际|原来)[^。！？]*(?:没进|边网|偏出)|但[^。！？]*(?:无效|取消|不算|吹掉))",
        RegexOptions.CultureInvariant);
    private static readonly Regex Level = new(@"^(?:比分扳平了|比分被扳平了|扳平了比分|他们扳平了|扳平了)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);
    private static readonly Regex Scored = new(@"^(?:这球进了|球进了|球确实进了|破门了)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);
    private static readonly Regex NoGoal = new(@"^(?:球没进|这球没进)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);
    private static readonly Regex Allowed = new(@"^(?:裁判确认进球有效|进球有效)(?:[，。！!]|$)", RegexOptions.CultureInvariant);
    private static readonly Regex Disallowed = new(@"(?:^|[，。！；!]|不过|认定)(?:进球无效|进球被取消)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);
    private static readonly Regex Wide = new(@"^(?:(?:这一脚|这脚|这球)?(?:打偏了|射偏了|射门偏出了|射门打偏了))(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);
    private static readonly Regex Save = new(@"^(?:守门员|门将)(?:把球扑出去了|完成扑救|扑救成功)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);

    private static readonly Regex Held = new(@"^(?:守门员|门将)(?:稳稳)?(?:把球抱住了|抱住了球|抱住皮球)(?:[，。！!]|$)",
        RegexOptions.CultureInvariant);

    internal static Result Check(string text, MatchReplaySignal signal, (int Home, int Away)? scoreline)
    {
        var score = Score.Match(text.Trim());
        var level = Level.IsMatch(text);
        var confirms = Outcome(signal?.Code);
        var revoked = Disallowed.IsMatch(text);
        var allowed = Allowed.IsMatch(text);
        if (allowed && revoked)
            return Pending("同一句先后给出不同判罚，需要核对完整语境。");
        var says = allowed ? "进球有效" : revoked ? "进球无效" : Scored.IsMatch(text) ? "进球" :
            NoGoal.IsMatch(text) ? "没进" : Wide.IsMatch(text) ? "射偏" : Held.IsMatch(text) ? "门将抱住球" :
            Save.IsMatch(text) ? "扑救" : null;
        if (!score.Success && !level && says == null)
            return null;
        if (ContextDependent.IsMatch(text))
            return Pending("这句话涉及假设或之前的比赛情况，需要核对所指的镜头。");
        if (says != null && confirms != null && Contradicts(says, confirms))
            return new Result(true, $"台词称「{says}」，对应事件记录为「{confirms}」。");
        if (score.Success && !AggregateOrShootout(text, signal?.Code) && scoreline is { } actual)
        {
            var home = ReadNumber(score.Groups["home"].Value);
            var away = ReadNumber(score.Groups["away"].Value);
            if (!home.HasValue || !away.HasValue)
                return Pending("未能完整识别台词中的比分。");
            if (home != actual.Home || away != actual.Away)
                return new Result(true, $"台词说比分是 {home} 比 {away}，开口时画面的比分是 {actual.Home} 比 {actual.Away}。");
        }
        if (level && confirms == "进球" && scoreline is { } result && result.Home != result.Away)
            return new Result(true, $"台词称比分扳平，开口时画面的比分是 {result.Home} 比 {result.Away}。");
        if (says != null && (confirms == null || says == "进球" && confirms == "进球无效") ||
            level && (confirms != "进球" || scoreline == null) ||
            score.Success && (scoreline == null || AggregateOrShootout(text, signal?.Code)))
            return Pending("提取出了台词中的说法，当前记录不足以核实它。");
        return null;
    }

    private static Result Pending(string reason) => new(false, reason);

    private static bool AggregateOrShootout(string text, string code) =>
        text.Contains("总比分", StringComparison.Ordinal) || text.Contains("点球大战", StringComparison.Ordinal) ||
        code?.Contains("Shootout", StringComparison.Ordinal) == true;

    private static bool Contradicts(string says, string seen) => (says, seen) switch
    {
        ("进球有效", "射偏" or "门将抱住球" or "门将托出" or "进球无效") or
        ("没进" or "进球无效", "进球") or
        ("进球", "射偏" or "门将抱住球" or "门将托出") or
        ("射偏", "进球" or "门将抱住球" or "门将托出") or
        ("扑救" or "门将抱住球", "进球" or "射偏") or
        ("门将抱住球", "门将托出") => true,
        _ => false,
    };

    private static string Outcome(string code) => code switch
    {
        "EventGoalScored" or "EventGoalScoredButBallDoesntHitBackOfNet" or "EventVarResultRefIsGoal" or
        "EventOwnGoal" or "EventGoalieOwnGoal" => "进球",
        "EventShotOver" or "EventHeaderOver" or "EventShotWide" or "EventHeaderWide" or "EventIntoSideNetting" => "射偏",
        "EventGoodSaveHeld" or "EventGoalkeeperHeld" => "门将抱住球",
        "EventGoalkeeperTippedWide" or "EventGoodSaveTippedWide" or "EventGoalkeeperTippedOver" => "门将托出",
        "EventVarResultRefIsNotGoalOffside" or "EventGoalDisallowed" => "进球无效",
        _ => null,
    };

    private static int? ReadNumber(string text)
    {
        if (int.TryParse(text, out var number))
            return number;
        var tens = text.IndexOf('十');
        if (tens < 0)
            return text.Length == 1 ? Digit(text[0]) : null;
        var leading = tens == 0 ? 1 : tens == 1 ? Digit(text[0]) : null;
        var remaining = text.Length - tens - 1;
        var trailing = remaining == 0 ? 0 : remaining == 1 ? Digit(text[^1]) : null;
        return leading * 10 + trailing;
    }

    private static int? Digit(char digit) => digit switch
    {
        '〇' => 0,
        '两' => 2,
        _ => "零一二三四五六七八九".IndexOf(digit) is var value && value >= 0 ? value : null,
    };
}
