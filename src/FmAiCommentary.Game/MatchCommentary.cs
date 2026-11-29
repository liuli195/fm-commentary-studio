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

internal readonly struct MatchSignal
{
    internal int Index { get; }
    internal int Clock { get; }
    internal string Code { get; }
    internal string DisplayText { get; }
    internal string Team { get; }
    internal PlayerNameAudio NameAudio { get; }
    internal bool NativePenaltyContext { get; }
    internal bool NativeSendingOff { get; }
    internal bool NativeFreeKickTaken { get; }
    internal bool NativeCornerTaken { get; }
    internal bool NativeAnyGoal { get; }
    internal string PlayerText { get; }

    internal static bool IsKickoff(string code) => code is "EventKickOff" or "EventTitleClashKickOff" or
        "EventPromotionClashKickoff" or "EventRelegationClashKickoff";

    internal static bool NeedsDisplayText(string code) => IsKickoff(code) || code == "EventWait" ||
        code.StartsWith("EventTimeAddedOn", StringComparison.Ordinal) || NeedsSaveDescription(code);

    internal static bool IsSave(string code) => code.Contains("Save", StringComparison.Ordinal) ||
        code.Contains("GoalkeeperTipped", StringComparison.Ordinal) || code.Contains("GoalkeeperHeld", StringComparison.Ordinal) ||
        code.Contains("GoalkeeperParry", StringComparison.Ordinal) || code.Contains("GoalkeeperBlock", StringComparison.Ordinal);

    internal static bool IsLiveSave(string code) => code.StartsWith("EventGreatSave", StringComparison.Ordinal) ||
        code == "EventGoodSaveTippedWide";

    internal static bool NeedsSaveDescription(string code) => IsSave(code) || code is
        "EventGoalieSpillsBall" or "EventGoalieSpillsBallWet" or "EventGoalieDropsBall" or "EventBlockShot" or "EventBlockShotHeader";

    internal static bool IsFinalResult(string code) => code is "EventFinalWhistle" or "EventThrillingMatch" or "EventEndOfNinetyMinutes" ||
        code.Contains("FullTime", StringComparison.Ordinal) || code.StartsWith("EventTeamHadBetterOfMatch", StringComparison.Ordinal);

    internal static bool IsHalftimeResult(string code) => code != "EventHalfTimeExtraTime" &&
        (code.StartsWith("EventHalfTime", StringComparison.Ordinal) || code == "EventDismalHalf" ||
         code.StartsWith("EventTeamNotExpectingToWinDoing", StringComparison.Ordinal) && code.EndsWith("HalfTime", StringComparison.Ordinal));

    internal static bool IsSubstitution(string code) => code.Contains("Substitution", StringComparison.Ordinal) ||
        code.Contains("Substitute", StringComparison.Ordinal);

    internal static bool IsPass(string code) => code.StartsWith("EventPass", StringComparison.Ordinal) ||
        code.StartsWith("EventHeadedPass", StringComparison.Ordinal) ||
        code is "EventOneTwoPass" or "EventHeaderPass" or "EventKnockdownHeader";

    internal static bool IsPenaltyTaken(string code) => code is "EventTakePenalty" or "EventTakePenaltyForHattrick";

    internal static bool IsGoalLineNoGoal(string code) => code == "EventHawkeyeProvesItDidNotCrossLine";

    internal static bool IsPenaltySave(string code) => code is "EventSavesPenalty" or "EventSavedPenaltyChipped" or
        "EventSavedPenaltyPlaced" or "EventSavedPenaltyBlasted";

    internal static bool IsShootoutEvent(string code) => IsPenaltyTaken(code) || IsPenaltySave(code) || code is
        "EventAnnouncePenalties" or "EventWinTheShootout" or "EventWonCompetition" or "EventNeedsToScore" or "EventScoreToWin" or
        "EventShootoutScored" or "EventShootoutScoredComment" or "EventMissedInShootout" or "EventSilentMissedIn35YardShootout";

    internal MatchSignal(int index, int clock, string code, string displayText = "", string team = "",
        PlayerNameAudio nameAudio = default, bool nativePenaltyContext = false, bool nativeSendingOff = false,
        bool nativeFreeKickTaken = false, bool nativeCornerTaken = false, bool nativeAnyGoal = false, string playerText = "")
    {
        Index = index;
        Clock = clock;
        Code = code;
        DisplayText = displayText;
        Team = team;
        NameAudio = nameAudio;
        NativePenaltyContext = nativePenaltyContext;
        NativeSendingOff = nativeSendingOff;
        NativeFreeKickTaken = nativeFreeKickTaken;
        NativeCornerTaken = nativeCornerTaken;
        NativeAnyGoal = nativeAnyGoal;
        PlayerText = playerText;
    }
}

internal readonly record struct LeagueFixture(int TeamId, int CompetitionId, int DivisionId, int Season, long MatchId, bool UserIsHome);

internal readonly record struct PlayerNameAudio(string Possession, string Attack, string Goal);

internal sealed record FixtureNameAudio(string Home, string Away, string Connector, string Competition = null)
{
    internal string Team(string side) => side == "Home" ? Home : side == "Away" ? Away : null;

    internal string[] Bind(string template) => CommentaryTemplate.Bind(template, fragment => fragment switch
    {
        "{主队}" => Home,
        "{客队}" => Away,
        "{赛事}" => Competition,
        "对阵" => Connector,
        "欢迎收看" => "named-fragments/intro-welcome",
        "，本场由" => "named-fragments/intro-fixture",
        _ => null,
    });
}

internal static class CommentaryTemplate
{
    private static readonly Regex Slots = new("(\\{[^{}]+\\})", RegexOptions.CultureInvariant);

    internal static string[] Bind(string template, Func<string, string> recordingPosition)
    {
        var parts = Slots.Split(template).Where(part => part.Length > 0).Select(recordingPosition).ToArray();
        return parts.Length > 0 && parts.All(part => !string.IsNullOrEmpty(part)) ? parts : null;
    }
}

internal sealed class MatchSnapshot
{
    internal int Clock { get; }
    internal int HomeGoals { get; }
    internal int AwayGoals { get; }
    internal MatchMode Mode { get; }
    internal IReadOnlyList<MatchSignal> Signals { get; }
    internal string Competition { get; }
    internal bool LineupVisible { get; }
    internal bool TrophyShowing { get; }
    internal (int Home, int Away)? Aggregate { get; }
    internal string Weather { get; }
    internal LeagueFixture? League { get; }
    internal FixtureNameAudio Names { get; }
    internal FixtureDisplayNames? FixtureText { get; }
    internal bool LiveEnabled { get; }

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
        (int Home, int Away)? aggregate = null, string weather = "", LeagueFixture? league = null, FixtureNameAudio names = null,
        FixtureDisplayNames? fixtureText = null, bool liveEnabled = false)
    {
        Clock = clock;
        HomeGoals = homeGoals;
        AwayGoals = awayGoals;
        Mode = mode;
        Signals = signals;
        Competition = competition;
        LineupVisible = lineupVisible;
        TrophyShowing = trophyShowing;
        Aggregate = aggregate;
        Weather = weather ?? "";
        League = league;
        Names = names;
        FixtureText = fixtureText;
        LiveEnabled = liveEnabled;
    }
}

internal sealed class CommentaryCue
{
    internal CommentaryScene Scene { get; }
    internal string Source { get; }
    internal int Clock { get; }
    internal double QueuedAt { get; }
    internal string AudioPosition { get; }
    internal IReadOnlyList<string> AudioParts { get; }
    internal string SharedBodyNamePosition { get; }
    internal bool RequiresParts { get; }
    internal RecordingCatalog Recordings { get; set; }
    internal LiveLineFacts LiveLine { get; set; }
    internal double PlaybackDelay { get; init; }
    internal int SignalIndex { get; init; } = -1;
    internal (int Index, int Clock)? ShotAttempt { get; init; }
    internal bool ShotResultOnly { get; init; }
    internal string Team { get; init; }
    internal string Player { get; init; }
    internal int PossessionPhase { get; init; }
    internal int? FirstCoveredPass { get; init; }
    internal (int Clock, int SignalIndex)? ResolvedPass { get; init; }
    internal (string Phase, int Home, int Away)? TacticalContext { get; init; }

