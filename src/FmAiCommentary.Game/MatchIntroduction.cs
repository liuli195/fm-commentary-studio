using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FmAiCommentary;

internal enum OpeningStage { Unknown, Lineup, WaitingForKickoff, Live }

internal sealed class OpeningStages
{
    private readonly Dictionary<(long Fixture, IntPtr Source), OpeningStage> stages = new();

    internal OpeningStage For(long fixture, IntPtr source = default) => failed ? OpeningStage.Live : stages.GetValueOrDefault((fixture, source));

    internal bool Enter(long fixture, OpeningStage next, IntPtr source = default)
    {
        if (fixture <= 0 || next <= For(fixture, source)) return false;
        stages[(fixture, source)] = next;
        return true;
    }

    private bool failed;
    internal void Disable() => failed = true;
    internal void Reset()
    {
        failed = false;
        stages.Clear();
    }

    internal static bool AllowsSpeech(OpeningStage stage) =>
        stage is OpeningStage.Lineup or OpeningStage.WaitingForKickoff;
}

internal enum SuperCupKind { None, Uefa, DomesticSingleMatch, DomesticOther }

internal static class MatchIntroduction
{
    private static readonly string[] SingleMatchSuperCups =
    {
        "germansupercup", "dflsupercup", "franzbeckenbauersupercup", "volkswagensupercup", "communityshield",
        "tropheedeschampions", "frenchchampionstrophy", "frenchsupercup", "johancruijffschaal", "johancruyffshield",
        "dutchsupercup", "supertacacandidodeoliveira", "portuguesesupercup", "belgiansupercup",
        "belgischesupercup", "supercoupedebelgique",
    };
    private static readonly string[] OtherSuperCups =
    {
        "supercopadeespana", "spanishsupercup", "supercoppaitaliana", "italiansupercup", "easportsfcsupercup", "superkupa", "turkishsupercup",
    };

    internal static SuperCupKind SuperCup(MatchSnapshot frame)
    {
        var key = Regex.Replace(frame.Competition.Normalize(NormalizationForm.FormD), "[^A-Za-z0-9]", "").ToLowerInvariant();
        if (key.Contains("uefasupercup", StringComparison.Ordinal) || key.Contains("europeansupercup", StringComparison.Ordinal))
            return SuperCupKind.Uefa;
        if (SingleMatchSuperCups.Any(name => key.Contains(name, StringComparison.Ordinal)))
            return SuperCupKind.DomesticSingleMatch;
        return OtherSuperCups.Any(name => key.Contains(name, StringComparison.Ordinal)) ? SuperCupKind.DomesticOther : SuperCupKind.None;
    }

    internal static string FinalPosition(MatchSnapshot frame) => SuperCup(frame) switch
    {
        SuperCupKind.Uefa => "team-intros/finals/uefa-super-cup",
        SuperCupKind.DomesticSingleMatch => "team-intros/finals/domestic-super-cup",
        SuperCupKind.DomesticOther when frame.IsFinal => "team-intros/finals/domestic-super-cup",
        _ when frame.IsFinal && frame.IsChampionsLeague => "team-intros/finals/champions-league",
        _ => null,
    };

    private static readonly Dictionary<string, string> WeatherFolders = new(StringComparer.Ordinal)
    {
        ["Dry"] = "settled",
        ["Wet"] = "damp",
        ["Shower"] = "light-rain",
        ["Rain"] = "light-rain",
        ["Drizzle"] = "drizzle",
        ["DownPour"] = "downpour",
        ["LightSnow"] = "snow",
        ["HeavySnow"] = "snow",
    };

    private const string WeatherRoot = "team-intros/weather/compact/";

    internal static IEnumerable<string> WeatherPositions => WeatherFolders.Values.Distinct()
        .SelectMany(folder => new[] { WeatherRoot + "core/" + folder, WeatherRoot + "anytime-" + folder });

    internal static string WeatherPosition(MatchSnapshot frame)
    {
        if (!WeatherFolders.TryGetValue(frame.Weather, out var folder))
            return null;
        var style = frame.IsChampionsLeague || frame.MatchesCompetition("PremierLeague") ? "core/" : "anytime-";
        return WeatherRoot + style + folder;
    }

