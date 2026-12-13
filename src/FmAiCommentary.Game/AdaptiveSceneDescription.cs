using System;
using static FmAiCommentary.CommentaryScene;

namespace FmAiCommentary;

internal static class AdaptiveSceneDescription
{
    internal static string Describe(CommentaryScene scene, string position)
    {
        scene = PoolScene(scene, position);
        return DescribePosition(position) ?? DescribeVariant(scene, position) ?? DescribeScene(scene);
    }

    internal static CommentaryScene PoolScene(CommentaryScene scene, string position)
    {
        // A shared pool describes what every event using its recording can safely say.
        if (Enum.TryParse<CommentaryScene>(position, ignoreCase: true, out var pool) &&
            string.Equals(position, RecordingCatalog.DefaultPosition(pool), StringComparison.OrdinalIgnoreCase))
            return pool;
        return position == RecordingCatalog.GeneralSavePosition ? ShotSaved : scene;
    }

    internal static bool HasDedicatedFacts(CommentaryScene scene, string position)
    {
        if (position != null && position != RecordingCatalog.DefaultPosition(scene))
            return DescribePosition(position) != null || DescribeVariant(scene, position) != null;
        var shared = RecordingCatalog.SharedStarterScene(scene);
        return shared != scene && DescribeScene(shared) != DescribeScene(scene);
    }

    private static string DescribeVariant(CommentaryScene scene, string position)
    {
        if (string.IsNullOrEmpty(position))
            return null;
        var parts = position.Split('/');
        if (parts.Length < 2)
            return null;
        if (parts[0] == "goalreplay")
            return DescribeSetPiece(parts[^1], parts.Length == 3 && parts[1] == "late-set-piece");
        if (parts[0] == "recentform" && parts.Length == 3)
        {
            var side = parts[1] == "home" ? "本场主队" : "本场客队";
            var outcome = parts[2] switch { "win" => "赢了", "draw" => "打平", "loss" => "输了", _ => null };
            return outcome == null ? null : $"镜头回顾{side}上一场联赛。那场比赛{outcome}，具体比分未知。";
        }
        if (parts[0] == "secondhalfrestart" && parts.Length == 3)
        {
            var competition = parts[1] switch
            {
                "final" => "决赛", "semifinal" => "半决赛", "quarterfinal" => "四分之一决赛",
                "cup" => "杯赛", "national" => "国家队比赛", "friendly" => "友谊赛", "league" => "联赛", _ => null,
            };
            var state = parts[2] switch
            {
                "level" => "两队带着平局回到场上。",
                "onegoal" => "两队还只差一球。",
                "comfortable" => "一方仍有明显的比分优势。",
                _ => null,
            };
            return competition == null || state == null ? null : $"中场休息结束，{competition}下半场重新开球。{state}";
        }
        if (parts[0] == "trophycelebration")
        {
            var moment = parts[1] switch
            {
                "beat-0" => "比赛结果已经确认，夺冠的一方可以开始庆祝。",
                "beat-1" => "颁奖画面开始，夺冠队伍来到奖杯附近。",
                "beat-2" => "颁奖进入举杯环节，冠军队伍举起奖杯。",
                "beat-3" => "举杯之后，冠军队伍继续庆祝。",
                "beat-4" => "颁奖庆祝来到尾声，镜头仍停留在冠军队伍。",
                _ => null,
            };
            var competition = parts.Length < 3 ? null : parts[2] switch
            {
                "uefa-super-cup" => "欧洲超级杯", "champions-league" => "欧洲冠军联赛", "europa-league" => "欧联杯",
                "conference-league" => "欧协联", "world-cup" => "世界杯", "fa-cup" => "足总杯",
                "premier-league" => "英超联赛", "generic-league" => "联赛", "generic-cup" => "杯赛", _ => null,
            };
            return moment == null || competition == null ? moment : $"这是{competition}的颁奖环节。{moment}";
        }
        if (scene is AggregateIntroduction or AggregateHalfTime or AggregateFullTime or AggregateGoalContext or AggregateRestart)
        {
            var state = parts[1] switch
            {
                "level" => "两回合总比分持平。",
                "home-one-goal-leading" => "本场主队总比分领先一球。",
                "away-one-goal-leading" => "本场客队总比分领先一球。",
                "home-two-goal-leading" => "本场主队总比分领先两球。",
                "away-two-goal-leading" => "本场客队总比分领先两球。",
                "home-decisive-advantage" => "本场主队总比分明显领先。",
                "away-decisive-advantage" => "本场客队总比分明显领先。",
                "home-pulls-one-back" => "本场主队刚把总比分差距缩小一球，仍然落后。",
                "away-pulls-one-back" => "本场客队刚把总比分差距缩小一球，仍然落后。",
                "home-extends-advantage" => "本场主队刚扩大了总比分优势。",
                "away-extends-advantage" => "本场客队刚扩大了总比分优势。",
                _ => null,
            };
            return state == null ? null : DescribeScene(scene) + state;
        }
        if (parts[^1] == "late" && MatchCommentary.IsPenaltySetup(scene))
        {
            var stakes = scene switch
            {
                PenaltyBreakDeadlock => "如果踢进，就能打破僵局。",
                PenaltyEqualiser => "如果踢进，就能扳平比分。",
                PenaltyTakeLead => "如果踢进，主罚一方将获得领先。",
                PenaltyExtendLead => "如果踢进，领先一方会扩大优势。",
                PenaltyPullsOneBack => "如果踢进，落后一方会缩小分差。",
                _ => "",
            };
            return "比赛已近尾声。" + DescribeScene(scene) + stakes;
        }
        return null;
    }

    private static string DescribeSetPiece(string position, bool late)
    {
        var delivery = position.Split('-')[0];
        var setPiece = position.StartsWith("direct-freekick", StringComparison.Ordinal) ? "直接任意球射门" :
            delivery == "corner" ? "角球进攻" : delivery == "freekick" ? "任意球进攻" : null;
        if (setPiece == null)
            return null;
        var result = position.EndsWith("-equaliser", StringComparison.Ordinal) ? "这球扳平了比分。" :
            position.EndsWith("-lead", StringComparison.Ordinal) ? "这球让进球一方取得领先。" : "";
        return $"画面回放{(late ? "比赛尾声的" : "")}进球。这次进球来自{setPiece}。{result}没有确认具体球员或比分。";
    }

