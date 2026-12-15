using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal enum MatchMode { Idle, Highlights, Replay }
internal enum CommentaryScene
{
    Kickoff,
    RestartLevel, RestartOneNil, RestartTwoNil, RestartTwoOne, RestartWithLead, RestartComfortableLead,
    SecondHalfRestartLevel, SecondHalfRestartOneGoal, SecondHalfRestartComfortableLead,
    ShortPass, MediumPass, LeftPass, RightPass, ForwardPass, BackwardPass, FirstTimePass, PassDownLine, OneTwoPass,
    Shot, HeldSave, TippedSave, KeeperClaim, Clearance, CrossDefended, Goal, GoalReplay, Foul,
    ShotGoalSequence, OwnGoal, HeaderGoal, LongRangeGoal, Woodwork, GoalLineClearance,
    ShotMissSequence, ShotJustWide, ShotJustOver, WaywardShot, SideNetting,
    BlockedShot, ShotBlockedSequence, ParriedSave,
    GreatSave, VolleyShot, HalfVolleyShot, VolleyGoal, SoloRunGoal, VolleyGoalReplay, SoloRunGoalReplay,
    ShotSaved, ShotSaveSequence, KeeperSpill, DifficultSave, DeflectedShot, GoalkeeperError, MissedChance,
    CounterAttackGoal, OneOnOneChance, LongBallChase, DangerousFreeKick, GoalkeeperClearance, GoalkeeperDistribution,
    HeadedClearance, LooseBallRecovery, Interception, PassInterceptedSequence,
    OwnGoalReplay, HeaderGoalReplay, LongRangeGoalReplay, CounterAttackGoalReplay,
    VarGoalReplay,
    EarlyGoalReplay, EqualiserGoalReplay, LateGoalReplay, LateComebackGoalReplay, LateComfortableGoalReplay,
    LateTwoGoalLeadReplay,
    HatTrickReplay, WinningGoalReplay, QuickGoalsReplay, SecondGoalReplay, FirstGoalForClubReplay, LandmarkGoalReplay,
    GreatTeamGoalReplay, GreatAssistReplay, GreatMoveReplay,
    GoalCelebration,
    Cross, HeaderPass, HeaderBackToKeeper, PassBackToKeeper, AttackingPressure, HalfControl,
    LongPass, CentralPass, ThroughBall, GreatFirstTouch, LostControl, PoorPass, ChestControl,
    CrossGoal, ReboundGoal, ThroughBallGoal, LongPassGoal, CrossGoalReplay, ReboundGoalReplay, ThroughBallGoalReplay, LongPassGoalReplay,
    ClaimAfterCross, AttackingMoveStopped,
    LooseBall, PoorGoalKick, KeeperBlamesDefence, ImportantChallenge, CutsInside, ReachesByline, RoundsKeeper, GoalkeeperJoinsAttack,
    CornerFlagManagement,
    PassingSequence,
    QuietSpell, ChasingEqualiser,
    SustainedPressure, OpenMatch, EndToEnd, RepeatedChances, ProtectingLead, LateSiege, ResponseAfterConceding,
    WeatherWaterlogged, WeatherSnow, WeatherMuddy, WeatherIcy, WeatherWindy, WeatherWet,
    MomentumShift, SittingBack, SlowTempo, DelayedRestart,
    HeaderShot, LongRangeShot, FirstTimeCross, HighCrossLeft, HighCrossRight, LowCrossLeft, LowCrossRight,
    Advantage, AdvantageBroughtBack, GoalKickAfterMiss, ClearanceAfterInterception,
    RefereeCallsPlayerOver, RefereeVerbalWarning,
    Substitution, SubstitutionPreparation, HalfTimeSubstitution, EarlySubstitution, DoubleSubstitution,
    TripleSubstitution, LateSubstitutionProtecting, LateSubstitutionChasing,
    OffsideFlag, CloseOffside, YellowCard, TripFoul, ShirtPullFoul, TwoFootedFoul, SlidingTackleFoul,
    HandballFoul, HighFootFoul, PushFoul, ObstructionFoul,
    FoulFreeKickSequence, PenaltyAwarded,
    PenaltyTaken, Penalty, PenaltyBreakDeadlock, PenaltyTakeLead, PenaltyEqualiser, PenaltyPullsOneBack, PenaltyExtendLead,
    PenaltySave, PenaltyMissWoodwork,
    PenaltyGoal, PenaltyGoalReplay, PenaltyAppeal,
    ExtraTimeStart, ExtraTimeInterval, ExtraTimeSecondHalf,
    ShootoutIntroduction, ShootoutFirstKick, ShootoutKick, ShootoutMustScoreKick, ShootoutDecidingKick,
    ShootoutSuddenDeath, ShootoutScored, ShootoutMissed, ShootoutWon, ShootoutLost, ShootoutFirstMiss,
    ShootoutFirstAdvantage, ShootoutLevel, ShootoutMatchPoint, ShootoutReprieve, ShootoutAdvances, ShootoutTournamentWon,
    RefereeYellowAfterWarning,
    CornerAwarded, CornerTaken, CornerAfterDefence, FirstHalfLateCorner, LateCornerEqualiser, LateCornerTakeLead,
    ThrowInAwarded, ThrowInTaken, GoalKickAwarded, GoalKickTaken,
    FreeKickAwarded, FreeKickTaken, LateFreeKick, LateDangerousFreeKick,
    DangerousAttack, CounterAttack, WaitOnBall, WaitUnderPressure, Tackle, RunStopped, Run, RunAtPace, Dribble, FindsAGap,
    VarPreReview, PostGoalVarReview, VarGoalConfirmed, VarGoalOverturnedOffside,
    VarReview, VarPenaltyReview, VarPenaltyConfirmed,
    HalfTimeScoreless, HalfTimeLevel, HalfTimeOneGoalLead, HalfTimeComfortableLead,
    AddedTimeLevel, AddedTimeOneGoal, AddedTimeComfortable,
    FullTimeLevel, FullTimeHomeOneGoalWin, FullTimeAwayOneGoalWin,
    FullTimeHomeComfortableWin, FullTimeAwayComfortableWin,
    FullTimeSignoff,
    FullTimeChampionsLeagueSignoff, FullTimeChampionsLeagueLevel, FirstHalfTwoGoalLead, FirstHalfCommandingLead,
    FullTimePremierLeagueSignoff, FullTimeEuropaLeagueSignoff, FullTimeConferenceLeagueSignoff, FullTimeInternationalSignoff,
    FullTimeLaLigaSignoff, FullTimeBundesligaSignoff, FullTimeSerieASignoff, FullTimeLigue1Signoff, FullTimeMlsSignoff,
    FullTimeCupSignoff, FullTimePremierLeagueLevel, FullTimeCupLevel, FullTimeLeagueLevel,
    MatchIntroduction, LeagueIntroduction, CupIntroduction, FriendlyIntroduction, WorldCupIntroduction,
    ClubWorldCupIntroduction, InternationalIntroduction, ChampionsLeagueIntroduction, EuropaLeagueIntroduction,
    DynamicIntroductionFlavour,
    ConferenceLeagueIntroduction, PremierLeagueIntroduction, LaLigaIntroduction, BundesligaIntroduction,
    Bundesliga2Introduction, SerieAIntroduction, Ligue1Introduction, EredivisieIntroduction,
    PrimeiraLigaIntroduction, MlsIntroduction, CommunityShieldIntroduction, TestimonialIntroduction,
    TrophyLift,
    Injury, OnFieldTreatment, InjuryRestart, InjurySubstitution, FairPlayReturn,
    FormationChange, FormationChangeChasing, FormationChangeProtecting, FormationChangeLevel,
    TouchlineEncouragement, TouchlineShowSomePassion, TouchlineBerateHome, TouchlineBerateAway, Possession,
    RedCard, RefereeRedAfterWarning, PersistentFoulingCard, DissentCard, SimulationCard, RefereeCardsInPocket, OffsideReplay,
    PassRunsOutForGoalKick, PassRunsOutForThrowIn, ThrowAfterDefence,
    BrilliantFirstHalfHome, BrilliantFirstHalfAway, BrilliantSecondHalfHome, BrilliantSecondHalfAway, HomeFansLeavingEarly,
    BigMiss, LateBigMiss,
    IllegalGoal, DisallowedGoal,
    RecentForm,
    NamedFixtureIntroduction, NamedScoreline,
    AggregateIntroduction, AggregateHalfTime, AggregateFullTime, AggregateRestart, AggregateGoalContext,
    EarlyGoalContext, FirstHalfGoalContext, SecondHalfGoalContext, LateGoalContext, GoAheadGoal,
    GoalPullsOneBack, LateGameOutOfReach, AddingInsultToInjury, QuickEqualiser, EarlyEqualiser,
    MidFirstHalfEqualiser, FirstHalfEqualiser, SecondHalfEqualiser, LateEqualiser,
    TacticalAnalysis,
}

internal enum VideoReviewEvent
{
    None, Consultation, GoalQuestion, OffsideQuestion, GoalAllowed, OffsideConfirmed, PenaltyQuestion, PenaltyAwarded, NoPenalty,
}

internal readonly struct MatchSignal
{
    internal int Index { get; }
    internal int Clock { get; }
    internal string Code { get; }
    internal string DisplayText { get; }
    internal string Team { get; init; }
    internal int[] RulingPlayers { get; init; } = null;
    internal bool NativePenaltyContext { get; }
    internal bool NativeSendingOff { get; }
    internal bool NativeFreeKickTaken { get; }
    internal bool NativeCornerTaken { get; }
    internal bool NativeAnyGoal { get; }
    internal string PlayerText { get; init; }
    internal int PlayerId { get; init; }
    internal MatchPlayer[] IncomingPlayers { get; init; }
    internal int[] SubstitutionIds { get; init; } = null;

    internal static (string Display, string All) JoinDisplayParts(string[] parts)
    {
        var all = string.Join(" ", parts);
        return (parts.Length <= 8 ? all : string.Join(" ", parts, 0, 8), all);
    }

    internal static bool IsKickoff(string code) => code is "EventKickOff" or "EventTitleClashKickOff" or
        "EventPromotionClashKickoff" or "EventRelegationClashKickoff";

    internal static bool IsOpeningKickoff(string code, int clock) =>
        clock is >= 0 and <= 60 && (code == "EventStartMatch" || IsKickoff(code));

    internal static bool NeedsDisplayText(string code) => IsKickoff(code) || code == "EventWait" ||
        code.StartsWith("EventTimeAddedOn", StringComparison.Ordinal) || NeedsSaveDescription(code) || IsConfirmedSubstitution(code);

    internal static bool IsUnheldSave(string code) => code.EndsWith("SaveNotHeld", StringComparison.Ordinal);

    internal static bool IsSave(string code) => code.Contains("Save", StringComparison.Ordinal) ||
        code.Contains("GoalkeeperTipped", StringComparison.Ordinal) || code.Contains("GoalkeeperHeld", StringComparison.Ordinal) ||
        code.Contains("GoalkeeperParry", StringComparison.Ordinal) || code.Contains("GoalkeeperBlock", StringComparison.Ordinal);

    internal static bool IsLiveSave(string code) => code.StartsWith("EventGreatSave", StringComparison.Ordinal) ||
        code == "EventGoodSaveTippedWide";

    internal static bool NeedsSaveDescription(string code) => IsSave(code) || code is
        "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or "EventBlockShot" or "EventBlockShotHeader";

    internal static bool ShouldRead(MatchMode mode, string code, int clock, bool boundaryGoal) =>
        mode == MatchMode.Highlights || mode == MatchMode.Idle && (IsOpeningKickoff(code, clock) || IsConfirmedSubstitution(code)) ||
        IsFinalResult(code) || IsShootoutEvent(code) || boundaryGoal || IsGoalVerdictOrReview(code) ||
        IsHalftimeResult(code) || code == "EventHalfTimeExtraTime";

    internal static bool IsFinalResult(string code) => code is "EventFinalWhistle" or "EventThrillingMatch" or "EventEndOfNinetyMinutes" ||
        code.Contains("FullTime", StringComparison.Ordinal) || code.StartsWith("EventTeamHadBetterOfMatch", StringComparison.Ordinal);

    internal static bool IsHalftimeResult(string code) => code != "EventHalfTimeExtraTime" &&
        (code.StartsWith("EventHalfTime", StringComparison.Ordinal) || code == "EventDismalHalf" ||
         code.StartsWith("EventTeamNotExpectingToWinDoing", StringComparison.Ordinal) && code.EndsWith("HalfTime", StringComparison.Ordinal));

    internal static bool IsConfirmedSubstitution(string code) => code is "EventSubstitution" or "EventReplacingInjuredPlayer" or
        "EventSubstitutionAtHalfTime" or "EventDoubleSubstitution" or "EventTripleSubstitution" or
        "EventDoubleSubstitutionAtHalfTime" or "EventTripleSubstitutionAtHalfTime";

    internal static bool IsSubstitution(string code) => code.Contains("Substitution", StringComparison.Ordinal) ||
        code.Contains("Substitute", StringComparison.Ordinal);

    internal static bool IsPass(string code) => code.StartsWith("EventPass", StringComparison.Ordinal) ||
        code.StartsWith("EventHeadedPass", StringComparison.Ordinal) ||
        code is "EventOneTwoPass" or "EventHeaderPass" or "EventKnockdownHeader";

    internal static bool IsPenaltyTaken(string code) => code is "EventTakePenalty" or "EventTakePenaltyForHattrick";

    internal static bool IsGoalVerdictOrReview(string code) => code is "EventGoalDisallowed" or "EventIllegalGoalScored" or
        "EventScoredIllegalPenalty" || ReviewEvent(code) != VideoReviewEvent.None || IsGoalLineNoGoal(code);

    internal static VideoReviewEvent ReviewEvent(string code) => code switch
    {
        "EventVarDecisionRefIsConsultingWithTheVar" => VideoReviewEvent.Consultation,
        "EventVarPreDecisionWasItAGoal" => VideoReviewEvent.GoalQuestion,
        "EventVarPreDecisionWasItOffside" => VideoReviewEvent.OffsideQuestion,
        "EventVarResultRefIsGoal" => VideoReviewEvent.GoalAllowed,
        "EventVarResultRefIsNotGoalOffside" => VideoReviewEvent.OffsideConfirmed,
        "EventVarPreDecisionWasFoulInTheBox" => VideoReviewEvent.PenaltyQuestion,
        "EventVarResultRefIsPenalty" => VideoReviewEvent.PenaltyAwarded,
        "EventVarResultFoulNotInTheBox" => VideoReviewEvent.NoPenalty,
        _ => VideoReviewEvent.None,
    };

    internal static bool IsGoalLineNoGoal(string code) => code == "EventHawkeyeProvesItDidNotCrossLine";

    internal static bool IsPenaltySave(string code) => code is "EventSavesPenalty" or "EventSavedPenaltyChipped" or
        "EventSavedPenaltyPlaced" or "EventSavedPenaltyBlasted";

    internal static bool IsPenaltyMiss(string code) => code.StartsWith("EventMissedPenalty", StringComparison.Ordinal);

    internal static bool IsShootoutEvent(string code) => IsPenaltyTaken(code) || IsPenaltySave(code) || code is
        "EventAnnouncePenalties" or "EventWinTheShootout" or "EventWonCompetition" or "EventNeedsToScore" or "EventScoreToWin" or
        "EventShootoutScored" or "EventShootoutScoredComment" or "EventMissedInShootout" or "EventSilentMissedIn35YardShootout";

    internal MatchSignal(int index, int clock, string code, string displayText = "", string team = "",
        bool nativePenaltyContext = false, bool nativeSendingOff = false,
        bool nativeFreeKickTaken = false, bool nativeCornerTaken = false, bool nativeAnyGoal = false, string playerText = "", MatchPlayer[] incomingPlayers = null, int playerId = 0)
    {
        Index = index;
        Clock = clock;
        Code = code;
        DisplayText = displayText;
        Team = team;
        NativePenaltyContext = nativePenaltyContext;
        NativeSendingOff = nativeSendingOff;
        NativeFreeKickTaken = nativeFreeKickTaken;
        NativeCornerTaken = nativeCornerTaken;
        NativeAnyGoal = nativeAnyGoal;
        PlayerText = playerText;
        PlayerId = playerId;
        IncomingPlayers = incomingPlayers ?? Array.Empty<MatchPlayer>();
    }
}

internal readonly record struct LeagueFixture(int TeamId, int CompetitionId, int DivisionId, int Season, long MatchId, bool UserIsHome);

internal sealed class MatchSnapshot
{
    internal int Clock { get; }
    internal int HomeGoals { get; }
    internal int AwayGoals { get; }
    internal MatchMode Mode { get; }
    internal IReadOnlyList<MatchSignal> Signals { get; private set; }

    internal void ConfirmIncoming(int index, MatchPlayer[] incoming)
    {
        var signals = Signals.ToArray();
        signals[index] = signals[index] with
        {
            IncomingPlayers = incoming,
            PlayerId = incoming.Length == 1 ? incoming[0].Id : 0,
            PlayerText = incoming.Length == 1 ? incoming[0].Name : null,
        };
        Signals = signals;
    }
    internal string Competition { get; }
    internal bool FastForwarding { get; init; }
    internal OpeningStage Stage { get; init; }
    // Old replays only recorded the UI flag. New recordings retain the actual game stage.
    private readonly bool legacyLineup;
    internal bool LineupVisible => OpeningStages.AllowsSpeech(Stage) || Stage == OpeningStage.Unknown && legacyLineup;
    internal bool PreparingLineup { get; init; }
    internal bool BeforeOpening => Stage != OpeningStage.Live && (PreparingLineup || LineupVisible) && Clock == 0 && HomeGoals == 0 &&
        AwayGoals == 0 && Mode == MatchMode.Idle && !AtFullTime &&
        !Signals.Any(signal => MatchSignal.IsOpeningKickoff(signal.Code, signal.Clock));
    internal bool TrophyShowing { get; }
    internal bool AtFullTime { get; init; }
    internal bool AggregatePending { get; init; }
    internal (int Home, int Away)? Aggregate { get; }
    internal (long Match, int Season, long Competition)? Identity { get; init; }
    internal string Weather { get; }
    internal LeagueFixture? League { get; }

    internal bool MatchesCompetition(string marker) => Competition.Contains(marker, StringComparison.OrdinalIgnoreCase);

    internal bool IsChampionsLeague => MatchesCompetition("ChampionsLeague") || MatchesCompetition("EuropeanChampions");

    internal bool IsFinal => MatchesCompetition("Final") && !MatchesCompetition("SemiFinal") &&
        !MatchesCompetition("Semi Final") && !MatchesCompetition("QuarterFinal") && !MatchesCompetition("Quarter Final");

    internal bool IsCup => MatchesCompetition("Cup") || MatchesCompetition("Knockout") || MatchesCompetition("Trophy") ||
        MatchesCompetition("Community Shield");

    internal bool IsDomesticLeague => !IsChampionsLeague && !MatchesCompetition("Cup") && !MatchesCompetition("Knockout") &&
        !MatchesCompetition("Trophy") && (MatchesCompetition("League") || MatchesCompetition("Bundesliga") ||
        MatchesCompetition("SerieA") || MatchesCompetition("Ligue1") || MatchesCompetition("LaLiga"));

    internal MatchSnapshot(int clock, int homeGoals, int awayGoals, MatchMode mode, IReadOnlyList<MatchSignal> signals,
        string competition = "", bool lineupVisible = false, bool trophyShowing = false,
        (int Home, int Away)? aggregate = null, string weather = "", LeagueFixture? league = null)
    {
        Clock = clock;
        HomeGoals = homeGoals;
        AwayGoals = awayGoals;
        Mode = mode;
        Signals = signals;
        Competition = competition;
        legacyLineup = lineupVisible;
        TrophyShowing = trophyShowing;
        Aggregate = aggregate;
        Weather = weather ?? "";
        League = league;
    }
}

internal readonly record struct ReplayEvent(int Index, int Clock, bool Offside = false);

[Flags]
internal enum GoalCoverage
{
    None = 0, Method = 1, BuildUp = 2, Score = 4, Timing = 8, SetPiece = 16, Woodwork = 32, Milestone = 64,
}

internal sealed class CommentaryCue
{
    private static long nextDiagnosticId;
    internal long DiagnosticId { get; init; } = System.Threading.Interlocked.Increment(ref nextDiagnosticId);
    internal Guid? DiagnosticMatch { get; set; }
    internal int? DiagnosticEventIndex { get; init; }
    internal long? ReplacedDiagnosticId { get; set; }
    internal string DiagnosticReference
    {
        get
        {
            var origin = TacticalTopic ?? this;
            var index = origin.DiagnosticEventIndex ?? origin.SignalIndex;
            var incident = index >= 0 ? $"事件 {index}" : ReplayOf is { } replay ? $"回放事件 {replay.Index}" : "事件 未取得";
            var original = TacticalTopic?.DiagnosticId ?? ReplacedDiagnosticId;
            return original == null ? $"候选 {DiagnosticId}，{incident}" : $"候选 {DiagnosticId}，{incident}，原候选 {original}";
        }
    }
    internal int? ReplaySignalIndex
    {
        get
        {
            var origin = TacticalTopic ?? this;
            return origin.DiagnosticEventIndex ?? (origin.SignalIndex >= 0 ? origin.SignalIndex : origin.ReplayOf?.Index);
        }
    }

    internal CommentaryScene Scene { get; }
    internal string Source { get; }
    internal int Clock { get; }
    internal double QueuedAt { get; }
    internal string AudioPosition { get; }
    internal bool ExactPositionOnly { get; }
    internal bool DedicatedMissing { get; set; }
    internal RecordingCatalog Recordings { get; set; }
    internal CommentaryCue PlaybackFallback { get; set; }
    internal CommentaryScene? RecordingScene { get; init; }
    internal HashSet<string> FailedRecordings { get; set; }
    internal LiveLine LiveLine { get; init; }
    internal string DiagnosticText { get; set; }
    internal CommentaryCue TacticalTopic { get; init; }
    internal (string Phase, int Home, int Away)? FollowUpContext { get; set; }
    internal double PlaybackDelay { get; set; }
    internal int SignalIndex { get; init; } = -1;
    internal int ShotGroup { get; init; }
    internal int? ReviewReasonClock { get; init; }
    internal (int Index, int Clock)? ShotAttempt { get; init; }
    internal (int Index, int Clock)? FirstResult { get; init; }
    internal (int Index, int Clock)? ShotKey => ShotAttempt ?? FirstResult;
    internal bool SecondHalfRestart { get; init; }
    internal int? ShootoutKick { get; init; }
    internal ReplayEvent? ReplayOf { get; init; }
    internal string Team { get; init; }
    internal string Player { get; init; }
    internal CalloutActor? Actor { get; init; }
    internal CalloutActor? Shooter { get; init; }
    internal bool ConflictingShooter => Actor is { Role: CalloutRole.Shooter } result &&
        Shooter is { Role: CalloutRole.Shooter } shot &&
        MatchCommentary.ShotSequence.Conflicts(shot.Id, shot.Team, result.Id, result.Team);
    internal int PossessionPhase { get; init; }
    internal int? FirstCoveredPass { get; init; }
    internal (int Clock, int SignalIndex)? ResolvedPass { get; init; }
    internal bool IsPrematch => TacticalContext?.Phase == "赛前";
    internal (string Phase, int Home, int Away, int Clock, long HighlightRevision, int? StatisticsRevision)? TacticalContext { get; init; }

    internal CommentaryCue(CommentaryScene scene, string source, int clock, double queuedAt, string audioPosition = null,
        bool exactPositionOnly = false)
    {
        Scene = scene;
        Source = source;
        Clock = clock;
        QueuedAt = queuedAt;
        AudioPosition = audioPosition;
        ExactPositionOnly = exactPositionOnly;
    }
}

internal readonly struct CommentaryDecision
{
    internal CommentaryCue Next { get; }
    internal bool FadeCurrent { get; }
    internal bool StopCurrent { get; }

    internal CommentaryDecision(CommentaryCue next, bool fadeCurrent = false, bool stopCurrent = false)
    {
        Next = next;
        FadeCurrent = fadeCurrent;
        StopCurrent = stopCurrent;
    }
}

