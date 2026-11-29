# 01 调整赛事播报分类和优先级

门禁一已确认。前置任务无。基线为主分支 27b5931。

## 功能清单

- 逐项归类现有 345 个播报类别。增加“战术解说事件”作为二档，并为后续模型结果保留同一播放入口。
- 进球、射门、扑救、射门结果、关键判罚及必须及时播的比赛节点进入一档。拦截、过人、技巧和铲断等原流式动作进入三档。
- 同场精彩动作和普通动作复用固定录音。已有比分、开场、补时与终场的事实和本地播报继续正确。

## 现状

- 播报由 `MatchCommentary.cs`（场景、队列和打断判定）选择，再交给 `Plugin.cs`（游戏读取和播放器接入）。原优先级部分用有没有流式台词来判断，过人和拦截也可能被列为重点。
- 已有记录类别、同回合合并、进球复核、时效、回看、同音色选音、防重复和缺音处理。进球、扑救、撞柱等已有固定录音位置，按真实可用库存验收缺音。
- 旧流式总开关同时影响进球庆祝、射门等待、补时和带名赛前介绍；直接关闭会带来额外变化。

## 技术细节

1. 在现有 `MatchCommentary.Observe`（比赛事件进入选播的入口）和排队优先级中使用明确的三档。逐场景移出旧流式动作，沿用现有录音库、`Plugin.Play`（本地播放入口）及有效性判定。只有后续模型战术评论走赛中流式。
2. 重点镜头抢占前仍确认新句可播、来得及且有实际新信息。射门、扑救、独立补射区分同一回合与新动作。选不到合适录音时按现有缺音和回退处理，不能让空候选截断可播旧句。
3. 被降档的原流式动作接到现有日常分组。档位与原间隔分组是两件事；对这些迁移做最小接线，其余原有间隔分组继续按原规则。票 02 调数值。
4. 通过现有比赛事件回放、固定录音可用性替身和实播日志验证，不另建队列。赛前、补时或回放的原有准确台词从已有规则选取。

## 产品设计细节

- 一档优先讲现在必须听到的事实。确认进球、改判、关键结果和已开始的点球大战等先于分析。普通黄牌、一般越位、换人事实、未形成射门的危险进攻和定位球归三档。
- 二档在比赛空档讲分析。三档使用原有固定录音和重复控制。高档可接管低档，同档只有新句能说明更新的事实并跟得上画面才接管。
- 普通事实可让相关旧句失效，例如越位使先前进攻过时，其自身不会因这项行为升级成一档。未识别的游戏原始消息记录待核对，先不播。

## 产品规格

- [ ] 现有 345 个类别有且只有一个档位。下方清单含各阶段和代码类别，新增战术评论属于二档。
- [ ] 对同一批镜头，进球、射门、扑救、撞柱、复核与终场准确且能及时播。覆盖普通动作让位、同档接管、重要录音缺失不误停、同一回合不反复、补射仍可播。
- [ ] 旧拦截、过人、技巧、铲断改用普通固定播报，并实际受到原有日常间隔控制；精彩和普通的赛中流式请求均为零。
- [ ] 回归赛前介绍、普通开球、半场、补时、加时、点球大战、回放和终场。固定录音不足时用现有回退，并列出仍需试听核对的位置。

## 实机检查记录

- 瓦伦西亚对巴塞罗那的测试副本播完了固定开球、射门、扑救、进球和进球庆祝；拦截和解围使用普通固定录音。另一次实机中，进球接管了紧邻的头球射门录音。战术额度用完后，进球和普通解围仍能播完。
- 其余事件与比赛节点继续用自建事件检查覆盖，真实比赛只记录本场实际发生并观察到的情况。

## 附录 · 三档播报与比赛时段清单

按主分支 `27b5931` 的播放器内部类别逐项对照。下面覆盖现有 345 个已定义的播报类别。一个类别可以承接多种游戏原始消息。新出现、尚未认出的原始消息只记录待核对，避免未经确认就开口。

