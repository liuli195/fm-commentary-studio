using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal enum LiveScene { Save, TippedSave, Woodwork, Pace, Skill, Interception, Tackle, Goal, Introduction, AddedTime, Tactics }

internal sealed record LiveLineFacts(LiveScene Scene, string Player = "", string Detail = "",
    string Home = "", string Away = "", string Competition = "", LiveLine PreparedLine = null);

internal sealed record LiveLine(string Id, string Text, string Direction, VoiceDelivery Delivery, bool Named, SpokenLine Speech);
internal sealed record LiveLineTemplate(string Id, string Text, string Direction, VoiceDelivery Delivery);

internal static class LiveCommentaryLines
{
    internal const string PlayerSlot = "{球员}";

#if FM_TEST_STARTERS
    private static readonly Dictionary<LiveScene, (string Direction, double Speed, string[] Lines)> Groups = new()
    {
        [LiveScene.Save] = ("像现场被门将的反应惊到，惊喜过后是真心赞叹。", 1.10,
            new[] { "{球员}扑出来了！我这一声进球都到嘴边了！", "{球员}这球也能救下来？好快的反应！", "{球员}挡住了！这一扑把我都看愣了。" }),
        [LiveScene.TippedSave] = ("亲眼看见门将把难救的球托出去，惊讶突然涌上来。", 1.10,
            new[] { "{球员}托出去了！手再晚到一点都不行！", "{球员}够到了！眼看要过去的球，硬给托走了。", "{球员}哎哟，这一托！我的心刚才都悬起来了。" }),
        [LiveScene.Woodwork] = ("像看见期待被撞框声打断，有惊呼，也有惋惜。", 1.12,
            new[] { "{球员}起脚——哎呀，{细节}！差这么一点啊！", "{球员}撞上{细节}！这一响，喊到嘴边的话都咽回去了。", "{球员}打在{细节}上了！看着多有啊，这球真可惜。" }),
        [LiveScene.Pace] = ("跟着突然加速的动作兴奋起来，像现场看见漂亮摆脱。", 1.14,
            new[] { "{球员}一加速，甩开了！刚才还跟得住呢！", "{球员}哎哟，这一步像突然换了挡！防守人还在追。", "{球员}冲过去了！贴得那么紧，还是让他一脚提速甩开了。" }),
        [LiveScene.Skill] = ("带着看见巧妙脚法的惊喜和欣赏，整句连贯利落。", 1.13,
            new[] { "{球员}刚才还没地方呢！脚下一晃，空当就出来了。", "{球员}看脚下！这么挤的地方，硬给他晃出一步。", "{球员}哎哟，这一下真巧！球还在脚下，空间已经有了。" }),
        [LiveScene.Interception] = ("看见球权突然易手，欣赏判断的准确，现场反应利落。", 1.13,
            new[] { "{球员}球还没到脚下，就给截走了！这一步来得真准。", "{球员}传出去了，接不到啊！他在半道就把球截了。", "{球员}一下切到球路上！这么一眨眼，球权就换了。" }),
        [LiveScene.Tackle] = ("像亲眼看到精彩铲断，语气利落，带着对铲球时机的赞叹。", 1.12,
            new[] { "{球员}滑过去了——球铲下来了！这一脚伸得正是时候。", "{球员}看这一铲！刚替他捏把汗，球已经拨走了。", "{球员}铲得好！球就在对手脚边，愣是给他铲下来了。" }),
        [LiveScene.Goal] = ("亲眼看见球进网，压着的兴奋一下子冲出来，说到情绪自然落稳。", 1.10,
            new[] { "{球员}球进了！哎哟，这一声我憋了半天了！", "{球员}进了！球都在网里了，我的拳头还攥着呢！", "{球员}进了，真进了！刚才这一眨眼，我怎么觉得等了半天！" }),
        [LiveScene.Introduction] = ("像在转播开场热情地迎接观众，把双方队名说清楚。", 1.08,
            new[] { "{赛事}本场是{主队}对阵{客队}。赛前你能想出好几种踢法，头几个回合一过，没准哪一种都猜错了。来，咱们就从第一脚球看起。", "{赛事}{主队}迎战{客队}。待会儿我最想看的就一件事，球一开，谁先把比赛踢成自己想要的样子？", "{赛事}一边是{主队}，一边是{客队}。赛前这一小会儿最让人坐不住，你知道马上就有球看了，可接下来会踢成什么样，谁都说不准。咱们一起看。" }),
        [LiveScene.AddedTime] = ("像看见补时牌亮起，明确报完数字，保持比赛还在继续的感觉。", 1.10,
            new[] { "补时牌亮了，至少还有{细节}分钟。刚才要是已经准备松一口气，先等等，场上还有球要踢呢！", "至少补时{细节}分钟。这时候看球最容易忘了时间，眼睛一路跟着球跑，等再想起来看表，场上又是一个回合了。", "补时给出来了，至少{细节}分钟。场上还得继续踢，咱们也把眼睛留在球上。哨子没响，还有得看。" }),
    };