internal sealed class MatchCommentary
{
    private const int QueueCapacity = 6;
    private const double MinimumPlaybackGap = 0.2;
    private const double GoalDetailWait = 0.04;
    private double? lastPlaybackStarted;
    private CommentaryCue lastStartedCue;
    private double? lastBuildUpPlayback;
    private double? lastStateOfPlayPlayback;
    private double? lastTacticalAnalysisPlayback;
    private CommentaryCue lastPlayedMiss;
    private readonly List<CommentaryCue> pending = new();
    private readonly HashSet<(int Index, int Clock, string Code)> seen = new();
    private readonly Dictionary<CommentaryScene, double> lastWeatherCall = new();
    private readonly Dictionary<(int TeamId, int CompetitionId, int DivisionId, int Season), (long MatchId, string Result)> recentLeagueResults = new();
    private readonly Dictionary<CommentaryScene, (int Clock, double ObservedAt)> goalReplayMarkers = new();
    private static readonly CommentaryScene[] GoalMilestones = { CommentaryScene.QuickGoalsReplay, CommentaryScene.SecondGoalReplay,
        CommentaryScene.FirstGoalForClubReplay, CommentaryScene.LandmarkGoalReplay };
    private static readonly CommentaryScene[] GoalBuildUpMarkers = { CommentaryScene.GreatTeamGoalReplay, CommentaryScene.GreatAssistReplay,
        CommentaryScene.GreatMoveReplay };
    private static readonly string[] WeatherQualifiedActions = { "Tackle", "Run", "Pass", "Cross", "Shot", "Save", "Block", "Clear" };
    private readonly Action<CommentaryCue, string> reportSkip;
    private readonly Action<CommentaryCue> reportQueued;
    private readonly Action<CommentaryCue> reportTrendQueued;
    private readonly Action<CommentaryCue, MatchSnapshot, string> reportHighlightQueued;
    private readonly Action<CommentaryCue, MatchSnapshot> reportConfirmedGoal;
    private readonly Action<CommentaryCue> reportMissing;
    private readonly Action<CommentaryCue, bool> reportDedicatedMissing;
    private readonly GoalScoreContext goalContext = new();
    private readonly MatchFlowContext matchFlow = new();
    private readonly PenaltyShootout shootout = new();
    private CommentaryScene? current;
    private (CommentaryScene? Scene, bool FromReplay) previousPlayback;
    private bool currentFromGoalReplay;
    private bool openingClaimed;
    private bool introductionStarted;
    private bool introductionPlayed;
    private string lastScoringTeam;
    private bool trophyStarted;
    private bool trophyWinnerAnnounced;
    private int? lastGoalLineSequenceClock;
    private bool finalWhistleClaimed;
    private MatchMode previousMode;
    private int previousLiveClock;
    private long observedLiveFixture;
    private (long Fixture, int Home, int Away, MatchSignal Whistle)? pendingAggregateWhistle;
    private (int Start, int End, double? ClosedAt) highlight;
    private int? rejectedGoalClock;
    private (int Home, int Away) previousScore;
    private (int Home, int Away)? previousAggregate;
    private (int Home, int Away)? aggregateBeforeGoal;
    private bool hasScoreBaseline;
    private bool scoreIncreasedFromBaseline;
    private bool unmatchedGoalIsMilestone;
    private (int Home, int Away) scoreBeforeGoal;
    private int? unmatchedScoreClock;
    private MatchSignal? unmatchedGoal;
    private (int Index, int Clock)? unmatchedGoalShot;
    private CommentaryScene unmatchedGoalScene;
    private MatchSignal? unmatchedFinish;
    private double firstGoalSignalAt;
    private (MatchSnapshot Frame, double Since)? goalDetailsWait;
    private (CommentaryCue Cue, int Home, int Away)? goalAcrossBoundary;
    private CommentaryCue varOffsideVerdict;
    private bool varOffsideVerdictPlayed;
    private bool penaltyUnderReview;
    private (int Clock, double At)? lastDisallowedPlayback;
    private CommentaryCue readyTactical;
    private CommentaryCue followUpOriginal;
    private (string Kind, string Team, int Clock)? activeSetPiece;
    private (string Kind, string Team)? unmatchedGoalSetPiece;
    private string recentGoalSetPiece;
    private (string Position, string Team, int Clock)? activeWoodwork;
    private (string Position, string Team)? unmatchedGoalWoodwork;
    private string recentGoalWoodwork;
    private CommentaryCue recentGoal;
    private double? recentGoalReviewAt;
    private int recentGoalScorerLead;
    private bool recentGoalTeamKnown;
    private bool recentGoalEqualised;
    private bool goalUnderReview;
    private (CommentaryCue Cue, double DueAt)? deferredGoalVerdict;
    private (int Clock, int ScoreTotal, double ObservedAt, int VerdictIndex)? videoConfirmedGoal;
    private int? recentGoalReviewIndex;
    private readonly HashSet<int> spokenGoalVerdicts = new();
    private (int Clock, int? ReasonClock, bool Resolved, VideoReviewEvent Verdict, int Index)? goalReview;
    private (int Clock, int? ReasonClock, bool Resolved, VideoReviewEvent Verdict, int Index)? penaltyReview;
    private readonly HashSet<(VideoReviewEvent Verdict, int Clock, int Index, int? Separator)> tacticalVerdicts = new();
    private int? lastPenaltyIncidentBreak;
    private (int Clock, int Index)? goalConsultation;
    private const int ReviewWindow = 96;
    private int? lastRunClock;
    private int? lastShotClock;
    private int? lastShotIndex;
    private readonly ShotSequence resultShots = new();
    private readonly Dictionary<Preparation, (int Clock, int Index)> completed = new();
    private (int Index, int Clock, CalloutActor? Taker)? lastPenaltyAttempt;
    private readonly HashSet<(int Index, int Clock)> playedShots = new();
    private readonly HashSet<(int Index, int Clock)> droppedShots = new();
    private (int Clock, int SignalIndex)? lastShotOutcome;
    private int lastOutcomePhase;
    private int? lastHalfTransitionClock;
    private bool halftimeWhistleSeen;
    private int? lastKeyChallengeClock;
    private int? lastCrossClock;
    private int? lastThroughBallClock;
    private int? lastLongPassClock;
    private int? lastLongRangeShotClock;
    private int? lastClearChanceClock;
    private int? lastKeeperReboundClock;
    private int? lastCounterAttackClock;
    private int? lastPaceyRunClock;
    private int? lastBuildUpClock;
    private int? lastMissClock;
    private int? lastInterceptionClock;
    private (CommentaryCue Cue, double At)? lastInterceptionPlayback;
    private (CommentaryCue Cue, double At)? lastDefensivePlayback;
    private (CommentaryCue Cue, double At)? lastDribblePlayback;
    private readonly Dictionary<string, int> forcedOffByTeam = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Clock, string Player)> reportedInjuryReplacementByTeam = new(StringComparer.Ordinal);
    private double? lastFairPlayReturnAt;
    private int? lastPassClock;
    private int lastPassSignalIndex;
    private int? lastPassResolutionClock;
    private int possessionPhase;
    private string possessionTeam;
    private int? lastDefensiveActionClock;
    private int? lastThrowOutClock;
    private int? lastClearForThrowClock;
    private int? lastThrowInTakenClock;
    private int? lastTeamPassClock;
    private int passingPhase;
    private readonly List<(int Clock, int SignalIndex)> passingChain = new();
    private int? lastPassSequenceClock;
    private CommentaryCue lastPlayedPassSequence;
    private int? lastDangerousPositionClock;
    private int? lastOffsideFlagClock;
    private (int Index, int Clock, double At, string Team, int? ShotIndex)? recentOffside;
    private readonly HashSet<ReplayEvent> playedReplays = new();
    private readonly Dictionary<ReplayEvent, GoalCoverage> spokenGoals = new();
    private CommentaryCue pendingVerbalWarning;
    private int confirmedVerbalWarnings;
    private double redCardQuietUntil;
    private int? cornerDeliveryClock;
    private bool secondHalfStarted;
    private int? secondHalfKickoffClock;
    private bool homeFansLeavingClaimed;
    private bool extraTimeStarted;
    private bool waitingForCupContinuation;
    private bool extraTimeIntervalReached;
    private int? extraTimeFirstKickoffClock;
    private int? extraTimeSecondKickoffClock;
    private double? lastHalftimePlayback;
    private CommentaryCue selectedCue;
    private double? refereeCalledPlayerAt;
    private double? penaltyTakenAt;
    private bool tacticsAllowed = true;
    private MatchSnapshot tacticalFrame;
    private int? tacticalIntervalClock;

    internal MatchCommentary(Action<CommentaryCue, string> reportSkip = null,
        Action<CommentaryCue> reportMissing = null, Action<CommentaryCue, bool> reportDedicatedMissing = null,
        Action<CommentaryCue> reportTrendQueued = null, Action<CommentaryCue, MatchSnapshot, string> reportHighlightQueued = null,
        Action<CommentaryCue, MatchSnapshot> reportConfirmedGoal = null, Action<CommentaryCue> reportQueued = null)
    {
        this.reportSkip = reportSkip;
        this.reportQueued = reportQueued;
        this.reportTrendQueued = reportTrendQueued;
        this.reportHighlightQueued = reportHighlightQueued;
        this.reportConfirmedGoal = reportConfirmedGoal;
        this.reportMissing = reportMissing;
        this.reportDedicatedMissing = reportDedicatedMissing;
    }

    internal void ClearRecentForm() => recentLeagueResults.Clear();

    internal bool HasFinished => finalWhistleClaimed || shootout.IsDecided;
    internal bool HasPendingClosing => pending.Any(cue => IsFullTime(cue.Scene) || cue.Scene == CommentaryScene.TrophyLift);
    internal long TacticalHighlightRevision { get; private set; }
    internal string HighlightForDiagnostics => previousMode == MatchMode.Highlights
        ? $"观察到精彩模式，比赛时刻 {highlight.End}，独立镜头编号未取得" : "精彩镜头未取得";

    internal string TacticalPhase(MatchSnapshot frame) =>
        CanPrepareIntroduction(frame) ? "赛前" :
        frame.LineupVisible || frame.Mode == MatchMode.Replay || shootout.Started || goalUnderReview ||
            penaltyUnderReview || unmatchedScoreClock.HasValue && unmatchedGoal != null ? null :
        !HasFinished && frame.Mode == MatchMode.Idle && frame.Clock != tacticalIntervalClock ? null :
        TacticalContentPhase(frame);

    internal bool CanPrepareIntroduction(MatchSnapshot frame) =>
        !openingClaimed && !introductionPlayed && !HasFinished && frame.BeforeOpening &&
        (!introductionStarted || frame.LineupVisible);

    private const int HalfTransitionEnd = 13125;

    internal string TacticalContentPhase(MatchSnapshot frame) =>
        CanPrepareIntroduction(frame) ? "赛前" :
        HasFinished ? "终场" :
        frame.Mode == MatchMode.Idle && frame.Clock == tacticalIntervalClock ? extraTimeStarted ? "加时中场" : "中场" :
        extraTimeStarted ? (extraTimeIntervalReached ? "加时下半场" : "加时上半场") :
        secondHalfStarted ? "下半场" :
        frame.Clock <= 11250 || (openingClaimed && frame.Clock <= HalfTransitionEnd) ? "上半场" : "阶段未确认";

    internal bool TacticalContentApplies(CommentaryCue cue, MatchSnapshot frame, int? statisticsRevision = null) =>
        cue.IsPrematch ? CanPrepareIntroduction(frame) :
        cue.TacticalContext is { } context && !frame.LineupVisible && !shootout.Started &&
        TacticalTopicApplies(cue.TacticalTopic) &&
        (frame.Mode == MatchMode.Replay ||
            context.Home == frame.HomeGoals && context.Away == frame.AwayGoals &&
            context.Phase == TacticalContentPhase(frame) &&
            (cue.TacticalTopic != null || WithinWindow(frame.Clock, context.Clock, TacticalTeamStatistics.MaximumAge)) &&
            (cue.TacticalTopic != null || cue.LiveLine is not { CanDeferAcrossHighlight: false } ||
                !statisticsRevision.HasValue || !context.StatisticsRevision.HasValue || statisticsRevision == context.StatisticsRevision));

    internal bool FollowUpApplies(CommentaryCue original, MatchSnapshot frame) =>
        original.FollowUpContext is { } context && !frame.LineupVisible && !frame.FastForwarding &&
        frame.Mode != MatchMode.Replay && !shootout.Started &&
        context.Home == frame.HomeGoals && context.Away == frame.AwayGoals &&
        context.Phase == TacticalContentPhase(frame) && TacticalTopicApplies(original);

    internal bool TacticalTopicApplies(CommentaryCue source)
    {
        if (source == null)
            return true;
        var contradiction = source.Scene switch
        {
            CommentaryScene.PenaltyAwarded or CommentaryScene.VarPenaltyConfirmed => VideoReviewEvent.NoPenalty,
            CommentaryScene.VarGoalOverturnedOffside => VideoReviewEvent.GoalAllowed,
            CommentaryScene.VarGoalConfirmed => VideoReviewEvent.OffsideConfirmed,
            _ when IsScoredGoal(source.Scene) => VideoReviewEvent.OffsideConfirmed,
            _ => VideoReviewEvent.None,
        };
        return contradiction == VideoReviewEvent.None || !tacticalVerdicts.Any(verdict =>
            verdict.Verdict == contradiction && (verdict.Clock, verdict.Index).CompareTo((source.Clock, source.SignalIndex)) >= 0 &&
            InSameReview(verdict.Clock, source.Clock) &&
            !(verdict.Separator is int nextPlay && nextPlay > source.Clock && nextPlay <= verdict.Clock));
    }

    internal bool CanContinueTactical(CommentaryCue cue, MatchSnapshot frame, bool normalTacticalTiming) =>
        cue.IsPrematch ? frame.Mode != MatchMode.Replay && !HasFinished :
        frame.FastForwarding || normalTacticalTiming && frame.Mode != MatchMode.Replay && !frame.LineupVisible &&
        (frame.Mode != MatchMode.Idle ||
            (frame.Clock == tacticalIntervalClock
                ? cue.TacticalContext?.Phase == TacticalContentPhase(frame)
                : !IsEnteringInterval(frame)));

    private bool IsEnteringInterval(MatchSnapshot frame) =>
        !shootout.Started && frame.Signals.Any(signal => !seen.Contains((signal.Index, signal.Clock, signal.Code)) &&
            (signal.Code == "EventHalfTimeExtraTime" ? !extraTimeIntervalReached :
                !finalWhistleClaimed && !secondHalfKickoffClock.HasValue && !tacticalIntervalClock.HasValue &&
                MatchSignal.IsHalftimeResult(signal.Code)));

    internal bool HasTacticalHighlight(double now) => goalUnderReview || penaltyUnderReview || WaitingForGoalDetails(now) ||
        pending.Any(other => BroadcastTier(other.Scene) == 2 && !HasExpired(other, now)) ||
        tacticalFrame is { Mode: MatchMode.Highlights } frame && lastShotClock is int shotClock &&
            (lastShotOutcome is not { } outcome || outcome.Clock < shotClock ||
                outcome.Clock == shotClock && outcome.SignalIndex >= 0 && outcome.SignalIndex < lastShotIndex) &&
            WithinWindow(frame.Clock, shotClock, ReviewWindow);

    private bool WaitingForTacticalOpening(double now) =>
        tacticalFrame is { } frame && TacticalPhase(frame) == null || HasTacticalHighlight(now);

    internal bool TacticalLineObsolete(CommentaryCue cue, double now, CommentaryCue selected = null, CommentaryCue playing = null) =>
        cue.TacticalTopic == null && cue.LiveLine is { CanDeferAcrossHighlight: false } && (HasTacticalHighlight(now) ||
            cue.TacticalContext is { } context && context.HighlightRevision != TacticalHighlightRevision ||
            selected != null && BroadcastTier(selected.Scene) == 2 || playing != null && BroadcastTier(playing.Scene) == 2);

    internal bool TacticalIntervalElapsed(double time) =>
        lastTacticalAnalysisPlayback is not double started || time - started >= tacticalAnalysisInterval;

    internal bool HasPendingPlayback(CommentaryCue cue) => pending.Contains(cue);

    internal bool CanStartPreparedTactical(CommentaryCue cue, double now) =>
        (!cue.IsPrematch || tacticalFrame?.LineupVisible == true) &&
        (cue.TacticalTopic is { } original
            ? tacticalFrame is { } frame && FollowUpApplies(original, frame) &&
                !goalUnderReview && !penaltyUnderReview && !WaitingForGoalDetails(now)
            : !WaitingForTacticalOpening(now)) &&
        !(now - lastPlaybackStarted < MinimumPlaybackGap) && RoutineIntervalReason(cue, now, "开播前") == null;

    private double routineInterval = PluginConfiguration.DefaultRoutineInterval;
    private double stateOfPlayInterval = PluginConfiguration.DefaultStateOfPlayInterval;
    private double tacticalAnalysisInterval = PluginConfiguration.DefaultTacticalAnalysisInterval;

    internal void SetPlaybackIntervals(double routineSeconds, double stateOfPlaySeconds, double tacticalAnalysisSeconds)
    {
        routineInterval = routineSeconds;
        stateOfPlayInterval = stateOfPlaySeconds;
        tacticalAnalysisInterval = tacticalAnalysisSeconds;
    }

    internal bool CanQueueTactical(double now) =>
        !WaitingForTacticalOpening(now) &&
        RoutineIntervalReason(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 0, now), now, "") == null;

    internal static bool IsFastForwarding(MatchMode mode, float speed, float? normalHighlightSpeed) =>
        speed > 0 && (mode == MatchMode.Idle || mode == MatchMode.Highlights && speed > normalHighlightSpeed);

    internal static bool IsPlaybackClockJump(int previousClock, int clock, bool automaticAdvance)
    {
        var change = (long)clock - previousClock;
        return change <= -250 || change >= 250 && !automaticAdvance;
    }

    internal static bool CanUseTacticalPlaybackSpeed(MatchMode mode, float speed, float? normalHighlightSpeed) =>
        mode == MatchMode.Idle && speed == 0 ||
        mode == MatchMode.Highlights && speed > 0 && speed <= normalHighlightSpeed;

    internal void QueueTactical(LiveLine line, MatchSnapshot frame, string phase, double queuedAt,
        (int Clock, long HighlightRevision, int? StatisticsRevision)? writingOrigin = null)
    {
        var origin = writingOrigin ?? (frame.Clock, TacticalHighlightRevision, null);
        Queue(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", frame.Clock, queuedAt)
        {
            LiveLine = line,
            TacticalContext = (phase, frame.HomeGoals, frame.AwayGoals, origin.Clock, origin.HighlightRevision, origin.StatisticsRevision),
        }, _ => true);
    }

    internal void DiscardTactics(bool keepAnalysis = false) => DiscardPending(cue => BroadcastTier(cue.Scene) == 1 &&
        (!keepAnalysis || cue.Scene != CommentaryScene.TacticalAnalysis), "本场智能解说暂停");

    internal void DiscardTacticalAnalysis(string reason = "智能解说资料已更新") =>
        DiscardPending(cue => cue.Scene == CommentaryScene.TacticalAnalysis, reason);

    internal void ResetAfterExit(bool? stillInMatch, Action resetPresentation)
    {
        if (stillInMatch != false)
            return;
        resetPresentation();
        Reset();
    }

    internal void Reset()
    {
        TacticalHighlightRevision++;
        lastPlaybackStarted = lastBuildUpPlayback = lastStateOfPlayPlayback = lastTacticalAnalysisPlayback = null;
        lastStartedCue = null;
        lastPlayedMiss = null;
        DiscardPending(_ => true, "比赛记录重置");
        seen.Clear();
        lastWeatherCall.Clear();
        goalReplayMarkers.Clear();
        openingClaimed = false;
        introductionStarted = false;
        introductionPlayed = false;
        lastScoringTeam = null;
        trophyStarted = false;
        trophyWinnerAnnounced = false;
        lastGoalLineSequenceClock = null;
        finalWhistleClaimed = false;
        previousMode = MatchMode.Idle;
        highlight = default;
        rejectedGoalClock = null;
        current = null;
        currentFromGoalReplay = false;
        previousLiveClock = 0;
        observedLiveFixture = 0;
        pendingAggregateWhistle = null;
        previousScore = default;
        hasScoreBaseline = false;
        scoreIncreasedFromBaseline = false;
        scoreBeforeGoal = default;
        goalContext.Reset();
        previousAggregate = aggregateBeforeGoal = null;
        matchFlow.Reset();
        shootout.Reset();
        unmatchedScoreClock = null;
        unmatchedGoal = null;
        goalDetailsWait = null;
        goalAcrossBoundary = null;
        activeSetPiece = null;
        unmatchedGoalSetPiece = null;
        recentGoalSetPiece = null;
        activeWoodwork = null;
        unmatchedGoalWoodwork = null;
        recentGoalWoodwork = null;
        recentGoal = null;
        recentGoalReviewAt = null;
        recentGoalReviewIndex = null;
        recentGoalScorerLead = 0;
        recentGoalTeamKnown = false;
        recentGoalEqualised = false;
        goalUnderReview = false;
        penaltyUnderReview = false;
        lastDisallowedPlayback = null;
        varOffsideVerdict = null;
        varOffsideVerdictPlayed = false;
        deferredGoalVerdict = null;
        videoConfirmedGoal = null;
        goalReview = null;
        penaltyReview = null;
        tacticalVerdicts.Clear();
        lastPenaltyIncidentBreak = null;
        goalConsultation = null;
        lastRunClock = null;
        lastShotClock = null;
        lastShotIndex = null;
        resultShots.Reset();
        lastPenaltyAttempt = null;
        completed.Clear();
        playedShots.Clear();
        droppedShots.Clear();
        lastShotOutcome = null;
        lastHalfTransitionClock = null;
        halftimeWhistleSeen = false;
        tacticalIntervalClock = null;
        lastKeyChallengeClock = null;
        lastCrossClock = lastThroughBallClock = lastLongPassClock = lastKeeperReboundClock = null;
        lastLongRangeShotClock = lastClearChanceClock = null;
        lastCounterAttackClock = lastPaceyRunClock = lastBuildUpClock = null;
        lastMissClock = null;
        lastInterceptionClock = null;
        lastInterceptionPlayback = null;
        lastDefensivePlayback = null;
        lastDribblePlayback = null;
        forcedOffByTeam.Clear();
        reportedInjuryReplacementByTeam.Clear();
        lastFairPlayReturnAt = null;
        lastPassClock = null;
        lastPassSignalIndex = -1;
        possessionPhase = 0;
        possessionTeam = null;
        lastPassResolutionClock = lastDefensiveActionClock = lastThrowOutClock = lastClearForThrowClock = lastThrowInTakenClock = null;
        lastTeamPassClock = null;
        passingPhase = 0;
        passingChain.Clear();
        lastPassSequenceClock = null;
        lastPlayedPassSequence = null;
        lastDangerousPositionClock = null;
        lastOffsideFlagClock = null;
        recentOffside = null;
        playedReplays.Clear();
        spokenGoalVerdicts.Clear();
        spokenGoals.Clear();
        pendingVerbalWarning = null;
        confirmedVerbalWarnings = 0;
        redCardQuietUntil = 0;
        cornerDeliveryClock = null;
        secondHalfStarted = false;
        secondHalfKickoffClock = null;
        homeFansLeavingClaimed = false;
        extraTimeStarted = false;
        waitingForCupContinuation = false;
        extraTimeIntervalReached = false;
        extraTimeFirstKickoffClock = null;
        extraTimeSecondKickoffClock = null;
        lastHalftimePlayback = null;
        selectedCue = null;
        refereeCalledPlayerAt = null;
        penaltyTakenAt = null;
    }

    internal bool IsOpeningIntroductionPlaying(bool playing) =>
        playing && introductionPlayed && lastStartedCue?.IsPrematch == true && current == lastStartedCue.Scene;

    internal void MarkPlaybackStarted(CommentaryCue cue, double now, RecordingSelection recording = null)
    {
        current = cue.Scene;
        lastPlaybackStarted = now;
        lastStartedCue = cue;
        var actualScene = recording?.Scene ?? cue.RecordingScene ?? cue.Scene;
        if (cue.ReplayOf is { } replay)
            playedReplays.Add(replay);
        else if (IsScoredGoal(cue.Scene))
            spokenGoals[new ReplayEvent(cue.SignalIndex, cue.Clock)] = CoverageOf(actualScene, recording?.Position ?? cue.AudioPosition);
        else if (cue.Scene == CommentaryScene.VarGoalConfirmed)
        {
            spokenGoalVerdicts.Add(cue.SignalIndex);
            RecordSpokenGoalVerdict();
        }
        if (!shootout.Started && (IsShotResult(cue.Scene) || IsScoredGoal(cue.Scene)) && cue.ShotKey is { } shot)
            playedShots.Add(shot);
        if (!shootout.Started && IsOrdinaryShotResult(cue))
            DiscardPending(DropDuringShot);
        if (IsInterceptionCommentary(cue.Scene))
            lastInterceptionPlayback = (cue, now);
        if (cue.Scene is CommentaryScene.DisallowedGoal or CommentaryScene.IllegalGoal)
            lastDisallowedPlayback = (cue.Clock, now);
        if (ReferenceEquals(cue, varOffsideVerdict))
            varOffsideVerdictPlayed = true;
        if (IsDefensiveResult(cue.Scene))
            lastDefensivePlayback = (cue, now);
        if (IsDribble(cue.Scene))
            lastDribblePlayback = (cue, now);
        if (cue.IsPrematch)
            introductionPlayed = true;
        if (IsMissResult(cue.Scene))
            lastPlayedMiss = cue;
        if ((recording?.Scene ?? cue.RecordingScene ?? cue.Scene) == CommentaryScene.InjurySubstitution &&
            cue.Team is "Home" or "Away")
            reportedInjuryReplacementByTeam[cue.Team] = (cue.Clock, cue.Player);
        if (IsHalftimeScene(cue.Scene))
            lastHalftimePlayback = now;
        if (ReferenceEquals(selectedCue, cue))
            selectedCue = null;
        var routineGroup = RoutinePlaybackGroup(cue);
        if (routineGroup == "智能解说")
            lastTacticalAnalysisPlayback = now;
        if (routineGroup == "走势")
        {
            lastStateOfPlayPlayback = now;
            if (cue.Source == "match-flow")
                matchFlow.MarkPlayed(cue.Scene, cue.Clock);
            if (cue.FirstCoveredPass.HasValue)
            {
                lastPassSequenceClock = cue.Clock;
                lastPlayedPassSequence = cue;
                if (cue.PossessionPhase == passingPhase)
                    passingChain.RemoveAll(pass => pass.Clock < cue.Clock ||
                        pass.Clock == cue.Clock && pass.SignalIndex <= cue.SignalIndex);
                DiscardPending(item => PassCoveredBy(item, cue), "这轮传球已由走势总结覆盖");
            }
        }
        else if (routineGroup == "日常")
            lastBuildUpPlayback = now;
    }

    internal void MarkPlaybackFailed(bool stillPlaying)
    {
        (current, currentFromGoalReplay) = stillPlaying ? previousPlayback : (null, false);
        var failed = selectedCue;
        selectedCue = null;
        if (failed?.PlaybackFallback is not { } fallback || pending.Contains(failed))
            return;
        if (goalAcrossBoundary is { } confirmed && ReferenceEquals(confirmed.Cue, failed))
            goalAcrossBoundary = (fallback, confirmed.Home, confirmed.Away);
        fallback.FollowUpContext ??= failed.FollowUpContext;
        fallback.DiagnosticMatch ??= failed.DiagnosticMatch;
        fallback.ReplacedDiagnosticId = failed.DiagnosticId;
        pending.Insert(0, fallback);
        reportQueued?.Invoke(fallback);
    }

    internal void RetryFailedRecording(CommentaryCue cue, string recording, RecordingCatalog catalog, double now)
    {
        (cue.FailedRecordings ??= new(StringComparer.OrdinalIgnoreCase)).Add(recording);
        if (ReferenceEquals(cue, selectedCue) && !HasExpired(cue, now) && catalog.HasRetryRecording(cue))
        {
            pending.Insert(0, cue);
            reportQueued?.Invoke(cue);
        }
    }

    internal void DeferPlayback(CommentaryCue cue, double retryAt)
    {
        cue.PlaybackDelay = retryAt - cue.QueuedAt;
        pending.Insert(0, cue);
    }

    internal bool IsNewLiveOpening(int clock, int home, int away, MatchMode mode) =>
        IsNewLiveOpening(clock, home, away, mode, previousLiveClock, previousMode == MatchMode.Replay, finalWhistleClaimed);

    internal static bool IsNewLiveOpening(int clock, int home, int away, MatchMode mode, int lastClock, bool wasReplay, bool finished) =>
        mode != MatchMode.Replay && clock is >= 0 and <= 60 && home == 0 && away == 0 && lastClock > 300 &&
        (!wasReplay || finished);

    private IReadOnlyList<MatchSignal> SignalsWithConfirmedAggregate(MatchSnapshot frame)
    {
        if (!frame.AggregatePending && pendingAggregateWhistle == null) return frame.Signals;
        var fixture = frame.Identity?.Match;
        if (frame.Mode != MatchMode.Replay && pendingAggregateWhistle is { } old &&
            (old.Fixture != fixture || frame.Clock < old.Whistle.Clock || (old.Home, old.Away) != (frame.HomeGoals, frame.AwayGoals)))
            pendingAggregateWhistle = null;
        if (frame.AggregatePending)
        {
            foreach (var signal in frame.Signals)
            {
                if (!MatchSignal.IsFinalResult(signal.Code) || fixture is not > 0 || signal.Clock > frame.Clock ||
                    seen.Contains((signal.Index, signal.Clock, signal.Code)) ||
                    frame.Mode == MatchMode.Replay && (previousLiveClock <= 0 || signal.Clock < previousLiveClock || frame.Clock < previousLiveClock)) continue;
                pendingAggregateWhistle ??= (fixture.Value, frame.HomeGoals, frame.AwayGoals, signal);
            }
            return frame.Signals.Where(s => !MatchSignal.IsFinalResult(s.Code)).ToArray();
        }
        if (pendingAggregateWhistle is not { } pending) return frame.Signals;
        if (frame.Mode == MatchMode.Replay) return frame.Signals.Where(s => !MatchSignal.IsFinalResult(s.Code)).ToArray();
        if (frame.Aggregate == null || frame.Signals.Any(s => MatchSignal.IsFinalResult(s.Code)))
            return frame.Signals;
        return frame.Signals.Append(pending.Whistle).ToArray();
    }

    private bool ClaimSignal(MatchSignal signal)
    {
        if (!seen.Add((signal.Index, signal.Clock, signal.Code))) return false;
        if (pendingAggregateWhistle.HasValue && MatchSignal.IsFinalResult(signal.Code)) pendingAggregateWhistle = null;
        return true;
    }

    internal CommentaryDecision Observe(MatchSnapshot frame, double now, bool playing, Func<CommentaryCue, bool> hasRecording,
        CommentaryCue readyTactical = null, bool allowTactics = true, CommentaryCue followUpOriginal = null)
    {
        this.readyTactical = readyTactical;
        this.followUpOriginal = followUpOriginal;
        tacticalFrame = frame;
        tacticsAllowed = allowTactics;
        if (!tacticsAllowed)
            DiscardTacticalAnalysis("本场流式配音额度不足");
        var followsIntroduction = introductionStarted && previousLiveClock <= 60;
        // 镜头刚结束时，最后一次攻门的进球可能才到。进入下一段时仍清空。
        if (frame.Clock < previousLiveClock || frame.Mode != previousMode &&
            !(previousMode == MatchMode.Highlights && frame.Mode == MatchMode.Idle))
        {
            resultShots.Reset();
            completed.Clear();
        }
        if (frame.Mode != MatchMode.Replay)
        {
            if (IsNewLiveOpening(frame.Clock, frame.HomeGoals, frame.AwayGoals, frame.Mode))
                Reset();
            previousLiveClock = frame.Clock;
        }

        if (!playing)
        {
            current = null;
            currentFromGoalReplay = false;
        }
        previousPlayback = (current, currentFromGoalReplay);
        var enteredReplay = frame.Mode == MatchMode.Replay && previousMode != MatchMode.Replay;
        if (frame.Mode != MatchMode.Replay && previousMode == MatchMode.Replay)
            DiscardPending(cue => cue.ReplayOf.HasValue, "已离开回放");
        var leavingHighlight = previousMode == MatchMode.Highlights && frame.Mode == MatchMode.Idle;
        if (frame.Mode == MatchMode.Highlights)
            highlight = (previousMode == MatchMode.Highlights ? highlight.Start : frame.Clock, frame.Clock, null);
        else if (leavingHighlight)
            highlight.ClosedAt = now;
        else if (frame.Mode == MatchMode.Replay)
            highlight.ClosedAt = null;
        previousMode = frame.Mode;
        bool HistoricalReplay(MatchSignal signal) => frame.Mode == MatchMode.Replay && MatchSignal.IsFinalResult(signal.Code) &&
            (previousLiveClock <= 0 || frame.Clock < previousLiveClock || signal.Clock < previousLiveClock);
        var signals = SignalsWithConfirmedAggregate(frame);
        var nativeClosing = !finalWhistleClaimed && signals.Any(s => MatchSignal.IsFinalResult(s.Code) && !HistoricalReplay(s) &&
            !seen.Contains((s.Index, s.Clock, s.Code)));
        if (frame.Mode != MatchMode.Replay && frame.Identity is { Match: > 0 } identity)
        {
            if (!frame.AtFullTime && frame.Clock > 0)
                observedLiveFixture = identity.Match;
            else if (frame.AtFullTime && !frame.AggregatePending && frame.Clock >= 22500 && observedLiveFixture == identity.Match &&
                !nativeClosing && !finalWhistleClaimed && !shootout.Started &&
                !(frame.Aggregate is { } aggregate ? aggregate.Home == aggregate.Away : frame.IsCup && frame.HomeGoals == frame.AwayGoals))
                QueueFinalWhistle(frame, new MatchSignal(-1, frame.Clock, "match-period-full-time"), now, hasRecording);
        }
        var ceremony = HandleTrophy(frame, now, hasRecording);
        if (ClosingTakesPriority)
            return TakeNext(now, playing, cue => IsFullTime(cue.Scene));
        if (ceremony && frame.AggregatePending) return default;
        if (ceremony && !nativeClosing)
            return TakeNext(now, playing, cue => cue.Scene == CommentaryScene.TrophyLift);
        if (HandleGoalLine(frame, now, playing, hasRecording, out var lineDecision))
            return lineDecision;
        if (frame.BeforeOpening && !openingClaimed)
        {
            introductionStarted |= frame.LineupVisible;
            return frame.LineupVisible ? TakeNext(now, playing, cue => cue.IsPrematch) : default;
        }
        var justLeftHighlight = frame.Mode == MatchMode.Idle && highlight.ClosedAt is double closedAt &&
            now - closedAt <= Lifetime(CommentaryScene.Goal) && WithinWindow(frame.Clock, highlight.End, 96);
        if (!goalUnderReview && (frame.Mode == MatchMode.Replay || frame.Mode == MatchMode.Idle && !justLeftHighlight))
            goalConsultation = null;
        if (justLeftHighlight)
        {
            foreach (var signal in frame.Signals.OrderBy(item => item.Clock))
            {
                if (signal.Clock < highlight.Start || signal.Clock > (long)highlight.End + 8 || signal.Clock > frame.Clock)
                    continue;
                if (signal.Code is "EventSilentHalfChance" or "EventSilentClearCutChance")
                {
                    resultShots.ContinueAtBoundary(signal);
                    continue;
                }
                if (IsBoundaryGoalSignal(signal.Code, signal.NativeAnyGoal) &&
                    (!GoalMilestone(signal.Code).HasValue || WithinWindow(signal.Clock, lastShotClock, 8)) &&
                    !WasRejectedAtBoundary(signal.Clock) && seen.Add((signal.Index, signal.Clock, signal.Code)))
                    TrackGoalSignal(signal, frame, now, resultShots.GoalAttempt(signal));
            }
        }
        var knownGoalClock = unmatchedGoal?.Clock ?? recentGoal?.Clock;
        var knownBoundaryIncident = WithinWindow(frame.Clock, knownGoalClock, ReviewWindow) ||
            WithinWindow(frame.Clock, goalReview?.Clock, ReviewWindow) ||
            WithinWindow(frame.Clock, penaltyReview?.Clock, ReviewWindow);
        var boundaryIncident = frame.Mode == MatchMode.Idle && (knownBoundaryIncident || justLeftHighlight ||
            goalUnderReview || penaltyUnderReview);
        if (frame.Mode == MatchMode.Highlights || leavingHighlight || boundaryIncident)
            ObserveScore(frame);
        if (boundaryIncident)
        {
            foreach (var signal in frame.Signals.OrderBy(item => item.Clock))
            {
                if (!MatchSignal.IsGoalVerdictOrReview(signal.Code) || signal.Clock > frame.Clock ||
                    !(WithinWindow(signal.Clock, knownGoalClock, ReviewWindow) ||
                        WithinWindow(signal.Clock, goalReview?.Clock, ReviewWindow) ||
                        WithinWindow(signal.Clock, penaltyReview?.Clock, ReviewWindow) ||
                        ClosesOutstandingReview(MatchSignal.ReviewEvent(signal.Code)) ||
                        justLeftHighlight && signal.Clock >= highlight.Start) ||
                    !seen.Add((signal.Index, signal.Clock, signal.Code)))
                    continue;
                if (HandleGoalVerdict(signal, frame, now, hasRecording) &&
                    !IsReviewVerdict(MatchSignal.ReviewEvent(signal.Code)) &&
                    pending.FindLast(cue => cue.Source == signal.Code && cue.Clock == signal.Clock) is { } verdict)
                    goalAcrossBoundary = (verdict, frame.HomeGoals, frame.AwayGoals);
            }
            if ((!justLeftHighlight || unmatchedScoreClock >= highlight.Start) && CanConfirmGoal(frame))
                ConfirmGoal(frame, now, hasRecording);
        }
        if (goalDetailsWait is { } heldGoal &&
            (frame.Mode != MatchMode.Highlights || !CanConfirmGoal(frame)))
        {
            if (frame.Mode == MatchMode.Replay ||
                (frame.HomeGoals, frame.AwayGoals) == (heldGoal.Frame.HomeGoals, heldGoal.Frame.AwayGoals))
            {
                if (CanConfirmGoal(heldGoal.Frame))
                    ConfirmGoal(heldGoal.Frame, now, hasRecording);
            }
            else if (frame.HomeGoals < heldGoal.Frame.HomeGoals || frame.AwayGoals < heldGoal.Frame.AwayGoals)
                DiscardUnconfirmedGoal();
        }
        if (frame.Mode != MatchMode.Highlights)
        {
            if (frame.Mode == MatchMode.Idle)
                matchFlow.Pause(frame.Clock);
            foreach (var signal in signals.OrderBy(signal => signal.Clock))
            {
                if (HistoricalReplay(signal)) continue;
                if (frame.Mode == MatchMode.Idle && MatchSignal.IsOpeningKickoff(signal.Code, signal.Clock))
                {
                    if (!openingClaimed && !finalWhistleClaimed && signal.Clock <= frame.Clock &&
                        (frame.Clock <= 60 || followsIntroduction || IsOpeningIntroductionPlaying(playing)) &&
                        frame.HomeGoals == 0 && frame.AwayGoals == 0)
                    {
                        openingClaimed = true;
                        Queue(new CommentaryCue(CommentaryScene.Kickoff, signal.Code, signal.Clock, now)
                        {
                            SignalIndex = signal.Index,
                        }, hasRecording);
                    }
                    continue;
                }
                if (frame.Mode == MatchMode.Idle && MatchSignal.IsHalftimeResult(signal.Code))
                {
                    if (!finalWhistleClaimed && !shootout.Started && seen.Add((signal.Index, signal.Clock, signal.Code)))
                        QueueHalftime(frame, signal, now, hasRecording);
                    continue;
                }
                if (!shootout.Started && (MatchSignal.IsPenaltyTaken(signal.Code) || MatchSignal.IsPenaltySave(signal.Code)))
                    continue;
                if (!(MatchSignal.IsFinalResult(signal.Code) || MatchSignal.IsShootoutEvent(signal.Code) ||
                      signal.Code == "EventHalfTimeExtraTime") ||
                    !ClaimSignal(signal))
                    continue;
                if (!HandleShootout(signal, frame, now, hasRecording) && !shootout.Started &&
                    !HandleExtraTime(signal, frame, now, hasRecording) && MatchSignal.IsFinalResult(signal.Code))
                    QueueFinalWhistle(frame, signal, now, hasRecording);
            }
            if (shootout.Started)
                return TakeNext(now, playing);
            if (pending.Any(cue => IsExtraTime(cue.Scene)) || IsExtraTime(current))
                return TakeNext(now, playing);
            if (finalWhistleClaimed)
                return FinishMatch(now, playing);
            if (frame.Mode == MatchMode.Replay)
            {
                goalAcrossBoundary = null;
                DiscardPending(cue => IsScoredGoal(cue.Scene), "回放开始，取消现场进球播报");
                return DuringReplay(frame, now, playing, enteredReplay, hasRecording);
            }
            pendingVerbalWarning = null;
            refereeCalledPlayerAt = null;
            if (deferredGoalVerdict is { Cue.Scene: CommentaryScene.DisallowedGoal })
                deferredGoalVerdict = null;
            DiscardPending(cue => !IsFullTime(cue.Scene) && !IsHalftimeScene(cue.Scene) && cue.Scene != CommentaryScene.TacticalAnalysis &&
                cue.Scene != CommentaryScene.Kickoff &&
                !CanCarryBoundaryGoal(frame, cue, now), "离开精彩片段");
            if (pending.Any(cue => CanCarryBoundaryGoal(frame, cue, now)))
                return TakeNext(now, playing);
            return FinishMatch(now, playing);
        }

        matchFlow.StartFrame(frame.Clock);

        // Repeated notifications can still be listed in a new frame. They have already
        // passed selection and can only be paired through their pending candidate.
        var newSignals = frame.Signals.Where(signal => !seen.Contains((signal.Index, signal.Clock, signal.Code))).ToArray();
        var combinedFouls = FindCombinedFouls(newSignals, now, hasRecording);
        var penaltyAwards = frame.Signals.Where(signal => signal.Code == "EventRestartPenalty")
            .Select(signal => signal.Clock).ToHashSet();
        var keyChallenges = frame.Signals.Where(signal => signal.Code == "EventKeyChallenge")
            .Select(signal => signal.Clock).ToHashSet();
        var headedClearances = frame.Signals.Where(signal => IsHeadedClearance(signal.Code))
            .Select(signal => signal.Clock).ToHashSet();
        foreach (var signal in signals.OrderBy(signal => signal.Clock)
                     .ThenBy(signal => IsFreeKickAward(signal.Code) ? 1 : 0))
        {
            if (!ClaimSignal(signal))
                continue;
            if (cornerDeliveryClock.HasValue && (!IsCornerActive(signal.Clock) ||
                MatchSignal.IsKickoff(signal.Code) || IsFoul(signal.Code) ||
                signal.Code.StartsWith("EventRestart", StringComparison.Ordinal) ||
                signal.Code.Contains("BackToKeeper", StringComparison.Ordinal) ||
                Taken(signal) is Preparation.GoalKick or Preparation.Throw or Preparation.FreeKick or Preparation.Penalty ||
                signal.Code == "EventOneTwoPass"))
                cornerDeliveryClock = null;
            if (HandleShootout(signal, frame, now, hasRecording) || shootout.Started)
                continue;
            if (HandleExtraTime(signal, frame, now, hasRecording))
                continue;
            if (MatchSignal.IsFinalResult(signal.Code))
            {
                QueueFinalWhistle(frame, signal, now, hasRecording);
                continue;
            }
            if (finalWhistleClaimed)
                continue;
            ObserveProgress(signal);
            var goalAttempt = resultShots.GoalAttempt(signal);
            var (relatedShot, firstResult) = resultShots.Observe(signal);
            if (MatchSignal.IsKickoff(signal.Code) || signal.Code.StartsWith("EventRestart", StringComparison.Ordinal))
                lastPenaltyAttempt = null;
            if (MatchSignal.IsHalftimeResult(signal.Code))
            {
                lastPenaltyAttempt = null;
                QueueHalftime(frame, signal, now, hasRecording);
                continue;
            }
            if (signal.Code is "EventTeamHadBetterOfHalfWinning" or "EventEntertainingHalf" &&
                signal.Clock is >= 11250 and < 12000)
            {
                lastHalfTransitionClock ??= signal.Clock;
                continue;
            }
            if (IsFoul(signal.Code) || MatchSignal.IsKickoff(signal.Code) ||
                signal.Code == "EventRestartPenalty" || IsFreeKickAward(signal.Code))
                lastPenaltyIncidentBreak = Math.Max(lastPenaltyIncidentBreak ?? signal.Clock, signal.Clock);
            if (HandleGoalVerdict(signal, frame, now, hasRecording))
                continue;
            if (TrackGoalSignal(signal, frame, now, goalAttempt))
                continue;
            if (signal.Code == "EventDangerousPositionSound")
                lastDangerousPositionClock = signal.Clock;
            if (signal.Code is "EventSilentClearCutChance" or "EventSilentHalfChance")
            {
                lastClearChanceClock = signal.Clock;
                continue;
            }
            if (signal.Code == "EventAssistantRefRaisesFlagForOffside")
            {
                lastOffsideFlagClock = signal.Clock;
                deferredGoalVerdict = null;
            }
            if (IsFoul(signal.Code) && penaltyAwards.Contains(signal.Clock))
                continue;
            if (signal.Code == "EventRestartPenalty" || IsFreeKickAward(signal.Code))
                penaltyUnderReview = false;
            if (IsFreeKickAward(signal.Code) &&
                (combinedFouls.Restarts.Contains((signal.Index, signal.Clock)) || lastOffsideFlagClock == signal.Clock))
                continue;
            var queuedFouls = IsFreeKickAward(signal.Code)
                ? pending.Where(cue => cue.Clock == signal.Clock && OpposingMatchTeams(cue.Team, signal.Team) &&
                    IsFoulCall(cue) && !HasExpired(cue, now)).Take(2).ToArray()
                : Array.Empty<CommentaryCue>();
            var queuedFoul = queuedFouls.Length == 1 &&
                newSignals.Count(candidate => candidate.Clock == signal.Clock && IsFreeKickAward(candidate.Code) &&
                    OpposingMatchTeams(queuedFouls[0].Team, candidate.Team)) == 1 ? queuedFouls[0] : null;
            var canCombineFoul = queuedFoul != null &&
                hasRecording(new CommentaryCue(CommentaryScene.FoulFreeKickSequence, queuedFoul.Source, signal.Clock, now));
            if (canCombineFoul)
                DiscardPending(cue => cue == queuedFoul, "同一次犯规已有任意球结论");
            var pass = MatchSignal.IsPass(signal.Code);
            if (pass)
            {
                lastPassClock = signal.Clock;
                lastPassSignalIndex = signal.Index;
            }
            var scene = canCombineFoul || IsFoul(signal.Code) && combinedFouls.Fouls.Contains((signal.Index, signal.Clock))
                ? CommentaryScene.FoulFreeKickSequence
                : ResolveCornerOutcome(signal) ?? WeatherScene(signal.Code, now) ?? Classify(signal, frame, Taken(signal));
            TrackBuildUp(signal, scene);
            TrackPossession(signal, scene);
            if (!pass && scene.HasValue && scene != CommentaryScene.PassInterceptedSequence &&
                (IsDribble(scene.Value) || IsBuildUp(scene.Value) || IsCross(scene.Value) ||
                    IsShotAction(scene.Value) || BreaksPassingMove(scene.Value)))
                lastPassSignalIndex = -1;
            if (scene.HasValue && (BreaksPassingMove(scene.Value) || IsShotAction(scene.Value)))
                EndPassingSequence();
            else if (pass && ObservePassChain(signal) is int firstCoveredPass &&
                !pending.Any(item => item.Scene == CommentaryScene.PassingSequence && !HasExpired(item, now)))
                Queue(new CommentaryCue(CommentaryScene.PassingSequence, signal.Code, signal.Clock, now)
                {
                    Team = signal.Team,
                    SignalIndex = signal.Index,
                    PossessionPhase = possessionPhase,
                    FirstCoveredPass = firstCoveredPass,
                }, hasRecording);
            if (scene == null)
                continue;
            if (keyChallenges.Contains(signal.Clock) && scene is CommentaryScene.Tackle or CommentaryScene.Interception or
                    CommentaryScene.RunStopped or CommentaryScene.PassInterceptedSequence or CommentaryScene.AttackingMoveStopped)
                scene = CommentaryScene.ImportantChallenge;
            if (headedClearances.Contains(signal.Clock) && scene is CommentaryScene.CrossDefended or CommentaryScene.Interception or
                CommentaryScene.PassInterceptedSequence or CommentaryScene.ImportantChallenge)
                continue;
            if (scene == CommentaryScene.ImportantChallenge)
            {
                if (lastKeyChallengeClock == signal.Clock)
                    continue;
                lastKeyChallengeClock = signal.Clock;
            }
            if (scene == CommentaryScene.LooseBall && lastShotClock == signal.Clock)
                continue;
            if (scene == CommentaryScene.FairPlayReturn)
                lastFairPlayReturnAt = now;
            if (now - lastFairPlayReturnAt < 4 &&
                IsInterceptionCommentary(scene.Value))
                continue;
            var actor = CalloutActor.From(signal, scene.Value);
            if (!MatchSignal.IsUnheldSave(signal.Code))
                scene = AlignSaveWithDescription(scene.Value, signal.DisplayText);
            foreach (var flowScene in matchFlow.Observe(scene.Value, signal, frame))
                QueueFlow(flowScene, signal.Clock, now, hasRecording);
            if (scene == CommentaryScene.RefereeCallsPlayerOver)
            {
                refereeCalledPlayerAt = now;
                if (lastStartedCue is { } previousFoul && previousFoul.Clock == signal.Clock && IsFoulCall(previousFoul) ||
                    pending.Any(cue => cue.Clock == signal.Clock && IsFoulCall(cue) && !HasExpired(cue, now)))
                    continue;
            }
            if (IsPenaltySetup(scene.Value))
            {
                penaltyTakenAt = now;
                lastPenaltyAttempt = signal.Index >= 0 ? (signal.Index, signal.Clock, actor) : null;
            }
            if (scene is CommentaryScene.YellowCard or CommentaryScene.RedCard or CommentaryScene.PersistentFoulingCard or
                CommentaryScene.DissentCard or CommentaryScene.SimulationCard)
            {
                confirmedVerbalWarnings = 0;
                pendingVerbalWarning = null;
                DiscardPending(cue => cue.Scene == CommentaryScene.RefereeVerbalWarning, "裁判已出示黄牌");
                if (now - refereeCalledPlayerAt < 10 && scene is CommentaryScene.YellowCard or CommentaryScene.RedCard)
                {
                    scene = scene == CommentaryScene.RedCard
                        ? CommentaryScene.RefereeRedAfterWarning : CommentaryScene.RefereeYellowAfterWarning;
                    refereeCalledPlayerAt = null;
                }
                if (scene is CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning)
                {
                    redCardQuietUntil = now + 4;
                    DiscardPending(_ => true, "红牌优先");
                }
            }
            if (scene == CommentaryScene.RefereeVerbalWarning && now - refereeCalledPlayerAt < 10)
            {
                pendingVerbalWarning = new CommentaryCue(scene.Value, signal.Code, signal.Clock, now) { DiagnosticEventIndex = signal.Index };
                continue;
            }
            if (scene is CommentaryScene.OffsideFlag or CommentaryScene.CloseOffside)
            {
                RecordOffside(signal, now);
                if (HasVarOffsideVerdict(signal.Clock, now))
                    continue;
            }
            var secondHalfRestart = IsSecondHalfRestart(scene.Value);
            if (secondHalfRestart)
            {
                pendingVerbalWarning = null;
                refereeCalledPlayerAt = null;
                DiscardPending(cue => IsHalftimeScene(cue.Scene) ||
                    cue.Scene is CommentaryScene.RefereeVerbalWarning or CommentaryScene.RefereeCardsInPocket,
                    "比赛进入中场或下半场");
            }
            if (secondHalfRestart && now - lastHalftimePlayback < 8)
            {
                reportSkip?.Invoke(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now)
                    { DiagnosticEventIndex = signal.Index }, "刚播放中场解说");
                continue;
            }
            if (frame.Aggregate.HasValue && IsRestartAfterOpening(scene.Value))
                scene = CommentaryScene.AggregateRestart;
            if (scene is CommentaryScene.Run or CommentaryScene.RunAtPace)
                lastRunClock = signal.Clock;
            if (scene == CommentaryScene.LongRangeShot)
                lastLongRangeShotClock = signal.Clock;
            if (IsShotAction(scene.Value))
            {
                TacticalHighlightRevision++;
                if (goalConsultation is { } consultation &&
                    (signal.Clock >= consultation.Clock || signal.Clock == lastShotClock) &&
                    (signal.Index >= 0 && consultation.Index >= 0 ? signal.Index > consultation.Index : signal.Clock > consultation.Clock))
                    ClearGoalConsultation();
                lastShotClock = signal.Clock;
                lastShotIndex = signal.Index >= 0 ? signal.Index : null;
                lastPenaltyAttempt = null;
                DiscardPending(item => item.Scene == CommentaryScene.LooseBall && item.Clock == signal.Clock, "同一时刻已有射门");
                DiscardPending(item => IsMissResult(item.Scene) && item.Clock < signal.Clock, "已开始下一次射门");
                continue;
            }
            if (scene is CommentaryScene.ShotMissSequence or CommentaryScene.ShotJustWide or CommentaryScene.ShotJustOver or
                CommentaryScene.WaywardShot or CommentaryScene.SideNetting or CommentaryScene.MissedChance or
                CommentaryScene.BigMiss or CommentaryScene.LateBigMiss)
            {
                lastMissClock = signal.Clock;
                resultShots.Missed = relatedShot.HasValue || firstResult.HasValue;
            }
            if (IsInterception(signal.Code))
                lastInterceptionClock = signal.Clock;
            if (scene == CommentaryScene.Kickoff)
            {
                if (openingClaimed)
                    continue;
                openingClaimed = true;
            }
            (int Index, int Clock)? shotAttempt = null;
            CalloutActor? shooter = null;
            if (relatedShot is { } shot && IsShotResult(scene.Value))
            {
                shotAttempt = (shot.Index, shot.Clock);
                shooter = CalloutActor.From(shot, CommentaryScene.Shot);
            }
            if ((scene is CommentaryScene.PenaltySave or CommentaryScene.PenaltyMissWoodwork || MatchSignal.IsPenaltyMiss(signal.Code)) &&
                lastPenaltyAttempt is { } penalty && signal.Index > penalty.Index && WithinWindow(signal.Clock, penalty.Clock, 24))
            {
                shotAttempt = (penalty.Index, penalty.Clock);
                shooter = penalty.Taker;
            }
            var addedMinutes = scene.Value is CommentaryScene.AddedTimeLevel or CommentaryScene.AddedTimeOneGoal or
                CommentaryScene.AddedTimeComfortable ? ReadAddedTimeMinutes(signal.DisplayText) : null;
            var minutePosition = addedMinutes is >= 1 and <= 6 ? $"addedtime/minutes{addedMinutes}" : null;
            var audioPosition = scene.Value switch
            {
                CommentaryScene.PassInterceptedSequence when signal.Code == MatchPlayer.InterceptionEvent &&
                    hasRecording(ExactPositionCue(scene.Value, signal.Code, signal.Clock, now, "interception")) => "interception",
                CommentaryScene.DangerousAttack => "dangerousattack/alert",
                CommentaryScene.Woodwork => WoodworkPosition(signal.Code),
                CommentaryScene.ShotMissSequence => MissPosition(signal.Code),
                CommentaryScene.BigMiss => "bigmiss/reaction",
                CommentaryScene.LateBigMiss => "latebigmiss/reaction",
                CommentaryScene.SubstitutionPreparation => "substitution",
                CommentaryScene.AttackingPressure when signal.Code == "EventTeamHavingToWithstandPressure" => "pressure/against",
                CommentaryScene.YellowCard or CommentaryScene.RefereeYellowAfterWarning when signal.Clock < 5000
                    => "yellowcard/early",
                CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning when signal.Clock <= 6250
                    => "redcard/early",
                _ when signal.Clock >= 20000 && (IsPenaltySetup(scene.Value) || scene == CommentaryScene.PenaltyAwarded) =>
                    frame.IsFinal && Math.Abs(frame.HomeGoals - frame.AwayGoals) <= 1 ? "penalty/final-late" :
                    IsPenaltySetup(scene.Value) ? RecordingCatalog.DefaultPosition(scene.Value) + "/late" : null,
                CommentaryScene.PenaltyAppeal when signal.Clock >= 21250 => "penaltyappeal/late",
                _ when IsSecondHalfRestart(scene.Value) => SecondHalfRestartPosition(scene.Value, frame),
                CommentaryScene.RestartOneNil or CommentaryScene.RestartTwoNil or CommentaryScene.RestartTwoOne or
                    CommentaryScene.RestartWithLead or CommentaryScene.RestartComfortableLead
                    when recentGoal != null && recentGoalScorerLead < 0 && now - recentGoal.QueuedAt <= 90 =>
                    "restart/pulls-one-back",
                CommentaryScene.AggregateHalfTime or CommentaryScene.AggregateRestart when frame.Aggregate is { } aggregate
                    => AggregateCommentary.Position(scene.Value, aggregate,
                        scene == CommentaryScene.AggregateRestart && !secondHalfRestart ? lastScoringTeam : null),
                _ when minutePosition != null && hasRecording(ExactPositionCue(scene.Value, signal.Code, signal.Clock, now, minutePosition)) => minutePosition,
                _ when signal.Clock >= 21250 => LateSavePosition(scene.Value, signal, frame, now),
                _ => null,
            };
            Queue(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now, audioPosition)
            {
                SecondHalfRestart = secondHalfRestart,
                SignalIndex = signal.Index,
                ShotGroup = resultShots.Group,
                ShotAttempt = shotAttempt,
                FirstResult = IsShotResult(scene.Value) ? firstResult : null,
                ResolvedPass = scene == CommentaryScene.PassInterceptedSequence &&
                    lastPassClock is int passClock && lastPassSignalIndex >= 0 ? (passClock, lastPassSignalIndex) : null,
                Team = signal.Team,
                Player = signal.PlayerText,
                Actor = actor,
                Shooter = shooter,
                PossessionPhase = possessionPhase,
                PlaybackDelay = signal.Team is "Home" or "Away" && IsRoutineLeadIn(scene.Value) ? 0.4 : 0
            }, hasRecording);
            if (scene == CommentaryScene.Kickoff)
                QueueRecentForm(frame, now, hasRecording);
        }

        if (finalWhistleClaimed)
            return FinishMatch(now, playing);
        if (!homeFansLeavingClaimed && frame.Clock >= 30000 && frame.AwayGoals - frame.HomeGoals >= 3)
        {
            homeFansLeavingClaimed = true;
            Queue(new CommentaryCue(CommentaryScene.HomeFansLeavingEarly, "match-clock", frame.Clock, now), hasRecording);
        }

        if (!openingClaimed && frame.Clock is > 0 and <= 60 && (frame.HomeGoals + frame.AwayGoals) == 0)
        {
            openingClaimed = true;
            Queue(new CommentaryCue(CommentaryScene.Kickoff, "clock", frame.Clock, now), hasRecording);
            QueueRecentForm(frame, now, hasRecording);
        }

        if (CanConfirmGoal(frame))
        {
            if (WaitingForGoalDetails(now))
                goalDetailsWait ??= (frame, now);
            else
                ConfirmGoal(frame, now, hasRecording);
        }

        if (matchFlow.CanOfferQuietInterval(frame.Clock))
            QueueFlow(CommentaryScene.QuietSpell, frame.Clock, now, hasRecording);

        PublishDeferredVerdict(now, playing, hasRecording);
        if (pendingVerbalWarning != null && now - pendingVerbalWarning.QueuedAt >= 3)
        {
            var warning = pendingVerbalWarning;
            pendingVerbalWarning = null;
            var scene = ++confirmedVerbalWarnings % 4 == 0
                ? CommentaryScene.RefereeCardsInPocket : CommentaryScene.RefereeVerbalWarning;
            Queue(new CommentaryCue(scene, warning.Source, warning.Clock, now)
                { DiagnosticEventIndex = warning.DiagnosticEventIndex, DiagnosticId = warning.DiagnosticId }, hasRecording);
        }
        return TakeNext(now, playing);
    }

    private void QueueFlow(CommentaryScene scene, int clock, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (!pending.Any(item => item.Scene == scene && !HasExpired(item, now)))
            Queue(new CommentaryCue(scene, "match-flow", clock, now), hasRecording);
    }

    private string LateSavePosition(CommentaryScene scene, MatchSignal signal, MatchSnapshot frame, double now)
    {
        if (frame.HomeGoals < 0 || frame.AwayGoals < 0 || Math.Abs(frame.HomeGoals - frame.AwayGoals) > 1)
            return null;
        if (scene == CommentaryScene.PenaltySave)
        {
            var takerWasTrailing = signal.Team == "Away" && frame.HomeGoals > frame.AwayGoals ||
                signal.Team == "Home" && frame.AwayGoals > frame.HomeGoals;
            return takerWasTrailing ? "penaltysave/late-lead-protected" : "penaltysave/late-close";
        }
        if (scene is not (CommentaryScene.ShotSaved or CommentaryScene.HeldSave or CommentaryScene.TippedSave or
                CommentaryScene.ParriedSave or CommentaryScene.ShotSaveSequence or CommentaryScene.GreatSave or
                CommentaryScene.DifficultSave) ||
            recentGoal?.Clock == signal.Clock || unmatchedGoal?.Clock == signal.Clock ||
            frame.Signals.Any(inFrame => inFrame.Clock == signal.Clock && DirectScoringScene(inFrame.Code, inFrame.NativeAnyGoal).HasValue))
            return null;
        return frame.HomeGoals == frame.AwayGoals ? "latesave/level" : "latesave/one-goal";
    }

    private CommentaryDecision TakeNext(double now, bool playing, Predicate<CommentaryCue> permitted = null)
    {
        if (tacticalFrame is { } frame)
        {
            DiscardPending(cue => cue.TacticalContext.HasValue && !TacticalContentApplies(cue, frame),
                "智能解说已过时");
            var currentCue = playing && lastStartedCue?.Scene == current ? lastStartedCue : null;
            DiscardPending(cue => TacticalLineObsolete(cue, now, playing: currentCue),
                "智能解说不适合延后");
        }
        var protectingIntroduction = IsOpeningIntroductionPlaying(playing);
        DiscardPending(OutdatedPreparation, "动作已发生，撤销准备播报");
        DiscardPending(cue => !cue.TacticalContext.HasValue && HasExpired(cue, now), "待播已过期");
        DiscardPending(cue => cue.FirstCoveredPass.HasValue && cue.PossessionPhase != possessionPhase ||
            cue.Scene == CommentaryScene.QuietSpell && !matchFlow.CanOfferQuietInterval(cue.Clock), "走势所描述的局面已改变");
        DiscardPending(cue => PlaybackRepeatReason(cue, now) != null, "同类事件已有播报");
        DiscardPending(cue => RoutineIntervalReason(cue, now, "开播前"));
        var fastForwarding = tacticalFrame is { FastForwarding: true };
        DiscardPending(cue => IsHalftimeScene(cue.Scene) && (cue.QueuedAt < now || playing),
            "错过中场播报时机");
        var kickoffAfterIntroduction = !playing && introductionPlayed &&
            pending.Any(cue => cue.Scene == CommentaryScene.Kickoff);
        if (followUpOriginal != null && tacticalFrame is { } frameForFollowUp &&
            FollowUpApplies(followUpOriginal, frameForFollowUp))
            DiscardPending(cue => !IsPriorityPlayback(cue), "精彩接话窗口");
        var nextIndex = -1;
        CommentaryCue next = null;
        for (var i = 0; i < pending.Count + (readyTactical == null ? 0 : 1); i++)
        {
            var cue = i == pending.Count ? readyTactical : pending[i];
            var prepared = ReferenceEquals(cue, readyTactical);
            if (prepared && (playing || protectingIntroduction || kickoffAfterIntroduction ||
                tacticalFrame is not { FastForwarding: false, Mode: not MatchMode.Replay } readyFrame ||
                !TacticalContentApplies(cue, readyFrame) || TacticalLineObsolete(cue, now)))
                continue;
            var candidate = cue.Scene;
            if (fastForwarding && candidate != CommentaryScene.Kickoff && !IsFullTime(candidate) && !IsHalftimeScene(candidate) ||
                cue.QueuedAt + cue.PlaybackDelay > now ||
                IsAddedTime(candidate) && (goalUnderReview || penaltyUnderReview) ||
                WaitingForGoalDetails(now) && Priority(candidate) < 95 ||
                playing && candidate == CommentaryScene.RefereeCallsPlayerOver && lastStartedCue is { } foul &&
                    foul.Clock == cue.Clock && IsFoulCall(foul) ||
                protectingIntroduction && candidate == CommentaryScene.Kickoff ||
                kickoffAfterIntroduction && !CanInterruptLive(candidate))
                continue;
            if (!playing && !cue.ReplayOf.HasValue && now - lastPlaybackStarted < MinimumPlaybackGap &&
                !IsFullTime(candidate) && !IsHalftimeScene(candidate) && Priority(candidate) < 95)
                continue;
            if (MatchClosing.IsSignoff(candidate) && playing)
                continue;
            if ((permitted == null || permitted(cue)) &&
                (candidate != CommentaryScene.TacticalAnalysis || !playing && CanStartPreparedTactical(cue, now)) &&
                (!playing || IsFullTime(candidate) || IsHalftimeScene(candidate) ||
                    candidate == CommentaryScene.Kickoff && MatchIntroduction.IsLineupScene(current) || CanInterrupt(cue)) &&
                (next == null || QueuePriority(cue).CompareTo(QueuePriority(next)) > 0))
            {
                next = cue;
                nextIndex = i;
            }
        }
        if (next == null)
            return default;
        if (!ReferenceEquals(next, readyTactical))
            pending.RemoveAt(nextIndex);
        selectedCue = next;
        if (protectingIntroduction)
            DiscardPending(cue => cue.Scene == CommentaryScene.Kickoff, "高优先级比赛事件接管开场");
        current = next.Scene;
        currentFromGoalReplay = next.ReplayOf.HasValue;
        return new CommentaryDecision(next);
    }

    private CommentaryDecision DuringReplay(MatchSnapshot frame, double now, bool playing, bool enteredReplay,
        Func<CommentaryCue, bool> hasRecording)
    {
        DiscardPending(cue => cue.ReplayOf is { } replay
            ? playedReplays.Contains(replay) || !WithinReplay(frame, replay) || goalUnderReview
            : !IsFullTime(cue.Scene) && !(goalUnderReview && IsGoalReview(cue.Scene)) &&
              cue.Scene is not (CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal), "进入回放");
        if (pending.Any(cue => cue.ReplayOf.HasValue))
            return TakeNext(now, false, cue => cue.ReplayOf.HasValue);
        if (enteredReplay && recentOffside is { } offside && now - offside.At < 20 &&
            Math.Abs((long)frame.Clock - offside.Clock) <= 96 && (recentGoal == null || recentGoal.Clock < offside.Clock))
        {
            var replay = new ReplayEvent(offside.Index, offside.Clock, Offside: true);
            if (!playedReplays.Contains(replay))
            {
                Queue(new CommentaryCue(CommentaryScene.OffsideReplay, "offside-replay", frame.Clock, now)
                    { ReplayOf = replay }, hasRecording);
                var decision = TakeNext(now, false, cue => cue.ReplayOf == replay);
                if (decision.Next != null)
                    return decision;
            }
        }
        var goalReplay = recentGoal == null ? (ReplayEvent?)null : new ReplayEvent(recentGoal.SignalIndex, recentGoal.Clock);
        if (enteredReplay && !goalUnderReview && goalReplay is { } goal && now - recentGoal.QueuedAt < 45 &&
            WithinReplay(frame, goal) && !playedReplays.Contains(goal))
        {
            var scene = ReplayScene(frame, now);
            var reviewed = now - recentGoalReviewAt < 20;
            var setPiece = reviewed ? null : recentGoalSetPiece;
            var woodwork = reviewed ? null : recentGoalWoodwork;
            var late = recentGoal.Clock >= 21000;
            string position = null;
            if (late && recentGoalTeamKnown)
            {
                if (scene == CommentaryScene.PenaltyGoalReplay)
                    position = PenaltyReplayPosition(frame);
                else if (scene is not (CommentaryScene.HatTrickReplay or CommentaryScene.LandmarkGoalReplay or
                    CommentaryScene.FirstGoalForClubReplay) && recentGoalScorerLead is 0 or 1)
                {
                    scene = CommentaryScene.GoalReplay;
                    var result = recentGoalScorerLead == 0 ? "equaliser" : "lead";
                    position = setPiece == null ? $"goalreplay/decisive/{result}" : $"goalreplay/late-set-piece/{setPiece}-{result}";
                }
            }
            if (position == null && woodwork != null && (!IsHighImportanceReplay(scene) || late && scene == CommentaryScene.LateGoalReplay))
            {
                scene = CommentaryScene.GoalReplay;
                position = "goalreplay/" + woodwork + (late ? "/late" : "");
            }
            if (position == null && setPiece != null && !IsHighImportanceReplay(scene))
            {
                scene = CommentaryScene.GoalReplay;
                position = "goalreplay/" + setPiece;
            }
            position ??= (scene, woodwork, recentGoal.Scene) switch
            {
                (CommentaryScene.HatTrickReplay, "woodwork/post", _) => "goalreplay/combinations/hattrick-post",
                (CommentaryScene.HatTrickReplay, _, CommentaryScene.VolleyGoal) => "goalreplay/combinations/hattrick-volley",
                (CommentaryScene.LandmarkGoalReplay, "woodwork/post", _) => "goalreplay/combinations/landmark-post",
                (CommentaryScene.LandmarkGoalReplay, _, CommentaryScene.LongRangeGoal) => "goalreplay/combinations/landmark-long-range",
                _ => null,
            };
            var cue = ReplayCandidate(frame.Clock, now, goal, scene, position, hasRecording);
            if (cue != null)
            {
                Queue(cue, hasRecording);
                var decision = TakeNext(now, false, candidate => candidate.ReplayOf == goal);
                if (decision.Next != null)
                    return decision;
            }
        }
        if (goalUnderReview && !playing)
            return TakeNext(now, false, cue => IsGoalReview(cue.Scene));
        if (!playing)
        {
            PublishDeferredVerdict(now, false, hasRecording);
            return TakeNext(now, false, cue => cue.Scene is CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal);
        }
        return new CommentaryDecision(null, fadeCurrent: playing && !currentFromGoalReplay && !IsSecondHalfRestart(current) &&
            !IsFullTime(current) && !(goalUnderReview && IsGoalReview(current)));
    }

    private string PenaltyReplayPosition(MatchSnapshot frame) => recentGoalScorerLead switch
    {
        0 => "penaltygoalreplay/late-equaliser",
        1 when frame.IsFinal => "penaltygoalreplay/late-final-lead",
        1 when frame.IsCup => "penaltygoalreplay/late-cup-lead",
        1 => "penaltygoalreplay/late-lead",
        _ => null,
    };

    private static bool IsHighImportanceReplay(CommentaryScene scene) => scene is CommentaryScene.HatTrickReplay or
        CommentaryScene.WinningGoalReplay or CommentaryScene.QuickGoalsReplay or CommentaryScene.SecondGoalReplay or
        CommentaryScene.FirstGoalForClubReplay or CommentaryScene.VarGoalReplay or CommentaryScene.LandmarkGoalReplay or
        CommentaryScene.EqualiserGoalReplay or CommentaryScene.LateComfortableGoalReplay or CommentaryScene.LateComebackGoalReplay or
        CommentaryScene.LateTwoGoalLeadReplay or CommentaryScene.LateGoalReplay or CommentaryScene.AddingInsultToInjury;

    private void RecordSpokenGoalVerdict()
    {
        if (recentGoal != null && recentGoalReviewIndex is int verdictIndex && spokenGoalVerdicts.Contains(verdictIndex))
            spokenGoals.TryAdd(new ReplayEvent(recentGoal.SignalIndex, recentGoal.Clock), GoalCoverage.None);
    }

    private void RecordOffside(MatchSignal signal, double now, bool reviewVerdict = false)
    {
        var shotIndex = WithinWindow(signal.Clock, lastShotClock, ReviewWindow) ? lastShotIndex : null;
        if (recentOffside is { } previous)
        {
            var newAction = lastShotClock is int shotClock && shotClock > previous.Clock && shotClock <= signal.Clock ||
                previous.ShotIndex.HasValue && shotIndex.HasValue && previous.ShotIndex != shotIndex ||
                !reviewVerdict && OpposingMatchTeams(previous.Team, signal.Team);
            if (!newAction && (previous.Clock == signal.Clock || reviewVerdict && InSameReview(signal.Clock, previous.Clock)))
            {
                if (reviewVerdict)
                    recentOffside = (previous.Index, previous.Clock, now, previous.Team, previous.ShotIndex);
                return;
            }
        }
        recentOffside = (signal.Index, signal.Clock, now, signal.Team, shotIndex);
    }

    private static bool WithinReplay(MatchSnapshot frame, ReplayEvent replay) =>
        Math.Abs((long)frame.Clock - replay.Clock) <= 96;

    private CommentaryCue ReplayCandidate(int clock, double now, ReplayEvent goal, CommentaryScene scene, string position,
        Func<CommentaryCue, bool> hasRecording)
    {
        var method = ScoringReplay(recentGoal.Scene);
        if (!spokenGoals.TryGetValue(goal, out var spoken))
        {
            var ordinary = new CommentaryCue(scene, "goal-replay", clock, now, position) { ReplayOf = goal };
            if (method != scene && method != CommentaryScene.GoalReplay)
            {
                var alternative = new CommentaryCue(method, "goal-replay", clock, now, exactPositionOnly: true) { ReplayOf = goal };
                if (hasRecording(alternative))
                {
                    if (!hasRecording(ordinary))
                        return alternative;
                    ordinary.PlaybackFallback = alternative;
                }
            }
            return ordinary;
        }
        var candidates = new[]
        {
            (Scene: scene, Position: position),
            (Scene: scene, Position: (string)null),
            (Scene: method, Position: (string)null),
        };
        CommentaryCue first = null;
        CommentaryCue last = null;
        foreach (var candidate in candidates.Distinct())
        {
            if (candidate.Scene == CommentaryScene.GoalReplay && candidate.Scene != scene)
                continue;
            var facts = CoverageOf(candidate.Scene, candidate.Position);
            if ((facts & ~spoken) == GoalCoverage.None)
                continue;
            var cue = new CommentaryCue(candidate.Scene, "goal-replay", clock, now, candidate.Position, exactPositionOnly: true)
            {
                ReplayOf = goal,
            };
            if (!hasRecording(cue))
            {
                ReportDedicatedMissing(cue, fallback: false);
                continue;
            }
            if (first == null)
                first = cue;
            else
                last.PlaybackFallback = cue;
            last = cue;
        }
        return first;
    }

    private static GoalCoverage CoverageOf(CommentaryScene scene, string position)
    {
        var coverage = scene switch
        {
            CommentaryScene.OwnGoal or CommentaryScene.HeaderGoal or CommentaryScene.LongRangeGoal or
            CommentaryScene.PenaltyGoal or CommentaryScene.VolleyGoal or CommentaryScene.SoloRunGoal or
            CommentaryScene.OwnGoalReplay or CommentaryScene.HeaderGoalReplay or CommentaryScene.LongRangeGoalReplay or
            CommentaryScene.PenaltyGoalReplay or CommentaryScene.VolleyGoalReplay or CommentaryScene.SoloRunGoalReplay => GoalCoverage.Method,
            CommentaryScene.CounterAttackGoal or CommentaryScene.CrossGoal or CommentaryScene.ReboundGoal or
            CommentaryScene.ThroughBallGoal or CommentaryScene.LongPassGoal or CommentaryScene.CounterAttackGoalReplay or
            CommentaryScene.CrossGoalReplay or CommentaryScene.ReboundGoalReplay or CommentaryScene.ThroughBallGoalReplay or
            CommentaryScene.LongPassGoalReplay or CommentaryScene.GreatTeamGoalReplay or CommentaryScene.GreatAssistReplay or
            CommentaryScene.GreatMoveReplay => GoalCoverage.BuildUp,
            CommentaryScene.AggregateGoalContext or CommentaryScene.GoAheadGoal or CommentaryScene.GoalPullsOneBack or
            CommentaryScene.LateGameOutOfReach or CommentaryScene.AddingInsultToInjury or CommentaryScene.EqualiserGoalReplay or
            CommentaryScene.LateComebackGoalReplay or CommentaryScene.LateComfortableGoalReplay or CommentaryScene.LateTwoGoalLeadReplay or
            CommentaryScene.QuickEqualiser or CommentaryScene.EarlyEqualiser or CommentaryScene.MidFirstHalfEqualiser or
            CommentaryScene.FirstHalfEqualiser or CommentaryScene.SecondHalfEqualiser or CommentaryScene.LateEqualiser => GoalCoverage.Score,
            CommentaryScene.EarlyGoalContext or CommentaryScene.FirstHalfGoalContext or CommentaryScene.SecondHalfGoalContext or
            CommentaryScene.LateGoalContext or CommentaryScene.EarlyGoalReplay or CommentaryScene.LateGoalReplay => GoalCoverage.Timing,
            CommentaryScene.HatTrickReplay or CommentaryScene.WinningGoalReplay or CommentaryScene.QuickGoalsReplay or
            CommentaryScene.SecondGoalReplay or CommentaryScene.FirstGoalForClubReplay or CommentaryScene.LandmarkGoalReplay => GoalCoverage.Milestone,
            _ => GoalCoverage.None,
        };
        if (position == null)
            return coverage;
        if (position.StartsWith("goalreplay/decisive/", StringComparison.Ordinal) ||
            position.StartsWith("goalreplay/late-set-piece/", StringComparison.Ordinal) ||
            position.StartsWith("penaltygoalreplay/late-", StringComparison.Ordinal))
            coverage |= GoalCoverage.Score;
        if (position.StartsWith("goalreplay/woodwork/", StringComparison.Ordinal))
            coverage |= GoalCoverage.Woodwork;
        if (position.StartsWith("goalreplay/late-set-piece/", StringComparison.Ordinal) ||
            position.StartsWith("goalreplay/corner", StringComparison.Ordinal) ||
            position.StartsWith("goalreplay/freekick", StringComparison.Ordinal) ||
            position.StartsWith("goalreplay/direct-freekick", StringComparison.Ordinal))
            coverage |= GoalCoverage.SetPiece;
        return coverage;
    }

    private CommentaryScene ReplayScene(MatchSnapshot frame, double now)
    {
        if (HasReplayMarker(CommentaryScene.HatTrickReplay, now, 45))
            return CommentaryScene.HatTrickReplay;
        if (HasReplayMarker(CommentaryScene.WinningGoalReplay, now, 45))
            return CommentaryScene.WinningGoalReplay;
        if (recentGoal.Scene == CommentaryScene.PenaltyGoal)
            return CommentaryScene.PenaltyGoalReplay;
        foreach (var milestone in GoalMilestones)
            if (HasReplayMarker(milestone, now, 45))
                return milestone;
        if (now - recentGoalReviewAt < 20)
            return CommentaryScene.VarGoalReplay;
        if (recentGoalEqualised)
            return CommentaryScene.EqualiserGoalReplay;

        var specialised = ScoringReplay(recentGoal.Scene);
        var minute = Math.Max(1, recentGoal.Clock / 250 + 1);
        if (frame.Aggregate.HasValue)
            return minute >= 85 ? CommentaryScene.LateGoalReplay : specialised;
        if (specialised != CommentaryScene.GoalReplay)
            return specialised;
        if (minute <= 10)
            return CommentaryScene.EarlyGoalReplay;
        if (minute < 85)
        {
            foreach (var buildUp in GoalBuildUpMarkers)
                if (HasReplayMarker(buildUp, now, 20))
                    return buildUp;
            return CommentaryScene.GoalReplay;
        }
        if (frame.IsCup && recentGoalScorerLead > 0)
            return CommentaryScene.AddingInsultToInjury;
        return recentGoalScorerLead switch
        {
            -1 or -2 => CommentaryScene.LateComebackGoalReplay,
            >= 3 => CommentaryScene.LateComfortableGoalReplay,
            2 => CommentaryScene.LateTwoGoalLeadReplay,
            _ => CommentaryScene.LateGoalReplay,
        };
    }

    private static CommentaryScene ScoringReplay(CommentaryScene scene) => scene switch
    {
        CommentaryScene.OwnGoal => CommentaryScene.OwnGoalReplay,
        CommentaryScene.HeaderGoal => CommentaryScene.HeaderGoalReplay,
        CommentaryScene.LongRangeGoal => CommentaryScene.LongRangeGoalReplay,
        CommentaryScene.CounterAttackGoal => CommentaryScene.CounterAttackGoalReplay,
        CommentaryScene.CrossGoal => CommentaryScene.CrossGoalReplay,
        CommentaryScene.ReboundGoal => CommentaryScene.ReboundGoalReplay,
        CommentaryScene.ThroughBallGoal => CommentaryScene.ThroughBallGoalReplay,
        CommentaryScene.LongPassGoal => CommentaryScene.LongPassGoalReplay,
        CommentaryScene.VolleyGoal => CommentaryScene.VolleyGoalReplay,
        CommentaryScene.SoloRunGoal => CommentaryScene.SoloRunGoalReplay,
        _ => CommentaryScene.GoalReplay,
    };

    private bool TrackGoalSignal(MatchSignal signal, MatchSnapshot frame, double now, MatchSignal? attempt)
    {
        if (TrackGoalReplayMarker(signal, frame, now, out var scoringMilestone) && !scoringMilestone)
            return true;
        ObserveGoalOrigin(signal);
        var volley = attempt is { } action && IsVolley(action.Code);
        var scoringScene = scoringMilestone ? CompositeGoal(signal.Clock, now, volley) : ScoringScene(signal, now, volley);
        if (scoringScene.HasValue)
        {
            deferredGoalVerdict = null;
            if (recentGoal?.Clock == signal.Clock && !scoreIncreasedFromBaseline)
                return true;
            if (goalConsultation is { } consultation && InSameReview(signal.Clock, consultation.Clock) &&
                WithinWindow(signal.Clock, lastShotClock, 8) && !HasPenaltyConsultation(frame, consultation.Clock))
                HoldGoalForReview();
            var goalDetail = GoalSignalDetail(signal.Code);
            if (unmatchedGoal?.Clock != signal.Clock)
            {
                firstGoalSignalAt = now;
                goalDetailsWait = null;
                unmatchedGoalShot = lastShotIndex is int shotIndex && shotIndex < signal.Index &&
                    WithinWindow(signal.Clock, lastShotClock, 8) ? (shotIndex, lastShotClock.Value) : null;
                unmatchedGoalSetPiece = activeSetPiece is { } piece && piece.Team == signal.Team &&
                    WithinWindow(signal.Clock, piece.Clock, 24) ? (piece.Kind, piece.Team) : null;
                unmatchedGoalWoodwork = activeWoodwork is { } woodwork && woodwork.Team == signal.Team &&
                    WithinWindow(signal.Clock, woodwork.Clock, 12) ? (woodwork.Position, woodwork.Team) : null;
                activeSetPiece = null;
                activeWoodwork = null;
            }
            var previousDetail = unmatchedGoal is { } candidate ? GoalSignalDetail(candidate.Code) : 0;
            if (unmatchedGoal?.Clock != signal.Clock || unmatchedGoalIsMilestone && !scoringMilestone || goalDetail > previousDetail ||
                goalDetail == 0 && previousDetail == 0 && !IsExplicitGoal(unmatchedGoalScene) &&
                    IsExplicitGoal(scoringScene.Value))
            {
                unmatchedGoal = signal;
                unmatchedGoalIsMilestone = scoringMilestone;
                unmatchedGoalScene = scoringScene.Value;
                unmatchedFinish = scoringScene == CommentaryScene.ShotGoalSequence ? attempt : null;
            }
            cornerDeliveryClock = null;
            lastPassResolutionClock = signal.Clock;
            EndPassingSequence();
            return true;
        }
        return false;
    }

    internal static bool IsBoundaryGoalSignal(string code, bool nativeAnyGoal) =>
        GoalMilestone(code).HasValue || code != "EventIllegalGoalOne" && DirectScoringScene(code, nativeAnyGoal).HasValue;

    private static CommentaryScene? GoalMilestone(string code) => code switch
    {
        "EventTwoGoalsInXMinutesForTeam" => CommentaryScene.QuickGoalsReplay,
        "EventPlayerSecondGoal" => CommentaryScene.SecondGoalReplay,
        "EventFirstEverGoalForClub" => CommentaryScene.FirstGoalForClubReplay,
        "EventLandmarkGoalForClubSeason" => CommentaryScene.LandmarkGoalReplay,
        _ => null,
    };

    private bool TrackGoalReplayMarker(MatchSignal signal, MatchSnapshot frame, double now, out bool scoringMilestone)
    {
        scoringMilestone = false;
        var milestone = GoalMilestone(signal.Code);
        CommentaryScene? marker = milestone ?? (signal.Code switch
        {
            "EventHatTrick" => CommentaryScene.HatTrickReplay,
            "EventWinningGoal" when signal.Clock >= 21250 && Math.Abs(frame.HomeGoals - frame.AwayGoals) == 1 => CommentaryScene.WinningGoalReplay,
            "EventGreatTeamGoal" or "EventGoodTeamGoal" => CommentaryScene.GreatTeamGoalReplay,
            "EventGreatAssist" => CommentaryScene.GreatAssistReplay,
            "EventGreatMove" => CommentaryScene.GreatMoveReplay,
            _ => null,
        });
        if (!marker.HasValue)
            return signal.Code == "EventWinningGoal";
        scoringMilestone = milestone.HasValue && WithinWindow(signal.Clock, lastShotClock, 8) &&
            !(recentGoal is { } scored && WithinWindow(signal.Clock, scored.Clock, 8));
        if (!goalReplayMarkers.TryGetValue(marker.Value, out var previous) || previous.Clock != signal.Clock)
            goalReplayMarkers[marker.Value] = (signal.Clock, now);
        return true;
    }

    private bool HasReplayMarker(CommentaryScene scene, double now, int seconds) =>
        goalReplayMarkers.TryGetValue(scene, out var marker) && marker.Clock == recentGoal.Clock && now - marker.ObservedAt < seconds;

    private bool ClosingTakesPriority => finalWhistleClaimed && (IsFullTime(current) || pending.Any(cue => IsFullTime(cue.Scene)));

    private CommentaryDecision FinishMatch(double now, bool playing)
    {
        var decision = ClosingTakesPriority ? TakeNext(now, playing, cue => IsFullTime(cue.Scene)) : TakeNext(now, playing);
        return decision.Next != null ? decision : new CommentaryDecision(null,
            fadeCurrent: playing && tacticalFrame is not { FastForwarding: true } &&
                         tacticalFrame?.Clock != tacticalIntervalClock &&
                         current != CommentaryScene.TacticalAnalysis && !IsOpeningIntroductionPlaying(playing) &&
                         !IsFullTime(current) && !IsSecondHalfRestart(current) &&
                         !(current.HasValue && IsHalftimeScene(current.Value)));
    }

    private bool HandleShootout(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        var inShootout = shootout.Started;
        var kick = shootout.NextKick;
        if (!shootout.Observe(signal, frame, out var scene, out var followUp))
            return false;
        if (!inShootout && shootout.Started)
        {
            DiscardPending(_ => true, "进入点球大战");
            finalWhistleClaimed = false;
        }
        if (IsShootoutConclusion(scene))
            DiscardPending(_ => true, "点球大战已分胜负");
        var publishAt = now;
        if (scene is CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed or CommentaryScene.PenaltySave)
        {
            DiscardPending(cue => IsShootoutSetup(cue.Scene) && cue.ShootoutKick == kick, "这一脚点球已有结果");
            publishAt += 0.2;
        }
        else if (IsShootoutSetup(scene))
            DiscardPending(cue => IsShootoutSetup(cue.Scene) && cue.ShootoutKick == kick, "这一脚点球已有更明确的准备播报");
        if (scene.HasValue)
        {
            var position = scene.Value switch
            {
                CommentaryScene.ShootoutFirstKick => "shootoutfirstkick/run-up",
                CommentaryScene.ShootoutKick => "shootoutkick/run-up",
                CommentaryScene.ShootoutMustScoreKick when frame.IsFinal => "shootoutmustscorekick/final",
                CommentaryScene.ShootoutDecidingKick when frame.IsFinal => "shootoutdecidingkick/final",
                _ => null,
            };
            var outcome = new CommentaryCue(scene.Value, signal.Code, signal.Clock, publishAt, position)
            {
                SignalIndex = signal.Index,
                ShootoutKick = kick,
                Team = signal.Team,
                Actor = CalloutActor.From(signal, scene.Value),
                Shooter = scene == CommentaryScene.PenaltySave ? shootout.TakerFor(kick) : null,
            };
            var detail = followUp is { } detailScene ? ShootoutResultDetail(detailScene, outcome) : null;
            if (detail?.AudioPosition == PenaltyShootout.LegacyFirstSave)
            {
                var keeper = ExactPositionCue(detail.Scene, detail.Source, detail.Clock, detail.QueuedAt,
                    PenaltyShootout.FirstSave, detail.DiagnosticEventIndex);
                QueuePreferred(outcome, hasRecording, hasRecording(detail) ? detail : null, keeper);
            }
            else
                QueuePreferred(outcome, hasRecording, detail);
        }
        return true;
    }

    private static CommentaryCue ShootoutResultDetail(CommentaryScene scene, CommentaryCue outcome)
    {
        if (scene == CommentaryScene.ShootoutFirstMiss && outcome.Scene == CommentaryScene.ShootoutMissed)
            return new CommentaryCue(scene, outcome.Source, outcome.Clock, outcome.QueuedAt)
                { DiagnosticEventIndex = outcome.DiagnosticEventIndex ?? outcome.SignalIndex };
        var result = outcome.Scene switch
        {
            CommentaryScene.ShootoutScored => "scored",
            CommentaryScene.PenaltySave => "saved",
            _ => "missed",
        };
        return ExactPositionCue(scene, outcome.Source, outcome.Clock, outcome.QueuedAt,
            $"{RecordingCatalog.DefaultPosition(scene)}/result-{result}", outcome.DiagnosticEventIndex ?? outcome.SignalIndex);
    }

    private bool HandleTrophy(MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (trophyStarted)
            return pending.Any(cue => cue.Scene == CommentaryScene.TrophyLift) || current == CommentaryScene.TrophyLift;
        if (frame.Clock < 22000 || frame.Mode == MatchMode.Replay)
            return false;
        if (frame.TrophyShowing)
        {
            trophyStarted = true;
            DiscardPending(cue => !IsFullTime(cue.Scene), "颁奖画面已开始");
            var liftPosition = MatchClosing.TrophyPosition(frame);
            if (liftPosition != "trophycelebration/beat-2" && !hasRecording(
                ExactPositionCue(CommentaryScene.TrophyLift, "trophy-ceremony", frame.Clock, now + 25, liftPosition)))
            {
                var fallback = ExactPositionCue(CommentaryScene.TrophyLift, "trophy-ceremony", frame.Clock, now + 25,
                    "trophycelebration/beat-2");
                ReportDedicatedMissing(ExactPositionCue(CommentaryScene.TrophyLift, "trophy-ceremony", frame.Clock,
                    now + 25, liftPosition), hasRecording(fallback));
                liftPosition = "trophycelebration/beat-2";
            }
            AddTrophyBeat("trophycelebration/beat-1", 0);
            AddTrophyBeat(liftPosition, 25);
            AddTrophyBeat("trophycelebration/beat-3", 39);
            AddTrophyBeat("trophycelebration/beat-4", 45);
        }
        else if (!shootout.Started && !trophyWinnerAnnounced &&
                 frame.Signals.Any(signal => signal.Code == "EventWonCompetition"))
        {
            trophyWinnerAnnounced = true;
            DiscardPending(cue => !IsFullTime(cue.Scene), "收到夺冠结果");
            AddTrophyBeat("trophycelebration/beat-0", 0);
        }
        return trophyStarted || pending.Any(cue => cue.Scene == CommentaryScene.TrophyLift) || current == CommentaryScene.TrophyLift;

        void AddTrophyBeat(string position, double delay) =>
            Queue(ExactPositionCue(CommentaryScene.TrophyLift, "trophy-ceremony", frame.Clock, now + delay, position), hasRecording);
    }

    private bool HandleGoalLine(MatchSnapshot frame, double now, bool playing, Func<CommentaryCue, bool> hasRecording,
        out CommentaryDecision decision)
    {
        const string source = "goal-line-technology";
        if (pending.Any(cue => cue.Source == source))
        {
            decision = TakeNext(now, playing, cue => cue.Source == source);
            return true;
        }
        foreach (var signal in frame.Signals)
        {
            if (!MatchSignal.IsGoalLineNoGoal(signal.Code) || signal.Clock == lastGoalLineSequenceClock ||
                !seen.Add((signal.Index, signal.Clock, signal.Code)))
                continue;
            lastGoalLineSequenceClock = signal.Clock;
            tacticalVerdicts.Add((VideoReviewEvent.OffsideConfirmed, signal.Clock, signal.Index, lastShotClock));
            DiscardUnconfirmedGoal();
            Queue(ExactPositionCue(CommentaryScene.DisallowedGoal, source, signal.Clock, now,
                "goallinetechnology/sequence/no-goal", signal.Index), hasRecording);
            decision = TakeNext(now, playing, cue => cue.Source == source);
            return true;
        }
        decision = default;
        return false;
    }

    private static CommentaryCue ExactPositionCue(CommentaryScene scene, string source, int clock, double at, string position,
        int? diagnosticEventIndex = null) =>
        new(scene, source, clock, at, position, exactPositionOnly: true) { DiagnosticEventIndex = diagnosticEventIndex };

    private bool HandleExtraTime(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        CommentaryScene scene;
        if (signal.Code == "EventHalfTimeExtraTime")
        {
            if (extraTimeIntervalReached)
                return true;
            extraTimeStarted = extraTimeIntervalReached = true;
            tacticalIntervalClock = frame.Clock;
            scene = CommentaryScene.ExtraTimeInterval;
        }
        else if (MatchSignal.IsFinalResult(signal.Code) && signal.Clock >= 22500 &&
                 (frame.Aggregate is { } score ? score.Home == score.Away : frame.IsCup && frame.HomeGoals == frame.AwayGoals))
        {
            if (!frame.IsFinal && !frame.Aggregate.HasValue)
            {
                if (signal.Code == "EventEndOfNinetyMinutes" && !extraTimeStarted)
                {
                    waitingForCupContinuation = true;
                    return true;
                }
                return waitingForCupContinuation && signal.Code != "EventFinalWhistle";
            }
            if (extraTimeStarted)
                return true;
            extraTimeStarted = true;
            scene = CommentaryScene.ExtraTimeStart;
        }
        else if (waitingForCupContinuation && MatchSignal.IsKickoff(signal.Code) && signal.Clock >= 22500)
        {
            waitingForCupContinuation = false;
            extraTimeStarted = true;
            extraTimeFirstKickoffClock = signal.Clock;
            scene = CommentaryScene.ExtraTimeStart;
        }
        else if (extraTimeStarted && MatchSignal.IsKickoff(signal.Code) && signal.Clock >= 22500)
        {
            if (!extraTimeIntervalReached)
            {
                extraTimeFirstKickoffClock ??= signal.Clock;
                return extraTimeFirstKickoffClock == signal.Clock;
            }
            if (extraTimeSecondKickoffClock.HasValue)
                return extraTimeSecondKickoffClock == signal.Clock;
            extraTimeSecondKickoffClock = signal.Clock;
            scene = CommentaryScene.ExtraTimeSecondHalf;
        }
        else
            return false;

        DiscardPending(_ => true, "进入加时阶段");
        finalWhistleClaimed = false;
        Queue(new CommentaryCue(scene, signal.Code, signal.Clock, now) { DiagnosticEventIndex = signal.Index }, hasRecording);
        return true;
    }

    private static bool IsExtraTime(CommentaryScene? scene) => scene is CommentaryScene.ExtraTimeStart or
        CommentaryScene.ExtraTimeInterval or CommentaryScene.ExtraTimeSecondHalf;

    private static bool IsShootoutConclusion(CommentaryScene? scene) => scene is CommentaryScene.ShootoutWon or
        CommentaryScene.ShootoutLost or CommentaryScene.ShootoutAdvances or CommentaryScene.ShootoutTournamentWon;

    private static bool IsShootoutSetup(CommentaryScene? scene) => scene is CommentaryScene.ShootoutFirstKick or
        CommentaryScene.ShootoutKick or CommentaryScene.ShootoutMustScoreKick or CommentaryScene.ShootoutDecidingKick or
        CommentaryScene.ShootoutSuddenDeath;

    private void QueueFinalWhistle(MatchSnapshot frame, MatchSignal signal, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (frame.IsDomesticLeague && frame.League is { } league && signal.Code != "EventThrillingMatch")
        {
            var difference = league.UserIsHome ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
            var result = difference > 0 ? "win" : difference < 0 ? "loss" : "draw";
            recentLeagueResults[(league.TeamId, league.CompetitionId, league.DivisionId, league.Season)] = (league.MatchId, result);
        }
        if (finalWhistleClaimed)
            return;
        finalWhistleClaimed = true;
        waitingForCupContinuation = false;
        pendingVerbalWarning = null;
        deferredGoalVerdict = null;
        DiscardPending(cue => cue.Scene != CommentaryScene.TrophyLift, "终场结束常规播报");
        if (frame.Aggregate is { } aggregate)
        {
            Queue(new CommentaryCue(CommentaryScene.AggregateFullTime, signal.Code, signal.Clock, now,
                AggregateCommentary.Position(CommentaryScene.AggregateFullTime, aggregate)) { DiagnosticEventIndex = signal.Index }, hasRecording);
            Queue(new CommentaryCue(MatchClosing.Signoff(frame), signal.Code, signal.Clock, now)
                { DiagnosticEventIndex = signal.Index }, hasRecording);
            return;
        }
        var scoreScene = FullTimeScene(frame.HomeGoals, frame.AwayGoals);
        if (scoreScene == CommentaryScene.FullTimeLevel && MatchClosing.CombinedDraw(frame) is { } combined)
        {
            var exactClosing = ExactPositionCue(combined, signal.Code, signal.Clock, now,
                RecordingCatalog.DefaultPosition(combined), signal.Index);
            if (hasRecording(exactClosing))
            {
                Queue(exactClosing, hasRecording);
                return;
            }
            ReportDedicatedMissing(exactClosing, hasRecording(new CommentaryCue(scoreScene, signal.Code, frame.Clock, now)));
        }
        Queue(new CommentaryCue(scoreScene, signal.Code, signal.Clock, now) { DiagnosticEventIndex = signal.Index }, hasRecording);
        Queue(new CommentaryCue(MatchClosing.Signoff(frame), signal.Code, signal.Clock, now)
            { DiagnosticEventIndex = signal.Index }, hasRecording);
    }

    private void QueueRecentForm(MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (!frame.IsDomesticLeague || frame.League is not { } league ||
            !recentLeagueResults.TryGetValue((league.TeamId, league.CompetitionId, league.DivisionId, league.Season), out var previous) ||
            league.MatchId == previous.MatchId)
            return;
        var side = league.UserIsHome ? "home" : "away";
        Queue(ExactPositionCue(CommentaryScene.RecentForm, "last-league-result", frame.Clock, now,
            $"recentform/{side}/{previous.Result}"), hasRecording);
    }

    private void ObserveScore(MatchSnapshot frame)
    {
        var scoreTotal = frame.HomeGoals + frame.AwayGoals;
        var previousGoalTotal = previousScore.Home + previousScore.Away;
        if (frame.HomeGoals < previousScore.Home || frame.AwayGoals < previousScore.Away)
            DiscardUnconfirmedGoal();
        else if (scoreTotal > previousGoalTotal)
        {
            scoreIncreasedFromBaseline = hasScoreBaseline && scoreTotal == previousGoalTotal + 1 &&
                frame.HomeGoals >= previousScore.Home && frame.AwayGoals >= previousScore.Away;
            unmatchedScoreClock = frame.Clock;
            scoreBeforeGoal = previousScore;
            aggregateBeforeGoal = previousAggregate;
        }
        previousScore = (frame.HomeGoals, frame.AwayGoals);
        previousAggregate = frame.Aggregate;
        hasScoreBaseline = true;
    }

    private bool CanConfirmGoal(MatchSnapshot frame)
    {
        if (goalUnderReview || unmatchedScoreClock is not int scoreClock || unmatchedGoal is not { } goal)
            return false;
        var boundary = frame.Mode == MatchMode.Idle;
        var window = boundary ? 96 : 60;
        return Math.Abs((long)goal.Clock - scoreClock) <= window && WithinWindow(frame.Clock, scoreClock, window) &&
            (!boundary && !unmatchedGoalIsMilestone || scoreIncreasedFromBaseline) &&
            (!boundary || !WasRejectedAtBoundary(goal.Clock)) &&
            (goal.Team is not ("Home" or "Away") || unmatchedGoalScene == CommentaryScene.OwnGoal ||
                goal.Team == ScoringTeam(frame));
    }

    private string ScoringTeam(MatchSnapshot frame) => frame.HomeGoals > scoreBeforeGoal.Home ? "Home" : "Away";

    internal bool CanCarryBoundaryGoal(MatchSnapshot frame, CommentaryCue cue, double now) =>
        frame.Mode == MatchMode.Idle && cue != null &&
        WithinWindow(frame.Clock, cue.Clock, 96) && !HasExpired(cue, now) &&
        (IsReviewVerdict(MatchSignal.ReviewEvent(cue.Source)) ||
            goalAcrossBoundary is { } confirmed && ReferenceEquals(cue, confirmed.Cue) &&
            (frame.HomeGoals, frame.AwayGoals) == (confirmed.Home, confirmed.Away) &&
            (!IsScoredGoal(cue.Scene) || !goalUnderReview && !WasRejectedAtBoundary(cue.Clock)));

    internal bool WaitingForGoalDetails(double now) =>
        unmatchedScoreClock is int scoreClock && unmatchedGoal is { } goal &&
        Math.Abs((long)goal.Clock - scoreClock) <= 60 && !goalUnderReview &&
        !(videoConfirmedGoal is { } confirmed && Math.Abs((long)goal.Clock - confirmed.Clock) <= 60) &&
        GoalSignalDetail(goal.Code) < 2 && now - firstGoalSignalAt < GoalDetailWait;

    private void ConfirmGoal(MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        var scoreTotal = frame.HomeGoals + frame.AwayGoals;
        var goal = unmatchedGoal.Value;
        var scoreConfirmedAt = goalDetailsWait?.Since ?? now;
        goalDetailsWait = null;
        var scoringTeam = ScoringTeam(frame);
        lastScoringTeam = scoringTeam;
        recentGoalScorerLead = scoringTeam == "Home" ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
        recentGoalTeamKnown = goal.Team == scoringTeam;
        recentGoalEqualised = frame.HomeGoals == frame.AwayGoals && scoreBeforeGoal.Home != scoreBeforeGoal.Away;
        recentGoalSetPiece = unmatchedGoalScene != CommentaryScene.OwnGoal && unmatchedGoalSetPiece is { } piece &&
            piece.Team == scoringTeam ? piece.Kind : null;
        recentGoalWoodwork = unmatchedGoalScene != CommentaryScene.OwnGoal && unmatchedGoalWoodwork is { } woodwork &&
            woodwork.Team == scoringTeam ? woodwork.Position : null;
        unmatchedGoalSetPiece = null;
        unmatchedGoalWoodwork = null;
        matchFlow.RecordGoal(goal.Clock, scoringTeam);
        unmatchedGoal = null;
        unmatchedScoreClock = null;
        scoreIncreasedFromBaseline = false;
        // Resolve the confirmed outcome after collecting ordinary signals so they can't displace it.
        var footGoal = false;
        if (unmatchedFinish is { } finish && (finish.Team is not ("Home" or "Away") || finish.Team == scoringTeam))
        {
            if (ShotAction(finish.Code) == CommentaryScene.HeaderShot)
                unmatchedGoalScene = CommentaryScene.HeaderGoal;
            else if (IsVolley(finish.Code))
                unmatchedGoalScene = CommentaryScene.VolleyGoal;
            else
                footGoal = IsFootShot(finish.Code);
        }
        unmatchedFinish = null;
        var position = footGoal ? "shotgoalsequence/foot" :
            unmatchedGoalScene == CommentaryScene.ShotGoalSequence && goal.Clock >= 18750
            ? "lateshotgoalsequence" : null;
        recentGoal = new CommentaryCue(unmatchedGoalScene, goal.Code, goal.Clock, scoreConfirmedAt, position)
        {
            SignalIndex = goal.Index,
            ShotAttempt = unmatchedGoalShot,
            Team = goal.Team,
            Player = goal.PlayerText,
            Actor = (unmatchedGoalScene == CommentaryScene.OwnGoal ? goal.Team != scoringTeam : recentGoalTeamKnown)
                ? CalloutActor.From(goal, unmatchedGoalScene) : null,
        };
        if (frame.Mode != MatchMode.Replay && recentGoalTeamKnown) reportConfirmedGoal?.Invoke(recentGoal, frame);
        var confirmedByReview = videoConfirmedGoal is { } confirmed && confirmed.ScoreTotal == scoreTotal &&
            Math.Abs((long)confirmed.Clock - goal.Clock) <= 60;
        unmatchedGoalShot = null;
        recentGoalReviewAt = confirmedByReview ? videoConfirmedGoal?.ObservedAt : null;
        recentGoalReviewIndex = confirmedByReview ? videoConfirmedGoal?.VerdictIndex : null;
        RecordSpokenGoalVerdict();
        var context = goalContext.Describe(goal.Clock, scoreBeforeGoal.Home, scoreBeforeGoal.Away, frame, scoreConfirmedAt);
        if (!confirmedByReview)
        {
            var fallback = new CommentaryCue(CommentaryScene.Goal, goal.Code, goal.Clock, scoreConfirmedAt)
            {
                SignalIndex = recentGoal.SignalIndex,
                ShotAttempt = recentGoal.ShotAttempt,
                Team = recentGoal.Team,
                Player = recentGoal.Player,
                Actor = recentGoal.Actor,
            };
            var outcome = recentGoal;
            if (unmatchedGoalScene is CommentaryScene.CounterAttackGoal or CommentaryScene.SoloRunGoal &&
                !hasRecording(recentGoal) && hasRecording(fallback))
            {
                ReportMissing(recentGoal);
                outcome = fallback;
            }
            if (context != null && (secondHalfStarted || frame.Clock >= 12000) &&
                GoalScoreContext.IsFirstHalfOnly(context.Scene))
                context = null;
            var aggregate = GoalScoreContext.DescribeAggregate(outcome, frame, aggregateBeforeGoal, scoringTeam);
            var chosen = QueuePreferred(outcome, hasRecording,
                context != null && GoalScoreContext.IsImportant(context.Scene) ? context : null, aggregate);
            if (pending.Contains(chosen))
                goalAcrossBoundary = (chosen, frame.HomeGoals, frame.AwayGoals);
        }
        videoConfirmedGoal = null;
    }

    private bool HasVarOffsideVerdict(int clock, double now) =>
        varOffsideVerdict is { } cue && now - cue.QueuedAt < 5 && WithinWindow(clock, cue.Clock, 8) &&
        (varOffsideVerdictPlayed || pending.Contains(cue) && !HasExpired(cue, now));

    private void DiscardUnconfirmedGoal()
    {
        unmatchedScoreClock = null;
        unmatchedGoal = null;
        goalDetailsWait = null;
        goalAcrossBoundary = null;
        recentGoal = null;
        unmatchedGoalSetPiece = null;
        recentGoalSetPiece = null;
        activeSetPiece = null;
        activeWoodwork = null;
        unmatchedGoalWoodwork = null;
        recentGoalWoodwork = null;
        recentGoalReviewAt = null;
        recentGoalReviewIndex = null;
        goalUnderReview = false;
        goalConsultation = null;
        videoConfirmedGoal = null;
        DiscardPending(item => IsScoredGoal(item.Scene), "比分撤回或进球取消");
    }

    private bool HandleGoalVerdict(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (HandleVideoReview(signal, frame, now, hasRecording))
            return true;
        if (signal.Code is "EventGoalDisallowed" or "EventIllegalGoalScored" or "EventScoredIllegalPenalty")
        {
            rejectedGoalClock = signal.Clock;
            tacticalVerdicts.Add((VideoReviewEvent.OffsideConfirmed, signal.Clock, signal.Index, lastShotClock));
        }
        if (signal.Code == "EventGoalDisallowed")
        {
            if (HasVarOffsideVerdict(signal.Clock, now))
                return true;
            DiscardUnconfirmedGoal();
            var verdict = new CommentaryCue(CommentaryScene.DisallowedGoal, signal.Code, signal.Clock, now)
                { SignalIndex = signal.Index, Team = signal.Team, Player = signal.PlayerText };
            if (deferredGoalVerdict is { Cue.Scene: CommentaryScene.IllegalGoal } illegal &&
                now - illegal.Cue.QueuedAt < 2)
                deferredGoalVerdict = (verdict, now + 5.5);
            else
            {
                deferredGoalVerdict = null;
                Queue(verdict, hasRecording);
            }
            return true;
        }
        if (signal.Code is "EventIllegalGoalScored" or "EventScoredIllegalPenalty")
        {
            DiscardUnconfirmedGoal();
            deferredGoalVerdict ??= (new CommentaryCue(CommentaryScene.IllegalGoal, signal.Code, signal.Clock, now)
                { SignalIndex = signal.Index, Team = signal.Team, Player = signal.PlayerText }, now + 4.5);
            return true;
        }
        return false;
    }

    private bool WasRejectedAtBoundary(int goalClock) =>
        WithinWindow(rejectedGoalClock ?? -1, goalClock, 96) ||
        WithinWindow(lastGoalLineSequenceClock ?? -1, goalClock, 96);

    private static bool IsPenaltyReview(VideoReviewEvent review) =>
        review is VideoReviewEvent.PenaltyQuestion or VideoReviewEvent.PenaltyAwarded or VideoReviewEvent.NoPenalty;

    private static bool IsReviewReason(VideoReviewEvent review) =>
        review is VideoReviewEvent.GoalQuestion or VideoReviewEvent.OffsideQuestion or VideoReviewEvent.PenaltyQuestion;

    private static bool IsReviewVerdict(VideoReviewEvent review) =>
        review is VideoReviewEvent.GoalAllowed or VideoReviewEvent.OffsideConfirmed or VideoReviewEvent.PenaltyAwarded or VideoReviewEvent.NoPenalty;

    private bool ClosesOutstandingReview(VideoReviewEvent review) =>
        IsReviewVerdict(review) && (IsPenaltyReview(review) ? penaltyUnderReview : goalUnderReview);

    private static bool InSameReview(int clock, int? earlier) =>
        earlier.HasValue && Math.Abs((long)clock - earlier.Value) <= ReviewWindow;

    private static bool BelongsToReview(int clock, (int Clock, int? ReasonClock, bool Resolved, VideoReviewEvent Verdict, int Index) incident, int? separator) =>
        !(separator is int latestPlay && latestPlay > incident.Clock && latestPlay <= clock) &&
        (!incident.Resolved || InSameReview(clock, incident.Clock));

    private bool HasPenaltyConsultation(MatchSnapshot frame, int clock) =>
        penaltyUnderReview || frame.Signals.Any(item => item.Clock >= clock && item.Clock <= frame.Clock &&
            InSameReview(item.Clock, clock) && IsPenaltyReview(MatchSignal.ReviewEvent(item.Code)));

    private void HoldGoalForReview()
    {
        goalUnderReview = true;
        DiscardPending(item => IsScoredGoal(item.Scene), "进球等待视频复核");
    }

    private void ClearGoalConsultation()
    {
        if (goalConsultation.HasValue && goalReview is not { Resolved: false })
            goalUnderReview = false;
        goalConsultation = null;
    }

    private static bool ReplacesReview(CommentaryCue verdict, CommentaryCue reason)
    {
        var resultEvent = MatchSignal.ReviewEvent(verdict.Source);
        var reasonEvent = MatchSignal.ReviewEvent(reason.Source);
        return IsReviewVerdict(resultEvent) &&
            IsReviewReason(reasonEvent) && IsPenaltyReview(resultEvent) == IsPenaltyReview(reasonEvent) &&
            verdict.ReviewReasonClock == reason.Clock;
    }

    private bool HandleVideoReview(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        var review = MatchSignal.ReviewEvent(signal.Code);
        if (review == VideoReviewEvent.None)
            return false;
        if (!WithinWindow(frame.Clock, signal.Clock, ReviewWindow) || finalWhistleClaimed)
            return true;

        if (review == VideoReviewEvent.Consultation)
        {
            if (goalReview is { Resolved: true } resolved && BelongsToReview(signal.Clock, resolved, lastShotClock) ||
                HasPenaltyConsultation(frame, signal.Clock))
                return true;
            var linkedGoal = InSameReview(signal.Clock, unmatchedGoal?.Clock) || InSameReview(signal.Clock, unmatchedScoreClock) ||
                 frame.Signals.Any(item => item.Clock <= frame.Clock && InSameReview(item.Clock, signal.Clock) &&
                    IsBoundaryGoalSignal(item.Code, item.NativeAnyGoal) &&
                    (!GoalMilestone(item.Code).HasValue || WithinWindow(item.Clock, lastShotClock, 8))) ||
                 goalAcrossBoundary is { } confirmed && IsScoredGoal(confirmed.Cue.Scene) &&
                 InSameReview(signal.Clock, confirmed.Cue.Clock) && pending.Contains(confirmed.Cue);
            if (linkedGoal || WithinWindow(signal.Clock, lastShotClock, ReviewWindow))
                goalConsultation = (signal.Clock, signal.Index);
            if (linkedGoal)
                HoldGoalForReview();
            return true;
        }

        var question = IsReviewReason(review);
        var penalty = IsPenaltyReview(review);
        ref var incident = ref (penalty ? ref penaltyReview : ref goalReview);
        var separator = penalty ? lastPenaltyIncidentBreak : lastShotClock;
        var sameIncident = incident is { } previous && BelongsToReview(signal.Clock, previous, separator);
        if (sameIncident && (question || incident.Value.Verdict == review ||
            incident.Value.Resolved && (signal.Clock, signal.Index).CompareTo((incident.Value.Clock, incident.Value.Index)) <= 0))
            return true;
        var reviewClock = sameIncident ? incident.Value.ReasonClock : null;
        if (sameIncident && incident.Value.Resolved)
        {
            var oldVerdict = incident.Value;
            DiscardPending(item => item.Clock == oldVerdict.Clock && MatchSignal.ReviewEvent(item.Source) == oldVerdict.Verdict,
                "收到本次复核的新判决");
        }
        if (InSameReview(signal.Clock, goalConsultation?.Clock))
            ClearGoalConsultation();
        incident = (signal.Clock, question ? signal.Clock : reviewClock, !question, question ? VideoReviewEvent.None : review, signal.Index);
        if (review is VideoReviewEvent.NoPenalty or VideoReviewEvent.OffsideConfirmed or VideoReviewEvent.GoalAllowed)
            tacticalVerdicts.Add((review, signal.Clock, signal.Index, separator));

        CommentaryScene scene;
        string position = null;
        deferredGoalVerdict = null;
        switch (review)
        {
            case VideoReviewEvent.PenaltyQuestion:
                penaltyUnderReview = true;
                scene = CommentaryScene.VarPenaltyReview;
                position = signal.Clock >= 21250 ? "varreview/penalty-doubt/late" : "varreview/penalty-doubt";
                break;
            case VideoReviewEvent.NoPenalty:
                penaltyUnderReview = false;
                scene = CommentaryScene.VarReview;
                position = "varreview/penalty-not-awarded";
                break;
            case VideoReviewEvent.PenaltyAwarded:
                penaltyUnderReview = false;
                scene = CommentaryScene.VarPenaltyConfirmed;
                position = signal.Clock >= 20000 && Math.Abs(frame.HomeGoals - frame.AwayGoals) <= 1
                    ? "varpenaltyconfirmed/late-immediate" : "varpenaltyconfirmed/immediate";
                break;
            case VideoReviewEvent.GoalQuestion:
            case VideoReviewEvent.OffsideQuestion:
                HoldGoalForReview();
                scene = recentGoal != null && InSameReview(signal.Clock, recentGoal.Clock) && now - recentGoal.QueuedAt < 10
                    ? CommentaryScene.PostGoalVarReview : CommentaryScene.VarPreReview;
                if (review == VideoReviewEvent.OffsideQuestion)
                    position = "varreview/offside-doubt";
                break;
            case VideoReviewEvent.GoalAllowed:
                var goalClock = unmatchedGoal?.Clock ?? reviewClock ?? signal.Clock;
                goalUnderReview = false;
                if (recentGoal != null && InSameReview(goalClock, recentGoal.Clock))
                {
                    recentGoalReviewAt = now;
                    recentGoalReviewIndex = signal.Index;
                }
                var scoreAlreadyUpdated = unmatchedScoreClock.HasValue &&
                    Math.Abs((long)unmatchedScoreClock.Value - goalClock) <= (frame.Mode == MatchMode.Idle ? ReviewWindow : 60) ||
                    InSameReview(goalClock, recentGoal?.Clock);
                videoConfirmedGoal = (goalClock, frame.HomeGoals + frame.AwayGoals + (scoreAlreadyUpdated ? 0 : 1), now, signal.Index);
                DiscardPending(item => IsScoredGoal(item.Scene) && InSameReview(signal.Clock, item.Clock), "已收到视频复核结论");
                scene = CommentaryScene.VarGoalConfirmed;
                break;
            default:
                if (HasVarOffsideVerdict(signal.Clock, now))
                    return true;
                rejectedGoalClock = signal.Clock;
                DiscardUnconfirmedGoal();
                RecordOffside(signal, now, reviewVerdict: true);
                if (lastDisallowedPlayback is { } disallowed && now - disallowed.At < 5 &&
                    WithinWindow(signal.Clock, disallowed.Clock, 8))
                    return true;
                scene = CommentaryScene.VarGoalOverturnedOffside;
                break;
        }
        var cue = new CommentaryCue(scene, signal.Code, signal.Clock, now, position,
            exactPositionOnly: review == VideoReviewEvent.NoPenalty)
        {
            ReviewReasonClock = reviewClock,
            SignalIndex = signal.Index,
            Team = signal.Team,
            Player = signal.PlayerText,
        };
        if (!question)
            DiscardPending(item => ReplacesReview(cue, item), "已收到本次视频复核结论");
        Queue(cue, hasRecording);
        if (scene == CommentaryScene.VarGoalOverturnedOffside && pending.Contains(cue))
        {
            varOffsideVerdict = cue;
            varOffsideVerdictPlayed = false;
            DiscardPending(item => item != cue && WithinWindow(cue.Clock, item.Clock, 8) &&
                item.Scene is CommentaryScene.DisallowedGoal or CommentaryScene.OffsideFlag or CommentaryScene.CloseOffside,
                "视频复核已说明越位和进球无效");
        }
        return true;
    }

    private static bool IsGoalReview(CommentaryScene? scene) =>
        scene is CommentaryScene.VarPreReview or CommentaryScene.PostGoalVarReview;

    internal bool HasQueuedRecording(string position, string name) =>
        pending.Any(cue => cue.Recordings?.References(cue, position, name) == true);

    private CommentaryCue QueuePreferred(CommentaryCue outcome, Func<CommentaryCue, bool> hasRecording,
        params CommentaryCue[] alternatives)
    {
        List<CommentaryCue> missing = null;
        foreach (var preferred in alternatives)
        {
            if (preferred == null)
                continue;
            var defaultPosition = RecordingCatalog.DefaultPosition(preferred.Scene);
            var position = preferred.AudioPosition ?? defaultPosition;
            var available = hasRecording(ExactPositionCue(preferred.Scene, preferred.Source, preferred.Clock,
                preferred.QueuedAt, position));
            if (!available)
            {
                available = !preferred.ExactPositionOnly && position != defaultPosition &&
                    hasRecording(ExactPositionCue(preferred.Scene, preferred.Source, preferred.Clock,
                        preferred.QueuedAt, defaultPosition));
                (missing ??= new()).Add(preferred);
                position = defaultPosition;
            }
            if (!available)
                continue;
            outcome = new CommentaryCue(outcome.Scene, outcome.Source, outcome.Clock, outcome.QueuedAt, position,
                exactPositionOnly: true)
            {
                RecordingScene = preferred.Scene,
                PlaybackFallback = hasRecording(outcome) ? outcome : null,
                SignalIndex = outcome.SignalIndex,
                DiagnosticEventIndex = outcome.DiagnosticEventIndex,
                ShotAttempt = outcome.ShotAttempt,
                FirstResult = outcome.FirstResult,
                ShootoutKick = outcome.ShootoutKick,
                Team = outcome.Team,
                Player = outcome.Player,
                Actor = outcome.Actor,
                Shooter = outcome.Shooter,
            };
        }
        // A later alternative can still replace the cue that will actually play.
        if (missing != null)
        {
            var fallback = hasRecording(outcome);
            foreach (var detail in missing)
            {
                var request = detail;
                if (fallback && outcome.Actor is { } actor &&
                    CalloutScript.Role(detail.Scene, detail.AudioPosition) == actor.Role)
                    request = new CommentaryCue(detail.Scene, detail.Source, detail.Clock, detail.QueuedAt,
                        detail.AudioPosition, detail.ExactPositionOnly)
                    {
                        DiagnosticId = outcome.DiagnosticId,
                        DiagnosticEventIndex = outcome.ReplaySignalIndex,
                        RecordingScene = detail.Scene,
                        Actor = actor,
                        ShootoutKick = outcome.ShootoutKick,
                    };
                ReportDedicatedMissing(request, fallback);
            }
        }
        Queue(outcome, hasRecording);
        return outcome;
    }

    private void Queue(CommentaryCue cue, Func<CommentaryCue, bool> hasRecording)
    {
        if (BroadcastTier(cue.Scene) == 2)
            TacticalHighlightRevision++;
        if (!tacticsAllowed && cue.Scene == CommentaryScene.TacticalAnalysis)
        {
            reportSkip?.Invoke(cue, "本场实时配音不可用");
            return;
        }
        if (lastPlayedPassSequence is { } sequence && PassCoveredBy(cue, sequence))
        {
            reportSkip?.Invoke(cue, "这轮传球已由走势总结覆盖");
            return;
        }
        if (IsShotOutcome(cue.Scene))
        {
            Complete(Preparation.Attack, cue.Clock, cue.SignalIndex);
            var outcome = (cue.Clock, cue.SignalIndex);
            if (lastShotOutcome is not { } previous || outcome.CompareTo(previous) > 0)
            {
                lastShotOutcome = outcome;
                lastOutcomePhase = possessionPhase;
            }
        }
        if (PlaybackRepeatReason(cue, cue.QueuedAt) is string repeated)
        {
            reportSkip?.Invoke(cue, repeated);
            return;
        }
        var intervalReason = RoutineIntervalReason(cue, cue.QueuedAt, "入队前");
        if (intervalReason != null || (IsImmediate(cue.Scene) && cue.QueuedAt - lastPlaybackStarted < MinimumPlaybackGap))
        {
            reportSkip?.Invoke(cue, intervalReason ?? "入队前：距上一句开播过近");
            return;
        }
        if (cue.QueuedAt < redCardQuietUntil && Priority(cue.Scene) < 95 && !IsFullTime(cue.Scene))
        {
            reportSkip?.Invoke(cue, "红牌播报期间");
            return;
        }
        CommentaryCue supersededMiss = null;
        if (IsMissResult(cue.Scene))
        {
            var queued = pending.Find(item => SameMiss(item, cue));
            var specific = cue.Scene is CommentaryScene.BigMiss or CommentaryScene.LateBigMiss;
            if (SameMiss(lastPlayedMiss, cue) || queued != null &&
                (!specific || queued.Scene is CommentaryScene.BigMiss or CommentaryScene.LateBigMiss))
            {
                reportSkip?.Invoke(cue, "同一次射偏已有播报");
                return;
            }
            supersededMiss = queued;
        }
        var checkShotResult = !shootout.Started && IsShotResult(cue.Scene);
        if (checkShotResult && pending.Any(item => SameShotResult(item, cue) && !HasExpired(item, cue.QueuedAt) &&
                ShotResultDetail(item.Scene) >= ShotResultDetail(cue.Scene) && !ReferenceEquals(item, supersededMiss)))
        {
            reportSkip?.Invoke(cue, "同一次射门结果已在队列中");
            return;
        }
        var relatedAction = pending.Find(item => IsRelatedAction(item, cue, cue.QueuedAt) && !HasExpired(item, cue.QueuedAt));
        if (relatedAction != null && (cue.Scene != CommentaryScene.Dribble || relatedAction.Scene == CommentaryScene.Dribble))
        {
            reportSkip?.Invoke(cue, "同类事件已在队列中");
            return;
        }
        if (tacticalFrame is { FastForwarding: false, Mode: not MatchMode.Replay } frame &&
            TacticalIntervalElapsed(cue.QueuedAt) && IsConfirmedHighlight(cue))
            reportHighlightQueued?.Invoke(cue, frame, TacticalContentPhase(frame));
        if (cue.LiveLine == null && !RecordingAvailable(cue, hasRecording))
        {
            ReportMissing(cue);
            return;
        }
        if (IsScoredGoal(cue.Scene))
            DiscardPending(item => !IsScoredGoal(item.Scene) &&
                (!IsShotResult(item.Scene) || SameIdentifiedShot(item, cue)), "进球结束前一轮待播");
        if (IsRoutineLeadIn(cue.Scene) && pending.Any(item => item.LiveLine == null && CoversRoutineLeadIn(cue, item)))
        {
            reportSkip?.Invoke(cue, "同回合已有更明确的进攻播报");
            return;
        }
        if (cue.LiveLine == null)
            DiscardPending(item => CoversRoutineLeadIn(item, cue), "同回合已有更明确的播报");
        if (IsFoulCall(cue))
            DiscardPending(item => item.Clock == cue.Clock && item.Scene == CommentaryScene.RefereeCallsPlayerOver,
                "同一次犯规优先交代判罚");
        if (supersededMiss != null)
            DiscardPending(item => SameMiss(item, cue), "已有更具体的射偏播报");
        if (checkShotResult)
            DiscardPending(item => SameShotResult(item, cue), "已有更明确的射门结果");
        if (relatedAction != null)
        {
            pending.Remove(relatedAction);
            reportSkip?.Invoke(relatedAction, "已有更明确的过人播报");
        }
        if (pending.Count == QueueCapacity)
        {
            reportSkip?.Invoke(pending[0], "待播队列已满");
            pending.RemoveAt(0);
        }
        pending.Add(cue);
        reportQueued?.Invoke(cue);
        if (RoutinePlaybackGroup(cue) == "走势")
            reportTrendQueued?.Invoke(cue);
    }

    // 先记录动作进度，选播前统一复查，覆盖缺录、延后、重试和同批逆序。
    private enum Preparation { Attack, Corner, Throw, GoalKick, FreeKick, Penalty }

    private static Preparation? Taken(MatchSignal signal) => signal.Code switch
        {
            "EventTakeCorner" => Preparation.Corner,
            "EventTakeThrowIn" or "EventTakeThrowInNoDest" => Preparation.Throw,
            "EventTakeGoalKick" => Preparation.GoalKick,
            "EventTakeFreeKick" or "EventShortFreeKick" => Preparation.FreeKick,
            _ when signal.NativeCornerTaken => Preparation.Corner,
            _ when signal.NativeFreeKickTaken => Preparation.FreeKick,
            _ when MatchSignal.IsPenaltyTaken(signal.Code) => Preparation.Penalty,
            _ => null
        };

    private void ObserveProgress(MatchSignal signal)
    {
        var stage = MatchSignal.IsPenaltySave(signal.Code) || MatchSignal.IsPenaltyMiss(signal.Code) ||
            signal.Code == "EventPenaltyHitsBar" || signal.Code.StartsWith("EventScoredPenalty", StringComparison.Ordinal)
            ? Preparation.Penalty : Taken(signal);
        if (stage is { } taken) Complete(taken, signal.Clock, signal.Index);
        if (stage.HasValue || ShotSequence.IsAttempt(signal.Code) ||
            signal.Code.StartsWith("EventRestart", StringComparison.Ordinal) || MatchSignal.IsKickoff(signal.Code))
            Complete(Preparation.Attack, signal.Clock, signal.Index);
    }

    private void Complete(Preparation stage, int clock, int index)
    {
        var point = (clock, index);
        if (!completed.TryGetValue(stage, out var old) || point.CompareTo(old) > 0)
            completed[stage] = point;
    }

    private bool OutdatedPreparation(CommentaryCue cue)
    {
        var stage = cue.Scene switch
        {
            CommentaryScene.CornerAwarded or CommentaryScene.CornerAfterDefence or CommentaryScene.FirstHalfLateCorner or
                CommentaryScene.LateCornerEqualiser or CommentaryScene.LateCornerTakeLead => Preparation.Corner,
            CommentaryScene.ThrowInAwarded or CommentaryScene.ThrowAfterDefence or CommentaryScene.PassRunsOutForThrowIn => Preparation.Throw,
            CommentaryScene.GoalKickAwarded or CommentaryScene.GoalKickAfterMiss or CommentaryScene.PassRunsOutForGoalKick => Preparation.GoalKick,
            CommentaryScene.FreeKickAwarded or CommentaryScene.DangerousFreeKick or CommentaryScene.LateFreeKick or CommentaryScene.LateDangerousFreeKick or
                CommentaryScene.FoulFreeKickSequence => Preparation.FreeKick,
            CommentaryScene.PenaltyAwarded => Preparation.Penalty,
            _ when IsPenaltySetup(cue.Scene) && cue.Scene != CommentaryScene.PenaltyTaken => Preparation.Penalty,
            _ when IsAttackWarning(cue.Scene) => Preparation.Attack,
            _ => (Preparation?)null
        };
        return stage.HasValue && completed.TryGetValue(stage.Value, out var end) &&
            (cue.Clock < end.Clock || cue.Clock == end.Clock &&
                (cue.SignalIndex >= 0 && cue.SignalIndex < end.Index ||
                 stage == Preparation.Attack && lastShotOutcome?.Clock == cue.Clock && lastOutcomePhase == cue.PossessionPhase));
    }

    private static bool IsRoutineLeadIn(CommentaryScene scene) =>
        IsRoutinePass(scene) || scene == CommentaryScene.OneTwoPass;

    private static bool CoversRoutineLeadIn(CommentaryCue earlier, CommentaryCue later)
    {
        if (!IsRoutineLeadIn(earlier.Scene) || earlier.Team is not ("Home" or "Away") ||
            earlier.SignalIndex < 0 || later.SignalIndex <= earlier.SignalIndex ||
            earlier.Clock > later.Clock || !WithinWindow(later.Clock, earlier.Clock, 8))
            return false;
        if (IsAttackWarning(later.Scene) || IsShotAction(later.Scene))
            return earlier.Team == later.Team && earlier.PossessionPhase == later.PossessionPhase;
        return later.Scene == CommentaryScene.PassInterceptedSequence && later.Team is "Home" or "Away" &&
            earlier.Team != later.Team && later.PossessionPhase == earlier.PossessionPhase + 1 &&
            later.ResolvedPass == (earlier.Clock, earlier.SignalIndex);
    }

    private void TrackPossession(MatchSignal signal, CommentaryScene? scene)
    {
        if (signal.Code.StartsWith("EventRestart", StringComparison.Ordinal) || MatchSignal.IsKickoff(signal.Code) ||
            IsFoul(signal.Code) || scene is CommentaryScene.ThrowInTaken or CommentaryScene.GoalKickTaken)
        {
            possessionTeam = null;
            possessionPhase++;
            return;
        }
        if (!(MatchSignal.IsPass(signal.Code) || IsKeeperClaim(signal.Code) || scene.HasValue &&
            (IsBuildUp(scene.Value) || IsAttackWarning(scene.Value) || IsShotAction(scene.Value) ||
                IsDefensiveResult(scene.Value) || IsDribble(scene.Value) ||
                scene is CommentaryScene.LooseBallRecovery or CommentaryScene.ParriedSave or CommentaryScene.HeldSave or
                    CommentaryScene.GoalkeeperDistribution or CommentaryScene.GoalkeeperClearance)))
            return;
        var team = signal.Team is "Home" or "Away" ? signal.Team : null;
        if (team == possessionTeam)
            return;
        possessionTeam = team;
        possessionPhase++;
    }

    internal void ReportMissing(CommentaryCue cue)
    {
        reportSkip?.Invoke(cue, "缺少适用录音");
        reportMissing?.Invoke(cue);
    }

    private bool RecordingAvailable(CommentaryCue cue, Func<CommentaryCue, bool> hasRecording)
    {
        var available = hasRecording(cue);
        if (available && !cue.ExactPositionOnly && AdaptiveSceneDescription.HasDedicatedFacts(cue.Scene, cue.AudioPosition) &&
            !hasRecording(ExactPositionCue(cue.Scene, cue.Source, cue.Clock, cue.QueuedAt,
                cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene))))
        {
            cue.DedicatedMissing = true;
            ReportDedicatedMissing(cue, true);
        }
        return available;
    }

    private void ReportDedicatedMissing(CommentaryCue cue, bool fallback)
    {
        if (reportDedicatedMissing != null)
            reportDedicatedMissing(cue, fallback);
        else
            reportMissing?.Invoke(cue);
    }

    private void PublishDeferredVerdict(double now, bool playing, Func<CommentaryCue, bool> hasRecording)
    {
        if (playing || deferredGoalVerdict is not { } verdict || now < verdict.DueAt)
            return;
        deferredGoalVerdict = null;
        Queue(new CommentaryCue(verdict.Cue.Scene, verdict.Cue.Source, verdict.Cue.Clock, now)
        {
            SignalIndex = verdict.Cue.SignalIndex, ReviewReasonClock = verdict.Cue.ReviewReasonClock,
            Team = verdict.Cue.Team, Player = verdict.Cue.Player,
        }, hasRecording);
    }

    private void DiscardPending(Predicate<CommentaryCue> matches, string reason) =>
        DiscardPending(cue => matches(cue) ? reason : null);

    private void DiscardPending(Func<CommentaryCue, string> discardReason)
    {
        pending.RemoveAll(cue =>
        {
            if (discardReason(cue) is not string reason)
                return false;
            reportSkip?.Invoke(cue, reason);
            return true;
        });
    }

    private static bool CanInterruptLive(CommentaryScene scene) => IsScoredGoal(scene) || IsFullTime(scene) ||
        IsHalftimeScene(scene) || IsGoalReview(scene) ||
        scene is CommentaryScene.Kickoff or CommentaryScene.PenaltyAwarded or CommentaryScene.VarPenaltyConfirmed or
            CommentaryScene.VarPenaltyReview or CommentaryScene.VarReview or CommentaryScene.VarGoalConfirmed or
            CommentaryScene.VarGoalOverturnedOffside or CommentaryScene.IllegalGoal or
            CommentaryScene.DisallowedGoal or CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning;

    internal static bool IsConfirmedHighlight(CommentaryCue cue) => cue.SignalIndex >= 0 && BroadcastTier(cue.Scene) == 2 &&
            (IsShotOutcome(cue.Scene) || cue.Scene is CommentaryScene.VarGoalConfirmed or CommentaryScene.VarGoalOverturnedOffside or
                CommentaryScene.PenaltyAwarded or CommentaryScene.VarPenaltyConfirmed or CommentaryScene.RedCard or
                CommentaryScene.RefereeRedAfterWarning);

    internal static int BroadcastTier(CommentaryScene scene) => scene switch
    {
        CommentaryScene.Goal or CommentaryScene.GoalReplay or CommentaryScene.ShotGoalSequence or
        CommentaryScene.OwnGoal or CommentaryScene.HeaderGoal or CommentaryScene.LongRangeGoal or
        CommentaryScene.VolleyGoal or CommentaryScene.SoloRunGoal or CommentaryScene.VolleyGoalReplay or
        CommentaryScene.SoloRunGoalReplay or CommentaryScene.CounterAttackGoal or CommentaryScene.OwnGoalReplay or
        CommentaryScene.HeaderGoalReplay or CommentaryScene.LongRangeGoalReplay or CommentaryScene.CounterAttackGoalReplay or
        CommentaryScene.EarlyGoalReplay or CommentaryScene.EqualiserGoalReplay or CommentaryScene.LateGoalReplay or
        CommentaryScene.LateComebackGoalReplay or CommentaryScene.LateComfortableGoalReplay or CommentaryScene.WinningGoalReplay or
        CommentaryScene.QuickGoalsReplay or CommentaryScene.SecondGoalReplay or CommentaryScene.LandmarkGoalReplay or
        CommentaryScene.GreatTeamGoalReplay or CommentaryScene.GreatAssistReplay or CommentaryScene.GreatMoveReplay or
        CommentaryScene.GoalCelebration or CommentaryScene.CrossGoal or CommentaryScene.ReboundGoal or
        CommentaryScene.ThroughBallGoal or CommentaryScene.LongPassGoal or CommentaryScene.CrossGoalReplay or
        CommentaryScene.ReboundGoalReplay or CommentaryScene.ThroughBallGoalReplay or CommentaryScene.LongPassGoalReplay or
        CommentaryScene.FirstHalfTwoGoalLead or CommentaryScene.FirstHalfCommandingLead or CommentaryScene.NamedScoreline or
        CommentaryScene.AggregateGoalContext or CommentaryScene.EarlyGoalContext or CommentaryScene.FirstHalfGoalContext or
        CommentaryScene.SecondHalfGoalContext or CommentaryScene.LateGoalContext or CommentaryScene.GoAheadGoal or
        CommentaryScene.GoalPullsOneBack or CommentaryScene.LateGameOutOfReach or CommentaryScene.AddingInsultToInjury or
        CommentaryScene.QuickEqualiser or CommentaryScene.EarlyEqualiser or CommentaryScene.MidFirstHalfEqualiser or
        CommentaryScene.FirstHalfEqualiser or CommentaryScene.SecondHalfEqualiser or CommentaryScene.LateEqualiser or
        CommentaryScene.LateTwoGoalLeadReplay or CommentaryScene.HatTrickReplay or CommentaryScene.FirstGoalForClubReplay or
        CommentaryScene.Shot or CommentaryScene.HeldSave or CommentaryScene.TippedSave or
        CommentaryScene.Woodwork or CommentaryScene.GoalLineClearance or CommentaryScene.ShotMissSequence or
        CommentaryScene.ShotJustWide or CommentaryScene.ShotJustOver or CommentaryScene.WaywardShot or
        CommentaryScene.SideNetting or CommentaryScene.BlockedShot or CommentaryScene.ShotBlockedSequence or
        CommentaryScene.ParriedSave or CommentaryScene.GreatSave or CommentaryScene.VolleyShot or
        CommentaryScene.HalfVolleyShot or CommentaryScene.ShotSaved or CommentaryScene.ShotSaveSequence or
        CommentaryScene.KeeperSpill or CommentaryScene.DifficultSave or CommentaryScene.DeflectedShot or
        CommentaryScene.GoalkeeperError or CommentaryScene.MissedChance or CommentaryScene.HeaderShot or
        CommentaryScene.LongRangeShot or CommentaryScene.BigMiss or CommentaryScene.LateBigMiss or
        CommentaryScene.VarGoalReplay or CommentaryScene.PenaltyAwarded or CommentaryScene.PenaltyTaken or
        CommentaryScene.Penalty or CommentaryScene.PenaltyBreakDeadlock or CommentaryScene.PenaltyTakeLead or
        CommentaryScene.PenaltyEqualiser or CommentaryScene.PenaltyPullsOneBack or CommentaryScene.PenaltyExtendLead or
        CommentaryScene.PenaltySave or CommentaryScene.PenaltyMissWoodwork or CommentaryScene.PenaltyGoal or
        CommentaryScene.PenaltyGoalReplay or CommentaryScene.PenaltyAppeal or CommentaryScene.ShootoutIntroduction or
        CommentaryScene.ShootoutFirstKick or CommentaryScene.ShootoutKick or CommentaryScene.ShootoutMustScoreKick or
        CommentaryScene.ShootoutDecidingKick or CommentaryScene.ShootoutSuddenDeath or CommentaryScene.ShootoutScored or
        CommentaryScene.ShootoutMissed or CommentaryScene.ShootoutWon or CommentaryScene.ShootoutLost or
        CommentaryScene.ShootoutFirstMiss or CommentaryScene.ShootoutFirstAdvantage or CommentaryScene.ShootoutLevel or
        CommentaryScene.ShootoutMatchPoint or CommentaryScene.ShootoutReprieve or CommentaryScene.ShootoutAdvances or
        CommentaryScene.ShootoutTournamentWon or CommentaryScene.VarPreReview or CommentaryScene.VarGoalConfirmed or
        CommentaryScene.VarGoalOverturnedOffside or CommentaryScene.VarReview or CommentaryScene.VarPenaltyReview or
        CommentaryScene.VarPenaltyConfirmed or CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning or
        CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal or CommentaryScene.PostGoalVarReview or
        CommentaryScene.Kickoff or CommentaryScene.SecondHalfRestartLevel or CommentaryScene.SecondHalfRestartOneGoal or
        CommentaryScene.SecondHalfRestartComfortableLead or CommentaryScene.ExtraTimeStart or CommentaryScene.ExtraTimeInterval or
        CommentaryScene.ExtraTimeSecondHalf or CommentaryScene.HalfTimeScoreless or CommentaryScene.HalfTimeLevel or
        CommentaryScene.HalfTimeOneGoalLead or CommentaryScene.HalfTimeComfortableLead or CommentaryScene.AddedTimeLevel or
        CommentaryScene.AddedTimeOneGoal or CommentaryScene.AddedTimeComfortable or CommentaryScene.FullTimeLevel or
        CommentaryScene.FullTimeHomeOneGoalWin or CommentaryScene.FullTimeAwayOneGoalWin or CommentaryScene.FullTimeHomeComfortableWin or
        CommentaryScene.FullTimeAwayComfortableWin or CommentaryScene.FullTimeSignoff or CommentaryScene.FullTimeChampionsLeagueSignoff or
        CommentaryScene.FullTimeChampionsLeagueLevel or CommentaryScene.FullTimePremierLeagueSignoff or CommentaryScene.FullTimeEuropaLeagueSignoff or
        CommentaryScene.FullTimeConferenceLeagueSignoff or CommentaryScene.FullTimeInternationalSignoff or CommentaryScene.FullTimeLaLigaSignoff or
        CommentaryScene.FullTimeBundesligaSignoff or CommentaryScene.FullTimeSerieASignoff or CommentaryScene.FullTimeLigue1Signoff or
        CommentaryScene.FullTimeMlsSignoff or CommentaryScene.FullTimeCupSignoff or CommentaryScene.FullTimePremierLeagueLevel or
        CommentaryScene.FullTimeCupLevel or CommentaryScene.FullTimeLeagueLevel or CommentaryScene.TrophyLift or
        CommentaryScene.AggregateHalfTime or CommentaryScene.AggregateFullTime => 2,
        CommentaryScene.TacticalAnalysis or CommentaryScene.QuietSpell or CommentaryScene.ChasingEqualiser or CommentaryScene.SustainedPressure or
        CommentaryScene.OpenMatch or CommentaryScene.EndToEnd or CommentaryScene.RepeatedChances or
        CommentaryScene.ProtectingLead or CommentaryScene.LateSiege or CommentaryScene.ResponseAfterConceding or
        CommentaryScene.MomentumShift or CommentaryScene.SittingBack or CommentaryScene.SlowTempo or
        CommentaryScene.BrilliantFirstHalfHome or CommentaryScene.BrilliantFirstHalfAway or CommentaryScene.BrilliantSecondHalfHome or
        CommentaryScene.BrilliantSecondHalfAway => 1,
        _ => 0,
    };

    internal static bool IsPriorityPlayback(CommentaryCue cue) => QueuePriority(cue).Tier == 2;

    private static (int Tier, int Scene) QueuePriority(CommentaryCue cue) =>
        cue.SecondHalfRestart ? (2, Priority(CommentaryScene.SecondHalfRestartLevel)) :
        (BroadcastTier(cue.Scene), Priority(cue.Scene));

    internal static bool HasExpired(CommentaryCue cue, double now) => now - cue.QueuedAt > Lifetime(cue.Scene);

    private static bool IsInterceptionCommentary(CommentaryScene scene) =>
        scene is CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.ClearanceAfterInterception;

    internal static bool IsImportantHighlightTakeover(CommentaryCue cue) =>
        IsConfirmedHighlight(cue) || cue.ReplaySignalIndex >= 0 &&
        (cue.Scene is CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed ||
            IsShootoutConclusion(cue.Scene) || IsReviewVerdict(MatchSignal.ReviewEvent(cue.Source)) ||
            cue.Scene == CommentaryScene.DisallowedGoal && cue.Source == "goal-line-technology");

    private bool CanInterrupt(CommentaryCue cue)
    {
        if (lastStartedCue is { } active && active.Scene == current &&
            IsOrdinaryShotResult(active) && IsOrdinaryShotResult(cue))
            return false;
        if (!current.HasValue || !IsImportantHighlightTakeover(cue))
            return false;
        return !(IsGoalReview(current) || current == CommentaryScene.VarPenaltyReview) ||
            !IsReviewVerdict(MatchSignal.ReviewEvent(cue.Source)) ||
            lastStartedCue is { } reason && reason.Scene == current && ReplacesReview(cue, reason);
    }

    private static bool BreaksPassingMove(CommentaryScene incoming) => IsShotOutcome(incoming) || incoming is
        CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.Tackle or CommentaryScene.Clearance or
        CommentaryScene.HeadedClearance or CommentaryScene.ClearanceAfterInterception or CommentaryScene.CrossDefended or
        CommentaryScene.LooseBallRecovery or CommentaryScene.Foul or CommentaryScene.FoulFreeKickSequence or CommentaryScene.OffsideFlag or
        CommentaryScene.ImportantChallenge or CommentaryScene.AttackingMoveStopped or
        CommentaryScene.CloseOffside or CommentaryScene.ThrowInAwarded or CommentaryScene.CornerAwarded or CommentaryScene.GoalKickAwarded or
        CommentaryScene.GoalKickAfterMiss or CommentaryScene.KeeperClaim;

    private static bool IsAttackWarning(CommentaryScene scene) =>
        scene is CommentaryScene.DangerousAttack or CommentaryScene.FindsAGap;

    internal static bool IsShotOutcome(CommentaryScene? scene) => IsScoredGoal(scene) || IsMissResult(scene) || scene is
        CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal or
        CommentaryScene.HeldSave or CommentaryScene.TippedSave or CommentaryScene.Woodwork or CommentaryScene.GoalLineClearance or
        CommentaryScene.PenaltySave or CommentaryScene.PenaltyMissWoodwork or
        CommentaryScene.BlockedShot or CommentaryScene.ShotBlockedSequence or CommentaryScene.ParriedSave or CommentaryScene.GreatSave or
        CommentaryScene.ShotSaved or CommentaryScene.ShotSaveSequence or CommentaryScene.KeeperSpill or CommentaryScene.DifficultSave or
        CommentaryScene.DeflectedShot;

    private static bool IsMissResult(CommentaryScene? scene) => scene is CommentaryScene.MissedChance or
        CommentaryScene.ShotMissSequence or CommentaryScene.BigMiss or CommentaryScene.LateBigMiss or
        CommentaryScene.ShotJustWide or CommentaryScene.ShotJustOver or
        CommentaryScene.WaywardShot or CommentaryScene.SideNetting;

    private static bool IsShotResult(CommentaryScene scene) =>
        scene == CommentaryScene.GoalKickAfterMiss || IsShotOutcome(scene) &&
        scene is not (CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal) && !IsScoredGoal(scene);

    private static int ShotResultDetail(CommentaryScene scene) => scene switch
    {
        CommentaryScene.GoalKickAfterMiss => 0,
        _ when IsMissResult(scene) => 1,
        CommentaryScene.BlockedShot or CommentaryScene.ShotBlockedSequence or CommentaryScene.DeflectedShot => 2,
        _ => 3
    };

    private static bool SameMiss(CommentaryCue first, CommentaryCue next) =>
        first != null && first.Clock == next.Clock && IsMissResult(first.Scene) &&
        SameShotResult(first, next);

    private static bool SameIdentifiedShot(CommentaryCue first, CommentaryCue next) =>
        first.ShotKey is { } shot && shot == next.ShotKey;

    private static bool SameShotResult(CommentaryCue first, CommentaryCue next) =>
        IsShotResult(first.Scene) && IsShotResult(next.Scene) && SameIdentifiedShot(first, next);

    private bool RepeatsShotResult(CommentaryCue cue) =>
        IsShotResult(cue.Scene) && cue.ShotKey is { } shot && playedShots.Contains(shot);

    private static bool IsOrdinaryShotResult(CommentaryCue cue) =>
        !cue.ShootoutKick.HasValue && !cue.ReplayOf.HasValue && IsShotResult(cue.Scene) &&
        cue.Scene is not (CommentaryScene.PenaltySave or CommentaryScene.PenaltyMissWoodwork) &&
        !MatchSignal.IsPenaltyMiss(cue.Source) && !MatchSignal.IsPenaltySave(cue.Source);

    private string DropDuringShot(CommentaryCue cue)
    {
        if (!IsOrdinaryShotResult(cue) || cue.ShotGroup != lastStartedCue.ShotGroup) return null;
        if (cue.ShotKey is { } key && !playedShots.Contains(key)) droppedShots.Add(key);
        return "普通射门结果正在播放";
    }

    private string PlaybackRepeatReason(CommentaryCue cue, double now)
    {
        if (!shootout.Started && RepeatsShotResult(cue))
            return "同一次射门结果已有播报";
        if (!shootout.Started && IsOrdinaryShotResult(cue))
        {
            if (cue.ShotKey is { } key && droppedShots.Contains(key))
                return "同一次射门结果已放弃";
            if (lastStartedCue is { } active && current == active.Scene && IsOrdinaryShotResult(active))
                return DropDuringShot(cue);
        }
        if (IsInterceptionCommentary(cue.Scene) && lastInterceptionPlayback is { } interception &&
            now - interception.At < 5 && !IsIndependentInterception(interception.Cue, cue))
            return "拦截组播报间隔不足 5 秒";
        if (lastDefensivePlayback is { } defence && IsRelatedAction(defence.Cue, cue, now, defence.At) ||
            lastDribblePlayback is { } dribble && IsRelatedAction(dribble.Cue, cue, now, dribble.At))
            return "同类事件已有播报";
        return null;
    }

    private static bool IsIndependentInterception(CommentaryCue first, CommentaryCue next) =>
        (long)next.Clock - first.Clock > 6 &&
        (first.Team is "Home" or "Away" && next.Team is "Home" or "Away" && first.Team != next.Team ||
            !string.IsNullOrWhiteSpace(first.Player) && !string.IsNullOrWhiteSpace(next.Player) && first.Player != next.Player);

    private static bool IsRelatedAction(CommentaryCue first, CommentaryCue next, double now, double? startedAt = null)
    {
        if (first.Team is "Home" or "Away" && next.Team is "Home" or "Away" && first.Team != next.Team)
            return false;
        var elapsed = now - (startedAt ?? first.QueuedAt);
        if (IsDefensiveResult(first.Scene) && IsDefensiveResult(next.Scene))
            return elapsed < 1.5 && WithinWindow(next.Clock, first.Clock, 6);
        return IsDribble(first.Scene) && IsDribble(next.Scene) && elapsed < 1 &&
            WithinWindow(next.Clock, first.Clock, 8) &&
            (string.IsNullOrEmpty(first.Player) || string.IsNullOrEmpty(next.Player) || first.Player == next.Player);
    }

    private static bool IsDefensiveResult(CommentaryScene scene) => IsInterceptionCommentary(scene) ||
        scene is CommentaryScene.RunStopped or CommentaryScene.Tackle or CommentaryScene.ImportantChallenge or
        CommentaryScene.AttackingMoveStopped or CommentaryScene.CrossDefended or CommentaryScene.Clearance or
        CommentaryScene.HeadedClearance;

    private static bool IsDribble(CommentaryScene scene) =>
        scene is CommentaryScene.Run or CommentaryScene.RunAtPace or CommentaryScene.Dribble;

    internal static bool IsShotAction(CommentaryScene scene) => scene is CommentaryScene.Shot or
        CommentaryScene.VolleyShot or CommentaryScene.HalfVolleyShot or CommentaryScene.HeaderShot or CommentaryScene.LongRangeShot;

    internal static bool IsCross(CommentaryScene scene) => scene is CommentaryScene.Cross or CommentaryScene.HighCrossLeft or
        CommentaryScene.HighCrossRight or CommentaryScene.LowCrossLeft or CommentaryScene.LowCrossRight;

    internal static bool IsScoredGoal(CommentaryScene? scene) => scene is CommentaryScene.Goal or
        CommentaryScene.ShotGoalSequence or CommentaryScene.VolleyGoal or CommentaryScene.CrossGoal or CommentaryScene.ReboundGoal or
        CommentaryScene.ThroughBallGoal or CommentaryScene.LongPassGoal || (scene.HasValue && IsExplicitGoal(scene.Value));

    private static bool IsExplicitGoal(CommentaryScene scene) => scene is
        CommentaryScene.OwnGoal or CommentaryScene.HeaderGoal or CommentaryScene.LongRangeGoal or CommentaryScene.CounterAttackGoal or
        CommentaryScene.SoloRunGoal or CommentaryScene.PenaltyGoal;

    private static int GoalSignalDetail(string code) => code switch
    {
        "EventCounterAttackGoal" => 1,
        "EventOwnGoal" or "EventGoalieOwnGoal" or "EventGoalkeeperOwnGoalReboundOffWoodwork" => 3,
        "EventGreatSoloGoal" or "EventHeaderDistanceGoal" => 2,
        _ when code.StartsWith("EventScoredPenalty", StringComparison.Ordinal) ||
            code.StartsWith("EventShotDistanceGoal", StringComparison.Ordinal) => 2,
        _ => 0
    };

    private CommentaryScene? ScoringScene(MatchSignal signal, double now, bool volley)
    {
        var scene = DirectScoringScene(signal.Code, signal.NativeAnyGoal);
        return scene == CommentaryScene.Goal && signal.Code != "EventIllegalGoalOne"
            ? CompositeGoal(signal.Clock, now, volley) : scene;
    }

    internal static CommentaryScene? DirectScoringScene(string code, bool nativeAnyGoal) => code switch
    {
        "EventOwnGoal" or "EventGoalieOwnGoal" or "EventGoalkeeperOwnGoalReboundOffWoodwork" => CommentaryScene.OwnGoal,
        "EventHeaderDistanceGoal" => CommentaryScene.HeaderGoal,
        "EventCounterAttackGoal" => CommentaryScene.CounterAttackGoal,
        "EventGreatSoloGoal" => CommentaryScene.SoloRunGoal,
        "EventIllegalGoalOne" => CommentaryScene.Goal,
        _ when code.StartsWith("EventScoredPenalty", StringComparison.Ordinal) => CommentaryScene.PenaltyGoal,
        _ when code.StartsWith("EventShotDistanceGoal", StringComparison.Ordinal) => CommentaryScene.LongRangeGoal,
        "EventGoalScored" or "EventGoalScoredButBallDoesntHitBackOfNet" => CommentaryScene.Goal,
        _ when nativeAnyGoal && code is not ("EventAlmostAFlukeGoal" or "EventAlmostAnOwnGoal") =>
            CommentaryScene.Goal,
        _ => null,
    };

    private CommentaryScene CompositeGoal(int clock, double now, bool volley)
    {
        if (now - penaltyTakenAt < 8)
            return CommentaryScene.PenaltyGoal;
        if (WithinWindow(clock, lastKeeperReboundClock, 24))
            return CommentaryScene.ReboundGoal;
        if (volley || WithinWindow(clock, lastShotClock, 8))
            return CommentaryScene.ShotGoalSequence;
        if (WithinWindow(clock, lastLongPassClock, 60))
            return CommentaryScene.LongPassGoal;
        if (WithinWindow(clock, lastPaceyRunClock, 45))
            return CommentaryScene.SoloRunGoal;
        if (WithinWindow(clock, lastCrossClock, 18))
            return CommentaryScene.CrossGoal;
        if (WithinWindow(clock, lastThroughBallClock, 36))
            return CommentaryScene.ThroughBallGoal;
        return WithinWindow(clock, lastCounterAttackClock, 90) ? CommentaryScene.CounterAttackGoal : CommentaryScene.Goal;
    }

    private void ObserveGoalOrigin(MatchSignal signal)
    {
        var code = signal.Code;
        var delivery = Taken(signal) switch
        {
            Preparation.Corner => "corner",
            Preparation.FreeKick => signal.NativeFreeKickTaken ? "direct-freekick" : "freekick",
            _ => null,
        };
        if (delivery != null)
        {
            activeSetPiece = signal.Team is "Home" or "Away" ? (delivery, signal.Team, signal.Clock) : null;
            activeWoodwork = null;
        }
        var knownTeam = signal.Team is "Home" or "Away";
        var woodwork = WoodworkPosition(code);
        if (woodwork != null)
            activeWoodwork = knownTeam ? (woodwork, signal.Team, signal.Clock) : null;
        var endsMove = IsClearance(code) || IsInterception(code) ||
            IsKeeperClaim(code) || IsFoul(code) ||
            code is "EventGoodSaveHeld" or "EventGoalkeeperHeld" or "EventClearForThrow" or "EventMissedChance" or
                "EventRestartGoalKick" or "EventRestartThrowIn" or "EventRestartCorner" or "EventRestartFreekick" or
                "EventRestartIndirectFreekick" or "EventRestartOffside" or "EventTakePenalty";
        if (activeWoodwork is { } rebound && signal.Clock >= rebound.Clock &&
            (!WithinWindow(signal.Clock, rebound.Clock, 12) || endsMove || knownTeam && signal.Team != rebound.Team))
            activeWoodwork = null;
        if (activeSetPiece is not { } piece || signal.Clock < piece.Clock)
            return;
        if (!WithinWindow(signal.Clock, piece.Clock, 24) || endsMove ||
            (MatchSignal.IsPass(code) && knownTeam && signal.Team != piece.Team))
            activeSetPiece = null;
        else if (piece.Kind == "direct-freekick" && (MatchSignal.IsSave(code) || woodwork != null ||
            code is "EventBlockShot" or "EventBlockShotHeader" or "EventGoalieDropsBall" or
                "EventKeeperDropsBallToPreventHandlingOutOfArea" || code.Contains("Spill", StringComparison.Ordinal)))
            activeSetPiece = ("freekick", piece.Team, piece.Clock);
    }

    private void TrackBuildUp(MatchSignal signal, CommentaryScene? scene)
    {
        var code = signal.Code;
        var defensive = IsClearance(code) || IsInterception(code) || code == "EventKeyChallenge" ||
            code.Contains("Tackle", StringComparison.Ordinal);
        if (defensive)
            lastDefensiveActionClock = signal.Clock;
        if (defensive || (scene.HasValue && IsShotAction(scene.Value)) || IsShotOutcome(scene) ||
            IsKeeperClaim(code) || IsCrossEvent(code) || IsFoul(code) || code is "EventClearForThrow" or
                "EventRestartCorner" or "EventRestartFreekick" or "EventRestartOffside")
            lastPassResolutionClock = signal.Clock;
        if (IsCrossEvent(code))
            lastCrossClock = signal.Clock;
        if (IsClearance(code) || IsInterception(code) || IsKeeperClaim(code) || MatchSignal.IsSave(code))
        {
            if (lastCrossClock is int crossClock && WithinWindow(signal.Clock, crossClock, 8))
                DiscardPending(cue => cue.Clock == crossClock && (IsCross(cue.Scene) || cue.Scene == CommentaryScene.FirstTimeCross),
                    "传中已有防守结果，取消旧播报");
            lastCrossClock = null;
        }
        if (IsLongPass(code))
            lastLongPassClock = signal.Clock;
        if (code.Contains("Parry", StringComparison.Ordinal) || code is "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or
            "EventGoalieDropsBall" or "EventKeeperDropsBallToPreventHandlingOutOfArea")
            lastKeeperReboundClock = signal.Clock;
        if (code.Contains("RunPastOpponentWithPace", StringComparison.Ordinal))
            lastPaceyRunClock = signal.Clock;
        if (IsThroughBall(code))
            lastThroughBallClock = signal.Clock;
        if (IsCounterAttack(code))
            lastCounterAttackClock = signal.Clock;
        if (IsThroughBall(code) || IsCounterAttack(code) || code.Contains("RunWithBall", StringComparison.Ordinal) ||
            code.Contains("RunPastOpponent", StringComparison.Ordinal) || code is "EventGetsToTheByline" or "EventGetsToTheBylineDefunct")
            lastBuildUpClock = signal.Clock;
    }

    private static bool IsThroughBall(string code) => code == "EventGreatThroughBall" || code.Contains("KillerBallsOften", StringComparison.Ordinal);

    private static bool IsCounterAttack(string code) => code is "EventTeamOnCounter" or "EventTeamOnCounterNoVsNo";

    internal static bool IsCrossEvent(string code) => code.StartsWith("EventCross", StringComparison.Ordinal) ||
        code.Contains("DevastatingCross", StringComparison.Ordinal);

    private static bool IsLongPass(string code) => code is "EventLongBall" or "EventAttemptPassLongHigh" or "EventAttemptPassLongMid" ||
        code.StartsWith("EventLongBallForward", StringComparison.Ordinal) || code.StartsWith("EventLongBallLeft", StringComparison.Ordinal) ||
        code.StartsWith("EventLongBallRight", StringComparison.Ordinal) || code.StartsWith("EventLongBallBack", StringComparison.Ordinal) ||
        code.StartsWith("EventLongBallIntoArea", StringComparison.Ordinal);

    private static bool IsKeeperClaim(string code) => code is "EventGoalieCatchBall" or "EventGoalkeeperPunch" or
        "EventKeeperPunchesBallAway" or "EventPerfectGoalieSmotherAtFeet";

    private static bool IsHeadedClearance(string code) =>
        code is "EventHeadClear" or "EventHeaderClearance" or "EventWinsBallInAirAndClears" or "EventHeadsUpfield";

    private static bool IsClearance(string code) => code.Contains("Clearance", StringComparison.Ordinal) ||
        code.Contains("ClearBall", StringComparison.Ordinal) || code.Contains("ClearedBall", StringComparison.Ordinal) ||
        IsHeadedClearance(code);

    // 按连续事件关联射门和结果，进球只在清空前读取最后一次未出结果的攻门。
    internal sealed class ShotSequence
    {
        private MatchSignal? start;
        private int? previousIndex;
        private bool hasResult; // 扑救或中框后不能再把原动作当作直接破门。
        private (int Index, int Clock)? firstResult;
        internal bool Missed { get; set; }
        // 新起脚结束单次射门，只有独立动作才断开连续补射。
        internal int Group { get; private set; }
        private string attackingTeam;

        internal void Reset()
        {
            Group++;
            attackingTeam = null;
            ClearAttempt();
        }

        private void ClearAttempt()
        {
            start = null;
            previousIndex = null;
            firstResult = null;
            hasResult = false;
            Missed = false;
        }

        internal void ContinueAtBoundary(MatchSignal marker)
        {
            if (marker.Index == previousIndex + 1)
                previousIndex = marker.Index;
        }

        internal MatchSignal? GoalAttempt(MatchSignal goal) =>
            start is { } shot && !hasResult && goal.Index == previousIndex + 1 &&
            WithinWindow(goal.Clock, shot.Clock, IsVolley(shot.Code) ? 12 : 8) &&
            !Conflicts(shot.PlayerId, shot.Team, goal.PlayerId, goal.Team) ? shot : null;

        internal (MatchSignal? Attempt, (int Index, int Clock)? FirstResult) Observe(MatchSignal signal)
        {
            var code = signal.Code;
            if (previousIndex.HasValue && signal.Index != previousIndex + 1)
                Reset();
            if (signal.Index < 0 || DirectScoringScene(code, signal.NativeAnyGoal) != null)
            {
                Reset();
                return default;
            }
            if (Missed && code == "EventRestartGoalKick")
            {
                var missedShot = (start, firstResult);
                Reset();
                return missedShot;
            }
            // 头球和远射的结果也可能带有起脚动作的标记。
            var isResult = IsResultSignal(code);
            if (IsAttempt(code, isResult) || MatchSignal.IsPenaltyTaken(code))
            {
                if (attackingTeam is "Home" or "Away" && signal.Team is "Home" or "Away" && signal.Team != attackingTeam)
                    Reset();
                else
                    ClearAttempt();
                if (signal.Team is "Home" or "Away") attackingTeam = signal.Team;
                previousIndex = signal.Index;
                start = signal;
                return default;
            }
            previousIndex = signal.Index;
            if (code is "EventSilentClearCutChance" or "EventSilentHalfChance" or "EventGreatMove" or "EventGreatGoalDenied" or
                "EventHighlightMarker" or "EventPlayerLooksMotivated" or "EventPlayerLooksFiredUp" or
                "EventMissedInterception" or "EventRefereePlaysAdvantage" ||
                code.StartsWith("EventMistakePlayerReprieved", StringComparison.Ordinal))
                return default;
            if (MatchSignal.IsPenaltySave(code) && start is { } penalty && MatchSignal.IsPenaltyTaken(penalty.Code))
                return WithinWindow(signal.Clock, penalty.Clock, 24) ? (penalty, null) : default;
            if (code == "EventPenaltyHitsBar" || MatchSignal.IsPenaltyMiss(code) || MatchSignal.IsPenaltySave(code) ||
                !isResult || start is { } attempt && MatchSignal.IsPenaltyTaken(attempt.Code))
            {
                if (code == "EventLooseBallInArea")
                {
                    ClearAttempt();
                    previousIndex = signal.Index;
                }
                else Reset();
                return default;
            }
            hasResult = true;
            if (!start.HasValue) firstResult ??= (signal.Index, signal.Clock);
            return (start, firstResult);
        }

        internal static bool Conflicts(int shotId, string shotTeam, int resultId, string resultTeam) =>
            shotId > 0 && resultId > 0 && shotId != resultId ||
            shotTeam is "Home" or "Away" && resultTeam is "Home" or "Away" && shotTeam != resultTeam;

        internal static bool IsAttempt(string code, bool? result = null) =>
            !(result ?? IsResultSignal(code)) && (ShotAction(code) != null || code is "EventShotFromAngleHope" or
        "EventShotMadeSure" or "EventShotHope" or "EventShotFromAngleBanana" or "EventShotFromAngleChip" or
        "EventShotChip" or "EventShotChipGoalie");

        private static bool IsResultSignal(string code) =>
            MatchSignal.NeedsSaveDescription(code) || WoodworkPosition(code) != null ||
            code.Contains("Woodwork", StringComparison.OrdinalIgnoreCase) ||
            code is "EventKeeperDropsBallToPreventHandlingOutOfArea" or "EventClearedOffLine" or "EventBlockedOnLine" or
                "EventKeyClearance" or "EventIntoSideNetting" or "EventMissedEasyChanceClose" or "EventMissedEasyChanceNotClose" or
                "EventMissedHatTrickEasyChance" or "EventSoloGoalMissed" or "EventPlayerMissesBigChance" ||
            (code.StartsWith("EventShot", StringComparison.Ordinal) || code.StartsWith("EventHeader", StringComparison.Ordinal)) &&
                (code.Contains("Deflected", StringComparison.Ordinal) || code.Contains("Wide", StringComparison.Ordinal) ||
                 code.Contains("Over", StringComparison.Ordinal));
    }

    private static bool IsVolley(string code) =>
        ShotAction(code) is CommentaryScene.VolleyShot or CommentaryScene.HalfVolleyShot;

    private static bool IsFootShot(string code) => code is "EventShotHopeLeftFoot" or "EventShotHopeRightFoot";

    private static CommentaryScene? ShotAction(string code) => code switch
    {
        "EventDefaultShot" or "EventShotLowDrive" or "EventShotBanana" => CommentaryScene.Shot,
        _ when IsFootShot(code) => CommentaryScene.Shot,
        "EventShotVolley" or "EventShotFromAngleVolley" or "EventShotVolleyLeftFoot" or "EventShotVolleyRightFoot" => CommentaryScene.VolleyShot,
        "EventShotHalfVolley" or "EventShotFromAngleHalfVolley" or
            "EventShotHalfVolleyRightFoot" or "EventShotHalfVolleyLeftFoot" => CommentaryScene.HalfVolleyShot,
        "EventShotFreeKick" or "EventShotFromDistanceFreeKick" or "EventShotFromAngleFreeKick" => CommentaryScene.Shot,
        _ when code.StartsWith("EventShot", StringComparison.Ordinal) && code.Contains("Header", StringComparison.Ordinal)
            => CommentaryScene.HeaderShot,
        _ when code.StartsWith("EventShotFromDistance", StringComparison.Ordinal) ||
               code.StartsWith("EventShotDistance", StringComparison.Ordinal) => CommentaryScene.LongRangeShot,
        _ => null
    };

    private CommentaryScene? Classify(MatchSignal signal, MatchSnapshot frame, Preparation? taken) => signal.Code switch
    {
        _ when MatchSignal.IsKickoff(signal.Code) => KickoffScene(signal, frame),
        "EventGoodSaveHeld" or "EventGoalkeeperHeld" => CommentaryScene.HeldSave,
        "EventGoalkeeperTippedWide" or "EventGoodSaveTippedWide" or "EventGoalkeeperTippedOver" => CommentaryScene.TippedSave,
        "EventPenaltyHitsBar" => CommentaryScene.PenaltyMissWoodwork,
        _ when MatchSignal.IsPenaltySave(signal.Code) => CommentaryScene.PenaltySave,
        "EventGreatSaveTippedWide" when WithinWindow(signal.Clock, lastShotClock, 8) => CommentaryScene.TippedSave,
        _ when signal.Code.StartsWith("EventGreatSave", StringComparison.Ordinal) => CommentaryScene.GreatSave,
        "EventBlockShot" or "EventBlockShotHeader" => WithinWindow(signal.Clock, lastShotClock, 8)
            ? CommentaryScene.ShotBlockedSequence : CommentaryScene.BlockedShot,
        "EventGoalkeeperStrugglesToMakeSave" or "EventSaveSecondAttempt" when !WithinWindow(signal.Clock, lastShotClock, 8)
            => CommentaryScene.DifficultSave,
        _ when signal.Code.Contains("Parry", StringComparison.Ordinal) => CommentaryScene.ParriedSave,
        "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or
            "EventKeeperDropsBallToPreventHandlingOutOfArea" => CommentaryScene.KeeperSpill,
        "EventGoalkeeperGivesBallAway" => CommentaryScene.GoalkeeperError,
        _ when MatchSignal.IsSave(signal.Code) => WithinWindow(signal.Clock, lastShotClock, 8)
            ? CommentaryScene.ShotSaveSequence : CommentaryScene.ShotSaved,
        "EventClearedOffLine" or "EventBlockedOnLine" or "EventKeyClearance" => CommentaryScene.GoalLineClearance,
        _ when WoodworkPosition(signal.Code) != null || signal.Code.Contains("Woodwork", StringComparison.OrdinalIgnoreCase)
            => CommentaryScene.Woodwork,
        _ when IsBigMissCandidate(signal) => BigMissScene(signal, frame),
        "EventIntoSideNetting" => ShotMissScene(signal, CommentaryScene.SideNetting),
        _ when signal.Code.Contains("JustWide", StringComparison.Ordinal) => ShotMissScene(signal, CommentaryScene.ShotJustWide),
        _ when signal.Code.Contains("JustOver", StringComparison.Ordinal) => ShotMissScene(signal, CommentaryScene.ShotJustOver),
        _ when signal.Code.Contains("WellWide", StringComparison.Ordinal) || signal.Code.Contains("WellOver", StringComparison.Ordinal)
            => ShotMissScene(signal, CommentaryScene.WaywardShot),
        "EventShotOver" or "EventHeaderOver" or "EventShotWide" or "EventHeaderWide" => CommentaryScene.ShotMissSequence,
        _ when MatchSignal.IsPenaltyMiss(signal.Code) ||
               signal.Code.StartsWith("EventShotWide", StringComparison.Ordinal) || signal.Code.StartsWith("EventShotOver", StringComparison.Ordinal)
            => ShotMissScene(signal, CommentaryScene.MissedChance),
        _ when signal.Code.StartsWith("EventShotDeflected", StringComparison.Ordinal) ||
               signal.Code.StartsWith("EventHeaderDeflected", StringComparison.Ordinal) => CommentaryScene.DeflectedShot,
        "EventAssistantRefRaisesFlagForOffside" => CommentaryScene.OffsideFlag,
        "EventRestartOffside" when !WithinWindow(signal.Clock, lastOffsideFlagClock, 500) => CommentaryScene.OffsideFlag,
        "EventCloseOffsideCall" => CommentaryScene.CloseOffside,
        "EventYellowCard" => CommentaryScene.YellowCard,
        "EventPlayerBookedMissesNextMatch" => null,
        "EventBookedForPersistentFouling" => CommentaryScene.PersistentFoulingCard,
        "EventBookedForAbusingOfficial" => CommentaryScene.DissentCard,
        "EventPlayerDoneForDiving" => CommentaryScene.SimulationCard,
        _ when signal.NativeSendingOff || signal.Code.StartsWith("EventSentOff", StringComparison.Ordinal) ||
               signal.Code.StartsWith("EventSecondYellowCard", StringComparison.Ordinal) => CommentaryScene.RedCard,
        "EventRefereeCallsPlayerOver" => CommentaryScene.RefereeCallsPlayerOver,
        "EventTickingOff" => CommentaryScene.RefereeVerbalWarning,
        "EventRefereePlaysAdvantage" => CommentaryScene.Advantage,
        "EventRefereePlayedAdvantageButBroughtBack" => CommentaryScene.AdvantageBroughtBack,
        "EventTeamHadBetterOfHalfWinning" => CommentaryScene.HalfControl,
        "EventTeamPlayedBrilliantHalf" => signal.Team == "Home"
            ? CommentaryScene.BrilliantFirstHalfHome : CommentaryScene.BrilliantFirstHalfAway,
        "EventFttTeamPlayedBrilliantSecondHalf" => signal.Team == "Home"
            ? CommentaryScene.BrilliantSecondHalfHome : CommentaryScene.BrilliantSecondHalfAway,
        _ when signal.Code.Contains("Booked", StringComparison.Ordinal) || signal.Code.Contains("Booking", StringComparison.Ordinal)
            => CommentaryScene.YellowCard,
        "EventHandBall" or "EventHandBallPastTense" => CommentaryScene.HandballFoul,
        _ when signal.Code.StartsWith("EventFoul", StringComparison.Ordinal) => FoulScene(signal.Code),
        "EventRestartCorner" => AwardCorner(signal, frame),
        _ when taken == Preparation.Corner => StartCornerDelivery(signal.Clock),
        "EventPlayersRaceForLongBall" => IsCornerActive(signal.Clock) ? CommentaryScene.CornerTaken : CommentaryScene.LongBallChase,
        "EventClearForThrow" => NoteClearForThrow(signal.Clock),
        "EventRestartThrowIn" or "EventRestartGoalKick" => BallOutScene(signal),
        _ when taken == Preparation.Throw => NoteThrowInTaken(signal.Clock),
        _ when taken == Preparation.GoalKick => CommentaryScene.GoalKickTaken,
        "EventRestartPenalty" => CommentaryScene.PenaltyAwarded,
        "EventPenaltyClaimSound" => CommentaryScene.PenaltyAppeal,
        _ when signal.Code.StartsWith("EventPenaltyAppeal", StringComparison.Ordinal) => CommentaryScene.PenaltyAppeal,
        _ when taken == Preparation.Penalty => CommentaryScene.PenaltyTaken,
        _ when signal.NativePenaltyContext => PenaltySetup(signal.Team, frame),
        "EventRestartFreekick" or "EventRestartIndirectFreekick" => signal.Clock < 18750 ? CommentaryScene.FreeKickAwarded
            : WithinWindow(signal.Clock, lastDangerousPositionClock, 24) ? CommentaryScene.LateDangerousFreeKick
            : CommentaryScene.LateFreeKick,
        _ when ShotAction(signal.Code) is { } shot => shot,
        _ when taken == Preparation.FreeKick => CommentaryScene.FreeKickTaken,
        _ when signal.Code.StartsWith("EventFreeKickChance", StringComparison.Ordinal) => CommentaryScene.DangerousFreeKick,
        "EventGoalkeeperClearBall" or "EventGoalkeeperClearanceFromHeld" => CommentaryScene.GoalkeeperClearance,
        "EventGoalkeeperThrowPass" => CommentaryScene.GoalkeeperDistribution,
        _ when IsKeeperClaim(signal.Code) => WithinWindow(signal.Clock, lastCrossClock, 8)
            ? CommentaryScene.ClaimAfterCross : CommentaryScene.KeeperClaim,
        _ when IsHeadedClearance(signal.Code) => CommentaryScene.HeadedClearance,
        "EventPickUpFreeBall" => CommentaryScene.LooseBallRecovery,
        "EventLooseBallInArea" => CommentaryScene.LooseBall,
        "EventPoorGoalKick" => CommentaryScene.PoorGoalKick,
        "EventGoalieBlamesDefense" => CommentaryScene.KeeperBlamesDefence,
        "EventKeyChallenge" => CommentaryScene.ImportantChallenge,
        "EventPlayerTimeWastingByFakingInjury" => null,
        "EventPlayerInjuredForcedOff" => NoteForcedOffInjury(signal),
        "EventReplacingInjuredPlayer" => ConfirmInjurySubstitution(signal),
        _ when signal.Code.Contains("OnFieldTreatment", StringComparison.Ordinal) => CommentaryScene.OnFieldTreatment,
        "EventThrowReturnPossessionAfterInjury" => CommentaryScene.FairPlayReturn,
        "EventPlayerPutsBallOutOfPlayForInjury" or "EventPlayerPutsBallOutOfPlayForInjuryToOwnPlayer" or
            "EventPlayerPutsBallOutOfPlayForInjuryToSelf" => CommentaryScene.InjuryRestart,
        _ when signal.Code.Contains("Injured", StringComparison.Ordinal) || signal.Code.Contains("Treatment", StringComparison.Ordinal) ||
               signal.Code.Contains("HurtInChallenge", StringComparison.Ordinal) => CommentaryScene.Injury,
        "EventRobsUnderPressureDefender" => CommentaryScene.Interception,
        _ when IsInterception(signal.Code) => WithinWindow(signal.Clock, lastPassClock, 10)
            ? CommentaryScene.PassInterceptedSequence : WithinWindow(signal.Clock, lastBuildUpClock, 20)
                ? CommentaryScene.AttackingMoveStopped : CommentaryScene.Interception,
        "EventClearBall" when WithinWindow(signal.Clock, lastBuildUpClock, 20) => CommentaryScene.AttackingMoveStopped,
        "EventClearBall" when WithinWindow(signal.Clock, lastInterceptionClock, 6) => CommentaryScene.ClearanceAfterInterception,
        "EventPassBallDownLine" => CommentaryScene.PassDownLine,
        "EventOneTwoPass" => CommentaryScene.OneTwoPass,
        "EventAttemptPassFloor" => CommentaryScene.ShortPass,
        "EventHeaderBackToKeeper" or "EventBadHeaderBackToKeeper" => CommentaryScene.HeaderBackToKeeper,
        "EventPassBackToKeeper" or "EventBadPassBackToKeeper" or "EventPassLongBackToKeeper" or
            "EventBadPassLongBackToKeeper" => CommentaryScene.PassBackToKeeper,
        "EventHeaderPass" or "EventKnockdownHeader" => CommentaryScene.HeaderPass,
        _ when signal.Code.StartsWith("EventHeadedPass", StringComparison.Ordinal) => CommentaryScene.HeaderPass,
        _ when IsCrossEvent(signal.Code) => CrossScene(signal.Code),
        _ when IsThroughBall(signal.Code) => CommentaryScene.ThroughBall,
        _ when IsLongPass(signal.Code) => CommentaryScene.LongPass,
        "EventGreatFirstTouch" or "EventFindsAGapGreatFirstTouch" or "EventGreatFirstTouchWet" => CommentaryScene.GreatFirstTouch,
        "EventControlBallWithChest" => CommentaryScene.ChestControl,
        "EventPlayerOverhitsPass" or "EventPlayerOverhitsPassWind" or "EventBadPassInOwnArea" or
            "EventMoveOntoPoorPass" => CommentaryScene.PoorPass,
        _ when signal.Code.StartsWith("EventLoseControlOfBall", StringComparison.Ordinal) => CommentaryScene.LostControl,
        "EventPressurePaysOff" or "EventTeamHavingToWithstandPressure" => CommentaryScene.AttackingPressure,
        "EventPromisingPosition" or "EventInLeftAttack" or "EventInRightAttack" or "EventInCentralAttack" or
            "EventDangerousPositionSound" => CommentaryScene.DangerousAttack,
        _ when IsCounterAttack(signal.Code) => CommentaryScene.CounterAttack,
        "EventWait" => signal.DisplayText.Contains("forced to hold", StringComparison.OrdinalIgnoreCase)
            ? CommentaryScene.WaitUnderPressure : CommentaryScene.WaitOnBall,
        _ when signal.Code.Contains("Tackle", StringComparison.Ordinal)
            => lastRunClock.HasValue && (long)signal.Clock - lastRunClock.Value is >= 0 and <= 20
                ? CommentaryScene.RunStopped : CommentaryScene.Tackle,
        "EventRunPastOpponent" => CommentaryScene.Run,
        "EventRunPastOpponentWithPace" => CommentaryScene.RunAtPace,
        "EventCutsInside" => CommentaryScene.CutsInside,
        "EventGetsToTheByline" or "EventGetsToTheBylineDefunct" => CommentaryScene.ReachesByline,
        "EventGoRoundKeeper" or "EventGoRoundKeeperOutsideArea" => CommentaryScene.RoundsKeeper,
        "EventGoalkeeperGoesForward" => CommentaryScene.GoalkeeperJoinsAttack,
        "EventHoldNearCornerFlag" or "EventPlayerHeadsForCornerFlag" or "EventPlayerHoldsBallInCorner" => CommentaryScene.CornerFlagManagement,
        "EventCreateSpaceWithSkillMove" or "EventPlayBallAheadAndRunOntoWithSkillMoveBasic" => CommentaryScene.Dribble,
        "EventFindsAGap" => CommentaryScene.FindsAGap,
        "EventSittingBack" => CommentaryScene.SittingBack,
        "EventTeamKeepPossession" => CommentaryScene.Possession,
        "EventTouchlineInstructionEncourage" => CommentaryScene.TouchlineEncouragement,
        "EventTouchlineInstructionShowSomePassion" or "EventTouchlineShoutUpYourGame" => CommentaryScene.TouchlineShowSomePassion,
        "EventTouchlineInstructionBerate" => signal.Team == "Home"
            ? CommentaryScene.TouchlineBerateHome : CommentaryScene.TouchlineBerateAway,
        "EventPlayerTakesHisTime" or "EventTeamTempoTooSlow" => CommentaryScene.SlowTempo,
        "EventPlayerTakesTimeWithThrow" or "EventPlayerTakesTimeWithSetPiece" or "EventPlayerTakesShortCornerTimeWaste"
            => CommentaryScene.DelayedRestart,
        "EventCleanThrough" => CommentaryScene.OneOnOneChance,
        "EventMakingChange" => CommentaryScene.SubstitutionPreparation,
        "EventSubstitutionAtHalfTime" or "EventDoubleSubstitutionAtHalfTime" or "EventTripleSubstitutionAtHalfTime" or
            "EventMassChangesAtHalfTime" => ConfirmHalftimeSubstitution(signal.Clock),
        "EventDoubleSubstitution" => CommentaryScene.DoubleSubstitution,
        "EventTripleSubstitution" => CommentaryScene.TripleSubstitution,
        _ when MatchSignal.IsSubstitution(signal.Code) => SubstitutionScene(signal, frame),
        _ when signal.Code.StartsWith("EventChangeFormation", StringComparison.Ordinal) => FormationChange(signal.Team, frame),
        _ when signal.Code.StartsWith("EventTimeAddedOn", StringComparison.Ordinal) => AddedTimeScene(frame),
        _ when signal.Code.StartsWith("EventPassShort", StringComparison.Ordinal) ||
               signal.Code.StartsWith("EventPassMedium", StringComparison.Ordinal) => PassScene(signal.Code),
        _ => null,
    };

    internal static CommentaryScene AlignSaveWithDescription(CommentaryScene scene, string text)
    {
        if (scene is not (CommentaryScene.ShotSaved or CommentaryScene.ShotSaveSequence or CommentaryScene.HeldSave or
            CommentaryScene.TippedSave or CommentaryScene.ParriedSave or CommentaryScene.KeeperSpill or CommentaryScene.BlockedShot or
            CommentaryScene.ShotBlockedSequence) || string.IsNullOrWhiteSpace(text))
            return scene;
        if (Mentions("spilled") || Mentions("squirm"))
            return CommentaryScene.KeeperSpill;
        if (Mentions("parried"))
            return CommentaryScene.ParriedSave;
        if (Mentions("tipped") || Mentions("pushed") || Mentions("turned away"))
            return CommentaryScene.TippedSave;
        if (Mentions("gathered") || Mentions("held") || Mentions("clutched"))
            return CommentaryScene.HeldSave;
        return Mentions("keeper") || Mentions("between the ball and goal") ? CommentaryScene.ShotSaveSequence : scene;

        bool Mentions(string term) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    internal static CommentaryScene CrossScene(string code)
    {
        if (code.Contains("FirstTime", StringComparison.Ordinal))
            return CommentaryScene.FirstTimeCross;
        var left = code.Contains("FromLeft", StringComparison.Ordinal);
        var right = code.Contains("FromRight", StringComparison.Ordinal);
        if (code.Contains("High", StringComparison.Ordinal))
            return left ? CommentaryScene.HighCrossLeft : right ? CommentaryScene.HighCrossRight : CommentaryScene.Cross;
        if (code.Contains("Low", StringComparison.Ordinal))
            return left ? CommentaryScene.LowCrossLeft : right ? CommentaryScene.LowCrossRight : CommentaryScene.Cross;
        return CommentaryScene.Cross;
    }

    private static bool IsFoul(string code) => code.StartsWith("EventFoul", StringComparison.Ordinal) ||
        code is "EventHandBall" or "EventHandBallPastTense";

    private CommentaryScene? WeatherScene(string code, double now)
    {
        if (WeatherQualifiedActions.Any(word => code.Contains(word, StringComparison.Ordinal)))
            return null;
        CommentaryScene? scene = code switch
        {
            _ when code.Contains("Waterlogged", StringComparison.Ordinal) => CommentaryScene.WeatherWaterlogged,
            _ when code.Contains("Snow", StringComparison.Ordinal) => CommentaryScene.WeatherSnow,
            _ when code.Contains("Muddy", StringComparison.Ordinal) => CommentaryScene.WeatherMuddy,
            _ when code.Contains("Icy", StringComparison.Ordinal) => CommentaryScene.WeatherIcy,
            _ when code.Contains("Wind", StringComparison.Ordinal) => CommentaryScene.WeatherWindy,
            _ when code.Contains("Wet", StringComparison.Ordinal) || code.Contains("Rain", StringComparison.Ordinal) => CommentaryScene.WeatherWet,
            _ => null,
        };
        if (!scene.HasValue || lastWeatherCall.TryGetValue(scene.Value, out var previous) && now - previous < 300)
            return null;
        lastWeatherCall[scene.Value] = now;
        return scene;
    }

    private int? ObservePassChain(MatchSignal signal)
    {
        if (signal.Team is not ("Home" or "Away"))
            return null;
        if (passingPhase != possessionPhase || !WithinWindow(signal.Clock, lastTeamPassClock, 75))
            EndPassingSequence();
        passingPhase = possessionPhase;
        lastTeamPassClock = signal.Clock;
        passingChain.Add((signal.Clock, signal.Index));
        return passingChain.Count >= 8 && (long)signal.Clock - passingChain[0].Clock >= 80 &&
            !WithinWindow(signal.Clock, lastPassSequenceClock, 375) ? passingChain[0].Clock : null;
    }

    private void EndPassingSequence()
    {
        passingChain.Clear();
        DiscardPending(item => item.FirstCoveredPass.HasValue, "新的动作已经结束这轮传球");
    }

    private static bool PassCoveredBy(CommentaryCue pass, CommentaryCue sequence) =>
        IsRoutineLeadIn(pass.Scene) && pass.Team == sequence.Team && pass.PossessionPhase == sequence.PossessionPhase &&
        sequence.FirstCoveredPass is int first && pass.Clock >= first && pass.Clock <= sequence.Clock &&
        pass.SignalIndex >= 0 && pass.SignalIndex <= sequence.SignalIndex;

    private static bool IsRoutinePass(CommentaryScene scene) => scene is CommentaryScene.ShortPass or
        CommentaryScene.MediumPass or CommentaryScene.LeftPass or CommentaryScene.RightPass or CommentaryScene.ForwardPass or
        CommentaryScene.BackwardPass or CommentaryScene.HeaderPass or CommentaryScene.HeaderBackToKeeper or CommentaryScene.PassBackToKeeper;

    private static bool IsBuildUp(CommentaryScene scene) => IsRoutinePass(scene) || scene is
        CommentaryScene.PassingSequence or CommentaryScene.OneTwoPass or CommentaryScene.FirstTimePass or CommentaryScene.ThroughBall or
        CommentaryScene.WaitOnBall or CommentaryScene.WaitUnderPressure or CommentaryScene.LongPass or
        CommentaryScene.PassDownLine or CommentaryScene.LongBallChase;

    private static bool IsStateOfPlay(CommentaryScene scene) => scene is CommentaryScene.PassingSequence or
        CommentaryScene.AttackingPressure or CommentaryScene.SustainedPressure or CommentaryScene.OpenMatch or CommentaryScene.ProtectingLead or
        CommentaryScene.ChasingEqualiser or CommentaryScene.RepeatedChances or CommentaryScene.QuietSpell or CommentaryScene.LateSiege or
        CommentaryScene.ResponseAfterConceding or CommentaryScene.EndToEnd or CommentaryScene.MomentumShift or CommentaryScene.SlowTempo or
        CommentaryScene.SittingBack;

    internal static string RoutinePlaybackGroup(CommentaryCue cue)
    {
        if (cue.Scene == CommentaryScene.TacticalAnalysis)
            return "智能解说";
        var tier = BroadcastTier(cue.Scene);
        if (tier == 1 || IsStateOfPlay(cue.Scene))
            return "走势";
        if (tier == 2 || cue.SecondHalfRestart || cue.ReplayOf.HasValue || MatchIntroduction.IsLineupScene(cue.Scene))
            return "重点";
        return "日常";
    }

    private string RoutineIntervalReason(CommentaryCue cue, double now, string stage)
    {
        var group = RoutinePlaybackGroup(cue);
        var (previous, minimum) = group switch
        {
            "日常" => (lastBuildUpPlayback, routineInterval),
            "走势" => (lastStateOfPlayPlayback, stateOfPlayInterval),
            _ => ((double?)null, 0),
        };
        if (group == "智能解说" && !TacticalIntervalElapsed(now))
            return $"{stage}：智能解说间隔未到";
        return previous is double started && now - started < minimum
            ? FormattableString.Invariant($"{stage}：{group}播报间隔未到（{now - started:F3} / {minimum} 秒）")
            : null;
    }

    internal static bool IsRequiredPlayback(CommentaryCue cue) =>
        IsShotOutcome(cue.Scene) || CanInterruptLive(cue.Scene) || MatchIntroduction.IsOpeningScene(cue.Scene) || IsAddedTime(cue.Scene) ||
        IsPenaltySetup(cue.Scene) || cue.Scene is CommentaryScene.VarReview or CommentaryScene.VarPenaltyReview or
            CommentaryScene.DisallowedGoal or CommentaryScene.IllegalGoal;

    private static bool IsImmediate(CommentaryScene scene) => IsCross(scene) || scene is CommentaryScene.FirstTimeCross or
        CommentaryScene.CornerAfterDefence or CommentaryScene.OffsideFlag or CommentaryScene.CloseOffside or
        CommentaryScene.FindsAGap or CommentaryScene.OneOnOneChance or CommentaryScene.GoalkeeperJoinsAttack;

    private static bool IsAddedTime(CommentaryScene scene) =>
        scene is CommentaryScene.AddedTimeLevel or CommentaryScene.AddedTimeOneGoal or CommentaryScene.AddedTimeComfortable;

    private static bool IsFoulCall(CommentaryCue cue) =>
        IsFoul(cue.Source) || cue.Scene == CommentaryScene.FoulFreeKickSequence;

    private static bool IsFreeKickAward(string code) => code is "EventRestartFreekick" or "EventRestartIndirectFreekick";

    private (HashSet<(int, int)> Fouls, HashSet<(int, int)> Restarts) FindCombinedFouls(
        IReadOnlyList<MatchSignal> signals, double now, Func<CommentaryCue, bool> hasRecording)
    {
        var fouls = signals.Where(signal => IsFoul(signal.Code)).ToArray();
        var restarts = signals.Where(signal => IsFreeKickAward(signal.Code)).ToArray();
        var combinedFouls = new HashSet<(int, int)>();
        var combinedRestarts = new HashSet<(int, int)>();
        foreach (var foul in fouls)
        {
            var matches = restarts.Where(restart => LinksFoulAndRestart(foul, restart)).Take(2).ToArray();
            if (matches.Length != 1 || fouls.Count(other => LinksFoulAndRestart(other, matches[0])) != 1 ||
                pending.Any(cue => IsFoulCall(cue) && !HasExpired(cue, now) &&
                    WithinWindow(matches[0].Clock, cue.Clock, 12) && OpposingMatchTeams(cue.Team, matches[0].Team)) ||
                !hasRecording(new CommentaryCue(CommentaryScene.FoulFreeKickSequence, foul.Code, foul.Clock, now)))
                continue;
            combinedFouls.Add((foul.Index, foul.Clock));
            combinedRestarts.Add((matches[0].Index, matches[0].Clock));
        }
        return (combinedFouls, combinedRestarts);
    }

    private static bool LinksFoulAndRestart(MatchSignal foul, MatchSignal restart) =>
        WithinWindow(restart.Clock, foul.Clock, 12) && OpposingMatchTeams(foul.Team, restart.Team);

    private static bool OpposingMatchTeams(string first, string second) =>
        first is "Home" or "Away" && second is "Home" or "Away" && first != second;

    private CommentaryScene ConfirmHalftimeSubstitution(int clock)
    {
        lastHalfTransitionClock ??= clock;
        secondHalfStarted = true;
        return CommentaryScene.HalfTimeSubstitution;
    }

    private CommentaryScene NoteForcedOffInjury(MatchSignal signal)
    {
        var team = signal.Team is "Home" or "Away" ? signal.Team : "";
        forcedOffByTeam[team] = signal.Clock;
        return CommentaryScene.Injury;
    }

    internal static bool IsPenaltySetup(CommentaryScene scene) => scene is CommentaryScene.PenaltyTaken or CommentaryScene.Penalty or
        CommentaryScene.PenaltyBreakDeadlock or CommentaryScene.PenaltyTakeLead or CommentaryScene.PenaltyEqualiser or
        CommentaryScene.PenaltyPullsOneBack or CommentaryScene.PenaltyExtendLead;

    private bool IsBigMissCandidate(MatchSignal signal)
    {
        var code = signal.Code;
        if (code is "EventMissedEasyChanceClose" or "EventMissedEasyChanceNotClose" or "EventMissedHatTrickEasyChance" or
            "EventSoloGoalMissed" or "EventPlayerMissesBigChance")
            return true;
        return WithinWindow(signal.Clock, lastClearChanceClock, 90) &&
            (code.StartsWith("EventShotWide", StringComparison.Ordinal) || code.StartsWith("EventShotOver", StringComparison.Ordinal) ||
             code.StartsWith("EventShotWell", StringComparison.Ordinal) || code.StartsWith("EventShotJust", StringComparison.Ordinal) ||
             code.StartsWith("EventHeaderWide", StringComparison.Ordinal) || code.StartsWith("EventHeaderOver", StringComparison.Ordinal) ||
             code.StartsWith("EventHeaderJust", StringComparison.Ordinal) || code == "EventIntoSideNetting");
    }

    private CommentaryScene? BigMissScene(MatchSignal signal, MatchSnapshot frame)
    {
        if (WithinWindow(signal.Clock, unmatchedScoreClock, 60) || WithinWindow(signal.Clock, recentGoal?.Clock, 60))
            return null;
        if (WithinWindow(signal.Clock, lastLongRangeShotClock, 12))
            return CommentaryScene.MissedChance;
        return signal.Clock >= 18750 && Math.Abs(frame.HomeGoals - frame.AwayGoals) <= 1
            ? CommentaryScene.LateBigMiss : CommentaryScene.BigMiss;
    }

    private CommentaryScene NoteClearForThrow(int clock)
    {
        lastClearForThrowClock = clock;
        return CommentaryScene.ThrowInAwarded;
    }

    private CommentaryScene NoteThrowInTaken(int clock)
    {
        lastThrowInTakenClock = clock;
        return CommentaryScene.ThrowInTaken;
    }

    private CommentaryScene? BallOutScene(MatchSignal signal)
    {
        var throwIn = signal.Code == "EventRestartThrowIn";
        if (throwIn && (lastClearForThrowClock == signal.Clock || lastThrowOutClock == signal.Clock ||
            (!lastThrowInTakenClock.HasValue || lastClearForThrowClock >= lastThrowInTakenClock) &&
            WithinWindow(signal.Clock, lastClearForThrowClock, 150)))
            return null;
        if (WithinWindow(signal.Clock, lastPassClock, 10) &&
            (!lastPassResolutionClock.HasValue || lastPassClock > lastPassResolutionClock))
        {
            lastPassClock = null;
            if (throwIn)
                lastThrowOutClock = signal.Clock;
            return throwIn ? CommentaryScene.PassRunsOutForThrowIn : CommentaryScene.PassRunsOutForGoalKick;
        }
        if (throwIn)
            return WithinWindow(signal.Clock, lastDefensiveActionClock, 12)
                ? CommentaryScene.ThrowAfterDefence : CommentaryScene.ThrowInAwarded;
        return WithinWindow(signal.Clock, lastMissClock, 3) ? CommentaryScene.GoalKickAfterMiss : CommentaryScene.GoalKickAwarded;
    }

    private static CommentaryScene PenaltySetup(string team, MatchSnapshot frame)
    {
        if (team is not ("Home" or "Away"))
            return CommentaryScene.Penalty;
        if (frame.HomeGoals == 0 && frame.AwayGoals == 0)
            return CommentaryScene.PenaltyBreakDeadlock;
        var lead = team == "Home" ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
        return lead switch
        {
            0 => CommentaryScene.PenaltyTakeLead,
            -1 => CommentaryScene.PenaltyEqualiser,
            < -1 => CommentaryScene.PenaltyPullsOneBack,
            _ => CommentaryScene.PenaltyExtendLead,
        };
    }

    private static CommentaryScene FormationChange(string team, MatchSnapshot frame)
    {
        if (team is not ("Home" or "Away"))
            return CommentaryScene.FormationChange;
        var lead = team == "Home" ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
        return lead switch
        {
            < 0 => CommentaryScene.FormationChangeChasing,
            > 0 => CommentaryScene.FormationChangeProtecting,
            _ => CommentaryScene.FormationChangeLevel,
        };
    }

    private bool ConsumeForcedOffInjury(MatchSignal signal)
    {
        var team = signal.Team is "Home" or "Away" ? signal.Team : "";
        if (!forcedOffByTeam.TryGetValue(team, out var injuryClock) || !WithinWindow(signal.Clock, injuryClock, 1500))
        {
            team = "";
        }
        return forcedOffByTeam.TryGetValue(team, out injuryClock) &&
            WithinWindow(signal.Clock, injuryClock, 1500) && forcedOffByTeam.Remove(team);
    }

    private CommentaryScene? ConfirmInjurySubstitution(MatchSignal signal)
    {
        var injuredPlayerConfirmed = ConsumeForcedOffInjury(signal);
        if (!injuredPlayerConfirmed && signal.Team is "Home" or "Away" &&
            (reportedInjuryReplacementByTeam.TryGetValue(signal.Team, out var reported) &&
             WithinWindow(signal.Clock, reported.Clock, 1) ||
             pending.Any(cue => cue.Scene == CommentaryScene.InjurySubstitution && cue.Team == signal.Team &&
                 WithinWindow(signal.Clock, cue.Clock, 1))))
            return null;
        return CommentaryScene.InjurySubstitution;
    }

    private CommentaryScene? SubstitutionScene(MatchSignal signal, MatchSnapshot frame)
    {
        if (ConsumeForcedOffInjury(signal))
            return CommentaryScene.InjurySubstitution;
        if (!string.IsNullOrWhiteSpace(signal.PlayerText) &&
            (reportedInjuryReplacementByTeam.TryGetValue(signal.Team, out var reported) &&
             reported == (signal.Clock, signal.PlayerText) ||
             pending.Any(cue => cue.Scene == CommentaryScene.InjurySubstitution && cue.Team == signal.Team &&
                 cue.Clock == signal.Clock && cue.Player == signal.PlayerText)))
            return null;
        if (signal.Clock is >= 11250 and <= HalfTransitionEnd)
            return CommentaryScene.HalfTimeSubstitution;
        if (signal.Clock <= 6250)
            return CommentaryScene.EarlySubstitution;
        if (signal.Clock < 18750)
            return CommentaryScene.Substitution;
        var lead = signal.Team switch
        {
            "Home" => frame.HomeGoals - frame.AwayGoals,
            "Away" => frame.AwayGoals - frame.HomeGoals,
            _ => 0,
        };
        return lead switch
        {
            < 0 => CommentaryScene.LateSubstitutionChasing,
            > 0 => CommentaryScene.LateSubstitutionProtecting,
            _ => CommentaryScene.Substitution,
        };
    }

    private static bool IsInterception(string code) => code.Contains("Intercept", StringComparison.Ordinal) &&
        !code.Contains("MissedIntercept", StringComparison.Ordinal);

    internal static CommentaryScene FoulScene(string code)
    {
        var foul = code.AsSpan("EventFoul".Length);
        if (foul.StartsWith("Trip", StringComparison.Ordinal))
            return CommentaryScene.TripFoul;
        if (foul.StartsWith("ShirtTug", StringComparison.Ordinal))
            return CommentaryScene.ShirtPullFoul;
        if (foul.StartsWith("TwoFootedTackle", StringComparison.Ordinal))
            return CommentaryScene.TwoFootedFoul;
        if (foul.StartsWith("SlideTackle", StringComparison.Ordinal))
            return CommentaryScene.SlidingTackleFoul;
        if (foul.StartsWith("FootTooHigh", StringComparison.Ordinal))
            return CommentaryScene.HighFootFoul;
        if (foul.StartsWith("Push", StringComparison.Ordinal))
            return CommentaryScene.PushFoul;
        return foul.StartsWith("Obstruct", StringComparison.Ordinal) ? CommentaryScene.ObstructionFoul : CommentaryScene.Foul;
    }

    private CommentaryScene ShotMissScene(MatchSignal signal, CommentaryScene outcome) =>
        WithinWindow(signal.Clock, lastShotClock, 8) ? CommentaryScene.ShotMissSequence : outcome;

    private static string MissPosition(string code) => code switch
    {
        "EventShotOver" or "EventHeaderOver" => "shotmisssequence/high",
        "EventShotWide" or "EventHeaderWide" => "shotmisssequence/wide",
        "EventIntoSideNetting" => "shotmisssequence/side-netting",
        _ => code.Contains("Just", StringComparison.Ordinal) ? "shotmisssequence/close" : "shotmisssequence/normal",
    };

    internal static string WoodworkPosition(string code)
    {
        if (code.Contains("Crossbar", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("HitsBar", StringComparison.OrdinalIgnoreCase) || code.Contains("ClipsBar", StringComparison.OrdinalIgnoreCase))
            return "woodwork/bar";
        return code.Contains("HitsPost", StringComparison.OrdinalIgnoreCase) || code.Contains("ClipsPost", StringComparison.OrdinalIgnoreCase)
            ? "woodwork/post" : null;
    }

    private void QueueHalftime(MatchSnapshot frame, MatchSignal signal, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (secondHalfKickoffClock.HasValue)
            return;
        if (signal.Code == "EventHalfTimeWhistle" && !halftimeWhistleSeen)
        {
            lastHalfTransitionClock = signal.Clock;
            halftimeWhistleSeen = true;
        }
        if (tacticalIntervalClock.HasValue)
            return;
        secondHalfStarted = true;
        lastHalfTransitionClock ??= signal.Clock;
        activeSetPiece = null;
        activeWoodwork = null;
        matchFlow.MarkHalftime(signal.Clock);
        tacticalIntervalClock = frame.Clock;
        pendingVerbalWarning = null;
        refereeCalledPlayerAt = null;
        DiscardPending(cue => !IsFullTime(cue.Scene) && cue.Scene != CommentaryScene.HalfTimeSubstitution, "比赛进入中场");
        if (frame.Aggregate is { } aggregate)
            Queue(new CommentaryCue(CommentaryScene.AggregateHalfTime, signal.Code, signal.Clock, now,
                AggregateCommentary.Position(CommentaryScene.AggregateHalfTime, aggregate)) { DiagnosticEventIndex = signal.Index }, hasRecording);
        else
            Queue(new CommentaryCue(HalfTimeScene(frame.HomeGoals, frame.AwayGoals), signal.Code, signal.Clock, now)
                { DiagnosticEventIndex = signal.Index }, hasRecording);
    }

    private CommentaryScene? KickoffScene(MatchSignal signal, MatchSnapshot frame)
    {
        var clock = signal.Clock;
        var goalClock = unmatchedGoal?.Clock ?? recentGoal?.Clock;
        if (!secondHalfStarted && WithinWindow(clock, lastHalfTransitionClock, 150) &&
            (!goalClock.HasValue || goalClock.Value <= lastHalfTransitionClock.Value))
            secondHalfStarted = true;
        if (!secondHalfStarted && clock >= 12000 &&
            ((clock <= HalfTransitionEnd && (!goalClock.HasValue || (long)clock - goalClock.Value > 625)) ||
             signal.DisplayText.Contains("second half", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("off and running", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get the game underway", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get the game under way", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get us started", StringComparison.OrdinalIgnoreCase)))
            secondHalfStarted = true;

        var leading = Math.Max(frame.HomeGoals, frame.AwayGoals);
        var trailing = Math.Min(frame.HomeGoals, frame.AwayGoals);
        var halfTransition = secondHalfKickoffClock ?? lastHalfTransitionClock;
        var followsGoal = goalClock is int scoredAt && halfTransition is int startedAt &&
            scoredAt > startedAt && WithinWindow(clock, scoredAt, 625);
        if (secondHalfStarted && clock is >= 11250 and <= HalfTransitionEnd && !followsGoal)
        {
            if (secondHalfKickoffClock.HasValue)
                return null;
            secondHalfKickoffClock = clock;
            return (leading - trailing) switch
            {
                0 => CommentaryScene.SecondHalfRestartLevel,
                1 => CommentaryScene.SecondHalfRestartOneGoal,
                _ => CommentaryScene.SecondHalfRestartComfortableLead,
            };
        }
        return (leading, trailing) switch
        {
            (0, 0) => clock is >= 0 and <= 60 ? CommentaryScene.Kickoff : null,
            _ when leading == trailing => CommentaryScene.RestartLevel,
            (1, 0) => CommentaryScene.RestartOneNil,
            (2, 0) => CommentaryScene.RestartTwoNil,
            (2, 1) => CommentaryScene.RestartTwoOne,
            _ when leading - trailing >= 2 => CommentaryScene.RestartComfortableLead,
            _ => CommentaryScene.RestartWithLead,
        };
    }

    private static bool IsHalftimeScene(CommentaryScene scene) => scene is CommentaryScene.AggregateHalfTime or
        CommentaryScene.HalfTimeScoreless or CommentaryScene.HalfTimeLevel or
        CommentaryScene.HalfTimeOneGoalLead or CommentaryScene.HalfTimeComfortableLead;

    private static bool IsSecondHalfRestart(CommentaryScene? scene) => scene is CommentaryScene.SecondHalfRestartLevel or
        CommentaryScene.SecondHalfRestartOneGoal or CommentaryScene.SecondHalfRestartComfortableLead;

    private static string SecondHalfRestartPosition(CommentaryScene scene, MatchSnapshot frame)
    {
        string competition;
        if (frame.IsFinal) competition = "final";
        else if (Any("SemiFinal", "Semi Final")) competition = "semifinal";
        else if (Any("QuarterFinal", "Quarter Final")) competition = "quarterfinal";
        else if (frame.MatchesCompetition("Friendly")) competition = "friendly";
        else if (Any("PortugueseFirst", "PortugueseSecond", "Primeira Liga", "Liga Portugal", "Liga 2", "Liga 3"))
            competition = "league";
        else if (Any("ClubWorldCup", "Club World Cup")) competition = "cup";
        else if (Any("WorldCup", "World Cup", "EuropeanChampionship", "NationsLeague", "International", "NationalTeam"))
            competition = "national";
        else if (frame.IsCup) competition = "cup";
        else if (frame.IsDomesticLeague || frame.MatchesCompetition("League")) competition = "league";
        else return null;

        var score = scene switch
        {
            CommentaryScene.SecondHalfRestartLevel => "level",
            CommentaryScene.SecondHalfRestartOneGoal => "onegoal",
            _ => "comfortable",
        };
        return $"secondhalfrestart/{competition}/{score}";

        bool Any(params string[] markers) => Array.Exists(markers, frame.MatchesCompetition);
    }

    private static bool IsRestartAfterOpening(CommentaryScene scene) => IsSecondHalfRestart(scene) || scene is
        CommentaryScene.RestartLevel or CommentaryScene.RestartOneNil or CommentaryScene.RestartTwoNil or CommentaryScene.RestartTwoOne or
        CommentaryScene.RestartWithLead or CommentaryScene.RestartComfortableLead;

    private static CommentaryScene AddedTimeScene(MatchSnapshot frame) => Math.Abs(frame.HomeGoals - frame.AwayGoals) switch
    {
        0 => CommentaryScene.AddedTimeLevel,
        1 => CommentaryScene.AddedTimeOneGoal,
        _ => CommentaryScene.AddedTimeComfortable,
    };

    private static int? ReadAddedTimeMinutes(string display)
    {
        var minutes = Regex.Match(display.Normalize(NormalizationForm.FormKC),
            @"\b(?<count>[0-9]+|one|two|three|four|five|six)\s+(?:additional\s+)?minutes?\b|(?<count>[0-9]+|[零〇一二两三四五六七八九十百千万]+)\s*分钟",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!minutes.Success)
            return null;
        var value = minutes.Groups["count"].Value.ToLowerInvariant();
        if (!int.TryParse(value, out var count))
            count = value switch
            {
                "one" => 1,
                "two" => 2,
                "three" => 3,
                "four" => 4,
                "five" => 5,
                "six" => 6,
                _ => CommentaryNumbers.ReadChinese(value),
            };
        return count is >= 1 and <= 99 ? count : null;
    }

    private CommentaryScene AwardCorner(MatchSignal signal, MatchSnapshot frame)
    {
        cornerDeliveryClock = null;
        if (signal.Team is "Home" or "Away")
        {
            var difference = signal.Team == "Home" ? frame.HomeGoals - frame.AwayGoals : frame.AwayGoals - frame.HomeGoals;
            if (signal.Clock >= 18500 && difference == -1)
                return CommentaryScene.LateCornerEqualiser;
            if (signal.Clock >= 18500 && difference == 0)
                return CommentaryScene.LateCornerTakeLead;
            if (!secondHalfStarted && signal.Clock is >= 9750 and < 12000)
                return CommentaryScene.FirstHalfLateCorner;
        }
        return WithinWindow(signal.Clock, lastShotClock, 12) ? CommentaryScene.CornerAfterDefence : CommentaryScene.CornerAwarded;
    }

    private CommentaryScene? StartCornerDelivery(int clock)
    {
        cornerDeliveryClock = clock;
        return null;
    }

    private bool IsCornerActive(int clock) => WithinWindow(clock, cornerDeliveryClock, 24);

    private CommentaryScene? ResolveCornerOutcome(MatchSignal signal)
    {
        if (!IsCornerActive(signal.Clock))
            return null;

        var code = signal.Code;
        CommentaryScene? outcome = code switch
        {
            _ when code.StartsWith("EventPassShort", StringComparison.Ordinal) => CommentaryScene.ShortPass,
            "EventGoalieCatchBall" or "EventGoalkeeperPunch" or "EventKeeperPunchesBallAway" or
                "EventPerfectGoalieSmotherAtFeet" => CommentaryScene.KeeperClaim,
            _ when IsHeadedClearance(code) => CommentaryScene.HeadedClearance,
            _ when IsClearance(code) => CommentaryScene.Clearance,
            _ when IsInterception(code) => CommentaryScene.CrossDefended,
            _ => null,
        };
        if (outcome != null)
        {
            cornerDeliveryClock = null;
        }
        return outcome;
    }

    private static bool WithinWindow(int clock, int? previous, int limit) =>
        previous.HasValue && clock >= previous.Value && (long)clock - previous.Value <= limit;

    private static CommentaryScene? PassScene(string code)
    {
        if (code.Contains("NoDestination", StringComparison.Ordinal))
            return null;
        if (code.Contains("WingIntoPath", StringComparison.Ordinal))
            return CommentaryScene.PassDownLine;
        if (code.Contains("FirstTime", StringComparison.Ordinal))
            return CommentaryScene.FirstTimePass;
        if (code.StartsWith("EventPassMedium", StringComparison.Ordinal))
            return CommentaryScene.MediumPass;
        if (code.Contains("Central", StringComparison.OrdinalIgnoreCase) || code.Contains("Middle", StringComparison.OrdinalIgnoreCase))
            return CommentaryScene.CentralPass;
        if (code.Contains("Back", StringComparison.Ordinal))
            return CommentaryScene.BackwardPass;
        if (code.Contains("Left", StringComparison.Ordinal))
            return CommentaryScene.LeftPass;
        if (code.Contains("Right", StringComparison.Ordinal))
            return CommentaryScene.RightPass;
        if (code.Contains("Forward", StringComparison.Ordinal))
            return CommentaryScene.ForwardPass;
        return CommentaryScene.ShortPass;
    }

    private static CommentaryScene HalfTimeScene(int home, int away)
    {
        if (home == 0 && away == 0)
            return CommentaryScene.HalfTimeScoreless;
        if (home == away)
            return CommentaryScene.HalfTimeLevel;
        return Math.Abs(home - away) == 1 ? CommentaryScene.HalfTimeOneGoalLead : CommentaryScene.HalfTimeComfortableLead;
    }

    private static CommentaryScene FullTimeScene(int home, int away) => (home - away) switch
    {
        0 => CommentaryScene.FullTimeLevel,
        1 => CommentaryScene.FullTimeHomeOneGoalWin,
        -1 => CommentaryScene.FullTimeAwayOneGoalWin,
        > 1 => CommentaryScene.FullTimeHomeComfortableWin,
        _ => CommentaryScene.FullTimeAwayComfortableWin,
    };

    internal static bool KeepClosing(CommentaryScene? playingScene, bool stillInMatch, long previousFixture, long observedFixture) =>
        IsFullTime(playingScene) && stillInMatch && (observedFixture <= 0 || previousFixture == observedFixture);

    internal MatchSnapshot ClosingAfterViewChange(bool stillInMatch, long previousFixture, long observedFixture,
        (int Clock, int Home, int Away)? finalScore = null, (int Home, int Away)? finalAggregate = null, bool trophyShowing = false)
    {
        if (tacticalFrame is not { } frame) return null;
        var ceremony = trophyShowing && (!trophyStarted || current == CommentaryScene.TrophyLift || pending.Any(cue => cue.Scene == CommentaryScene.TrophyLift));
        if ((!finalWhistleClaimed || ceremony) && stillInMatch && observedFixture > 0 && previousFixture == observedFixture &&
            frame.Mode != MatchMode.Replay && frame.Identity?.Match == observedFixture && observedLiveFixture == observedFixture &&
            finalScore is { Clock: >= 22500, Home: >= 0, Away: >= 0 } score && score.Clock >= frame.Clock &&
            (frame.Aggregate is not { } prior || (finalAggregate is { } total
                ? total.Home >= score.Home && total.Away >= score.Away && (total.Home - score.Home, total.Away - score.Away) ==
                    (prior.Home - frame.HomeGoals, prior.Away - frame.AwayGoals)
                : (score.Home, score.Away) == (frame.HomeGoals, frame.AwayGoals))))
            return new MatchSnapshot(score.Clock, score.Home, score.Away, MatchMode.Idle, Array.Empty<MatchSignal>(),
                frame.Competition, trophyShowing: trophyShowing, aggregate: finalAggregate ?? frame.Aggregate, league: frame.League) { Identity = frame.Identity, AtFullTime = true };
        if (!finalWhistleClaimed || !KeepClosing(lastStartedCue?.Scene, stillInMatch, previousFixture, observedFixture) ||
            !pending.Any(cue => IsFullTime(cue.Scene)))
            return null;
        return new MatchSnapshot(frame.Clock, frame.HomeGoals, frame.AwayGoals, MatchMode.Idle,
            Array.Empty<MatchSignal>(), frame.Competition, aggregate: frame.Aggregate) { FastForwarding = true, Identity = frame.Identity };
    }

    internal static bool IsFullTime(CommentaryScene? scene) => MatchClosing.IsSignoff(scene) || scene is
        CommentaryScene.AggregateFullTime or CommentaryScene.FullTimeLevel or CommentaryScene.FullTimeHomeOneGoalWin or CommentaryScene.FullTimeAwayOneGoalWin
        or CommentaryScene.FullTimeHomeComfortableWin or CommentaryScene.FullTimeAwayComfortableWin or CommentaryScene.FullTimeChampionsLeagueLevel
        or CommentaryScene.FullTimePremierLeagueLevel or CommentaryScene.FullTimeCupLevel or CommentaryScene.FullTimeLeagueLevel;

    private static double Lifetime(CommentaryScene scene) => scene switch
    {
        CommentaryScene.ShortPass or CommentaryScene.MediumPass or CommentaryScene.LeftPass or CommentaryScene.RightPass or
            CommentaryScene.ForwardPass or CommentaryScene.BackwardPass or CommentaryScene.CentralPass or
            CommentaryScene.HeaderPass or CommentaryScene.PassBackToKeeper or CommentaryScene.HeaderBackToKeeper or
            CommentaryScene.OneTwoPass or CommentaryScene.FirstTimePass or CommentaryScene.PassingSequence or
            CommentaryScene.LongPass or CommentaryScene.ThroughBall or CommentaryScene.LongBallChase or
            CommentaryScene.Cross or CommentaryScene.FirstTimeCross or CommentaryScene.HighCrossLeft or
            CommentaryScene.HighCrossRight or CommentaryScene.LowCrossLeft or CommentaryScene.LowCrossRight or
            CommentaryScene.CounterAttack or CommentaryScene.Run or CommentaryScene.RunAtPace or CommentaryScene.Dribble or
            CommentaryScene.CutsInside or CommentaryScene.ReachesByline or CommentaryScene.FindsAGap or
            CommentaryScene.DangerousAttack or CommentaryScene.AttackingPressure or CommentaryScene.OneOnOneChance or
            CommentaryScene.LooseBall or CommentaryScene.LooseBallRecovery or CommentaryScene.ImportantChallenge or
            CommentaryScene.WaitOnBall or CommentaryScene.WaitUnderPressure or CommentaryScene.GoalkeeperJoinsAttack or
            CommentaryScene.GoalkeeperDistribution or CommentaryScene.PassDownLine => 1,
        CommentaryScene.ThrowInTaken or CommentaryScene.GoalKickTaken or CommentaryScene.PassRunsOutForGoalKick or
            CommentaryScene.PassRunsOutForThrowIn => 1.25,
        CommentaryScene.Kickoff => 1,
        CommentaryScene.RecentForm => 15,
        _ when MatchIntroduction.IsLineupScene(scene) || scene == CommentaryScene.TrophyLift ||
            MatchClosing.IsSignoff(scene) => double.PositiveInfinity,
        _ => 4,
    };

    internal static int Priority(CommentaryScene scene) => scene switch
    {
        CommentaryScene.NamedFixtureIntroduction => 3,
        _ when MatchIntroduction.IsOpeningScene(scene) => 2,
        _ when MatchIntroduction.IsLineupScene(scene) => 1,
        _ when IsScoredGoal(scene) => 100,
        CommentaryScene.VarGoalConfirmed => 99,
        CommentaryScene.GoalCelebration => 98,
        CommentaryScene.VarGoalOverturnedOffside => 97,
        CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal => 97,
        CommentaryScene.PostGoalVarReview => 88,
        CommentaryScene.VarPreReview => 84,
        CommentaryScene.VarPenaltyConfirmed => 95,
        _ when IsExtraTime(scene) => 90,
        CommentaryScene.ShootoutIntroduction or CommentaryScene.ShootoutWon or CommentaryScene.ShootoutLost or
            CommentaryScene.ShootoutAdvances or CommentaryScene.ShootoutTournamentWon => 100,
        CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed or CommentaryScene.PenaltySave => 96,
        CommentaryScene.ShootoutFirstKick or CommentaryScene.ShootoutKick or CommentaryScene.ShootoutMustScoreKick or
            CommentaryScene.ShootoutDecidingKick or CommentaryScene.ShootoutSuddenDeath => 88,
        CommentaryScene.PenaltyAwarded => 92,
        CommentaryScene.VarPenaltyReview => 84,
        CommentaryScene.VarReview => 80,
        CommentaryScene.AggregateFullTime or CommentaryScene.FullTimeLevel or CommentaryScene.FullTimeHomeOneGoalWin or CommentaryScene.FullTimeAwayOneGoalWin or
            CommentaryScene.FullTimeChampionsLeagueLevel or CommentaryScene.FullTimePremierLeagueLevel or CommentaryScene.FullTimeCupLevel or
            CommentaryScene.FullTimeLeagueLevel => 88,
        CommentaryScene.FullTimeHomeComfortableWin or CommentaryScene.FullTimeAwayComfortableWin => 86,
        CommentaryScene.TippedSave or CommentaryScene.GreatSave or CommentaryScene.Woodwork or CommentaryScene.GoalLineClearance => 90,
        CommentaryScene.HeldSave or CommentaryScene.ParriedSave => 80,
        CommentaryScene.ShotBlockedSequence or CommentaryScene.BlockedShot => 70,
        CommentaryScene.LateCornerEqualiser => 80,
        CommentaryScene.LateCornerTakeLead or CommentaryScene.LateDangerousFreeKick => 78,
        CommentaryScene.LateFreeKick => 68,
        CommentaryScene.FirstHalfLateCorner => 65,
        CommentaryScene.AddedTimeLevel => 70,
        CommentaryScene.AddedTimeOneGoal => 72,
        CommentaryScene.AddedTimeComfortable => 48,
        _ when IsShotAction(scene) => 60,
        CommentaryScene.DangerousAttack => 60,
        CommentaryScene.OneOnOneChance or CommentaryScene.DangerousFreeKick => 65,
        CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence => 25,
        CommentaryScene.YellowCard or CommentaryScene.RefereeYellowAfterWarning => 60,
        CommentaryScene.RedCard or CommentaryScene.RefereeRedAfterWarning => 100,
        CommentaryScene.PersistentFoulingCard or CommentaryScene.DissentCard or CommentaryScene.SimulationCard => 55,
        CommentaryScene.RefereeCallsPlayerOver => 70,
        CommentaryScene.RefereeVerbalWarning => 45,
        CommentaryScene.RefereeCardsInPocket => 48,
        CommentaryScene.RecentForm => 9,
        CommentaryScene.ShotMissSequence => 62,
        CommentaryScene.BigMiss => 79,
        CommentaryScene.LateBigMiss => 88,
        CommentaryScene.Foul or CommentaryScene.FindsAGap or CommentaryScene.FoulFreeKickSequence or
            CommentaryScene.TripFoul or CommentaryScene.ShirtPullFoul or CommentaryScene.TwoFootedFoul or
            CommentaryScene.SlidingTackleFoul or CommentaryScene.HandballFoul or CommentaryScene.HighFootFoul or
            CommentaryScene.PushFoul or CommentaryScene.ObstructionFoul => 45,
        CommentaryScene.CounterAttack => 35,
        CommentaryScene.RunStopped => 30,
        CommentaryScene.Tackle => 25,
        CommentaryScene.WaitOnBall or CommentaryScene.WaitUnderPressure => 20,
        _ => 10,
    };
}