    private static string DescribePosition(string position) => position switch
    {
        "shootoutfirstadvantage/result-scored" => "这一脚罚进，主罚的一方第一次领先。",
        "shootoutlevel/result-scored" => "这一脚罚进，点球大战再次打平。",
        PenaltyShootout.LegacyFirstSave or PenaltyShootout.FirstSave => "门将扑出这一脚，点球大战出现第一次罚失。",
        "shootoutreprieve/result-missed" => "这一脚罚丢了，主罚一方没能终结比赛，对手仍有机会。",
        "shootoutreprieve/result-saved" => "门将扑出了可能决定胜负的一脚，点球大战还要继续。",
        "shootoutmatchpoint/result-scored" => "这一脚已经罚进，下一位主罚的一方如果罚进，就能赢下点球大战。",
        "shootoutmatchpoint/result-missed" => "这一脚罚丢，下一位主罚的一方如果罚进，就能赢下点球大战。",
        "shootoutmatchpoint/result-saved" => "这一脚被门将扑出，下一位主罚的一方如果罚进，就能赢下点球大战。",
        RecordingCatalog.GeneralSavePosition => "门将完成了扑救。只确认扑到了来球，是否抱稳、是否出界和后续落点均未知。",
        "goallinetechnology/not-goal" => "射门后的画面切到门线，球是否整体越过球门线还没有确认，裁判开始门线复核。",
        "goallinetechnology/sequence/wait" => "裁判正在等门线复核的信号，画面已经显示球与门线的位置，但还没有给出结果。",
        "goallinetechnology/sequence/no-goal" => "门线复核已经完成，球没有整体越过球门线，进球无效。",
        "varreview/offside-doubt" => "进球相关的跑位可能越位，视频裁判在核对传球时刻和防线位置，结果还没有给出。",
        "varreview/penalty-not-awarded" => "此前场上出现了点球争议，复核结束后裁判决定不给点球。",
        "varreview/penalty-doubt" => "禁区内的动作可能构成点球，裁判正在等待视频复核，还没有判罚。",
        "varreview/penalty-doubt/late" => "比赛已近尾声，禁区内的动作可能构成点球，裁判正在等待复核结果。",
        "varpenaltyconfirmed/immediate" => "视频复核已结束，裁判指向点球点，确认判给点球。",
        "varpenaltyconfirmed/late-immediate" => "比赛尾声，视频复核结束，裁判确认判给点球，主罚还没有开始。",
        "woodwork/bar" => "球被打向球门上方，击中了横梁。镜头只交代击中横梁这一刻，接下来球去了哪里还没有给出。",
        "woodwork/post" => "球奔向球门一侧，击中了门柱。镜头只交代击中门柱这一刻，接下来球去了哪里还没有给出。",
        "shotmisssequence/close" => "射门稍稍偏出或稍稍高出，球没有进。偏差很小，射门位置和距离未知。",
        "shotmisssequence/normal" => "这次射门没有打进，射门位置和偏出方向未知。",
        "shotmisssequence/high" => "射门高出横梁，球没有进门。只知道球打高了，不能判断高了多少。",
        "shotmisssequence/wide" => "射门从球门一侧偏出，球没有进门。只知道球打偏了，不能判断偏了多少。",
        "shotmisssequence/side-netting" => "射门击中球门外侧的边网，球没有进门。",
        "dangerousattack/alert" => "球被推到危险地带，防线正在收紧，有进攻队员可以接应；射门和结果都还没有出现。",
        "pressure/against" => "一方正承受对手持续进攻，防守球员在本方危险地带反复应对来球。",
        "yellowcard/early" => "比赛才开始不久，裁判已经掏出黄牌警告一名球员。",
        "redcard/early" => "比赛才开始不久，裁判已出示红牌，一名球员被罚出场。",
        "penalty/final-late" => "决赛到了尾声，双方比分很接近，裁判给了点球。此刻正在从判罚过渡到主罚，结果尚未出现。",
        "penaltyappeal/late" => "比赛最后阶段出现点球申诉，裁判是否判罚还没有给出。",
        "penaltysave/late-lead-protected" => "比赛尾声，落后一方的点球被门将扑出，领先一方守住了当前比分优势。",
        "penaltysave/late-close" => "比赛尾声，比分仍然接近，门将扑出了已经踢出的点球。",
        "latesave/level" => "比赛尾声比分持平，门将完成扑救，当前的平局暂时保住了。",
        "latesave/one-goal" => "比赛尾声双方只差一球，门将把正在威胁球门的射门救了下来。",
        "restart/pulls-one-back" => "落后的一方刚进球缩小了分差，比赛马上重新开球。",
        "goaheadgoal/late" => "比赛尾声，一方刚进球取得领先，另一方应对的时间已经不多。",
        "shotgoalsequence/foot" => "进攻球员起脚射门，球已经打进。",
        "lateshotgoalsequence" => "比赛尾声，进攻方射门，球已经打进。射门方式未知。",
        "shootoutmustscorekick/final" => "决赛进入点球大战，这一方必须罚进才能把比赛继续下去，球员正要主罚。",
        "shootoutdecidingkick/final" => "决赛的点球大战来到可能决定冠军归属的一脚，球员正要主罚。",
        "goalreplay/decisive/equaliser" => "比赛尾声的进球回放，刚才这粒进球把比分扳成了平局。",
        "goalreplay/decisive/lead" => "比赛尾声的进球回放，刚才这粒进球让进球方取得了一球领先。",
        "goalreplay/woodwork/bar" or "goalreplay/woodwork/bar/late" =>
            "画面重放已经确认的进球，球在入网前碰到了横梁。",
        "goalreplay/woodwork/post" or "goalreplay/woodwork/post/late" =>
            "画面重放已经确认的进球，球在入网前碰到了门柱。",
        "goalreplay/combinations/hattrick-post" =>
            "回放重现该球员本场第三次得分，皮球碰到门柱后入网。",
        "goalreplay/combinations/hattrick-volley" =>
            "回放重现该球员本场第三次得分，他迎着空中的来球起脚完成破门。",
        "goalreplay/combinations/landmark-post" =>
            "回放重现一次达成进球里程碑的破门，球在入网前碰到了门柱。",
        "goalreplay/combinations/landmark-long-range" =>
            "回放重现一次达成进球里程碑的破门，球员从离球门较远的位置射门。",
        "penaltygoalreplay/late-equaliser" => "比赛尾声，一脚点球扳平比分，画面正在重放这次主罚。",
        "penaltygoalreplay/late-final-lead" => "决赛尾声，一脚点球让进球方领先，画面正在重放这次主罚。",
        "penaltygoalreplay/late-cup-lead" => "杯赛尾声，一脚点球让进球方领先，画面正在重放这次主罚。",
        "penaltygoalreplay/late-lead" => "比赛尾声，一脚点球让进球方领先，画面正在重放这次主罚。",
        "team-intros/finals/uefa-super-cup" => "欧洲超级杯的比赛即将开球，镜头正处于两队的赛前准备阶段。",
        "team-intros/finals/domestic-super-cup" => "国内超级杯即将开球，镜头正处于两队的赛前准备阶段。",
        "team-intros/finals/champions-league" => "欧洲冠军联赛决赛即将开球，两队正在赛前准备。",
        "team-intros/weather/compact/core/settled" or "team-intros/weather/compact/anytime-settled" =>
            "镜头来到比赛场地，天气平稳，草地干燥。",
        "team-intros/weather/compact/core/damp" or "team-intros/weather/compact/anytime-damp" =>
            "镜头来到比赛场地，草地有湿气；当前是否继续下雨没有交代。",
        "team-intros/weather/compact/core/light-rain" or "team-intros/weather/compact/anytime-light-rain" =>
            "比赛场地正受雨水影响，镜头能看到球场上落下的雨滴。",
        "team-intros/weather/compact/core/drizzle" or "team-intros/weather/compact/anytime-drizzle" =>
            "球场上正在下毛毛雨，细雨落在草地上。",
        "team-intros/weather/compact/core/downpour" or "team-intros/weather/compact/anytime-downpour" =>
            "比赛遇上了大雨，雨水密集地落在场地上。",
        "team-intros/weather/compact/core/snow" or "team-intros/weather/compact/anytime-snow" =>
            "比赛场地周围正在下雪，镜头能看到雪落向球场。",
        _ => null,
    };