| 优先级 | 大类 | 数量 | 播报边界 |
| --- | --- | ---: | --- |
| 一 | 进球、比分和进球回看 | 57 | 已确认进球和比分变化优先。进球角度、庆祝、回放、总比分说明只保留仍有价值的一句，不能重复盖过直播。 |
| 一 | 射门、扑救和射门结果 | 27 | 门将没收普通来球、出击摘传中归三档。脱手、失误、门线解围按本组播报时须与射门或直接得分结果有关。 |
| 一 | 视频复核、改判、红牌和点球 | 42 | 红牌包含确认的第二黄导致罚下。普通黄牌、一般越位归三档。撤销进球或点球的确认结果接替先前信息。 |
| 一 | 比赛阶段、补时和终场 | 38 | 这些属于必须及时说清的比赛节点，排在一档的关键事实里。赛前介绍归三档；进球后的普通重新开球归三档。 |
| 二 | 现有固定走势和阶段点评 | 16 | 现有录音按实际语义分在二档。新战术评论由模型综合整场数据自由分析，下面这些旧类别不参与选题。模型认为当前无内容可讲时留白。 |
| 三 | 赛前阵容、赛事介绍、天气、近况 | 31 | 主赛前介绍只在开球前选播，同一场最多一次。次要介绍、天气和近况可省略，跟不上开球就跳过。 |
| 三 | 一般重新开球和人事变化 | 30 | 事实本身归三档。阵型、换人发生后的战术影响由模型判断，作为另一条二档评论。严重伤情若已有明确关键比赛中断信息，现阶段仍按现有安全停播规则处理。 |
| 三 | 普通判罚和各类定位球 | 42 | 角球开出、危险任意球、尾声定位球本身仍为三档，产生射门、点球或红牌时按对应的一档事实。一般越位虽可立即使旧句失效，播越位本身仍按三档。 |
| 三 | 传带、进攻铺垫、争抢和防守动作 | 62 | 包含普通拦截、关键拦截的旧录音名称、过人和铲断。直塞、传中、单刀形成和绕过门将尚未射门时也归三档。 |

新增加的模型战术评论归二档。它从全部已核实的本场数据自由形成一句，不需要匹配上表已有类别。

## 播放时段

| 时段或状态 | 一档 | 二档 | 三档 |
| --- | --- | --- | --- |
| 赛前与阵容页 | 等开球信号 | 不发战术请求 | 介绍比赛、球队、场地、天气、近况；与开球撞上时让开 |
| 开球、下半场开球、加时开球 | 固定开球或阶段句 | 旧阶段候选失效，数据足够再分析 | 普通动作在直播恢复后参加选播 |
| 常规上下半场及伤停补时 | 进球、射门、扑救、关键判罚；补时播已确认的分钟数 | 实时空档插播；尾声可用仍有效的分析 | 沿用原有日常和走势间隔及各自分组，普通回合按原时效播 |
| 中场、90 分钟结束需加时、加时中场 | 先报阶段或比分；需要加时先说加时 | 阶段数据确认后可分析一句；下一阶段开球前有效 | 换人等事实仍按其时效，普通动作旧句清理 |
| 加时比赛中 | 和常规比赛相同 | 保留空档分析，沿用同一场额度 | 和常规比赛相同 |
| 点球大战 | 点球、关键轮次和结果用固定录音 | 暂停分析与新请求 | 暂停普通口播 |
| 终场、结果确定、颁奖 | 先报结果或夺冠事实，必要时颁奖接管 | 有新结论且退出前有空档才播 | 不补旧动作 |
| 视频复核和关键判罚等待 | 播已确认的判罚状态；结论接替待核实说法 | 等结论后重查比分与候选 | 受复核影响的旧句失效 |
| 正常回看、暂停、快进、时间跳转 | 回看只放符合现有条件的固定回看句；直播恢复时重新判断 | 不开新请求，过时内容清空 | 不补过期动作，恢复时重新选 |