    internal CommentaryCue(CommentaryScene scene, string source, int clock, double queuedAt, string audioPosition = null,
        IReadOnlyList<string> audioParts = null, bool requiresParts = false, string sharedBodyNamePosition = null)
    {
        Scene = scene;
        Source = source;
        Clock = clock;
        QueuedAt = queuedAt;
        AudioPosition = audioPosition;
        AudioParts = audioParts;
        SharedBodyNamePosition = sharedBodyNamePosition;
        RequiresParts = requiresParts;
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
    private CommentaryCue lastPlayedMiss;
    private readonly List<CommentaryCue> pending = new();
    private readonly HashSet<(int Index, int Clock, string Code)> seen = new();
    private readonly Dictionary<CommentaryScene, double> lastWeatherCall = new();
    private readonly Dictionary<(int TeamId, int CompetitionId, int DivisionId, int Season), (long MatchId, string Result)> recentLeagueResults = new();
    private readonly Random nameRandom;
    private readonly Dictionary<CommentaryScene, (int Clock, double ObservedAt)> goalReplayMarkers = new();
    private static readonly CommentaryScene[] GoalMilestones = { CommentaryScene.QuickGoalsReplay, CommentaryScene.SecondGoalReplay,
        CommentaryScene.FirstGoalForClubReplay, CommentaryScene.LandmarkGoalReplay };
    private static readonly CommentaryScene[] GoalBuildUpMarkers = { CommentaryScene.GreatTeamGoalReplay, CommentaryScene.GreatAssistReplay,
        CommentaryScene.GreatMoveReplay };
    private static readonly string[] WeatherQualifiedActions = { "Tackle", "Run", "Pass", "Cross", "Shot", "Save", "Block", "Clear" };
    private readonly Action<CommentaryCue, string> reportSkip;
    private readonly Action<CommentaryCue> reportTrendQueued;
    private readonly Action<CommentaryCue> reportMissing;
    private readonly Action<CommentaryCue, bool> reportDedicatedMissing;
    private readonly GoalScoreContext goalContext = new();
    private readonly MatchFlowContext matchFlow = new();
    private readonly PenaltyShootout shootout = new();
    private bool stopCurrent;
    private CommentaryScene? current;
    private (CommentaryScene? Scene, bool FromReplay) previousPlayback;
    private bool currentFromGoalReplay;
    private bool openingClaimed;
    private bool introductionStarted;
    private bool namedIntroductionQueued;
    private bool introductionPlayed;
    private CommentaryCue openingKickoffHeld;
    private bool aggregateIntroPlayed;
    private string lastScoringTeam;
    private bool trophyStarted;
    private bool trophyWinnerAnnounced;
    private int? lastGoalLineSequenceClock;
    private bool finalWhistleClaimed;
    private MatchMode previousMode;
    private int previousLiveClock;
    private (int Home, int Away) previousScore;
    private (int Home, int Away) scoreBeforeGoal;
    private int? unmatchedScoreClock;
    private MatchSignal? unmatchedGoal;
    private CommentaryScene unmatchedGoalScene;
    private double firstGoalSignalAt;
    private (MatchSnapshot Frame, double Since)? goalDetailsWait;
    private CommentaryCue goalAcrossBoundary;
    private CommentaryCue varOffsideVerdict;
    private bool varOffsideVerdictPlayed;
    private bool penaltyUnderReview;
    private (int Clock, double At)? lastDisallowedPlayback;
    private string unmatchedScoringTeam;
    private string unmatchedScorer;
    private string unmatchedScorerText;
    private string recentScorerText;
    private CommentaryCue liveReservation;
    private Predicate<CommentaryCue> canReplaceHighlight;
    private (int Clock, string Team, string Player)? lastNamedShot;
    private CommentaryCue lastPlayedShotAction;
    private bool conflictingScorer;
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
    private (int Clock, int ScoreTotal, double ObservedAt)? videoConfirmedGoal;
    private int? lastConfirmedVerdictClock;
    private int? lastReviewQuestionClock;
    private int? lastRunClock;
    private int? lastShotClock;
    private int? lastShotIndex;
    private (CommentaryCue Cue, double At)? lastShotResultPlayback;
    private int? lastShotOutcomeClock;
    private int? lastHalfSummaryClock;
    private int? lastKeyChallengeClock;
    private int? lastVolleyClock;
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
    private readonly Dictionary<string, int> reportedInjuryReplacementByTeam = new(StringComparer.Ordinal);
    private double? lastFairPlayReturnAt;
    private double? lastPlayerNameAt;
    private int? lastPassClock;
    private int lastPassSignalIndex;
    private int? lastPassResolutionClock;
    private int possessionPhase;
    private string possessionTeam;
    private int? lastDefensiveActionClock;
    private int? lastThrowOutClock;
    private int? lastClearForThrowClock;
    private int? lastTeamPassClock;
    private int passingPhase;
    private readonly List<(int Clock, int SignalIndex)> passingChain = new();
    private int? lastPassSequenceClock;
    private CommentaryCue lastPlayedPassSequence;
    private int? lastDangerousPositionClock;
    private int? lastOffsideFlagClock;
    private (int Clock, double At)? recentOffside;
    private CommentaryCue pendingVerbalWarning;
    private int confirmedVerbalWarnings;
    private double redCardQuietUntil;
    private int? cornerDeliveryClock;
    private bool secondHalfStarted;
    private bool homeFansLeavingClaimed;
    private bool weatherIntroClaimed;
    private bool extraTimeStarted;
    private bool waitingForCupContinuation;
    private bool extraTimeIntervalReached;
    private int? extraTimeFirstKickoffClock;
    private int? extraTimeSecondKickoffClock;
    private double? lastHalftimePlayback;
    private double? lastGoalPlayback;
    private double? refereeCalledPlayerAt;
    private double? penaltyTakenAt;
    private bool tacticsAllowed = true;
    private MatchSnapshot tacticalFrame;
    private int? tacticalIntervalClock;

    internal MatchCommentary(Action<CommentaryCue, string> reportSkip = null, Random nameRandom = null,
        Action<CommentaryCue> reportMissing = null, Action<CommentaryCue, bool> reportDedicatedMissing = null,
        Action<CommentaryCue> reportTrendQueued = null)
    {
        this.reportSkip = reportSkip;
        this.reportTrendQueued = reportTrendQueued;
        this.reportMissing = reportMissing;
        this.reportDedicatedMissing = reportDedicatedMissing;
        this.nameRandom = nameRandom ?? Random.Shared;
    }

    internal void ClearRecentForm() => recentLeagueResults.Clear();

    internal bool HasFinished => finalWhistleClaimed || shootout.IsDecided;

    internal string TacticalPhase(MatchSnapshot frame) =>
        frame.LineupVisible || frame.Mode == MatchMode.Replay || shootout.Started || goalUnderReview ||
            penaltyUnderReview || unmatchedScoreClock.HasValue && unmatchedGoal != null ? null :
        HasFinished ? "终场" :
        frame.Mode == MatchMode.Idle ? frame.Clock == tacticalIntervalClock
            ? extraTimeStarted ? "加时中场" : "中场"
            : null :
        extraTimeStarted ? (extraTimeIntervalReached ? "加时下半场" : "加时上半场") :
        secondHalfStarted || frame.Clock >= 12000 ? "下半场" : "上半场";

    private const double StateOfPlayIntervalSeconds = 25;

    internal bool CanQueueTactical(double now, double lastAnalysisRequest = double.NegativeInfinity) =>
        pending.Count == 0 && now - lastAnalysisRequest >= StateOfPlayIntervalSeconds &&
        RoutineIntervalReason(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 0, now), now, "") == null;

    internal static bool CanUseTacticalPlaybackSpeed(MatchMode mode, float speed, float? normalHighlightSpeed) =>
        mode == MatchMode.Idle && speed == 0 ||
        mode == MatchMode.Highlights && speed > 0 && speed <= normalHighlightSpeed;

    internal void QueueTactical(string line, MatchSnapshot frame, string phase, double requestedAt) =>
        Queue(new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", frame.Clock, requestedAt)
        {
            LiveLine = new LiveLineFacts(LiveScene.Tactics, Detail: line),
            TacticalContext = (phase, frame.HomeGoals, frame.AwayGoals),
        }, _ => true);

    internal void DiscardTactics() => DiscardPending(cue => BroadcastTier(cue.Scene) == 1, "本场战术播报暂停");

    internal void DiscardTacticalAnalysis() =>
        DiscardPending(cue => cue.Scene == CommentaryScene.TacticalAnalysis, "战术数据已更新");

    internal void Reset()
    {
        lastPlaybackStarted = lastBuildUpPlayback = lastStateOfPlayPlayback = null;
        lastStartedCue = null;
        lastPlayedMiss = null;
        pending.Clear();
        seen.Clear();
        lastWeatherCall.Clear();
        goalReplayMarkers.Clear();
        openingClaimed = false;
        introductionStarted = false;
        namedIntroductionQueued = false;
        introductionPlayed = false;
        openingKickoffHeld = null;
        aggregateIntroPlayed = false;
        lastScoringTeam = null;
        trophyStarted = false;
        trophyWinnerAnnounced = false;
        lastGoalLineSequenceClock = null;
        finalWhistleClaimed = false;
        previousMode = MatchMode.Idle;
        current = null;
        currentFromGoalReplay = false;
        previousLiveClock = 0;
        previousScore = default;
        scoreBeforeGoal = default;
        goalContext.Reset();
        matchFlow.Reset();
        shootout.Reset();
        unmatchedScoreClock = null;
        unmatchedGoal = null;
        goalDetailsWait = null;
        goalAcrossBoundary = null;
        ClearScorerCandidates();
        activeSetPiece = null;
        unmatchedGoalSetPiece = null;
        recentGoalSetPiece = null;
        activeWoodwork = null;
        unmatchedGoalWoodwork = null;
        recentGoalWoodwork = null;
        recentGoal = null;
        recentGoalReviewAt = null;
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
        lastConfirmedVerdictClock = null;
        lastReviewQuestionClock = null;
        lastRunClock = null;
        lastShotClock = null;
        lastShotIndex = null;
        lastShotResultPlayback = null;
        lastPlayedShotAction = null;
        lastNamedShot = null;
        recentScorerText = null;
        lastShotOutcomeClock = null;
        lastHalfSummaryClock = null;
        tacticalIntervalClock = null;
        lastKeyChallengeClock = null;
        lastVolleyClock = null;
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
        lastPlayerNameAt = null;
        lastPassClock = null;
        lastPassSignalIndex = -1;
        possessionPhase = 0;
        possessionTeam = null;
        lastPassResolutionClock = lastDefensiveActionClock = lastThrowOutClock = lastClearForThrowClock = null;
        lastTeamPassClock = null;
        passingPhase = 0;
        passingChain.Clear();
        lastPassSequenceClock = null;
        lastPlayedPassSequence = null;
        lastDangerousPositionClock = null;
        lastOffsideFlagClock = null;
        recentOffside = null;
        pendingVerbalWarning = null;
        confirmedVerbalWarnings = 0;
        redCardQuietUntil = 0;
        cornerDeliveryClock = null;
        secondHalfStarted = false;
        homeFansLeavingClaimed = false;
        weatherIntroClaimed = false;
        extraTimeStarted = false;
        waitingForCupContinuation = false;
        extraTimeIntervalReached = false;
        extraTimeFirstKickoffClock = null;
        extraTimeSecondKickoffClock = null;
        lastHalftimePlayback = null;
        lastGoalPlayback = null;
        refereeCalledPlayerAt = null;
        penaltyTakenAt = null;
    }

    internal bool CanPlaySharedBodyName(CommentaryCue cue, double now) =>
        IsScoredGoal(cue.Scene) || lastPlayerNameAt == null || now - lastPlayerNameAt >= 5;

    internal bool IsOpeningIntroductionPlaying(bool playing) =>
        playing && introductionPlayed && IsOpeningIntroduction(current);

    private static bool IsOpeningIntroduction(CommentaryScene? scene) =>
        scene is CommentaryScene.MatchIntroduction or CommentaryScene.NamedFixtureIntroduction;

    internal void KeepPlayback(CommentaryCue cue)
    {
        current = cue?.Scene;
        currentFromGoalReplay = false;
    }

    internal void MarkPlaybackStarted(CommentaryCue cue, double now, bool namedPlayer = false)
    {
        lastPlaybackStarted = now;
        lastStartedCue = cue;
        if (IsShotAction(cue.Scene))
            lastPlayedShotAction = cue;
        if (!shootout.Started && IsShotResult(cue.Scene))
            lastShotResultPlayback = (cue, now);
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
        if (IsOpeningIntroduction(cue.Scene))
            introductionPlayed = true;
        if (namedPlayer)
            lastPlayerNameAt = now;
        if (IsMissResult(cue.Scene))
            lastPlayedMiss = cue;
        if (IsHalftimeScene(cue.Scene))
            lastHalftimePlayback = now;
        if (IsScoredGoal(cue.Scene) || cue.Scene == CommentaryScene.VarGoalConfirmed)
            lastGoalPlayback = now;
        var routineGroup = RoutinePlaybackGroup(cue);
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
        if (IsLiveAction(cue))
            DiscardPending(item => IsLiveAction(item) && !IsHighlightTakeover(cue, item), "更新的精彩事件已开播");
        if (cue.LiveLine != null && cue.ResolvedPass.HasValue)
            DiscardPending(item => CoversRoutineLeadIn(item, cue), "同一次传球已由拦截结果覆盖");
    }

    internal void MarkPlaybackFailed(bool stillPlaying)
    {
        (current, currentFromGoalReplay) = stillPlaying ? previousPlayback : (null, false);
    }

    internal bool IsNewLiveOpening(int clock, int home, int away, MatchMode mode) =>
        mode != MatchMode.Replay && clock is >= 0 and <= 60 && home == 0 && away == 0 && previousLiveClock > 300 &&
        (previousMode != MatchMode.Replay || finalWhistleClaimed);

    internal static bool CanStillBeAtLineup(int clock, MatchMode mode) => clock == 0 && mode == MatchMode.Idle;

    internal static bool ShouldStopLiveForMotion(MatchMode mode, bool jumped, bool spedUp,
        bool protectedIntroduction, bool introductionEnteredPlay) =>
        jumped || spedUp && (!protectedIntroduction || introductionEnteredPlay && mode == MatchMode.Highlights);