    private static string DescribeScene(CommentaryScene scene) => scene switch
    {
        Kickoff =>
            "开场哨已经响起，球被踢出，比赛从这一刻开始。",
        RestartLevel =>
            "双方比分持平，比赛重新开球。",
        RestartWithLead =>
            "刚才的中断已经结束，双方在中圈摆好球，比赛重新开球；当前比分没有在这个镜头里交代。",
        RestartOneNil or RestartTwoNil or RestartTwoOne or RestartComfortableLead =>
            "场上有一方领先，比赛重新开球，落后的一方仍有时间追赶。",
        SecondHalfRestartLevel =>
            "中场休息结束，两队回到场上，下半场重新开球。",
        SecondHalfRestartOneGoal =>
            "中场休息结束，两队只有一球之差，下半场重新开球。",
        SecondHalfRestartComfortableLead =>
            "下半场重新开球，一方带着明显的比分优势，另一方还要继续追赶。",
        ShortPass =>
            "持球球员把球短距离送给身边的接应队友，进攻继续组织。",
        MediumPass =>
            "持球球员送出一脚中距离传球。这个镜头只确认已经出球，方向、谁接到和后续结果都还没有确定。",
        LeftPass =>
            "持球球员把球传向场地左侧，球队从左面寻找接应。",
        RightPass =>
            "持球球员把球传向场地右侧，球队从右面寻找接应。",
        ForwardPass =>
            "持球球员向前送球，球队尝试把进攻推向对方半场或球门方向。",
        BackwardPass =>
            "持球球员把球向后交给队友，球队从后面重新调整进攻。",
        FirstTimePass =>
            "球一到脚下，球员没有先把球停住，直接把球传给了队友。",
        PassDownLine =>
            "持球球员沿着边线向前传球，队友在同一侧寻找接应。",
        OneTwoPass =>
            "第一名球员把球交给队友，随即向前跑，队友把球回给他，两人用传跑配合绕开防守。",
        Shot =>
            "进攻球员完成射门，结果尚未交代。射门方式和距离未知。",
        ShotGoalSequence =>
            "进攻方射门，球已经打进。射门方式未知。",
        HeldSave =>
            "射门到了门前，门将把来球稳稳抱住，这次射门被化解。",
        TippedSave =>
            "门将伸手触到射门，把原本奔向球门的球拨开。",
        KeeperClaim =>
            "来球进入门将能够处理的区域，门将及时上前处理。镜头没有交代是把球抱住还是击开。",
        Clearance =>
            "防守一方在本方球门附近把球清出危险区域，缓解了门前压力。",
        CrossDefended =>
            "对方从边路把球传入门前，防守球员及时处理了传中，来球没能顺利找到进攻队员。",
        Goal =>
            "进攻已经形成射门，球越过门线，进球已确认。这个镜头没有交代破门方式、进球者或比分。",
        GoalReplay =>
            "画面切到刚才的进球回放，再看进攻如何完成破门。",
        Foul =>
            "裁判吹停比赛，判定刚才的场上动作犯规；具体方式和是否出牌未交代。",
        OwnGoal =>
            "防守方球员碰到球，球却进了自家球门，乌龙球已经确认。",
        HeaderGoal =>
            "球员对来球完成头球攻门，球进入球门，进球已经确认。",
        LongRangeGoal =>
            "进攻球员在离球门较远的位置射门，远射已经破门。",
        Woodwork =>
            "射门打到了球门框，镜头的结果是击中门框这一刻，后续球的去向还没有交代。",
        GoalLineClearance =>
            "球到了门线附近，防守方及时把球解围，阻止了皮球进门。",
        ShotMissSequence =>
            "进攻球员完成射门，球没有打进，镜头正交代这次攻门落空。",
        ShotJustWide =>
            "射门从门柱外侧稍稍偏出，球没有进。射门距离未知。",
        ShotJustOver =>
            "射门从横梁上方飞出，高得不多，没能落进门框。",
        WaywardShot =>
            "射门明显偏离球门，球没有进。门将的反应未知。",
        SideNetting =>
            "射门击中球门外侧的边网，球没有进门。",
        BlockedShot or ShotBlockedSequence =>
            "进攻方射门，防守球员挡住了球。射门方式和球的后续去向未知。",
        ParriedSave =>
            "门将把来球挡出，球的落点未知。",
        GreatSave or DifficultSave =>
            "门将完成了一次难度较高的扑救。射门角度、扑救方式和球的落点未知。",
        VolleyShot =>
            "球还在空中时，进攻球员直接凌空起脚，射门结果尚未交代。",
        HalfVolleyShot =>
            "皮球刚弹起，进攻球员迎球起脚完成半凌空射门，结果尚未交代。",
        VolleyGoal =>
            "进攻球员迎着空中的来球直接打门，凌空射门已经破门。",
        SoloRunGoal =>
            "进球队员带球推进，个人带球后完成射门并打进。",
        VolleyGoalReplay =>
            "回放重现球员迎着空中来球直接起脚、凌空破门的过程。",
        SoloRunGoalReplay =>
            "进球回放跟着进球队员的个人带球，看他如何推进到射门并破门。",
        ShotSaved or ShotSaveSequence =>
            "进攻方射门，门将完成扑救。是否抱住和球的去向未知。",
        KeeperSpill =>
            "门将接触到了来球却没能拿稳，球从手边漏出，双方仍可能争抢。",
        DeflectedShot =>
            "射门碰到场上的球员后改变了路线，镜头还没交代最终结果。",
        GoalkeeperError =>
            "门将处理球时出现失误，原本可以控制的局面出了变化。",
        MissedChance =>
            "进攻方这次射门没有打进，机会好坏未知。",
        BigMiss =>
            "进攻方获得明显的得分机会，却没能把它转化成进球。",
        LateBigMiss => "比赛到了尾声，进攻方错过一次明显的得分机会，可用的时间已经不多。",
        CounterAttackGoal =>
            "球队夺回球权后快速向前打反击，这次反击已经以进球结束。",
        OneOnOneChance =>
            "进攻球员摆脱身后的防守，眼前只剩门将，射门结果尚未交代。",
        LongBallChase =>
            "球被长距离送到前方空当，进攻球员正加速追赶，尚未接到球。",
        DangerousFreeKick =>
            "进攻方在能威胁球门的位置获得任意球，主罚和后续结果还未出现。",
        GoalkeeperClearance =>
            "门将赶到来球前，把球踢离本方危险区域。",
        GoalkeeperDistribution =>
            "门将控制住球并把球交向队友，球队从后场重新组织。",
        HeadedClearance =>
            "防守球员抢到空中来球，用头把球顶出危险区域。",
        LooseBallRecovery =>
            "球一度脱离控制，一名球员赶在其他人之前重新拿到了球。",
        Interception or PassInterceptedSequence =>
            "球刚传出去，防守球员读到传球路线，赶在接球队员前把球截下。",
        OwnGoalReplay =>
            "回放展示防守球员如何碰到来球，球随后进入了自己的球门。",
        HeaderGoalReplay =>
            "回放重现刚才的头球破门。",
        LongRangeGoalReplay =>
            "回放从远处射门的位置跟到门前，重现刚才的远射破门。",
        CounterAttackGoalReplay =>
            "回放从球权转换开始，展现球队快速推进并打进反击进球。",
        VarGoalReplay =>
            "画面重播刚才那次进球相关的片段，镜头回到进球过程和可能有关的动作。",
        EarlyGoalReplay =>
            "比赛开局不久已出现进球，画面正在重放这次破门。",
        EqualiserGoalReplay =>
            "刚才的进球已将比分扳平，画面回放这次扳平的过程。",
        LateGoalReplay or WinningGoalReplay =>
            "比赛后段的一粒关键进球已发生，画面回放这次破门。",
        LateComebackGoalReplay =>
            "比赛后段，原先处于不利局面的一方又进球，画面回放这次追赶比分的破门。",
        LateComfortableGoalReplay or LateTwoGoalLeadReplay =>
            "比赛进入尾声，进球进一步扩大了领先优势，画面回放这次破门。",
        HatTrickReplay =>
            "同一球员本场第三次得分，画面回放他的这次破门。",
        QuickGoalsReplay =>
            "短时间内接连出现进球，画面正在回放其中的一次破门。",
        SecondGoalReplay =>
            "进球队员打进了个人本场的第二球，画面回到他的这次破门过程。",
        FirstGoalForClubReplay =>
            "球员打进代表这家俱乐部的首粒进球，画面正在回放。",
        LandmarkGoalReplay =>
            "画面重放刚才的进球，这粒进球达成了一个进球里程碑，具体数字没有给出。",
        GreatTeamGoalReplay =>
            "回放展现球队连续配合后完成破门的过程。",
        GreatAssistReplay =>
            "进球已经发生，回放镜头重点展示进球前那脚创造机会的助攻。",
        GreatMoveReplay =>
            "画面回放一段出色的进攻配合，镜头重点在进攻怎样打出来。",
        GoalCelebration =>
            "进球后队员聚到一起庆祝，比赛暂时还没有重新开球。",
        Cross or FirstTimeCross =>
            "边路球员把球传向球门前的区域，门前正在争取第一落点。",
        HeaderPass =>
            "来球在空中，球员用头把球送向队友接应的位置。",
        HeaderBackToKeeper =>
            "防守球员用头把来球回给本方门将。",
        PassBackToKeeper =>
            "场上球员把球回传给自家门将，球队从后场继续处理。",
        AttackingPressure or SustainedPressure =>
            "进攻队员把球和人员压到对方半场，防守方在持续应对攻势。",
        HalfControl =>
            "一方在当前半场较长时间掌握比赛节奏，另一方更多在应对。",
        LongPass =>
            "持球球员把球长距离送到远端，远处有队友准备接应。",
        CentralPass =>
            "持球球员把球送往中路，队友在球场中央一带接应。",
        ThroughBall =>
            "持球球员尝试把球送过防线空隙，让跑动的队友在防守身后接球。",
        GreatFirstTouch =>
            "球员的第一脚触球就把来球处理得很好，接住球的同时方便了后续动作。",
        LostControl =>
            "球员处理球时没能把球留在自己控制范围内，球离开了脚边。",
        PoorPass =>
            "传球没有送到合适的线路或位置，队友难以顺利接球。",
        ChestControl =>
            "来球在身体前方，球员用胸口卸球，把球控制下来。",
        CrossGoal =>
            "进攻从边路传中发展到门前攻门，已经取得进球。",
        ReboundGoal =>
            "球在第一次攻门后弹出，进攻方赶上再次处理，补射已经破门。",
        ThroughBallGoal =>
            "直塞穿过防线，接应球员向前完成射门，进球已经确认。",
        LongPassGoal =>
            "进攻由一脚长传发动，接应后的攻门已经取得进球。",
        CrossGoalReplay =>
            "回放从边路传中跟到门前，重现接应破门的过程。",
        ReboundGoalReplay =>
            "回放重现第一次攻门后皮球弹出、进攻方补射破门的过程。",
        ThroughBallGoalReplay =>
            "回放重现直塞打穿防线、队友接应并完成进球的过程。",
        LongPassGoalReplay =>
            "回放从发动进攻的长传开始，重现队友接应及随后的破门。",
        ClaimAfterCross =>
            "边路传中送到门前，门将出击抢在进攻球员之前处理了来球。门将是否将球抱稳没有交代。",
        AttackingMoveStopped or RunStopped =>
            "进攻一方原本在向前推进，防守方及时介入，把这次推进阻断。",
        LooseBall =>
            "球在场上弹出或脱离控制，双方都还没有明确把球拿稳。",
        PoorGoalKick =>
            "门将开球的落点不理想，本方难以顺利接应。",
        KeeperBlamesDefence =>
            "门将正在向身前的防守球员表达不满，双方在为刚才的防守沟通。",
        ImportantChallenge =>
            "进攻一方正在向前推进，防守球员赶上来争球或封住线路。镜头聚焦双方争夺球权的这一刻，最后谁拿到球、进攻能不能继续还没有交代。",
        CutsInside =>
            "球员从边路带球向球场内侧转，进攻转入更靠近中路的区域。",
        ReachesByline =>
            "进攻球员沿边路推进到了底线附近，传球或射门还没有发生。",
        RoundsKeeper =>
            "进攻球员带球绕过了出击门将，随后的射门结果未交代。",
        GoalkeeperJoinsAttack =>
            "本方门将离开后场出现在靠前的位置，加入了队友的进攻。",
        CornerFlagManagement =>
            "球员把球带到角旗附近护住，防守一方上来争抢，球暂时留在角旗一带。",
        PassingSequence =>
            "同一方连续完成数次接传球，皮球在队友之间流转，进攻还在组织。",
        QuietSpell =>
            "比赛有一段时间没有明显的门前机会，双方更多在传接球和调整位置。",
        ChasingEqualiser =>
            "落后一方正主动向前推进，寻找能扳平比分的机会。",
        OpenMatch or EndToEnd =>
            "双方都能把球推进到前场，进攻在两端来回转换，比赛空间比较大。",
        RepeatedChances =>
            "进攻方接连制造机会，对方防线需要连续应付门前威胁。",
        ProtectingLead =>
            "领先一方收住阵形，把注意力放在保护领先和减少对手机会。",
        LateSiege =>
            "进入比赛尾声，进攻方持续压在对方门前，防守方反复解围或封堵。",
        ResponseAfterConceding =>
            "一方刚丢球，比赛恢复后他们重新发起进攻，尝试马上作出回应。",
        WeatherWaterlogged =>
            "场地积水明显，皮球在湿重的草地上运行。",
        WeatherSnow =>
            "比赛在有降雪的环境下进行，场上可以看见雪。",
        WeatherMuddy =>
            "草地有明显泥泞，球员仍在这样的场地上比赛。",
        WeatherIcy =>
            "球场条件寒冷，场地有冰冻或结霜带来的影响。",
        WeatherWindy =>
            "比赛现场有明显的风，场上双方在风中继续比赛。",
        WeatherWet =>
            "比赛在湿润或下雨的环境中进行，草地和皮球都受到湿气影响。",
        MomentumShift =>
            "原来掌握比赛节奏的一方不再持续压制，对手开始夺回场上的主动。",
        SittingBack =>
            "一方的阵形向后收缩，在较深的位置等待对手推进。",
        SlowTempo =>
            "场上推进和传接球的速度放慢，球队在耐心处理皮球。",
        DelayedRestart =>
            "比赛已暂停，恢复比赛的动作迟迟没有开始，球员仍在等待。",
        HeaderShot =>
            "球员抢到空中来球，用头把球攻向球门，结果未交代。",
        LongRangeShot =>
            "球员在离球门较远的位置射门，球的最终去向还没有交代。",
        HighCrossLeft =>
            "球从左边路高高送入门前，进攻和防守球员都在争落点。",
        HighCrossRight =>
            "球从右边路高高送入门前，进攻和防守球员都在争落点。",
        LowCrossLeft =>
            "球员从左边路把一脚低平传中送入门前，接应结果还未交代。",
        LowCrossRight =>
            "球员从右边路把一脚低平传中送入门前，接应结果还未交代。",
        Advantage =>
            "场上出现可能的犯规，裁判示意进攻有利，让比赛先继续。",
        AdvantageBroughtBack =>
            "裁判曾示意比赛继续，随后把比赛叫停并带回此前的犯规位置。",
        GoalKickAfterMiss or PassRunsOutForGoalKick =>
            "球越过了底线，最后由防守方获得球门球；比赛等球门球恢复。",
        ClearanceAfterInterception =>
            "防守方先截住对方的传球，又把球踢离危险区域。",
        RefereeCallsPlayerOver =>
            "裁判把一名球员叫到身边，比赛暂时停住，后续处置尚未交代。",
        RefereeVerbalWarning =>
            "裁判对球员作出口头警告，这一次没有掏牌。",
        SubstitutionPreparation =>
            "场边正在准备换人，有球员准备上场，换人还没有完成。",
        Substitution =>
            "比赛来到一方调整人员的环节，镜头转向场边和准备交接的球员。可能刚开始准备换人，也可能换人已经完成。",
        HalfTimeSubstitution =>
            "中场休息前后，一方更换了场上球员，下半场将用调整后的人员继续。",
        EarlySubstitution =>
            "比赛还在较早阶段，一方已经更换球员，具体换人原因尚未说明。",
        DoubleSubstitution =>
            "一方在这一轮换人里同时更换两名球员。",
        TripleSubstitution =>
            "一方在这一轮换人里同时更换三名球员。",
        LateSubstitutionProtecting =>
            "比赛尾声，领先的一方调整了人员，换人后要继续守住领先。",
        LateSubstitutionChasing =>
            "比赛尾声，处于追赶局面的一方更换球员，比赛还有时间。",
        OffsideFlag =>
            "边裁举旗或裁判鸣哨判越位，原来的进攻停了下来。",
        CloseOffside =>
            "球员跑动和防线的位置很接近，裁判最终给出越位判罚。",
        YellowCard or RefereeYellowAfterWarning =>
            "裁判掏出黄牌，向场上球员作出警告，比赛等待重新开始。",
        TripFoul =>
            "一名球员被对手绊倒，裁判吹罚这个动作。",
        ShirtPullFoul =>
            "防守球员拉住对方球衣，裁判吹罚拉人犯规。",
        TwoFootedFoul =>
            "球员做出双脚上抢的动作，裁判吹罚犯规，是否出牌还未交代。",
        SlidingTackleFoul =>
            "一次滑铲被裁判判为犯规，比赛已经因哨声暂停。",
        HandballFoul =>
            "裁判判定球员手球犯规，比赛已经停止。",
        HighFootFoul =>
            "球员抬脚过高的动作被吹犯规，裁判叫停了比赛。",
        PushFoul =>
            "对抗中出现推人动作，裁判吹罚犯规。",
        ObstructionFoul =>
            "裁判判定一方阻挡对手前进，鸣哨叫停比赛。",
        FoulFreeKickSequence =>
            "犯规已经被吹罚，受益的一方获得任意球，正在准备恢复比赛。",
        PenaltyAwarded =>
            "裁判作出点球判罚，指向点球点；主罚还没开始。",
        PenaltyTaken or Penalty =>
            "主罚球员来到点球点前准备起脚或刚起脚，结果还没有出现。",
        PenaltyBreakDeadlock or PenaltyTakeLead or PenaltyEqualiser or PenaltyPullsOneBack or
            PenaltyExtendLead =>
            "即将主罚的点球可能改变当前比分局势，球员正在点球点前准备，结果还没出现。",
        PenaltySave =>
            "点球已经踢出，门将判断到位，把球扑了下来。",
        PenaltyMissWoodwork =>
            "球员主罚点球，球击中球门框而没有打进。",
        PenaltyGoal =>
            "球员将点球踢进球门，进球已经确认。",
        PenaltyGoalReplay =>
            "画面回放刚才的点球进球，镜头从点球点跟到球门。",
        PenaltyAppeal =>
            "场上出现了点球申诉，球员或球队正在向裁判示意，裁判是否判罚还没有确定。",
        ExtraTimeStart =>
            "常规时间打完，双方还要继续进行加时赛，加时上半场开始。",
        ExtraTimeInterval =>
            "加时赛上半段结束，双方短暂交换场地或等待下半段。",
        ExtraTimeSecondHalf =>
            "加时赛进入下半段，双方重新开球继续比赛。",
        ShootoutIntroduction =>
            "双方将用点球大战分出胜负，球员开始为轮流主罚做准备。",
        ShootoutFirstKick =>
            "点球大战的首位主罚球员走到点球点前，第一脚的结果还没出现。",
        ShootoutKick =>
            "点球大战正在进行，一名球员来到点球点前准备主罚。",
        ShootoutMustScoreKick =>
            "点球大战中，这一方必须罚进才有机会继续，球员正要主罚。",
        ShootoutDecidingKick or ShootoutMatchPoint =>
            "点球大战来到能决定结果的一脚，主罚球员还没有踢出结果。",
        ShootoutSuddenDeath =>
            "点球大战进入追加轮次，双方将继续轮流主罚，下一次分出高下就会决出结果。",
        ShootoutScored =>
            "点球大战的一脚主罚已经打进，双方还要按当前局势继续。",
        ShootoutMissed =>
            "点球大战的一脚主罚没有打进，球员离开点球点。",
        ShootoutWon or ShootoutAdvances or ShootoutTournamentWon =>
            "点球大战已经结束，获胜的一方确认赢下本场较量。",
        ShootoutLost =>
            "点球大战结束，一方没能追上对方，在点球大战中落败。",
        ShootoutFirstMiss =>
            "点球大战出现了本轮较量中的第一次罚失，双方局势发生变化。",
        ShootoutFirstAdvantage =>
            "点球大战中一方第一次取得领先，比赛仍在继续。",
        ShootoutLevel =>
            "点球大战的成绩再次打平，还没有分出胜负。",
        ShootoutReprieve =>
            "原先处于淘汰边缘的一方因对手未能终结比赛而仍有机会，点球大战继续。",
        CornerAwarded or CornerAfterDefence =>
            "球经过防守方处理越过本方底线，进攻方获得角球，角球还没有开出。",
        CornerTaken =>
            "角球已经开出，球从角旗一侧飞向场内，门前球员正争位置。",
        FirstHalfLateCorner =>
            "上半场接近结束，一方获得角球，角球还没开出。",
        LateCornerEqualiser or LateCornerTakeLead =>
            "比赛快结束时，进攻方获得一次可能改变比分的角球，主罚与结果还未出现。",
        ThrowInAwarded or PassRunsOutForThrowIn or ThrowAfterDefence =>
            "球出了边线，裁判给出界外球，球员正准备从边线恢复比赛。",
        ThrowInTaken =>
            "球员在边线把球掷回场内，比赛继续。",
        GoalKickAwarded =>
            "球出了底线，裁判示意球门球，防守方正准备恢复比赛。",
        GoalKickTaken =>
            "球门球已经开出，球从本方门前被送回场内。",
        FreeKickAwarded =>
            "裁判示意一方获得任意球，球员正在准备摆球或站位。",
        FreeKickTaken =>
            "球员已经把任意球开出，来球正进入场内，后续结果还没有出现。",
        LateFreeKick or LateDangerousFreeKick =>
            "比赛尾声，一方得到任意球机会，球员正在准备恢复比赛。",
        DangerousAttack =>
            "进攻方已推进到能威胁球门的区域，防守正在回位，射门和结果尚未出现。",
        CounterAttack =>
            "球权发生转换，一方迅速沿开放的空间向前推进，反击正在发展。",
        WaitOnBall =>
            "球员控制住球，暂时没有出球，正在观察队友和防守位置。",
        WaitUnderPressure =>
            "球员持球观察，防守对手已经逼近，他还没有决定下一步处理。",
        Tackle =>
            "防守球员上前从对手脚下把球抢走，球权发生转换；动作方式未指明。",
        Run =>
            "球员带球越过身边的防守球员，仍在继续推进。",
        RunAtPace =>
            "球员加速带球甩开身旁的防守，前方空间已经打开。",
        Dribble =>
            "球员带球处理脚下的球，尝试通过身边的防守，具体动作未交代。",
        FindsAGap =>
            "进攻一方在防守之间发现一处可以利用的空当，球还没有形成最终攻门。",
        VarPreReview or PostGoalVarReview or VarReview =>
            "场上正在等待视频裁判复核，裁判还没有给出最终决定。",
        VarGoalConfirmed =>
            "视频复核结束，裁判确认进球有效，比分中的这粒进球保留。",
        VarGoalOverturnedOffside =>
            "视频复核确认进攻越位，原先的进球被取消。",
        VarPenaltyReview =>
            "裁判正在借助视频确认是否应判点球，最终判罚没有给出。",
        VarPenaltyConfirmed =>
            "视频复核已有结果，裁判最终确认判给点球，主罚还没开始。",
        HalfTimeScoreless =>
            "中场哨响，上半场没有进球，两队以零比零进入休息。",
        HalfTimeLevel =>
            "中场哨已经响起，两队结束上半场比赛，进入中场休息。当前比分没有在这个镜头里交代。",
        HalfTimeOneGoalLead =>
            "中场哨响，一方带着一球优势进入休息。",
        HalfTimeComfortableLead or FirstHalfTwoGoalLead or FirstHalfCommandingLead =>
            "上半场接近结束或已经结束，一方建立了明显领先优势。",
        AddedTimeLevel or AddedTimeOneGoal or AddedTimeComfortable =>
            "常规时间接近结束，开始交代本阶段的补时时间，比赛尚未结束。",
        FullTimeLevel =>
            "终场哨已响，这一场在比分持平的情况下结束。",
        FullTimeChampionsLeagueLevel => "终场哨已响，本场欧洲冠军联赛以平局结束。报完结果，简短道别。",
        FullTimePremierLeagueLevel => "终场哨已响，本场英超联赛以平局结束。报完结果，简短道别。",
        FullTimeCupLevel => "终场哨已响，本场杯赛以平局结束。报完结果，简短道别。",
        FullTimeLeagueLevel => "终场哨已响，本场联赛以平局结束。报完结果，简短道别。",
        FullTimeHomeOneGoalWin =>
            "比赛结束，主队以一个球的优势赢下比赛。",
        FullTimeAwayOneGoalWin =>
            "比赛结束，客队以一个球的优势赢下比赛。",
        FullTimeHomeComfortableWin =>
            "比赛结束，主队带着较为明显的比分优势赢下比赛。",
        FullTimeAwayComfortableWin =>
            "比赛结束，客队带着较为明显的比分优势赢下比赛。",
        FullTimeSignoff or FullTimeChampionsLeagueSignoff or FullTimePremierLeagueSignoff or
            FullTimeEuropaLeagueSignoff or FullTimeConferenceLeagueSignoff or
            FullTimeInternationalSignoff or FullTimeLaLigaSignoff or FullTimeBundesligaSignoff or
            FullTimeSerieASignoff or FullTimeLigue1Signoff or FullTimeMlsSignoff or FullTimeCupSignoff =>
            "终场已到，比赛和最后的结果播报都已结束，转播准备收尾。",
        CommentaryScene.MatchIntroduction or DynamicIntroductionFlavour or NamedFixtureIntroduction =>
            "比赛还没开球，镜头来到球场和两队的赛前准备，观众正在等比赛开始。",
        LeagueIntroduction =>
            "两队在为本场比赛做赛前准备，即将开球。联赛只是赛事类型，赛季阶段和轮次未知，只介绍本场比赛。",
        CupIntroduction =>
            "杯赛比赛即将开球，双方准备开始这场杯赛较量。",
        FriendlyIntroduction =>
            "两队准备进行一场友谊赛，画面仍在赛前阶段。",
        WorldCupIntroduction =>
            "世界杯的比赛即将开始，参赛双方赛前已准备就绪。",
        ClubWorldCupIntroduction =>
            "俱乐部世界杯迎来一场比赛，两队正在等待开球。",
        InternationalIntroduction =>
            "两支国家或地区代表队即将进行比赛，画面还在赛前。",
        ChampionsLeagueIntroduction =>
            "欧洲冠军联赛的场次即将开始，镜头来到两队的赛前准备。",
        EuropaLeagueIntroduction =>
            "欧联杯的场次即将开始，双方都在等待开球。",
        ConferenceLeagueIntroduction =>
            "欧协联的一场比赛即将开始，镜头正处于赛前。",
        PremierLeagueIntroduction or LaLigaIntroduction or BundesligaIntroduction or
            Bundesliga2Introduction or SerieAIntroduction or Ligue1Introduction or EredivisieIntroduction or
            PrimeiraLigaIntroduction or MlsIntroduction =>
            "一场职业联赛比赛即将开始，两队已经来到赛前画面。",
        CommunityShieldIntroduction =>
            "社区盾赛即将开球，双方正在赛前准备。",
        TestimonialIntroduction =>
            "这是一场纪念赛，两队正准备在赛前入场或接受介绍。",
        TrophyLift =>
            "比赛赛果已经决定，获奖的一方来到颁奖庆祝环节，队员围在奖杯附近。",
        Injury =>
            "场上一名球员受伤，比赛暂时停住，伤情细节尚未说明。",
        OnFieldTreatment =>
            "受伤球员留在场上接受处理，比赛暂时等待。",
        InjuryRestart =>
            "有人受伤，场上球员主动把球踢出界，让比赛停下来照顾伤员。",
        InjurySubstitution =>
            "一名球员因伤无法继续，球队用替补换下他。",
        FairPlayReturn =>
            "比赛此前因场上情况中断，恢复后有球员主动把球归还给对手。",
        FormationChange =>
            "一方在比赛中调整了站位和阵形，接下来将用调整后的组织继续。",
        FormationChangeChasing =>
            "落后的一方调整场上站位，试图加强进攻追赶比分。",
        FormationChangeProtecting =>
            "领先的一方调整站位，着重保护已有优势。",
        FormationChangeLevel =>
            "比分相持时，一方调整了场上站位，希望改变当前对抗。",
        TouchlineEncouragement or TouchlineShowSomePassion =>
            "教练在场边朝球员喊话，鼓励球队提高投入和比赛强度。",
        TouchlineBerateHome or TouchlineBerateAway =>
            "教练站在场边对自己的球员表达不满，场上比赛仍在继续。",
        Possession =>
            "一方在场上掌握球权，通过接应和传球继续控制皮球。",
        RedCard or RefereeRedAfterWarning =>
            "裁判向场上球员出示红牌，这名球员必须离场。",
        PersistentFoulingCard =>
            "一名球员因多次犯规被裁判出牌，比赛暂时停住。",
        DissentCard =>
            "球员向裁判表示异议，裁判因此出牌。",
        SimulationCard =>
            "裁判判定球员假摔并出牌，比赛停在判罚环节。",
        RefereeCardsInPocket =>
            "裁判已经处理刚才的场上情况，最终没有向球员出牌。",
        OffsideReplay =>
            "画面回放越位发生时的传球和跑位，便于看到球员与防线的位置。",
        BrilliantFirstHalfHome or BrilliantFirstHalfAway =>
            "一方上半场踢出了明显的表现优势，比赛画面正总结上半时的较量。",
        BrilliantSecondHalfHome or BrilliantSecondHalfAway =>
            "一方在下半场表现突出，镜头正在回看这一阶段的场面。",
        HomeFansLeavingEarly =>
            "比赛还没完全结束，部分主场观众已经提前离开看台。",
        IllegalGoal or DisallowedGoal =>
            "皮球曾进入球门，但裁判判定进球不成立，比分不会计入这一球。",
        RecentForm =>
            "镜头交代一方此前比赛的表现和近期走势，当前这场还在按自己的节奏发展。",
        NamedScoreline =>
            "进球或判罚后比分已更新，镜头正在交代两队当前的比分状态。",
        AggregateIntroduction =>
            "两回合比赛即将开球，当前这场的结果会和此前一回合合计。",
        AggregateHalfTime =>
            "两回合较量的当前比赛到了半场，双方暂以目前的总比分进入休息。",
        AggregateFullTime =>
            "此回合已经到终场，双方的结果要按两回合总比分结算。",
        AggregateRestart =>
            "当前回合重新开球，两队接下来仍围绕两回合总比分展开争夺。",
        AggregateGoalContext =>
            "进球已确认，这粒进球改变了两回合总比分的形势。",
        EarlyGoalContext =>
            "比赛开局不久已有一粒进球，场上比分较早发生变化。",
        FirstHalfGoalContext =>
            "进球发生在上半场，比赛仍将继续。",
        SecondHalfGoalContext =>
            "下半场出现进球，双方接下来需要根据新的比分继续比赛。",
        LateGoalContext =>
            "比赛尾声发生进球，留给双方应对新比分的时间已经不多。",
        GoAheadGoal =>
            "进球已经确认，进球的一方借此取得领先。",
        GoalPullsOneBack =>
            "落后一方打进一球缩小分差，现在仍在追赶。",
        LateGameOutOfReach or AddingInsultToInjury =>
            "比赛后段又出现进球，领先方进一步拉开了差距。",
        QuickEqualiser =>
            "一方刚丢球不久便回敬一球，比分迅速回到平局。",
        EarlyEqualiser or MidFirstHalfEqualiser or FirstHalfEqualiser =>
            "进球发生在上半场，原先落后的一方把比分扳平。",
        SecondHalfEqualiser =>
            "进球发生在下半场，原先落后的一方把比分扳平。",
        LateEqualiser =>
            "比赛进入尾声，落后一方打进扳平球，把比赛重新拖回平局。",
        TacticalAnalysis => "根据比赛画面和已核实的相关资料作一句智能解说。",
        _ => throw new ArgumentOutOfRangeException(nameof(scene), scene, "缺少写词场景说明。"),
    };
}
