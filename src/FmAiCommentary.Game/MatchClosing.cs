namespace FmAiCommentary;

internal static class MatchClosing
{
    internal static string TrophyPosition(MatchSnapshot frame)
    {
        var superCup = MatchIntroduction.SuperCup(frame);
        string competition;
        if (superCup == SuperCupKind.Uefa) competition = "uefa-super-cup";
        else if (superCup != SuperCupKind.None) competition = "generic-cup";
        else if (frame.IsChampionsLeague) competition = "champions-league";
        else if (Any("EuropaLeague", "UEFACup")) competition = "europa-league";
        else if (Any("ConferenceLeague", "EuroConference")) competition = "conference-league";
        else if (Any("WorldCup", "World Cup") && !Any("ClubWorldCup", "Club World Cup")) competition = "world-cup";
        else if (Any("NationalCup1", "FA Cup")) competition = "fa-cup";
        else if (frame.IsCup) competition = "generic-cup";
        else if (Any("PremierLeague", "Premiership")) competition = "premier-league";
        else if (frame.IsDomesticLeague || Any("Liga Portugal", "Primeira Liga", "Liga 2", "Liga 3")) competition = "generic-league";
        else return "trophycelebration/beat-2";
        return $"trophycelebration/beat-2/{competition}";

        bool Any(params string[] markers) => System.Array.Exists(markers, frame.MatchesCompetition);
    }

    internal static CommentaryScene? CombinedDraw(MatchSnapshot frame)
    {
        if (frame.IsChampionsLeague)
            return CommentaryScene.FullTimeChampionsLeagueLevel;
        if (frame.MatchesCompetition("PremierLeague"))
            return CommentaryScene.FullTimePremierLeagueLevel;
        if (frame.IsCup)
            return CommentaryScene.FullTimeCupLevel;
        return frame.MatchesCompetition("League") ? CommentaryScene.FullTimeLeagueLevel : null;
    }

    internal static CommentaryScene Signoff(MatchSnapshot frame)
    {
        if (!frame.MatchesCompetition("ClubWorldCup") && (frame.MatchesCompetition("International") ||
            frame.MatchesCompetition("WorldCup")))
            return CommentaryScene.FullTimeInternationalSignoff;
        if (frame.IsChampionsLeague)
            return CommentaryScene.FullTimeChampionsLeagueSignoff;
        if (frame.MatchesCompetition("EuropaLeague") || frame.MatchesCompetition("EuroCup"))
            return CommentaryScene.FullTimeEuropaLeagueSignoff;
        if (frame.MatchesCompetition("ConferenceLeague") || frame.MatchesCompetition("EuroConference"))
            return CommentaryScene.FullTimeConferenceLeagueSignoff;
        if (frame.MatchesCompetition("PremierLeague"))
            return CommentaryScene.FullTimePremierLeagueSignoff;
        if (frame.MatchesCompetition("LaLiga") || frame.MatchesCompetition("SpanishFirst"))
            return CommentaryScene.FullTimeLaLigaSignoff;
        if (frame.MatchesCompetition("Bundesliga"))
            return CommentaryScene.FullTimeBundesligaSignoff;
        if (frame.MatchesCompetition("SerieA") || frame.MatchesCompetition("ItalianFirst"))
            return CommentaryScene.FullTimeSerieASignoff;
        if (frame.MatchesCompetition("Ligue1") || frame.MatchesCompetition("FrenchFirst"))
            return CommentaryScene.FullTimeLigue1Signoff;
        if (frame.MatchesCompetition("MLS") || frame.MatchesCompetition("MajorLeagueSoccer"))
            return CommentaryScene.FullTimeMlsSignoff;
        return frame.IsCup ? CommentaryScene.FullTimeCupSignoff : CommentaryScene.FullTimeSignoff;
    }

    internal static bool IsSignoff(CommentaryScene? scene) => scene is
        CommentaryScene.FullTimeSignoff or CommentaryScene.FullTimeChampionsLeagueSignoff or
        CommentaryScene.FullTimePremierLeagueSignoff or CommentaryScene.FullTimeEuropaLeagueSignoff or
        CommentaryScene.FullTimeConferenceLeagueSignoff or CommentaryScene.FullTimeInternationalSignoff or
        CommentaryScene.FullTimeLaLigaSignoff or CommentaryScene.FullTimeBundesligaSignoff or CommentaryScene.FullTimeSerieASignoff or
        CommentaryScene.FullTimeLigue1Signoff or CommentaryScene.FullTimeMlsSignoff or CommentaryScene.FullTimeCupSignoff;
}