同档接管必须带来新事实、能跟上当前画面、并且新句现在可以开口。进球改判和射门结果有直接联系时，结论优先。普通消息即使能让上一句过时，也不因此自动升档。

## 现有类别逐项对照

下列为程序里的类别名，用于开发与验证。中文含义按所在组查看。

### 一档 · 进球、比分和进球回看（57 项）

- `Goal`、`GoalReplay`、`ShotGoalSequence`、`OwnGoal`、`HeaderGoal`、`LongRangeGoal`、`VolleyGoal`
- `SoloRunGoal`、`VolleyGoalReplay`、`SoloRunGoalReplay`、`CounterAttackGoal`、`OwnGoalReplay`、`HeaderGoalReplay`、`LongRangeGoalReplay`
- `CounterAttackGoalReplay`、`EarlyGoalReplay`、`EqualiserGoalReplay`、`LateGoalReplay`、`LateComebackGoalReplay`、`LateComfortableGoalReplay`、`WinningGoalReplay`
- `QuickGoalsReplay`、`SecondGoalReplay`、`LandmarkGoalReplay`、`GreatTeamGoalReplay`、`GreatAssistReplay`、`GreatMoveReplay`、`GoalCelebration`
- `CrossGoal`、`ReboundGoal`、`ThroughBallGoal`、`LongPassGoal`、`CrossGoalReplay`、`ReboundGoalReplay`、`ThroughBallGoalReplay`
- `LongPassGoalReplay`、`FirstHalfTwoGoalLead`、`FirstHalfCommandingLead`、`NamedScoreline`、`AggregateGoalContext`、`EarlyGoalContext`、`FirstHalfGoalContext`
- `SecondHalfGoalContext`、`LateGoalContext`、`GoAheadGoal`、`GoalPullsOneBack`、`LateGameOutOfReach`、`AddingInsultToInjury`、`QuickEqualiser`
- `EarlyEqualiser`、`MidFirstHalfEqualiser`、`FirstHalfEqualiser`、`SecondHalfEqualiser`、`LateEqualiser`、`LateTwoGoalLeadReplay`、`HatTrickReplay`
- `FirstGoalForClubReplay`

### 一档 · 射门、扑救和射门结果（27 项）

- `Shot`、`HeldSave`、`TippedSave`、`Woodwork`、`GoalLineClearance`、`ShotMissSequence`、`ShotJustWide`
- `ShotJustOver`、`WaywardShot`、`SideNetting`、`BlockedShot`、`ShotBlockedSequence`、`ParriedSave`、`GreatSave`
- `VolleyShot`、`HalfVolleyShot`、`ShotSaved`、`ShotSaveSequence`、`KeeperSpill`、`DifficultSave`、`DeflectedShot`
- `GoalkeeperError`、`MissedChance`、`HeaderShot`、`LongRangeShot`、`BigMiss`、`LateBigMiss`

### 一档 · 视频复核、改判、红牌和点球（42 项）

- `VarGoalReplay`、`PenaltyAwarded`、`PenaltyTaken`、`Penalty`、`PenaltyBreakDeadlock`、`PenaltyTakeLead`、`PenaltyEqualiser`
- `PenaltyPullsOneBack`、`PenaltyExtendLead`、`PenaltySave`、`PenaltyMissWoodwork`、`PenaltyGoal`、`PenaltyGoalReplay`、`PenaltyAppeal`
- `ShootoutIntroduction`、`ShootoutFirstKick`、`ShootoutKick`、`ShootoutMustScoreKick`、`ShootoutDecidingKick`、`ShootoutSuddenDeath`、`ShootoutScored`
- `ShootoutMissed`、`ShootoutWon`、`ShootoutLost`、`ShootoutFirstMiss`、`ShootoutFirstAdvantage`、`ShootoutLevel`、`ShootoutMatchPoint`
- `ShootoutReprieve`、`ShootoutAdvances`、`ShootoutTournamentWon`、`VarPreReview`、`VarGoalConfirmed`、`VarGoalOverturnedOffside`、`VarReview`
- `VarPenaltyReview`、`VarPenaltyConfirmed`、`RedCard`、`RefereeRedAfterWarning`、`IllegalGoal`、`DisallowedGoal`、`PostGoalVarReview`