    internal static bool IsLineupMarker(string value)
    {
        if (string.IsNullOrEmpty(value) || Contains("lineupchanges") || Contains("teamnewspanel"))
            return false;
        return Contains("teamlineuppanel") || Contains("matchlineup") || Contains("teamsheet") || Contains("team-sheet");

        bool Contains(string marker) => value.Contains(marker, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsTeamNewsMarker(string value) => !string.IsNullOrEmpty(value) &&
        (value.Contains("teamnews", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("team-news", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("matchpreview", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("fixturepreview", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("matchdetails", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("pre-match", StringComparison.OrdinalIgnoreCase));

    internal static CommentaryScene? CompetitionScene(MatchSnapshot frame)
    {
        if (Any("ClubWorldCup", "Club World Cup")) return CommentaryScene.ClubWorldCupIntroduction;
        if (Any("WorldCup", "World Cup")) return CommentaryScene.WorldCupIntroduction;
        if (Any("Testimonial")) return CommentaryScene.TestimonialIntroduction;
        if (Any("Community Shield", "CommunityShield")) return CommentaryScene.CommunityShieldIntroduction;
        if (Any("Friendly")) return CommentaryScene.FriendlyIntroduction;
        if (Any("International")) return CommentaryScene.InternationalIntroduction;
        if (frame.IsChampionsLeague) return CommentaryScene.ChampionsLeagueIntroduction;
        if (Any("EuropaLeague", "EuroCup")) return CommentaryScene.EuropaLeagueIntroduction;
        if (Any("ConferenceLeague", "EuroConference")) return CommentaryScene.ConferenceLeagueIntroduction;
        if (Any("PremierLeague")) return CommentaryScene.PremierLeagueIntroduction;
        if (Any("LaLiga", "SpanishFirst")) return CommentaryScene.LaLigaIntroduction;
        if (Any("Bundesliga2", "2. Bundesliga", "GermanSecond")) return CommentaryScene.Bundesliga2Introduction;
        if (Any("Bundesliga", "GermanFirst")) return CommentaryScene.BundesligaIntroduction;
        if (Any("SerieA", "ItalianFirst")) return CommentaryScene.SerieAIntroduction;
        if (Any("Ligue1", "FrenchFirst")) return CommentaryScene.Ligue1Introduction;
        if (Any("Eredivisie")) return CommentaryScene.EredivisieIntroduction;
        if (Any("PrimeiraLiga", "PortugueseFirst")) return CommentaryScene.PrimeiraLigaIntroduction;
        if (Any("MLS", "MajorLeagueSoccer")) return CommentaryScene.MlsIntroduction;
        // The game reports competition type and subtype before the stage and trophy.
        var competition = frame.Competition.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return GenericCompetition(competition.ElementAtOrDefault(0)) ??
            GenericCompetition(competition.ElementAtOrDefault(1));

        bool Any(params string[] markers) => Array.Exists(markers, frame.MatchesCompetition);
    }

    private static CommentaryScene? GenericCompetition(string type) => type?.ToUpperInvariant() switch
    {
        "CUP" or "DOMESTICCUP" or "SUPERCUP" or "KNOCKOUT" or "TROPHY" => CommentaryScene.CupIntroduction,
        "LEAGUE" or "DOMESTICLEAGUE" => CommentaryScene.LeagueIntroduction,
        _ => null,
    };

    internal static bool IsOpeningScene(CommentaryScene? scene) => scene is
        CommentaryScene.MatchIntroduction or CommentaryScene.LeagueIntroduction or CommentaryScene.CupIntroduction or
        CommentaryScene.FriendlyIntroduction or CommentaryScene.WorldCupIntroduction or CommentaryScene.ClubWorldCupIntroduction or
        CommentaryScene.InternationalIntroduction or CommentaryScene.ChampionsLeagueIntroduction or CommentaryScene.EuropaLeagueIntroduction or
        CommentaryScene.ConferenceLeagueIntroduction or CommentaryScene.PremierLeagueIntroduction or CommentaryScene.LaLigaIntroduction or
        CommentaryScene.BundesligaIntroduction or CommentaryScene.Bundesliga2Introduction or CommentaryScene.SerieAIntroduction or
        CommentaryScene.Ligue1Introduction or CommentaryScene.EredivisieIntroduction or CommentaryScene.PrimeiraLigaIntroduction or
        CommentaryScene.MlsIntroduction or CommentaryScene.CommunityShieldIntroduction or CommentaryScene.TestimonialIntroduction;

    internal static bool IsLineupScene(CommentaryScene? scene) => IsOpeningScene(scene) || scene is
        CommentaryScene.AggregateIntroduction or CommentaryScene.DynamicIntroductionFlavour or CommentaryScene.NamedFixtureIntroduction;
}
