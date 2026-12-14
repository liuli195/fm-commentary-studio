using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FmAiCommentary;

internal static class ReplayRecordingIdentity
{
    internal static string For(string name) => name == null ? null :
        "recording-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)));

    internal static string SpeechKey(string key) => key?.StartsWith("file:", StringComparison.Ordinal) == true
        ? "file:" + For(key["file:".Length..]) : key;

    internal static RepetitionState History(RepetitionState history) => history with
    {
        Matches = Array.ConvertAll(history.Matches, items => Array.ConvertAll(items, Play)),
        Totals = history.Totals?.Select(total => total with { Play = Play(total.Play) }).ToArray(),
        RotationMatches = new(),
        PendingDemand = null,
    };

    internal static RepetitionPlay Play(RepetitionPlay play) => play with
    {
        Statement = play.Position == "live/tactics" ? play.Statement : For(play.Statement),
        Sentence = SpeechKey(play.Sentence),
    };
}

internal sealed record RecordingReplayClip(string Position, string Name, string Text, bool Adaptive,
    string SupersededStarter, double Seconds, string ComparisonKey, string OriginalText = null);
internal sealed record RecordingReplayInventory(bool ShareStarterRecordings, RecordingReplayClip[] Clips,
    string[] Recent, System.Collections.Generic.Dictionary<string, string[]> PositionHistory,
    string[] RecentComparisonKeys, System.Collections.Generic.Dictionary<string, string[]> PositionComparisonKeys,
    string[] Positions = null);

internal sealed record MatchReplaySignal(int Index, int Clock, string Code, string DisplayText, string Team,
    bool NativePenaltyContext, bool NativeSendingOff, bool NativeFreeKickTaken, bool NativeCornerTaken,
    bool NativeAnyGoal, string PlayerText, int PlayerId, MatchPlayer[] IncomingPlayers, int[] RulingPlayers = null)
{
    internal static MatchReplaySignal From(MatchSignal signal) => new(signal.Index, signal.Clock, signal.Code,
        signal.DisplayText, signal.Team, signal.NativePenaltyContext, signal.NativeSendingOff,
        signal.NativeFreeKickTaken, signal.NativeCornerTaken, signal.NativeAnyGoal, signal.PlayerText,
        signal.PlayerId, signal.IncomingPlayers, signal.RulingPlayers);

    internal MatchSignal ToSignal() => new(Index, Clock, Code, DisplayText, Team, NativePenaltyContext,
        NativeSendingOff, NativeFreeKickTaken, NativeCornerTaken, NativeAnyGoal, PlayerText, IncomingPlayers, PlayerId) { RulingPlayers = RulingPlayers };
}

internal sealed record MatchReplayRules(string Plugin, double RoutineCommentaryIntervalSeconds,
    double StateOfPlayIntervalSeconds, double TacticalAnalysisIntervalSeconds, double HighlightFollowUpWindowSeconds,
    int SentencePlaysPerMatch, int TacticalAnalysisMaxCharacters, int CrossMatchWindow, bool? SmartCommentaryEnabled = null);

internal sealed record MatchReplayObservation(MatchReplayFrame Frame, string RawMode, double? Speed,
    string MatchDate, FixtureDisplayNames? Fixture, bool TacticalCanRequest, bool TacticalOpportunity,
    int? TacticalBudgetUsed = null, int? TacticalBudgetLimit = null, bool? NativeFrame = null);

internal sealed record MatchReplayFrame(int Clock, int HomeGoals, int AwayGoals, MatchMode Mode,
    MatchReplaySignal[] Signals, string Competition, bool FastForwarding, bool KeepTacticalTiming, bool LineupVisible,
    bool TrophyShowing, bool AtFullTime, bool AggregatePending, int? AggregateHome, int? AggregateAway,
    long? MatchId, int? Season, long? CompetitionId, string Weather, LeagueFixture? League, bool PreparingLineup = false, OpeningStage Stage = OpeningStage.Unknown)
{
    internal static MatchReplayFrame From(MatchSnapshot snapshot, bool keepTacticalTiming) => new(
        snapshot.Clock, snapshot.HomeGoals, snapshot.AwayGoals, snapshot.Mode,
        snapshot.Signals.Select(MatchReplaySignal.From).ToArray(), snapshot.Competition,
        snapshot.FastForwarding, keepTacticalTiming, snapshot.LineupVisible, snapshot.TrophyShowing,
        snapshot.AtFullTime, snapshot.AggregatePending, snapshot.Aggregate?.Home, snapshot.Aggregate?.Away,
        snapshot.Identity?.Match, snapshot.Identity?.Season, snapshot.Identity?.Competition, snapshot.Weather, snapshot.League, snapshot.PreparingLineup, snapshot.Stage);

    internal MatchSnapshot ToSnapshot() => new(Clock, HomeGoals, AwayGoals, Mode,
        Signals.Select(signal => signal.ToSignal()).ToArray(), Competition, LineupVisible, TrophyShowing,
        AggregateHome is int home && AggregateAway is int away ? (home, away) : null, Weather, League)
        {
            PreparingLineup = PreparingLineup, Stage = Stage,
            FastForwarding = FastForwarding,
            AtFullTime = AtFullTime,
            AggregatePending = AggregatePending,
            Identity = MatchId is long match && Season is int season && CompetitionId is long competition
                ? (match, season, competition) : null,
        };
}