### 一档 · 比赛阶段、补时和终场（38 项）

- `Kickoff`、`SecondHalfRestartLevel`、`SecondHalfRestartOneGoal`、`SecondHalfRestartComfortableLead`、`ExtraTimeStart`、`ExtraTimeInterval`、`ExtraTimeSecondHalf`
- `HalfTimeScoreless`、`HalfTimeLevel`、`HalfTimeOneGoalLead`、`HalfTimeComfortableLead`、`AddedTimeLevel`、`AddedTimeOneGoal`、`AddedTimeComfortable`
- `FullTimeLevel`、`FullTimeHomeOneGoalWin`、`FullTimeAwayOneGoalWin`、`FullTimeHomeComfortableWin`、`FullTimeAwayComfortableWin`、`FullTimeSignoff`、`FullTimeChampionsLeagueSignoff`
- `FullTimeChampionsLeagueLevel`、`FullTimePremierLeagueSignoff`、`FullTimeEuropaLeagueSignoff`、`FullTimeConferenceLeagueSignoff`、`FullTimeInternationalSignoff`、`FullTimeLaLigaSignoff`、`FullTimeBundesligaSignoff`
- `FullTimeSerieASignoff`、`FullTimeLigue1Signoff`、`FullTimeMlsSignoff`、`FullTimeCupSignoff`、`FullTimePremierLeagueLevel`、`FullTimeCupLevel`、`FullTimeLeagueLevel`
- `TrophyLift`、`AggregateHalfTime`、`AggregateFullTime`

### 二档 · 现有固定走势和阶段点评（16 项）

- `QuietSpell`、`ChasingEqualiser`、`SustainedPressure`、`OpenMatch`、`EndToEnd`、`RepeatedChances`、`ProtectingLead`
- `LateSiege`、`ResponseAfterConceding`、`MomentumShift`、`SittingBack`、`SlowTempo`、`BrilliantFirstHalfHome`、`BrilliantFirstHalfAway`
- `BrilliantSecondHalfHome`、`BrilliantSecondHalfAway`

### 三档 · 赛前阵容、赛事介绍、天气、近况（31 项）

- `WeatherWaterlogged`、`WeatherSnow`、`WeatherMuddy`、`WeatherIcy`、`WeatherWindy`、`WeatherWet`、`MatchIntroduction`
- `LeagueIntroduction`、`CupIntroduction`、`FriendlyIntroduction`、`WorldCupIntroduction`、`ClubWorldCupIntroduction`、`InternationalIntroduction`、`ChampionsLeagueIntroduction`
- `EuropaLeagueIntroduction`、`DynamicIntroductionFlavour`、`ConferenceLeagueIntroduction`、`PremierLeagueIntroduction`、`LaLigaIntroduction`、`BundesligaIntroduction`、`Bundesliga2Introduction`
- `SerieAIntroduction`、`Ligue1Introduction`、`EredivisieIntroduction`、`PrimeiraLigaIntroduction`、`MlsIntroduction`、`CommunityShieldIntroduction`、`TestimonialIntroduction`
- `RecentForm`、`NamedFixtureIntroduction`、`AggregateIntroduction`

### 三档 · 一般重新开球和人事变化（30 项）