    internal static int StarterCount => Groups.Values.Sum(group => group.Lines.Length);
#endif

    internal static bool IsHighlight(LiveScene scene) => scene is not (LiveScene.Introduction or LiveScene.AddedTime);

    internal static LiveLine Choose(LiveLineFacts facts, string previousId)
        => Choose(facts, previousId, Starters(facts.Scene));

    internal static LiveLineTemplate[] Starters(LiveScene scene)
    {
#if FM_TEST_STARTERS
        var group = Groups[scene];
        return group.Lines.Select((text, index) =>
            new LiveLineTemplate($"{scene}/starter-v{(IsHighlight(scene) ? 3 : 2)}-{index}", text, group.Direction,
                new VoiceDelivery(Speed: group.Speed))).ToArray();
#else
        return Array.Empty<LiveLineTemplate>();
#endif
    }

    internal static LiveLine Choose(LiveLineFacts facts, string previousId, LiveLineTemplate[] choices,
        Predicate<LiveLine> permitted = null, Func<LiveLine, int> playCount = null)
    {
        var previous = Array.FindIndex(choices, variant => variant.Id == previousId);
        var eligible = choices.Select(template => Render(facts, template))
            .Where(line => permitted == null || permitted(line)).ToArray();
        var minimum = eligible.Length == 0 || playCount == null ? 0 : eligible.Min(playCount);
        for (var offset = 1; offset <= choices.Length; offset++)
        {
            var line = Render(facts, choices[(previous + offset) % choices.Length]);
            if ((permitted == null || permitted(line)) && (playCount == null || playCount(line) == minimum))
                return line;
        }
        return null;
    }

    private static LiveLine Render(LiveLineFacts facts, LiveLineTemplate template)
    {
        var body = template.Text
            .Replace("{赛事}", string.IsNullOrWhiteSpace(facts.Competition) ? "" : "欢迎收看" + facts.Competition + "！")
            .Replace("{细节}", facts.Detail).Replace("{主队}", facts.Home).Replace("{客队}", facts.Away);
        var leadingSlot = template.Text.StartsWith(PlayerSlot, StringComparison.Ordinal);
        var unnamed = body.Replace(PlayerSlot, "").Trim();
        var named = template.Text.Contains(PlayerSlot, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(facts.Player) && !(leadingSlot && HasOtherActor(facts.Scene, unnamed));
        var text = named ? body.Replace(PlayerSlot, facts.Player) : unnamed;
        if (facts.Scene == LiveScene.Goal && !string.IsNullOrEmpty(facts.Detail) &&
            !template.Text.Contains("{细节}", StringComparison.Ordinal))
        {
            text = facts.Detail + text;
            unnamed = facts.Detail + unnamed;
        }
        var speech = new SpokenLine(SpokenLine.TextKey(text), named ? SpokenLine.TextKey(unnamed) : null);
        return new LiveLine(template.Id, text, template.Direction, template.Delivery, named, speech);
    }

    private static bool HasOtherActor(LiveScene scene, string body)
    {
        var firstSentence = body.Split('。', '！', '？')[0];
        if (firstSentence.StartsWith("防守球员", StringComparison.Ordinal) ||
            firstSentence.StartsWith("对手", StringComparison.Ordinal) ||
            firstSentence.StartsWith("球", StringComparison.Ordinal) &&
                firstSentence.Contains("被", StringComparison.Ordinal))
            return true;
        return scene == LiveScene.Interception &&
            (firstSentence.StartsWith("球", StringComparison.Ordinal) ||
                firstSentence.StartsWith("传球", StringComparison.Ordinal) ||
                firstSentence.StartsWith("这次传球", StringComparison.Ordinal) ||
                firstSentence.StartsWith("传出去了", StringComparison.Ordinal));
    }
}
