using System;
using System.Collections.Generic;

namespace FmAiCommentary;

internal sealed class PenaltyShootout
{
    // Old first-save drafts could refer to the taker. Only new keeper drafts can carry a name.
    internal const string LegacyFirstSave = "shootoutfirstmiss/result-saved";
    internal const string FirstSave = "shootoutfirstmiss/result-saved-keeper";

    private readonly HashSet<(int Clock, bool Home, bool Scored)> results = new();
    private readonly HashSet<(int Clock, bool Scored)> inferredResults = new();
    private (int Kicks, int Goals) home;
    private (int Kicks, int Goals) away;
    private (int Clock, bool Home)? lastSave;
    private bool decided;
    private bool firstMiss;
    private bool firstAdvantage;
    private bool trophyAnnounced;
    internal bool Started { get; private set; }
    internal bool IsDecided => decided;
    internal int NextKick => home.Kicks + away.Kicks + 1;
    private (int Kick, CalloutActor Taker)? taker;
    internal CalloutActor? TakerFor(int kick) => taker is { } current && current.Kick == kick ? current.Taker : null;

    internal void Reset()
    {
        Started = decided = firstMiss = firstAdvantage = trophyAnnounced = false;
        home = away = default;
        lastSave = null;
        taker = null;
        results.Clear();
        inferredResults.Clear();
    }

    internal bool Observe(MatchSignal signal, MatchSnapshot frame, out CommentaryScene? scene, out CommentaryScene? followUp)
    {
        scene = followUp = null;
        switch (signal.Code)
        {
            case "EventAnnouncePenalties":
                if (!Started)
                {
                    Started = true;
                    scene = CommentaryScene.ShootoutIntroduction;
                }
                return true;
            case "EventWinTheShootout":
            case "EventWonCompetition" when Started:
                if (signal.Code == "EventWonCompetition")
                {
                    if (!trophyAnnounced)
                        scene = CommentaryScene.ShootoutTournamentWon;
                    trophyAnnounced = true;
                }
                else if (!decided)
                    scene = WinningScene(frame);
                trophyAnnounced |= scene == CommentaryScene.ShootoutTournamentWon;
                Started = true;
                decided = true;
                return true;
        }

        var taken = MatchSignal.IsPenaltyTaken(signal.Code);
        var saved = MatchSignal.IsPenaltySave(signal.Code);
        if (!Started && (taken || saved))
            return false;
        if (!MatchSignal.IsShootoutEvent(signal.Code))
            return false;
        if (!Started || decided)
            return true;

        var homeSide = signal.Team switch { "Home" => true, "Away" => false, _ => home.Kicks == away.Kicks };
        if (taken || signal.Code is "EventNeedsToScore" or "EventScoreToWin")
        {
            if (signal.Team is "Home" or "Away")
                taker = (NextKick, new CalloutActor(signal.PlayerId, signal.Team, CalloutRole.PenaltyTaker, signal.Index, signal.Code));
            scene = signal.Code switch
            {
                "EventNeedsToScore" => CommentaryScene.ShootoutMustScoreKick,
                "EventScoreToWin" => CommentaryScene.ShootoutDecidingKick,
                _ => KickScene(homeSide),
            };
            return true;
        }
        var scored = signal.Code is "EventShootoutScored" or "EventShootoutScoredComment";
        var teamWasUnknown = signal.Team is not ("Home" or "Away");
        if (inferredResults.Contains((signal.Clock, scored)) || teamWasUnknown &&
            (results.Contains((signal.Clock, true, scored)) || results.Contains((signal.Clock, false, scored))))
            return true;
        if (saved)
            homeSide = !homeSide;
        else if (!scored && lastSave is { } save && save.Home == homeSide && (long)signal.Clock - save.Clock is >= 0 and <= 3)
            return true;
        if (!results.Add((signal.Clock, homeSide, scored)))
            return true;
        if (teamWasUnknown)
            inferredResults.Add((signal.Clock, scored));

        var couldWin = CanWin(homeSide);
        var wasLevel = home.Goals == away.Goals;
        var isFirstMiss = !scored && !firstMiss;
        var isFirstAdvantage = scored && wasLevel && !firstAdvantage;
        firstMiss |= isFirstMiss;
        firstAdvantage |= isFirstAdvantage;
        ref var side = ref (homeSide ? ref home : ref away);
        side.Kicks++;
        if (scored)
            side.Goals++;
        if (saved)
            lastSave = (signal.Clock, homeSide);

        decided = HasWinner(home, away);
        if (decided)
        {
            scene = scored ? WinningScene(frame) : CommentaryScene.ShootoutLost;
            trophyAnnounced = scene == CommentaryScene.ShootoutTournamentWon;
            return true;
        }
        scene = scored ? CommentaryScene.ShootoutScored : saved ? CommentaryScene.PenaltySave : CommentaryScene.ShootoutMissed;
        if (!scored && couldWin)
            followUp = CommentaryScene.ShootoutReprieve;
        else if (isFirstMiss)
            followUp = CommentaryScene.ShootoutFirstMiss;
        else if (CanWin(!homeSide))
            followUp = CommentaryScene.ShootoutMatchPoint;
        else if (scored && !wasLevel && home.Goals == away.Goals && home.Kicks >= 3 && away.Kicks >= 3 && !SuddenDeath)
            followUp = CommentaryScene.ShootoutLevel;
        else if (isFirstAdvantage)
            followUp = CommentaryScene.ShootoutFirstAdvantage;
        return true;
    }

    private bool SuddenDeath => home.Kicks >= 5 && away.Kicks >= 5;

    private CommentaryScene KickScene(bool homeSide)
    {
        if (home.Kicks + away.Kicks == 0)
            return CommentaryScene.ShootoutFirstKick;
        var side = homeSide ? home : away;
        var other = homeSide ? away : home;
        var mustScore = SuddenDeath
            ? side.Kicks < other.Kicks && side.Goals < other.Goals
            : other.Goals > side.Goals + Math.Max(0, 4 - side.Kicks);
        if (mustScore)
            return CommentaryScene.ShootoutMustScoreKick;
        if (CanWin(homeSide))
            return CommentaryScene.ShootoutDecidingKick;
        return SuddenDeath ? CommentaryScene.ShootoutSuddenDeath : CommentaryScene.ShootoutKick;
    }

    private bool CanWin(bool homeSide)
    {
        var side = homeSide ? home : away;
        var other = homeSide ? away : home;
        return side.Kicks + 1 >= 5 && other.Kicks >= 5
            ? side.Kicks + 1 == other.Kicks && side.Goals + 1 > other.Goals
            : side.Goals + 1 > other.Goals + Math.Max(0, 5 - other.Kicks);
    }

    private static bool HasWinner((int Kicks, int Goals) home, (int Kicks, int Goals) away) => home.Kicks >= 5 && away.Kicks >= 5
        ? home.Kicks == away.Kicks && home.Goals != away.Goals
        : home.Goals > away.Goals + Math.Max(0, 5 - away.Kicks) || away.Goals > home.Goals + Math.Max(0, 5 - home.Kicks);

    private static CommentaryScene WinningScene(MatchSnapshot frame) => frame.IsFinal ? CommentaryScene.ShootoutTournamentWon
        : string.IsNullOrWhiteSpace(frame.Competition) ? CommentaryScene.ShootoutWon : CommentaryScene.ShootoutAdvances;
}