- `RestartLevel`、`RestartOneNil`、`RestartTwoNil`、`RestartTwoOne`、`RestartWithLead`、`RestartComfortableLead`、`DelayedRestart`
- `Substitution`、`SubstitutionPreparation`、`HalfTimeSubstitution`、`EarlySubstitution`、`DoubleSubstitution`、`TripleSubstitution`、`LateSubstitutionProtecting`
- `LateSubstitutionChasing`、`Injury`、`OnFieldTreatment`、`InjuryRestart`、`InjurySubstitution`、`FairPlayReturn`、`FormationChange`
- `FormationChangeChasing`、`FormationChangeProtecting`、`FormationChangeLevel`、`TouchlineEncouragement`、`TouchlineShowSomePassion`、`TouchlineBerateHome`、`TouchlineBerateAway`
- `HomeFansLeavingEarly`、`AggregateRestart`

### 三档 · 普通判罚和各类定位球（42 项）

- `Foul`、`DangerousFreeKick`、`Advantage`、`AdvantageBroughtBack`、`GoalKickAfterMiss`、`RefereeCallsPlayerOver`、`RefereeVerbalWarning`
- `OffsideFlag`、`CloseOffside`、`YellowCard`、`TripFoul`、`ShirtPullFoul`、`TwoFootedFoul`、`SlidingTackleFoul`
- `HandballFoul`、`HighFootFoul`、`PushFoul`、`ObstructionFoul`、`FoulFreeKickSequence`、`RefereeYellowAfterWarning`、`CornerAwarded`
- `CornerTaken`、`CornerAfterDefence`、`FirstHalfLateCorner`、`LateCornerEqualiser`、`LateCornerTakeLead`、`ThrowInAwarded`、`ThrowInTaken`
- `GoalKickAwarded`、`GoalKickTaken`、`FreeKickAwarded`、`FreeKickTaken`、`LateFreeKick`、`LateDangerousFreeKick`、`PersistentFoulingCard`
- `DissentCard`、`SimulationCard`、`RefereeCardsInPocket`、`OffsideReplay`、`PassRunsOutForGoalKick`、`PassRunsOutForThrowIn`、`ThrowAfterDefence`

### 三档 · 传带、进攻铺垫、争抢和防守动作（62 项）

- `ShortPass`、`MediumPass`、`LeftPass`、`RightPass`、`ForwardPass`、`BackwardPass`、`FirstTimePass`
- `PassDownLine`、`OneTwoPass`、`KeeperClaim`、`Clearance`、`CrossDefended`、`OneOnOneChance`、`LongBallChase`
- `GoalkeeperClearance`、`GoalkeeperDistribution`、`HeadedClearance`、`LooseBallRecovery`、`Interception`、`PassInterceptedSequence`、`Cross`
- `HeaderPass`、`HeaderBackToKeeper`、`PassBackToKeeper`、`AttackingPressure`、`HalfControl`、`LongPass`、`CentralPass`
- `ThroughBall`、`GreatFirstTouch`、`LostControl`、`PoorPass`、`ChestControl`、`ClaimAfterCross`、`AttackingMoveStopped`
- `LooseBall`、`PoorGoalKick`、`KeeperBlamesDefence`、`ImportantChallenge`、`CutsInside`、`ReachesByline`、`RoundsKeeper`
- `GoalkeeperJoinsAttack`、`CornerFlagManagement`、`PassingSequence`、`FirstTimeCross`、`HighCrossLeft`、`HighCrossRight`、`LowCrossLeft`
- `LowCrossRight`、`ClearanceAfterInterception`、`DangerousAttack`、`CounterAttack`、`WaitOnBall`、`WaitUnderPressure`、`Tackle`
- `RunStopped`、`Run`、`RunAtPace`、`Dribble`、`FindsAGap`、`Possession`

## 覆盖检查

现有目录已按名称逐项比对，共 345 项，重复 0 项，漏分 0 项。当前只核对了代码里已经定义的播报类别。开发验收时加一项覆盖检查，确保新增类别有明确归属。

旧实时配音用途一并对照：扑救、撞柱、进球和补时迁入一档固定播报；过人、技巧、拦截、铲断迁入三档固定播报；赛前介绍迁入三档固定播报。新战术实时配音只归二档。