    internal CommentaryDecision Observe(MatchSnapshot frame, double now, bool playing, Func<CommentaryCue, bool> hasRecording,
        CommentaryCue liveReservation = null, Predicate<CommentaryCue> canReplaceHighlight = null, bool allowTactics = true)
    {
        this.liveReservation = liveReservation;
        this.canReplaceHighlight = canReplaceHighlight;
        tacticalFrame = frame;
        tacticsAllowed = allowTactics;
        if (!tacticsAllowed)
            DiscardTactics();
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
        stopCurrent = false;
        var enteredReplay = frame.Mode == MatchMode.Replay && previousMode != MatchMode.Replay;
        previousMode = frame.Mode;
        if (HandleTrophy(frame, now, hasRecording))
            return TakeNext(now, playing, cue => cue.Scene == CommentaryScene.TrophyLift);
        if (HandleGoalLine(frame, now, playing, hasRecording, out var lineDecision))
            return lineDecision;
        if (!openingClaimed && frame.Mode != MatchMode.Replay && frame.Clock == 0 && frame.LineupVisible &&
            frame.HomeGoals == 0 && frame.AwayGoals == 0)
        {
            var startIntroduction = !introductionStarted;
            introductionStarted = true;
            if (!namedIntroductionQueued && !introductionPlayed && frame.LiveEnabled && frame.FixtureText is { } fixture)
            {
                namedIntroductionQueued = true;
                DiscardPending(cue => cue.Scene == CommentaryScene.MatchIntroduction, "已有带名赛前介绍");
                Queue(new CommentaryCue(CommentaryScene.MatchIntroduction, "lineup", 0, now)
                {
                    LiveLine = new LiveLineFacts(LiveScene.Introduction, Home: fixture.Home, Away: fixture.Away,
                        Competition: fixture.Competition)
                }, hasRecording);
            }
            if (!namedIntroductionQueued && frame.Names is { } names)
            {
                var introduction = new CommentaryCue(CommentaryScene.NamedFixtureIntroduction, "lineup-names", 0, now,
                    audioParts: names.Bind("欢迎收看{赛事}，本场由{主队}对阵{客队}"), requiresParts: true);
                if (!hasRecording(introduction))
                    introduction = new CommentaryCue(CommentaryScene.NamedFixtureIntroduction, "lineup-names", 0, now,
                        audioParts: names.Bind("{主队}对阵{客队}"), requiresParts: true);
                if (hasRecording(introduction))
                {
                    namedIntroductionQueued = true;
                    DiscardPending(cue => cue.Scene == CommentaryScene.MatchIntroduction, "已有带名赛前介绍");
                    Queue(introduction, hasRecording);
                }
            }
            if (startIntroduction)
            {
                if (!namedIntroductionQueued)
                    Queue(new CommentaryCue(CommentaryScene.MatchIntroduction, "lineup", 0, now), hasRecording);
                Queue(new CommentaryCue(MatchIntroduction.CompetitionScene(frame), "lineup", 0, now), hasRecording);
                if (MatchIntroduction.FinalPosition(frame) is { } finalPosition)
                    Queue(ExactPositionCue(CommentaryScene.DynamicIntroductionFlavour, "lineup-final", 0, now, finalPosition), hasRecording);
            }
            if (!weatherIntroClaimed && MatchIntroduction.WeatherPosition(frame) is { } weatherPosition)
            {
                weatherIntroClaimed = true;
                Queue(ExactPositionCue(CommentaryScene.DynamicIntroductionFlavour, "lineup-weather", 0, now, weatherPosition), hasRecording);
            }
            if (!aggregateIntroPlayed && frame.Aggregate is { } aggregate)
            {
                aggregateIntroPlayed = true;
                Queue(new CommentaryCue(CommentaryScene.AggregateIntroduction, "lineup", 0, now,
                    AggregateCommentary.Position(CommentaryScene.AggregateIntroduction, aggregate)), hasRecording);
            }
            return TakeNext(now, playing, cue => MatchIntroduction.IsLineupScene(cue.Scene));
        }
        if (introductionStarted)
            DiscardPending(cue => MatchIntroduction.IsLineupScene(cue.Scene), "已离开赛前阵容画面");
        if (goalDetailsWait is { } heldGoal &&
            (frame.Mode != MatchMode.Highlights || !CanConfirmGoal(frame)))
        {
            if (frame.Mode == MatchMode.Replay ||
                (frame.HomeGoals, frame.AwayGoals) == (heldGoal.Frame.HomeGoals, heldGoal.Frame.AwayGoals))
            {
                if (CanConfirmGoal(heldGoal.Frame))
                {
                    ConfirmGoal(heldGoal.Frame, now, hasRecording);
                    if (frame.Mode == MatchMode.Idle)
                        goalAcrossBoundary = pending.Find(cue => cue.Clock == recentGoal.Clock && IsScoredGoal(cue.Scene));
                }
            }
            else if (frame.HomeGoals < heldGoal.Frame.HomeGoals || frame.AwayGoals < heldGoal.Frame.AwayGoals)
                DiscardUnconfirmedGoal();
        }
        if (frame.Mode != MatchMode.Highlights)
        {
            if (frame.Mode == MatchMode.Idle)
                matchFlow.Pause(frame.Clock);
            foreach (var signal in frame.Signals.OrderBy(signal => signal.Clock))
            {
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
                    !seen.Add((signal.Index, signal.Clock, signal.Code)))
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
                return DuringReplay(frame, now, playing, enteredReplay, hasRecording);
            pendingVerbalWarning = null;
            refereeCalledPlayerAt = null;
            if (deferredGoalVerdict is { Cue.Scene: CommentaryScene.DisallowedGoal })
                deferredGoalVerdict = null;
            DiscardPending(cue => !IsFullTime(cue.Scene) && !IsHalftimeScene(cue.Scene) && cue.Scene != CommentaryScene.TacticalAnalysis &&
                !(introductionPlayed && cue.Scene == CommentaryScene.Kickoff) &&
                !CanCarryBoundaryGoal(frame, cue, now), "离开精彩片段");
            if (CanCarryBoundaryGoal(frame, goalAcrossBoundary, now))
                return TakeNext(now, playing);
            return FinishMatch(now, playing);
        }

        var scoreTotal = frame.HomeGoals + frame.AwayGoals;
        var previousGoalTotal = previousScore.Home + previousScore.Away;
        if (scoreTotal < previousGoalTotal)
            DiscardUnconfirmedGoal();
        else if (scoreTotal > previousGoalTotal)
        {
            unmatchedScoreClock = frame.Clock;
            scoreBeforeGoal = previousScore;
        }
        previousScore = (frame.HomeGoals, frame.AwayGoals);
        matchFlow.StartFrame(frame.Clock);

        var combinedFouls = FindCombinedFouls(frame.Signals);
        var penaltyAwards = frame.Signals.Where(signal => signal.Code == "EventRestartPenalty")
            .Select(signal => signal.Clock).ToHashSet();
        var keyChallenges = frame.Signals.Where(signal => signal.Code == "EventKeyChallenge")
            .Select(signal => signal.Clock).ToHashSet();
        var cleanTackles = frame.LiveEnabled ? frame.Signals.Where(signal => signal.Code == "EventPerfectSlideTackle")
            .Select(signal => signal.Clock).ToHashSet() : null;
        var headedClearances = frame.Signals.Where(signal => IsHeadedClearance(signal.Code))
            .Select(signal => signal.Clock).ToHashSet();
        foreach (var signal in frame.Signals.OrderBy(signal => signal.Clock)
                     .ThenBy(signal => IsFreeKickAward(signal.Code) ? 1 : 0))
        {
            if (!seen.Add((signal.Index, signal.Clock, signal.Code)))
                continue;
            if (cornerDeliveryClock.HasValue && (!IsCornerActive(signal.Clock) ||
                MatchSignal.IsKickoff(signal.Code) || IsFoul(signal.Code) ||
                signal.Code.StartsWith("EventRestart", StringComparison.Ordinal) ||
                signal.Code.Contains("BackToKeeper", StringComparison.Ordinal) ||
                signal.Code is "EventTakeGoalKick" or "EventTakeThrowIn" or "EventTakeFreeKick" or
                    "EventOneTwoPass"))
                cornerDeliveryClock = null;
            if (signal.Code == "EventKeyChallenge" && cleanTackles?.Contains(signal.Clock) == true)
                continue;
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
            if (MatchSignal.IsHalftimeResult(signal.Code))
            {
                QueueHalftime(frame, signal, now, hasRecording);
                continue;
            }
            if (signal.Code == "EventTeamHadBetterOfHalfWinning" && signal.Clock is >= 11250 and < 12000)
                lastHalfSummaryClock = signal.Clock;
            if (HandleVideoReview(signal, frame, now, hasRecording))
                continue;
            if (TrackGoalReplayMarker(signal, frame, now))
                continue;
            ObserveGoalOrigin(signal);
            if (signal.Code == "EventGoalDisallowed")
            {
                if (HasVarOffsideVerdict(signal.Clock, now))
                    continue;
                DiscardUnconfirmedGoal();
                var verdict = new CommentaryCue(CommentaryScene.DisallowedGoal, signal.Code, signal.Clock, now);
                if (deferredGoalVerdict is { Cue.Scene: CommentaryScene.IllegalGoal } illegal &&
                    now - illegal.Cue.QueuedAt < 2)
                    deferredGoalVerdict = (verdict, now + 5.5);
                else
                {
                    deferredGoalVerdict = null;
                    Queue(verdict, hasRecording);
                }
                continue;
            }
            if (signal.Code is "EventIllegalGoalScored" or "EventScoredIllegalPenalty")
            {
                DiscardUnconfirmedGoal();
                deferredGoalVerdict ??= (new CommentaryCue(CommentaryScene.IllegalGoal, signal.Code, signal.Clock, now), now + 4.5);
                continue;
            }
            var scoringScene = ScoringScene(signal, now);
            if (scoringScene.HasValue)
            {
                deferredGoalVerdict = null;
                if (recentGoal?.Clock == signal.Clock)
                    continue;
                var goalDetail = GoalSignalDetail(signal.Code);
                if (unmatchedGoal?.Clock != signal.Clock)
                {
                    firstGoalSignalAt = now;
                    goalDetailsWait = null;
                    ClearScorerCandidates();
                    unmatchedGoalSetPiece = activeSetPiece is { } piece && piece.Team == signal.Team &&
                        WithinWindow(signal.Clock, piece.Clock, 24) ? (piece.Kind, piece.Team) : null;
                    unmatchedGoalWoodwork = activeWoodwork is { } woodwork && woodwork.Team == signal.Team &&
                        WithinWindow(signal.Clock, woodwork.Clock, 12) ? (woodwork.Position, woodwork.Team) : null;
                    activeSetPiece = null;
                    activeWoodwork = null;
                }
                if (signal.Team is "Home" or "Away")
                {
                    if (unmatchedScoringTeam != null && unmatchedScoringTeam != signal.Team)
                        conflictingScorer = true;
                    unmatchedScoringTeam = signal.Team;
                    if (signal.NameAudio.Goal is { } scorerName)
                    {
                        if (unmatchedScorer != null && unmatchedScorer != scorerName)
                            conflictingScorer = true;
                        unmatchedScorer = scorerName;
                    }
                    if (!string.IsNullOrWhiteSpace(signal.PlayerText))
                    {
                        if (unmatchedScorerText != null && unmatchedScorerText != signal.PlayerText)
                            conflictingScorer = true;
                        unmatchedScorerText = signal.PlayerText;
                    }
                }
                if (scoringScene == CommentaryScene.OwnGoal)
                    conflictingScorer = true;
                var previousDetail = unmatchedGoal is { } candidate ? GoalSignalDetail(candidate.Code) : 0;
                if (unmatchedGoal?.Clock != signal.Clock || goalDetail > previousDetail ||
                    goalDetail == 0 && previousDetail == 0 && !IsExplicitGoal(unmatchedGoalScene) &&
                        IsExplicitGoal(scoringScene.Value))
                {
                    unmatchedGoal = signal;
                    unmatchedGoalScene = scoringScene.Value;
                }
                cornerDeliveryClock = null;
                lastPassResolutionClock = signal.Clock;
                EndPassingSequence();
                continue;
            }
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
                (combinedFouls.Restarts.Contains(signal.Clock) || lastOffsideFlagClock == signal.Clock))
                continue;
            var queuedFoul = IsFreeKickAward(signal.Code)
                ? pending.Find(cue => cue.Clock == signal.Clock && IsFoulCall(cue) && !HasExpired(cue, now))
                : null;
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
            var scene = canCombineFoul || IsFoul(signal.Code) && combinedFouls.Fouls.Contains(signal.Clock)
                ? CommentaryScene.FoulFreeKickSequence
                : ResolveCornerOutcome(signal) ?? WeatherScene(signal.Code, now) ?? Classify(signal, frame);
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
            if (frame.LiveEnabled && scene == CommentaryScene.GoalCelebration)
                continue;
            if (!(frame.LiveEnabled && signal.Code == "EventPerfectSlideTackle") &&
                keyChallenges.Contains(signal.Clock) && scene is CommentaryScene.Tackle or CommentaryScene.Interception or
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
                penaltyTakenAt = now;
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
                    stopCurrent |= playing;
                    playing = false;
                    current = null;
                }
            }
            if (scene == CommentaryScene.RefereeVerbalWarning && now - refereeCalledPlayerAt < 10)
            {
                pendingVerbalWarning = new CommentaryCue(scene.Value, signal.Code, signal.Clock, now);
                continue;
            }
            if (scene is CommentaryScene.OffsideFlag or CommentaryScene.CloseOffside)
            {
                recentOffside = (signal.Clock, now);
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
                reportSkip?.Invoke(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now), "刚播放中场解说");
                continue;
            }
            if (frame.Aggregate.HasValue && IsRestartAfterOpening(scene.Value))
                scene = CommentaryScene.AggregateRestart;
            if (scene is CommentaryScene.Run or CommentaryScene.RunAtPace)
                lastRunClock = signal.Clock;
            if (IsShotAction(scene.Value))
            {
                lastShotClock = signal.Clock;
                lastShotIndex = signal.Index >= 0 ? signal.Index : null;
                lastNamedShot = string.IsNullOrWhiteSpace(signal.PlayerText) ? null : (signal.Clock, signal.Team, signal.PlayerText);
            }
            if (scene == CommentaryScene.LongRangeShot)
                lastLongRangeShotClock = signal.Clock;
            if (scene is CommentaryScene.VolleyShot or CommentaryScene.HalfVolleyShot)
                lastVolleyClock = signal.Clock;
            if (scene is CommentaryScene.ShotMissSequence or CommentaryScene.ShotJustWide or CommentaryScene.ShotJustOver or
                CommentaryScene.WaywardShot or CommentaryScene.SideNetting or CommentaryScene.MissedChance or
                CommentaryScene.BigMiss or CommentaryScene.LateBigMiss)
                lastMissClock = signal.Clock;
            if (IsInterception(signal.Code))
                lastInterceptionClock = signal.Clock;
            if (scene == CommentaryScene.Kickoff)
            {
                if (openingClaimed)
                    continue;
                openingClaimed = true;
            }
            (int Index, int Clock)? shotAttempt = lastShotIndex is int shotIndex && WithinWindow(signal.Clock, lastShotClock, 8)
                ? (shotIndex, lastShotClock.Value) : null;
            var resultOnly = !shootout.Started && IsShotResult(scene.Value) && shotAttempt.HasValue &&
                lastPlayedShotAction?.ShotAttempt == shotAttempt;
            if (resultOnly && scene == CommentaryScene.ShotMissSequence)
            {
                scene = signal.Code.Contains("Over", StringComparison.Ordinal) ? CommentaryScene.ShotJustOver :
                    signal.Code.Contains("Wide", StringComparison.Ordinal) ? CommentaryScene.ShotJustWide : scene;
            }
            var addedMinutes = scene.Value is CommentaryScene.AddedTimeLevel or CommentaryScene.AddedTimeOneGoal or
                CommentaryScene.AddedTimeComfortable ? ReadAddedTimeMinutes(signal.DisplayText) : null;
            var audioPosition = scene.Value switch
            {
                CommentaryScene.PassInterceptedSequence when signal.Code == NameVoiceLibrary.InterceptionEvent &&
                    hasRecording(ExactPositionCue(scene.Value, signal.Code, signal.Clock, now, "interception")) => "interception",
                CommentaryScene.DangerousAttack => "dangerousattack/alert",
                CommentaryScene.Woodwork => WoodworkPosition(signal.Code),
                CommentaryScene.ShotMissSequence => signal.Code.Contains("Just", StringComparison.Ordinal) ||
                    signal.Code == "EventIntoSideNetting" ? "shotmisssequence/close" : "shotmisssequence/normal",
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
                _ when addedMinutes is >= 1 and <= 6 => $"addedtime/minutes{addedMinutes}",
                _ when signal.Clock >= 21250 => LateSavePosition(scene.Value, signal, frame, now),
                _ => null,
            };
            if (IsPenaltySetup(scene.Value) &&
                !hasRecording(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now, audioPosition)) &&
                hasRecording(ExactPositionCue(scene.Value, signal.Code, signal.Clock, now, NameVoiceLibrary.PenaltyPosition)))
            {
                if (AdaptiveSceneDescription.HasDedicatedFacts(scene.Value, audioPosition))
                    ReportDedicatedMissing(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now, audioPosition), true);
                audioPosition = NameVoiceLibrary.PenaltyPosition;
            }
            string sharedBodyName = null;
            var parts = addedMinutes.HasValue ? (frame.LiveEnabled ? null : CommentaryNumbers.Minutes(addedMinutes.Value)) :
                LiveNameParts(scene.Value, signal, frame, now, audioPosition, hasRecording, out sharedBodyName);
            if (addedMinutes.HasValue && audioPosition != null && hasRecording(new CommentaryCue(scene.Value,
                signal.Code, signal.Clock, now, audioParts: new[] { audioPosition }, requiresParts: true)))
                parts = null;
            var liveLine = frame.LiveEnabled && !resultOnly ? LiveFacts(signal, scene.Value, addedMinutes) : null;
            Queue(new CommentaryCue(scene.Value, signal.Code, signal.Clock, now, audioPosition, parts,
                sharedBodyNamePosition: sharedBodyName)
            {
                LiveLine = liveLine,
                SignalIndex = signal.Index,
                ShotAttempt = shotAttempt,
                ResolvedPass = scene == CommentaryScene.PassInterceptedSequence &&
                    lastPassClock is int passClock && lastPassSignalIndex >= 0 ? (passClock, lastPassSignalIndex) : null,
                ShotResultOnly = resultOnly,
                Team = signal.Team,
                Player = signal.PlayerText,
                PossessionPhase = possessionPhase,
                PlaybackDelay = frame.LiveEnabled && IsShotAction(scene.Value) ||
                    signal.Team is "Home" or "Away" && IsRoutineLeadIn(scene.Value) ? 0.4 : 0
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

        if (!openingClaimed && frame.Clock is > 0 and <= 60 && scoreTotal == 0)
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

        var afterInterval = secondHalfStarted || frame.Clock >= 12000;
        if (afterInterval)
            DiscardPending(cue => GoalScoreContext.IsFirstHalfOnly(cue.Scene), "上半场已结束");
        if (!frame.LiveEnabled && !goalUnderReview && goalContext.Take(now, frame.Aggregate) is { } context &&
            !(afterInterval && GoalScoreContext.IsFirstHalfOnly(context.Scene)) &&
            !(playing && (IsScoredGoal(current) || current == CommentaryScene.GoalCelebration)) &&
            !pending.Any(cue => IsScoredGoal(cue.Scene) || cue.Scene == CommentaryScene.VarGoalConfirmed))
        {
            Queue(context, hasRecording);
            if (frame.MatchesCompetition("PremierLeague") && recentGoalScorerLead >= 0 &&
                frame.Names?.Team(lastScoringTeam) is { Length: > 0 } teamAudio)
            {
                var tail = frame.HomeGoals == frame.AwayGoals
                    ? $"scorelines/level/score_{frame.HomeGoals}_{frame.AwayGoals}"
                    : $"scorelines/lead/score_{Math.Max(frame.HomeGoals, frame.AwayGoals)}_{Math.Min(frame.HomeGoals, frame.AwayGoals)}";
                var namedScore = new CommentaryCue(CommentaryScene.NamedScoreline, GoalScoreContext.Source, context.Clock, now,
                    audioParts: new[] { teamAudio, tail }, requiresParts: true);
                if (hasRecording(namedScore))
                    Queue(namedScore, hasRecording);
                else if (CommentaryNumbers.Score(teamAudio, Math.Max(frame.HomeGoals, frame.AwayGoals),
                    Math.Min(frame.HomeGoals, frame.AwayGoals)) is { } scoreParts)
                    Queue(new CommentaryCue(CommentaryScene.NamedScoreline, GoalScoreContext.Source, context.Clock, now,
                        audioParts: scoreParts, requiresParts: true), hasRecording);
            }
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
            Queue(new CommentaryCue(scene, warning.Source, warning.Clock, now), hasRecording);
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
            frame.Signals.Any(inFrame => inFrame.Clock == signal.Clock && ScoringScene(inFrame, now).HasValue))
            return null;
        return frame.HomeGoals == frame.AwayGoals ? "latesave/level" : "latesave/one-goal";
    }

    private CommentaryDecision TakeNext(double now, bool playing, Predicate<CommentaryCue> permitted = null)
    {
        if (tacticalFrame is { } frame)
            DiscardPending(cue => cue.TacticalContext is { } context &&
                (context.Phase != TacticalPhase(frame) || context.Home != frame.HomeGoals || context.Away != frame.AwayGoals),
                "战术评论已过时");
        var protectingIntroduction = IsOpeningIntroductionPlaying(playing);
        if (protectingIntroduction)
            openingKickoffHeld ??= pending.Find(cue => cue.Scene == CommentaryScene.Kickoff);
        DiscardPending(cue => !ReferenceEquals(cue, openingKickoffHeld) && HasExpired(cue, now), "待播已过期");
        DiscardPending(cue => cue.FirstCoveredPass.HasValue && cue.PossessionPhase != possessionPhase ||
            cue.Scene == CommentaryScene.QuietSpell && !matchFlow.CanOfferQuietInterval(cue.Clock), "走势所描述的局面已改变");
        DiscardPending(cue => PlaybackRepeatReason(cue, now) != null, "同类事件已有播报");
        DiscardPending(cue => RoutineIntervalReason(cue, now, "开播前"));
        var kickoffAfterIntroduction = !playing && introductionPlayed &&
            pending.Any(cue => cue.Scene == CommentaryScene.Kickoff);
        var playingHighlight = playing && liveReservation != null && IsLiveAction(liveReservation) &&
            ReferenceEquals(lastStartedCue, liveReservation);
        var nextIndex = -1;
        for (var i = 0; i < pending.Count; i++)
        {
            var cue = pending[i];
            var candidate = cue.Scene;
            if (cue.QueuedAt + cue.PlaybackDelay > now ||
                IsAddedTime(candidate) && (goalUnderReview || penaltyUnderReview) ||
                WaitingForGoalDetails(now) && Priority(candidate) < 95 ||
                playing && candidate == CommentaryScene.RefereeCallsPlayerOver && lastStartedCue is { } foul &&
                    foul.Clock == cue.Clock && IsFoulCall(foul) ||
                liveReservation != null && (liveReservation.Scene == CommentaryScene.TacticalAnalysis
                    ? BroadcastTier(candidate) != 2
                    : !CanInterruptLive(candidate) && !(playingHighlight && IsHighlightTakeover(liveReservation, cue))) ||
                protectingIntroduction && (candidate == CommentaryScene.Kickoff || !CanInterruptLive(candidate)) ||
                kickoffAfterIntroduction && !CanInterruptLive(candidate))
                continue;
            if (!playing && now - lastPlaybackStarted < MinimumPlaybackGap &&
                !IsFullTime(candidate) && !IsHalftimeScene(candidate) && Priority(candidate) < 95)
                continue;
            if (MatchClosing.IsSignoff(candidate) && playing)
                continue;
            if (candidate == CommentaryScene.GoalCelebration &&
                (playing || goalUnderReview || !lastGoalPlayback.HasValue || now - lastGoalPlayback.Value >= 10))
                continue;
            if (playingHighlight && IsHighlightTakeover(liveReservation, cue) && canReplaceHighlight?.Invoke(cue) == false)
            {
                reportSkip?.Invoke(cue, "后句不可及时接续或无适用台词，保留当前精彩播报");
                pending.RemoveAt(i--);
                continue;
            }
            if ((permitted == null || permitted(pending[i])) &&
                (candidate != CommentaryScene.TacticalAnalysis || !playing) &&
                (!playing || protectingIntroduction || liveReservation != null || IsFullTime(candidate) || IsHalftimeScene(candidate) || CanInterrupt(candidate) ||
                    IsLiveAction(pending[i]) && current is { } playingScene && Priority(playingScene) < 45) &&
                (nextIndex < 0 || QueuePriority(cue, playingHighlight).CompareTo(QueuePriority(pending[nextIndex], playingHighlight)) > 0))
                nextIndex = i;
        }

        if (nextIndex < 0)
            return new CommentaryDecision(null, stopCurrent: stopCurrent);
        var next = pending[nextIndex];
        pending.RemoveAt(nextIndex);
        if (protectingIntroduction)
            DiscardPending(cue => cue.Scene == CommentaryScene.Kickoff, "高优先级比赛事件接管开场");
        openingKickoffHeld = null;
        current = next.Scene;
        currentFromGoalReplay = false;
        return new CommentaryDecision(next, stopCurrent: stopCurrent);
    }

    private CommentaryDecision DuringReplay(MatchSnapshot frame, double now, bool playing, bool enteredReplay,
        Func<CommentaryCue, bool> hasRecording)
    {
        DiscardPending(cue => !IsFullTime(cue.Scene) && !(goalUnderReview && IsGoalReview(cue.Scene)) &&
            cue.Scene is not (CommentaryScene.IllegalGoal or CommentaryScene.DisallowedGoal), "进入回放");
        if (enteredReplay && recentOffside is { } offside && now - offside.At < 20 &&
            Math.Abs((long)frame.Clock - offside.Clock) <= 96 && (recentGoal == null || recentGoal.Clock < offside.Clock))
        {
            var cue = new CommentaryCue(CommentaryScene.OffsideReplay, "offside-replay", frame.Clock, now);
            if (hasRecording(cue))
            {
                current = cue.Scene;
                currentFromGoalReplay = true;
                return new CommentaryDecision(cue);
            }
            ReportMissing(cue);
        }
        if (enteredReplay && !goalUnderReview && recentGoal != null && now - recentGoal.QueuedAt < 45 &&
            Math.Abs((long)frame.Clock - recentGoal.Clock) <= 96)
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
            var cue = new CommentaryCue(scene, "goal-replay", frame.Clock, now, position);
            if (RecordingAvailable(cue, hasRecording))
            {
                current = cue.Scene;
                currentFromGoalReplay = true;
                return new CommentaryDecision(cue);
            }
            ReportMissing(cue);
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

        var specialised = recentGoal.Scene switch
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

    private bool TrackGoalReplayMarker(MatchSignal signal, MatchSnapshot frame, double now)
    {
        CommentaryScene? marker = signal.Code switch
        {
            "EventHatTrick" => CommentaryScene.HatTrickReplay,
            "EventWinningGoal" when signal.Clock >= 21250 && Math.Abs(frame.HomeGoals - frame.AwayGoals) == 1 => CommentaryScene.WinningGoalReplay,
            "EventTwoGoalsInXMinutesForTeam" => CommentaryScene.QuickGoalsReplay,
            "EventPlayerSecondGoal" => CommentaryScene.SecondGoalReplay,
            "EventFirstEverGoalForClub" => CommentaryScene.FirstGoalForClubReplay,
            "EventLandmarkGoalForClubSeason" => CommentaryScene.LandmarkGoalReplay,
            "EventGreatTeamGoal" or "EventGoodTeamGoal" => CommentaryScene.GreatTeamGoalReplay,
            "EventGreatAssist" => CommentaryScene.GreatAssistReplay,
            "EventGreatMove" => CommentaryScene.GreatMoveReplay,
            _ => null,
        };
        if (!marker.HasValue)
            return signal.Code == "EventWinningGoal";
        if (!goalReplayMarkers.TryGetValue(marker.Value, out var previous) || previous.Clock != signal.Clock)
            goalReplayMarkers[marker.Value] = (signal.Clock, now);
        return true;
    }

    private bool HasReplayMarker(CommentaryScene scene, double now, int seconds) =>
        goalReplayMarkers.TryGetValue(scene, out var marker) && marker.Clock == recentGoal.Clock && now - marker.ObservedAt < seconds;

    private CommentaryDecision FinishMatch(double now, bool playing)
    {
        var decision = TakeNext(now, playing);
        return decision.Next != null ? decision : new CommentaryDecision(null,
            fadeCurrent: playing && current != CommentaryScene.TacticalAnalysis && !IsOpeningIntroductionPlaying(playing) && !IsFullTime(current) && !IsSecondHalfRestart(current) &&
                         !(current.HasValue && IsHalftimeScene(current.Value)));
    }

    private bool HandleShootout(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        var inShootout = shootout.Started;
        if (!shootout.Observe(signal, frame, out var scene, out var followUp))
            return false;
        if (!inShootout && shootout.Started)
        {
            DiscardPending(_ => true, "进入点球大战");
            goalContext.ClearPending();
            finalWhistleClaimed = false;
        }
        if (IsShootoutConclusion(scene))
            DiscardPending(_ => true, "点球大战已分胜负");
        var publishAt = now;
        if (scene is CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed)
        {
            stopCurrent |= IsShootoutSetup(current);
            DiscardPending(cue => cue.Scene is CommentaryScene.ShootoutScored or CommentaryScene.ShootoutMissed,
                "已有更新的点球结果");
            publishAt += 0.2;
        }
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
            Queue(new CommentaryCue(scene.Value, signal.Code, signal.Clock, publishAt, position), hasRecording);
        }
        if (followUp.HasValue)
            Queue(new CommentaryCue(followUp.Value, signal.Code, signal.Clock, publishAt), hasRecording);
        return true;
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
            DiscardPending(_ => true, "颁奖画面已开始");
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
            DiscardPending(_ => true, "收到夺冠结果");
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
            decision = playing ? default : TakeNext(now, false, cue => cue.Source == source);
            return true;
        }
        foreach (var signal in frame.Signals)
        {
            if (!MatchSignal.IsGoalLineNoGoal(signal.Code) || signal.Clock == lastGoalLineSequenceClock ||
                !seen.Add((signal.Index, signal.Clock, signal.Code)))
                continue;
            lastGoalLineSequenceClock = signal.Clock;
            DiscardUnconfirmedGoal();
            DiscardPending(_ => true, "开始门线复核");
            Queue(ExactPositionCue(CommentaryScene.VarReview, source, signal.Clock, now,
                "goallinetechnology/not-goal"), hasRecording);
            Queue(ExactPositionCue(CommentaryScene.VarReview, source, signal.Clock, now + 2.75,
                "goallinetechnology/sequence/wait"), hasRecording);
            Queue(ExactPositionCue(CommentaryScene.VarGoalOverturnedOffside, source, signal.Clock, now + 5.5,
                "goallinetechnology/sequence/no-goal"), hasRecording);
            decision = TakeNext(now, false, cue => cue.Source == source);
            if (decision.Next == null && playing)
                decision = new CommentaryDecision(null, stopCurrent: true);
            return true;
        }
        decision = default;
        return false;
    }

    private static CommentaryCue ExactPositionCue(CommentaryScene scene, string source, int clock, double at, string position) =>
        new(scene, source, clock, at, position, new[] { position }, requiresParts: true);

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
        goalContext.ClearPending();
        finalWhistleClaimed = false;
        Queue(new CommentaryCue(scene, signal.Code, signal.Clock, now), hasRecording);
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
        goalContext.ClearPending();
        DiscardPending(_ => true, "终场结束常规播报");
        if (frame.Aggregate is { } aggregate)
        {
            Queue(new CommentaryCue(CommentaryScene.AggregateFullTime, signal.Code, signal.Clock, now,
                AggregateCommentary.Position(CommentaryScene.AggregateFullTime, aggregate)), hasRecording);
            Queue(new CommentaryCue(MatchClosing.Signoff(frame), signal.Code, signal.Clock, now), hasRecording);
            return;
        }
        var scoreScene = FullTimeScene(frame.HomeGoals, frame.AwayGoals);
        if (scoreScene == CommentaryScene.FullTimeLevel && MatchClosing.CombinedDraw(frame) is { } combined)
        {
            var exactClosing = ExactPositionCue(combined, signal.Code, signal.Clock, now,
                RecordingCatalog.DefaultPosition(combined));
            if (hasRecording(exactClosing))
            {
                Queue(exactClosing, hasRecording);
                return;
            }
            ReportDedicatedMissing(exactClosing, hasRecording(new CommentaryCue(scoreScene, signal.Code, frame.Clock, now)));
        }
        Queue(new CommentaryCue(scoreScene, signal.Code, signal.Clock, now), hasRecording);
        Queue(new CommentaryCue(MatchClosing.Signoff(frame), signal.Code, signal.Clock, now), hasRecording);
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

    private static bool CanPrependName(CommentaryScene scene, MatchSignal signal, double now, string position,
        string name, Func<CommentaryCue, bool> hasRecording) =>
        !string.IsNullOrEmpty(name) && hasRecording(new CommentaryCue(scene, signal.Code, signal.Clock, now,
            position, requiresParts: true, sharedBodyNamePosition: name));

    private string[] LiveNameParts(CommentaryScene scene, MatchSignal signal, MatchSnapshot frame, double now,
        string position, Func<CommentaryCue, bool> hasRecording, out string sharedBodyName)
    {
        sharedBodyName = null;
        if (scene == CommentaryScene.CornerAwarded && frame.MatchesCompetition("PremierLeague") &&
            frame.Names?.Team(signal.Team) is { Length: > 0 } team && nameRandom.Next(5) == 0)
            return new[] { team, "gameplay-team-tails/corner" };
        var penalty = IsPenaltySetup(scene);
        var name = IsShotAction(scene) ? signal.NameAudio.Attack : signal.NameAudio.Possession;
        if (string.IsNullOrEmpty(name))
            return null;
        if (!penalty)
        {
            var namedInterception = signal.Code == NameVoiceLibrary.InterceptionEvent &&
                (scene == CommentaryScene.Interception || scene == CommentaryScene.PassInterceptedSequence && position == "interception");
            if ((IsShotAction(scene) || scene is CommentaryScene.Run or CommentaryScene.RunAtPace or CommentaryScene.Dribble ||
                namedInterception) &&
                CanPrependName(scene, signal, now, position, name, hasRecording))
                sharedBodyName = name;
            return null;
        }
        if (position != NameVoiceLibrary.PenaltyPosition)
            return null;
        var parts = NameVoiceLibrary.BindPenalty(name);
        if (!hasRecording(new CommentaryCue(scene, signal.Code, signal.Clock, now, audioParts: parts, requiresParts: true)))
            return null;
        return parts;
    }

    private void ClearScorerCandidates()
    {
        unmatchedScoringTeam = null;
        unmatchedScorer = null;
        unmatchedScorerText = null;
        conflictingScorer = false;
    }

    private bool CanConfirmGoal(MatchSnapshot frame) =>
        !goalUnderReview && unmatchedScoreClock is int scoreClock && unmatchedGoal is { } goal &&
        Math.Abs((long)goal.Clock - scoreClock) <= 60 && (long)frame.Clock - scoreClock <= 60;

    internal bool CanCarryBoundaryGoal(MatchSnapshot frame, CommentaryCue cue, double now) =>
        frame.Mode == MatchMode.Idle && cue != null && ReferenceEquals(cue, goalAcrossBoundary) &&
        WithinWindow(frame.Clock, cue.Clock, 60) && !HasExpired(cue, now) &&
        (frame.HomeGoals, frame.AwayGoals) == previousScore;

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
        var scoringTeam = frame.HomeGoals > scoreBeforeGoal.Home ? "Home" : "Away";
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
        // Resolve the confirmed outcome after collecting ordinary signals so they can't displace it.
        var position = unmatchedGoalScene == CommentaryScene.ShotGoalSequence && goal.Clock >= 18750
            ? "lateshotgoalsequence" : null;
        var goalName = recentGoalTeamKnown && !conflictingScorer && unmatchedScoringTeam == scoringTeam
            ? unmatchedScorer : null;
        recentScorerText = recentGoalTeamKnown && !conflictingScorer && unmatchedScoringTeam == scoringTeam
            ? unmatchedScorerText : null;
        ClearScorerCandidates();
        recentGoal = new CommentaryCue(unmatchedGoalScene, goal.Code, goal.Clock, scoreConfirmedAt, position,
            sharedBodyNamePosition: goalName);
        var confirmedByReview = videoConfirmedGoal is { } confirmed && confirmed.ScoreTotal == scoreTotal &&
            Math.Abs((long)confirmed.Clock - goal.Clock) <= 60;
        recentGoalReviewAt = confirmedByReview ? videoConfirmedGoal?.ObservedAt : null;
        if (frame.LiveEnabled)
        {
            goalContext.ClearPending();
            var detail = unmatchedGoalScene switch
            {
                CommentaryScene.CounterAttackGoal => "这波反击打得真漂亮，",
                CommentaryScene.SoloRunGoal => "这一下靠个人本事突出来了，",
                _ => ""
            };
            recentGoal.LiveLine = new LiveLineFacts(LiveScene.Goal, recentScorerText, Detail: detail);
            if (!confirmedByReview)
                Queue(recentGoal, hasRecording);
        }
        else
        {
            if (!confirmedByReview)
            {
                var fallback = new CommentaryCue(CommentaryScene.Goal, goal.Code, goal.Clock, scoreConfirmedAt,
                    sharedBodyNamePosition: goalName);
                if (unmatchedGoalScene is CommentaryScene.CounterAttackGoal or CommentaryScene.SoloRunGoal &&
                    !hasRecording(recentGoal) && hasRecording(fallback))
                {
                    ReportMissing(recentGoal);
                    Queue(fallback, hasRecording);
                }
                else
                    Queue(recentGoal, hasRecording);
            }
            goalContext.Confirm(goal.Clock, scoreBeforeGoal.Home, scoreBeforeGoal.Away, frame,
                confirmedByReview ? now : scoreConfirmedAt, confirmedByReview && videoConfirmedGoal?.ObservedAt == now);
        }
        videoConfirmedGoal = null;
    }

    private bool HasVarOffsideVerdict(int clock, double now) =>
        varOffsideVerdict is { } cue && now - cue.QueuedAt < 5 && WithinWindow(clock, cue.Clock, 8) &&
        (varOffsideVerdictPlayed || pending.Contains(cue) && !HasExpired(cue, now));

    private void DiscardUnconfirmedGoal()
    {
        stopCurrent |= liveReservation?.LiveLine?.Scene == LiveScene.Goal;
        unmatchedScoreClock = null;
        goalContext.ClearPending();
        unmatchedGoal = null;
        goalDetailsWait = null;
        goalAcrossBoundary = null;
        ClearScorerCandidates();
        recentGoal = null;
        unmatchedGoalSetPiece = null;
        recentGoalSetPiece = null;
        activeSetPiece = null;
        activeWoodwork = null;
        unmatchedGoalWoodwork = null;
        recentGoalWoodwork = null;
        recentGoalReviewAt = null;
        goalUnderReview = false;
        videoConfirmedGoal = null;
        DiscardPending(item => IsScoredGoal(item.Scene) || item.Scene == CommentaryScene.GoalCelebration ||
            item.Source == GoalScoreContext.Source, "比分撤回或进球取消");
    }

    private bool HandleVideoReview(MatchSignal signal, MatchSnapshot frame, double now, Func<CommentaryCue, bool> hasRecording)
    {
        CommentaryScene scene;
        string position = null;
        switch (signal.Code)
        {
            case "EventVarDecisionRefIsConsultingWithTheVar":
                deferredGoalVerdict = null;
                if (WithinWindow(signal.Clock, lastReviewQuestionClock, 1))
                    return true;
                scene = CommentaryScene.VarReview;
                position = "varreview/consulting";
                break;
            case "EventVarPreDecisionWasFoulInTheBox":
                penaltyUnderReview = true;
                deferredGoalVerdict = null;
                lastReviewQuestionClock = signal.Clock;
                scene = CommentaryScene.VarPenaltyReview;
                position = signal.Clock >= 21250 ? "varreview/penalty-doubt/late" : "varreview/penalty-doubt";
                break;
            case "EventVarResultFoulNotInTheBox":
                penaltyUnderReview = false;
                DiscardPending(item => item.Scene == CommentaryScene.VarPenaltyReview, "已收到点球复核结论");
                scene = CommentaryScene.VarReview;
                position = "varreview/penalty-not-awarded";
                break;
            case "EventVarResultRefIsPenalty":
                penaltyUnderReview = false;
                DiscardPending(item => item.Scene == CommentaryScene.VarPenaltyReview, "已收到点球复核结论");
                scene = CommentaryScene.VarPenaltyConfirmed;
                position = signal.Clock >= 20000 && Math.Abs(frame.HomeGoals - frame.AwayGoals) <= 1
                    ? "varpenaltyconfirmed/late-immediate" : "varpenaltyconfirmed/immediate";
                break;
            case "EventVarPreDecisionWasItAGoal":
            case "EventVarPreDecisionWasItOffside":
                deferredGoalVerdict = null;
                lastReviewQuestionClock = signal.Clock;
                goalUnderReview = true;
                stopCurrent |= liveReservation?.LiveLine?.Scene == LiveScene.Goal;
                DiscardPending(item => IsScoredGoal(item.Scene), "进球等待视频复核");
                scene = recentGoal != null && now - recentGoal.QueuedAt < 10
                    ? CommentaryScene.PostGoalVarReview : CommentaryScene.VarPreReview;
                if (signal.Code == "EventVarPreDecisionWasItOffside")
                    position = "varreview/offside-doubt";
                break;
            case "EventVarResultRefIsGoal":
                if (!goalUnderReview && WithinWindow(signal.Clock, lastConfirmedVerdictClock, 8))
                    return true;
                lastConfirmedVerdictClock = signal.Clock;
                var reviewClock = unmatchedGoal?.Clock ??
                    (WithinWindow(signal.Clock, lastReviewQuestionClock, 96) ? lastReviewQuestionClock.Value : signal.Clock);
                deferredGoalVerdict = null;
                goalUnderReview = false;
                if (recentGoal != null && Math.Abs((long)signal.Clock - recentGoal.Clock) <= 96)
                    recentGoalReviewAt = now;
                var scoreAlreadyUpdated = unmatchedScoreClock.HasValue &&
                    Math.Abs((long)unmatchedScoreClock.Value - reviewClock) <= 60 ||
                    recentGoal != null && Math.Abs((long)recentGoal.Clock - reviewClock) <= 96;
                videoConfirmedGoal = (reviewClock, frame.HomeGoals + frame.AwayGoals + (scoreAlreadyUpdated ? 0 : 1), now);
                DiscardPending(item => IsGoalReview(item.Scene) || IsScoredGoal(item.Scene), "已收到视频复核结论");
                scene = CommentaryScene.VarGoalConfirmed;
                break;
            case "EventVarResultRefIsNotGoalOffside":
                if (HasVarOffsideVerdict(signal.Clock, now))
                    return true;
                deferredGoalVerdict = null;
                DiscardUnconfirmedGoal();
                DiscardPending(item => IsGoalReview(item.Scene), "已收到视频复核结论");
                recentOffside = (signal.Clock, now);
                if (lastDisallowedPlayback is { } disallowed && now - disallowed.At < 5 &&
                    WithinWindow(signal.Clock, disallowed.Clock, 8))
                    return true;
                scene = CommentaryScene.VarGoalOverturnedOffside;
                break;
            default:
                return false;
        }
        var cue = position == "varreview/penalty-not-awarded"
            ? ExactPositionCue(scene, signal.Code, signal.Clock, now, position)
            : new CommentaryCue(scene, signal.Code, signal.Clock, now, position);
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

    private void Queue(CommentaryCue cue, Func<CommentaryCue, bool> hasRecording)
    {
        if (!tacticsAllowed && BroadcastTier(cue.Scene) == 1)
            return;
        if (lastPlayedPassSequence is { } sequence && PassCoveredBy(cue, sequence))
        {
            reportSkip?.Invoke(cue, "这轮传球已由走势总结覆盖");
            return;
        }
        if (IsShotOutcome(cue.Scene))
        {
            if (!lastShotOutcomeClock.HasValue || cue.Clock > lastShotOutcomeClock.Value)
                lastShotOutcomeClock = cue.Clock;
        }
        else if (IsAttackWarning(cue.Scene) && lastShotOutcomeClock is int outcome && WithinWindow(outcome, cue.Clock, 8))
        {
            reportSkip?.Invoke(cue, "射门已有结果，取消进攻提醒");
            return;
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
        if (IsShotAction(cue.Scene))
        {
            DiscardPending(item => item.Scene == CommentaryScene.LooseBall && item.Clock == cue.Clock, "同一时刻已有射门");
            DiscardPending(item => IsMissResult(item.Scene) || item.Scene == CommentaryScene.LongRangeShot, "已开始下一次射门");
        }
        if (IsScoredGoal(cue.Scene))
            DiscardPending(item => item.Scene != CommentaryScene.GoalCelebration ||
                Math.Abs((long)item.Clock - cue.Clock) > 60, "进球结束前一轮待播");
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
        if (cue.LiveLine == null && !RecordingAvailable(cue, hasRecording))
        {
            if (cue.ShotResultOnly)
                reportSkip?.Invoke(cue, "同一次射门没有只交代结果的现有录音");
            else
                ReportMissing(cue);
            return;
        }
        if (IsRoutineLeadIn(cue.Scene) && pending.Any(item => item.LiveLine == null && CoversRoutineLeadIn(cue, item)))
        {
            reportSkip?.Invoke(cue, "同回合已有更明确的进攻播报");
            return;
        }
        if (cue.LiveLine == null)
            DiscardPending(item => CoversRoutineLeadIn(item, cue), "同回合已有更明确的播报");
        if (IsShotOutcome(cue.Scene))
        {
            DiscardPending(item => IsAttackWarning(item.Scene) && item.Clock <= cue.Clock,
                "射门已有结果，取消进攻提醒");
            if (!IsScoredGoal(cue.Scene))
                DiscardPending(item => IsShotAction(item.Scene) && item.ShotAttempt == cue.ShotAttempt &&
                    item.Clock <= cue.Clock && WithinWindow(cue.Clock, item.Clock, 8), "已收到同一次射门结果");
        }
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
        if (reportTrendQueued != null && RoutinePlaybackGroup(cue) == "走势")
            reportTrendQueued(cue);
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
                scene is CommentaryScene.LooseBallRecovery or CommentaryScene.HeldSave or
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
        if (available && !cue.ShotResultOnly && !cue.RequiresParts && AdaptiveSceneDescription.HasDedicatedFacts(cue.Scene, cue.AudioPosition) &&
            !hasRecording(ExactPositionCue(cue.Scene, cue.Source, cue.Clock, cue.QueuedAt,
                cue.AudioPosition ?? RecordingCatalog.DefaultPosition(cue.Scene))))
            ReportDedicatedMissing(cue, true);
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
        Queue(new CommentaryCue(verdict.Cue.Scene, verdict.Cue.Source, verdict.Cue.Clock, now), hasRecording);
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

    private static bool IsLiveAction(CommentaryCue cue) => cue.LiveLine?.Scene is LiveScene.Save or LiveScene.TippedSave or
        LiveScene.Woodwork or LiveScene.Pace or LiveScene.Skill or LiveScene.Interception or LiveScene.Tackle;

    internal static bool IsHighlightTakeover(CommentaryCue current, CommentaryCue next) =>
        IsLiveAction(current) && IsLiveAction(next) &&
        (next.Clock > current.Clock || next.Clock == current.Clock && current.SignalIndex >= 0 && next.SignalIndex > current.SignalIndex);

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

    private static (int Tier, int Clock, int Index, int Scene) QueuePriority(CommentaryCue cue, bool playingHighlight) =>
        (cue.LiveLine == null || cue.Scene == CommentaryScene.TacticalAnalysis ? BroadcastTier(cue.Scene) :
            CanInterruptLive(cue.Scene) && cue.Scene != CommentaryScene.Kickoff ? 2 : IsLiveAction(cue) ? 1 : 0,
            playingHighlight && IsLiveAction(cue) ? cue.Clock : 0,
            playingHighlight && IsLiveAction(cue) ? cue.SignalIndex : -1, Priority(cue.Scene));

    private LiveLineFacts LiveFacts(MatchSignal signal, CommentaryScene scene, int? minutes)
    {
        if (minutes.HasValue)
            return new LiveLineFacts(LiveScene.AddedTime, Detail: minutes.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (scene == CommentaryScene.Woodwork)
            return new LiveLineFacts(LiveScene.Woodwork,
                Player: lastNamedShot is { } shot && signal.Team == shot.Team &&
                    signal.Team is "Home" or "Away" && WithinWindow(signal.Clock, shot.Clock, 8) ? shot.Player : "",
                Detail: WoodworkPosition(signal.Code) switch
            {
                "woodwork/bar" => "横梁", "woodwork/post" => "立柱", _ => "门框"
            });
        if (MatchSignal.IsLiveSave(signal.Code))
            return new LiveLineFacts(signal.Code is "EventGreatSaveTippedWide" or "EventGoodSaveTippedWide"
                ? LiveScene.TippedSave : LiveScene.Save, signal.PlayerText);
        return signal.Code switch
        {
            "EventRunPastOpponentWithPace" => new LiveLineFacts(LiveScene.Pace, signal.PlayerText),
            "EventCreateSpaceWithSkillMove" => new LiveLineFacts(LiveScene.Skill, signal.PlayerText),
            NameVoiceLibrary.InterceptionEvent => new LiveLineFacts(LiveScene.Interception, signal.PlayerText),
            "EventPerfectSlideTackle" => new LiveLineFacts(LiveScene.Tackle, signal.PlayerText),
            _ => null,
        };
    }

    internal static bool HasExpired(CommentaryCue cue, double now) => now - cue.QueuedAt > Lifetime(cue.Scene);

    private static bool IsInterceptionCommentary(CommentaryScene scene) =>
        scene is CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.ClearanceAfterInterception;

    private bool CanInterrupt(CommentaryScene incoming)
    {
        if (!current.HasValue)
            return false;
        if (BroadcastTier(incoming) < BroadcastTier(current.Value))
            return false;
        if (BroadcastTier(incoming) == 2 && BroadcastTier(current.Value) < 2)
            return true;
        if (incoming == CommentaryScene.TrophyLift)
            return current != CommentaryScene.TrophyLift;
        if (incoming == CommentaryScene.Kickoff && MatchIntroduction.IsLineupScene(current))
            return true;
        if (IsExtraTime(incoming) || incoming == CommentaryScene.ShootoutIntroduction || IsShootoutConclusion(incoming))
            return true;
        if (IsShootoutSetup(current) && incoming is CommentaryScene.ShootoutScored or
            CommentaryScene.ShootoutMissed or CommentaryScene.PenaltySave)
            return true;
        if (current == CommentaryScene.QuietSpell)
            return IsShotAction(incoming) || IsShotOutcome(incoming) || IsGoalReview(incoming) ||
                incoming is CommentaryScene.VarReview or CommentaryScene.VarPenaltyReview or CommentaryScene.VarGoalConfirmed or
                    CommentaryScene.VarGoalOverturnedOffside or CommentaryScene.VarPenaltyConfirmed or CommentaryScene.Foul or
                    CommentaryScene.FoulFreeKickSequence or CommentaryScene.FreeKickAwarded or CommentaryScene.FreeKickTaken or
                    CommentaryScene.PenaltyAwarded || IsPenaltySetup(incoming);
        if (current == CommentaryScene.PassingSequence && BreaksPassingMove(incoming))
            return true;
        if (IsShotAction(incoming) && IsMissResult(current))
            return true;
        return (IsShotOutcome(current) && IsShotOutcome(incoming)) ||
            incoming is CommentaryScene.Woodwork or CommentaryScene.PenaltyMissWoodwork ||
            incoming is CommentaryScene.VarGoalConfirmed or CommentaryScene.VarGoalOverturnedOffside &&
                (IsGoalReview(current) || IsScoredGoal(current) || currentFromGoalReplay) ||
            incoming == CommentaryScene.VarPenaltyConfirmed && current == CommentaryScene.VarPenaltyReview ||
            (Priority(incoming) >= 60 && Priority(incoming) - Priority(current.Value) >= 20);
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

    private static bool IsShotOutcome(CommentaryScene? scene) => IsScoredGoal(scene) || IsMissResult(scene) || scene is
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

    private static bool SameShotResult(CommentaryCue first, CommentaryCue next) =>
        IsShotResult(first.Scene) && IsShotResult(next.Scene) &&
        (first.ShotAttempt is { } shot && next.ShotAttempt is { } nextShot
            ? shot == nextShot
            : (next.ShotAttempt == null || next.ShotAttempt.Value.Clock < first.Clock) &&
                WithinWindow(next.Clock, first.Clock, 8));

    private bool RepeatsShotResult(CommentaryCue cue, double now) =>
        liveReservation != null && SameShotResult(liveReservation, cue) ||
        lastShotResultPlayback is { } last && now - last.At < 3 &&
            SameShotResult(last.Cue, cue);

    private string PlaybackRepeatReason(CommentaryCue cue, double now)
    {
        if (!shootout.Started && RepeatsShotResult(cue, now))
            return "同一次射门结果已有播报";
        if (IsInterceptionCommentary(cue.Scene) && lastInterceptionPlayback is { } interception &&
            now - interception.At < 5 && !IsIndependentInterception(interception.Cue, cue))
            return "拦截组播报间隔不足 5 秒";
        if (liveReservation is { } waiting && IsRelatedAction(waiting, cue, now) ||
            lastDefensivePlayback is { } defence && IsRelatedAction(defence.Cue, cue, now, defence.At) ||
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

    private static bool IsScoredGoal(CommentaryScene? scene) => scene is CommentaryScene.Goal or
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

    private CommentaryScene? ScoringScene(MatchSignal signal, double now) => signal.Code switch
    {
        "EventOwnGoal" or "EventGoalieOwnGoal" or "EventGoalkeeperOwnGoalReboundOffWoodwork" => CommentaryScene.OwnGoal,
        "EventHeaderDistanceGoal" => CommentaryScene.HeaderGoal,
        "EventCounterAttackGoal" => CommentaryScene.CounterAttackGoal,
        "EventGreatSoloGoal" => CommentaryScene.SoloRunGoal,
        "EventIllegalGoalOne" => CommentaryScene.Goal,
        _ when signal.Code.StartsWith("EventScoredPenalty", StringComparison.Ordinal) => CommentaryScene.PenaltyGoal,
        _ when signal.Code.StartsWith("EventShotDistanceGoal", StringComparison.Ordinal) => CommentaryScene.LongRangeGoal,
        "EventGoalScored" or "EventGoalScoredButBallDoesntHitBackOfNet" => CompositeGoal(signal.Clock, now),
        _ when signal.NativeAnyGoal && signal.Code is not ("EventAlmostAFlukeGoal" or "EventAlmostAnOwnGoal") =>
            CompositeGoal(signal.Clock, now),
        _ => null,
    };

    private CommentaryScene CompositeGoal(int clock, double now)
    {
        if (now - penaltyTakenAt < 8)
            return CommentaryScene.PenaltyGoal;
        if (WithinWindow(clock, lastKeeperReboundClock, 24))
            return CommentaryScene.ReboundGoal;
        if (WithinWindow(clock, lastVolleyClock, 12))
            return CommentaryScene.VolleyGoal;
        if (WithinWindow(clock, lastShotClock, 8))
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
        var delivery = code switch
        {
            "EventTakeCorner" => "corner",
            _ when signal.NativeCornerTaken => "corner",
            _ when signal.NativeFreeKickTaken => "direct-freekick",
            "EventTakeFreeKick" or "EventShortFreeKick" => "freekick",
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

    private static bool IsCrossEvent(string code) => code.StartsWith("EventCross", StringComparison.Ordinal) ||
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

    private CommentaryScene? Classify(MatchSignal signal, MatchSnapshot frame) => signal.Code switch
    {
        _ when MatchSignal.IsKickoff(signal.Code) => KickoffScene(signal, frame),
        "EventDefaultShot" or "EventShotLowDrive" or "EventShotBanana" => CommentaryScene.Shot,
        "EventShotVolley" or "EventShotVolleyLeftFoot" or "EventShotVolleyRightFoot" => CommentaryScene.VolleyShot,
        "EventShotHalfVolley" => CommentaryScene.HalfVolleyShot,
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
        _ when signal.Code.StartsWith("EventMissedPenalty", StringComparison.Ordinal) ||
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
        "EventTakeCorner" => StartCornerDelivery(signal.Clock),
        _ when signal.NativeCornerTaken => StartCornerDelivery(signal.Clock),
        "EventPlayersRaceForLongBall" => IsCornerActive(signal.Clock) ? CommentaryScene.CornerTaken : CommentaryScene.LongBallChase,
        "EventClearForThrow" => NoteClearForThrow(signal.Clock),
        "EventRestartThrowIn" or "EventRestartGoalKick" => BallOutScene(signal),
        "EventTakeThrowIn" or "EventTakeThrowInNoDest" => CommentaryScene.ThrowInTaken,
        "EventTakeGoalKick" => CommentaryScene.GoalKickTaken,
        "EventRestartPenalty" => CommentaryScene.PenaltyAwarded,
        "EventPenaltyClaimSound" => CommentaryScene.PenaltyAppeal,
        _ when signal.Code.StartsWith("EventPenaltyAppeal", StringComparison.Ordinal) => CommentaryScene.PenaltyAppeal,
        _ when MatchSignal.IsPenaltyTaken(signal.Code) => CommentaryScene.PenaltyTaken,
        _ when signal.NativePenaltyContext => PenaltySetup(signal.Team, frame),
        "EventRestartFreekick" or "EventRestartIndirectFreekick" => signal.Clock < 18750 ? CommentaryScene.FreeKickAwarded
            : WithinWindow(signal.Clock, lastDangerousPositionClock, 24) ? CommentaryScene.LateDangerousFreeKick
            : CommentaryScene.LateFreeKick,
        "EventTakeFreeKick" or "EventShortFreeKick" or "EventShotFreeKick" or "EventShotFromDistanceFreeKick" or
            "EventShotFromAngleFreeKick" => CommentaryScene.FreeKickTaken,
        _ when signal.NativeFreeKickTaken => CommentaryScene.FreeKickTaken,
        _ when signal.Code.StartsWith("EventShot", StringComparison.Ordinal) && signal.Code.Contains("Header", StringComparison.Ordinal)
            => CommentaryScene.HeaderShot,
        _ when signal.Code.StartsWith("EventShotFromDistance", StringComparison.Ordinal) ||
               signal.Code.StartsWith("EventShotDistance", StringComparison.Ordinal) => CommentaryScene.LongRangeShot,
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
        "EventGoalOneHappy" or "EventGoalOneFansFave" => CommentaryScene.GoalCelebration,
        "EventMakingChange" => CommentaryScene.SubstitutionPreparation,
        "EventSubstitutionAtHalfTime" or "EventDoubleSubstitutionAtHalfTime" or "EventTripleSubstitutionAtHalfTime" or
            "EventMassChangesAtHalfTime" => ConfirmHalftimeSubstitution(),
        "EventDoubleSubstitution" => CommentaryScene.DoubleSubstitution,
        "EventTripleSubstitution" => CommentaryScene.TripleSubstitution,
        _ when MatchSignal.IsSubstitution(signal.Code) => SubstitutionScene(signal, frame),
        _ when signal.Code.StartsWith("EventChangeFormation", StringComparison.Ordinal) => FormationChange(signal.Team, frame),
        _ when signal.Code.StartsWith("EventTimeAddedOn", StringComparison.Ordinal) => AddedTimeScene(frame),
        _ when signal.Code.StartsWith("EventPassShort", StringComparison.Ordinal) ||
               signal.Code.StartsWith("EventPassMedium", StringComparison.Ordinal) => PassScene(signal.Code),
        _ => null,
    };

    private static CommentaryScene AlignSaveWithDescription(CommentaryScene scene, string text)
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

    private static CommentaryScene CrossScene(string code)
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
            return "走势";
        if (cue.LiveLine != null)
            return "重点";
        if (IsStateOfPlay(cue.Scene))
            return "走势";
        return IsBuildUp(cue.Scene) || cue.Scene is CommentaryScene.Clearance or CommentaryScene.HeadedClearance or
            CommentaryScene.GoalkeeperClearance or CommentaryScene.GoalkeeperDistribution or CommentaryScene.Tackle or
            CommentaryScene.Run or CommentaryScene.LooseBallRecovery or CommentaryScene.CounterAttack or
            CommentaryScene.Interception or CommentaryScene.PassInterceptedSequence or CommentaryScene.ClearanceAfterInterception or
            CommentaryScene.ImportantChallenge or CommentaryScene.RunStopped or CommentaryScene.RunAtPace or CommentaryScene.Dribble or
            CommentaryScene.ThrowInTaken or CommentaryScene.GoalKickTaken ? "日常" : "重点";
    }

    private string RoutineIntervalReason(CommentaryCue cue, double now, string stage)
    {
        var group = RoutinePlaybackGroup(cue);
        var (previous, minimum) = group switch
        {
            "日常" => (lastBuildUpPlayback, 18),
            "走势" => (lastStateOfPlayPlayback, StateOfPlayIntervalSeconds),
            _ => ((double?)null, 0),
        };
        return previous is double started && now - started < minimum
            ? FormattableString.Invariant($"{stage}：{group}播报间隔未到（{now - started:F3} / {minimum} 秒）")
            : null;
    }

    internal static bool IsRequiredPlayback(CommentaryCue cue) =>
        CanInterruptLive(cue.Scene) || IsOpeningIntroduction(cue.Scene) || IsAddedTime(cue.Scene) ||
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

    private static (HashSet<int> Fouls, HashSet<int> Restarts) FindCombinedFouls(IReadOnlyList<MatchSignal> signals)
    {
        var foulClocks = new HashSet<int>();
        var restartClocks = new HashSet<int>();
        foreach (var foul in signals.Where(signal => IsFoul(signal.Code)))
        {
            foreach (var restart in signals.Where(signal => IsFreeKickAward(signal.Code)))
            {
                if (!WithinWindow(restart.Clock, foul.Clock, 12))
                    continue;
                foulClocks.Add(foul.Clock);
                restartClocks.Add(restart.Clock);
                break;
            }
        }
        return (foulClocks, restartClocks);
    }

    private CommentaryScene ConfirmHalftimeSubstitution()
    {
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

    private CommentaryScene? BallOutScene(MatchSignal signal)
    {
        var throwIn = signal.Code == "EventRestartThrowIn";
        if (throwIn && (WithinWindow(signal.Clock, lastClearForThrowClock, 150) || lastThrowOutClock == signal.Clock))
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
        if (!ConsumeForcedOffInjury(signal) && signal.Team is "Home" or "Away" &&
            reportedInjuryReplacementByTeam.TryGetValue(signal.Team, out var reportedClock) &&
            WithinWindow(signal.Clock, reportedClock, 1))
            return null;
        return CommentaryScene.InjurySubstitution;
    }

    private CommentaryScene SubstitutionScene(MatchSignal signal, MatchSnapshot frame)
    {
        if (ConsumeForcedOffInjury(signal))
        {
            if (signal.Team is "Home" or "Away")
                reportedInjuryReplacementByTeam[signal.Team] = signal.Clock;
            return CommentaryScene.InjurySubstitution;
        }
        if (signal.Clock is >= 11250 and <= 13125)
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

    private static CommentaryScene FoulScene(string code)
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

    private static string WoodworkPosition(string code)
    {
        if (code.Contains("Crossbar", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("HitsBar", StringComparison.OrdinalIgnoreCase) || code.Contains("ClipsBar", StringComparison.OrdinalIgnoreCase))
            return "woodwork/bar";
        return code.Contains("HitsPost", StringComparison.OrdinalIgnoreCase) || code.Contains("ClipsPost", StringComparison.OrdinalIgnoreCase)
            ? "woodwork/post" : null;
    }

    private void QueueHalftime(MatchSnapshot frame, MatchSignal signal, double now, Func<CommentaryCue, bool> hasRecording)
    {
        if (now - lastHalftimePlayback < 20 || pending.Any(cue => IsHalftimeScene(cue.Scene)))
            return;
        secondHalfStarted = true;
        activeSetPiece = null;
        activeWoodwork = null;
        matchFlow.MarkHalftime(signal.Clock);
        tacticalIntervalClock = frame.Clock;
        pendingVerbalWarning = null;
        refereeCalledPlayerAt = null;
        DiscardPending(cue => !IsFullTime(cue.Scene), "比赛进入中场");
        if (frame.Aggregate is { } aggregate)
            Queue(new CommentaryCue(CommentaryScene.AggregateHalfTime, signal.Code, signal.Clock, now,
                AggregateCommentary.Position(CommentaryScene.AggregateHalfTime, aggregate)), hasRecording);
        else
            Queue(new CommentaryCue(HalfTimeScene(frame.HomeGoals, frame.AwayGoals), signal.Code, signal.Clock, now), hasRecording);
    }

    private CommentaryScene? KickoffScene(MatchSignal signal, MatchSnapshot frame)
    {
        var clock = signal.Clock;
        var goalClock = unmatchedGoal?.Clock ?? recentGoal?.Clock;
        if (!secondHalfStarted && WithinWindow(clock, lastHalfSummaryClock, 150) &&
            (!goalClock.HasValue || goalClock.Value <= lastHalfSummaryClock.Value))
            secondHalfStarted = true;
        if (!secondHalfStarted && clock >= 12000 &&
            ((clock <= 13125 && (!goalClock.HasValue || (long)clock - goalClock.Value > 625)) ||
             signal.DisplayText.Contains("second half", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("off and running", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get the game underway", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get the game under way", StringComparison.OrdinalIgnoreCase) ||
             signal.DisplayText.Contains("get us started", StringComparison.OrdinalIgnoreCase)))
            secondHalfStarted = true;

        var leading = Math.Max(frame.HomeGoals, frame.AwayGoals);
        var trailing = Math.Min(frame.HomeGoals, frame.AwayGoals);
        if (secondHalfStarted && clock is >= 11250 and <= 13125)
            return (leading - trailing) switch
            {
                0 => CommentaryScene.SecondHalfRestartLevel,
                1 => CommentaryScene.SecondHalfRestartOneGoal,
                _ => CommentaryScene.SecondHalfRestartComfortableLead,
            };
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

    private static bool IsFullTime(CommentaryScene? scene) => MatchClosing.IsSignoff(scene) || scene is
        CommentaryScene.AggregateFullTime or CommentaryScene.FullTimeLevel or CommentaryScene.FullTimeHomeOneGoalWin or CommentaryScene.FullTimeAwayOneGoalWin
        or CommentaryScene.FullTimeHomeComfortableWin or CommentaryScene.FullTimeAwayComfortableWin or CommentaryScene.FullTimeChampionsLeagueLevel
        or CommentaryScene.FullTimePremierLeagueLevel or CommentaryScene.FullTimeCupLevel or CommentaryScene.FullTimeLeagueLevel;

    private static double Lifetime(CommentaryScene scene) => scene switch
    {
        CommentaryScene.OneTwoPass or CommentaryScene.FirstTimePass or CommentaryScene.CounterAttack or
            CommentaryScene.Run or CommentaryScene.RunAtPace or CommentaryScene.Dribble => 1,
        CommentaryScene.ShortPass or CommentaryScene.MediumPass or CommentaryScene.LeftPass or CommentaryScene.RightPass or
            CommentaryScene.ForwardPass or CommentaryScene.BackwardPass or CommentaryScene.ThrowInTaken or
            CommentaryScene.GoalKickTaken => 1.25,
        CommentaryScene.Kickoff or CommentaryScene.RecentForm => 15,
        _ when MatchIntroduction.IsLineupScene(scene) => double.PositiveInfinity,
        CommentaryScene.TrophyLift => double.PositiveInfinity,
        CommentaryScene.GoalCelebration => 5,
        _ when MatchClosing.IsSignoff(scene) => double.PositiveInfinity,
        _ => 4,
    };

    internal static int Priority(CommentaryScene scene) => scene switch
    {
        CommentaryScene.NamedFixtureIntroduction => 3,
        CommentaryScene.MatchIntroduction => 2,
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
