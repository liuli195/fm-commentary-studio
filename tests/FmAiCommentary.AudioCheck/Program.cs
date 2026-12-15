using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FmAiCommentary;

if (args.Length == 0) ActionSelectionCheck.Run();

if (args.SequenceEqual(new[] { "--check-cache-prompt-order" }))
{
    await CacheReplaySamples.CheckPromptOrder();
    return;
}

if (args.Length > 0 && args[0] == "--match-log-replay")
{
    Console.OutputEncoding = Encoding.UTF8;
    Environment.ExitCode = MatchLogReplayCommand.Run(args[1..], Console.Out, Console.Error);
    return;
}

if (args.Length == 1 && args[0] is "--cache-replay-samples" or "--cache-replay-samples-optimized" or "--cache-replay-native-background" or "--cache-replay-fixture-switch")
{
    await CacheReplaySamples.Run(args[0] != "--cache-replay-samples",
        nativeBackground: args[0] is "--cache-replay-native-background" or "--cache-replay-fixture-switch",
        fixtureSwitch: args[0] == "--cache-replay-fixture-switch");
    return;
}

if (args.Length == 2 && args[0] is "--check-cache-replay-replies" or "--check-cache-background-preservation" or "--check-cache-fixture-switch-replies")
{
    await CacheReplaySamples.CheckReplies(args[1], args[0] == "--check-cache-background-preservation",
        fixtureSwitch: args[0] == "--check-cache-fixture-switch-replies");
    return;
}

if (args.SequenceEqual(new[] { "--check-match-log-diagnosis" }))
{
    await MatchLogDiagnosisCheck.Run();
    return;
}

if (args.SequenceEqual(new[] { "--check-match-log-replay" }))
{
    await MatchLogReplayCheck.Run();
    return;
}

if (args.SequenceEqual(new[] { "--check-diagnostic-export" }))
{
    await PlaybackLogExportCheck.Run();
    return;
}

if (args.SequenceEqual(new[] { "--check-usage" }))
{
    GamePlayerCheck.Run();
    await UsageCheck.Run();
    return;
}

if (args.SequenceEqual(new[] { "--check-model-connections" }))
{
    await ModelConnectionCheck.Run();
    return;
}

if (args.SequenceEqual(new[] { "--check-public-voice-catalog" }))
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    var voices = await VoiceCatalogClient.ReadAsync(http, CancellationToken.None);
    if (!voices.Any(voice => voice.Id == "multi_male_taocheng_v3_uranus_bigtts"))
        throw new InvalidDataException("The official catalog did not include the known 3.0 public voice.");
    Console.WriteLine($"豆包官方 3.0 音色目录检查通过，共 {voices.Length} 项。");
    return;
}

if (args.SequenceEqual(new[] { "--check-settings" }))
{
    SettingsCheck.Run();
    return;
}

if (args.Length == 2 && args[0] == "--check-game-settings")
{
    using var assembly = new PEReader(File.OpenRead(args[1]));
    var metadata = assembly.GetMetadataReader();
    if (metadata.ManifestResources.Any(resource => metadata.GetString(metadata.GetManifestResource(resource).Name) is
            "FmAiCommentary.BaseLines.zh-CN" or "FmAiCommentary.Tests.LegacyBaseLines"))
        throw new InvalidDataException("The distributed plugin must not embed playable starter text.");
    foreach (var handle in metadata.MemberReferences)
    {
        var member = metadata.GetMemberReference(handle);
        if (member.Parent.Kind != HandleKind.TypeReference ||
            metadata.GetString(member.Name) is not ("op_Inequality" or "op_Equality"))
            continue;
        var declaringType = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(declaringType.Namespace) == "UnityEngine.UIElements" &&
            metadata.GetString(declaringType.Name) == "FontDefinition")
            throw new InvalidDataException("Settings must not use the game's font comparison operators for null checks.");
    }
    var members = metadata.MemberReferences.Select(handle => metadata.GetString(metadata.GetMemberReference(handle).Name)).ToHashSet();
    if (!members.Contains("get_textInput") || !members.Contains("get_textElement"))
        throw new InvalidDataException("Settings must reach the editable input surface and its displayed text for skin-independent styling.");
    Console.WriteLine("Game settings: checked font comparisons and access to the editable input and text elements.");
    return;
}

var match = new MatchCommentary();
var action = new MatchSnapshot(85, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(21, 80, "EventPassShortLeft"),
    new MatchSignal(22, 83, "EventDefaultShot"),
    new MatchSignal(23, 85, "EventGoalkeeperHeld"),
});
var picked = match.Observe(action, 0, playing: false, _ => true);
if (picked.Next?.Scene != CommentaryScene.HeldSave)
    throw new InvalidDataException("Expected the goalkeeper save to play first.");
picked = match.Observe(action, 0.3, playing: true, _ => true);
if (picked.Next != null)
    throw new InvalidDataException("Ordinary commentary interrupted the recording already playing.");
picked = match.Observe(action, 1, playing: false, _ => true);
if (picked.Next?.Scene != CommentaryScene.LeftPass)
    throw new InvalidDataException("Expected the pass next, after dropping the superseded shot.");
picked = match.Observe(action, 1.1, playing: false, _ => true);
if (picked.Next != null)
    throw new InvalidDataException("The same game events were queued twice.");

var opening = new MatchSnapshot(1, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
var setupWithoutLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague");
var prematchLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague", lineupVisible: true);
if (match.Observe(setupWithoutLineup, 0, false, _ => true).Next != null ||
    match.Observe(prematchLineup, 1, false, _ => true).Next != null ||
    match.Observe(prematchLineup, 2, true, _ => true).Next != null ||
    match.Observe(prematchLineup, 9, false, _ => true).Next != null)
    throw new InvalidDataException("Lineup must not start any fixed introduction.");
{
    var missing = new List<CommentaryScene>();
    var fallbackOpening = new MatchCommentary(reportMissing: cue => missing.Add(cue.Scene));
    if (fallbackOpening.Observe(prematchLineup, 1, false, _ => false).Next != null || missing.Count != 0)
        throw new InvalidDataException("Retired introductions must not request replacement recordings.");
}
match.Reset();
match.Observe(prematchLineup, 1, false, _ => true);
if (match.Observe(opening, 2, false, _ => true).Next?.Scene != CommentaryScene.Kickoff ||
    match.Observe(opening, 3, false, _ => true).Next != null)
    throw new InvalidDataException("Going straight to kickoff left a show introduction queued.");
match.Reset();
match.Observe(opening, 0, false, _ => true);
match.Observe(new MatchSnapshot(22600, 0, 0, MatchMode.Idle,
    new[] { new MatchSignal(1, 22600, "EventFinalWhistle") }), 1, false, _ => true);
match.Observe(new MatchSnapshot(40, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>()), 2, false, _ => true);
if (match.Observe(opening, 3, false, _ => true).Next?.Scene != CommentaryScene.Kickoff)
    throw new InvalidDataException("A rewind inside a replay hid the opening of a new live match.");
foreach (var (competition, scene) in new[]
{
    ("", CommentaryScene.MatchIntroduction),
    ("None None None None", CommentaryScene.MatchIntroduction),
    ("UnknownCompetition", CommentaryScene.MatchIntroduction),
    ("Unknown Unknown UclLeaguePhase NotSet", CommentaryScene.MatchIntroduction),
    ("Unknown Unknown Cup16thRound NotSet", CommentaryScene.MatchIntroduction),
    ("League Unknown GroupStage NotSet", CommentaryScene.LeagueIntroduction),
    ("Unknown DomesticCup Cup16thRound NotSet", CommentaryScene.CupIntroduction),
    ("SuperCup UefaSuperCup Final UefaSuperCup", CommentaryScene.CupIntroduction),
    ("DomesticLeague", CommentaryScene.LeagueIntroduction),
    ("DomesticCup", CommentaryScene.CupIntroduction),
    ("Friendly", CommentaryScene.FriendlyIntroduction),
    ("FifaWorldCup", CommentaryScene.WorldCupIntroduction),
    ("ClubWorldCup", CommentaryScene.ClubWorldCupIntroduction),
    ("OtherInternational", CommentaryScene.InternationalIntroduction),
    ("EuropeanChampionsCup", CommentaryScene.ChampionsLeagueIntroduction),
    ("EuropaLeague", CommentaryScene.EuropaLeagueIntroduction),
    ("EuroConference", CommentaryScene.ConferenceLeagueIntroduction),
    ("SpanishFirst", CommentaryScene.LaLigaIntroduction),
    ("GermanFirst", CommentaryScene.BundesligaIntroduction),
    ("GermanSecond", CommentaryScene.Bundesliga2Introduction),
    ("ItalianFirst", CommentaryScene.SerieAIntroduction),
    ("FrenchFirst", CommentaryScene.Ligue1Introduction),
    ("Eredivisie", CommentaryScene.EredivisieIntroduction),
    ("PortugueseFirst", CommentaryScene.PrimeiraLigaIntroduction),
    ("MajorLeagueSoccer", CommentaryScene.MlsIntroduction),
    ("Community Shield", CommentaryScene.CommunityShieldIntroduction),
    ("Testimonial", CommentaryScene.TestimonialIntroduction),
})
{
    match.Reset();
    var lineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition, lineupVisible: true);
    if ((MatchIntroduction.CompetitionScene(lineup) ?? CommentaryScene.MatchIntroduction) != scene ||
        match.Observe(lineup, 0, false, _ => true).Next != null)
        throw new InvalidDataException($"Unexpected fixed introduction for {competition}.");
}
foreach (var (weather, position) in new[]
{
    ("Dry", "settled"), ("Wet", "damp"), ("Shower", "light-rain"), ("Rain", "light-rain"),
    ("Drizzle", "drizzle"), ("DownPour", "downpour"), ("LightSnow", "snow"), ("HeavySnow", "snow"),
})
{
    match.Reset();
    var weatherLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(),
        "PremierLeague", lineupVisible: true, weather: weather);
    match.Observe(weatherLineup, 0, false, _ => true);
    var cue = match.Observe(weatherLineup, 1, false, _ => true).Next;
    if (cue != null || MatchIntroduction.WeatherPosition(weatherLineup) != "team-intros/weather/compact/core/" + position)
        throw new InvalidDataException("Weather belongs in the introduction facts only.");
}
foreach (var (home, away, userIsHome, nextUserIsHome, result) in new[]
{
    (2, 1, true, false, "win"), (1, 1, true, true, "draw"), (2, 0, false, true, "loss"),
})
{
    var season = new MatchCommentary();
    var previousFixture = new LeagueFixture(12, 24, 28, 2026, 1, userIsHome);
    var firstEnd = new MatchSnapshot(22600, home, away, MatchMode.Idle,
        new[] { new MatchSignal(1, 22599, "EventThrillingMatch"), new MatchSignal(2, 22600, "EventFinalWhistle") },
        "PremierLeague", league: previousFixture);
    season.Observe(firstEnd, 0, false, _ => false);
    season.Reset();
    var nextOpening = new MatchSnapshot(1, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), "PremierLeague",
        league: previousFixture with { MatchId = 2, UserIsHome = nextUserIsHome });
    var fixtureSide = nextUserIsHome ? "home" : "away";
    if (season.Observe(nextOpening, 1, false, _ => true).Next?.Scene != CommentaryScene.Kickoff ||
        season.Observe(nextOpening, 2, false, _ => true).Next is not { Scene: CommentaryScene.RecentForm } context ||
        context.AudioPosition != $"recentform/{fixtureSide}/{result}" ||
        season.Observe(nextOpening, 3, false, _ => true).Next != null)
        throw new InvalidDataException("Confirmed league form did not play once in the right side and prior-result position.");
    season.ClearRecentForm();
    season.Reset();
    if (season.Observe(nextOpening, 4, false, _ => true).Next?.Scene != CommentaryScene.Kickoff ||
        season.Observe(nextOpening, 5, false, _ => true).Next != null)
        throw new InvalidDataException("League history survived a return to the main menu.");
}
if (!MatchIntroduction.IsLineupMarker("TeamLineupPanel") || !MatchIntroduction.IsLineupMarker("Team-Sheet") ||
    MatchIntroduction.IsLineupMarker("MatchLineupChanges") || MatchIntroduction.IsLineupMarker("TeamNewsPanel") ||
    !MatchIntroduction.IsTeamNewsMarker("TeamNewsPanel") || !MatchIntroduction.IsTeamNewsMarker("MatchPreview") ||
    MatchIntroduction.IsTeamNewsMarker("TeamLineupPanel") || MatchIntroduction.IsTeamNewsMarker("Inbox"))
    throw new InvalidDataException("The lineup and team news markers must remain separate.");
match.Reset();
match.Reset();
if (match.Observe(opening, 0, false, _ => true).Next?.Source != "clock" ||
    match.Observe(opening, 0.3, false, _ => true).Next != null)
    throw new InvalidDataException("Expected exactly one opening line from the match clock.");
match.Observe(new MatchSnapshot(7000, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 1, false, _ => true);
match.Observe(new MatchSnapshot(1, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>()), 2, false, _ => true);
if (match.Observe(opening, 3, false, _ => true).Next != null)
    throw new InvalidDataException("Leaving an early replay incorrectly replayed the opening line.");
match.Observe(new MatchSnapshot(22580, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()), 4, false, _ => true);
if (match.Observe(opening, 5, false, _ => true).Next?.Scene != CommentaryScene.Kickoff)
    throw new InvalidDataException("A real return to the opening clock did not reset the match.");

match.Reset();
var firstPass = new MatchSnapshot(80, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 80, "EventPassShortForward") });
match.Observe(firstPass, 0, true, _ => true);
if (match.Observe(firstPass, 1.26, false, _ => true).Next != null)
    throw new InvalidDataException("An expired pass was played.");

match.Reset();
match.Observe(firstPass, 0, false, _ => true);
picked = match.Observe(action, 0.2, true, _ => true);
if (picked.Next?.Scene != CommentaryScene.HeldSave)
    throw new InvalidDataException("A save should interrupt a routine pass.");
var replay = new MatchSnapshot(10, 0, 0, MatchMode.Replay, action.Signals);
picked = match.Observe(replay, 0.5, true, _ => true);
if (!picked.FadeCurrent || picked.Next != null || match.Observe(action, 1, false, _ => true).Next != null)
    throw new InvalidDataException("Ordinary highlight commentary carried over into or out of replay.");

match.Reset();
var pendingGoal = new MatchSnapshot(110, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(29, 110, "EventGoalScored") });
var goal = new MatchSnapshot(111, 1, 0, MatchMode.Highlights, pendingGoal.Signals);
if (match.Observe(pendingGoal, 0, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(111, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0.25, false, _ => true)
        .Next?.Scene != CommentaryScene.Goal ||
    match.Observe(goal, 0.5, false, _ => true).Next != null)
    throw new InvalidDataException("Expected one goal line when the score arrives after the event has left the window.");
match.Reset();
if (match.Observe(new MatchSnapshot(109, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true).Next != null ||
    match.ObserveAfterGoalDetails(goal, 0.25, false, _ => true).Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("A goal was lost when the score arrived first.");
match.Reset();
var crowdedSignals = new[]
{
    new MatchSignal(29, 110, "EventGoalScored"),
    new MatchSignal(30, 111, "EventPassShortForward"),
    new MatchSignal(31, 112, "EventPassShortLeft"),
    new MatchSignal(32, 113, "EventPassShortBack"),
    new MatchSignal(33, 114, "EventPassShortForward"),
    new MatchSignal(34, 115, "EventPassShortLeft"),
    new MatchSignal(35, 116, "EventPassShortBack"),
};
if (match.ObserveAfterGoalDetails(new MatchSnapshot(116, 1, 0, MatchMode.Highlights, crowdedSignals), 0, false, _ => true)
        .Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("Ordinary queued signals displaced a confirmed goal.");
match.Reset();
var disallowed = new MatchSnapshot(112, 1, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(29, 110, "EventGoalScored"),
    new MatchSignal(30, 112, "EventGoalDisallowed"),
});
if (match.Observe(disallowed, 0, false, _ => true).Next?.Scene != CommentaryScene.DisallowedGoal)
    throw new InvalidDataException("A goal ruled out in the same frame must not sound like a goal.");

Console.WriteLine("Match commentary: verified opening, priority, duplicates, expiry, replay and score confirmation.");

foreach (var code in new[] { "EventShotHopeLeftFoot", "EventShotHopeRightFoot" })
{
    match.Reset();
    var kick = match.ObserveAfterGoalDetails(new MatchSnapshot(6026, 1, 0, MatchMode.Highlights, new[] {
        new MatchSignal(1, 6023, code), new MatchSignal(2, 6026, "EventGoalScored") }), 0, false, _ => true).Next;
    if (kick?.AudioPosition != "shotgoalsequence/foot")
        throw new InvalidDataException($"Expected foot goal for {code}, got {kick?.Scene} {kick?.AudioPosition}.");
}
foreach (var (clock, gap, code, team, marker) in new[] {
    (15072, 5, "EventShotHeader", "Away", "EventSilentHalfChance"),
    (19376, 3, "EventShotHeader", "Home", "EventSilentClearCutChance"),
    (14813, 3, "EventShotHeader", "Home", "EventSilentHalfChance"),
    (23005, 3, "EventShotFromAngleHeader", "Away", null),
    (6000, 8, "EventShotHeader", "Home", null) })
{
    match.Reset();
    var actions = new List<MatchSignal> { new(10, clock, code, team: team) };
    if (marker != null) actions.Add(new MatchSignal(11, clock, marker));
    match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, actions.ToArray()), 0, false, _ => true);
    var score = new MatchSnapshot(clock + gap, team == "Home" ? 1 : 0, team == "Away" ? 1 : 0,
        MatchMode.Highlights, new[] { new MatchSignal(10 + actions.Count, clock + gap, "EventGoalScored", team: team) });
    var actual = match.ObserveAfterGoalDetails(score, 0.5, false, _ => true).Next;
    if (actual?.Scene != CommentaryScene.HeaderGoal)
        throw new InvalidDataException($"At {clock} expected a headed finish, got {actual?.Scene}.");
}
foreach (var (index, gap, team, player) in new[] { (3, 3, "Home", 7), (2, 9, "Home", 7),
    (2, 3, "Away", 7), (2, 3, "Home", 9) })
{
    match.Reset();
    var frame = new MatchSnapshot(6000 + gap, 1, 0, MatchMode.Highlights, new[] {
        new MatchSignal(1, 6000, "EventShotHeader", team: team, playerId: player),
        new MatchSignal(index, 6000 + gap, "EventGoalScored", team: "Home", playerId: 7) });
    var decision = match.ObserveAfterGoalDetails(frame, 0, false, _ => true).Next;
    if (decision?.Scene is not (CommentaryScene.Goal or CommentaryScene.ShotGoalSequence))
        throw new InvalidDataException($"Unexpected finish with conflicting or incomplete evidence: {decision?.Scene}.");
}
match.Reset();
var scramble = new MatchSnapshot(5777, 1, 0, MatchMode.Highlights, new[] {
    new MatchSignal(425, 5773, "EventShotHeader"), new MatchSignal(426, 5776, "EventLooseBallInArea"),
    new MatchSignal(427, 5776, "EventShotMadeSure"), new MatchSignal(428, 5776, "EventSilentClearCutChance"),
    new MatchSignal(429, 5777, "EventGoalScored") });
if (match.ObserveAfterGoalDetails(scramble, 0, false, _ => true).Next?.Scene != CommentaryScene.ShotGoalSequence)
    throw new InvalidDataException("The 23:06 scramble must not inherit the first header.");
foreach (var code in new[] { "EventShotHalfVolleyLeftFoot", "EventShotHalfVolleyRightFoot",
    "EventShotFromAngleHalfVolley", "EventShotFromAngleVolley" })
{
    match.Reset();
    var volley = match.ObserveAfterGoalDetails(new MatchSnapshot(6003, 1, 0, MatchMode.Highlights, new[] {
        new MatchSignal(1, 6000, code), new MatchSignal(2, 6003, "EventGoalScored") }), 0, false, _ => true).Next;
    if (volley?.Scene != CommentaryScene.VolleyGoal)
        throw new InvalidDataException($"Expected volley for {code}, got {volley?.Scene}.");
}
match.Reset();
var secondTry = new MatchSnapshot(6010, 1, 0, MatchMode.Highlights, new[] {
    new MatchSignal(1, 6005, "EventShotFromAngleVolley"),
    new MatchSignal(2, 6007, "EventShotMadeSure"),
    new MatchSignal(3, 6010, "EventGoalScored") });
if (match.ObserveAfterGoalDetails(secondTry, 0, false, _ => true).Next?.Scene != CommentaryScene.ShotGoalSequence)
    throw new InvalidDataException("A second attempt cannot inherit an earlier volley.");
foreach (var code in new[] { "EventShotHeader", "EventShotHopeRightFoot", "EventShotVolley" })
{
    match.Reset();
    match.Observe(new MatchSnapshot(6000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 6000, code, team: "Home") }), 0, false, _ => true);
    var opposite = match.ObserveAfterGoalDetails(new MatchSnapshot(6003, 0, 1, MatchMode.Highlights,
        new[] { new MatchSignal(2, 6003, "EventGoalScored") }), 1, false, _ => true).Next;
    if (opposite?.Scene != CommentaryScene.ShotGoalSequence || opposite.AudioPosition != null)
        throw new InvalidDataException($"A goal for the other team inherited {code}.");
}
var scoringCases = new[]
{
    ("EventGoalScored", 8, CommentaryScene.ShotGoalSequence),
    ("EventGoalScored", 9, CommentaryScene.Goal),
    ("EventOwnGoal", 1, CommentaryScene.OwnGoal),
    ("EventHeaderDistanceGoal", 1, CommentaryScene.HeaderGoal),
    ("EventShotDistanceGoal", 1, CommentaryScene.LongRangeGoal),
    ("EventCounterAttackGoal", 1, CommentaryScene.CounterAttackGoal),
    ("EventGreatSoloGoal", 1, CommentaryScene.SoloRunGoal),
};
foreach (var (code, gap, expected) in scoringCases)
{
    match.Reset();
    const int shotClock = 18750;
    var goalClock = shotClock + gap;
    var scoringFrame = new MatchSnapshot(goalClock, 1, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, shotClock, "EventDefaultShot"),
        new MatchSignal(2, goalClock, code),
        new MatchSignal(3, goalClock, "EventGoalScored"),
    });
    var scored = match.ObserveAfterGoalDetails(scoringFrame, 0, false, _ => true).Next;
    if (scored?.Scene != expected ||
        (expected == CommentaryScene.ShotGoalSequence && scored.AudioPosition != "lateshotgoalsequence") ||
        match.Observe(scoringFrame, 1, false, _ => true).Next != null)
        throw new InvalidDataException($"Expected just one scoring line in {expected} for {code}.");
}
foreach (var (buildUp, gap, outcome, replayOutcome) in new[]
{
    ("EventCrossToPlayer", 18, CommentaryScene.CrossGoal, CommentaryScene.CrossGoalReplay),
    ("EventGreatThroughBall", 36, CommentaryScene.ThroughBallGoal, CommentaryScene.ThroughBallGoalReplay),
    ("EventLongBallForward", 60, CommentaryScene.LongPassGoal, CommentaryScene.LongPassGoalReplay),
    ("EventGoalkeeperParry", 24, CommentaryScene.ReboundGoal, CommentaryScene.ReboundGoalReplay),
    ("EventCrossToPlayer", 19, CommentaryScene.Goal, CommentaryScene.GoalReplay),
})
{
    match.Reset();
    const int buildUpClock = 14000;
    var actionFrame = new MatchSnapshot(buildUpClock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, buildUpClock, buildUp, team: "Home") });
    var scored = new MatchSnapshot(buildUpClock + gap, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, buildUpClock + gap, "EventGoalScored", team: "Home") });
    match.Observe(actionFrame, 0, false, _ => true);
    if (match.ObserveAfterGoalDetails(scored, 1, false, _ => true).Next?.Scene != outcome ||
        match.Observe(new MatchSnapshot(scored.Clock, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>()), 2, false, _ => true)
            .Next?.Scene != replayOutcome)
        throw new InvalidDataException($"The recorded build-up {buildUp} did not select {outcome} and {replayOutcome}.");
}
match.Reset();
match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 14000, "EventCrossToPlayer", team: "Home") }), 0, false, _ => true);
var caughtCross = new MatchSnapshot(14008, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 14008, "EventGoalieCatchBall", team: "Away") });
if (match.Observe(caughtCross, 1, false, _ => true).Next?.Scene != CommentaryScene.ClaimAfterCross ||
    match.ObserveAfterGoalDetails(new MatchSnapshot(14009, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 14009, "EventGoalScored") }), 2, false, _ => true).Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("A cross claimed by the goalkeeper remained eligible as a goal assist.");

foreach (var (code, position) in new[]
         { ("EventHeaderClipsBar", "woodwork/bar"), ("EventHeaderClipsPost", "woodwork/post") })
{
    match.Reset();
    var chance = new MatchSnapshot(700, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, 699, "EventDefaultShot"),
        new MatchSignal(2, 700, code),
    });
    var outcome = match.Observe(chance, 0, false, _ => true).Next;
    if (outcome?.Scene != CommentaryScene.Woodwork || outcome.AudioPosition != position ||
        match.Observe(chance, 1, false, _ => true).Next != null)
        throw new InvalidDataException("The woodwork outcome did not replace the shot with the right recording position.");
}
Console.WriteLine("Shot outcomes: verified composite and explicit goals, their duplicate suppression, and bar versus post.");
match.Reset();
var unusualGoalSignal = new[] { new MatchSignal(1, 500, "EventIllegalGoalOne") };
var unusualGoalWithoutScore = new MatchSnapshot(500, 0, 0, MatchMode.Highlights, unusualGoalSignal);
var unusualGoalWithScore = new MatchSnapshot(501, 1, 0, MatchMode.Highlights, unusualGoalSignal);
if (match.Observe(unusualGoalWithoutScore, 0, false, _ => true).Next != null ||
    match.Observe(unusualGoalWithScore, 1, false, _ => true).Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("The reference goal signal must still wait for a confirming score increase.");

match.Reset();
var celebrationSignal = new[] { new MatchSignal(44, 110, "EventGoalOneHappy") };
var awaitingGoal = new MatchSnapshot(110, 0, 0, MatchMode.Highlights, celebrationSignal);
var confirmedGoalAndCelebration = new MatchSnapshot(111, 1, 0, MatchMode.Highlights, pendingGoal.Signals);
if (match.Observe(awaitingGoal, 0, false, _ => true).Next != null)
    throw new InvalidDataException("The celebration started before the goal.");
var confirmedAnnouncement = match.ObserveAfterGoalDetails(confirmedGoalAndCelebration, 1, false, _ => true).Next;
if (confirmedAnnouncement?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("The scoring announcement did not start the goal sequence.");
match.MarkPlaybackStarted(confirmedAnnouncement, 1);
if (match.Observe(confirmedGoalAndCelebration, 2, true, _ => true).Next != null ||
    match.Observe(confirmedGoalAndCelebration, 3, false, _ => true).Next != null)
    throw new InvalidDataException("A completed scoring announcement must not be followed by ordinary celebration.");
match.Reset();
match.Observe(awaitingGoal, 0, false, _ => true);
match.ObserveAfterGoalDetails(confirmedGoalAndCelebration, 1, false, _ => true);
if (match.Observe(confirmedGoalAndCelebration, 2, false, _ => true).Next != null)
    throw new InvalidDataException("A goal that failed to play allowed its celebration to start.");
match.Reset();
match.Observe(awaitingGoal, 0, false, _ => true);
match.ObserveAfterGoalDetails(confirmedGoalAndCelebration, 5.1, false, _ => true);
if (match.Observe(confirmedGoalAndCelebration, 5.2, false, _ => true).Next != null)
    throw new InvalidDataException("A celebration without timely confirmation did not expire.");
Console.WriteLine("Goal celebration: verified ordering and expiry.");

var goalContextCases = new[]
{
    (500, 0, 0, 1, 0, CommentaryScene.EarlyGoalContext, (string)null),
    (3500, 0, 1, 1, 1, CommentaryScene.EarlyEqualiser, (string)null),
    (5000, 0, 1, 1, 1, CommentaryScene.MidFirstHalfEqualiser, (string)null),
    (9000, 0, 0, 1, 0, CommentaryScene.FirstHalfGoalContext, (string)null),
    (10000, 0, 1, 1, 1, CommentaryScene.FirstHalfEqualiser, (string)null),
    (13000, 1, 0, 1, 1, CommentaryScene.SecondHalfEqualiser, (string)null),
    (13000, 0, 0, 1, 0, CommentaryScene.SecondHalfGoalContext, (string)null),
    (13000, 2, 0, 2, 1, CommentaryScene.GoalPullsOneBack, (string)null),
    (19000, 1, 1, 1, 2, CommentaryScene.GoAheadGoal, "goaheadgoal/late"),
    (19000, 1, 0, 2, 0, CommentaryScene.LateGameOutOfReach, (string)null),
    (19000, 0, 0, 1, 0, CommentaryScene.LateGoalContext, (string)null),
    (19000, 1, 0, 1, 1, CommentaryScene.LateEqualiser, (string)null),
    (14000, 2, 0, 3, 0, CommentaryScene.AddingInsultToInjury, (string)null),
};
foreach (var (clock, oldHome, oldAway, home, away, expected, position) in goalContextCases)
{
    match.Reset();
    var before = new MatchSnapshot(clock - 1, oldHome, oldAway, MatchMode.Highlights, Array.Empty<MatchSignal>());
    var scored = new MatchSnapshot(clock, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, "EventGoalScored") });
    match.Observe(before, 0, false, _ => true);
    var cue = match.ObserveAfterGoalDetails(scored, 0.5, false, _ => true).Next;
    var expectedPosition = expected is CommentaryScene.EarlyEqualiser or CommentaryScene.MidFirstHalfEqualiser or
        CommentaryScene.FirstHalfEqualiser or CommentaryScene.SecondHalfEqualiser or CommentaryScene.GoAheadGoal or
        CommentaryScene.LateEqualiser ? position ?? RecordingCatalog.DefaultPosition(expected) : null;
    if (cue?.Scene != CommentaryScene.Goal || cue.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Incorrect single announcement for {oldHome}:{oldAway} to {home}:{away}.");
    match.MarkPlaybackStarted(cue, 0.5);
    if (match.Observe(scored, 6.5, false, _ => true).Next != null)
        throw new InvalidDataException("A confirmed goal was followed by a second announcement.");
}
match.Reset();
var firstContextGoal = new MatchSnapshot(1000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventGoalScored") });
var quickEqualiserGoal = new MatchSnapshot(2250, 1, 1, MatchMode.Highlights,
    new[] { new MatchSignal(2, 2250, "EventGoalScored") });
match.ObserveAfterGoalDetails(firstContextGoal, 0, false, _ => true);
if (match.Observe(firstContextGoal, 6, false, _ => true).Next != null ||
    match.ObserveAfterGoalDetails(quickEqualiserGoal, 7, false, _ => true).Next?.AudioPosition != "quickequaliser" ||
    match.Observe(quickEqualiserGoal, 13, false, _ => true).Next != null)
    throw new InvalidDataException("An equaliser within the reference interval was not recognised.");
match.Reset();
match.ObserveAfterGoalDetails(firstContextGoal, 0, false, _ => true);
if (match.Observe(firstContextGoal, 6, true, _ => true).Next != null ||
    match.Observe(firstContextGoal, 7, false, _ => true).Next != null)
    throw new InvalidDataException("Score context competed with a goal announcement still playing.");
match.Reset();
match.ObserveAfterGoalDetails(firstContextGoal, 0, false, _ => true);
var withdrawn = new MatchSnapshot(1001, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1001, "EventGoalDisallowed") });
if (match.Observe(withdrawn, 7, false, _ => true).Next?.Scene != CommentaryScene.DisallowedGoal ||
    match.Observe(withdrawn, 8, false, _ => true).Next != null)
    throw new InvalidDataException("A cancelled goal left behind a score context announcement.");

var firstHalfLead = new MatchSnapshot(9000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 9000, "EventGoalScored") });
foreach (var (clock, elapsed) in new[] { (12000, 6.0), (10000, 100.0) })
{
    match.Reset();
    match.ObserveAfterGoalDetails(firstHalfLead, 0, false, _ => true);
    var quietView = new MatchSnapshot(10000, 1, 0, MatchMode.Idle, Array.Empty<MatchSignal>());
    match.Observe(quietView, 1, false, _ => true);
    var resumed = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
    if (match.Observe(resumed, elapsed, false, _ => true).Next?.Scene == CommentaryScene.FirstHalfGoalContext)
        throw new InvalidDataException("A stale first-half score description was played after its time or half had passed.");
}
match.Reset();
match.ObserveAfterGoalDetails(firstContextGoal, 0, false, _ => true);
var saveAfterGoal = new MatchSnapshot(1100, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 1100, "EventGoodSaveHeld") });
match.Observe(saveAfterGoal, 5, false, _ => true);
match.Observe(saveAfterGoal, 6, true, _ => true);
if (match.Observe(withdrawn, 6.5, false, _ => true).Next?.Scene != CommentaryScene.DisallowedGoal ||
    match.Observe(withdrawn, 7, false, _ => true).Next != null)
    throw new InvalidDataException("A cancelled goal left its already queued score description playable.");
Console.WriteLine("Goal context: verified a single confirmed announcement and no delayed follow-up.");
match.Reset();
match.Observe(new MatchSnapshot(3999, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true);
var equalisingGoal = new MatchSnapshot(4000, 1, 1, MatchMode.Highlights,
    new[] { new MatchSignal(1, 4000, "EventGoalScored") });
var preferredGoal = match.ObserveAfterGoalDetails(equalisingGoal, 0.5, false, _ => true).Next;
if (preferredGoal?.AudioPosition != "midfirsthalfequaliser")
    throw new InvalidDataException("The available equaliser line did not replace a generic goal.");
match.MarkPlaybackFailed(false);
var fallbackGoal = match.Observe(equalisingGoal, 0.8, false, _ => true).Next;
if (fallbackGoal?.Scene != CommentaryScene.Goal || fallbackGoal.AudioPosition != null)
    throw new InvalidDataException("A failed equaliser recording prevented the generic goal.");
match.MarkPlaybackStarted(fallbackGoal, 0.8);
if (match.Observe(equalisingGoal, 6.5, false, _ => true).Next != null)
    throw new InvalidDataException("The successful fallback was followed by a second line for the same goal.");

foreach (var (code, gap, goalScene) in new[]
{
    ("EventShotVolleyRightFoot", 12, CommentaryScene.VolleyGoal),
    ("EventShotHalfVolley", 13, CommentaryScene.Goal),
})
{
    match.Reset();
    var originalShot = new MatchSnapshot(700, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 700, code) });
    var result = new MatchSnapshot(700 + gap, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 700 + gap, "EventGoalScored") });
    if (match.Observe(originalShot, 0, false, _ => true).Next != null ||
        match.ObserveAfterGoalDetails(result, 1, false, _ => true).Next?.Scene != goalScene)
        throw new InvalidDataException("The volley and its confirmation were not mapped with the reference window.");
    var replayFrame = new MatchSnapshot(result.Clock, 1, 0, MatchMode.Replay, result.Signals);
    var replayScene = goalScene == CommentaryScene.VolleyGoal ? CommentaryScene.VolleyGoalReplay : CommentaryScene.EarlyGoalReplay;
    if (match.Observe(replayFrame, 2, false, _ => true).Next?.Scene != replayScene)
        throw new InvalidDataException("The volley replay did not use the recording that matches the finish.");
}

var missedShots = new[]
{
    ("EventShotJustOver", 8, CommentaryScene.ShotMissSequence, "shotmisssequence/close"),
    ("EventShotWellWide", 8, CommentaryScene.ShotMissSequence, "shotmisssequence/normal"),
    ("EventIntoSideNetting", 8, CommentaryScene.ShotMissSequence, "shotmisssequence/side-netting"),
    ("EventShotJustOver", 9, CommentaryScene.ShotJustOver, (string)null),
    ("EventShotJustWide", 9, CommentaryScene.ShotJustWide, (string)null),
    ("EventShotWellWide", 9, CommentaryScene.WaywardShot, (string)null),
    ("EventIntoSideNetting", 9, CommentaryScene.SideNetting, (string)null),
    ("EventClearedOffLine", 8, CommentaryScene.GoalLineClearance, (string)null),
    ("EventBlockShot", 8, CommentaryScene.ShotBlockedSequence, (string)null),
    ("EventBlockShot", 9, CommentaryScene.BlockedShot, (string)null),
    ("EventGoalkeeperParry", 8, CommentaryScene.ParriedSave, (string)null),
    ("EventGreatSaveTippedWide", 8, CommentaryScene.TippedSave, (string)null),
    ("EventGreatSaveTippedWide", 9, CommentaryScene.GreatSave, (string)null),
};
foreach (var (code, gap, scene, position) in missedShots)
{
    match.Reset();
    var shotClock = 800;
    var outcomeClock = shotClock + gap;
    match.Observe(new MatchSnapshot(shotClock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, shotClock, "EventDefaultShot") }), 0, false, _ => true);
    var outcome = match.Observe(new MatchSnapshot(outcomeClock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, outcomeClock, code) }), 0.5, false, _ => true).Next;
    if (outcome?.Scene != scene || outcome.AudioPosition != position)
        throw new InvalidDataException($"Expected {code} to select {scene} and position {position}.");
}
Console.WriteLine("Shot misses: verified the eight-slice window, close and normal reactions, and goal-line clearance.");

match.Reset();
match.Observe(new MatchSnapshot(6521, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 6521, "EventShotBanana") }), 0, false, _ => true);
var curlingShotOver = match.Observe(new MatchSnapshot(6527, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 6527, "EventShotOver") }), 0.5, false,
    cue => cue.Scene == CommentaryScene.ShotMissSequence).Next;
if (curlingShotOver?.Scene != CommentaryScene.ShotMissSequence ||
    curlingShotOver.AudioPosition != "shotmisssequence/high")
    throw new InvalidDataException("A curling shot over the bar did not use the available miss recording.");

foreach (var resultFirst in new[] { false, true })
{
    var afterSave = new MatchCommentary();
    var warning = new MatchSignal(resultFirst ? 3 : 2, 1573, "EventPromisingPosition");
    var save = new MatchSignal(resultFirst ? 2 : 3, 1573, "EventGoalkeeperTippedWide");
    var sameMove = new MatchSnapshot(1573, 0, 0, MatchMode.Highlights,
        resultFirst ? new[] { save, warning } : new[] { warning, save });
    if (afterSave.Observe(sameMove, 0, false, _ => true).Next?.Scene != CommentaryScene.TippedSave ||
        afterSave.Observe(sameMove, 3, false, _ => true).Next != null ||
        afterSave.Observe(new MatchSnapshot(1590, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(4, 1590, "EventPromisingPosition") }), 4, false, _ => true).Next?.Scene !=
        CommentaryScene.DangerousAttack)
        throw new InvalidDataException("A save must suppress its own buildup warning without suppressing the next attack.");
}

var waitingAttack = new MatchCommentary();
var finishedAttack = new MatchSnapshot(1573, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 1560, "EventPromisingPosition"),
    new MatchSignal(2, 1573, "EventGoalkeeperTippedWide"),
});
if (waitingAttack.Observe(finishedAttack, 0, false, _ => true).Next?.Scene != CommentaryScene.TippedSave ||
    waitingAttack.Observe(finishedAttack, 1, false, _ => true).Next != null)
    throw new InvalidDataException("An attack warning still waiting when the save arrives must not play afterward.");

match.Reset();
match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 14000, "EventPlayerInjuredForcedOff", team: "Home") }), 0, false, _ => true);
if (match.Observe(new MatchSnapshot(14010, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 14010, "EventReplacingInjuredPlayer", team: "Home") }), 1, false, _ => true)
        .Next?.Scene != CommentaryScene.InjurySubstitution ||
    match.Observe(new MatchSnapshot(14011, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 14011, "EventSubstitution", team: "Home") }), 2, false, _ => true)
        .Next?.Scene != CommentaryScene.Substitution)
    throw new InvalidDataException("A confirmed injury replacement must consume the pending injury for that team.");

foreach (var gap in new[] { 0, 1 })
{
    match.Reset();
    match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 14000, "EventPlayerInjuredForcedOff", team: "Home") }), 0, false, _ => true);
    var injuryCue = match.Observe(new MatchSnapshot(14010, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 14010, "EventSubstitution", team: "Home") }), 1, false, _ => true).Next;
    if (injuryCue?.Scene != CommentaryScene.InjurySubstitution)
        throw new InvalidDataException("The injury replacement must be reported.");
    match.MarkPlaybackStarted(injuryCue, 1);
    match.SetPlaybackIntervals(0, 0, PluginConfiguration.DefaultTacticalAnalysisInterval);
    if (match.Observe(new MatchSnapshot(14010 + gap, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 14010 + gap, "EventReplacingInjuredPlayer", team: "Home") }), 2, false, _ => true)
            .Next != null)
        throw new InvalidDataException("An explicit notice must not repeat a matching injury replacement already played.");
    match.SetPlaybackIntervals(18, 25, PluginConfiguration.DefaultTacticalAnalysisInterval);
}

foreach (var (clock, home, away, code, team, expectedPosition) in new[]
{
    (21249, 0, 0, "EventGoalkeeperHeld", "Home", (string)null),
    (21250, 1, 1, "EventGoalkeeperHeld", "Home", "latesave/level"),
    (21250, 0, 1, "EventGoalkeeperTippedWide", "Home", "latesave/one-goal"),
    (21250, 2, 0, "EventGoalkeeperTippedWide", "Home", null),
    (21250, 1, 0, "EventSavesPenalty", "Away", "penaltysave/late-lead-protected"),
    (21250, 1, 0, "EventSavesPenalty", "Home", "penaltysave/late-close"),
    (21250, 0, 0, "EventSavesPenalty", "Away", "penaltysave/late-close"),
    (21250, 0, 2, "EventSavesPenalty", "Away", null),
})
{
    match.Reset();
    var saveFrame = new MatchSnapshot(clock, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, code, team: team) });
    var save = match.Observe(saveFrame, 0, false, _ => true).Next;
    if (save == null || save.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong late save recording position for {code} at {clock}, {home}:{away} ({team}).");
}
match.Reset();
var saveBesideGoal = new MatchSnapshot(21250, 1, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 21250, "EventGoalkeeperHeld", team: "Away"),
    new MatchSignal(2, 21250, "EventGoalScored", team: "Home"),
});
var candidatesBesideGoal = new List<CommentaryCue>();
match.ObserveAfterGoalDetails(saveBesideGoal, 0, false, cue =>
{
    candidatesBesideGoal.Add(cue);
    return true;
});
if (!candidatesBesideGoal.Any(cue => cue.Scene == CommentaryScene.HeldSave && cue.AudioPosition == null) ||
    candidatesBesideGoal.Any(cue => cue.AudioPosition == "latesave/one-goal"))
    throw new InvalidDataException("A save in the same incident as a goal received a late close-score recording.");
foreach (var (code, text, gap, expected) in new[]
{
    ("EventSave", "", 8, CommentaryScene.ShotSaveSequence),
    ("EventSave", "", 9, CommentaryScene.ShotSaved),
    ("EventGoodSaveNotHeld", "Not held", 9, CommentaryScene.ShotSaved),
    ("EventGoodSaveNotHeld", "Not held", 8, CommentaryScene.ShotSaveSequence),
    ("EventGreatSaveNotHeld", "", 8, CommentaryScene.GreatSave),
    ("EventGoodSaveHeld", "The goalkeeper parried the ball", 8, CommentaryScene.ParriedSave),
    ("EventGoodSaveHeld", "The goalkeeper spilled it", 8, CommentaryScene.KeeperSpill),
    ("EventGoalieSpillsBall", "", 8, CommentaryScene.KeeperSpill),
    ("EventSaveSecondAttempt", "", 9, CommentaryScene.DifficultSave),
    ("EventGoalkeeperGivesBallAway", "", 9, CommentaryScene.GoalkeeperError),
    ("EventShotDeflected", "", 9, CommentaryScene.DeflectedShot),
    ("EventMissedPenalty", "", 9, CommentaryScene.MissedChance),
})
{
    match.Reset();
    match.Observe(new MatchSnapshot(800, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 800, "EventDefaultShot") }), 0, false, _ => true);
    var outcome = new MatchSnapshot(800 + gap, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 800 + gap, code, text) });
    if (match.Observe(outcome, 0.5, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"The keeper or shot detail for {code} did not select {expected}.");
}

var replayFromGoal = new MatchSnapshot(110, 1, 0, MatchMode.Replay, goal.Signals);
match.Reset();
var queuedMove = new MatchSnapshot(105, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(33, 105, "EventPassShortForward", team: "Home") });
match.Observe(queuedMove, 0, true, _ => true);
if (match.ObserveAfterGoalDetails(goal, 0.2, false, _ => true).Next is not { Scene: CommentaryScene.Goal } ||
    match.Observe(goal, 0.6, false, _ => true).Next != null)
    throw new InvalidDataException("The pending buildup was played after the goal that ended the move.");
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
if (match.Observe(replayFromGoal, 1, true, _ => true).Next?.Scene != CommentaryScene.EarlyGoalReplay)
    throw new InvalidDataException("A recent goal replay did not select replay-specific audio.");
picked = match.Observe(replayFromGoal, 1.25, true, _ => true);
if (picked.Next != null || picked.FadeCurrent)
    throw new InvalidDataException("The same replay was restarted or faded while still showing.");
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
if (match.Observe(replayFromGoal, 1, true, _ => true).Next?.Scene != CommentaryScene.EarlyGoalReplay)
    throw new InvalidDataException("The replay replacement was not offered.");
match.MarkPlaybackFailed(stillPlaying: true);
if (!match.Observe(replayFromGoal, 1.25, true, _ => true).FadeCurrent)
    throw new InvalidDataException("A failed replay replacement protected the earlier live clip from fading.");
foreach (var (clock, beforeHome, beforeAway, home, away, expected, expectedPosition) in new[]
{
    (6000, 0, 1, 1, 1, CommentaryScene.EqualiserGoalReplay, (string)null),
    (21250, 0, 2, 1, 2, CommentaryScene.LateComebackGoalReplay, null),
    (21250, 2, 0, 3, 0, CommentaryScene.LateComfortableGoalReplay, null),
    (21250, 1, 0, 2, 0, CommentaryScene.LateTwoGoalLeadReplay, null),
    (21250, 0, 4, 1, 4, CommentaryScene.LateGoalReplay, null),
    (20999, 0, 0, 1, 0, CommentaryScene.GoalReplay, null),
    (21000, 0, 0, 0, 1, CommentaryScene.GoalReplay, "goalreplay/decisive/lead"),
    (21250, 1, 0, 1, 1, CommentaryScene.GoalReplay, "goalreplay/decisive/equaliser"),
})
{
    match.Reset();
    match.Observe(new MatchSnapshot(clock - 1, beforeHome, beforeAway, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true);
    match.ObserveAfterGoalDetails(new MatchSnapshot(clock, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, "EventGoalScored", team: home > beforeHome ? "Home" : "Away") }), 1, false, _ => true);
    var playedBack = new MatchSnapshot(clock, beforeHome, beforeAway, MatchMode.Replay, Array.Empty<MatchSignal>());
    var scoreReplay = match.Observe(playedBack, 2, false, _ => true).Next;
    if (scoreReplay?.Scene != expected || scoreReplay.AudioPosition != expectedPosition)
        throw new InvalidDataException($"The confirmed score transition did not select {expected} in replay.");
}
var replayKinds = new[]
{
    ("EventOwnGoal", CommentaryScene.OwnGoalReplay),
    ("EventHeaderDistanceGoal", CommentaryScene.HeaderGoalReplay),
    ("EventShotDistanceGoal", CommentaryScene.LongRangeGoalReplay),
    ("EventCounterAttackGoal", CommentaryScene.CounterAttackGoalReplay),
    ("EventGreatSoloGoal", CommentaryScene.SoloRunGoalReplay),
};
foreach (var (code, expected) in replayKinds)
{
    match.Reset();
    var scoreSignal = new[] { new MatchSignal(1, 110, code) };
    match.Observe(new MatchSnapshot(110, 1, 0, MatchMode.Highlights, scoreSignal), 0, false, _ => true);
    var replayFrame = new MatchSnapshot(110, 1, 0, MatchMode.Replay, scoreSignal);
    if (match.Observe(replayFrame, 1, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected the replay of {code} to use {expected}.");
    var continuing = match.Observe(replayFrame, 1.25, true, _ => true);
    if (continuing.Next != null || continuing.FadeCurrent)
        throw new InvalidDataException("A specialised replay was stopped or played twice while still showing.");
}
foreach (var (delivery, direct, gap, intervening, late, priorAwayGoals, expectedPosition) in new[]
{
    ("EventTakeCorner", false, 24, (string)null, false, 0, "goalreplay/corner"),
    ("EventTakeCorner", false, 25, null, false, 0, null),
    ("EventTakeCorner", false, 20, "EventPassShortForward", false, 0, null),
    ("EventShortFreeKick", false, 20, null, false, 0, "goalreplay/freekick"),
    ("EventShotFreeKick", true, 20, null, false, 0, "goalreplay/direct-freekick"),
    ("EventShotFreeKick", true, 20, "EventGoalkeeperParry", false, 0, "goalreplay/freekick"),
    ("EventShotFreeKick", true, 20, "EventBlockShot", false, 0, "goalreplay/freekick"),
    ("EventTakeCorner", false, 20, "EventGoalkeeperHeld", false, 0, null),
    ("EventTakeCorner", false, 20, null, true, 0, "goalreplay/late-set-piece/corner-lead"),
    ("EventTakeCorner", false, 20, null, true, 1, "goalreplay/late-set-piece/corner-equaliser"),
    ("EventShortFreeKick", false, 20, null, true, 0, "goalreplay/late-set-piece/freekick-lead"),
    ("EventShortFreeKick", false, 20, null, true, 1, "goalreplay/late-set-piece/freekick-equaliser"),
    ("EventShotFreeKick", true, 20, null, true, 0, "goalreplay/late-set-piece/direct-freekick-lead"),
    ("EventShotFreeKick", true, 20, null, true, 1, "goalreplay/late-set-piece/direct-freekick-equaliser"),
})
{
    match.Reset();
    var kickClock = late ? 21000 : 13000;
    match.Observe(new MatchSnapshot(kickClock, 0, priorAwayGoals, MatchMode.Highlights,
        new[] { new MatchSignal(1, kickClock, delivery, team: "Home", nativeFreeKickTaken: direct) }), 0, false, _ => true);
    if (intervening != null)
        match.Observe(new MatchSnapshot(kickClock + 2, 0, priorAwayGoals, MatchMode.Highlights,
            new[] { new MatchSignal(2, kickClock + 2, intervening, team: "Away") }), 1, false, _ => true);
    var scoreClock = kickClock + gap;
    match.ObserveAfterGoalDetails(new MatchSnapshot(scoreClock, 1, priorAwayGoals, MatchMode.Highlights,
        new[] { new MatchSignal(3, scoreClock, "EventGoalScored", team: "Home") }), 2, false, _ => true);
    var setPieceReplay = match.Observe(new MatchSnapshot(scoreClock, 1, priorAwayGoals, MatchMode.Replay, Array.Empty<MatchSignal>()),
        3, false, _ => true).Next;
    if (setPieceReplay?.Scene != CommentaryScene.GoalReplay || setPieceReplay.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong replay recording position for {delivery}, gap {gap}, intervening {intervening}.");
}
const string cornerEqualiserPosition = "goalreplay/late-set-piece/corner-equaliser";
var replayGaps = new MissingAudio();
var dedicatedReplay = new MatchCommentary(reportMissing: cue => replayGaps.Record("replay-voice", cue),
    reportDedicatedMissing: (cue, fallback) => replayGaps.Record("replay-voice", cue, fallback));
var replayCatalog = new RecordingCatalog(new Random(7), shareStarterRecordings: true);
var replayClip = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
replayCatalog.Add(CommentaryScene.GoalReplay, "standard-replay.wav", replayClip);
CommentaryCue PlayCornerEqualiser()
{
    dedicatedReplay.Reset();
    dedicatedReplay.Observe(new MatchSnapshot(21000, 0, 1, MatchMode.Highlights,
        new[] { new MatchSignal(1, 21000, "EventTakeCorner", team: "Home") }), 0, false, replayCatalog.HasRecording);
    dedicatedReplay.ObserveAfterGoalDetails(new MatchSnapshot(21020, 1, 1, MatchMode.Highlights,
        new[] { new MatchSignal(2, 21020, "EventGoalScored", team: "Home") }), 2, false, replayCatalog.HasRecording);
    return dedicatedReplay.Observe(new MatchSnapshot(21020, 1, 1, MatchMode.Replay, Array.Empty<MatchSignal>()),
        3, false, replayCatalog.HasRecording).Next;
}
var genericCornerReplay = PlayCornerEqualiser();
if (genericCornerReplay?.AudioPosition != cornerEqualiserPosition ||
    !replayCatalog.HasRecording(genericCornerReplay) || !replayGaps.Entries.Any(item => item.Position == cornerEqualiserPosition))
    throw new InvalidDataException("A generic goal replay must play and still register the missing corner equaliser line.");
PlayCornerEqualiser();
if (replayGaps.Entries.Single(item => item.Position == cornerEqualiserPosition) is not { Encounters: 2, HasFallback: true } ||
    replayGaps.Next("replay-voice") is { HasFallback: true })
    throw new InvalidDataException("Repeated corner equaliser replays must update one dedicated gap.");
replayCatalog.Add(CommentaryScene.GoalReplay, "dedicated-replay.wav", replayClip, cornerEqualiserPosition);
if (!replayCatalog.References(PlayCornerEqualiser(), cornerEqualiserPosition, "dedicated-replay.wav") ||
    replayGaps.Entries.Single(item => item.Position == cornerEqualiserPosition).Encounters != 2)
    throw new InvalidDataException("The dedicated replay must take precedence once its recording is available.");
var cornerEqualiserFacts = AdaptiveSceneDescription.Describe(CommentaryScene.GoalReplay, cornerEqualiserPosition);
if (!new[] { "尾声", "角球", "扳平" }.All(cornerEqualiserFacts.Contains))
    throw new InvalidDataException("The corner equaliser description must name the match period, set piece and outcome.");

dedicatedReplay.Reset();
dedicatedReplay.Observe(new MatchSnapshot(110, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 110, "EventHeaderDistanceGoal") }), 0, false, replayCatalog.HasRecording);
var genericHeader = dedicatedReplay.Observe(new MatchSnapshot(110, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>()),
    1, false, replayCatalog.HasRecording).Next;
if (genericHeader?.Scene != CommentaryScene.HeaderGoalReplay ||
    !replayGaps.Entries.Any(item => item.Position == "headergoalreplay" && item.HasFallback))
    throw new InvalidDataException("A distinct default scene must also fill an exact gap after using a shared recording.");

var finishCatalog = new RecordingCatalog(new Random(7), shareStarterRecordings: true);
finishCatalog.Add(CommentaryScene.Goal, "neutral.wav", replayClip);
finishCatalog.Add(CommentaryScene.ShotGoalSequence, "shot.wav", replayClip);
CommentaryCue Finish(string code, MatchMode mode)
{
    match.Reset();
    match.Observe(new MatchSnapshot(6000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 6000, code) }), 0, false, finishCatalog.HasRecording);
    return match.ObserveAfterGoalDetails(new MatchSnapshot(6003, 1, 0, mode, new[] {
        new MatchSignal(2, 6000, "EventSilentHalfChance"),
        new MatchSignal(3, 6003, "EventGoalScored") }), 0.5, false, finishCatalog.HasRecording).Next;
}
if (finishCatalog.Select(Finish("EventShotHeader", MatchMode.Highlights))?.Name != "neutral.wav" ||
    finishCatalog.Select(Finish("EventShotHopeRightFoot", MatchMode.Highlights))?.Name != "shot.wav")
    throw new InvalidDataException("Missing dedicated finishes must use neutral clips.");
finishCatalog.Add(CommentaryScene.HeaderGoal, "header.wav", replayClip);
finishCatalog.Add(CommentaryScene.ShotGoalSequence, "foot.wav", replayClip, "shotgoalsequence/foot");
foreach (var (code, expected) in new[] { ("EventShotHopeRightFoot", "foot.wav"),
    ("EventDefaultShot", "shot.wav"), ("EventShotFromAngleHeader", "header.wav") })
{
    var cue = Finish(code, MatchMode.Highlights);
    if (finishCatalog.Select(cue)?.Name != expected)
        throw new InvalidDataException($"Wrong recording for {code}.");
}
var boundaryHeader = Finish("EventShotHeader", MatchMode.Idle);
if (boundaryHeader?.Scene != CommentaryScene.HeaderGoal)
    throw new InvalidDataException($"The final header must survive highlight closure: {boundaryHeader?.Scene}.");
finishCatalog.Add(CommentaryScene.HeaderGoalReplay, "repeat-header.wav", replayClip);
foreach (var heard in new[] { false, true })
{
    var live = Finish("EventShotHeader", MatchMode.Highlights);
    if (heard) match.MarkPlaybackStarted(live, 0.6, finishCatalog.Reserve(live));
    var headerReplay = match.Observe(new MatchSnapshot(6003, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>()),
        1, false, finishCatalog.HasRecording).Next;
    if (heard ? headerReplay != null : headerReplay == null || finishCatalog.Select(headerReplay)?.Name != "repeat-header.wav")
        throw new InvalidDataException($"Incorrect replay for a header with live playback={heard}.");
}
var closingCatalog = new RecordingCatalog(new Random(7), shareStarterRecordings: true);
closingCatalog.Add(CommentaryScene.FullTimeLevel, "draw.wav", replayClip);
dedicatedReplay.Reset();
var genericClosing = dedicatedReplay.Observe(new MatchSnapshot(22600, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 22600, "EventFinalWhistle") }, "ChampionsLeague"), 1, false, closingCatalog.HasRecording).Next;
if (genericClosing?.Scene != CommentaryScene.FullTimeLevel ||
    !replayGaps.Entries.Any(item => item.Position == "fulltimechampionsleaguelevel" && item.HasFallback) ||
    !new[] { "欧洲冠军联赛", "平局", "道别" }.All(AdaptiveSceneDescription.Describe(
        CommentaryScene.FullTimeChampionsLeagueLevel, "fulltimechampionsleaguelevel").Contains))
    throw new InvalidDataException("A generic closing must leave a dedicated combined result and signoff gap.");

foreach (var (marker, clock, expected) in new[]
{
    ("EventHatTrick", 13000, CommentaryScene.HatTrickReplay),
    ("EventHatTrick", 21250, CommentaryScene.HatTrickReplay),
    ("EventWinningGoal", 21250, CommentaryScene.WinningGoalReplay),
    ("EventWinningGoal", 13000, CommentaryScene.GoalReplay),
    ("EventTwoGoalsInXMinutesForTeam", 13000, CommentaryScene.QuickGoalsReplay),
    ("EventPlayerSecondGoal", 13000, CommentaryScene.SecondGoalReplay),
    ("EventFirstEverGoalForClub", 13000, CommentaryScene.FirstGoalForClubReplay),
    ("EventFirstEverGoalForClub", 21250, CommentaryScene.FirstGoalForClubReplay),
    ("EventLandmarkGoalForClubSeason", 13000, CommentaryScene.LandmarkGoalReplay),
    ("EventLandmarkGoalForClubSeason", 21250, CommentaryScene.LandmarkGoalReplay),
    ("EventGreatTeamGoal", 13000, CommentaryScene.GreatTeamGoalReplay),
    ("EventGreatAssist", 13000, CommentaryScene.GreatAssistReplay),
    ("EventGreatMove", 13000, CommentaryScene.GreatMoveReplay),
})
{
    match.Reset();
    var scoringEvent = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, marker), new MatchSignal(2, clock, "EventGoalScored") });
    match.ObserveAfterGoalDetails(scoringEvent, 0, false, _ => true);
    var milestoneReplay = new MatchSnapshot(clock, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
    if (match.Observe(milestoneReplay, 1, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Replay marker {marker} did not select {expected}.");
}
foreach (var (woodwork, gap, opponentPass, marker, expectedScene, expectedPosition) in new[]
{
    ("EventShotHitsBar", 12, false, "", CommentaryScene.GoalReplay, "goalreplay/woodwork/bar"),
    ("EventShotHitsPost", 12, false, "", CommentaryScene.GoalReplay, "goalreplay/woodwork/post"),
    ("EventShotHitsPost", 13, false, "", CommentaryScene.GoalReplay, (string)null),
    ("EventShotHitsPost", 12, true, "", CommentaryScene.GoalReplay, null),
    ("EventShotHitsPost", 12, false, "EventHatTrick", CommentaryScene.HatTrickReplay, "goalreplay/combinations/hattrick-post"),
    ("EventShotHitsPost", 12, false, "EventLandmarkGoalForClubSeason", CommentaryScene.LandmarkGoalReplay, "goalreplay/combinations/landmark-post"),
})
{
    const int clock = 13000;
    match.Reset();
    match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, woodwork, team: "Home") }), 0, false, _ => true);
    if (opponentPass)
        match.Observe(new MatchSnapshot(clock + 1, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, clock + 1, "EventPassShortForward", team: "Away") }), 1, false, _ => true);
    var finish = new MatchSignal(3, clock + gap, "EventGoalScored", team: "Home");
    var signals = marker.Length == 0 ? new[] { finish } : new[] { finish, new MatchSignal(4, clock + gap, marker) };
    match.ObserveAfterGoalDetails(new MatchSnapshot(clock + gap, 1, 0, MatchMode.Highlights, signals), 2, false, _ => true);
    var reboundReplay = match.Observe(new MatchSnapshot(clock + gap, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>()),
        3, false, _ => true).Next;
    if (reboundReplay?.Scene != expectedScene || reboundReplay.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong woodwork replay for {woodwork}, gap {gap}, milestone {marker}.");
}
foreach (var (leadIn, goalCode, marker, beforeAway, clock, expectedPosition) in new[]
{
    ("EventShotVolleyRightFoot", "EventGoalScored", "EventHatTrick", 0, 13000, "goalreplay/combinations/hattrick-volley"),
    ("EventDefaultShot", "EventShotDistanceGoal", "EventLandmarkGoalForClubSeason", 0, 13000, "goalreplay/combinations/landmark-long-range"),
    ("EventShotHitsBar", "EventGoalScored", "", 4, 21300, "goalreplay/woodwork/bar/late"),
    ("EventShotHitsPost", "EventGoalScored", "", 4, 21300, "goalreplay/woodwork/post/late"),
    ("EventShotHitsBar", "EventGoalScored", "", 0, 21300, "goalreplay/decisive/lead"),
})
{
    match.Reset();
    match.Observe(new MatchSnapshot(clock - 5, 0, beforeAway, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock - 5, leadIn, team: "Home") }), 0, false, _ => true);
    var finish = new MatchSignal(2, clock, goalCode, team: "Home");
    var signals = marker.Length == 0 ? new[] { finish } : new[] { finish, new MatchSignal(3, clock, marker) };
    match.ObserveAfterGoalDetails(new MatchSnapshot(clock, 1, beforeAway, MatchMode.Highlights, signals), 1, false, _ => true);
    var combinedReplay = match.Observe(new MatchSnapshot(clock, 1, beforeAway, MatchMode.Replay, Array.Empty<MatchSignal>()),
        2, false, _ => true).Next;
    if (combinedReplay?.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong combined replay position for {leadIn}, goal {goalCode}, marker {marker}.");
}
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
var unrelatedReplay = new MatchSnapshot(10, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
if (match.Observe(unrelatedReplay, 1, false, _ => true).Next != null)
    throw new InvalidDataException("An unrelated replay was announced as a goal replay.");
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
if (match.Observe(replayFromGoal, 45, false, _ => true).Next != null)
    throw new InvalidDataException("An old goal was picked again for replay.");
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
match.Observe(new MatchSnapshot(113, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(31, 113, "EventGoalDisallowed") }), 0.5, true, _ => true);
if (match.Observe(replayFromGoal, 1, false, _ => true).Next != null)
    throw new InvalidDataException("A disallowed goal was presented as an ordinary goal replay.");

var earlyIllegalGoal = new MatchSnapshot(1100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1100, "EventIllegalGoalScored") });
var immediateDisallowance = new MatchSnapshot(1101, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1101, "EventGoalDisallowed") });
match.Reset();
if (match.Observe(earlyIllegalGoal, 0, false, _ => true).Next != null ||
    match.Observe(earlyIllegalGoal, 4.49, false, _ => true).Next != null ||
    match.Observe(earlyIllegalGoal, 4.5, false, _ => true).Next?.Scene != CommentaryScene.IllegalGoal)
    throw new InvalidDataException("The illegal-goal fallback did not wait for a review signal.");
match.Reset();
match.Observe(earlyIllegalGoal, 0, false, _ => true);
if (match.Observe(immediateDisallowance, 1, false, _ => true).Next != null ||
    match.Observe(immediateDisallowance, 6.49, false, _ => true).Next != null ||
    match.Observe(immediateDisallowance, 6.5, false, _ => true).Next?.Scene != CommentaryScene.DisallowedGoal)
    throw new InvalidDataException("The immediate combined disallowance did not wait for an official decision.");
match.Reset();
match.Observe(earlyIllegalGoal, 0, false, _ => true);
match.Observe(immediateDisallowance, 1, false, _ => true);
var subsequentFlag = new MatchSnapshot(1102, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 1102, "EventAssistantRefRaisesFlagForOffside") });
if (match.Observe(subsequentFlag, 2, false, _ => true).Next?.Scene != CommentaryScene.OffsideFlag ||
    match.Observe(subsequentFlag, 6.5, false, _ => true).Next != null)
    throw new InvalidDataException("An official flag did not replace a deferred disallowance.");
match.Reset();
match.Observe(earlyIllegalGoal, 0, false, _ => true);
var subsequentPenaltyReview = new MatchSnapshot(1102, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 1102, "EventVarPreDecisionWasFoulInTheBox") });
if (match.Observe(subsequentPenaltyReview, 1, false, _ => true).Next?.Scene != CommentaryScene.VarPenaltyReview ||
    match.Observe(subsequentPenaltyReview, 4.5, false, _ => true).Next != null)
    throw new InvalidDataException("An open penalty review let the earlier illegal-goal fallback play.");
match.Reset();
match.Observe(earlyIllegalGoal, 0, false, _ => true);
match.Observe(immediateDisallowance, 1, false, _ => true);
match.Observe(new MatchSnapshot(1103, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>()), 2, false, _ => true);
if (match.Observe(new MatchSnapshot(1140, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 7, false, _ => true).Next != null)
    throw new InvalidDataException("An earlier deferred disallowance was played after a highlight boundary.");

match.Reset();
var review = new MatchSnapshot(111, 1, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(29, 110, "EventGoalScored"),
    new MatchSignal(30, 111, "EventVarPreDecisionWasItAGoal"),
});
if (match.Observe(review, 0, false, _ => true).Next?.Scene != CommentaryScene.VarPreReview)
    throw new InvalidDataException("An open video review did not play the review-specific audio.");
picked = match.Observe(replayFromGoal, 1, true, _ => true);
if (picked.Next != null || picked.FadeCurrent)
    throw new InvalidDataException("An open video review did not hold the ordinary goal and replay.");
var overturned = new MatchSnapshot(116, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(32, 116, "EventVarResultRefIsNotGoalOffside") });
if (match.Observe(overturned, 2, false, _ => true).Next?.Scene != CommentaryScene.VarGoalOverturnedOffside ||
    match.Observe(replayFromGoal, 3, false, _ => true).Next?.Scene != CommentaryScene.OffsideReplay)
    throw new InvalidDataException("The offside verdict did not replace the provisional goal.");
match.Reset();
var reasonToReplace = match.Observe(review, 0, false, _ => true).Next;
match.MarkPlaybackStarted(reasonToReplace, 0);
var videoConfirmed = new MatchSnapshot(116, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(32, 116, "EventVarResultRefIsGoal") });
var namedReview = new MatchSnapshot(review.Clock, review.HomeGoals, review.AwayGoals, review.Mode, review.Signals.Select(s => s.Code == "EventGoalScored" ? new MatchSignal(s.Index, s.Clock, s.Code, team: "Home", playerText: "前锋") : s).ToArray());
var confirmedResearch = 0;
var reviewedMatch = new MatchCommentary(reportConfirmedGoal: (_, _) => confirmedResearch++);
reviewedMatch.Observe(new MatchSnapshot(85, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), -1, false, _ => false);
reviewedMatch.Observe(namedReview, 0, false, _ => false);
reviewedMatch.Observe(overturned, 1, false, _ => false);
if (confirmedResearch != 0) throw new InvalidDataException("An overturned goal requested research.");
reviewedMatch.Reset();
reviewedMatch.Observe(new MatchSnapshot(85, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), -1, false, _ => false);
reviewedMatch.Observe(namedReview, 0, false, _ => false);
reviewedMatch.Observe(videoConfirmed, 1, false, _ => false);
reviewedMatch.Observe(videoConfirmed, 2, false, _ => false);
if (confirmedResearch != 1) throw new InvalidDataException("A verified VAR goal without a recording did not register exactly once.");
if (match.Observe(videoConfirmed, 1, true, _ => true).Next?.Scene != CommentaryScene.VarGoalConfirmed ||
    match.Observe(videoConfirmed, 1.5, false, _ => true).Next != null)
    throw new InvalidDataException("Video confirmation did not replace its queued review or generated a duplicate goal.");
if (match.Observe(replayFromGoal, 2, false, _ => true).Next?.Scene != CommentaryScene.VarGoalReplay)
    throw new InvalidDataException("The replay of a reviewed goal did not get the review-specific recording.");

match.Reset();
match.Observe(review, 0, false, _ => true);
var heardReviewVerdict = match.Observe(videoConfirmed, 1, false, _ => true).Next;
if (heardReviewVerdict?.Scene != CommentaryScene.VarGoalConfirmed)
    throw new InvalidDataException("The reviewed goal must have an audible confirmation for this example.");
match.MarkPlaybackStarted(heardReviewVerdict, 1);
if (match.Observe(replayFromGoal, 2, false, _ => true).Next != null)
    throw new InvalidDataException("The replay cannot repeat an already heard goal confirmation without a new fact.");
match.Reset();
var reviewBeforeAction = new MatchSnapshot(100, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(40, 100, "EventVarPreDecisionWasItOffside") });
var verdictBeforeAction = new MatchSnapshot(101, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(41, 101, "EventVarResultRefIsGoal") });
var delayedGoal = new MatchSnapshot(102, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(42, 100, "EventGoalScored") });
match.Observe(reviewBeforeAction, 0, false, _ => true);
if (match.Observe(verdictBeforeAction, 1, false, _ => true).Next?.Scene != CommentaryScene.VarGoalConfirmed ||
    match.Observe(delayedGoal, 2, false, _ => true).Next != null)
    throw new InvalidDataException("A confirmed goal was announced again when its action arrived late.");
match.Reset();
match.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights, delayedGoal.Signals), 0, false, _ => true);
match.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights, reviewBeforeAction.Signals), 0.5, false, _ => true);
match.Observe(new MatchSnapshot(101, 0, 0, MatchMode.Highlights, verdictBeforeAction.Signals), 1, false, _ => true);
match.Observe(new MatchSnapshot(1000, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 2, false, _ => true);
if (match.ObserveAfterGoalDetails(new MatchSnapshot(1001, 2, 0, MatchMode.Highlights,
        new[] { new MatchSignal(43, 1001, "EventGoalScored") }), 3, false, _ => true).Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("A later goal was suppressed by the earlier review after a jump in the match clock.");
match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
match.Observe(review, 1, true, _ => true);
match.Observe(replayFromGoal, 1.25, true, _ => true);
if (match.Observe(replayFromGoal, 1.75, false, _ => true).Next?.Scene != CommentaryScene.PostGoalVarReview)
    throw new InvalidDataException("A queued review explanation was lost at the replay boundary.");

match.Reset();
match.ObserveAfterGoalDetails(goal, 0, false, _ => true);
var offsideReview = new MatchSnapshot(113, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(31, 113, "EventVarPreDecisionWasItOffside") });
var offsideCue = match.Observe(offsideReview, 1, false, _ => true).Next;
if (offsideCue?.Scene != CommentaryScene.PostGoalVarReview || offsideCue.AudioPosition != "varreview/offside-doubt")
    throw new InvalidDataException("An offside review following a goal did not use the offside recording.");

var varCases = new[]
{
    ("EventVarResultFoulNotInTheBox", 1001, CommentaryScene.VarReview, "varreview/penalty-not-awarded"),
    ("EventVarPreDecisionWasFoulInTheBox", 1000, CommentaryScene.VarPenaltyReview, "varreview/penalty-doubt"),
    ("EventVarPreDecisionWasFoulInTheBox", 21250, CommentaryScene.VarPenaltyReview, "varreview/penalty-doubt/late"),
    ("EventVarResultRefIsPenalty", 1000, CommentaryScene.VarPenaltyConfirmed, "varpenaltyconfirmed/immediate"),
    ("EventVarResultRefIsPenalty", 20000, CommentaryScene.VarPenaltyConfirmed, "varpenaltyconfirmed/late-immediate"),
};
foreach (var (code, clock, scene, position) in varCases)
{
    match.Reset();
    var frame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, clock, code) });
    var item = match.Observe(frame, 0, false, _ => true).Next;
    if (item?.Scene != scene || item.AudioPosition != position)
        throw new InvalidDataException($"Expected video-review event {code} to select {scene} and {position}.");
}
Console.WriteLine("Video review: verified offside doubt, consultation, and penalty decisions.");
match.Reset();
var goalLineReview = new MatchSnapshot(1100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(5, 1100, "EventHawkeyeProvesItDidNotCrossLine") });
var beforeDecision = new MatchSnapshot(1101, 0, 0, MatchMode.Replay,
    new[] { new MatchSignal(6, 1101, "EventDefaultShot") });
var lineVerdict = match.Observe(goalLineReview, 0, false, _ => true).Next;
if (lineVerdict?.AudioPosition != "goallinetechnology/sequence/no-goal")
    throw new InvalidDataException("The confirmed goal-line result must open with the verdict.");
match.MarkPlaybackStarted(lineVerdict, 0);
if (match.Observe(beforeDecision, 2.75, false, _ => true).Next != null ||
    match.Observe(goalLineReview, 7, false, _ => true).Next != null)
    throw new InvalidDataException("A confirmed goal-line result must not be followed by the same review.");


match.Reset();
var allowedOnReview = new MatchSnapshot(1100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1100, "EventVarResultRefIsGoal") });
var allowedCue = match.Observe(allowedOnReview, 0, false, _ => true).Next;
if (allowedCue?.Scene != CommentaryScene.VarGoalConfirmed)
    throw new InvalidDataException("The initial review must announce its confirmed result.");
match.MarkPlaybackStarted(allowedCue, 0);
var reversedOnReview = new MatchSnapshot(1101, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1101, "EventVarResultRefIsNotGoalOffside") });
var reversedCue = match.Observe(reversedOnReview, 0.5, false, _ => true).Next;
if (reversedCue?.Scene != CommentaryScene.VarGoalOverturnedOffside)
    throw new InvalidDataException("A revised verdict is a new fact about the same incident.");
match.MarkPlaybackStarted(reversedCue, 0.5);
var delayedOldVerdict = new MatchSnapshot(1102, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 1100, "EventVarResultRefIsGoal") });
if (match.Observe(reversedOnReview, 1, false, _ => true).Next != null ||
    match.Observe(delayedOldVerdict, 1.1, false, _ => true).Next != null)
    throw new InvalidDataException("A duplicate verdict or an older message must not replay an obsolete result.");

var refereeCases = new[]
{
    ("EventCloseOffsideCall", CommentaryScene.CloseOffside),
    ("EventAssistantRefRaisesFlagForOffside", CommentaryScene.OffsideFlag),
    ("EventRestartOffside", CommentaryScene.OffsideFlag),
    ("EventYellowCard", CommentaryScene.YellowCard),
    ("EventFoulTrip", CommentaryScene.TripFoul),
    ("EventFoulShirtTug", CommentaryScene.ShirtPullFoul),
    ("EventFoulTwoFootedTackle", CommentaryScene.TwoFootedFoul),
    ("EventFoulSlideTackle", CommentaryScene.SlidingTackleFoul),
    ("EventHandBallPastTense", CommentaryScene.HandballFoul),
    ("EventFoulFootTooHigh", CommentaryScene.HighFootFoul),
    ("EventFoulPush", CommentaryScene.PushFoul),
    ("EventFoulObstruction", CommentaryScene.ObstructionFoul),
    ("EventFoul", CommentaryScene.Foul),
};
foreach (var (code, expected) in refereeCases)
{
    match.Reset();
    var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 1000, code) });
    if (match.Observe(frame, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected referee event {code} to select {expected}.");
}
match.Reset();
var flag = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventAssistantRefRaisesFlagForOffside") });
var offsideRestart = new MatchSnapshot(1500, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1500, "EventRestartOffside") });
var laterOffsideRestart = new MatchSnapshot(1501, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 1501, "EventRestartOffside") });
match.Observe(flag, 0, false, _ => true);
if (match.Observe(offsideRestart, 1, false, _ => true).Next != null ||
    match.Observe(laterOffsideRestart, 2, false, _ => true).Next?.Scene != CommentaryScene.OffsideFlag)
    throw new InvalidDataException("The offside restart did not respect the flag's duplicate suppression window.");
Console.WriteLine("Referee calls: verified cautions, distinct foul types and offside duplicate suppression.");

foreach (var noticeFirst in new[] { false, true })
{
    match.Reset();
    var explicitCard = new MatchSignal(noticeFirst ? 2 : 1, 19039, "EventYellowCard");
    var suspensionNotice = new MatchSignal(noticeFirst ? 1 : 2, 19039, "EventPlayerBookedMissesNextMatch");
    var booking = new MatchSnapshot(19039, 0, 0, MatchMode.Highlights,
        noticeFirst ? new[] { suspensionNotice, explicitCard } : new[] { explicitCard, suspensionNotice });
    if (match.Observe(booking, 0, false, _ => true).Next?.Source != explicitCard.Code ||
        match.Observe(booking, 1, false, _ => true).Next != null)
        throw new InvalidDataException("The yellow card and its suspension notice must play only the actual booking.");
}
match.Reset();
var suspensionOnly = new MatchSnapshot(19039, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 19039, "EventPlayerBookedMissesNextMatch") });
if (match.Observe(suspensionOnly, 0, false, _ => true).Next != null)
    throw new InvalidDataException("A notice about the next match must not play a new booking.");

foreach (var (delay, expected) in new[]
         { (9.9, CommentaryScene.RefereeYellowAfterWarning), (10.0, CommentaryScene.YellowCard) })
{
    match.Reset();
    var callsOver = new MatchSnapshot(2000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 2000, "EventRefereeCallsPlayerOver") });
    var showsCard = new MatchSnapshot(2001, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(2, 2001, "EventTickingOff"),
        new MatchSignal(3, 2001, "EventYellowCard"),
    });
    match.Observe(callsOver, 0, false, _ => true);
    var card = match.Observe(showsCard, delay, false, _ => true).Next;
    if (card?.Scene != expected || card.AudioPosition != "yellowcard/early" ||
        match.Observe(showsCard, delay + 0.5, false, _ => true).Next != null)
        throw new InvalidDataException("The yellow card did not replace the warning with the right timing and recording.");
}

foreach (var (code, expected) in new[]
{
    ("EventBookedForPersistentFouling", CommentaryScene.PersistentFoulingCard),
    ("EventBookedForAbusingOfficial", CommentaryScene.DissentCard),
    ("EventPlayerDoneForDiving", CommentaryScene.SimulationCard),
    ("EventSecondYellowCardForAbusingOfficial", CommentaryScene.RedCard),
})
{
    match.Reset();
    var frame = new MatchSnapshot(4000, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 4000, code) });
    if (match.Observe(frame, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected disciplinary event {code} to select {expected}.");
}
match.Reset();
match.Observe(new MatchSnapshot(4000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 4000, "EventRefereeCallsPlayerOver") }), 0, false, _ => true);
var sendingOff = match.Observe(new MatchSnapshot(4001, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 4001, "EventSentOffForProfessionalFoul") }), 1, true, _ => true);
if (sendingOff.Next?.Scene != CommentaryScene.RefereeRedAfterWarning || sendingOff.StopCurrent ||
    sendingOff.Next.AudioPosition != "redcard/early")
    throw new InvalidDataException("The early sending-off must select a replacement without stopping the current clip before it is playable.");
if (match.Observe(new MatchSnapshot(4002, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 4002, "EventPassShortForward") }), 4.99, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(4003, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 4003, "EventPassShortForward") }), 5, false, _ => true).Next?.Scene != CommentaryScene.ForwardPass)
    throw new InvalidDataException("A sending-off did not suppress routine commentary for four seconds.");
match.Reset();
match.Observe(new MatchSnapshot(22578, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 22578, "EventSentOff") }), 0, false, _ => true);
var whistleAfterRed = new MatchSnapshot(22580, 1, 0, MatchMode.Idle,
    new[] { new MatchSignal(2, 22580, "EventFinalWhistle") });
if (match.Observe(whistleAfterRed, 1, true, _ => true).Next?.Scene != CommentaryScene.FullTimeHomeOneGoalWin ||
    match.Observe(whistleAfterRed, 5, false, _ => true).Next?.Scene != CommentaryScene.FullTimeSignoff)
    throw new InvalidDataException("The red-card window swallowed the final score or signoff.");
match.Reset();
for (var warning = 0; warning < 5; warning++)
{
    var start = warning * 11.0;
    var clock = 4000 + warning * 12;
    match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2 * warning, clock, "EventRefereeCallsPlayerOver") }), start, false, _ => true);
    var caution = new MatchSnapshot(clock + 1, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2 * warning + 1, clock + 1, "EventTickingOff") });
    var expected = warning == 3 ? CommentaryScene.RefereeCardsInPocket : CommentaryScene.RefereeVerbalWarning;
    if (match.Observe(caution, start + 1, false, _ => true).Next != null ||
        match.Observe(caution, start + 3.99, false, _ => true).Next != null ||
        match.Observe(caution, start + 4, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A verbal warning was announced early or selected the wrong warning-count line.");
}
foreach (var (mode, code) in new[] { (MatchMode.Idle, ""), (MatchMode.Highlights, "EventHalfTime") })
{
    match.Reset();
    match.Observe(new MatchSnapshot(11000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 11000, "EventRefereeCallsPlayerOver") }), 0, false, _ => true);
    match.Observe(new MatchSnapshot(11001, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 11001, "EventTickingOff") }), 1, false, _ => true);
    var transition = code.Length == 0 ? Array.Empty<MatchSignal>() : new[] { new MatchSignal(3, 11250, code) };
    match.Observe(new MatchSnapshot(11250, 0, 0, mode, transition), 2, false, _ => true);
    if (match.Observe(new MatchSnapshot(11251, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()),
            4, false, _ => true).Next != null)
        throw new InvalidDataException("A stale spoken warning survived halftime or leaving live highlights.");
}
foreach (var (clock, delay, expected) in new[]
{
    (1096, 19.99, (CommentaryScene?)CommentaryScene.OffsideReplay),
    (1097, 19.99, null),
    (1096, 20.0, null),
})
{
    match.Reset();
    match.Observe(flag, 0, false, _ => true);
    var playbackFrame = new MatchSnapshot(clock, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
    if (match.Observe(playbackFrame, delay, false, _ => true).Next?.Scene != expected ||
        match.Observe(playbackFrame, delay + 0.01, false, _ => true).Next != null)
        throw new InvalidDataException("An offside replay used the wrong time window or announced twice.");
}

var actionCases = new[]
{
    ("EventCleanThrough", CommentaryScene.OneOnOneChance),
    ("EventPlayersRaceForLongBall", CommentaryScene.LongBallChase),
    ("EventFreeKickChanceCentral", CommentaryScene.DangerousFreeKick),
    ("EventGoalkeeperClearBall", CommentaryScene.GoalkeeperClearance),
    ("EventGoalkeeperThrowPass", CommentaryScene.GoalkeeperDistribution),
    ("EventWinsBallInAirAndClears", CommentaryScene.HeadedClearance),
    ("EventPickUpFreeBall", CommentaryScene.LooseBallRecovery),
    ("EventScatterIntercept", CommentaryScene.Interception),
    ("EventCrossIt", CommentaryScene.Cross),
    ("EventLongBall", CommentaryScene.LongPass),
    ("EventGreatThroughBall", CommentaryScene.ThroughBall),
    ("EventGreatFirstTouch", CommentaryScene.GreatFirstTouch),
    ("EventLoseControlOfBall", CommentaryScene.LostControl),
    ("EventPlayerOverhitsPassWind", CommentaryScene.PoorPass),
    ("EventControlBallWithChest", CommentaryScene.ChestControl),
    ("EventLooseBallInArea", CommentaryScene.LooseBall),
    ("EventPoorGoalKick", CommentaryScene.PoorGoalKick),
    ("EventGoalieBlamesDefense", CommentaryScene.KeeperBlamesDefence),
    ("EventKeyChallenge", CommentaryScene.ImportantChallenge),
    ("EventCutsInside", CommentaryScene.CutsInside),
    ("EventGetsToTheByline", CommentaryScene.ReachesByline),
    ("EventGoRoundKeeperOutsideArea", CommentaryScene.RoundsKeeper),
    ("EventGoalkeeperGoesForward", CommentaryScene.GoalkeeperJoinsAttack),
    ("EventPlayerHeadsForCornerFlag", CommentaryScene.CornerFlagManagement),
    ("EventPlayerInjuredForcedOff", CommentaryScene.Injury),
    ("EventReplacingInjuredPlayer", CommentaryScene.InjurySubstitution),
    ("EventPlayerNeedsOnFieldTreatment", CommentaryScene.OnFieldTreatment),
    ("EventPlayerPutsBallOutOfPlayForInjuryToOwnPlayer", CommentaryScene.InjuryRestart),
    ("EventThrowReturnPossessionAfterInjury", CommentaryScene.FairPlayReturn),
    ("EventTouchlineShoutUpYourGame", CommentaryScene.TouchlineShowSomePassion),
    ("EventTeamKeepPossession", CommentaryScene.Possession),
    ("EventMissedEasyChanceClose", CommentaryScene.BigMiss),
    ("EventCrossLowNearPostFromLeft", CommentaryScene.LowCrossLeft),
    ("EventCrossHighFarPostFromLeft", CommentaryScene.HighCrossLeft),
    ("EventCrossHighFromRight", CommentaryScene.HighCrossRight),
    ("EventCrossLowFromRight", CommentaryScene.LowCrossRight),
    ("EventCrossLowFarPostFromRightFirstTime", CommentaryScene.FirstTimeCross),
    ("EventRefereePlaysAdvantage", CommentaryScene.Advantage),
    ("EventRefereePlayedAdvantageButBroughtBack", CommentaryScene.AdvantageBroughtBack),
    ("EventHeaderPass", CommentaryScene.HeaderPass),
    ("EventHeaderBackToKeeper", CommentaryScene.HeaderBackToKeeper),
    ("EventPassBackToKeeper", CommentaryScene.PassBackToKeeper),
    ("EventTeamHadBetterOfHalfWinning", CommentaryScene.HalfControl),
    ("EventRefereeCallsPlayerOver", CommentaryScene.RefereeCallsPlayerOver),
    ("EventTickingOff", CommentaryScene.RefereeVerbalWarning),
};
foreach (var (code, expected) in actionCases)
{
    match.Reset();
    var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 1000, code) });
    if (match.Observe(frame, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected {code} to select {expected}.");
}
foreach (var (gap, expected) in new[] { (10, CommentaryScene.PassInterceptedSequence), (11, CommentaryScene.Interception) })
{
    match.Reset();
    var clock = 1000 + gap;
    var passFrame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 1000, "EventPassShortForward") });
    var interceptionFrame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, clock, "EventGoodIntercept") });
    match.Observe(passFrame, 0, false, _ => true);
    if (match.Observe(interceptionFrame, 1, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("An interception used the wrong line for the preceding pass.");
}
Console.WriteLine("Open play: verified chances, loose-ball recovery, headed clearances and interceptions.");
foreach (var (code, team, expected) in new[]
{
    ("EventTeamPlayedBrilliantHalf", "Home", CommentaryScene.BrilliantFirstHalfHome),
    ("EventTeamPlayedBrilliantHalf", "Away", CommentaryScene.BrilliantFirstHalfAway),
    ("EventFttTeamPlayedBrilliantSecondHalf", "Home", CommentaryScene.BrilliantSecondHalfHome),
    ("EventFttTeamPlayedBrilliantSecondHalf", "Away", CommentaryScene.BrilliantSecondHalfAway),
})
{
    match.Reset();
    var frame = new MatchSnapshot(22500, 0, 1, MatchMode.Highlights, new[] { new MatchSignal(1, 22500, code, team: team) });
    if (match.Observe(frame, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A strong half was announced for the wrong side or half.");
}
match.Reset();
if (match.Observe(new MatchSnapshot(29999, 0, 3, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(30000, 0, 2, MatchMode.Highlights, Array.Empty<MatchSignal>()), 1, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(30000, 0, 3, MatchMode.Highlights, Array.Empty<MatchSignal>()), 2, false, _ => true).Next?.Scene != CommentaryScene.HomeFansLeavingEarly ||
    match.Observe(new MatchSnapshot(30001, 0, 3, MatchMode.Highlights, Array.Empty<MatchSignal>()), 3, false, _ => true).Next != null)
    throw new InvalidDataException("The home crowd cue did not use the late timing, three-goal margin and once-per-match rule.");
foreach (var (clock, away, expected) in new[]
{
    (18749, 1, CommentaryScene.BigMiss),
    (18750, 1, CommentaryScene.LateBigMiss),
    (18750, 2, CommentaryScene.BigMiss),
})
{
    match.Reset();
    match.Observe(new MatchSnapshot(clock - 61, 0, away, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true);
    var miss = new MatchSnapshot(clock, 0, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, "EventMissedEasyChanceClose") });
    var missCue = match.Observe(miss, 1, false, _ => true).Next;
    if (missCue?.Scene != expected || missCue.AudioPosition != RecordingCatalog.DefaultPosition(expected) + "/reaction")
        throw new InvalidDataException("A clear miss did not reflect the late-match stakes.");
}
match.Reset();
var previousMiss = new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 14000, "EventMissedEasyChanceClose") });
var nextAttempt = new MatchSnapshot(14020, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 14020, "EventDefaultShot") });
if (match.Observe(previousMiss, 0, false, _ => true).Next?.Scene != CommentaryScene.BigMiss ||
    match.Observe(nextAttempt, 1, true, _ => true).Next != null)
    throw new InvalidDataException("The new shot must not start an opening line over the preceding result.");
foreach (var (leadIn, restart, gap, expected) in new[]
{
    ("EventPassShortForward", "EventRestartThrowIn", 10, CommentaryScene.PassRunsOutForThrowIn),
    ("EventPassShortForward", "EventRestartThrowIn", 11, CommentaryScene.ThrowInAwarded),
    ("EventPassShortForward", "EventRestartGoalKick", 10, CommentaryScene.PassRunsOutForGoalKick),
    ("EventPassShortForward", "EventRestartGoalKick", 11, CommentaryScene.GoalKickAwarded),
    ("EventClearBall", "EventRestartThrowIn", 12, CommentaryScene.ThrowAfterDefence),
    ("EventClearBall", "EventRestartThrowIn", 13, CommentaryScene.ThrowInAwarded),
})
{
    match.Reset();
    match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 14000, leadIn) }), 0, false, _ => true);
    var clock = 14000 + gap;
    if (match.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, clock, restart) }), 1, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A ball-out announcement used the wrong lead-in or time window.");
}
foreach (var (team, home, away, expected) in new[]
{
    ("Home", 0, 1, CommentaryScene.FormationChangeChasing),
    ("Away", 0, 1, CommentaryScene.FormationChangeProtecting),
    ("Home", 1, 1, CommentaryScene.FormationChangeLevel),
    ("", 0, 1, CommentaryScene.FormationChange),
})
{
    match.Reset();
    var change = new MatchSnapshot(15000, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 15000, "EventChangeFormation", team: team) });
    if (match.Observe(change, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A formation change did not reflect the team's score.");
}
foreach (var (team, expected) in new[]
{
    ("Home", CommentaryScene.TouchlineBerateHome), ("Away", CommentaryScene.TouchlineBerateAway),
})
{
    match.Reset();
    var shout = new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 14000, "EventTouchlineInstructionBerate", team: team) });
    if (match.Observe(shout, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A touchline shout did not identify the right side.");
}
foreach (var (gap, expected) in new[] { (1500, CommentaryScene.InjurySubstitution), (1501, CommentaryScene.Substitution) })
{
    match.Reset();
    match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 14000, "EventPlayerInjuredForcedOff", team: "Home") }), 0, false, _ => false);
    var changeClock = 14000 + gap;
    var change = new MatchSnapshot(changeClock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, changeClock, "EventSubstitution", team: "Home") });
    var ordinaryChange = new MatchSnapshot(changeClock + 1, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, changeClock + 1, "EventSubstitution", team: "Home") });
    if (match.Observe(change, 1, false, _ => true).Next?.Scene != expected ||
        match.Observe(ordinaryChange, 2, false, _ => true).Next?.Scene != CommentaryScene.Substitution)
        throw new InvalidDataException("An injury substitution used the wrong window or reused a consumed injury.");
}
match.Reset();
match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 14000, "EventPlayerInjuredForcedOff", team: "Home") }), 0, false, _ => true);
if (match.Observe(new MatchSnapshot(14010, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 14010, "EventSubstitution", team: "Away") }), 1, false, _ => true).Next?.Scene != CommentaryScene.Substitution ||
    match.Observe(new MatchSnapshot(14011, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 14011, "EventSubstitution", team: "Home") }), 2, false, _ => true).Next?.Scene != CommentaryScene.InjurySubstitution)
    throw new InvalidDataException("An opposing substitution claimed the other team's injury.");
match.Reset();
match.Observe(new MatchSnapshot(14000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 14000, "EventThrowReturnPossessionAfterInjury") }), 0, false, _ => false);
if (match.Observe(new MatchSnapshot(14001, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 14001, "EventGoodIntercept") }), 3.99, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(14002, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 14002, "EventGoodIntercept") }), 4, false, _ => true).Next?.Scene != CommentaryScene.Interception)
    throw new InvalidDataException("An interception during fair-play protection was not suppressed for four seconds.");

match.Reset();
var keyChallenge = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 1000, "EventPerfectSlideTackle"),
    new MatchSignal(2, 1000, "EventKeyChallenge"),
});
if (match.Observe(keyChallenge, 0, false, _ => true).Next?.Scene != CommentaryScene.ImportantChallenge ||
    match.Observe(keyChallenge, 0.5, false, _ => true).Next != null)
    throw new InvalidDataException("The key-challenge marker duplicated the defensive action.");
match.Reset();
var looseBeforeShot = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 1000, "EventLooseBallInArea"),
    new MatchSignal(2, 1000, "EventDefaultShot"),
});
if (match.Observe(looseBeforeShot, 0, false, _ => true).Next != null ||
    match.Observe(looseBeforeShot, 0.5, false, _ => true).Next != null)
    throw new InvalidDataException("A loose-ball call duplicated a shot in the same instant.");
match.Reset();
match.Observe(new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventGreatThroughBall") }), 0, false, _ => true);
if (match.Observe(new MatchSnapshot(1020, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1020, "EventClearBall") }), 1, false, _ => true).Next?.Scene != CommentaryScene.AttackingMoveStopped)
    throw new InvalidDataException("A clearance that ended the build-up did not select the defensive follow-up.");

foreach (var (firstCode, secondCode, gap, expected) in new[]
{
    ("EventShotJustOver", "EventRestartGoalKick", 3, CommentaryScene.GoalKickAfterMiss),
    ("EventShotJustOver", "EventRestartGoalKick", 4, CommentaryScene.GoalKickAwarded),
    ("EventGoodIntercept", "EventClearBall", 6, CommentaryScene.ClearanceAfterInterception),
})
{
    match.Reset();
    var first = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 1000, firstCode) });
    var second = new MatchSnapshot(1000 + gap, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 1000 + gap, secondCode) });
    match.Observe(first, 0, false, _ => true);
    if (match.Observe(second, 0.5, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected {secondCode} after {firstCode} to play {expected}.");
}

foreach (var (step, changeSideAt, expected) in new[]
         { (12, -1, CommentaryScene.PassingSequence), (11, -1, CommentaryScene.ForwardPass), (12, 4, CommentaryScene.ForwardPass) })
{
    match.Reset();
    for (var i = 0; i < 8; i++)
    {
        var clock = 2000 + step * i;
        var team = i == changeSideAt ? "Away" : "Home";
        var chain = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(i, clock, "EventPassShortForward", team: team) });
        var line = (match.Observe(chain, i, false, _ => true).Next ??
            match.Observe(chain, i + 0.5, false, _ => true).Next)?.Scene;
        if (line != (i == 7 ? expected : CommentaryScene.ForwardPass))
            throw new InvalidDataException("The pass sequence did not respect the team, count or minimum span.");
    }
}
match.Reset();
for (var i = 0; i < 40; i++)
{
    var clock = 2000 + 12 * i;
    var chain = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(i, clock, "EventPassShortForward", team: "Home") });
    var expected = i is 7 or 39 ? CommentaryScene.PassingSequence : CommentaryScene.ForwardPass;
    var played = match.Observe(chain, i, false, _ => true).Next ??
        match.Observe(chain, i + 0.5, false, _ => true).Next;
    if (played?.Scene != expected)
        throw new InvalidDataException("A pass sequence was announced again before its cooldown or missed after it.");
    if (played.Scene == CommentaryScene.PassingSequence)
        match.MarkPlaybackStarted(played, i);
}
Console.WriteLine("Passing sequence: verified team, count, span and cooldown.");

match.Reset();
foreach (var (clock, expected) in new[] { (100, false), (6599, false), (6600, true), (6601, false) })
{
    var quietFrame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
    var quiet = match.Observe(quietFrame, clock, false, cue => cue.Scene == CommentaryScene.QuietSpell).Next;
    if ((quiet != null) != expected)
        throw new InvalidDataException("The quiet spell did not require the full interval without action or repeated immediately.");
    if (quiet != null)
        match.MarkPlaybackStarted(quiet, clock);
}
foreach (var (team, gap, shouldPlay) in new[] { ("Away", 200, true), ("Home", 200, false), ("Away", 201, false) })
{
    match.Reset();
    for (var i = 0; i < 3; i++)
    {
        var clock = 19000 + gap * i;
        var attackFrame = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(i, clock, "EventInCentralAttack", team: team) });
        var cue = match.Observe(attackFrame, i, false, item => item.Scene == CommentaryScene.ChasingEqualiser).Next;
        if ((cue != null) != (i == 2 && shouldPlay))
            throw new InvalidDataException("Late pressure was not restricted to the trailing team's three attacks in the window.");
    }
}
Console.WriteLine("Match flow: verified the quiet interval and a trailing team's late pressure.");
void VerifyMatchFlow(CommentaryScene expected, IEnumerable<(int Clock, string Code, string Team)> events)
{
    match.Reset();
    CommentaryCue cue = null;
    MatchSnapshot lastFrame = null;
    var index = 0;
    foreach (var (clock, code, team) in events)
    {
        var frame = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(index++, clock, code, team: team) });
        lastFrame = frame;
        if (cue != null)
            throw new InvalidDataException($"Match flow selected {expected} before its last required event.");
        cue = match.ObserveAfterGoalDetails(frame, index, false, item => item.Scene == expected).Next;
    }
    if (cue == null && lastFrame != null)
        cue = match.ObserveAfterGoalDetails(lastFrame, index + 0.5, false, item => item.Scene == expected).Next;
    if (cue?.Scene != expected)
        throw new InvalidDataException($"The recorded events did not trigger match flow {expected}.");
}
VerifyMatchFlow(CommentaryScene.SustainedPressure,
    Enumerable.Range(0, 6).Select(index => (1000 + index * 40, "EventInCentralAttack", "Home")));
VerifyMatchFlow(CommentaryScene.OpenMatch,
    Enumerable.Range(0, 4).Select(index => (1000 + index * 40, "EventInCentralAttack", index % 2 == 0 ? "Home" : "Away")));
VerifyMatchFlow(CommentaryScene.EndToEnd,
    Enumerable.Range(0, 6).Select(index => (1000 + index * 40, "EventInCentralAttack", index % 2 == 0 ? "Home" : "Away")));
VerifyMatchFlow(CommentaryScene.RepeatedChances,
    Enumerable.Range(0, 3).Select(index => (1000 + index * 40, "EventDefaultShot", "Away")));
VerifyMatchFlow(CommentaryScene.ProtectingLead, new[] { (19000, "EventSittingBack", "Home") });
VerifyMatchFlow(CommentaryScene.ResponseAfterConceding, new[] { (1000, "EventGoalScored", "Home"),
    (1100, "EventInCentralAttack", "Away"), (1200, "EventInLeftAttack", "Away"), (1300, "EventInRightAttack", "Away") });
VerifyMatchFlow(CommentaryScene.LateSiege,
    new[] { (19000, "EventDefaultShot", "Away"), (19010, "EventDefaultShot", "Away") }
        .Concat(Enumerable.Range(0, 6).Select(index => (19020 + index * 40, "EventInCentralAttack", "Away"))));
VerifyMatchFlow(CommentaryScene.MomentumShift, new[] { (1000, "EventInCentralAttack", "Home"),
    (1050, "EventInCentralAttack", "Home"), (1100, "EventInCentralAttack", "Home"),
    (1450, "EventInCentralAttack", "Away"), (1500, "EventInCentralAttack", "Away"), (1550, "EventInCentralAttack", "Away") });
VerifyMatchFlow(CommentaryScene.SlowTempo, new[] { (1000, "EventTeamTempoTooSlow", "Home") });
VerifyMatchFlow(CommentaryScene.DelayedRestart, new[] { (1000, "EventPlayerTakesTimeWithThrow", "Home") });
VerifyMatchFlow(CommentaryScene.SittingBack, new[] { (1000, "EventSittingBack", "Home") });
foreach (var (code, scene) in new[]
{
    ("EventTurnSnow", CommentaryScene.WeatherSnow),
    ("EventTurnIcy", CommentaryScene.WeatherIcy),
    ("EventTurnOpponentMuddy", CommentaryScene.WeatherMuddy),
    ("EventBallGoesLooseWaterlogged", CommentaryScene.WeatherWaterlogged),
    ("EventTurnWet", CommentaryScene.WeatherWet),
    ("EventGreatSaveHeldWindy", CommentaryScene.GreatSave),
    ("EventPassShortForwardWaterlogged", CommentaryScene.ForwardPass),
})
    VerifyMatchFlow(scene, new[] { (1000, code, "Home") });
match.Reset();
foreach (var (time, announce) in new[] { (1, true), (300, false), (301, true) })
{
    var snow = new MatchSnapshot(700 + time, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(time, 700 + time, "EventTurnSnow") });
    if ((match.Observe(snow, time, false, _ => true).Next?.Scene == CommentaryScene.WeatherSnow) != announce)
        throw new InvalidDataException("A weather condition did not respect its five-minute announcement interval.");
}
match.Reset();
match.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, _ => true);
var quietCue = new MatchSnapshot(6600, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
var quietAttack = new MatchSnapshot(6601, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 6601, "EventInCentralAttack") });
var quietShot = new MatchSnapshot(6602, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 6602, "EventShotHitsPost") });
if (match.Observe(quietCue, 1, false, _ => true).Next?.Scene != CommentaryScene.QuietSpell ||
    match.Observe(quietAttack, 1.25, true, _ => true).Next != null ||
    match.Observe(quietShot, 1.5, true, _ => true).Next?.Scene != CommentaryScene.Woodwork)
    throw new InvalidDataException("Quiet commentary must yield to a shot, while ordinary build-up cannot interrupt it.");
match.Reset();
for (var i = 0; i < 8; i++)
{
    var clock = 900 + 12 * i;
    var chain = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(i, clock, "EventPassShortForward", team: "Home") });
    var selected = match.Observe(chain, i, false, _ => true).Next;
    if (selected == null)
        match.Observe(chain, i + 0.5, false, _ => true);
}
var brokenMove = new MatchSnapshot(990, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(8, 990, "EventGoodIntercept", team: "Away") });
var interception = match.Observe(brokenMove, 7.5, true, _ => true);
if (interception.Next != null || interception.StopCurrent || interception.FadeCurrent)
    throw new InvalidDataException("An ordinary interception must let the already started pass sequence finish.");

var stoppageCases = new[]
{
    ("EventSubstitution", 6250, "Home", CommentaryScene.EarlySubstitution, (string)null),
    ("EventSubstitution", 6251, "Home", CommentaryScene.Substitution, (string)null),
    ("EventMakingChange", 8000, "Home", CommentaryScene.SubstitutionPreparation, "substitution"),
    ("EventTripleSubstitutionAtHalfTime", 13126, "Home", CommentaryScene.HalfTimeSubstitution, (string)null),
    ("EventSubstitution", 13125, "Home", CommentaryScene.HalfTimeSubstitution, (string)null),
    ("EventDoubleSubstitution", 15000, "Away", CommentaryScene.DoubleSubstitution, (string)null),
    ("EventTripleSubstitution", 15000, "Away", CommentaryScene.TripleSubstitution, (string)null),
    ("EventSubstitution", 18750, "Away", CommentaryScene.LateSubstitutionChasing, (string)null),
    ("EventSubstitution", 18750, "Home", CommentaryScene.LateSubstitutionProtecting, (string)null),
    ("EventTeamHavingToWithstandPressure", 18750, "Home", CommentaryScene.AttackingPressure, "pressure/against"),
};
foreach (var (code, clock, team, scene, position) in stoppageCases)
{
    match.Reset();
    var frame = new MatchSnapshot(clock, 1, 0, MatchMode.Highlights, new[] { new MatchSignal(1, clock, code, team: team) });
    var cue = match.Observe(frame, 0, false, _ => true).Next;
    if (cue?.Scene != scene || cue.AudioPosition != position)
        throw new InvalidDataException($"Expected {code} at {clock} to select {scene} and {position}.");
}
Console.WriteLine("Substitutions and pressure: verified time, score and the shared audio position.");

var fullTimeCases = new[]
{
    (0, 0, CommentaryScene.FullTimeLevel),
    (1, 0, CommentaryScene.FullTimeHomeOneGoalWin),
    (0, 1, CommentaryScene.FullTimeAwayOneGoalWin),
    (4, 1, CommentaryScene.FullTimeHomeComfortableWin),
    (1, 3, CommentaryScene.FullTimeAwayComfortableWin),
};
foreach (var (home, away, expected) in fullTimeCases)
{
    match.Reset();
    var final = new MatchSnapshot(22580, home, away, MatchMode.Idle,
        new[] { new MatchSignal(400, 22580, "EventFinalWhistle") });
    if (match.Observe(final, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected the final whistle at {home}:{away} to play {expected} outside highlights.");
    picked = match.Observe(final, 0.25, true, _ => true);
    if (picked.Next != null || picked.FadeCurrent)
        throw new InvalidDataException("A full-time line was repeated or faded outside highlights.");
}
match.Reset();
match.Observe(firstPass, 0, false, _ => true);
var finalAndOldAction = new MatchSnapshot(22580, 1, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(400, 22578, "EventDefaultShot"),
    new MatchSignal(401, 22580, "EventFinalWhistle"),
    new MatchSignal(402, 22580, "EventPassShortForward"),
});
if (match.Observe(finalAndOldAction, 1, true, _ => true).Next?.Scene != CommentaryScene.FullTimeHomeOneGoalWin ||
    match.Observe(finalAndOldAction, 2, false, _ => true).Next?.Scene != CommentaryScene.FullTimeSignoff ||
    match.Observe(finalAndOldAction, 3, false, _ => true).Next != null)
    throw new InvalidDataException("The final whistle did not replace the playing and queued action.");
foreach (var (code, mode) in new[]
         { ("EventFullTimePlayerDominating", MatchMode.Idle), ("EventThrillingMatch", MatchMode.Replay) })
{
    match.Reset();
    match.Observe(firstPass, 0, false, _ => true);
    var result = new MatchSnapshot(22580, 1, 0, mode, new[] { new MatchSignal(400, 22580, code) });
    if (match.Observe(result, 1, true, _ => true).Next?.Scene != CommentaryScene.FullTimeHomeOneGoalWin ||
        match.Observe(result, 2, true, _ => true).Next != null ||
        match.Observe(result, 6, false, _ => true).Next?.Scene != CommentaryScene.FullTimeSignoff ||
        match.Observe(result, 7, false, _ => true).Next != null)
        throw new InvalidDataException($"Expected one final result from {code} in {mode}.");
}
Console.WriteLine("Reference playback: verified replay boundaries and five final score outcomes.");
match.Reset();
var europeanClosing = new MatchSnapshot(22580, 1, 0, MatchMode.Idle,
    new[] { new MatchSignal(1, 22580, "EventFinalWhistle") }, "EuropeanChampionsCup LeaguePhase");
if (match.Observe(europeanClosing, 0, false, _ => true).Next?.Scene != CommentaryScene.FullTimeHomeOneGoalWin ||
    match.Observe(europeanClosing, 1, true, _ => true).Next != null ||
    match.Observe(europeanClosing, 2, false, _ => true).Next?.Scene != CommentaryScene.FullTimeChampionsLeagueSignoff)
    throw new InvalidDataException("The Champions League signoff did not follow the score announcement.");
match.Reset();
var europeanDraw = new MatchSnapshot(22580, 1, 1, MatchMode.Idle, europeanClosing.Signals, europeanClosing.Competition);
if (match.Observe(europeanDraw, 0, false, _ => true).Next?.Scene != CommentaryScene.FullTimeChampionsLeagueLevel ||
    match.Observe(europeanDraw, 2, false, _ => true).Next != null)
    throw new InvalidDataException("The combined Champions League draw announcement was repeated by a signoff.");

foreach (var (competition, ending) in new[]
{
    ("PremierLeague", CommentaryScene.FullTimePremierLeagueSignoff),
    ("EuropaLeague", CommentaryScene.FullTimeEuropaLeagueSignoff),
    ("ConferenceLeague", CommentaryScene.FullTimeConferenceLeagueSignoff),
    ("FifaWorldCup", CommentaryScene.FullTimeInternationalSignoff),
    ("SpanishFirst", CommentaryScene.FullTimeLaLigaSignoff),
    ("Bundesliga", CommentaryScene.FullTimeBundesligaSignoff),
    ("ItalianFirst", CommentaryScene.FullTimeSerieASignoff),
    ("FrenchFirst", CommentaryScene.FullTimeLigue1Signoff),
    ("MajorLeagueSoccer", CommentaryScene.FullTimeMlsSignoff),
    ("DomesticCup", CommentaryScene.FullTimeCupSignoff),
    ("ClubWorldCup", CommentaryScene.FullTimeCupSignoff),
})
{
    match.Reset();
    var terminal = new MatchSnapshot(22600, 2, 0, MatchMode.Idle, europeanClosing.Signals, competition);
    if (match.Observe(terminal, 0, false, _ => true).Next?.Scene != CommentaryScene.FullTimeHomeComfortableWin ||
        match.Observe(terminal, 1, false, _ => true).Next?.Scene != ending)
        throw new InvalidDataException($"Wrong separate signoff for {competition}.");
}
foreach (var (competition, ending) in new[]
{
    ("PremierLeague", CommentaryScene.FullTimePremierLeagueLevel),
    ("NationalLeague", CommentaryScene.FullTimeLeagueLevel),
    ("DomesticCup", CommentaryScene.FullTimeCupLevel),
})
{
    match.Reset();
    var terminal = new MatchSnapshot(22600, 1, 1, MatchMode.Idle, europeanClosing.Signals, competition);
    if (match.Observe(terminal, 0, false, _ => true).Next?.Scene != ending ||
        match.Observe(terminal, 1, false, _ => true).Next != null)
        throw new InvalidDataException($"Wrong combined draw signoff for {competition}.");
}

var drawRecordings = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
using (var pcmDraw = new MemoryStream(new byte[] { 1, 0 }))
using (var waveDraw = new MemoryStream(WavePcm.WrapMono16(pcmDraw, 24000)))
{
    var drawAudio = WavePcm.Read(waveDraw);
    drawRecordings.Add(CommentaryScene.FullTimeLevel, "draw.wav", drawAudio);
    drawRecordings.Add(CommentaryScene.FullTimeSignoff, "signoff.wav", drawAudio);
}
match.Reset();
var leagueDraw = new MatchSnapshot(23350, 1, 1, MatchMode.Idle,
    new[] { new MatchSignal(1, 23347, "EventTeamHadBetterOfMatchDraw") }, "NationalLeague");
if (match.Observe(leagueDraw, 0, false, drawRecordings.HasRecording).Next is not { } drawCue ||
    drawRecordings.Select(drawCue)?.Name != "draw.wav" ||
    match.Observe(leagueDraw, 1, false, drawRecordings.HasRecording).Next is not { } signoffCue ||
    drawRecordings.Select(signoffCue)?.Name != "signoff.wav")
    throw new InvalidDataException("A generic league draw recording must not replace the separate signoff.");

match.Reset();
var preFinalCeremony = new MatchSnapshot(21999, 1, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), trophyShowing: true);
var confirmedTrophy = new MatchSnapshot(22580, 1, 0, MatchMode.Idle,
    new[] { new MatchSignal(1, 22580, "EventWonCompetition") }, "EuropeanChampionsCup Final");
var ceremony = new MatchSnapshot(22600, 1, 0, MatchMode.Idle, Array.Empty<MatchSignal>(),
    confirmedTrophy.Competition, trophyShowing: true);
var replayDuringCeremony = new MatchSnapshot(20000, 1, 0, MatchMode.Replay, Array.Empty<MatchSignal>(), confirmedTrophy.Competition);
if (match.Observe(preFinalCeremony, 0, false, _ => true).Next != null ||
    match.Observe(confirmedTrophy, 1, false, _ => true).Next is not
        { Scene: CommentaryScene.TrophyLift, AudioPosition: "trophycelebration/beat-0" } ||
    match.Observe(ceremony, 5, true, _ => true).Next != null ||
    match.Observe(ceremony, 5.1, false, _ => true).Next?.AudioPosition != "trophycelebration/beat-1" ||
    match.Observe(replayDuringCeremony, 6, true, _ => true).FadeCurrent ||
    match.Observe(ceremony, 29.9, false, _ => true).Next != null ||
    match.Observe(ceremony, 30, false, _ => true).Next?.AudioPosition != "trophycelebration/beat-2/champions-league" ||
    match.Observe(ceremony, 44, false, _ => true).Next?.AudioPosition != "trophycelebration/beat-3" ||
    match.Observe(ceremony, 50, false, _ => true).Next?.AudioPosition != "trophycelebration/beat-4" ||
    match.Observe(ceremony, 51, false, _ => true).Next != null)
    throw new InvalidDataException("The winner and trophy ceremony did not play their timed sequence only once.");

foreach (var (competition, trophyFolder) in new[]
{
    ("EuropeanSuperCup", "uefa-super-cup"),
    ("DFL-Supercup", "generic-cup"),
    ("EuropaLeague Final", "europa-league"),
    ("UEFAEuropaConferenceLeague Final", "conference-league"),
    ("FifaWorldCup Final", "world-cup"),
    ("ClubWorldCup Final", "generic-cup"),
    ("NationalCup1 Final", "fa-cup"),
    ("PremierLeague", "premier-league"),
    ("Ligue1", "generic-league"),
})
{
    match.Reset();
    var trophy = new MatchSnapshot(22600, 1, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition, trophyShowing: true);
    match.Observe(trophy, 0, false, _ => true);
    if (match.Observe(trophy, 25, false, _ => true).Next?.AudioPosition != $"trophycelebration/beat-2/{trophyFolder}")
        throw new InvalidDataException($"Wrong trophy lift recording for {competition}.");
    match.Reset();
    bool HasGenericTrophy(CommentaryCue cue) => cue.AudioPosition != $"trophycelebration/beat-2/{trophyFolder}";
    match.Observe(trophy, 0, false, HasGenericTrophy);
    if (match.Observe(trophy, 25, false, HasGenericTrophy).Next?.AudioPosition != "trophycelebration/beat-2")
        throw new InvalidDataException($"Missing specific trophy audio did not fall back to a generic line for {competition}.");
}
foreach (var (competition, finalFolder) in new[]
{
    ("European Super Cup", "uefa-super-cup"),
    ("DFL-Supercup", "domestic-super-cup"),
    ("SpanishSuperCup Final", "domestic-super-cup"),
    ("SpanishSuperCup SemiFinal", (string)null),
    ("EuropeanChampionsCup Final", "champions-league"),
    ("EuropeanChampionsCup SemiFinal", null),
})
{
    match.Reset();
    var finalLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), competition, lineupVisible: true);
    match.Observe(finalLineup, 0, false, _ => true);
    var flavour = match.Observe(finalLineup, 1, false, _ => true).Next;
    var expectedPosition = finalFolder == null ? null : $"team-intros/finals/{finalFolder}";
    if (flavour != null || MatchIntroduction.FinalPosition(finalLineup) != expectedPosition)
        throw new InvalidDataException($"Wrong final introduction recording for {competition}.");
}

match.Reset();
var aggregateIntro = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "DomesticCup SemiFinal",
    lineupVisible: true, aggregate: (1, 3));
match.Observe(aggregateIntro, 0, false, _ => true);
var aggregateLine = match.Observe(aggregateIntro, 1, false, _ => true).Next;
if (aggregateLine != null)
    throw new InvalidDataException("No separate aggregate introduction should play.");
var aggregateHalftime = new MatchSnapshot(11500, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(5, 11500, "EventHalfTimeWhistle") }, "DomesticCup SemiFinal", aggregate: (1, 3));
var aggregateRestart = new MatchSnapshot(12000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(6, 12000, "EventKickOff") }, "DomesticCup SemiFinal", aggregate: (1, 3));
match.Observe(new MatchSnapshot(1000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 1000, "EventGoalScored", team: "Home") }, aggregate: (1, 3)), 3, false, _ => true);
if (match.Observe(aggregateHalftime, 10, false, _ => true).Next?.Scene != CommentaryScene.AggregateHalfTime ||
    match.Observe(aggregateRestart, 18, false, _ => true).Next is not
        { Scene: CommentaryScene.AggregateRestart, AudioPosition: "aggregaterestart/away-two-goal-leading" })
    throw new InvalidDataException("The aggregate score did not replace the one-leg interval announcements.");
var aggregateEnd = new MatchSnapshot(22600, 1, 0, MatchMode.Idle,
    new[] { new MatchSignal(7, 22600, "EventEndOfNinetyMinutes") }, "DomesticCup SemiFinal", aggregate: (3, 3));
if (match.Observe(aggregateEnd, 30, false, _ => true).Next?.Scene != CommentaryScene.ExtraTimeStart)
    throw new InvalidDataException("A second-leg aggregate tie was mistaken for full time.");
match.Reset();
var aggregateWinner = new MatchSnapshot(22600, 0, 0, MatchMode.Idle,
    new[] { new MatchSignal(8, 22600, "EventFinalWhistle") }, "DomesticCup Final", aggregate: (2, 0));
if (match.Observe(aggregateWinner, 0, false, _ => true).Next?.Scene != CommentaryScene.AggregateFullTime)
    throw new InvalidDataException("A confirmed aggregate winner was sent to extra time because the leg was tied.");
match.Reset();
var aggregateBeforeGoal = new MatchSnapshot(999, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), aggregate: (1, 3));
var aggregateGoal = new MatchSnapshot(1000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventGoalScored") }, aggregate: (1, 3));
var aggregateScoreUpdated = new MatchSnapshot(1000, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), aggregate: (2, 3));
match.Observe(aggregateBeforeGoal, 0, false, _ => true);
var legGoal = match.ObserveAfterGoalDetails(aggregateGoal, 1, false, _ => true).Next;
if (legGoal?.Scene != CommentaryScene.Goal || legGoal.AudioPosition != null)
    throw new InvalidDataException("An unconfirmed aggregate update displaced the goal.");
match.MarkPlaybackStarted(legGoal, 1);
if (match.Observe(aggregateScoreUpdated, 7, false, _ => true).Next != null)
    throw new InvalidDataException("A late aggregate update replayed the goal.");
match.Reset();
match.Observe(aggregateBeforeGoal, 0, false, _ => true);
var confirmedAggregateGoal = new MatchSnapshot(1000, 1, 0, MatchMode.Highlights,
    aggregateGoal.Signals, aggregate: (2, 3));
if (match.ObserveAfterGoalDetails(confirmedAggregateGoal, 1, false, _ => true).Next?.AudioPosition !=
    "aggregategoalcontext/home-pulls-one-back")
    throw new InvalidDataException("A confirmed aggregate fact did not replace the generic goal.");

var distinctScenes = new[]
{
    ("EventAttemptPassFloor", 0, 0, CommentaryScene.ShortPass),
    ("EventPassShortIntoArea", 0, 0, CommentaryScene.ShortPass),
    ("EventPassShortLeft", 0, 0, CommentaryScene.LeftPass),
    ("EventPassShortRight", 0, 0, CommentaryScene.RightPass),
    ("EventPassShortForward", 0, 0, CommentaryScene.ForwardPass),
    ("EventPassShortBack", 0, 0, CommentaryScene.BackwardPass),
    ("EventPassShortForwardFirstTime", 0, 0, CommentaryScene.FirstTimePass),
    ("EventPassShortLeftWingIntoPath", 0, 0, CommentaryScene.PassDownLine),
    ("EventPassBallDownLine", 0, 0, CommentaryScene.PassDownLine),
    ("EventPassMediumRightWingIntoPath", 0, 0, CommentaryScene.PassDownLine),
    ("EventPassMediumBackFirstTime", 0, 0, CommentaryScene.FirstTimePass),
    ("EventPassMediumForward", 0, 0, CommentaryScene.MediumPass),
    ("EventOneTwoPass", 0, 0, CommentaryScene.OneTwoPass),
    ("EventPromisingPosition", 0, 0, CommentaryScene.DangerousAttack),
    ("EventInCentralAttack", 0, 0, CommentaryScene.DangerousAttack),
    ("EventWait", 0, 0, CommentaryScene.WaitOnBall),
    ("EventWinsBlockTackle", 0, 0, CommentaryScene.Tackle),
    ("EventWinsBlockTackleWet", 0, 0, CommentaryScene.Tackle),
    ("EventPerfectSlideTackle", 0, 0, CommentaryScene.Tackle),
    ("EventGoalkeeperTippedWide", 0, 0, CommentaryScene.TippedSave),
    ("EventGoodSaveTippedWide", 0, 0, CommentaryScene.TippedSave),
    ("EventTeamOnCounter", 0, 0, CommentaryScene.CounterAttack),
    ("EventRunPastOpponent", 0, 0, CommentaryScene.Run),
    ("EventRunPastOpponentWithPace", 0, 0, CommentaryScene.RunAtPace),
    ("EventCreateSpaceWithSkillMove", 0, 0, CommentaryScene.Dribble),
    ("EventFindsAGap", 0, 0, CommentaryScene.FindsAGap),
    ("EventRestartThrowIn", 0, 0, CommentaryScene.ThrowInAwarded),
    ("EventTakeThrowInNoDest", 0, 0, CommentaryScene.ThrowInTaken),
    ("EventRestartGoalKick", 0, 0, CommentaryScene.GoalKickAwarded),
    ("EventTakeGoalKick", 0, 0, CommentaryScene.GoalKickTaken),
    ("EventRestartIndirectFreekick", 0, 0, CommentaryScene.FreeKickAwarded),
    ("EventShortFreeKick", 0, 0, CommentaryScene.FreeKickTaken),
    ("EventShotFromDistanceFreeKick", 0, 0, (CommentaryScene?)null),
    ("EventHalfTimeWhistle", 0, 0, CommentaryScene.HalfTimeScoreless),
    ("EventHalfTimeWhistle", 1, 1, CommentaryScene.HalfTimeLevel),
    ("EventHalfTimeWhistle", 1, 0, CommentaryScene.HalfTimeOneGoalLead),
    ("EventHalfTimeWhistle", 0, 2, CommentaryScene.HalfTimeComfortableLead),
};
foreach (var (code, home, away, expected) in distinctScenes)
{
    match.Reset();
    var frame = new MatchSnapshot(11300, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 11300, code) });
    if (match.Observe(frame, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected {code}, {home}:{away} to play {expected}.");
}
match.Reset();
var pressingWait = new MatchSnapshot(160, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(2, 160, "EventWait", "forced to hold"),
});
if (match.Observe(pressingWait, 0, false, _ => true).Next?.Scene != CommentaryScene.WaitUnderPressure)
    throw new InvalidDataException("A pressured wait did not select its own scene.");
match.Reset();
var stoppedRun = new MatchSnapshot(170, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(23, 155, "EventRunPastOpponent"),
    new MatchSignal(24, 170, "EventWinsBlockTackleWet"),
});
if (match.Observe(stoppedRun, 0, false, _ => true).Next?.Scene != CommentaryScene.RunStopped)
    throw new InvalidDataException("The tackle was not grouped with the immediately preceding run.");

match.Reset();
var awardedCorner = new MatchSnapshot(800, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 800, "EventRestartCorner", team: "Home") });
if (match.Observe(awardedCorner, 0, false, _ => true).Next?.Scene != CommentaryScene.CornerAwarded)
    throw new InvalidDataException("The corner award did not select the award line.");
var cornerDelivery = new MatchSnapshot(819, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(2, 809, "EventTakeCorner", team: "Home"),
    new MatchSignal(3, 819, "EventPlayersRaceForLongBall", team: "Home"),
});
if (match.Observe(cornerDelivery, 0.25, false, _ => true).Next?.Scene != CommentaryScene.CornerTaken)
    throw new InvalidDataException("The corner delivery did not select the taken line.");
match.Reset();
if (match.Observe(cornerDelivery, 0, false, _ => true).Next?.Scene != CommentaryScene.CornerTaken)
    throw new InvalidDataException("A directly observed corner delivery could not establish its own context.");
match.Reset();
var shortCorner = new MatchSnapshot(816, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(2, 809, "EventTakeCorner"),
    new MatchSignal(3, 816, "EventPassShortLeft"),
});
if (match.Observe(shortCorner, 0, false, _ => true).Next?.Scene != CommentaryScene.ShortPass ||
    match.Observe(new MatchSnapshot(819, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(4, 819, "EventPlayersRaceForLongBall") }), 0.25, false, _ => true)
        .Next?.Scene != CommentaryScene.LongBallChase)
    throw new InvalidDataException("A short corner was not resolved before the next unrelated long ball.");
match.Reset();
var ordinaryLongBall = new MatchSnapshot(900, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 900, "EventPlayersRaceForLongBall") });
if (match.Observe(ordinaryLongBall, 0, false, _ => true).Next?.Scene != CommentaryScene.LongBallChase)
    throw new InvalidDataException("An unrelated long ball was announced as a corner.");
match.Reset();
var lateCorner = new MatchSnapshot(19000, 0, 1, MatchMode.Highlights,
    new[] { new MatchSignal(5, 19000, "EventRestartCorner", team: "Home") });
if (match.Observe(lateCorner, 0, false, _ => true).Next?.Scene != CommentaryScene.LateCornerEqualiser)
    throw new InvalidDataException("The attacking side's score did not select the late equaliser corner.");
match.Reset();
var lateLevelCorner = new MatchSnapshot(19000, 1, 1, MatchMode.Highlights, lateCorner.Signals);
if (match.Observe(lateLevelCorner, 0, false, _ => true).Next?.Scene != CommentaryScene.LateCornerTakeLead)
    throw new InvalidDataException("A late corner while level did not select the chance to take the lead.");
match.Reset();
var firstHalfCorner = new MatchSnapshot(11000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(5, 11000, "EventRestartCorner", team: "Away") });
if (match.Observe(firstHalfCorner, 0, false, _ => true).Next?.Scene != CommentaryScene.FirstHalfLateCorner)
    throw new InvalidDataException("A corner near halftime did not select the first-half case.");
match.Reset();
match.Observe(new MatchSnapshot(794, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(6, 794, "EventDefaultShot") }), 0, false, _ => true);
if (match.Observe(awardedCorner, 0.25, false, _ => true).Next?.Scene != CommentaryScene.CornerAfterDefence)
    throw new InvalidDataException("A corner immediately after a shot did not select its own case.");
match.Reset();
var lateFreeKick = new MatchSnapshot(19014, 0, 1, MatchMode.Highlights, new[]
{
    new MatchSignal(6, 19014, "EventRestartFreekick"),
    new MatchSignal(5, 19001, "EventDangerousPositionSound"),
});
if (match.Observe(lateFreeKick, 0, false, _ => true).Next?.Scene != CommentaryScene.LateDangerousFreeKick)
    throw new InvalidDataException("A late free kick following a danger signal was not distinguished.");
match.Reset();
if (match.Observe(new MatchSnapshot(19014, 0, 1, MatchMode.Highlights,
        new[] { new MatchSignal(6, 19014, "EventRestartFreekick") }), 0, false, _ => true).Next?.Scene != CommentaryScene.LateFreeKick)
    throw new InvalidDataException("An ordinary late free kick was misclassified.");

var cornerEndings = new[]
{
    ("EventGoalieCatchBall", CommentaryScene.KeeperClaim),
    ("EventGoodIntercept", CommentaryScene.CrossDefended),
    ("EventGoalkeeperClearBall", CommentaryScene.Clearance),
};
foreach (var (ending, expected) in cornerEndings)
{
    match.Reset();
    match.Observe(new MatchSnapshot(809, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 809, "EventTakeCorner") }), 0, false, _ => true);
    var completed = new MatchSnapshot(819, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(3, 816, ending),
        new MatchSignal(4, 819, "EventPlayersRaceForLongBall"),
    });
    if (match.Observe(completed, 0.25, false, _ => true).Next?.Scene != expected ||
        match.Observe(completed, 0.5, false, _ => true).Next?.Scene != CommentaryScene.LongBallChase)
        throw new InvalidDataException($"The corner end {ending} did not remove the earlier corner context.");
}
Console.WriteLine("Set pieces: verified awards, restarts, corner delivery and late score context.");

foreach (var headingFirst in new[] { false, true })
{
    var cornerClearance = new MatchCommentary();
    var intercept = new MatchSignal(headingFirst ? 3 : 2, 3800, "EventGoodIntercept");
    var header = new MatchSignal(headingFirst ? 2 : 3, 3800, "EventHeadClear");
    var sameClearance = new MatchSnapshot(3800, 0, 0, MatchMode.Highlights,
        headingFirst ? new[] { header, intercept } : new[] { intercept, header });
    cornerClearance.Observe(new MatchSnapshot(3795, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 3795, "EventTakeCorner") }), 0, false, _ => true);
    if (cornerClearance.Observe(sameClearance, 1, false, _ => true).Next?.Scene != CommentaryScene.HeadedClearance ||
        cornerClearance.Observe(sameClearance, 2, false, _ => true).Next != null)
        throw new InvalidDataException("A corner clearance that is explicitly headed must not also be called an interception.");
}

var genericGoalKick = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
using (var pcmGoalKick = new MemoryStream(new byte[] { 1, 0 }))
using (var waveGoalKick = new MemoryStream(WavePcm.WrapMono16(pcmGoalKick, 24000)))
    genericGoalKick.Add(CommentaryScene.GoalKickAwarded, "goal-kick.wav", WavePcm.Read(waveGoalKick));
if (genericGoalKick.Select(CommentaryScene.GoalKickAfterMiss)?.Name != "goal-kick.wav" ||
    genericGoalKick.Select(CommentaryScene.GoalKickTaken) != null)
    throw new InvalidDataException("The goal-kick award may be reused after a miss, but must not replace a kick already taken.");

var genericCorner = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
using (var pcmCorner = new MemoryStream(new byte[] { 1, 0 }))
using (var waveCorner = new MemoryStream(WavePcm.WrapMono16(pcmCorner, 24000)))
    genericCorner.Add(CommentaryScene.CornerAwarded, "corner-awarded.wav", WavePcm.Read(waveCorner));
match.Reset();
var lateCornerCue = match.Observe(new MatchSnapshot(10850, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 10850, "EventRestartCorner", team: "Home") }), 0, false, genericCorner.HasRecording).Next;
if (lateCornerCue?.Scene != CommentaryScene.FirstHalfLateCorner ||
    genericCorner.Select(lateCornerCue)?.Name != "corner-awarded.wav" ||
    genericCorner.Select(CommentaryScene.CornerTaken) != null)
    throw new InvalidDataException("A late first-half corner should reuse the award recording, not the delivery.");

foreach (var (score, expected) in new[]
{
    (1, CommentaryScene.LateCornerEqualiser),
    (0, CommentaryScene.LateCornerTakeLead),
})
{
    match.Reset();
    var cornerAtEnd = new MatchSnapshot(19304, 0, score, MatchMode.Highlights,
        new[] { new MatchSignal(1, 19304, "EventRestartCorner", team: "Home") });
    var award = match.Observe(cornerAtEnd, 0, false, genericCorner.HasRecording).Next;
    if (award?.Scene != expected || genericCorner.Select(award)?.Name != "corner-awarded.wav")
        throw new InvalidDataException("A late corner award must still play when the score-specific line is missing.");
}

foreach (var (gap, combined) in new[] { (0, true), (12, true), (13, false) })
{
    match.Reset();
    var decisionClock = 14000 + gap;
    var actionBatch = new MatchSnapshot(decisionClock, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, decisionClock, "EventRestartFreekick", team: "Away"),
        new MatchSignal(2, 14000, "EventFoulTrip", team: "Home"),
    });
    var firstCall = match.Observe(actionBatch, 0, false, _ => true).Next?.Scene;
    var secondCall = match.Observe(actionBatch, 0.5, false, _ => true).Next?.Scene;
    if (combined ? firstCall != CommentaryScene.FoulFreeKickSequence || secondCall != null
                 : firstCall != CommentaryScene.TripFoul || secondCall != CommentaryScene.FreeKickAwarded)
        throw new InvalidDataException("The foul and free-kick calls did not respect the reference combination window.");
}
match.Reset();
var penaltyDecision = new MatchSnapshot(14000, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 14000, "EventFoulTrip"),
    new MatchSignal(2, 14000, "EventRestartPenalty"),
});
if (match.Observe(penaltyDecision, 0, false, _ => true).Next?.Scene != CommentaryScene.PenaltyAwarded ||
    match.Observe(penaltyDecision, 0.5, false, _ => true).Next != null)
    throw new InvalidDataException("A penalty award should suppress the separate foul at the same time.");
match.Reset();
var unavailableCombination = new MatchSnapshot(14000, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 14000, "EventFoulTrip", team: "Home"),
    new MatchSignal(2, 14000, "EventRestartFreekick", team: "Away"),
});
if (match.Observe(unavailableCombination, 0, false,
        cue => cue.Scene == CommentaryScene.FreeKickAwarded).Next?.Scene != CommentaryScene.FreeKickAwarded)
    throw new InvalidDataException("A missing combination must not swallow an available free-kick announcement.");
Console.WriteLine("Foul decisions: verified combination, nonmatching free kicks and the penalty override.");

match.Reset();
var shootoutIntro = new MatchSnapshot(30000, 1, 1, MatchMode.Idle,
    new[] { new MatchSignal(1, 30000, "EventAnnouncePenalties") });
match.Observe(shootoutIntro, 0, false, _ => true);
var batchedKicks = new MatchSnapshot(30003, 1, 1, MatchMode.Idle, new[]
{
    new MatchSignal(2, 30001, "EventTakePenalty", team: "Home"),
    new MatchSignal(3, 30002, "EventShootoutScored", team: "Home"),
    new MatchSignal(4, 30002, "EventTakePenalty", team: "Away"),
    new MatchSignal(5, 30003, "EventMissedInShootout", team: "Away"),
});
if (match.Observe(batchedKicks, 1, false, _ => true).Next != null)
    throw new InvalidDataException("Do not announce the preparation for a kick whose result is already known.");
var firstBatchedKick = match.Observe(batchedKicks, 1.21, false, _ => true).Next;
if (firstBatchedKick?.Scene != CommentaryScene.ShootoutScored)
    throw new InvalidDataException("A separate later kick must not swallow the first confirmed result.");
match.MarkPlaybackStarted(firstBatchedKick, 1.21);
if (match.Observe(batchedKicks, 1.5, false, _ => true).Next?.Scene != CommentaryScene.ShootoutMissed)
    throw new InvalidDataException("Two independently confirmed kicks must both have a chance to play.");

match.Reset();
CommentaryScene? ObserveKick(string code, int clock, string team = "", string competition = "", MatchMode mode = MatchMode.Idle)
{
    var frame = new MatchSnapshot(clock, 1, 1, mode, new[] { new MatchSignal(clock, clock, code, team: team) }, competition);
    var decision = match.Observe(frame, clock, false, _ => true);
    var cue = decision.Next ?? match.Observe(frame, clock + 0.2, false, _ => true).Next;
    if (cue != null)
        match.MarkPlaybackStarted(cue, clock);
    return cue?.Scene;
}
if (ObserveKick("EventShootoutScored", 29990, "Home") != null ||
    ObserveKick("EventAnnouncePenalties", 30000) != CommentaryScene.ShootoutIntroduction ||
    ObserveKick("EventTakePenalty", 30001, "Home") != CommentaryScene.ShootoutFirstKick ||
    ObserveKick("EventShootoutScored", 30002, "Home") != CommentaryScene.ShootoutScored ||
    ObserveKick("EventShootoutScoredComment", 30002, "Home") != null ||
    ObserveKick("EventTakePenalty", 30003, "Away") != CommentaryScene.ShootoutKick ||
    ObserveKick("EventSavesPenalty", 30004, "Home") != CommentaryScene.PenaltySave ||
    ObserveKick("EventMissedInShootout", 30005, "Away") != null ||
    ObserveKick("EventTakePenalty", 30007, "Home") != CommentaryScene.ShootoutKick)
    throw new InvalidDataException("Shootout flow confused the first kick, a result, or the duplicate following a save.");

match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
if (ObserveKick("EventMissedInShootout", 30002, "Home") != CommentaryScene.ShootoutMissed ||
    ObserveKick("EventMissedInShootout", 30002, "Home") != null)
    throw new InvalidDataException("A missed kick must be announced only once.");

match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
for (var kick = 0; kick < 10; kick++)
    ObserveKick("EventShootoutScored", 30001 + kick, kick % 2 == 0 ? "Home" : "Away");
if (ObserveKick("EventTakePenalty", 30020, "Home") != CommentaryScene.ShootoutSuddenDeath ||
    ObserveKick("EventShootoutScored", 30021, "Home") != CommentaryScene.ShootoutScored ||
    ObserveKick("EventTakePenalty", 30022, "Away") != CommentaryScene.ShootoutMustScoreKick ||
    ObserveKick("EventMissedInShootout", 30023, "Away") != CommentaryScene.ShootoutLost ||
    ObserveKick("EventWinTheShootout", 30024) != null ||
    ObserveKick("EventWonCompetition", 30025, competition: "DomesticCup Final") != CommentaryScene.ShootoutTournamentWon)
    throw new InvalidDataException("Shootout flow did not distinguish sudden death, elimination or a separately confirmed trophy.");
Console.WriteLine("Shootout: verified regulation kicks, keeper saves, repeated event suppression and sudden death.");
var shootoutTracker = new PenaltyShootout();
var shootoutFrame = new MatchSnapshot(30000, 1, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
shootoutTracker.Observe(new MatchSignal(0, 30000, "EventAnnouncePenalties"), shootoutFrame, out _, out _);
for (var round = 0; round < 3; round++)
{
    shootoutTracker.Observe(new MatchSignal(round, 30001 + round * 2, "EventShootoutScored", team: "Home"),
        shootoutFrame, out _, out _);
    var awayResult = round == 0 ? "EventShootoutScored" : "EventMissedInShootout";
    shootoutTracker.Observe(new MatchSignal(round, 30002 + round * 2, awayResult, team: "Away"),
        shootoutFrame, out _, out _);
}
shootoutTracker.Observe(new MatchSignal(10, 30007, "EventTakePenalty", team: "Home"), shootoutFrame, out var deciding, out _);
shootoutTracker.Observe(new MatchSignal(11, 30008, "EventMissedInShootout", team: "Home"), shootoutFrame, out _, out var reprieve);
shootoutTracker.Observe(new MatchSignal(12, 30009, "EventTakePenalty", team: "Away"), shootoutFrame, out var mustScore, out _);
shootoutTracker.Observe(new MatchSignal(13, 30010, "EventShootoutScored", team: "Away"), shootoutFrame, out _, out var matchPoint);
shootoutTracker.Observe(new MatchSignal(14, 30011, "EventShootoutScored", team: "Home"), shootoutFrame, out var winner, out _);
if (deciding != CommentaryScene.ShootoutDecidingKick || reprieve != CommentaryScene.ShootoutReprieve ||
    mustScore != CommentaryScene.ShootoutMustScoreKick || matchPoint != CommentaryScene.ShootoutMatchPoint ||
    winner != CommentaryScene.ShootoutWon)
    throw new InvalidDataException("The shootout did not calculate the deciding kick, reprieve, match point or winner.");


shootoutTracker.Reset();
shootoutTracker.Observe(new MatchSignal(0, 30000, "EventAnnouncePenalties"), shootoutFrame, out _, out _);
for (var kick = 0; kick < 5; kick++)
    shootoutTracker.Observe(new MatchSignal(kick, 30001 + kick, "EventShootoutScored", team: kick % 2 == 0 ? "Home" : "Away"),
        shootoutFrame, out _, out _);
shootoutTracker.Observe(new MatchSignal(5, 30006, "EventShootoutScored", team: "Away"), shootoutFrame, out _, out var shootoutLevel);
if (shootoutLevel != CommentaryScene.ShootoutLevel)
    throw new InvalidDataException("A third-round equaliser in a shootout did not select its follow-up.");

match.Reset();
if (ObserveKick("EventWinTheShootout", 30050, competition: "DomesticCup SemiFinal") != CommentaryScene.ShootoutAdvances ||
    ObserveKick("EventWinTheShootout", 30051, competition: "DomesticCup SemiFinal") != null)
    throw new InvalidDataException("An explicit winner was dropped or repeated when the introduction was skipped.");
match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
ObserveKick("EventTakePenalty", 30001, "Home");
var scoredWhilePreparing = new MatchSnapshot(30002, 1, 1, MatchMode.Idle,
    new[] { new MatchSignal(2, 30002, "EventShootoutScored") });
var resultHold = match.Observe(scoredWhilePreparing, 30002, true, _ => true);
if (resultHold.Next != null || resultHold.StopCurrent ||
    match.Observe(scoredWhilePreparing, 30002.19, true, _ => true).Next != null ||
    match.Observe(scoredWhilePreparing, 30002.2, true, _ => true).Next?.Scene != CommentaryScene.ShootoutScored ||
    match.Observe(new MatchSnapshot(30002, 1, 1, MatchMode.Idle,
            new[] { new MatchSignal(3, 30002, "EventShootoutScoredComment") }), 30002.21, false, _ => true)
        .Next != null ||
    match.Observe(scoredWhilePreparing, 30002.5, false, _ => true).Next != null)
    throw new InvalidDataException("A shootout result was blocked by preparation or counted again without team details.");
match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
ObserveKick("EventTakePenalty", 30001, "Home");
match.Observe(scoredWhilePreparing, 30002, true, _ => true);
var confirmedWinner = new MatchSnapshot(30003, 1, 1, MatchMode.Idle,
    new[] { new MatchSignal(4, 30003, "EventWinTheShootout") });
if (match.Observe(confirmedWinner, 30002.1, true, _ => true).Next?.Scene != CommentaryScene.ShootoutWon ||
    match.Observe(confirmedWinner, 30002.5, false, _ => true).Next != null)
    throw new InvalidDataException("A finished shootout replayed an earlier result after the winner.");
match.Reset();
const string cupFinal = "DomesticCup Final";
if (ObserveKick("EventEndOfNinetyMinutes", 22600, competition: cupFinal) != CommentaryScene.ExtraTimeStart ||
    ObserveKick("EventKickOff", 22601, competition: cupFinal, mode: MatchMode.Highlights) != null ||
    ObserveKick("EventHalfTimeExtraTime", 26400, competition: cupFinal) != CommentaryScene.ExtraTimeInterval ||
    ObserveKick("EventKickOff", 26401, competition: cupFinal, mode: MatchMode.Highlights) != CommentaryScene.ExtraTimeSecondHalf ||
    ObserveKick("EventFinalWhistle", 30100, competition: cupFinal) != null ||
    ObserveKick("EventAnnouncePenalties", 30101, competition: cupFinal) != CommentaryScene.ShootoutIntroduction)
    throw new InvalidDataException("A tied final did not follow the extra-time and shootout route.");
match.Reset();
if (ObserveKick("EventEndOfNinetyMinutes", 22600, competition: "PremierLeague") != CommentaryScene.FullTimePremierLeagueLevel)
    throw new InvalidDataException("An ordinary league draw was mistaken for extra time.");
match.Reset();
const string cupSemiFinal = "DomesticCup SemiFinal";
if (ObserveKick("EventEndOfNinetyMinutes", 22600, competition: cupSemiFinal) != null ||
    ObserveKick("EventKickOff", 22601, competition: cupSemiFinal, mode: MatchMode.Highlights) != CommentaryScene.ExtraTimeStart)
    throw new InvalidDataException("A tied semifinal announced full time before the game showed whether play would resume.");
match.Reset();
if (ObserveKick("EventTakePenalty", 14000) != null ||
    ObserveKick("EventTakePenalty", 14000, mode: MatchMode.Highlights) != CommentaryScene.PenaltyTaken ||
    ObserveKick("EventPenaltyHitsBar", 14001, mode: MatchMode.Highlights) != CommentaryScene.PenaltyMissWoodwork)
    throw new InvalidDataException("The penalty was consumed outside a highlight, or its woodwork result lost the penalty context.");
foreach (var (code, elapsed, scene) in new[]
{
    ("EventGoalScored", 7.9, CommentaryScene.PenaltyGoal),
    ("EventGoalScored", 8.0, CommentaryScene.Goal),
    ("EventScoredPenaltyPlaced", 9.0, CommentaryScene.PenaltyGoal),
})
{
    match.Reset();
    var takenPenalty = new MatchSnapshot(16000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 16000, "EventTakePenalty", team: "Home") });
    var success = new MatchSnapshot(16005, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 16005, code, team: "Home") });
    if (match.Observe(takenPenalty, 0, false, _ => true).Next?.Scene != CommentaryScene.PenaltyTaken ||
        match.ObserveAfterGoalDetails(success, elapsed, false, _ => true).Next?.Scene != scene)
        throw new InvalidDataException("The ordinary penalty goal did not respect the take-to-goal interval or explicit result.");
    var replayedPenalty = new MatchSnapshot(16005, 1, 0, MatchMode.Replay, success.Signals);
    var expectedReplay = scene == CommentaryScene.PenaltyGoal ? CommentaryScene.PenaltyGoalReplay : CommentaryScene.GoalReplay;
    if (match.Observe(replayedPenalty, elapsed + 1, false, _ => true).Next?.Scene != expectedReplay)
        throw new InvalidDataException("The penalty goal replay used the wrong type of commentary.");
}
foreach (var (clock, home, away, competition, awayScored, expectedPosition) in new[]
{
    (20999, 1, 0, "DomesticCup Final", false, (string)null),
    (21000, 1, 1, "DomesticCup Final", true, "penaltygoalreplay/late-equaliser"),
    (21000, 1, 0, "DomesticCup Final", false, "penaltygoalreplay/late-final-lead"),
    (21000, 0, 1, "DomesticCup SemiFinal", true, "penaltygoalreplay/late-cup-lead"),
    (21000, 1, 0, "PremierLeague", false, "penaltygoalreplay/late-lead"),
    (21000, 2, 0, "PremierLeague", false, null),
})
{
    match.Reset();
    var team = awayScored ? "Away" : "Home";
    match.Observe(new MatchSnapshot(clock - 5, home - (awayScored ? 0 : 1), away - (awayScored ? 1 : 0),
        MatchMode.Highlights, new[] { new MatchSignal(1, clock - 5, "EventTakePenalty", team: team) }, competition),
        0, false, _ => true);
    match.Observe(new MatchSnapshot(clock, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(2, clock, "EventScoredPenaltyPlaced", team: team) }, competition), 1, false, _ => true);
    var latePenaltyReplay = match.Observe(new MatchSnapshot(clock, home, away, MatchMode.Replay,
        Array.Empty<MatchSignal>(), competition), 2, false, _ => true).Next;
    if (latePenaltyReplay?.Scene != CommentaryScene.PenaltyGoalReplay || latePenaltyReplay.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong penalty replay recording position at {clock}, {home}:{away}, {competition}.");
}
foreach (var (team, home, away, expected) in new[]
{
    ("", 1, 0, CommentaryScene.Penalty), ("Away", 0, 0, CommentaryScene.PenaltyBreakDeadlock),
    ("Home", 1, 1, CommentaryScene.PenaltyTakeLead), ("Away", 1, 0, CommentaryScene.PenaltyEqualiser),
    ("Home", 0, 2, CommentaryScene.PenaltyPullsOneBack), ("Away", 1, 2, CommentaryScene.PenaltyExtendLead),
})
{
    foreach (var (clock, competition, expectedPosition) in new[]
    {
        (19999, "DomesticCup Final", (string)null),
        (20000, "PremierLeague", RecordingCatalog.DefaultPosition(expected) + "/late"),
        (20000, "DomesticCup Final", Math.Abs(home - away) <= 1
            ? "penalty/final-late" : RecordingCatalog.DefaultPosition(expected) + "/late"),
    })
    {
        match.Reset();
        var take = new MatchSnapshot(clock, home, away, MatchMode.Highlights,
            new[] { new MatchSignal(1, clock, "EventAnotherPenalty", team: team, nativePenaltyContext: true) },
            competition: competition);
        var cue = match.Observe(take, 0, false, _ => true).Next;
        if (cue?.Scene != expected || cue.AudioPosition != expectedPosition)
            throw new InvalidDataException("A penalty setup selected the wrong score context or late-match recording.");
    }
}
match.Reset();
var latePenaltyAppeal = new MatchSnapshot(21250, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 21250, "EventPenaltyClaimSound") });
var appeal = match.Observe(latePenaltyAppeal, 0, false, _ => true).Next;
if (appeal?.Scene != CommentaryScene.PenaltyAppeal || appeal.AudioPosition != "penaltyappeal/late")
    throw new InvalidDataException("A late appeal did not request the late penalty appeal recording.");

var addedTimeCases = new[]
{
    (1, 1, "Three additional minutes", CommentaryScene.AddedTimeLevel, "addedtime/minutes3"),
    (0, 1, "1 minute", CommentaryScene.AddedTimeOneGoal, "addedtime/minutes1"),
    (3, 1, "裁判示意至少补时三分钟。", CommentaryScene.AddedTimeComfortable, "addedtime/minutes3"),
    (0, 0, "至少补时２分钟", CommentaryScene.AddedTimeLevel, "addedtime/minutes2"),
    (0, 0, "将补时十三分钟", CommentaryScene.AddedTimeLevel, (string)null),
    (3, 1, "10 minutes", CommentaryScene.AddedTimeComfortable, (string)null),
    (0, 0, "", CommentaryScene.AddedTimeLevel, (string)null),
};
foreach (var (home, away, text, scene, position) in addedTimeCases)
{
    match.Reset();
    var announcement = new MatchSnapshot(22600, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", text) });
    var cue = match.Observe(announcement, 0, false, _ => true).Next;
    if (cue?.Scene != scene || cue.AudioPosition != position)
        throw new InvalidDataException("The actual score or stated minutes did not select the correct stoppage-time line.");
}
Console.WriteLine("Stoppage time: verified score groups and the explicit minute positions.");
var stoppageRecordings = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
var stoppageAudio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
foreach (var position in new[]
{
    "named-fragments/added-time", "named-fragments/number/2", "named-fragments/number/10",
    "named-fragments/number/3", "named-fragments/minutes",
})
    stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, position.Replace('/', '-') + ".wav", stoppageAudio, position);
stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "only-three-minutes.wav", stoppageAudio, "addedtime/minutes3");
foreach (var (minutes, text) in new[] { (2, "至少补时两分钟"), (13, "至少补时十三分钟") })
{
    var clock = 22600;
    var announcement = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, clock, "EventTimeAddedOn", text) });
    var missing = new List<CommentaryCue>();
    var checking = new MatchCommentary(reportMissing: missing.Add);
    if (checking.Observe(announcement, 0, false, stoppageRecordings.HasRecording).Next != null ||
        missing.Count != 1 || missing[0].Scene != CommentaryScene.AddedTimeLevel)
        throw new InvalidDataException($"Only fragments and a three-minute recording cannot serve {minutes} minutes.");
}
stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "generic-added-time.wav", stoppageAudio);
foreach (var text in new[] { "至少补时两分钟", "至少补时十三分钟", "" })
{
    var announcement = new MatchSnapshot(22600, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", text) });
    var cue = new MatchCommentary().Observe(announcement, 0, false, stoppageRecordings.HasRecording).Next;
    if (cue == null || stoppageRecordings.Reserve(cue)?.Clip.Name != "generic-added-time.wav")
        throw new InvalidDataException("Only a complete generic stoppage recording may replace a missing exact line.");
}
stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "exact-two-minutes.wav", stoppageAudio, "addedtime/minutes2");
var shortAddedTime = new MatchSnapshot(22600, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", "至少补时两分钟") });
var localMinutes = new RecordingCatalog(new Random(0));
localMinutes.RegisterPosition("addedtime/minutes2");
localMinutes.Add(CommentaryScene.AddedTimeLevel, "whole-added-time.wav", stoppageAudio);
var emptyMinuteFolder = new MatchCommentary().Observe(shortAddedTime, 0, false, localMinutes.HasRecording).Next;
if (emptyMinuteFolder == null || localMinutes.Reserve(emptyMinuteFolder)?.Clip.Name != "whole-added-time.wav")
    throw new InvalidDataException("An empty minute folder must still allow the generic whole recording.");
var exactStoppage = new MatchCommentary().Observe(shortAddedTime, 0, false, stoppageRecordings.HasRecording).Next;
if (exactStoppage == null || stoppageRecordings.Reserve(exactStoppage)?.Clip.Name != "exact-two-minutes.wav")
    throw new InvalidDataException("The matching complete two-minute recording must be preferred.");
var exactUnavailable = new CommentaryCue(CommentaryScene.AddedTimeLevel, "test", 0, 0,
    "addedtime/minutes4", exactPositionOnly: true);
if (stoppageRecordings.HasRecording(exactUnavailable) || stoppageRecordings.Reserve(exactUnavailable) != null)
    throw new InvalidDataException("An exact-position query must not accept a generic recording.");
Console.WriteLine("Stoppage time: fragments do not play, complete matching recordings take priority, and missing data uses a whole generic line.");

var restartCases = new[]
{
    (1, 1, CommentaryScene.RestartLevel),
    (0, 1, CommentaryScene.RestartOneNil),
    (2, 0, CommentaryScene.RestartTwoNil),
    (1, 2, CommentaryScene.RestartTwoOne),
    (3, 2, CommentaryScene.RestartWithLead),
    (1, 3, CommentaryScene.RestartComfortableLead),
};
foreach (var (home, away, expected) in restartCases)
{
    match.Reset();
    var restart = new MatchSnapshot(14000, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 14000, "EventKickOff") });
    if (match.Observe(restart, 0, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException($"Expected a restart at {home}:{away} to select {expected}.");
}

var secondHalfCases = new[]
{
    (0, 0, CommentaryScene.HalfTimeScoreless, CommentaryScene.SecondHalfRestartLevel),
    (1, 0, CommentaryScene.HalfTimeOneGoalLead, CommentaryScene.SecondHalfRestartOneGoal),
    (1, 3, CommentaryScene.HalfTimeComfortableLead, CommentaryScene.SecondHalfRestartComfortableLead),
};
foreach (var (home, away, halftimeScene, restartScene) in secondHalfCases)
{
    var interval = new MatchSnapshot(11300, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 11300, "EventHalfTimeOneGoalDifference") });
    var restart = new MatchSnapshot(12000, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(2, 12000, "EventKickOff") });
    match.Reset();
    if (match.Observe(interval, 0, false, _ => true).Next?.Scene != halftimeScene ||
        match.Observe(restart, 8, false, _ => true).Next?.Scene != restartScene)
        throw new InvalidDataException("Expected the score to determine both the halftime and second-half lines.");
    match.Reset();
    match.MarkPlaybackStarted(match.Observe(interval, 0, false, _ => true).Next, 0);
    if (match.Observe(restart, 7.9, false, _ => true).Next != null)
        throw new InvalidDataException("A restart immediately after a halftime line should stay silent.");
    match.Reset();
    match.Observe(interval, 0, false, _ => true);
    if (match.Observe(restart, 5, false, _ => true).Next?.Scene != restartScene)
        throw new InvalidDataException("A halftime line that failed to play suppressed the second-half opening.");
    match.Reset();
    if (match.Observe(restart, 0, false, _ => true).Next?.Scene != restartScene)
        throw new InvalidDataException("A second-half restart without a halftime signal was missed.");
    var outsideHighlight = new MatchSnapshot(12001, home, away, MatchMode.Idle, Array.Empty<MatchSignal>());
    if (match.Observe(outsideHighlight, 0.5, true, _ => true).FadeCurrent)
        throw new InvalidDataException("The second-half restart was cut off when the highlight ended.");
}
match.Reset();
match.ObserveAfterGoalDetails(new MatchSnapshot(12100, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 12100, "EventGoalScored") }), 0, false, _ => true);
var restartAfterGoal = new MatchSnapshot(12105, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 12105, "EventKickOff") });
if (match.Observe(restartAfterGoal, 1, false, _ => true).Next?.Scene != CommentaryScene.RestartOneNil)
    throw new InvalidDataException("A restart following a goal was mistaken for a second-half opening.");
match.Reset();
match.ObserveAfterGoalDetails(new MatchSnapshot(11900, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 11900, "EventGoalScored") }), 0, false, _ => true);
const string kickoffCode = "EventKickOff";
var kickoffText = MatchSignal.NeedsDisplayText(kickoffCode) ? "Teams start the second half" : "";
var markedRestart = new MatchSnapshot(12000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 12000, kickoffCode, kickoffText) });
if (match.Observe(markedRestart, 1, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartOneGoal)
    throw new InvalidDataException("The game text for kickoff did not resolve an otherwise ambiguous second-half start.");

match.Reset();
match.Observe(new MatchSnapshot(11827, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 11745, "EventTeamHadBetterOfHalfWinning") }), 0, false, _ => false);
var earlySecondHalf = new MatchSnapshot(11831, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 11831, kickoffCode) });
if (match.Observe(earlySecondHalf, 1, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartOneGoal)
    throw new InvalidDataException("The first kickoff after the half summary must use the second-half announcement.");
match.Reset();
if (match.Observe(earlySecondHalf, 0, false, _ => true).Next?.Scene != CommentaryScene.RestartOneNil)
    throw new InvalidDataException("A kickoff at this clock without evidence of the interval must not be guessed.");
match.Reset();
match.Observe(new MatchSnapshot(11745, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 11745, "EventTeamHadBetterOfHalfWinning") }), 0, false, _ => false);
match.ObserveAfterGoalDetails(new MatchSnapshot(11825, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 11825, "EventGoalScored") }), 1, false, _ => true);
if (match.Observe(new MatchSnapshot(11831, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 11831, kickoffCode) }), 2, false, _ => true).Next?.Scene != CommentaryScene.RestartOneNil)
    throw new InvalidDataException("A goal after the half summary must still use the ordinary restart.");
var halfTimeSwap = new MatchSnapshot(11363, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(864, 11363, "EventTripleSubstitutionAtHalfTime", team: "Home"),
});
var secondHalfKickoff = new MatchSnapshot(11368, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(865, 11368, "EventKickOff"),
});
match.Reset();
var swapCue = match.Observe(halfTimeSwap, 0, false, _ => true).Next;
if (swapCue?.Scene != CommentaryScene.HalfTimeSubstitution)
    throw new InvalidDataException("The independent halftime substitution must have a chance to start.");
match.MarkPlaybackStarted(swapCue, 0);
if (match.Observe(secondHalfKickoff, 0.763, true, _ => true).Next != null)
    throw new InvalidDataException("The second-half kickoff cut off an audible halftime substitution.");
if (match.Observe(secondHalfKickoff, 2.5, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartLevel)
    throw new InvalidDataException("A still-current kickoff should play once after the substitution has ended.");
var repeatedSecondHalfKickoff = new MatchSnapshot(11370, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(866, 11368, "EventKickOff"),
});
if (match.Observe(repeatedSecondHalfKickoff, 3, false, _ => true).Next != null)
    throw new InvalidDataException("The same second-half kickoff was selected again.");

match.Reset();
var closeHalftimeEvents = new MatchSnapshot(11368, 0, 0, MatchMode.Highlights,
    halfTimeSwap.Signals.Concat(secondHalfKickoff.Signals).ToArray());
if (match.Observe(closeHalftimeEvents, 0, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartLevel)
    throw new InvalidDataException("An available kickoff should lead when both independent announcements are waiting.");
match.Reset();
if (match.Observe(halfTimeSwap, 0, false, cue => cue.Scene != CommentaryScene.HalfTimeSubstitution).Next != null ||
    match.Observe(secondHalfKickoff, 0.763, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartLevel)
    throw new InvalidDataException("Missing substitution audio must not suppress the kickoff.");
match.Reset();
var longSwapCue = match.Observe(halfTimeSwap, 0, false, _ => true).Next;
match.MarkPlaybackStarted(longSwapCue, 0);
match.Observe(secondHalfKickoff, 0.763, true, _ => true);
if (match.Observe(secondHalfKickoff, 5, false, _ => true).Next != null)
    throw new InvalidDataException("A kickoff that became stale while waiting must not play.");
match.Reset();
var interruptedSwap = match.Observe(halfTimeSwap, 0, false, _ => true).Next;
match.MarkPlaybackStarted(interruptedSwap, 0);
match.Observe(secondHalfKickoff, 0.763, true, _ => true);
var earlySecondHalfGoal = new MatchSnapshot(11400, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(867, 11400, "EventGoalScored") });
if (match.ObserveAfterGoalDetails(earlySecondHalfGoal, 1, true, _ => true).Next?.Scene != CommentaryScene.Goal)
    throw new InvalidDataException("A genuinely new goal must take over the halftime substitution.");
var newRestart = new MatchSnapshot(11450, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(868, 11450, "EventKickOff") });
if (match.Observe(newRestart, 20, false, _ => true).Next?.Scene != CommentaryScene.RestartOneNil)
    throw new InvalidDataException("A restart following a goal must keep its own meaning near halftime.");
match.Reset();
match.Observe(halfTimeSwap, 0, false, _ => true);
match.ObserveAfterGoalDetails(earlySecondHalfGoal, 1, false, _ => true);
if (match.Observe(newRestart, 3, false, _ => true).Next?.Scene != CommentaryScene.RestartOneNil)
    throw new InvalidDataException("Missing the actual second-half kickoff must not reclassify a later restart.");
match.Reset();
var leadingAtHalf = new MatchSnapshot(11363, 1, 0, MatchMode.Highlights, halfTimeSwap.Signals);
match.Observe(leadingAtHalf, 0, false, _ => true);
var leadingKickoff = new MatchSnapshot(11368, 1, 0, MatchMode.Highlights, secondHalfKickoff.Signals);
var kickoffLine = match.Observe(leadingKickoff, 1, false, _ => true).Next;
if (kickoffLine?.Scene != CommentaryScene.SecondHalfRestartOneGoal)
    throw new InvalidDataException("An established halftime lead must select the corresponding kickoff.");
match.MarkPlaybackStarted(kickoffLine, 1);
var slightlyLaterKickoff = new MatchSnapshot(11369, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(866, 11369, "EventKickOff") });
if (match.Observe(slightlyLaterKickoff, 3, false, _ => true).Next != null)
    throw new InvalidDataException("An adjacent repeat must not announce the same kickoff as an ordinary restart.");
match.Reset();
var aggregateHalfKickoff = new MatchSnapshot(11368, 0, 0, MatchMode.Highlights,
    closeHalftimeEvents.Signals, aggregate: (1, 2));
if (match.Observe(aggregateHalfKickoff, 0, false, _ => true).Next?.Scene != CommentaryScene.AggregateRestart)
    throw new InvalidDataException("Aggregate audio must keep the priority of the second-half kickoff.");
match.Reset();
var halfSummaryWithSwap = new MatchSnapshot(11364, 0, 0, MatchMode.Highlights,
    halfTimeSwap.Signals.Append(new MatchSignal(869, 11364, "EventHalfTimeWhistle")).ToArray());
if (match.Observe(halfSummaryWithSwap, 0, false, _ => true).Next?.Scene != CommentaryScene.HalfTimeScoreless ||
    match.Observe(halfSummaryWithSwap, 1, false, _ => true).Next?.Scene != CommentaryScene.HalfTimeSubstitution)
    throw new InvalidDataException("An independent substitution must remain eligible after a halftime summary.");
match.Reset();
var earlySummary = new MatchSnapshot(11800, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 11800, "EventTeamHadBetterOfHalfWinning") });
match.Observe(earlySummary, 0, false, _ => true);
var firstHalfLateGoal = new MatchSnapshot(11825, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 11825, "EventGoalScored") });
match.ObserveAfterGoalDetails(firstHalfLateGoal, 1, false, _ => true);
var actualHalfWhistle = new MatchSnapshot(11950, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 11950, "EventHalfTimeWhistle") });
match.Observe(actualHalfWhistle, 2, false, _ => true);
var actualHalfKickoff = new MatchSnapshot(11951, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 11951, "EventKickOff") });
if (match.Observe(actualHalfKickoff, 3, false, _ => true).Next?.Scene != CommentaryScene.SecondHalfRestartOneGoal)
    throw new InvalidDataException("The actual halftime whistle supersedes an earlier summary before a first-half goal.");
Console.WriteLine("Restarts: verified six scorelines, three second-half groups and closely spaced halftime announcements.");

foreach (var (competition, position) in new[]
{
    ("DomesticCup Final", "final"),
    ("DomesticCup SemiFinal", "semifinal"),
    ("DomesticCup Quarter Final", "quarterfinal"),
    ("Friendly", "friendly"),
    ("WorldCup Group", "national"),
    ("Club World Cup Group", "cup"),
    ("PortugueseFirst", "league"),
    ("PremierLeague", "league"),
    ("", (string)null),
})
foreach (var (home, away, scoreGroup) in new[] { (0, 0, "level"), (1, 0, "onegoal"), (0, 2, "comfortable") })
{
    match.Reset();
    var kickoff = new MatchSnapshot(12000, home, away, MatchMode.Highlights,
        new[] { new MatchSignal(1, 12000, "EventKickOff") }, competition);
    var cue = match.Observe(kickoff, 0, false, _ => true).Next;
    var expectedPosition = position == null ? null : $"secondhalfrestart/{position}/{scoreGroup}";
    if (cue == null || cue.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong second-half recording position for {competition} at {home}:{away}.");
}
foreach (var (homeScored, elapsed, isTrailing, expectedPosition) in new[]
{
    (true, 90.0, true, "restart/pulls-one-back"),
    (true, 90.01, true, (string)null),
    (false, 2.0, true, "restart/pulls-one-back"),
    (false, 2.0, false, null),
})
{
    match.Reset();
    var beforeHome = homeScored ? 0 : 2;
    var beforeAway = homeScored || !isTrailing ? 2 : 0;
    var home = beforeHome + (homeScored ? 1 : 0);
    var away = beforeAway + (homeScored ? 0 : 1);
    match.Observe(new MatchSnapshot(13999, beforeHome, beforeAway, MatchMode.Highlights, Array.Empty<MatchSignal>()),
        0, false, _ => true);
    match.ObserveAfterGoalDetails(new MatchSnapshot(14000, home, away, MatchMode.Highlights, new[] { new MatchSignal(1, 14000, "EventGoalScored") }),
        1, false, _ => true);
    var kick = new MatchSnapshot(14020, home, away, MatchMode.Highlights, new[] { new MatchSignal(2, 14020, "EventKickOff") });
    var cue = match.Observe(kick, 1 + elapsed, false, _ => true).Next;
    if (cue == null || cue.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong restart recording position after a goal at {home}:{away}, elapsed {elapsed}.");
}

match.Reset();
match.Observe(firstPass, 0, false, _ => true);
var idleWhistle = new MatchSnapshot(11250, 0, 0, MatchMode.Idle,
    new[] { new MatchSignal(30, 11250, "EventHalfTimeWhistle") });
var occupiedHalf = match.Observe(idleWhistle, 1, true, _ => true);
if (occupiedHalf.Next != null || occupiedHalf.FadeCurrent || occupiedHalf.StopCurrent)
    throw new InvalidDataException("A halftime report must not cut a sentence already playing.");
match.Reset();
var idleHalfCue = match.Observe(idleWhistle, 1, false, _ => true).Next;
if (idleHalfCue?.Scene != CommentaryScene.HalfTimeScoreless)
    throw new InvalidDataException("A confirmed halftime whistle outside highlights must play when the player is free.");
match.MarkPlaybackStarted(idleHalfCue, 1);
if (match.Observe(idleWhistle, 2, true, _ => true).FadeCurrent ||
    match.Observe(idleWhistle, 3, false, _ => true).Next != null)
    throw new InvalidDataException("The halftime line was faded or repeated during the interval.");
var laterHalfReport = new MatchSnapshot(11251, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(31, 11251, "EventHalfTimeOneGoalDifference") });
var laterHalfCue = match.Observe(laterHalfReport, 4, false, _ => true).Next;
if (laterHalfCue != null)
    throw new InvalidDataException($"A second halftime report produced extra audio: {laterHalfCue.Scene}.");
match.Reset();
var historicalWhistle = new MatchSnapshot(11250, 0, 0, MatchMode.Replay, idleWhistle.Signals);
if (match.Observe(historicalWhistle, 0, false, _ => true).Next != null)
    throw new InvalidDataException("A halftime whistle in historical replay was announced as a live event.");

match.Reset();
var noHalftimeRecording = new MatchSnapshot(11300, 0, 2, MatchMode.Highlights,
    new[] { new MatchSignal(1, 11300, "EventHalfTimeWhistle") });
if (match.Observe(noHalftimeRecording, 0, false, cue => cue.Scene == CommentaryScene.HalfTimeLevel).Next != null)
    throw new InvalidDataException("A halftime line for a different score context was selected.");
Console.WriteLine("Reference routing: verified distinct passing and halftime scenes and rejected mismatched audio.");

var repeatBacklog = new RepeatBacklog();
repeatBacklog.Replace("voice-a", new[] { new RepetitionPlanItem(CommentaryScene.Shot, "shot", 1, 1) });
var nextRepeat = repeatBacklog.Next("voice-a");
if (nextRepeat is not { Scene: CommentaryScene.Shot, Position: "shot", Remaining: 1 } ||
    repeatBacklog.Next("voice-b") != null)
    throw new InvalidDataException("Only the active voice may use an over-target position's planned batch.");
repeatBacklog.Complete("voice-a", "shot");
if (repeatBacklog.Next("voice-a") != null)
    throw new InvalidDataException("Each successfully published recording must count against the planned batch.");
var blockedAddition = new RepetitionPlanItem(CommentaryScene.Shot, "shot", 1, 2);
var allowedReplacement = new RepetitionPlanItem(CommentaryScene.Foul, "foul", 1, 0, Rotation: true, Retired: "old-foul.wav");
repeatBacklog.Replace("voice-a", new[] { blockedAddition, allowedReplacement });
bool SpaceAllows(RepetitionPlanItem item) => item.Position != "shot" || item.Retired != null;
if (repeatBacklog.Next("voice-a", SpaceAllows) != allowedReplacement || repeatBacklog.Next("voice-a") != blockedAddition ||
    repeatBacklog.Next("voice-a", _ => false) != null)
    throw new InvalidDataException("A full library must skip a blocked addition without losing it or delaying an eligible replacement.");
if (!repeatBacklog.RotatePositions("voice-a").SetEquals(new[] { "foul" }) ||
    repeatBacklog.RotatePositions("voice-b").Count != 0)
    throw new InvalidDataException("Inventory replanning can continue only uncompleted rotations of the current batch and voice.");

LegacyRecordingSamples.CheckRetiredPositions();
var historyDirectory = Directory.CreateTempSubdirectory("fm-repetition-");
try
{
    var store = new RepetitionStore(historyDirectory.FullName);
    var partialEntry = new PlaybackRepetition();
    partialEntry.BeginMatch();
    partialEntry.BeginMatch();
    if (partialEntry.Export().FinishedTotal != 0)
        throw new InvalidDataException("Silent entries must not count.");
    partialEntry.Played("live/tactics", "first", new SpokenLine("first"));
    partialEntry.Played("shot", "second");
    store.Write("partial", partialEntry.Export());
    var partial = store.Read("partial");
    if (partial is not { FinishedTotal: 1, Matches: [[_, _]] })
        throw new InvalidDataException("A partial entry must persist both started lines before the final whistle.");
    File.Delete(Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("partial") + ".json"));
    var history = new PlaybackRepetition();
    for (var completed = 0; completed < 6; completed++)
    {
        history.Played(new RecordingSelection(new Recording("same-shot.wav", null), "shot"), CommentaryScene.Shot);
        if (history.FinishedTotal != completed + 1)
            throw new InvalidDataException("Each completed run counts once, even when the terminal event repeats.");
        var beforeSignoff = history.Revision;
        history.Played(new RecordingSelection(new Recording("goodnight.wav", null), "fulltimesignoff"),
                CommentaryScene.FullTimeSignoff);
        if (history.Revision == beforeSignoff || history.FinishedTotal != completed + 1)
            throw new InvalidDataException("A closing line played after the terminal signal must update the completed match.");
        history.BeginMatch();
    }
    history.MarkRotated("voice-a");
    store.Write("test/save-a", history.Export());
    var legacyPath = Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("test/save-a") + ".json");
    var legacyState = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacyPath)).AsObject();
    legacyState.Remove("Totals");
    var originalHistory = (legacyState["SentenceMatches"] ?? legacyState["Matches"]).AsArray();
    var legacyShortWindow = new JsonArray(originalHistory.TakeLast(5).Select(match => match.DeepClone()).ToArray());
    legacyShortWindow[0].AsArray().Single(play => play["Position"].GetValue<string>() == "shot")["Statement"] = "old-projection.wav";
    legacyState["SentenceMatches"] = originalHistory.DeepClone();
    legacyState["Matches"] = legacyShortWindow;
    legacyState["RecentMatchIds"] = new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonValue.Create(105));
    File.WriteAllText(legacyPath, legacyState.ToJsonString());
    var otherCareer = new PlaybackRepetition();
    otherCareer.Played("shot", "separate.wav");
    store.Write("test/save-b", otherCareer.Export());
    var reopened = new RepetitionStore(historyDirectory.FullName);
    var reconstructed = new PlaybackRepetition();
    reconstructed.Restore(reopened.Read("test/save-a"));
    if (reconstructed.CompletedMatches != 6 ||
        !reconstructed.SentenceRotations(1).Select(item => item.RepeatedStatement).ToHashSet()
            .SetEquals(new[] { "same-shot.wav", "goodnight.wav" }) ||
        reconstructed.CanRotate("voice-a", 1) || !reconstructed.CanRotate("voice-b", 1))
        throw new InvalidDataException("Completed matches, cross-match observations and the last rotation must survive restart.");
    reconstructed.Played("shot", "same-shot.wav");
    reconstructed.Played("shot", "same-shot.wav");
    if (reconstructed.FinishedTotal != 7 ||
        reconstructed.CompletedMatches != 6)
        throw new InvalidDataException("A new playthrough counts against the six-match window after reloading old history.");
    store.Write("test/save-a", reconstructed.Export());
    var rewrittenHistory = JsonNode.Parse(File.ReadAllText(legacyPath)).AsObject();
    if (rewrittenHistory.ContainsKey("SentenceMatches") || rewrittenHistory["Matches"].AsArray().Count != 6)
        throw new InvalidDataException("History must be saved as one six-match window.");
    if (!reconstructed.CanRotate("voice-a", 1))
        throw new InvalidDataException("One completed match after restart must release the default rotation gap.");
    var olderMatch = originalHistory[0].DeepClone().AsArray();
    var olderShot = olderMatch.Single(play => play["Position"].GetValue<string>() == "shot");
    olderShot["Statement"] = "earlier-match.wav";
    olderShot["Sentence"] = "file:earlier-match.wav";
    var widerLegacyProjection = new JsonArray(new[] { olderMatch.DeepClone(), olderMatch.DeepClone() }
        .Concat(originalHistory.Select(match => match.DeepClone())).ToArray());
    legacyState["FinishedTotal"] = 8;
    legacyState["Matches"] = widerLegacyProjection;
    File.WriteAllText(legacyPath, legacyState.ToJsonString());
    var wider = new PlaybackRepetition { CrossMatchWindow = 8 };
    wider.Restore(reopened.Read("test/save-a"));
    if (wider.CompletedMatches != 8 || wider.SentenceRotations(0.25)
        .Single(candidate => candidate.RepeatedStatement == "earlier-match.wav").Share != 0.25)
        throw new InvalidDataException("If the old Matches window is wider, preserve its earlier matches before the authoritative sentence observations.");
    wider.CrossMatchWindow = 6;
    if (wider.CompletedMatches != 6 || !wider.SentenceRotations(0.25)
        .Any(candidate => candidate.RepeatedStatement == "earlier-match.wav"))
        throw new InvalidDataException("Trimming recent history must preserve the cumulative count.");
    store.Write("test/save-a", reconstructed.Export());
    var beforeSwitch = reconstructed.Revision;
    reconstructed.Restore(reopened.Read("test/save-b"));
    if (reconstructed.CompletedMatches != 1 || reconstructed.SentenceRotations(1).Length != 0 ||
        reconstructed.Revision == beforeSwitch || !reconstructed.CanRotate("voice-a", 1) || reopened.Read(null) != null)
        throw new InvalidDataException("Switching saves must not reuse another save's evidence, rotation gap or in-flight plan.");
    var files = historyDirectory.GetFiles();
    if (files.Length != 2 || files.Any(file => file.Extension != ".json" || file.Name.Length != 69 ||
        File.ReadAllText(file.FullName).Contains("private-name", StringComparison.Ordinal) ||
        File.ReadAllText(file.FullName).Contains("unfinished", StringComparison.Ordinal)))
        throw new InvalidDataException("Only completed general recordings should be stored, under an opaque save key.");
    var pathA = Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("test/save-a") + ".json");
    var invalidTotal = reconstructed.Export() with { Totals = new SentenceTotal[] { null } };
    store.Write("test/save-a", invalidTotal);
    if (reopened.TryRead("test/save-a", out _))
        throw new InvalidDataException("Reject invalid cumulative entries without overwriting history.");
    File.WriteAllText(pathA, "{");
    if (reopened.Read("test/save-a") != null || reopened.Read("test/save-b") == null)
        throw new InvalidDataException("A corrupt history must not affect another save.");

    var shared = new PlaybackRepetition();
    shared.Played("shot", "shared-voice.wav");
    if (shared.FinishedTotal != 1)
        throw new InvalidDataException("The first completed fixture must be recorded.");
    store.Write("library-a", shared.Export());
    var sharedPath = Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("library-a") + ".json");
    var oldSharedState = JsonNode.Parse(File.ReadAllText(sharedPath)).AsObject();
    oldSharedState["CompletedFixtures"] = new JsonArray(JsonValue.Create("17.json"));
    File.WriteAllText(sharedPath, oldSharedState.ToJsonString());
    var anotherSave = new PlaybackRepetition();
    anotherSave.Restore(store.Read("library-a"));
    anotherSave.Played("shot", "shared-voice.wav");
    if (anotherSave.FinishedTotal != 2 ||
        anotherSave.CompletedMatches != 2 || store.Read("library-b") != null)
        throw new InvalidDataException("A fully replayed fixture must count, while repeated signals in one visit must not.");
}
finally
{
    foreach (var file in historyDirectory.GetFiles())
        file.Delete();
    historyDirectory.Delete();
}

var missingAudio = new MissingAudio();
var adaptiveRetry = new AdaptiveRetry();
AdaptiveBatchCheck.CheckRetry();
if (AdaptiveRetry.PauseReason(new InvalidDataException()) != null ||
    AdaptiveRetry.PauseReason(new System.Text.Json.JsonException()) != null)
    throw new InvalidDataException("One rejected draft must not pause other repairs.");
if (!adaptiveRetry.MayAttempt(0) || adaptiveRetry.Failed(0) || adaptiveRetry.MayAttempt(29) ||
    !adaptiveRetry.MayAttempt(30) || adaptiveRetry.Failed(30) || !adaptiveRetry.MayAttempt(60) ||
    !adaptiveRetry.Failed(60) || adaptiveRetry.MayAttempt(3600))
    throw new InvalidDataException("A failing adaptive job must pause permanently after three batches until it is reset.");
adaptiveRetry.Reset();
if (!adaptiveRetry.MayAttempt(60))
    throw new InvalidDataException("Changing configuration must allow a fresh adaptive attempt.");
var detectedAbsence = new MatchCommentary(reportMissing: cue => missingAudio.Record("test-voice", cue));
foreach (var clock in new[] { 600, 800 })
    detectedAbsence.Observe(new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(clock, clock, "EventKeyChallenge") }), clock, false, _ => false);
detectedAbsence.Observe(new MatchSnapshot(900, 0, 0, MatchMode.Idle,
    new[] { new MatchSignal(900, 900, "EventKeyChallenge") }), 900, false, _ => false);
detectedAbsence.Observe(new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1000, 1000, "EventKeyChallenge") }), 1000, false, _ => true);
if (missingAudio.Entries.Single() is not { VoiceKey: "test-voice", Scene: CommentaryScene.ImportantChallenge,
        Position: "importantchallenge", Encounters: 2 })
    throw new InvalidDataException("The same eligible missing scene must be counted twice as one voice-specific entry.");
foreach (var legacyPosition in new[] { "names/team/test", "named-fragments/number/2" })
    if (missingAudio.Record("test-voice", new CommentaryCue(CommentaryScene.AddedTimeLevel, "test", 600, 0, legacyPosition)))
        throw new InvalidDataException("Legacy fragments must never become new recording requests.");
var firstMissing = missingAudio.Next("test-voice");
if (firstMissing is not { Encounters: 2 } || missingAudio.Next("other-voice") != null)
    throw new InvalidDataException("Only the matching voice may pick up a recorded absence.");
if (missingAudio.Next("test-voice", position => position != "importantchallenge") != null ||
    missingAudio.Next("test-voice") != firstMissing)
    throw new InvalidDataException("A missing position suspended for capacity must stay registered and be eligible again when the restriction is cleared.");
var adaptiveFolder = Directory.CreateTempSubdirectory("fm-ai-adaptive-check-");
try
{
    var adaptiveCache = new BaseVoiceCache(adaptiveFolder.FullName, TimeSpan.Zero);
    var synthesisCalls = 0;
    using (var canceledAfterWriting = new CancellationTokenSource())
    {
        try
        {
            await AdaptiveRecordingCheck.DraftAsync(adaptiveCache, "test-voice", firstMissing.Value,
                (request, _, _) =>
                {
                    canceledAfterWriting.Cancel();
                    return Task.FromResult(new BaseVoiceLine(request.Scene, "漂亮的抢断！", request.Position, "利落。"));
                }, (_, _) =>
                {
                    synthesisCalls++;
                    throw new InvalidOperationException("A canceled writing task reached the speech service.");
                }, canceledAfterWriting.Token);
            throw new InvalidOperationException("A canceled draft continued after writing finished.");
        }
        catch (OperationCanceledException) when (canceledAfterWriting.IsCancellationRequested) { }
    }
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
            (request, _, _) => Task.FromResult(AdaptiveLineWriter.Parse(request.Scene, request.Position, "{}")),
            (_, _) =>
            {
                synthesisCalls++;
                throw new InvalidOperationException("Invalid wording reached the speech service.");
            }, default);
        throw new InvalidOperationException("Incomplete writing unexpectedly succeeded.");
    }
    catch (InvalidDataException) { }
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
            (request, _, _) => Task.FromResult(new BaseVoiceLine(request.Scene, " 已有台词。 ", request.Position, "自然地报出。")),
            (_, _) =>
            {
                synthesisCalls++;
                throw new InvalidOperationException("A duplicate line reached the speech service.");
            }, default, existingStatements: new[] { "已有台词。" });
        throw new InvalidOperationException("Duplicate writing unexpectedly succeeded.");
    }
    catch (InvalidDataException) { }
    var prepared = await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
        (missing, _, _) => Task.FromResult(new BaseVoiceLine(missing.Scene, "这一脚把球断了下来！", missing.Position,
            "球权突然易手，利落而有精神。")),
        (_, _) =>
        {
            synthesisCalls++;
            return Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000));
        }, default);
    if (synthesisCalls != 1 || prepared.Recording == null || !missingAudio.Complete(firstMissing.Value) ||
        missingAudio.Next("test-voice") != null)
        throw new InvalidDataException("Repeated absences must produce only one recording and clear the same pending item.");
    var adaptiveCatalog = new RecordingCatalog(new Random(0));
    adaptiveCatalog.Add(prepared.Line.Scene, prepared.Recording, prepared.Line.Position);
    var nextEvent = new MatchSnapshot(1100, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1100, 1100, "EventKeyChallenge") });
    if (detectedAbsence.Observe(nextEvent, 1100, false, adaptiveCatalog.HasRecording).Next is not { } resolved ||
        adaptiveCatalog.Select(resolved)?.Name != prepared.Recording.Name)
        throw new InvalidDataException("A later event in the same match must use the recording after successful preparation.");
    var reopenedAdaptive = new RecordingCatalog(new Random(0));
    using (var reopenedRun = new BaseVoiceRun(new BaseVoiceCache(adaptiveFolder.FullName), "test-voice",
        Array.Empty<BaseVoiceLine>(), includeAdaptive: true))
    {
        await reopenedRun.Completion;
        var reopenedProgress = reopenedRun.DrainInto(reopenedAdaptive);
        if (reopenedProgress is not { Ready: 0, Generated: 0 } ||
            reopenedAdaptive.Select(CommentaryScene.ImportantChallenge)?.Name != prepared.Recording.Name)
            throw new InvalidDataException("A restarted player must find saved adaptive audio without counting it as starter audio.");
    }
    using (var repeatedRead = new BaseVoiceRun(new BaseVoiceCache(adaptiveFolder.FullName), "test-voice",
        Array.Empty<BaseVoiceLine>(), includeAdaptive: true))
    {
        await repeatedRead.Completion;
        repeatedRead.DrainInto(reopenedAdaptive);
        if (reopenedAdaptive.Count != 1 || reopenedAdaptive.RecordingCount(prepared.Line.Position) != 1)
            throw new InvalidDataException("Reading a recording already published to the current library must not create a duplicate candidate.");
    }
    var otherAdaptiveVoice = new BaseVoiceCache(adaptiveFolder.FullName).ReadAdaptive("other-voice");
    if (otherAdaptiveVoice.Count != 0)
        throw new InvalidDataException("A different voice must not read the saved adaptive recording.");
    var indexFolder = Path.Combine(adaptiveFolder.FullName, BaseVoiceCache.VoiceKey("test-voice"));
    File.WriteAllText(Path.Combine(indexFolder, "invalid.adaptive.json"), "{");
    adaptiveCache.RememberLastVoice("test-voice");
    var restoredAdaptive = new BaseVoiceCache(adaptiveFolder.FullName).ReadLastVoice(Array.Empty<BaseVoiceLine>());
    if (restoredAdaptive is not { StarterComplete: true, Catalog.Count: 1 } ||
        restoredAdaptive?.Catalog.Select(CommentaryScene.ImportantChallenge)?.Name != prepared.Recording.Name)
        throw new InvalidDataException("A damaged adaptive index must not interrupt other valid recordings or starter readiness.");
    var wavePath = Path.Combine(indexFolder, prepared.Recording.Name);
    var waveBytes = File.ReadAllBytes(wavePath);
    adaptiveCache.SetGeneralCapacity(waveBytes.Length);
    var draftsWhenFull = 0;
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
            (_, _, _) =>
            {
                draftsWhenFull++;
                throw new InvalidOperationException("The full library still asked for a draft.");
            }, (_, _) => throw new InvalidOperationException("The full library still asked for speech."), default);
        throw new InvalidOperationException("A full library unexpectedly accepted new audio.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
    if (draftsWhenFull != 0 || !File.ReadAllBytes(wavePath).SequenceEqual(waveBytes))
        throw new InvalidDataException("The full library must keep the existing file without incurring a model call.");
    adaptiveCache.SetGeneralCapacity(waveBytes.Length * 2);
    var separateNameLibrary = Path.Combine(adaptiveFolder.FullName, "shared-names", BaseVoiceCache.VoiceKey("test-voice"));
    Directory.CreateDirectory(separateNameLibrary);
    File.WriteAllBytes(Path.Combine(separateNameLibrary, "sample-name.wav"), new byte[waveBytes.Length * 3]);
    var capacity = new AdaptiveCapacity();
    var capacityProfile = ("test-voice", "writer-endpoint", "writer-model");
    capacity.Reset("test-voice", "writer-endpoint", "writer-model");
    var capacityWrites = 0;
    var capacitySpeech = 0;
    var overflow = await AdaptiveRecordingCheck.DraftAsync(adaptiveCache, "test-voice", firstMissing.Value,
        (request, _, _) =>
        {
            capacityWrites++;
            return Task.FromResult(new BaseVoiceLine(request.Scene, "新一句稍长的说法。", request.Position, "自然。"));
        }, (_, _) =>
        {
            capacitySpeech++;
            return Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0, 2, 0 }), 24000));
        }, default);
    try
    {
        adaptiveCache.TryCommitAdaptive("test-voice", overflow, null, default);
        throw new InvalidOperationException("A recording exceeding the remaining capacity was accepted.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity)
    {
        // Settings can reopen before the background result is observed.
        capacity.Reset("test-voice", "writer-endpoint", "writer-model");
        if (!capacity.Defer(capacityProfile, overflow.Line.Position, null, overflow))
            throw new InvalidDataException("A same-profile result must remain eligible for reuse after settings reload.");
    }
    if (Directory.GetFiles(indexFolder, "*.wav").Length != 1 ||
        !File.ReadAllBytes(wavePath).SequenceEqual(waveBytes) || capacity.Allows(overflow.Line.Position, null) ||
        capacity.Allows("another-missing-position", null) ||
        !capacity.Allows(overflow.Line.Position, prepared.Recording.Name))
        throw new InvalidDataException("Exceeding the limit after synthesis must leave the existing audio intact.");
    var secondAdaptive = await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
        (request, _, _) => Task.FromResult(new BaseVoiceLine(request.Scene, "又一次把球断下来了。", request.Position, "自然。")),
        (_, _) => Task.FromResult(waveBytes), default);
    if (secondAdaptive.Recording == null || Directory.GetFiles(indexFolder, "*.wav").Length != 2)
        throw new InvalidDataException("An audio file fitting the remaining bytes must not be blocked by the separate name library.");

    Task<BaseVoiceLine> WriteReplacement(MissingRecording request, IReadOnlyList<string> _, CancellationToken __) =>
        Task.FromResult(new BaseVoiceLine(request.Scene, "看准这一下，球权换人了！", request.Position, "自然。"));
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => Task.FromResult(new byte[12]), default, retired: prepared.Recording.Name);
        throw new InvalidOperationException("Invalid replacement audio was accepted.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.InvalidAudio) { }
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0, 2, 0 }), 24000)),
            default, retired: prepared.Recording.Name);
        throw new InvalidOperationException("A replacement larger than its available space was accepted.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
    if (!File.ReadAllBytes(wavePath).SequenceEqual(waveBytes) || adaptiveCache.ReadAdaptive("test-voice").Count != 2)
        throw new InvalidDataException("A failed replacement must keep the old file and its index readable.");
    try
    {
        await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => throw new InvalidOperationException("A clip without an adaptive index must never be replaced."),
            default, retired: "starter.wav");
        throw new InvalidOperationException("A starter or unknown clip was accepted for replacement.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
    var oldIndex = File.ReadAllBytes(wavePath + ".adaptive.json");
    var replaced = await AdaptiveRecordingCheck.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
        (_, _) => Task.FromResult(waveBytes), default, retired: prepared.Recording.Name);
    var resultingClips = new BaseVoiceCache(adaptiveFolder.FullName).ReadAdaptive("test-voice");
    if (File.Exists(wavePath) || File.Exists(wavePath + ".adaptive.json") ||
        !resultingClips.Select(item => item.Recording.Name).ToHashSet()
            .SetEquals(new[] { secondAdaptive.Recording.Name, replaced.Recording.Name }) ||
        Directory.GetFiles(indexFolder, "*.wav").Sum(file => new FileInfo(file).Length) != waveBytes.Length * 2)
        throw new InvalidDataException("An indexed replacement at capacity must survive restart and retire only the nominated clip.");

    var newPath = Path.Combine(indexFolder, replaced.Recording.Name);
    var replacementIndex = File.ReadAllBytes(newPath + ".adaptive.json");
    var abandonedWave = newPath + $".adaptive-{int.MaxValue}-{Guid.NewGuid():N}.tmp";
    var abandonedIndex = abandonedWave + ".json";
    var liveTemporary = newPath + $".adaptive-{Environment.ProcessId}-{Guid.NewGuid():N}.tmp";
    var unrelatedTemporary = Path.Combine(indexFolder, "unrelated.tmp");
    File.WriteAllBytes(abandonedWave, waveBytes);
    File.WriteAllBytes(abandonedIndex, replacementIndex);
    File.WriteAllBytes(liveTemporary, waveBytes);
    File.WriteAllBytes(unrelatedTemporary, waveBytes);
    File.WriteAllBytes(wavePath, waveBytes);
    File.WriteAllBytes(wavePath + ".adaptive.json", oldIndex);
    File.Delete(newPath);
    var shutDownBeforeAudio = new BaseVoiceCache(adaptiveFolder.FullName).ReadAdaptive("test-voice");
    if (!shutDownBeforeAudio.Select(item => item.Recording.Name).ToHashSet()
        .SetEquals(new[] { secondAdaptive.Recording.Name, prepared.Recording.Name }))
        throw new InvalidDataException("Restarting before the replacement audio is committed must preserve the prior recording.");
    if (File.Exists(abandonedWave) || File.Exists(abandonedIndex) || !File.Exists(liveTemporary) || !File.Exists(unrelatedTemporary))
        throw new InvalidDataException("Startup should reclaim only recognized staging files left by an exited process.");
    File.WriteAllBytes(newPath, new byte[] { 1, 2, 3 });
    if (new BaseVoiceCache(adaptiveFolder.FullName).ReadAdaptive("test-voice").Count != 2 || !File.Exists(wavePath) ||
        File.Exists(newPath))
        throw new InvalidDataException("A damaged replacement file cannot cause startup to discard the good previous recording.");
    File.WriteAllBytes(newPath, waveBytes);
    File.WriteAllBytes(newPath + ".adaptive.json", replacementIndex);
    var shutDownAfterAudio = new BaseVoiceCache(adaptiveFolder.FullName).ReadAdaptive("test-voice");
    if (File.Exists(wavePath) || !shutDownAfterAudio.Select(item => item.Recording.Name).ToHashSet()
        .SetEquals(new[] { secondAdaptive.Recording.Name, replaced.Recording.Name }))
        throw new InvalidDataException("Restarting after a valid replacement is committed must reclaim the retired file.");

    var rotationLock = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    rotationLock.Offer("test-voice", adaptiveCatalog, complete: true);
    var queue = new MatchCommentary();
    bool HasQueuedAudio(CommentaryCue cue) => rotationLock.ForCue(cue, "test-voice").HasRecording(cue);
    var queuedSnapshot = new MatchSnapshot(1500, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1500, 1500, "EventKeyChallenge") });
    queue.Observe(queuedSnapshot, 1500, true, HasQueuedAudio);
    if (!queue.HasQueuedRecording(prepared.Line.Position, prepared.Recording.Name) ||
        queue.HasQueuedRecording("shot", prepared.Recording.Name))
        throw new InvalidDataException("Only the matching pending cue should protect its candidate from replacement.");
    queue.Observe(queuedSnapshot, 1501, false, HasQueuedAudio);
    if (queue.HasQueuedRecording(prepared.Line.Position, prepared.Recording.Name))
        throw new InvalidDataException("Completing a pending cue must let the rotation release its queue protection.");
    rotationLock.PublishRecording("test-voice", replaced.Line, replaced.Recording, prepared.Recording.Name);
    if (rotationLock.ForMatch("test-voice").ContainsRecording(prepared.Line.Position, prepared.Recording.Name) ||
        !rotationLock.ForMatch("test-voice").ContainsRecording(replaced.Line.Position, replaced.Recording.Name))
        throw new InvalidDataException("Future cues should see the new adaptive audio and never select the retired one.");

    adaptiveCache.SetGeneralCapacity(waveBytes.Length * 4);
    var starterLine = new BaseVoiceLine(replaced.Line.Scene, "打底录音。", replaced.Line.Position, "自然。");
    Recording starterRecording = null;
    await adaptiveCache.PrepareAsync("test-voice", new[] { starterLine }, (_, _) => Task.FromResult(waveBytes),
        publish: (_, clip) => starterRecording = clip);
    var starterPath = Path.Combine(indexFolder, starterRecording.Name);
    var promoteLine = new BaseVoiceLine(replaced.Line.Scene, "比赛到了变化的时候！", replaced.Line.Position, "自然。");
    var standbyUpdate = await adaptiveCache.PrepareAdaptiveAudio(promoteLine, (_, _) => Task.FromResult(waveBytes), default);
    adaptiveCache.TryCommitAdaptive("test-voice", standbyUpdate, null, default, starterRecording.Name);
    var afterStandbyRestart = new RecordingCatalog(new Random(0));
    var reopenedCache = new BaseVoiceCache(adaptiveFolder.FullName);
    reopenedCache.ReadAvailable("test-voice", new[] { starterLine },
        (line, clip) => afterStandbyRestart.Add(line.Scene, clip, line.Position));
    foreach (var (line, clip) in reopenedCache.ReadAdaptive("test-voice"))
        afterStandbyRestart.Add(line.Scene, clip, line.Position);
    if (!File.Exists(starterPath) || afterStandbyRestart.Count != 4 ||
        afterStandbyRestart.RecordingCount(replaced.Line.Position) != 3 ||
        afterStandbyRestart.IsRegularCandidate(replaced.Line.Position, starterRecording.Name))
        throw new InvalidDataException("A restarted library must retain a promoted starter's backing audio and standby rule.");
    adaptiveCache.SetGeneralCapacity(waveBytes.Length * 4 + overflow.Bytes.Length);
    capacity.Reset("test-voice", "writer-endpoint", "writer-model");
    var deferredAudio = capacity.Waiting(overflow.Line.Position, null);
    capacity.Reset("test-voice", "writer-endpoint", "writer-model");
    if (!capacity.Allows(overflow.Line.Position, null) || deferredAudio != overflow ||
        adaptiveCache.TryCommitAdaptive("test-voice", deferredAudio, null, default) == null || capacityWrites != 1 || capacitySpeech != 1)
        throw new InvalidDataException("Reloading the same model configuration must save held audio without calling the services again.");
    capacity.Complete(capacityProfile, overflow.Line.Position, null);
    if (capacity.Waiting(overflow.Line.Position, null) != null)
        throw new InvalidDataException("A same-profile success after settings reload must clear its held recording.");
    capacity.Defer(capacityProfile, overflow.Line.Position, starterRecording.Name, overflow);
    capacity.Reset("other-voice", "writer-endpoint", "writer-model");
    if (capacity.Defer(capacityProfile, overflow.Line.Position, starterRecording.Name, overflow) ||
        capacity.Waiting(overflow.Line.Position, starterRecording.Name) != null || capacity.HasBlocked)
        throw new InvalidDataException("Changing the voice must discard audio and capacity restrictions from the old profile.");
}
finally
{
    adaptiveFolder.Delete(recursive: true);
}

var skipped = new System.Collections.Generic.List<(CommentaryScene Scene, string Reason)>();
var traceableMatch = new MatchCommentary((cue, reason) => skipped.Add((cue.Scene, reason)));
if (traceableMatch.Observe(firstPass, 0, false, _ => false).Next != null ||
    !skipped.Contains((CommentaryScene.ForwardPass, "缺少适用录音")))
    throw new InvalidDataException("A missing recording was not reported.");
traceableMatch.Reset();
traceableMatch.Observe(firstPass, 0, true, _ => true);
if (traceableMatch.Observe(firstPass, 1.26, false, _ => true).Next != null ||
    !skipped.Contains((CommentaryScene.ForwardPass, "待播已过期")))
    throw new InvalidDataException("An expired recording was not reported.");
var droppedAtCapacity = new List<int>();
var fullQueue = new MatchCommentary((cue, reason) =>
{
    if (reason == "待播队列已满")
        droppedAtCapacity.Add(cue.Clock);
});
var sevenPasses = new MatchSnapshot(107, 0, 0, MatchMode.Highlights, Enumerable.Range(101, 7)
    .Select(clock => new MatchSignal(clock, clock, "EventPassShortLeft")).ToArray());
if (fullQueue.Observe(sevenPasses, 0, true, _ => true).Next != null ||
    !droppedAtCapacity.SequenceEqual(new[] { 101 }))
    throw new InvalidDataException("The queue did not evict exactly its oldest item at capacity.");
for (var clock = 102; clock <= 107; clock++)
{
    if (fullQueue.Observe(sevenPasses, 0.5, false, _ => true).Next?.Clock != clock)
        throw new InvalidDataException("Equal-priority commentary did not leave a full queue in order.");
}
if (fullQueue.Observe(sevenPasses, 0.5, false, _ => true).Next != null)
    throw new InvalidDataException("More than six items survived the queue limit.");
traceableMatch.Reset();
traceableMatch.ObserveAfterGoalDetails(goal, 0, false, _ => true);
if (traceableMatch.Observe(replayFromGoal, 1, false, cue => cue.Scene != CommentaryScene.EarlyGoalReplay).Next != null ||
    !skipped.Contains((CommentaryScene.EarlyGoalReplay, "缺少适用录音")))
    throw new InvalidDataException("A recognized replay with no audio was not reported.");
Console.WriteLine("Playback evidence: verified missing and expired recordings are reported separately.");

match.Reset();
var playedPass = match.Observe(firstPass, 0, false, _ => true).Next;
match.MarkPlaybackStarted(playedPass, 0);
var tooSoonPass = new MatchSnapshot(150, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(29, 150, "EventPassShortForward") });
var resumedPass = new MatchSnapshot(151, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(30, 151, "EventPassShortForward") });
if (match.Observe(tooSoonPass, 17.99, false, _ => true).Next != null ||
    match.Observe(resumedPass, 18, false, _ => true).Next?.Scene != CommentaryScene.ForwardPass)
    throw new InvalidDataException("Routine build-up was not suppressed for eighteen seconds after actual playback.");
match.Reset();
var pressureCue = match.Observe(new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventPressurePaysOff") }), 0, false, _ => true).Next;
match.MarkPlaybackStarted(pressureCue, 0);
if (match.Observe(new MatchSnapshot(1001, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 1001, "EventSittingBack") }), 24.99, false, _ => true).Next != null ||
    match.Observe(new MatchSnapshot(1002, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 1002, "EventSittingBack") }), 25, false, _ => true).Next?.Scene != CommentaryScene.SittingBack)
    throw new InvalidDataException("Match-flow commentary did not observe the twenty-five-second interval.");
match.Reset();
var initialShot = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventShotHitsPost") });
match.MarkPlaybackStarted(match.Observe(initialShot, 0, false, _ => true).Next, 0);
var shortGapActions = new MatchSnapshot(1010, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1009, "EventCrossIt"), new MatchSignal(3, 1010, "EventFoulPush") });
if (match.Observe(shortGapActions, 0.1, false, _ => true).Next != null ||
    match.Observe(shortGapActions, 0.2, false, _ => true).Next?.Scene != CommentaryScene.PushFoul ||
    match.Observe(shortGapActions, 0.3, false, _ => true).Next != null)
    throw new InvalidDataException("The short playback gap did not queue a foul and discard a time-sensitive cross.");

var shotBeforeMiss = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventDefaultShot") });
var pairedMissSignals = new[]
{
    new MatchSignal(2, 1006, "EventShotJustOver"),
    new MatchSignal(3, 1006, "EventSoloGoalMissed"),
    new MatchSignal(4, 1006, "EventRestartGoalKick"),
    new MatchSignal(5, 1006, "EventFoulTrip"),
};
foreach (var (available, expected) in new[]
{
    (true, CommentaryScene.BigMiss), (false, CommentaryScene.ShotMissSequence),
})
{
    match.Reset();
    match.Observe(shotBeforeMiss, 0, false, _ => true);
    var twoReports = new MatchSnapshot(1006, 0, 0, MatchMode.Highlights, pairedMissSignals);
    var miss = match.Observe(twoReports, 1, false, cue => available || cue.Scene != CommentaryScene.BigMiss).Next;
    if (miss?.Scene != expected)
        throw new InvalidDataException("Two reports for one missed shot did not select the most specific available line.");
    match.MarkPlaybackStarted(miss, 1);
    var tail = match.Observe(twoReports, 2, false, _ => true).Next;
    if (tail?.Scene is CommentaryScene.ShotMissSequence or CommentaryScene.BigMiss)
        throw new InvalidDataException("Two reports for one missed shot were both played.");
}
match.Reset();
match.Observe(shotBeforeMiss, 0, false, _ => true);
var firstMissReport = new MatchSnapshot(1006, 0, 0, MatchMode.Highlights, pairedMissSignals.Take(1).ToArray());
match.MarkPlaybackStarted(match.Observe(firstMissReport, 1, false, _ => true).Next, 1);
var lateMissReport = new MatchSnapshot(1006, 0, 0, MatchMode.Highlights, pairedMissSignals.Skip(1).Take(1).ToArray());
if (match.Observe(lateMissReport, 2, false, _ => true).Next != null)
    throw new InvalidDataException("A delayed second report replayed an already announced missed shot.");

await GameDataCheck.Run();
GamePlayerCheck.Run();
await UsageCheck.Run();
await ModelConnectionCheck.Run();
SettingsCheck.Run();
var configDirectory = Directory.CreateTempSubdirectory("fm-ai-config-");
try
{
    var configPath = Path.Combine(configDirectory.FullName, "config.json");
    File.WriteAllText(configPath, """
        {
          "enabled": true,
          "textModels": [{"id":"a","name":"First","model":"test-a","endpoint":"https://example.invalid/v1/chat/completions","apiKey":"sample-only"},{"id":"b","name":"Second","model":"test-b","endpoint":"http://localhost/v1/chat/completions"}],
          "voiceProfiles": [
            {"id":"voice","name":"Voice","voice":"sample","provider":"doubao-voice","apiKey":"voice-sample-only"},
            {"id":"voice-alt","name":"Other voice","voice":"sample-alt","style":"excited","provider":"doubao-voice","apiKey":"other-sample-only"}
          ],
          "activeTextModel": "a",
          "activeVoiceProfile": "voice",
          "nameLibraryCapacityMb": 0,
          "untouched": {"limit": 256}
        }
        """);
    var loaded = PluginConfiguration.Load(configPath);
    if (!loaded.Enabled || loaded.ActiveTextModel != "a" || loaded.TextModels.Count != 2 ||
        loaded.ActiveVoiceProfile != "voice" || loaded.VoiceProfiles.Count != 2 ||
        loaded.SelectedTextModel is not { Model: "test-a", Endpoint: "https://example.invalid/v1/chat/completions", ApiKey: "sample-only" } ||
        loaded.SelectedVoice is not { Provider: "doubao-voice", Voice: "sample" } ||
        loaded.SelectedVoice.VoiceSignature.Contains(loaded.SelectedVoice.ApiKey, StringComparison.Ordinal))
        throw new InvalidDataException("The configuration did not load the existing choices.");
    using var fakeTextClient = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
    {
        var sent = JsonNode.Parse(await request.Content.ReadAsStringAsync());
        if (request.Method != System.Net.Http.HttpMethod.Post ||
            request.RequestUri.AbsoluteUri != loaded.SelectedTextModel.Endpoint ||
            request.Headers.Authorization?.Parameter != "sample-only" ||
            sent["model"].GetValue<string>() != "test-a" || sent["messages"].AsArray().Count != 1 || sent["messages"][0]["content"].GetValue<string>() != "写一句开球解说")
            throw new InvalidDataException("The configured text-writing model did not receive the expected request.");
        return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new System.Net.Http.StringContent("""{"choices":[{"message":{"content":"哨响了，比赛开始。"}}]}"""),
        };
    }));
    using var rejectingClient = new HttpClient(new TestHttpHandler(async req =>
        JsonNode.Parse(await req.Content.ReadAsStringAsync())["model"].GetValue<string>() == "test-b"
        ? new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"补录恢复"}}]}""")
        }
        : new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"code":"invalid_model","message":"sample-only"}}""")
        }));
    var recoveringWriter = new TextModelClient(rejectingClient);
    try
    {
        await recoveringWriter.WriteAsync(loaded.SelectedTextModel, "补录测试");
        throw new InvalidDataException("The rejected write unexpectedly succeeded.");
    }
    catch (HttpRequestException error)
    {
        var reason = AdaptiveRetry.PauseReason(error);
        if (reason == null || !reason.Contains("test-a") || !reason.Contains("400") || reason.Contains("sample-only"))
            throw new InvalidDataException("A rejected write must identify the actual model and status without secrets.");
    }
    var writtenLine = await new TextModelClient(fakeTextClient).WriteAsync(loaded.SelectedTextModel, "写一句开球解说");
    if (writtenLine != "哨响了，比赛开始。")
        throw new InvalidDataException("The text-writing response did not supply the generated line.");
    var expectedConfig = JsonNode.Parse(File.ReadAllText(configPath));
    expectedConfig["activeTextModel"] = "b";
    var selected = PluginConfiguration.Select(configPath, ModelChoices.Text, "b");
    if (await recoveringWriter.WriteAsync(PluginConfiguration.Load(configPath).SelectedTextModel, "补录测试") != "补录恢复")
        throw new InvalidDataException("The existing writer must resume with the reloaded model.");
    var saved = JsonNode.Parse(File.ReadAllText(configPath));
    if (selected.ActiveTextModel != "b" || selected.SelectedVoice.VoiceSignature != loaded.SelectedVoice.VoiceSignature ||
        !JsonNode.DeepEquals(saved, expectedConfig))
        throw new InvalidDataException("Saving a text choice changed the voice or other settings.");
    expectedConfig["activeVoiceProfile"] = "voice-alt";
    PluginConfiguration.Select(configPath, ModelChoices.Voice, "voice-alt");
    var reopenedConfig = PluginConfiguration.Load(configPath);
    if (reopenedConfig.SelectedVoice is not { Id: "voice-alt", Voice: "sample-alt" } ||
        reopenedConfig.SelectedVoice.VoiceSignature == loaded.SelectedVoice.VoiceSignature ||
        !JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(configPath)), expectedConfig))
        throw new InvalidDataException("Saving and reopening a voice choice changed settings outside that selection.");
    var beforeInvalid = File.ReadAllText(configPath);
    try
    {
        PluginConfiguration.Select(configPath, ModelChoices.Voice, "unknown");
        throw new Exception("An unavailable profile was accepted.");
    }
    catch (InvalidDataException)
    {
        if (File.ReadAllText(configPath) != beforeInvalid)
            throw new InvalidDataException("A rejected choice changed the file.");
    }
    expectedConfig["schemaVersion"] = 4;
    expectedConfig["nameLibraryCapacityMb"] = 96;
    expectedConfig["averageRepeatsTarget"] = 1;
    expectedConfig["crossMatchWindow"] = 8;
    expectedConfig["repeatWindowMatches"] = "ignored legacy setting";
    expectedConfig["crossMatchRepeatRatio"] = 0.875;
    expectedConfig["crossMatchRotationGap"] = 2;
    File.WriteAllText(configPath, expectedConfig.ToJsonString());
    PluginConfiguration.Select(configPath, ModelChoices.Text, "a");
    if (PluginConfiguration.Load(configPath) is not
        { CrossMatchWindow: 8, CrossMatchRepeatRatio: 0.875, CrossMatchRotationGap: 2 } ||
        new[] { "nameLibraryCapacityMb", "repeatWindowMatches", "averageRepeatsTarget" }.Any(
            key => JsonNode.Parse(File.ReadAllText(configPath)).AsObject().ContainsKey(key)))
        throw new InvalidDataException("Upgrade must retain current rotation values and remove confirmed obsolete fields.");
    Console.WriteLine("Configuration: verified loading, saving a single choice and preserving the rest.");
}
finally
{
    var configPath = Path.Combine(configDirectory.FullName, "config.json");
    if (File.Exists(configPath))
        File.Delete(configPath);
    configDirectory.Delete();
}

using var wav = new MemoryStream();
using (var writer = new BinaryWriter(wav, Encoding.ASCII, leaveOpen: true))
{
    writer.Write("RIFF"u8.ToArray());
    writer.Write(50);
    writer.Write("WAVEJUNK"u8.ToArray());
    writer.Write(1);
    writer.Write((byte)42);
    writer.Write((byte)0);
    writer.Write("fmt "u8.ToArray());
    writer.Write(16);
    writer.Write((short)1);
    writer.Write((short)1);
    writer.Write(22050);
    writer.Write(44100);
    writer.Write((short)2);
    writer.Write((short)16);
    writer.Write("data"u8.ToArray());
    writer.Write(4);
    writer.Write(short.MinValue);
    writer.Write((short)16384);
}

wav.Position = 0;
var audio = WavePcm.Read(wav);
if (audio.Channels != 1 || audio.SampleRate != 22050 ||
    audio.Samples.Length != 2 || audio.Samples[0] != -1f || audio.Samples[1] != 0.5f)
    throw new InvalidDataException("Decoded audio does not match the known samples.");

foreach (var (scoreAudio, dedicatedAngle, shouldReplay) in new[]
{
    (true, true, true), (true, false, false), (false, true, false),
})
{
    var replayMatch = new MatchCommentary();
    var replayVoice = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
    replayVoice.Add(CommentaryScene.CounterAttackGoal, "counter-attack-live.wav", audio);
    replayVoice.Add(CommentaryScene.GoalReplay, "generic-replay.wav", audio);
    if (scoreAudio)
        replayVoice.Add(CommentaryScene.MidFirstHalfEqualiser, "equaliser-live.wav", audio);
    if (dedicatedAngle)
        replayVoice.Add(CommentaryScene.CounterAttackGoalReplay, "counter-attack-replay.wav", audio);
    var beforeEqualiser = new MatchSnapshot(5999, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>());
    var counterEqualiser = new MatchSnapshot(6000, 1, 1, MatchMode.Highlights, new[]
    {
        new MatchSignal(10, 6000, "EventGoalScored", team: "Away"),
        new MatchSignal(11, 6000, "EventCounterAttackGoal", team: "Away"),
    });
    replayMatch.Observe(beforeEqualiser, 0, false, replayVoice.HasRecording);
    var liveCue = replayMatch.ObserveAfterGoalDetails(counterEqualiser, 1, false, replayVoice.HasRecording).Next;
    var liveClip = replayVoice.Reserve(liveCue);
    if (liveClip?.Clip.Name != (scoreAudio ? "equaliser-live.wav" : "counter-attack-live.wav"))
        throw new InvalidDataException("The match must distinguish what was actually announced in the live clip.");
    replayMatch.MarkPlaybackStarted(liveCue, 1, liveClip);
    var replayView = new MatchSnapshot(6000, 1, 1, MatchMode.Replay, Array.Empty<MatchSignal>());
    var replayCue = replayMatch.Observe(replayView, 2, false, replayVoice.HasRecording).Next;
    if (shouldReplay)
    {
        var selectedReplayRecording = replayCue == null ? null : replayVoice.Reserve(replayCue);
        if (selectedReplayRecording?.Clip.Name != "counter-attack-replay.wav")
            throw new InvalidDataException("A replay can add the action after an equaliser was announced.");
        replayMatch.MarkPlaybackStarted(replayCue, 2, selectedReplayRecording);
        replayMatch.Observe(counterEqualiser, 3, false, replayVoice.HasRecording);
        if (replayMatch.Observe(replayView, 4, false, replayVoice.HasRecording).Next != null)
            throw new InvalidDataException("Only one actual announcement is allowed across cameras.");
    }
    else if (replayCue != null)
        throw new InvalidDataException("Replay must stay quiet without an available new angle.");
}

var alternativeReplay = new MatchCommentary();
var alternativeReplayLibrary = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
alternativeReplayLibrary.Add(CommentaryScene.MidFirstHalfEqualiser, "equaliser.wav", audio);
alternativeReplayLibrary.Add(CommentaryScene.HatTrickReplay, "milestone.wav", audio);
alternativeReplayLibrary.Add(CommentaryScene.VolleyGoalReplay, "volley-replay.wav", audio);
alternativeReplay.Observe(new MatchSnapshot(5999, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()),
    0, false, alternativeReplayLibrary.HasRecording);
var volleyHatTrickMatch = new MatchSnapshot(6000, 1, 1, MatchMode.Highlights, new[]
{
    new MatchSignal(10, 5999, "EventShotVolleyRightFoot", team: "Away"),
    new MatchSignal(11, 6000, "EventGoalScored", team: "Away"),
    new MatchSignal(12, 6000, "EventHatTrick", team: "Away"),
});
var liveHatTrick = alternativeReplay.ObserveAfterGoalDetails(volleyHatTrickMatch, 1, false, alternativeReplayLibrary.HasRecording).Next;
alternativeReplay.MarkPlaybackStarted(liveHatTrick, 1, alternativeReplayLibrary.Reserve(liveHatTrick));
var hatTrickReplayView = new MatchSnapshot(6000, 1, 1, MatchMode.Replay, Array.Empty<MatchSignal>());
var milestoneReplayCue = alternativeReplay.Observe(hatTrickReplayView, 2, false, alternativeReplayLibrary.HasRecording).Next;
var milestoneRecording = milestoneReplayCue == null ? null : alternativeReplayLibrary.Reserve(milestoneReplayCue);
if (milestoneRecording?.Clip.Name != "milestone.wav")
    throw new InvalidDataException("A verified standalone milestone should substitute for a missing combined replay recording.");
alternativeReplay.RetryFailedRecording(milestoneReplayCue, milestoneRecording.Clip.Name, alternativeReplayLibrary, 2);
alternativeReplay.MarkPlaybackFailed(false);
var volleyReplayCue = alternativeReplay.Observe(hatTrickReplayView, 2.5, false, alternativeReplayLibrary.HasRecording).Next;
if (volleyReplayCue == null || alternativeReplayLibrary.Reserve(volleyReplayCue)?.Clip.Name != "volley-replay.wav")
    throw new InvalidDataException("A failed milestone recording must not block another available replay angle.");

match.Reset();
var shootoutRecordings = new RecordingCatalog(new Random(1));
foreach (var scene in new[] { CommentaryScene.ShootoutDecidingKick, CommentaryScene.ShootoutScored, CommentaryScene.ShootoutMissed })
    shootoutRecordings.Add(scene, scene + ".wav", audio);
shootoutRecordings.Add(CommentaryScene.ShootoutReprieve, "ShootoutReprieve.wav", audio, "shootoutreprieve/result-missed");
shootoutRecordings.Add(CommentaryScene.ShootoutMatchPoint, "ShootoutMatchPoint.wav", audio, "shootoutmatchpoint/result-scored");
List<string> ChooseShootoutRecordings(string code, int clock, string team = "")
{
    var frame = new MatchSnapshot(clock, 1, 1, MatchMode.Idle, new[] { new MatchSignal(clock, clock, code, team: team) });
    var clips = new List<string>();
    foreach (var offset in new[] { 0, 0.25, 0.5 })
    {
        var cue = match.Observe(frame, clock + offset, false, shootoutRecordings.HasRecording).Next;
        if (cue != null && shootoutRecordings.Reserve(cue) is { } recording)
            clips.Add(recording.Clip.Name);
    }
    return clips;
}
ChooseShootoutRecordings("EventAnnouncePenalties", 30000);
for (var round = 0; round < 3; round++)
{
    ChooseShootoutRecordings("EventShootoutScored", 30001 + round * 2, "Home");
    ChooseShootoutRecordings(round == 0 ? "EventShootoutScored" : "EventMissedInShootout", 30002 + round * 2, "Away");
}
if (!ChooseShootoutRecordings("EventTakePenalty", 30007, "Home").SequenceEqual(new[] { "ShootoutDecidingKick.wav" }) ||
    !ChooseShootoutRecordings("EventMissedInShootout", 30008, "Home").SequenceEqual(new[] { "ShootoutReprieve.wav" }) ||
    !ChooseShootoutRecordings("EventShootoutScored", 30010, "Away").SequenceEqual(new[] { "ShootoutMatchPoint.wav" }))
    throw new InvalidDataException("The deciding kick, reprieve and match point did not reach their own recordings.");

var packagedLines = LegacyRecordingSamples.ReadLegacyLines();
var qualityRoot = Directory.CreateTempSubdirectory("fm-voice-quality-");
try
{
    byte[] QualityWave(params (int Frames, short Value)[] sections)
    {
        using var pcm = new MemoryStream();
        using var writer = new BinaryWriter(pcm);
        foreach (var (frames, value) in sections)
            for (var frame = 0; frame < frames; frame++)
                writer.Write(value);
        return WavePcm.WrapMono16(pcm, 24000);
    }

    var qualityVoice = new BaseVoiceCache(qualityRoot.FullName, TimeSpan.Zero);
    var quiet = QualityWave((4800, 0));
    var good = QualityWave((48000, 6000));
    var clipped = QualityWave((4800, short.MaxValue));
    var starter = packagedLines[0];
    var linesToCheck = new[] { starter, packagedLines[2], packagedLines[1] };
    var inputs = new Dictionary<BaseVoiceLine, byte[]>
    {
        [starter] = quiet, [packagedLines[2]] = clipped, [packagedLines[1]] = good,
    };
    var result = await qualityVoice.PrepareAsync("baseline", linesToCheck, (line, _) => Task.FromResult(inputs[line]));
    if (result.Failure != VoiceServiceFailure.InvalidAudio || result.Generated != 1 ||
        qualityVoice.ReadAvailable("baseline", linesToCheck).Count != 1)
        throw new InvalidDataException("Rejected audio must not enter the library or block a later valid clip.");

    var cached = Directory.GetFiles(qualityRoot.FullName, "*.wav", SearchOption.AllDirectories).Single();
    File.WriteAllBytes(cached, quiet);
    if (qualityVoice.ReadAvailable("baseline", new[] { packagedLines[1] }).Count != 0 || !File.Exists(cached))
        throw new InvalidDataException("Existing rejected audio must not play or be removed during a read.");

    try
    {
        await qualityVoice.PrepareAdaptiveAudio(starter, (_, _) => Task.FromResult(quiet), default);
        throw new InvalidDataException("Invalid adaptive audio must not reach publication.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.InvalidAudio) { }
    Console.WriteLine("Voice quality: rejected bad cached and new audio and accepted later valid clips.");
}
finally { qualityRoot.Delete(recursive: true); }

var transcriptRoot = Directory.CreateTempSubdirectory("fm-voice-transcript-");
try
{
    const string endpoint = "http://127.0.0.1:8767/transcribe";
    var transcript = "";
    var offline = false;
    var requests = 0;
    var wave = WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000);
    using var transcriptHttp = new HttpClient(new TestHttpHandler(async request =>
    {
        requests++;
        if ((await request.Content.ReadAsByteArrayAsync()).SequenceEqual(wave) != true)
            throw new InvalidDataException("Speech recognition must receive audio independently of the expected words.");
        return new HttpResponseMessage(offline ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { text = transcript })),
        };
    }));
    var checker = new VoiceTranscriptClient(transcriptHttp);
    if (VoiceTranscriptClient.IsLocalEndpoint("http://example.test/transcribe") ||
        VoiceTranscriptClient.IsLocalEndpoint("http://127.0.0.1:8767/transcribe?send=elsewhere"))
        throw new InvalidDataException("Recorded audio must be sent only to the local verifier.");
    Task Verify(byte[] audio, BaseVoiceLine line, CancellationToken token) => checker.VerifyAsync(endpoint, audio, line, token);
    var general = new BaseVoiceCache(transcriptRoot.FullName, verifyTranscript: Verify);
    var line = new BaseVoiceLine(CommentaryScene.AddedTimeLevel, "裁判示意至少补时三分钟。", "addedtime/minutes3");
    transcript = "裁判示意至少补时４分钟。";
    var wrongMinute = await general.PrepareAsync("voice", new[] { line }, (_, _) => Task.FromResult(wave));
    transcript = "裁判示意至少补时３分钟。";
    var rightMinute = await general.PrepareAsync("voice", new[] { line }, (_, _) => Task.FromResult(wave));
    if (wrongMinute.Failure != VoiceServiceFailure.InvalidAudio || rightMinute.Generated != 1)
        throw new InvalidDataException("The full stoppage-time call must report the correct number of minutes.");
    offline = true;
    try
    {
        await general.PrepareAdaptiveAudio(packagedLines[0], (_, _) => Task.FromResult(wave), default);
        throw new InvalidDataException("A missing transcript service must not publish a new clip.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.TranscriptUnavailable) { }
    if (requests != 3)
        throw new InvalidDataException("All pre-write content checks must be observed.");
    Console.WriteLine("Speech content: rejected wrong, repeated and extra words, checked digits, and blocked publication without the verifier.");
}
finally { transcriptRoot.Delete(recursive: true); }
var modelGoal = AdaptiveLineWriter.Parse(CommentaryScene.Goal, "goal", """
    {"text":"{球员}进了！全场一下子沸腾了！","direction":"看到球进了，兴奋地跟上现场欢呼。","parameters":{"speed":1.15,"volume":1.05}}
    """);
var modelDecision = AdaptiveLineWriter.Parse(CommentaryScene.DisallowedGoal, "disallowedgoal", """
    {"text":"等等，这球不算！裁判已经给了手势。","direction":"从刚才的兴奋收回来，听起来意外但清楚。","parameters":{}}
    """);
if (modelGoal.Scene != CommentaryScene.Goal || modelGoal.Text != "进了！全场一下子沸腾了！" ||
    modelGoal.Position != "goal" || modelGoal.Direction == modelDecision.Direction ||
    modelGoal.Delivery != new VoiceDelivery(Speed: 1.15, Volume: 1.05) || modelDecision.Delivery != default)
    throw new InvalidDataException("Writing must preserve the separate statement, scene direction and delivery parameters.");
foreach (var rejected in new[] { "进球了！", "起脚{球员}进了！", "{球员}", "{球员}，射门！", "{球员} ！进球！",
    "{球员}{球员}进了！", "{球员}   ", "{球员},Goal!", "{球员}——射门！" })
{
    try
    {
        AdaptiveLineWriter.Parse(CommentaryScene.Goal, "goal", JsonSerializer.Serialize(new { text = rejected, direction = "兴奋", parameters = new { } }));
        throw new InvalidOperationException("Invalid callout draft accepted: " + rejected);
    }
    catch (InvalidDataException) { }
}
foreach (var invalid in new[]
{
    """{"text":"{球员}进了！","direction":"激动。"}""",
    """{"text":"{球员}进了！","direction":17,"parameters":{}}""",
    """{"text":"{球员}进了！","direction":"激动。","parameters":{"speed":4}}""",
    """{"text":"{球员}传给{球员}了！","direction":"自然。","parameters":{}}""",
})
{
    try
    {
        AdaptiveLineWriter.Parse(CommentaryScene.Goal, "goal", invalid);
        throw new InvalidOperationException("Incomplete or unsafe delivery data reached speech synthesis.");
    }
    catch (InvalidDataException) { }
}
var draftProfile = new ModelChoice("sample-writer", "示例写词", new JsonObject
{
    ["endpoint"] = "https://example.invalid/chat/completions",
    ["model"] = "sample-model",
    ["apiKey"] = "text-sample-only",
});
foreach (var scene in Enum.GetValues<CommentaryScene>())
{
    var situation = AdaptiveSceneDescription.Describe(scene, RecordingCatalog.DefaultPosition(scene));
    if (!situation.Any(character => character is >= '\u4e00' and <= '\u9fff') ||
        situation.Contains(scene.ToString(), StringComparison.Ordinal))
        throw new InvalidDataException($"A match scene was sent without a Chinese description: {scene}.");
}
foreach (var passCode in new[] { "EventPassMediumForwardIntoPath", "EventPassMediumLeft", "EventPassMediumBack" })
{
    var passFrame = new MatchSnapshot(8885, 1, 0, MatchMode.Highlights, new[] { new MatchSignal(762, 8885, passCode) });
    var passCue = new MatchCommentary().Observe(passFrame, 1, false, _ => true).Next;
    if (passCue?.Scene != CommentaryScene.MediumPass ||
        !AdaptiveSceneDescription.Describe(passCue.Scene, "mediumpass").Contains("中距离", StringComparison.Ordinal))
        throw new InvalidDataException("The shared medium-pass pool must describe the confirmed distance for all directions.");
    CommentaryCue missingPass = null;
    var noPassAudio = new MatchCommentary(reportMissing: cue => missingPass = cue);
    if (noPassAudio.Observe(passFrame, 1, false, _ => false).Next != null || missingPass?.Scene != CommentaryScene.MediumPass)
        throw new InvalidDataException("An empty medium-pass pool must register the ordinary missing recording.");
}
if (AdaptiveSceneDescription.Describe(CommentaryScene.FirstTimeCross, "cross") !=
    AdaptiveSceneDescription.Describe(CommentaryScene.Cross, "cross") ||
    AdaptiveSceneDescription.Describe(CommentaryScene.Shot, "shot").Contains("已经打进", StringComparison.Ordinal) ||
    !AdaptiveSceneDescription.Describe(CommentaryScene.ShotGoalSequence, "shotgoalsequence").Contains("已经打进", StringComparison.Ordinal))
    throw new InvalidDataException("Shared pools and confirmed shot outcomes must describe the corresponding facts.");
if (AdaptiveSceneDescription.Describe(CommentaryScene.SubstitutionPreparation, "substitution").Contains("球员被替换", StringComparison.Ordinal) ||
    AdaptiveSceneDescription.Describe(CommentaryScene.SecondHalfRestartOneGoal, "secondhalfrestartlevel").Contains("平局", StringComparison.Ordinal) ||
    !AdaptiveSceneDescription.Describe(CommentaryScene.InjuryRestart, "injuryrestart").Contains("主动把球踢出界", StringComparison.Ordinal) ||
    AdaptiveSceneDescription.Describe(CommentaryScene.KeeperClaim, "keeperclaim").Contains("把球收下", StringComparison.Ordinal) ||
    MatchIntroduction.WeatherPositions.Any(position => AdaptiveSceneDescription.Describe(CommentaryScene.DynamicIntroductionFlavour, position) ==
        AdaptiveSceneDescription.Describe(CommentaryScene.DynamicIntroductionFlavour, "dynamicintroductionflavour")))
    throw new InvalidDataException("The prompt must describe the actual shared pool or exact weather position.");

var capturedWritingPrompts = new List<string>();
using (var draftHttp = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
{
    var payload = JsonNode.Parse(await request.Content.ReadAsStringAsync());
    var prompt = payload["messages"][0]["content"].GetValue<string>();
    var styleAt = prompt.IndexOf("【解说风格】", StringComparison.Ordinal);
    var sceneAt = prompt.IndexOf("\n\n【场景描述】\n\n", StringComparison.Ordinal);
    var previousAt = prompt.IndexOf("【已有台词】", StringComparison.Ordinal);
    var outputAt = prompt.IndexOf("【输出规范】", StringComparison.Ordinal);
    if (payload["messages"].AsArray().Count != 1 ||
        payload["messages"][0]["role"].GetValue<string>() != "user" ||
        styleAt != 0 || sceneAt <= styleAt || outputAt <= sceneAt ||
        !prompt[..sceneAt].Contains("起脚！进了！", StringComparison.Ordinal) ||
        !prompt[outputAt..].Contains("把【场景描述】中给出的关键动作和有辨识度的细节写进正文", StringComparison.Ordinal) ||
        prompt.Contains("当前镜头", StringComparison.Ordinal) ||
        prompt.Contains("ImportantChallenge", StringComparison.Ordinal) ||
        previousAt >= 0 ||
        prompt.Contains("这一下拼得真凶！", StringComparison.Ordinal) ||
        prompt.Contains("双方都没让，这球争得够激烈！", StringComparison.Ordinal))
        throw new InvalidDataException("The writer must receive the same delivery template and the requested scene.");
    capturedWritingPrompts.Add(prompt);
    var response = System.Text.Json.JsonSerializer.Serialize(new
    {
        choices = new[]
        {
            new
            {
                message = new { content = prompt.Contains("{球员}")
                    ? """{"text":"{球员}起脚打门！","direction":"紧张。","parameters":{}}"""
                    : """{"text":"这一下抢得漂亮！","direction":"利落地报出球权转换。","parameters":{"speed":1.12}}""" },
            },
        },
    });
    return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new System.Net.Http.StringContent(response),
    };
})))
{
    var task = new AdaptiveWritingTask(CommentaryScene.ImportantChallenge, "importantchallenge", 1,
        new[] { "这一下拼得真凶！", "双方都没让，这球争得够激烈！" });
    var drafts = await AdaptiveLineWriter.WriteAsync(new TextModelClient(draftHttp), draftProfile,
        new[] { task }, default, immediate: true);
    var line = drafts.Single().Single();
    if (line.Text != "这一下抢得漂亮！" || line.Delivery.Speed != 1.12 || line.Position != "importantchallenge")
        throw new InvalidDataException("A structured model reply must reach the requested recording position.");
    var writer = new TextModelClient(draftHttp);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.Goal, "goal", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.Woodwork, "woodwork/bar", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.FirstTimeCross, "cross", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.OneTwoPass, "onetwopass", default);
    if (!capturedWritingPrompts[0].Contains("普通镜头：") || !capturedWritingPrompts[1].Contains("精彩镜头：") ||
        !capturedWritingPrompts[2].Contains("精彩镜头：") || !capturedWritingPrompts[3].Contains("普通镜头：") ||
        !capturedWritingPrompts[0].Contains("争夺球权", StringComparison.Ordinal) ||
        !capturedWritingPrompts[1].Contains("进球已确认", StringComparison.Ordinal) ||
        !capturedWritingPrompts[2].Contains("击中了横梁", StringComparison.Ordinal) ||
        !capturedWritingPrompts[3].Contains("把球传向球门前", StringComparison.Ordinal) ||
        !capturedWritingPrompts[4].Contains("把球交给队友，随即向前跑，队友把球回给他", StringComparison.Ordinal))
        throw new InvalidDataException("The captured prompt must contain the facts for its scene.");

    foreach (var (attempt, result) in new[] {
        ("EventShotFromDistanceFreeKick", "EventShotJustOver"),
        ("EventShotHeader", "EventHeaderJustWide") })
    {
        match.Reset();
        match.Observe(new MatchSnapshot(800, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 800, attempt) }), 0, false, _ => true);
        var miss = match.Observe(new MatchSnapshot(808, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 808, result) }), 0.5, false, _ => true).Next;
        if (miss?.AudioPosition != "shotmisssequence/close")
            throw new InvalidDataException($"Unexpected shared miss position for {attempt}.");
        await AdaptiveLineWriter.WriteAsync(writer, draftProfile, miss.Scene, miss.AudioPosition, default);
        if (!capturedWritingPrompts[^1].Contains("射门稍稍偏出或稍稍高出，球没有进。偏差很小，射门位置和距离未知。", StringComparison.Ordinal))
            throw new InvalidDataException($"The shared miss prompt confused margin with distance for {attempt}.");
    }
    match.Reset();
    var headed = match.ObserveAfterGoalDetails(new MatchSnapshot(6026, 1, 0, MatchMode.Highlights, new[] {
        new MatchSignal(433, 6023, "EventShotHeader"),
        new MatchSignal(434, 6023, "EventSilentHalfChance"),
        new MatchSignal(435, 6026, "EventGoalScored") }), 0, false, _ => true).Next;
    if (headed?.Scene != CommentaryScene.HeaderGoal)
        throw new InvalidDataException($"Expected header goal at 24:06, got {headed?.Scene}.");
    foreach (var (clock, position, facts) in new[] {
        (800, "shotgoalsequence", "进攻方射门，球已经打进。射门方式未知。"),
        (18750, "lateshotgoalsequence", "比赛尾声，进攻方射门，球已经打进。射门方式未知。") })
    {
        match.Reset();
        var genericGoal = new MatchSnapshot(clock + 8, 1, 0, MatchMode.Highlights, new[] {
            new MatchSignal(1, clock, "EventDefaultShot"),
            new MatchSignal(2, clock + 8, "EventGoalScored") });
        var scored = match.ObserveAfterGoalDetails(genericGoal, 0, false, _ => true).Next;
        if (scored?.Scene != CommentaryScene.ShotGoalSequence ||
            (scored.AudioPosition ?? RecordingCatalog.DefaultPosition(scored.Scene)) != position)
            throw new InvalidDataException($"Expected a shared goal position for a generic shot at {clock}.");
        await AdaptiveLineWriter.WriteAsync(writer, draftProfile, scored.Scene, position, default);
        if (!capturedWritingPrompts[^1].Contains($"【场景描述】\n\n{facts}\n\n", StringComparison.Ordinal))
            throw new InvalidDataException($"Wrong shared goal facts for {position}.");
    }
    foreach (var (scene, position, description) in new[] {
        (CommentaryScene.HeaderGoal, "headergoal", "球员对来球完成头球攻门，球进入球门，进球已经确认。"),
        (CommentaryScene.ShotGoalSequence, "shotgoalsequence/foot", "进攻球员起脚射门，球已经打进。"),
        (CommentaryScene.HeaderShot, "shot", "进攻球员完成射门，结果尚未交代。"),
        (CommentaryScene.ShotBlockedSequence, "shotblockedsequence", "进攻方射门，防守球员挡住了球。"),
        (CommentaryScene.LongRangeShot, "longrangeshot", "球员在离球门较远的位置射门"),
        (CommentaryScene.MissedChance, "missedchance", "进攻方这次射门没有打进，机会好坏未知。") })
    {
        if (position is "headergoal" or "shotgoalsequence/foot")
        {
            await AdaptiveLineWriter.WriteAsync(writer, draftProfile, scene, position, default);
            if (!capturedWritingPrompts[^1].Contains(description, StringComparison.Ordinal))
                throw new InvalidDataException($"Wrong replenishment facts for {position}.");
        }
        var starter = new AdaptiveWritingTask(scene, position, 1, Array.Empty<string>(), Initial: true);
        await AdaptiveLineWriter.WriteAsync(writer, draftProfile, new[] { starter }, default, immediate: true);
        if (!capturedWritingPrompts[^1].Contains(description, StringComparison.Ordinal))
            throw new InvalidDataException($"Wrong initial recording facts for {position}.");
    }
}
var goalLinePrompts = new List<string>();
using (var goalLineHttp = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
{
    var payload = JsonNode.Parse(await request.Content.ReadAsStringAsync());
    goalLinePrompts.Add(payload["messages"][0]["content"].GetValue<string>());
    var reply = System.Text.Json.JsonSerializer.Serialize(new
    {
        choices = new[] { new { message = new { content = """{"text":"来看门线画面。","direction":"语气集中在门线判罚。","parameters":{}}""" } } },
    });
    return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new System.Net.Http.StringContent(reply),
    };
})))
{
    var writer = new TextModelClient(goalLineHttp);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.VarReview, "goallinetechnology/not-goal", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.VarReview, "goallinetechnology/sequence/wait", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.VarGoalOverturnedOffside,
        "goallinetechnology/sequence/no-goal", default);
    if (goalLinePrompts.Count != 3 || !goalLinePrompts[0].Contains("还没有确认", StringComparison.Ordinal) ||
        !goalLinePrompts[1].Contains("还没有给出结果", StringComparison.Ordinal) ||
        !goalLinePrompts[2].Contains("没有整体越过球门线，进球无效", StringComparison.Ordinal) ||
        goalLinePrompts[2].Contains(nameof(CommentaryScene.VarGoalOverturnedOffside), StringComparison.Ordinal))
        throw new InvalidDataException("Each goal-line segment must receive its own facts without misidentifying the decision as offside.");
}
if (args.Contains("--prompt-samples", StringComparer.Ordinal))
{
    var titles = new[] { "关键对抗", "确认进球", "射门中横梁", "共用传中", "二过一", "门线复核开始", "门线复核等待", "门线复核进球无效" };
    Console.WriteLine("BEGIN WRITING PROMPTS");
    foreach (var (title, prompt) in titles.Zip(capturedWritingPrompts.Concat(goalLinePrompts)))
        Console.WriteLine($"## {title}\n\n```text\n{prompt}\n```\n");
    Console.WriteLine("END WRITING PROMPTS");
    return;
}
await AdaptiveBatchCheck.Run(draftProfile);
await AdaptiveBatchCheck.RunMixed(draftProfile);
await AdaptiveBatchCheck.CheckCalloutFormat(draftProfile);
await GeneratedStarterCheck.Run(draftProfile);
using (var oversizedHttp = new System.Net.Http.HttpClient(new TestHttpHandler(request =>
    Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new System.Net.Http.StringContent(new string('x', 2048)),
    }))) { MaxResponseContentBufferSize = 1024 })
{
    try
    {
        await new TextModelClient(oversizedHttp).WriteAsync(draftProfile, "示例任务");
        throw new InvalidOperationException("An oversized writer response was accepted.");
    }
    catch (System.Net.Http.HttpRequestException) { }
}
if (packagedLines.Any(line => string.IsNullOrWhiteSpace(line.Direction)) ||
    packagedLines.Select(line => line.Direction).Distinct().Count() != packagedLines.Count)
    throw new InvalidDataException("Every packaged line must have its own speech instruction.");

var starterScenes = packagedLines.Select(line => line.Scene).ToHashSet();
var requiredStarterScenes = new[]
{
    CommentaryScene.Kickoff, CommentaryScene.ShortPass, CommentaryScene.Goal, CommentaryScene.GoalReplay,
    CommentaryScene.RedCard, CommentaryScene.PenaltyAwarded, CommentaryScene.VarGoalConfirmed,
    CommentaryScene.VarGoalOverturnedOffside, CommentaryScene.DisallowedGoal, CommentaryScene.IllegalGoal,
    CommentaryScene.ExtraTimeStart, CommentaryScene.ShootoutWon, CommentaryScene.ShootoutLost,
    CommentaryScene.HalfTimeLevel, CommentaryScene.FullTimeSignoff,
};
if (packagedLines.Count != 89 || packagedLines.Sum(line => line.Text.Length) > 2000 ||
    requiredStarterScenes.Any(scene => !starterScenes.Contains(scene)) ||
    !packagedLines.Where(line => line.Position != null).Select(line => line.Position).ToHashSet()
        .SetEquals(new[] { "varreview/penalty-not-awarded", "trophycelebration/beat-0" }))
    throw new InvalidDataException("The starter set must cover essential events and stay within the text budget without score-specific copies.");
var doubaoProfile = new ModelChoice("sample", "豆包声音复刻", JsonNode.Parse("""
    {
      "provider":"doubao-voice",
      "model":"doubao-seed-tts-3.0",
      "apiKey":"speech-sample-only",
      "voice":"S_TestCommentary",
      "style":"现场解说，进球时有明显的语气起伏。"
    }
    """).AsObject());
string simulatedAudio = Convert.ToBase64String(new byte[] { 0, 128, 0, 64 });
const string completedResponse = """
    {"event":"ready"}
    {"event":"audio","audio":"AIA="}
    {"event":"final","is_final":true,"reason":"TTS_STREAM_FINAL_REASON_FLUSHED"}
    {"event":"audio","audio":"AEA="}
    {"event":"final","is_final":true,"reason":"TTS_STREAM_FINAL_REASON_CLOSED"}
    """;
CalloutPolicyCheck.Run();
FixedPlaybackCheck.Run();
await CalloutInventoryCheck.Run();
await PlayerCalloutCheck.Run(doubaoProfile, completedResponse);
var modelChainFolder = Directory.CreateTempSubdirectory("fm-model-chain-");
try
{
    const string chainText = "这一下抢得漂亮！球权转过来了！";
    const string chainDirection = "球权突然易手，带点惊喜，语气利落。";
    var requestOrder = new List<string>();
    using var chainHttp = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
    {
        var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
        string response;
        if (request.RequestUri.Host == "example.invalid")
        {
            requestOrder.Add("text");
            if (request.Headers.Authorization?.Parameter != "text-sample-only" ||
                body["model"].GetValue<string>() != "sample-model" ||
                !body["messages"][0]["content"].GetValue<string>().Contains("争夺球权", StringComparison.Ordinal))
                throw new InvalidDataException("The configured writer must receive the specific missing commentary position.");
            var completion = System.Text.Json.JsonSerializer.Serialize(new
            {
                text = chainText,
                direction = chainDirection,
                parameters = new { speed = 1.12, volume = 1.04 },
            });
            response = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = completion } } } });
        }
        else
        {
            requestOrder.Add("speech");
            if (request.RequestUri.AbsolutePath != "/api/v3/text-to-speech/S_TestCommentary/streaming" ||
                request.Headers.GetValues("X-Api-Key").Single() != "speech-sample-only" ||
                body["text"].GetValue<string>() != chainText ||
                body["voice_settings"]["instructions"][0].GetValue<string>() != BaseVoiceLine.CommentaryBackground + " " + chainDirection ||
                body["voice_settings"]["speed"].GetValue<double>() != 1.12 ||
                body["voice_settings"]["volume"].GetValue<double>() != 1.04 || body["voice_settings"]["pitch"] != null)
                throw new InvalidDataException("The returned text, direction and numeric settings must reach the speech request separately.");
            response = completedResponse;
        }
        return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new System.Net.Http.StringContent(response),
        };
    }));
    var writer = new TextModelClient(chainHttp);
    var voiceClient = new DoubaoSpeechClient(chainHttp);
    var selectedSignature = doubaoProfile.VoiceSignature;
    var chainCatalog = new RecordingCatalog(new Random(0));
    var chainLock = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    chainLock.Offer(selectedSignature, chainCatalog, complete: true);
    // A starter at another position ensures the same voice is already used in this match.
    chainCatalog.Add(CommentaryScene.Shot, "ready-shot.wav", stoppageAudio);
    var chainMissing = new MissingAudio();
    var liveChain = new MatchCommentary(reportMissing: cue => chainMissing.Record(chainLock.ActiveVoiceKey, cue));
    bool HasChainRecording(CommentaryCue cue) => chainLock.ForCue(cue, selectedSignature).HasRecording(cue);
    chainLock.ObserveMatch(1, startsAgain: false);
    var chainVoiceKey = BaseVoiceCache.VoiceKey(selectedSignature);
    if (liveChain.Observe(new MatchSnapshot(400, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1, 400, "EventKeyChallenge") }), 0, false, HasChainRecording).Next != null ||
        chainMissing.Next(chainVoiceKey) is not { Encounters: 1 })
        throw new InvalidDataException("The first eligible event must register the absent scene without claiming playback.");
    liveChain.Observe(new MatchSnapshot(600, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 600, "EventKeyChallenge") }), 10, false, HasChainRecording);
    var pending = chainMissing.Next(chainVoiceKey);
    if (pending is not { Encounters: 2 } || chainMissing.Entries.Count != 1)
        throw new InvalidDataException("The second missing event must update the same entry without scheduling a second draft.");
    var liveCache = new BaseVoiceCache(modelChainFolder.FullName);
    var newAudio = await AdaptiveRecordingCheck.DraftAsync(liveCache, selectedSignature, pending.Value,
        (item, _, token) => AdaptiveLineWriter.WriteAsync(writer, draftProfile, item.Scene, item.Position, token),
        (line, token) => voiceClient.SynthesizeAsync(doubaoProfile, line.Text, token, line.Direction, line.Delivery), default);
    var committed = liveCache.TryCommitAdaptive(selectedSignature, newAudio, null, default);
    chainLock.PublishRecording(selectedSignature, newAudio.Line, committed);
    chainMissing.Complete(pending.Value);
    var playedCue = liveChain.Observe(new MatchSnapshot(800, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 800, "EventKeyChallenge") }), 20, false, HasChainRecording).Next;
    if (!requestOrder.SequenceEqual(new[] { "text", "speech" }) || playedCue == null ||
        chainLock.ForCue(playedCue, selectedSignature).Select(playedCue)?.Name != committed.Name ||
        new BaseVoiceCache(modelChainFolder.FullName).ReadAdaptive(selectedSignature).Single().Recording.Name != committed.Name)
        throw new InvalidDataException("A missing live event must run through both clients, then play the saved recording in the same match.");
    if (!chainLock.ObserveMatch(2, startsAgain: false))
        throw new InvalidDataException("A new fixture must release the voice selection from the previous match.");
    liveChain.Reset();
    var followingCue = liveChain.Observe(new MatchSnapshot(400, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 400, "EventKeyChallenge") }), 30, false, HasChainRecording).Next;
    if (followingCue == null || chainLock.ForCue(followingCue, selectedSignature).Select(followingCue)?.Name != committed.Name ||
        chainMissing.Next(chainVoiceKey) != null || !requestOrder.SequenceEqual(new[] { "text", "speech" }))
        throw new InvalidDataException("The next fixture must play the same published recording without registering a new absence or calling either model.");
    Console.WriteLine("Adaptive model chain: two missing events produced one simulated request per model, then both matches selected the same recording.");
}
finally
{
    modelChainFolder.Delete(recursive: true);
}
var sampleDelivery = packagedLines.Single(line => line.Scene == CommentaryScene.Goal);
var promptVoiceFolder = Directory.CreateTempSubdirectory("fm-prompt-voice-");
try
{
    var promptFile = Path.Combine(promptVoiceFolder.FullName, "prompts.json");
    var promptSettings = new PromptSettingsFile(promptVoiceFolder.FullName, null);
    var instructions = new List<string>();
    var submittedBodies = new List<string>();
    using var voiceHttp = new HttpClient(new TestHttpHandler(async request =>
    {
        var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
        instructions.Add(body["voice_settings"]["instructions"].AsArray().Single().GetValue<string>());
        submittedBodies.Add((string)body["text"]);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(completedResponse) };
    }));
    var voiceClient = new DoubaoSpeechClient(voiceHttp, prompts: promptSettings);
    File.WriteAllText(promptFile, """{"普通解说配音":"正文语气","球员点名":{"提示词":"独立点名"}}""");
    await voiceClient.SynthesizeAsync(doubaoProfile, sampleDelivery, default);
    File.WriteAllText(promptFile, """{"普通解说配音":"直播语气"}""");
    await voiceClient.SynthesizeAsync(doubaoProfile, "球进了！", default, "果断", audioChunk: _ => { });
    if (!instructions.SequenceEqual(new[] { "正文语气 " + sampleDelivery.Direction, "直播语气 果断" }))
        throw new InvalidDataException("Fixed and streamed audio must each use the latest speech prompt exactly once.");
    var cache = new BaseVoiceCache(promptVoiceFolder.FullName, prompts: promptSettings);
    var preparedVoice = await cache.PrepareAsync("测试音色", new[] { sampleDelivery }, (line, token) =>
    {
        File.WriteAllText(promptFile, """{"普通解说配音":"下次配音"}""");
        return voiceClient.SynthesizeAsync(doubaoProfile, line, token);
    });
    var voiceFolder = Path.Combine(promptVoiceFolder.FullName, BaseVoiceCache.VoiceKey("测试音色"));
    var originalAudio = Directory.GetFiles(voiceFolder, "*.wav").Single();
    if (preparedVoice.Generated != 1 || instructions.Last() != "直播语气 " + sampleDelivery.Direction ||
        !File.Exists(originalAudio + ".prompt.json"))
        throw new InvalidDataException("Cache and synthesis must use the same prompt when edited during a recording task.");
    var metadata = JsonNode.Parse(File.ReadAllText(originalAudio + ".prompt.json"));
    if ((string)metadata["Instruction"] != instructions.Last() || string.IsNullOrEmpty((string)metadata["Version"]) ||
        metadata["Delivery"].Deserialize<VoiceDelivery>() != sampleDelivery.Delivery)
        throw new InvalidDataException("Record the instruction and voice settings used by the actual request.");
    var restartedCache = new BaseVoiceCache(promptVoiceFolder.FullName, prompts: new PromptSettingsFile(promptVoiceFolder.FullName, null));
    await restartedCache.PrepareAsync("测试音色", new[] { sampleDelivery }, (_, _) => throw new InvalidDataException("Do not re-record on edit."));
    if (!JsonNode.DeepEquals(metadata, JsonNode.Parse(File.ReadAllText(originalAudio + ".prompt.json"))))
        throw new InvalidDataException("Never relabel an existing recording with new settings.");
    using var goalHttp = new HttpClient(new TestHttpHandler(async request =>
    {
        var prompt = (string)JsonNode.Parse(await request.Content.ReadAsStringAsync())["messages"][0]["content"];
        if (!prompt.Contains("{球员}") || !prompt.Contains("进球者"))
            throw new InvalidDataException("The replacement writer must know which participant the script covers.");
        var content = JsonSerializer.Serialize(new { text = submittedBodies.Count == 3 ? "{球员}起脚破门！" : "{球员}头球破门！",
            direction = sampleDelivery.Direction, parameters = new { } });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
            new { choices = new[] { new { message = new { content } } } })) };
    }));
    var goalWriter = new TextModelClient(goalHttp);
    var extra = await AdaptiveLineWriter.WriteAsync(goalWriter, draftProfile, CommentaryScene.Goal, "goal", default);
    var readyAudio = await cache.PrepareAdaptiveAudio(extra, (line, token) => voiceClient.SynthesizeAsync(doubaoProfile, line, token), default);
    var installed = cache.TryCommitAdaptive("测试音色", readyAudio, null, default);
    var extraInfo = JsonNode.Parse(File.ReadAllText(Path.Combine(voiceFolder, installed.Name + ".prompt.json")));
    if ((string)extraInfo["Instruction"] != "下次配音 " + sampleDelivery.Direction ||
        (string)extraInfo["Version"] == (string)metadata["Version"])
        throw new InvalidDataException("New supplemental recordings must use the new prompt and retain its version.");
    var longInstruction = new string('快', 1400);
    File.WriteAllText(promptFile, new JsonObject { ["普通解说配音"] = longInstruction }.ToJsonString());
    var rotated = await AdaptiveLineWriter.WriteAsync(goalWriter, draftProfile, CommentaryScene.Goal, "goal", default);
    var preparedRotation = await cache.PrepareAdaptiveAudio(rotated, (line, token) => voiceClient.SynthesizeAsync(doubaoProfile, line, token), default);
    var replacement = cache.TryCommitAdaptive("测试音色", preparedRotation, installed.Name, default);
    var reopened = new BaseVoiceCache(promptVoiceFolder.FullName).ReadAdaptive("测试音色");
    if (reopened.Count != 1 || reopened[0].Recording.Name != replacement.Name || reopened[0].Line.Text != rotated.Text)
        throw new InvalidDataException($"Restart lost a rotated recording after a long voice prompt. Found {reopened.Count}.");
    if (!submittedBodies.Skip(3).SequenceEqual(new[] { "起脚破门！", "头球破门！" }) ||
        installed.OriginalText != "{球员}起脚破门！" || reopened[0].Recording.OriginalText != "{球员}头球破门！" ||
        reopened[0].Recording.SpeechKey != SpokenLine.TextKey("头球破门！"))
        throw new InvalidDataException("Rotation must retain both original scripts and send only each body once.");
    var replacementInfo = JsonNode.Parse(File.ReadAllText(Path.Combine(voiceFolder, replacement.Name + ".prompt.json")));
    if ((string)replacementInfo["Instruction"] != longInstruction + " " + rotated.Direction ||
        (string)replacementInfo["Version"] != promptSettings.Read().Version ||
        File.Exists(Path.Combine(voiceFolder, installed.Name + ".prompt.json")))
        throw new InvalidDataException("Retain only the active recording's actual prompt and version after rotation.");
}
finally { promptVoiceFolder.Delete(true); }
var sampleDirection = sampleDelivery.Direction;
var expectedInstruction = "你是足球解说员，请保持激情和快速的解说风格。 " + sampleDirection;
var speechStatus = System.Net.HttpStatusCode.OK;
var speechResponse = completedResponse;
var speechUsage = new List<SpeechRequestUsage>();
var speechHeaders = new List<Guid>();
using (var speechClient = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
{
    var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
    if (request.RequestUri.AbsoluteUri != "https://voice.cn-beijing.volces.com/api/v3/text-to-speech/S_TestCommentary/streaming" ||
        request.Headers.GetValues("X-Api-Key").Single() != "speech-sample-only" ||
        !Guid.TryParse(request.Headers.GetValues("X-Request-Id").Single(), out var requestId) ||
        body["model_id"].GetValue<string>() != "doubao-seed-tts-3.0" ||
        body["language_code"].GetValue<string>() != "zh" ||
        body["voice_settings"]["speed"].GetValue<double>() != 1.14 ||
        body["voice_settings"]["volume"].GetValue<double>() != 1.05 ||
        body["voice_settings"].AsObject().ContainsKey("pitch") ||
        body["voice_settings"]["instructions"][0].GetValue<string>() != expectedInstruction ||
        body["output_format"]["format"].GetValue<string>() != "pcm" ||
        body["output_format"]["sample_rate"].GetValue<int>() != 24000 ||
        body["text"].GetValue<string>() != "进了！<回放>&继续")
        throw new InvalidDataException("The app did not send the configured Doubao voice, format and original text.");
    speechHeaders.Add(requestId);
    var reply = new System.Net.Http.HttpResponseMessage(speechStatus) { Content = new System.Net.Http.StringContent(speechResponse) };
    if ((int)speechStatus == 403)
        reply.Headers.Add("X-Tt-Logid", "service-header-403");
    if (speechResponse.Contains("???", StringComparison.Ordinal))
        reply.Headers.Add("X-Tt-Logid", "service-unreadable-audio");
    return reply;
})))
{
    var speech = new DoubaoSpeechClient(speechClient, speechUsage.Add);
    var bytes = await speech.SynthesizeAsync(doubaoProfile, "进了！<回放>&继续", default, sampleDirection,
        sampleDelivery.Delivery, purpose: SpeechPurpose.Starter);
    using var speechFile = new MemoryStream(bytes);
    var speechAudio = WavePcm.Read(speechFile);
    if (speechAudio.SampleRate != 24000 || speechAudio.Channels != 1 || !speechAudio.Samples.SequenceEqual(audio.Samples))
        throw new InvalidDataException("The Doubao response did not reach the recording decoder.");
    var legacyPitchFolder = Directory.CreateTempSubdirectory("fm-legacy-pitch-");
    try
    {
        const string draftKey = "legacy-pitch";
        var voiceRoot = Path.Combine(legacyPitchFolder.FullName, "voice");
        var legacyLine = sampleDelivery with
        {
            Text = "进了！<回放>&继续",
            Position = "goal",
            Delivery = sampleDelivery.Delivery with { Pitch = 3 },
        };
        var draftDirectory = Directory.CreateDirectory(Path.Combine(legacyPitchFolder.FullName, draftKey));
        File.WriteAllText(Path.Combine(draftDirectory.FullName, "ordinary.json"),
            System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new
                {
                    Scene = (int)CommentaryScene.Goal, legacyLine.Text, Position = "goal", legacyLine.Direction,
                    Delivery = new { Speed = 1.14, Volume = 1.05, Pitch = 3 },
                },
            }));
        var oldIdentity = "goal\n" + legacyLine.Text + "\n" + BaseVoiceLine.CommentaryBackground + "\n" +
            legacyLine.Direction + "\n" + """{"speed":1.14,"volume":1.05,"pitch":3}""";
        var oldPool = Directory.CreateDirectory(Path.Combine(voiceRoot, BaseVoiceCache.VoiceKey("existing-voice")));
        File.WriteAllBytes(Path.Combine(oldPool.FullName, "goal-" + BaseVoiceCache.VoiceKey(oldIdentity) + ".wav"), bytes);

        var reopened = new StarterDrafts(legacyPitchFolder.FullName, draftKey).Ordinary;
        if (reopened.Single() != legacyLine)
            throw new InvalidDataException("An existing draft must retain its original recording identity after restart.");
        var reopenedCache = new BaseVoiceCache(voiceRoot, TimeSpan.Zero);
        var reuses = 0;
        var cached = await reopenedCache.PrepareAsync("existing-voice", reopened, (_, _) =>
        {
            reuses++;
            return Task.FromResult(bytes);
        });
        if (cached.Ready != 1 || reuses != 0)
            throw new InvalidDataException("Audio generated with an old pitch setting must remain reusable.");

        var prepared = await reopenedCache.PrepareAsync("different-voice", reopened,
            (line, cancellation) => speech.SynthesizeAsync(doubaoProfile, line, cancellation, SpeechPurpose.Adaptive));
        if (prepared.Ready != 1)
            throw new InvalidDataException("A missing recording for an old draft must be synthesized without a pitch override.");
    }
    finally
    {
        legacyPitchFolder.Delete(recursive: true);
    }
    foreach (var (status, response, expectedFailure) in new[]
    {
        (401, "", VoiceServiceFailure.InvalidCredentials),
        (403, "<private response>", VoiceServiceFailure.InvalidRequest),
        (402, "", VoiceServiceFailure.NoBalance),
        (429, "", VoiceServiceFailure.TryAgain),
        (503, "", VoiceServiceFailure.TryAgain),
        (400, "{\"code\":\"invalid_voice_settings\",\"param\":\"voice_settings.speed\",\"message\":\"private text\"}", VoiceServiceFailure.InvalidRequest),
        (200, "{\"event\":\"error\",\"error\":{\"code\":\"voice_access_denied\",\"request_id\":\"request-456\",\"logid\":\"service-body-456\",\"param\":\"S_TestCommentary\",\"message\":\"private text\"}}\n", VoiceServiceFailure.InvalidRequest),
        (200, "{\"event\":\"error\",\"error\":{\"code\":\"invalid_api_key\",\"request_id\":\"speech-sample-only\",\"param\":\"bad\\nfield\"}}\n", VoiceServiceFailure.InvalidCredentials),
        (200, "{\"event\":\"error\",\"error\":{\"code\":\"rate_limit_exceeded\"}}\n", VoiceServiceFailure.TryAgain),
        (429, "{\"error\":{\"code\":\"insufficient_credits\"}}\n", VoiceServiceFailure.NoBalance),
        (200, "{\"event\":\"error\",\"error\":{\"code\":\"service_unavailable\"}}\n", VoiceServiceFailure.TryAgain),
        (200, "{\"event\":\"audio\",\"audio\":\"???\"}\n", VoiceServiceFailure.InvalidAudio),
        (200, $"{{\"event\":\"audio\",\"audio\":\"{simulatedAudio}\"}}\n", VoiceServiceFailure.TryAgain),
        (200, $"{{\"event\":\"audio\",\"audio\":\"{simulatedAudio}\"}}\n{{\"event\":\"final\",\"is_final\":true}}\n", VoiceServiceFailure.InvalidAudio),
    })
    {
        speechStatus = (System.Net.HttpStatusCode)status;
        speechResponse = response;
        try
        {
            await speech.SynthesizeAsync(doubaoProfile, "进了！<回放>&继续", default, sampleDirection, sampleDelivery.Delivery);
            throw new InvalidDataException("A rejected or incomplete Doubao reply was treated as a usable recording.");
        }
        catch (VoiceServiceException failure) when (failure.Failure == expectedFailure) { }
        var expectedDiagnostic = status switch
        {
            403 => "状态 403，服务日志编号 service-header-403",
            400 => "状态 400，错误码 invalid_voice_settings，错误字段 voice_settings.speed",
            200 when response.Contains("voice_access_denied", StringComparison.Ordinal)
                => "状态 200，错误码 voice_access_denied，服务请求编号 request-456，服务日志编号 service-body-456",
            200 when expectedFailure == VoiceServiceFailure.InvalidCredentials => "状态 200，错误码 invalid_api_key",
            200 when response.Contains("???", StringComparison.Ordinal) => "状态 200，服务日志编号 service-unreadable-audio",
            _ => null,
        };
        if (speechUsage[^1].ResponseStatus != status)
            throw new InvalidDataException("Shared diagnostics can use the numeric service status without recording any raw provider fields.");
        if (expectedDiagnostic != null && speechUsage[^1].Diagnostic != expectedDiagnostic)
            throw new InvalidDataException("A rejected Doubao request lost safe diagnostics or reported private fields.");
    }
    var invalidKey = new ModelChoice("invalid", "示例", new JsonObject
    {
        ["provider"] = doubaoProfile.Provider,
        ["model"] = doubaoProfile.Model,
        ["voice"] = doubaoProfile.Voice,
        ["apiKey"] = "sample\r\nkey",
    });
    try
    {
        await speech.SynthesizeAsync(invalidKey, "进了！", default);
        throw new InvalidDataException("A voice service key containing a newline was accepted.");
    }
    catch (VoiceServiceException failure) when (failure.Failure == VoiceServiceFailure.InvalidCredentials) { }
    if (speechUsage.Count != 32 || speechUsage[0].Purpose != SpeechPurpose.Starter ||
        speechUsage[2].Purpose != SpeechPurpose.Adaptive || speechUsage[1].Result != "已收到完整音频" ||
        speechUsage[5].Result != nameof(VoiceServiceFailure.InvalidCredentials) ||
        speechUsage.Chunk(2).Any(pair => pair[0].Result != null || pair[1].Result == null ||
            pair[0].RequestId != pair[1].RequestId || pair[0].Characters != 16) ||
        !speechUsage.Where(row => row.Result == null).Select(row => row.RequestId).SequenceEqual(speechHeaders) ||
        speechHeaders.Distinct().Count() != 16)
        throw new InvalidDataException("Usage must pair each attempted request with its outcome and exclude rejected local input.");
    var requestStarted = new System.Threading.Tasks.TaskCompletionSource();
    using var cancel = new System.Threading.CancellationTokenSource();
    var attemptsWhileCancelling = 0;
    using var blockingHttp = new System.Net.Http.HttpClient(new TestHttpHandler(async (_, cancellation) =>
    {
        attemptsWhileCancelling++;
        requestStarted.TrySetResult();
        await System.Threading.Tasks.Task.Delay(System.Threading.Timeout.Infinite, cancellation);
        throw new InvalidDataException("The blocked speech request unexpectedly completed.");
    }));
    var cancelledUsage = new List<SpeechRequestUsage>();
    var blockingSpeech = new DoubaoSpeechClient(blockingHttp, cancelledUsage.Add);
    var pendingRequest = blockingSpeech.SynthesizeAsync(doubaoProfile, "进了！", cancel.Token, audioChunk: _ => { });
    await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
    cancel.Cancel();
    try
    {
        await pendingRequest.WaitAsync(TimeSpan.FromSeconds(3));
        throw new InvalidDataException("Cancelling an in-flight speech request returned a recording.");
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    try { await blockingSpeech.SynthesizeAsync(doubaoProfile, "进了！", cancel.Token); }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    if (attemptsWhileCancelling != 1 || cancelledUsage.Count != 2 ||
        cancelledUsage[0].Purpose != SpeechPurpose.Streaming || cancelledUsage[0].Characters != 5 ||
        cancelledUsage[0].RequestId != cancelledUsage[1].RequestId || cancelledUsage[1].Result != "已取消")
        throw new InvalidDataException("Usage must track one cancelled stream and exclude requests cancelled before dispatch.");
    Console.WriteLine("Doubao speech: verified request, decoding, permission, quota, interruption and per-request usage with a simulated service.");
}
await LiveSpeechTransitionCheck.Run();
EventRepeatCheck.Run();
MatchPhasePlaybackCheck.Run();

PlaybackPolicyCheck.Run();
await TacticalCommentaryCheck.Run(doubaoProfile, completedResponse);
await TacticalFollowUpCheck.Run(doubaoProfile, completedResponse);
await BackgroundPreparationCheck.Run(doubaoProfile, completedResponse);
await CacheReplaySamples.CheckPromptOrder();
SentenceRepetitionCheck.Run();


var tacticalCue = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 110, 1);
var streamedLine = new LiveLine("sample", "这段比赛节奏开始加快。", "跟随比赛节奏。", default,
    new SpokenLine("这段比赛节奏开始加快。"));


using (var response = new HeldSpeechResponse())
using (var streamingHttp = new System.Net.Http.HttpClient(new TestHttpHandler(_ => System.Threading.Tasks.Task.FromResult(
    new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StreamContent(response) }))))
{
    var firstAudio = new System.Threading.Tasks.TaskCompletionSource<byte[]>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
    var speechTask = new DoubaoSpeechClient(streamingHttp).SynthesizeAsync(doubaoProfile, "漂亮的扑救！", default,
        audioChunk: chunk => firstAudio.TrySetResult(chunk));
    var chunk = await firstAudio.Task.WaitAsync(TimeSpan.FromSeconds(3));
    if (speechTask.IsCompleted || !chunk.SequenceEqual(new byte[] { 0, 128 }))
        throw new InvalidDataException("Streaming must deliver audio before the response closes.");
    response.Finish();
    using var streamedWave = new MemoryStream(await speechTask.WaitAsync(TimeSpan.FromSeconds(3)));
    if (WavePcm.Read(streamedWave).Samples.Length != 1)
        throw new InvalidDataException("The same streamed sample must remain available to the regular recording path.");
}
var partialOpeningSamples = DoubaoSpeechClient.SampleRate * 312 / 1000;
var partialOpeningPcm = Enumerable.Repeat((byte)8, 2 * partialOpeningSamples).ToArray();
using (var response = new HeldSpeechResponse(partialOpeningPcm, new byte[] { 0, 16 }))
using (var streamingHttp = new System.Net.Http.HttpClient(new TestHttpHandler(_ => System.Threading.Tasks.Task.FromResult(
    new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StreamContent(response) }))))
using (var liveAudio = new LiveSpeechAudio(new DoubaoSpeechClient(streamingHttp), doubaoProfile, tacticalCue,
    streamedLine))
{
    await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
    for (var step = 0; step < 300 && liveAudio.PlaybackCounts(0).ReceivedSamples < partialOpeningSamples; step++)
        await System.Threading.Tasks.Task.Delay(10);
    if (liveAudio.PlaybackCounts(0).ReceivedSamples != partialOpeningSamples || liveAudio.Ready)
        throw new InvalidDataException("The observed 312 ms opening fragment must wait for the rest of the first playback block.");
    response.Finish();
    await liveAudio.Response.WaitAsync(TimeSpan.FromSeconds(3));
    if (!liveAudio.Ready)
        throw new InvalidDataException("A complete short statement must be allowed to start without waiting for 800 ms of speech.");
    liveAudio.SkipLeadingSilence();
    liveAudio.Started = true;
    if (liveAudio.ObserveFirstSound(0) || !liveAudio.ObserveFirstSound(1) || liveAudio.ObserveFirstSound(2))
        throw new InvalidDataException("Only the first crossing of an audible sample counts as spoken.");
    var firstBlock = new float[LiveSpeechAudio.StartupBufferSamples];
    liveAudio.Read(firstBlock);
    if (!firstBlock.Take(partialOpeningSamples).All(sample => sample == (short)0x0808 / 32768f) ||
        firstBlock[partialOpeningSamples] != 0.125f ||
        firstBlock.Skip(partialOpeningSamples + 1).Any(sample => sample != 0))
        throw new InvalidDataException("Waiting for the delayed continuation must play the opening and continuation together.");
}
var receivedAtOpening = 2 * DoubaoSpeechClient.SampleRate + LiveSpeechAudio.StartupBufferSamples;
var endOfFirstAudio = 240 + LiveSpeechAudio.StartupBufferSamples;
var firstPlaybackBlock = endOfFirstAudio + 260;
var leadingPcm = new byte[2 * receivedAtOpening];
for (var i = 4 * DoubaoSpeechClient.SampleRate; i < leadingPcm.Length; i += 2)
    leadingPcm[i + 1] = 8;
using (var response = new HeldSpeechResponse(leadingPcm, new byte[] { 0, 16 }))
using (var streamingHttp = new System.Net.Http.HttpClient(new TestHttpHandler(_ => System.Threading.Tasks.Task.FromResult(
    new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new System.Net.Http.StreamContent(response) }))))
using (var liveAudio = new LiveSpeechAudio(new DoubaoSpeechClient(streamingHttp), doubaoProfile, tacticalCue,
    streamedLine, capture: true))
{
    await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
    for (var step = 0; step < 300 && !liveAudio.Ready; step++)
        await System.Threading.Tasks.Task.Delay(10);
    if (!liveAudio.Ready || liveAudio.Response.IsCompleted)
        throw new InvalidDataException("A live line should begin before the final response.");
    liveAudio.SkipLeadingSilence();
    var buffer = new float[firstPlaybackBlock];
    liveAudio.Read(buffer);
    if (buffer[240] != 0.0625f || buffer[endOfFirstAudio] != 0 ||
        liveAudio.PlaybackCounts(firstPlaybackBlock) != (receivedAtOpening, 0, 0, 0, (int?)null, 260))
        throw new InvalidDataException("Long opening silence must be skipped, and a missing segment must emit silence.");
    response.Finish();
    await liveAudio.Response.WaitAsync(TimeSpan.FromSeconds(3));
    if (liveAudio.HasPlayedAll(firstPlaybackBlock + 1))
        throw new InvalidDataException("The final sample must not be cut off after an underrun.");
    liveAudio.Read(buffer);
    if (buffer[0] != 0.125f || liveAudio.HasPlayedAll(firstPlaybackBlock) || !liveAudio.HasPlayedAll(firstPlaybackBlock + 1) ||
        liveAudio.PlaybackCounts(endOfFirstAudio - 40) != (receivedAtOpening + 1, 0, 0, 0, (int?)null, 0) ||
        liveAudio.PlaybackCounts(endOfFirstAudio + 60) != (receivedAtOpening + 1, 1, 60, 60, (int?)endOfFirstAudio, 0) ||
        liveAudio.PlaybackCounts(firstPlaybackBlock + 1) != (receivedAtOpening + 1, 1, 260, 260, (int?)endOfFirstAudio, 0) ||
        liveAudio.PlaybackCounts(firstPlaybackBlock + 100) != (receivedAtOpening + 1, 1, 260, 260, (int?)endOfFirstAudio, 99))
        throw new InvalidDataException("The line must finish only after the final sample actually reaches the speaker.");
    var trace = liveAudio.Capture(firstPlaybackBlock + 1);
    if (trace == null || trace.Chunks.Length != 2 || trace.Reads.Length != 2 ||
        trace.Reads[0].RequestedSamples != firstPlaybackBlock || trace.Reads[0].AvailableSamples != endOfFirstAudio ||
        trace.Reads[1].AvailableSamples != 1 ||
        trace.Received.Length != receivedAtOpening + 1 || trace.Played.Length != firstPlaybackBlock + 1 ||
        !trace.Played.Take(endOfFirstAudio).SequenceEqual(trace.Received.Skip(trace.LeadingSamplesSkipped).Take(endOfFirstAudio)) ||
        trace.Played.Skip(endOfFirstAudio).Take(260).Any(sample => sample != 0) || trace.Played[^1] != trace.Received[^1])
        throw new InvalidDataException("The local trace must isolate inserted silence and preserve every received sample in order.");
}
Console.WriteLine("Live audio: verified opening buffer, complete short lines, prefix trimming, interior gaps and the final sample.");
using (var response = new HeldSpeechResponse())
{
    var requests = 0;
    using var http = new System.Net.Http.HttpClient(new TestHttpHandler(_ =>
    {
        requests++;
        return System.Threading.Tasks.Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new System.Net.Http.StreamContent(response) });
    }));
    var abandoned = new LiveSpeechAudio(new DoubaoSpeechClient(http), doubaoProfile, tacticalCue,
        streamedLine);
    try
    {
        await response.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (abandoned.Ready)
            throw new InvalidDataException("An unfinished reply with only one sample is not ready to play.");
    }
    finally
    {
        abandoned.Dispose();
    }
    try
    {
        await abandoned.Response.WaitAsync(TimeSpan.FromSeconds(3));
        throw new InvalidDataException("Ending a pending live sentence must cancel the response.");
    }
    catch (OperationCanceledException)
    {
        response.Finish();
    }
    if (!abandoned.Response.IsCanceled || abandoned.Ready || requests != 1)
        throw new InvalidDataException("Late data must not revive or retry the canceled live sentence.");
}
Console.WriteLine("Live audio cancellation: verified cancellation before playable sound and no retry.");
var portableLines = new[] { sampleDelivery, modelDecision };
var userOneRequests = new List<JsonNode>();
var userTwoRequests = new List<JsonNode>();
var alternateProfile = new ModelChoice("sample-2", "另一名用户的配音", new JsonObject
{
    ["provider"] = doubaoProfile.Provider,
    ["model"] = doubaoProfile.Model,
    ["apiKey"] = "alternate-test-key",
    ["voice"] = "S_AlternateTestVoice",
});
using (var http = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
{
    var voice = request.RequestUri.Segments[^2].TrimEnd('/');
    var key = request.Headers.GetValues("X-Api-Key").Single();
    var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
    if (voice == doubaoProfile.Voice && key == doubaoProfile.ApiKey)
        userOneRequests.Add(body);
    else if (voice == alternateProfile.Voice && key == alternateProfile.ApiKey)
        userTwoRequests.Add(body);
    else
        throw new InvalidDataException("A user must send only their own selected voice and key.");
    return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new System.Net.Http.StringContent(completedResponse),
    };
})))
{
    var speech = new DoubaoSpeechClient(http);
    foreach (var profile in new[] { doubaoProfile, alternateProfile })
    foreach (var line in portableLines)
    {
        var result = await speech.SynthesizeAsync(profile, line.Text, default, line.Direction, line.Delivery);
        using var stream = new MemoryStream(result);
        if (!WavePcm.Read(stream).Samples.SequenceEqual(audio.Samples))
            throw new InvalidDataException("Both supported voices must return playable audio for the same instructions.");
    }
}
if (userOneRequests.Count != portableLines.Length || userTwoRequests.Count != portableLines.Length ||
    !userOneRequests.Zip(userTwoRequests, JsonNode.DeepEquals).All(equal => equal) ||
    userTwoRequests.Where((_, index) => index > 0).Any(request =>
        request["voice_settings"]["instructions"].ToJsonString().Contains("示例", StringComparison.Ordinal)))
    throw new InvalidDataException("Changing user or voice must not change the delivery instructions or copy names into them.");
Console.WriteLine("Voice portability: two isolated sample accounts used identical instructions for two fixed scenes.");

var cacheDirectory = Directory.CreateTempSubdirectory("fm-ai-voice-check-");
try
{
    var cache = new BaseVoiceCache(cacheDirectory.FullName, TimeSpan.Zero);
    var oldRead = new BaseVoiceLine(CommentaryScene.Goal, "球进了！", Direction: "看到皮球过线后扬起。");
    var changedRead = oldRead with { Direction = "先短促地报进球，再自然落下。" };
    await cache.PrepareAsync("direction-cache", new[] { oldRead }, (_, _) =>
        System.Threading.Tasks.Task.FromResult(wav.ToArray()));
    if (cache.ReadAvailable("direction-cache", new[] { oldRead }).Count != 1 ||
        cache.ReadAvailable("direction-cache", new[] { changedRead }).Count != 0 ||
        cache.ReadAvailable("direction-cache", new[] { oldRead with { Delivery = new VoiceDelivery(Speed: 1.2) } }).Count != 0)
        throw new InvalidDataException("Changing only the speech instruction reused a recording with a different delivery.");
    var interruptionPoint = packagedLines.Count / 3;
    var baselineBytes = wav.ToArray();
    var fullLibraryRequests = 0;
    const string fullVoice = "full-library";
    var firstStartVoiceLock = new MatchVoiceLock(new RecordingCatalog(new Random(1)));
    firstStartVoiceLock.ObserveMatch(101, startsAgain: false);
    RecordingCatalog initialMatchLibrary;
    using (var initialRun = new BaseVoiceRun(cache, fullVoice, packagedLines, (_, _) =>
    {
        if (fullLibraryRequests++ == interruptionPoint)
            throw new VoiceServiceException(VoiceServiceFailure.NoBalance);
        return System.Threading.Tasks.Task.FromResult(baselineBytes);
    }))
    {
        await initialRun.Completion;
        var initialLibrary = new RecordingCatalog(new Random(1));
        if (initialRun.DrainInto(initialLibrary) != new BaseVoiceProgress(interruptionPoint, packagedLines.Count,
                VoiceServiceFailure.NoBalance, interruptionPoint) ||
            initialLibrary.Count != interruptionPoint)
            throw new InvalidDataException("Interrupted full initialization lost finished recordings or its failure state.");
        firstStartVoiceLock.Offer(fullVoice, initialLibrary, complete: false);
        initialMatchLibrary = firstStartVoiceLock.ForMatch(fullVoice);
        var firstMatch = new MatchCommentary();
        var firstKickoff = firstMatch.Observe(opening, 0, false, initialMatchLibrary.HasRecording).Next;
        if (firstKickoff == null || initialMatchLibrary.Reserve(firstKickoff)?.Clip.Audio.Samples.SequenceEqual(audio.Samples) != true)
            throw new InvalidDataException("The first match did not select the kickoff recording generated from an empty library.");
    }
    var resumeCache = new BaseVoiceCache(cacheDirectory.FullName, TimeSpan.Zero);
    var resumedRequests = 0;
    using (var resumedRun = new BaseVoiceRun(resumeCache, fullVoice, packagedLines, (_, _) =>
    {
        resumedRequests++;
        return System.Threading.Tasks.Task.FromResult(baselineBytes);
    }))
    {
        await resumedRun.Completion;
        var resumedLibrary = new RecordingCatalog(new Random(1));
        if (resumedRun.DrainInto(resumedLibrary) != new BaseVoiceProgress(packagedLines.Count, packagedLines.Count,
                Generated: packagedLines.Count - interruptionPoint) ||
            resumedRequests != packagedLines.Count - interruptionPoint || resumedLibrary.Count != packagedLines.Count)
            throw new InvalidDataException("Full initialization did not recover cached clips and generate only the missing clips.");
        foreach (var line in packagedLines)
        {
            var position = line.Position ?? RecordingCatalog.DefaultPosition(line.Scene);
            var exactCue = new CommentaryCue(line.Scene, "full-library", 0, 0, position, exactPositionOnly: true);
            if (resumedLibrary.Reserve(exactCue) == null)
                throw new InvalidDataException($"Full initialization left the position {position} unavailable.");
        }
        firstStartVoiceLock.Offer(fullVoice, resumedLibrary, complete: true);
        if (firstStartVoiceLock.ForMatch(fullVoice) != initialMatchLibrary ||
            initialMatchLibrary.Count != interruptionPoint)
            throw new InvalidDataException("Resuming generation changed the recordings available to the running match.");
        firstStartVoiceLock.ObserveMatch(102, startsAgain: false);
        var nextMatchLibrary = firstStartVoiceLock.ForMatch(fullVoice);
        var nextMatch = new MatchCommentary();
        var nextIntroduction = nextMatch.Observe(prematchLineup, 0, false, nextMatchLibrary.HasRecording).Next;
        if (nextIntroduction != null || nextMatchLibrary.Count <= initialMatchLibrary.Count)
            throw new InvalidDataException("The new library must not reactivate fixed introductions.");
    }
    var completedLibrary = await resumeCache.PrepareAsync(fullVoice, packagedLines, (_, _) =>
        throw new InvalidDataException("A complete voice library unexpectedly requested another recording."));
    if (completedLibrary != new BaseVoiceProgress(packagedLines.Count, packagedLines.Count))
        throw new InvalidDataException("Reopening a complete voice library did not report pure reuse.");
    var starterCatalog = cache.ReadAvailable(fullVoice, packagedLines);
    var deniedGoalMatch = new MatchCommentary();
    var offence = new MatchSnapshot(1200, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 1200, "EventGoalDisallowed") });
    var deniedGoalCue = deniedGoalMatch.Observe(offence, 0, false, starterCatalog.HasRecording).Next;
    if (deniedGoalCue?.Scene != CommentaryScene.DisallowedGoal ||
        starterCatalog.Reserve(deniedGoalCue)?.Clip.Name != starterCatalog.Select(CommentaryScene.DisallowedGoal)?.Name)
        throw new InvalidDataException("The game event for disallowing a goal did not play an appropriate starter recording.");
    if (starterCatalog.Select(CommentaryScene.LongRangeGoalReplay)?.Name != starterCatalog.Select(CommentaryScene.GoalReplay)?.Name ||
        starterCatalog.Select(CommentaryScene.VarGoalOverturnedOffside)?.Name == starterCatalog.Select(CommentaryScene.VarGoalConfirmed)?.Name ||
        starterCatalog.Select(CommentaryScene.DisallowedGoal)?.Name == starterCatalog.Select(CommentaryScene.Goal)?.Name ||
        starterCatalog.Reserve(new CommentaryCue(CommentaryScene.VarReview, "test", 0, 0,
            "varreview/penalty-not-awarded", exactPositionOnly: true)) == null ||
        starterCatalog.Select(CommentaryScene.ShootoutAdvances)?.Name != starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Select(CommentaryScene.ShootoutTournamentWon)?.Name != starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Select(CommentaryScene.ShootoutLost)?.Name == starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Reserve(new CommentaryCue(CommentaryScene.TrophyLift, "test", 0, 0,
            "trophycelebration/beat-0", exactPositionOnly: true)) == null ||
        starterCatalog.HasRecording(new CommentaryCue(CommentaryScene.WeatherWindy, "test", 0, 0)))
        throw new InvalidDataException("The starter pool must share compatible speech without mixing outcomes or inventing weather.");
    Console.WriteLine($"Full baseline: preserved {interruptionPoint} recordings after interruption and resumed the remaining {resumedRequests}.");
    var lines = new[]
    {
        new BaseVoiceLine(CommentaryScene.Kickoff, "哨声响起，比赛开始。"),
        new BaseVoiceLine(CommentaryScene.CornerAwarded, "皮球出了底线，进攻一方赢得角球。"),
    };
    var attempts = 0;
    var interrupted = await cache.PrepareAsync("voice-one", lines, (line, _) =>
    {
        attempts++;
        return line.Text == lines[0].Text
            ? System.Threading.Tasks.Task.FromResult(wav.ToArray())
            : System.Threading.Tasks.Task.FromException<byte[]>(new VoiceServiceException(VoiceServiceFailure.NoBalance));
    });
    if (interrupted.Ready != 1 || interrupted.Failure != VoiceServiceFailure.NoBalance || attempts != 2 ||
        cache.ReadAvailable("voice-one", lines).Count != 1)
        throw new InvalidDataException("The voice cache did not preserve completed clips or stop after a balance error.");

    attempts = 0;
    var resumed = await cache.PrepareAsync("voice-one", lines, (line, _) =>
    {
        if (line.Text == lines[0].Text)
            throw new InvalidDataException("A prepared baseline line was submitted again.");
        attempts++;
        return attempts < 3
            ? System.Threading.Tasks.Task.FromException<byte[]>(new VoiceServiceException(VoiceServiceFailure.TryAgain))
            : System.Threading.Tasks.Task.FromResult(wav.ToArray());
    });
    if (resumed.Ready != 2 || resumed.Failure != null || attempts != 3 ||
        cache.ReadAvailable("voice-two", lines).Count != 0)
        throw new InvalidDataException("The voice cache did not retry, resume or keep voice profiles separate.");

    var enteredSecondRequest = new System.Threading.Tasks.TaskCompletionSource<bool>();
    var secondRequest = new System.Threading.Tasks.TaskCompletionSource<byte[]>();
    using var run = new BaseVoiceRun(cache, "voice-two", lines, (line, cancellation) =>
    {
        if (line.Text == lines[0].Text)
            return System.Threading.Tasks.Task.FromResult(wav.ToArray());
        enteredSecondRequest.SetResult(true);
        return secondRequest.Task.WaitAsync(cancellation);
    });
    await enteredSecondRequest.Task.WaitAsync(TimeSpan.FromSeconds(5));
    var preparing = new RecordingCatalog(new Random(5));
    var waitingForSecond = run.DrainInto(preparing);
    if (waitingForSecond?.Ready != 1 || preparing.Count != 1)
        throw new InvalidDataException("Background preparation did not offer its first completed recording while the next one was pending.");
    var preparationLock = new MatchVoiceLock(new RecordingCatalog(new Random(2)));
    preparationLock.Offer("voice-two", preparing, complete: false);
    var playingEarly = preparationLock.ForMatch("voice-two");
    secondRequest.SetResult(wav.ToArray());
    await run.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    if (run.DrainInto(preparing)?.Ready != 2 || playingEarly.Count != 1)
        throw new InvalidDataException("A background result changed the recording list of an already locked match.");
    preparationLock.ResetMatch();
    if (preparationLock.ForMatch("voice-two").Count != 2)
        throw new InvalidDataException("The next match did not use both available baseline recordings.");

    attempts = 0;
    var rejected = await cache.PrepareAsync("voice-auth-error", lines, (_, _) =>
    {
        attempts++;
        return System.Threading.Tasks.Task.FromException<byte[]>(new VoiceServiceException(VoiceServiceFailure.InvalidCredentials));
    });
    if (rejected.Ready != 0 || rejected.Failure != VoiceServiceFailure.InvalidCredentials || attempts != 1)
        throw new InvalidDataException("A rejected voice-service key was retried.");
    attempts = 0;
    var unavailable = await cache.PrepareAsync("voice-unavailable", lines, (_, _) =>
    {
        attempts++;
        return System.Threading.Tasks.Task.FromException<byte[]>(new VoiceServiceException(VoiceServiceFailure.TryAgain));
    });
    if (unavailable.Ready != 0 || unavailable.Failure != VoiceServiceFailure.TryAgain || attempts != 3)
        throw new InvalidDataException("A voice-service outage did not stop at the retry limit.");
    var undecodable = await cache.PrepareAsync("voice-invalid-audio", lines,
        (_, _) => System.Threading.Tasks.Task.FromResult(new byte[] { 1, 2, 3 }));
    if (undecodable.Failure != VoiceServiceFailure.InvalidAudio || cache.ReadAvailable("voice-invalid-audio", lines).Count != 0)
        throw new InvalidDataException("Invalid provider audio was saved as a ready recording.");
    var submittedSpeech = new List<string>();
    var connected = false;
    using var disconnectedClient = new System.Net.Http.HttpClient(new TestHttpHandler(async request =>
    {
        var requestBody = JsonNode.Parse(await request.Content.ReadAsStringAsync());
        if (requestBody["voice_settings"]["speed"] != null || requestBody["voice_settings"]["volume"] != null ||
            requestBody["voice_settings"]["pitch"] != null ||
            requestBody["voice_settings"]["instructions"].AsArray().Count != 0)
            throw new InvalidDataException("A fixed speed, loudness, or pitch replaced an unspecified setting.");
        var text = requestBody["text"].GetValue<string>();
        submittedSpeech.Add(text);
        if (!connected && text == lines[1].Text)
            throw new System.Net.Http.HttpRequestException("Simulated network failure.");
        return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new System.Net.Http.StringContent(completedResponse),
        };
    }));
    var retryUsage = new List<SpeechRequestUsage>();
    var recoveringSpeech = new DoubaoSpeechClient(disconnectedClient, retryUsage.Add);
    var offline = await cache.PrepareAsync("actual-transport-check", lines,
        (line, cancellation) => recoveringSpeech.SynthesizeAsync(doubaoProfile, line, cancellation, SpeechPurpose.Starter));
    if (offline.Failure != VoiceServiceFailure.TryAgain || offline.Ready != 1 ||
        !submittedSpeech.SequenceEqual(new[] { lines[0].Text, lines[1].Text, lines[1].Text, lines[1].Text }))
        throw new InvalidDataException("A transport failure did not preserve the earlier recording and bound the retries.");
    submittedSpeech.Clear();
    connected = true;
    var onlineAgain = await cache.PrepareAsync("actual-transport-check", lines,
        (line, cancellation) => recoveringSpeech.SynthesizeAsync(doubaoProfile, line, cancellation, SpeechPurpose.Starter));
    if (onlineAgain.Failure != null || onlineAgain.Ready != 2 ||
        !submittedSpeech.SequenceEqual(new[] { lines[1].Text }))
        throw new InvalidDataException("Recovery sent an already prepared recording to the speech service again.");
    if (retryUsage.Count != 10 || retryUsage.Any(item => item.Purpose != SpeechPurpose.Starter) ||
        retryUsage.Where(item => item.Result == null).Select(item => item.RequestId).Distinct().Count() != 5 ||
        retryUsage.Count(item => item.Result == "连接失败或超时") != 3)
        throw new InvalidDataException("Every actual retry must be accounted for separately without recounting the cached line.");
    var completeRequest = new System.Threading.Tasks.TaskCompletionSource<byte[]>();
    var sharedRequests = 0;
    System.Threading.Tasks.Task<byte[]> OneRequest(BaseVoiceLine _, System.Threading.CancellationToken cancellation)
    {
        sharedRequests++;
        return completeRequest.Task.WaitAsync(cancellation);
    }
    var oneLine = lines.Take(1).ToArray();
    var firstRequest = cache.PrepareAsync("same-voice", oneLine, OneRequest);
    var overlappingRequest = cache.PrepareAsync("same-voice", oneLine, OneRequest);
    completeRequest.SetResult(wav.ToArray());
    await System.Threading.Tasks.Task.WhenAll(firstRequest, overlappingRequest).WaitAsync(TimeSpan.FromSeconds(5));
    if (sharedRequests != 1)
        throw new InvalidDataException("Two preparations requested the same missing voice recording twice.");

    var remembering = new MatchVoiceLock(new RecordingCatalog(new Random(7)), cache.RememberLastVoice);
    remembering.Offer("voice-two", preparing, complete: true);
    remembering.ForMatch("voice-two");
    var reopenedCache = new BaseVoiceCache(cacheDirectory.FullName, TimeSpan.Zero);
    var remembered = reopenedCache.ReadLastVoice(lines);
    if (remembered is not { Catalog.Count: 2 } previousVoice)
        throw new InvalidDataException("The previous voice could not be recovered after a restart.");
    var afterRestart = new MatchVoiceLock(new RecordingCatalog(new Random(7)));
    afterRestart.RestoreFallback(previousVoice.Key, previousVoice.Catalog, complete: true);
    afterRestart.Offer("same-voice", reopenedCache.ReadAvailable("same-voice", oneLine), complete: false);
    if (afterRestart.ForMatch("same-voice").Count != 2)
        throw new InvalidDataException("An incomplete new voice displaced the previous stable voice after restart.");
    var restoredLate = new MatchVoiceLock(new RecordingCatalog(new Random(7)), reopenedCache.RememberLastVoice);
    restoredLate.Offer("same-voice", reopenedCache.ReadAvailable("same-voice", oneLine), complete: false);
    var earlyNewVoice = restoredLate.ForMatch("same-voice");
    if (earlyNewVoice.Count != 1 || reopenedCache.ReadLastVoice(lines)?.Key != previousVoice.Key)
        throw new InvalidDataException("An incomplete voice overwrote the saved fallback while it was being restored.");
    restoredLate.RestoreFallback(previousVoice.Key, previousVoice.Catalog, complete: true);
    if (restoredLate.ForMatch("same-voice") != earlyNewVoice)
        throw new InvalidDataException("Restoring the fallback changed the voice in the current match.");
    restoredLate.ResetMatch();
    if (restoredLate.ForMatch("same-voice").Count != 2)
        throw new InvalidDataException("A fallback restored late was ignored by the next match.");
    restoredLate.Offer("same-voice", reopenedCache.ReadAvailable("same-voice", oneLine), complete: true);
    if (restoredLate.ForMatch("same-voice").Count != 2)
        throw new InvalidDataException("Finishing a replacement switched the voice of the current match.");
    restoredLate.ResetMatch();
    if (restoredLate.ForMatch("same-voice").Count != 1 ||
        reopenedCache.ReadLastVoice(lines) is not { Catalog.Count: 1 } newVoice ||
        newVoice.Key == previousVoice.Key)
        throw new InvalidDataException("The completed replacement was not selected and remembered for the next match.");
    restoredLate.RestoreFallback(previousVoice.Key, previousVoice.Catalog, complete: true);
    restoredLate.ResetMatch();
    if (restoredLate.ForMatch("not-yet-available").Count != 1)
        throw new InvalidDataException("A delayed disk read replaced a newer complete voice.");

    var genericVerdicts = packagedLines.Where(line => line.Position == null && line.Scene is
        (CommentaryScene.VarReview or CommentaryScene.VarGoalOverturnedOffside)).ToArray();
    var verdictLines = genericVerdicts.Concat(new[]
    {
        new BaseVoiceLine(CommentaryScene.VarReview, "门线险情。", "goallinetechnology/not-goal"),
        new BaseVoiceLine(CommentaryScene.VarReview, "等待门线判定。", "goallinetechnology/sequence/wait"),
        new BaseVoiceLine(CommentaryScene.VarReview, "球没有完全越过门线。", "goallinetechnology/sequence/no-goal"),
    }).ToArray();
    System.Threading.Tasks.Task<byte[]> VerdictAudio(BaseVoiceLine _, System.Threading.CancellationToken cancellation) =>
        System.Threading.Tasks.Task.FromResult(wav.ToArray());
    var weatherLines = new[]
    {
        new BaseVoiceLine(CommentaryScene.DynamicIntroductionFlavour, "比赛马上开始。"),
        new BaseVoiceLine(CommentaryScene.DynamicIntroductionFlavour, "现场有小雨。", "team-intros/weather/compact/core/light-rain"),
    };
    var rainyLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(),
        "PremierLeague", lineupVisible: true, weather: "Rain");
    await cache.PrepareAsync("weather-voice", weatherLines.Where(line => line.Position == null).ToArray(), VerdictAudio);
    var weatherCatalog = cache.ReadAvailable("weather-voice", weatherLines);
    match.Reset();
    if (match.Observe(rainyLineup, 0, false, weatherCatalog.HasRecording).Next != null)
        throw new InvalidDataException("A generic introduction was substituted for the missing rain recording.");
    await cache.PrepareAsync("weather-voice", weatherLines, VerdictAudio);
    weatherCatalog = cache.ReadAvailable("weather-voice", weatherLines);
    match.Reset();
    var rain = match.Observe(rainyLineup, 0, false, weatherCatalog.HasRecording).Next;
    if (rain != null)
        throw new InvalidDataException("A legacy rain recording must not play during lineup.");

    await cache.PrepareAsync("verdict-voice", genericVerdicts, VerdictAudio);
    var verdictCatalog = cache.ReadAvailable("verdict-voice", verdictLines);
    match.Reset();
    var independentGoal = new MatchSnapshot(800, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 800, "EventGoalScored") });
    var independentCue = match.ObserveAfterGoalDetails(independentGoal, 0, false, _ => true).Next;
    match.MarkPlaybackStarted(independentCue, 0);
    var missingVerdict = match.Observe(goalLineReview, 1, true, verdictCatalog.HasRecording);
    if (missingVerdict.Next != null || missingVerdict.StopCurrent)
        throw new InvalidDataException("An incomplete goal-line sequence could play an offside or generic review verdict.");
    await cache.PrepareAsync("verdict-voice", verdictLines, VerdictAudio);
    verdictCatalog = cache.ReadAvailable("verdict-voice", verdictLines);
    match.Reset();
    var verdict = match.Observe(goalLineReview, 0, false, verdictCatalog.HasRecording).Next;
    if (verdict?.AudioPosition != "goallinetechnology/sequence/no-goal" ||
        verdictCatalog.Reserve(verdict)?.Position != verdict.AudioPosition)
        throw new InvalidDataException("A known goal-line verdict did not select its own recording position.");
    match.MarkPlaybackStarted(verdict, 0);
    if (match.Observe(goalLineReview, 5.5, false, verdictCatalog.HasRecording).Next != null)
        throw new InvalidDataException("A known goal-line verdict was followed by an outdated review.");
Console.WriteLine("Baseline recordings: verified legacy samples, partial initialization, failures, retries and match locking.");
}
finally
{
    cacheDirectory.Delete(recursive: true);
}

var catalog = new RecordingCatalog(new Random(7));
catalog.Add(CommentaryScene.LeftPass, "left-a.wav", audio);
catalog.Add(CommentaryScene.LeftPass, "left-b.wav", audio);
catalog.Add(CommentaryScene.LeftPass, "left-c.wav", audio);
catalog.Add(CommentaryScene.RightPass, "right.wav", audio);
var voiceLock = new MatchVoiceLock(new RecordingCatalog(new Random(3)));
var pendingVoice = new RecordingCatalog(new Random(3));
pendingVoice.Add(CommentaryScene.Kickoff, "new-kickoff.wav", audio);
voiceLock.Offer("old", catalog, complete: true);
var firstLock = voiceLock.ForMatch("old");
if (firstLock.Count != catalog.Count || firstLock.Select(CommentaryScene.RightPass)?.Name != "right.wav")
    throw new InvalidDataException("The current match did not lock the available voice.");
if (!voiceLock.HasLockedRecordingsFor(BaseVoiceCache.VoiceKey("old")) ||
    voiceLock.HasLockedRecordingsFor(BaseVoiceCache.VoiceKey("new")) || voiceLock.HasLockedRecordingsFor(null))
    throw new InvalidDataException("Tactical speech must require the exact voice selected for the current match.");
voiceLock.Offer("new", pendingVoice, complete: false);
if (voiceLock.ForMatch("new") != firstLock)
    throw new InvalidDataException("Changing the voice affected a match already in progress.");
voiceLock.ResetMatch();
var secondLock = voiceLock.ForMatch("new");
if (secondLock.Count != catalog.Count || secondLock.Select(CommentaryScene.RightPass)?.Name != "right.wav")
    throw new InvalidDataException("A partial replacement displaced the existing voice.");
var readyVoice = new RecordingCatalog(new Random(3));
readyVoice.Add(CommentaryScene.Kickoff, "new-kickoff.wav", audio);
readyVoice.Add(CommentaryScene.RightPass, "new-right.wav", audio);
voiceLock.Offer("new", readyVoice, complete: true);
if (voiceLock.ForMatch("new") != secondLock)
    throw new InvalidDataException("Finishing a replacement affected a match already in progress.");
voiceLock.ResetMatch();
if (voiceLock.ForMatch("new").Select(CommentaryScene.RightPass)?.Name != "new-right.wav")
    throw new InvalidDataException("The next match did not lock the completed replacement.");
voiceLock.Offer("new", pendingVoice, complete: false);
voiceLock.ResetMatch();
if (voiceLock.ForMatch("new").Select(CommentaryScene.RightPass)?.Name != "new-right.wav")
    throw new InvalidDataException("A partial refresh replaced a complete voice that was already available.");
var firstRunVoiceLock = new MatchVoiceLock(new RecordingCatalog(new Random(3)));
firstRunVoiceLock.Offer("new", pendingVoice, complete: false);
var earlyLock = firstRunVoiceLock.ForMatch("new");
if (earlyLock.Count != 1 || earlyLock.Select(CommentaryScene.Kickoff)?.Name != "new-kickoff.wav")
    throw new InvalidDataException("An early match did not use its ready baseline recordings.");
pendingVoice.Add(CommentaryScene.CornerAwarded, "new-corner.wav", audio);
if (earlyLock.Select(CommentaryScene.CornerAwarded) != null)
    throw new InvalidDataException("A recording added during the match leaked into the locked snapshot.");
firstRunVoiceLock.ResetMatch();
if (firstRunVoiceLock.ForMatch("new").Select(CommentaryScene.CornerAwarded)?.Name != "new-corner.wav")
    throw new InvalidDataException("A later match did not receive the newly available recording.");
var matchIdentityLock = new MatchVoiceLock(catalog);
var unlabelledRecordings = new MatchVoiceLock(catalog);
if (unlabelledRecordings.ForMatch("new").Count == 0 ||
    unlabelledRecordings.HasLockedRecordingsFor(BaseVoiceCache.VoiceKey("new")))
    throw new InvalidDataException("Unlabelled local recordings must not approve a different tactical voice.");
var emptyVoiceLock = new MatchVoiceLock(new RecordingCatalog(new Random(3)));
if (emptyVoiceLock.ForMatch("new").Count != 0 || emptyVoiceLock.HasLockedRecordingsFor(BaseVoiceCache.VoiceKey("new")))
    throw new InvalidDataException("Selecting a profile without a ready recording must not approve tactical speech.");
matchIdentityLock.ObserveMatch(0, startsAgain: true);
matchIdentityLock.Offer("new", pendingVoice, complete: true);
var provisional = matchIdentityLock.ForMatch("new");
matchIdentityLock.ObserveMatch(14, startsAgain: false);
matchIdentityLock.Offer("other", readyVoice, complete: true);
matchIdentityLock.ObserveMatch(14, startsAgain: true);
if (matchIdentityLock.ForMatch("other") != provisional)
    throw new InvalidDataException("Resolving or recreating the same match view reset its voice lock.");
matchIdentityLock.ObserveMatch(15, startsAgain: false);
if (matchIdentityLock.ForMatch("other").Select(CommentaryScene.RightPass)?.Name != "new-right.wav")
    throw new InvalidDataException("The next verified match did not apply the ready voice.");

var playedNames = new System.Collections.Generic.HashSet<string>();
string previous = "";
for (var i = 0; i < 4; i++)
{
    var choice = catalog.Select(CommentaryScene.LeftPass);
    if ((i < 3 && !playedNames.Add(choice.Name)) || choice.Name == previous)
        throw new InvalidDataException("A recent recording was selected while another one was available.");
    previous = choice.Name;
}
if (catalog.Select(CommentaryScene.RightPass).Name != "right.wav" ||
    catalog.Select(CommentaryScene.HalfTimeLevel) != null)
    throw new InvalidDataException("An unrelated scenario's recording was selected.");
Console.WriteLine("Recording selection: verified recent avoidance and independent scene pools.");
var quickCatalog = new RecordingCatalog(new FirstChoiceRandom());
var recentSpeech = new RecentCommentary();
var running = new CommentaryCue(CommentaryScene.Run, "EventRunPastOpponent", 4763, 0);
quickCatalog.Add(CommentaryScene.Run, new Recording("run-a.wav", audio, text: "前面有空档！"));
quickCatalog.Add(CommentaryScene.Dribble, new Recording("other-position.wav", audio, text: "前面有空档。"));
var initialRunLine = recentSpeech.Reserve(quickCatalog, running, 0, out var initialDuplicate);
if (initialRunLine?.Clip.Name != "run-a.wav" || initialDuplicate != null)
    throw new InvalidDataException("The first line should be eligible.");
recentSpeech.MarkStarted(initialRunLine);
var secondRun = new CommentaryCue(CommentaryScene.Run, "EventRunPastOpponent", 4772, 2.25);
if (recentSpeech.Reserve(quickCatalog, secondRun, 2.25, out var repeatedRun) != null || repeatedRun?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("A line still playing must not interrupt itself.");
recentSpeech.MarkEnded(2.5);
recentSpeech.MarkEnded(3);
var dribbleCue = new CommentaryCue(CommentaryScene.Dribble, "EventCreateSpaceWithSkillMove", 4776, 3);
if (recentSpeech.Reserve(quickCatalog, dribbleCue, 3, out var repeatedElsewhere) != null ||
    repeatedElsewhere?.Clip.Name != "other-position.wav")
    throw new InvalidDataException("A copy of the same spoken words in another position cannot evade the guard.");
quickCatalog.Add(CommentaryScene.Dribble, "new-line.wav", audio);
var different = recentSpeech.Reserve(quickCatalog, dribbleCue, 3, out var replacedLine);
if (different?.Clip.Name != "new-line.wav" || replacedLine?.Clip.Name != "other-position.wav")
    throw new InvalidDataException("A different line should still be available.");
if (recentSpeech.Reserve(quickCatalog, secondRun, 3.5, out _) != null ||
    recentSpeech.Reserve(quickCatalog, secondRun, 3.501, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("The one-second window must start at actual playback end and not extend after skips.");
recentSpeech.MarkStarted(different);
if (recentSpeech.Reserve(quickCatalog, secondRun, 3.4, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("An intervening line must release the older line.");
recentSpeech.MarkStarted(initialRunLine);
recentSpeech.Clear();
if (recentSpeech.Reserve(quickCatalog, secondRun, 2.25, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("The new match should not inherit the previous match's short-term guard.");

quickCatalog.Add(CommentaryScene.Run, new Recording("run-alt.wav", audio, text: "带球冲起来了！"));
recentSpeech.MarkStarted(initialRunLine);
var alternateUnnamed = recentSpeech.Reserve(quickCatalog, secondRun, 4.1, out var rejectedUnnamed);
if (alternateUnnamed?.Clip.Name != "run-alt.wav" || rejectedUnnamed?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("A blocked unnamed body should select a genuinely different line.");
Console.WriteLine("Short playback repetition: verified timing, alternatives, interruption and match reset.");
var reservations = new RecordingCatalog(new FirstChoiceRandom());
reservations.Add(CommentaryScene.LeftPass, "first.wav", audio);
reservations.Add(CommentaryScene.LeftPass, "second.wav", audio);
var reservationCue = new CommentaryCue(CommentaryScene.LeftPass, "reserve-check", 0, 0);
var abandonedReservation = reservations.Reserve(reservationCue);
var activeReservation = reservations.Reserve(reservationCue);
if (abandonedReservation?.Clip.Name != "first.wav" || activeReservation?.Clip.Name != "first.wav")
    throw new InvalidDataException("A reserved sound was treated as recently played before playback started.");
reservations.MarkPlayed(activeReservation);
if (reservations.Reserve(reservationCue)?.Clip.Name != "second.wav")
    throw new InvalidDataException("The avoidance history did not keep the clip that really played.");

var dangerous = new MatchSnapshot(146, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(7, 146, "EventPromisingPosition") });
catalog.Add(CommentaryScene.DangerousAttack, "generic-attack.wav", audio);
match.Reset();
var attack = match.Observe(dangerous, 0, false, catalog.HasRecording).Next;
if (attack?.AudioPosition != "dangerousattack/alert" ||
    catalog.Select(attack.Scene, attack.AudioPosition)?.Name != "generic-attack.wav")
    throw new InvalidDataException("The attack did not request the reference position or fall back to its own scene.");
catalog.RegisterPosition("dangerousattack/alert");
match.Reset();
if (match.Observe(dangerous, 0, false, catalog.HasRecording).Next != null)
    throw new InvalidDataException("An existing but empty special position unexpectedly played a different position.");
catalog.Add(CommentaryScene.DangerousAttack, "alert.wav", audio, "dangerousattack/alert");
match.Reset();
attack = match.Observe(dangerous, 0, false, catalog.HasRecording).Next;
if (catalog.Select(attack.Scene, attack.AudioPosition)?.Name != "alert.wav")
    throw new InvalidDataException("The attack did not select the more specific recording.");
Console.WriteLine("Selection positions: verified the dangerous-attack alert and its category fallback.");

var referenceRecordings = new RecordingCatalog(new Random(11));
var partialFixture = new FixtureDisplayNames("主队", "客队", null);
var completeFixture = partialFixture with { Competition = "杯赛" };
if (FixtureDisplayNames.ReadName("<link=\"0\"><style=\"Norml\">瓦伦西亚</style></link>") != "瓦伦西亚" ||
    FixtureDisplayNames.ReadName("<color=\"#FFFFFF\"><link=\"0\"><style=\"Norml\">西甲联赛</style></link></color>") != "西甲联赛" ||
    FixtureDisplayNames.ReadName("<b> </b>") != null ||
    FixtureDisplayNames.ReadName(" FC <X> ") != "FC <X>")
    throw new InvalidDataException("Fixture names must strip UI markup before lookup and synthesis.");
FixtureDisplayNames? boundFixture = null;
if (!FixtureDisplayNames.TryMerge(ref boundFixture, partialFixture) ||
    !FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture) ||
    !FixtureDisplayNames.TryMerge(ref boundFixture, partialFixture) || boundFixture != completeFixture ||
    FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture with { Away = "其他队" }) ||
    FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture with { Competition = "其他赛事" }) ||
    boundFixture != completeFixture)
    throw new InvalidDataException("A late competition name may complete the same teams only, and conflicting panels must be rejected.");

{
    var protectedOpening = new MatchCommentary();
    var lineups = prematchLineup;
    var introduction = protectedOpening.Observe(lineups, 0, false, _ => true, MatchPhasePlaybackCheck.Introduction(protectedOpening)).Next;
    if (introduction?.IsPrematch != true)
        throw new InvalidDataException("A ready smart introduction should start at lineup.");
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    var kickoff = new MatchSnapshot(2, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 2, "EventKickOff") });
    var skippedLineup = protectedOpening.Observe(kickoff, 0.45, true, _ => true);
    var betweenOpeningHighlights = new MatchSnapshot(3, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>());
    var idleDecision = protectedOpening.Observe(betweenOpeningHighlights, 0.7, true, _ => true);
    if (skippedLineup.Next != null || skippedLineup.StopCurrent || skippedLineup.FadeCurrent ||
        idleDecision.Next != null || idleDecision.StopCurrent || idleDecision.FadeCurrent)
        throw new InvalidDataException("Skipping the lineup and starting play must let the spoken introduction finish.");
    var expiredOpening = protectedOpening.Observe(betweenOpeningHighlights, 16, true, _ => true);
    if (expiredOpening.Next != null || expiredOpening.StopCurrent || expiredOpening.FadeCurrent ||
        protectedOpening.Observe(betweenOpeningHighlights, 17, false, _ => true).Next?.Scene == CommentaryScene.Kickoff ||
        protectedOpening.Observe(kickoff, 18, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("An expired kickoff must not play or cut the opening introduction.");

    protectedOpening.Reset();
    introduction = protectedOpening.Observe(lineups, 0, false, _ => true, MatchPhasePlaybackCheck.Introduction(protectedOpening)).Next;
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    protectedOpening.Observe(kickoff, 0.45, true, _ => true);
    var earlyGoal = new MatchSnapshot(15, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 15, "EventGoalScored", team: "Home") });
    if (protectedOpening.ObserveAfterGoalDetails(earlyGoal, 0.8, true, _ => true).Next?.Scene != CommentaryScene.Goal)
        throw new InvalidDataException("A confirmed goal must still take over a spoken introduction.");
    if (protectedOpening.Observe(betweenOpeningHighlights, 3, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("A goal taking over must not be followed by the stale opening kickoff.");

    protectedOpening.Reset();
    introduction = protectedOpening.Observe(lineups, 0, false, _ => true, MatchPhasePlaybackCheck.Introduction(protectedOpening)).Next;
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    protectedOpening.Observe(kickoff, 0.45, true, _ => true);
    var openingReplay = new MatchSnapshot(2, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
    if (!protectedOpening.Observe(openingReplay, 0.8, true, _ => true).FadeCurrent ||
        protectedOpening.Observe(betweenOpeningHighlights, 3, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("A replay may stop an opening introduction and discard the queued kickoff.");

}

var sameNamedPlayers = new[] { new MatchPlayer(11, "Home", "小林"), new MatchPlayer(22, "Away", "小林"),
    new MatchPlayer(33, "Home", "小林") };
if (MatchPlayer.ReadSpokenName(" 张琳芃 ", "张") != "张" ||
    MatchPlayer.ReadSpokenName("埃尔林·哈兰德", "哈兰德") != "哈兰德" ||
    MatchPlayer.ReadSpokenName("拉明·亚马尔", "拉明·亚马尔") != "拉明·亚马尔" ||
    MatchPlayer.ReadSpokenName(" 范·布雷蒙 ", "１２") != "范·布雷蒙" ||
    MatchPlayer.ReadSpokenName("欧阳明", " · ") != "欧阳明" ||
    !string.IsNullOrWhiteSpace(MatchPlayer.ReadSpokenName("123", " － ")) ||
    MatchPlayer.ReadSpokenName("Virgil van Dijk", " Van Dijk ") != "Van Dijk" ||
    MatchPlayer.ReadSpokenName("João Félix", "Félix") != "Félix" ||
    MatchPlayer.ReadSpokenName("Kevin De Bruyne", " ") != "Kevin De Bruyne" ||
    MatchPlayer.ReadSpokenName(null, "Salah") != "Salah")
    throw new InvalidDataException("Prefer a valid shirt name, then the intact display name, or skip naming.");
var identified = MatchPlayer.Resolve("Home", new[] { 22, 11 }, sameNamedPlayers);
var sameNameRoster = sameNamedPlayers.Append(new MatchPlayer(44, "Away", "小林明")).ToArray();
var namedSave = MatchPlayer.ResolveSave("Home", new[] { 11 }, sameNameRoster, "小林扑出射门。");
var namedSub = MatchPlayer.IncomingSubstitute("Home", new[] { 22, 33 }, sameNameRoster, "换上小林。");
if (namedSave?.Id != 11 || namedSub?.Id != 33 ||
    MatchPlayer.IncomingSubstitute("Away", new[] { 22 }, sameNameRoster, "换上小林。")?.Id != 22 ||
    MatchPlayer.ResolveSave("Home", new[] { 11, 33 }, sameNameRoster, "小林扑出射门。") != null ||
    MatchPlayer.IncomingSubstitutes("Home", new[] { 11, 33 }, sameNameRoster, "换上小林。").Length != 0 ||
    MatchPlayer.ResolveSave("Home", new[] { 11 }, sameNameRoster, "小林明扑出射门。") != null ||
    MatchPlayer.IncomingSubstitute("Home", new[] { 11 }, sameNameRoster, "换上小林明。") != null)
    throw new InvalidDataException($"Use event identities for namesakes. Save expected 11, got {namedSave?.Id}; substitute expected 33, got {namedSub?.Id}.");
var subsRoster = new[] { new MatchPlayer(11, "Home", "安东尼·戈登", "戈登"),
    new MatchPlayer(22, "Home", "亚历克斯·戈登", "戈登"), new MatchPlayer(33, "Home", "欧阳明", "11") };
var subsIds = new[] { 11, 22, 33 };
if (!MatchPlayer.IncomingSubstitutes("Home", subsIds, subsRoster, "换上安东尼·戈登和欧阳明。").Select(p => p.Id).SequenceEqual(new[] { 11, 33 }) ||
    MatchPlayer.IncomingSubstitute("Home", subsIds, subsRoster, "换上安东尼·戈登。") is not { Id: 11, Name: "戈登", NameSource: "球衣名" } ||
    MatchPlayer.IncomingSubstitute("Home", new[] { 22 }, subsRoster, "换上安东尼·戈登。") != null)
    throw new InvalidDataException("Match substitutions by event ID and original display name, even with identical shirt names.");
if (MatchPlayer.ResolveSave("Home", new[] { 11 }, subsRoster, "安东尼·戈登扑出射门。") is not { Id: 11, Name: "戈登" } ||
    MatchPlayer.ResolveSave("Home", new[] { 22 }, subsRoster, "安东尼·戈登扑出射门。") != null ||
    MatchPlayer.ResolveSave("Home", subsIds, subsRoster, "安东尼·戈登扑出射门。") != null)
    throw new InvalidDataException("A save needs one participant and matching original display text, not a shared shirt name.");
var completeLineup = Enumerable.Range(1, 22).Select(id => new MatchPlayer(id, id <= 11 ? "Home" : "Away",
    id == 1 ? "  " : "后卫", "10") { Starter = true }).ToArray();
if (!MatchPlayer.ConfirmedLineup(completeLineup) || MatchPlayer.Resolve("Home", new[] { 1 }, completeLineup) != null ||
    completeLineup[0] is not { Name: null, DisplayName: "  ", ShirtName: "10", NameSource: "无有效姓名" } ||
    completeLineup[1] is not { Name: "后卫", NameSource: "显示名" })
    throw new InvalidDataException("A player with no reliable name still counts towards the starting eleven.");
var lateBench = MatchPlayer.UpdateRoster(sameNamedPlayers, new[]
{
    new MatchPlayer(44, "Away", "后到的替补"), new MatchPlayer(11, "Home", "更新后的名字"),
});
if (lateBench.Length != 4 || MatchPlayer.Resolve("Away", new[] { 44 }, lateBench)?.Name != "后到的替补" ||
    MatchPlayer.Resolve("Home", new[] { 11 }, lateBench)?.Name != "更新后的名字" ||
    MatchPlayer.Resolve("Away", new[] { 22 }, lateBench)?.Name != "小林")
    throw new InvalidDataException("Late substitute names must be appended without losing the original starters or duplicating an updated identity.");
if (identified?.Id != 11 || MatchPlayer.Resolve("Home", new[] { 11, 33 }, sameNamedPlayers) != null ||
    MatchPlayer.Resolve("Home", new[] { 99, 22 }, sameNamedPlayers) != null)
    throw new InvalidDataException("A player name must come from a unique event identity on the correct side.");
if (MatchPlayer.ResolvePrimaryScorer("Home", new[] { 11, -1, -1 }, sameNamedPlayers)?.Id != 11 ||
    MatchPlayer.ResolvePrimaryScorer("Home", new[] { -1, 11, -1 }, sameNamedPlayers) != null ||
    MatchPlayer.ResolvePrimaryScorer("Home", new[] { 22, 11, -1 }, sameNamedPlayers) != null)
    throw new InvalidDataException("The second player slot cannot substitute for a missing or opposing primary scorer.");
if (MatchPlayer.ConfirmScorer("Home", new[] { 11, 33 }, sameNamedPlayers, identified, 3)?.Id != 11 ||
    MatchPlayer.ConfirmScorer("Home", new[] { 33, 11 }, sameNamedPlayers, identified, 3) != null ||
    MatchPlayer.ConfirmScorer("Home", new[] { 11, 22 }, sameNamedPlayers, identified, 3) != null ||
    MatchPlayer.ConfirmScorer("Home", new[] { 11, 33 }, sameNamedPlayers, null, 3) != null ||
    MatchPlayer.ConfirmScorer("Home", new[] { 11, 33 }, sameNamedPlayers, identified, 9) != null)
    throw new InvalidDataException("A two-player goal may name the shooter only when the recent shot also identifies the primary player.");
foreach (var conflict in new[] { "EventShotFromAngleHeader", "EventHeaderDeflectedWide", "EventGoalieSpillsBall",
    "EventGoalieDropsBall", "EventKeeperDropsBallToPreventHandlingOutOfArea", "EventBlockShot" })
    if (!MatchPlayer.CanBreakScoringAttribution(conflict))
        throw new InvalidDataException($"The earlier shot cannot identify the scorer after {conflict}.");
referenceRecordings.Add(CommentaryScene.LowCrossLeft, "left-cross.wav", audio);
referenceRecordings.Add(CommentaryScene.FirstTimeCross, "first-time-cross.wav", audio);
referenceRecordings.Add(CommentaryScene.GoAheadGoal, "take-lead-late.wav", audio, "goaheadgoal/late");
referenceRecordings.Add(CommentaryScene.FullTimeChampionsLeagueSignoff, "champions-league-signoff.wav", audio);
foreach (var (code, scene, filename) in new[]
{
    ("EventCrossLowNearPostFromLeft", CommentaryScene.LowCrossLeft, "left-cross.wav"),
    ("EventCrossLowFarPostFromRightFirstTime", CommentaryScene.FirstTimeCross, "first-time-cross.wav"),
})
{
    match.Reset();
    var frame = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 1000, code) });
    var cue = match.Observe(frame, 0, false, referenceRecordings.HasRecording).Next;
    if (cue?.Scene != scene || referenceRecordings.Select(cue.Scene, cue.AudioPosition)?.Name != filename)
        throw new InvalidDataException("The game event did not reach its own decoded recording.");
}
match.Reset();
var tiedBeforeGoal = new MatchSnapshot(18999, 1, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
var leadLate = new MatchSnapshot(19000, 1, 2, MatchMode.Highlights,
    new[] { new MatchSignal(1, 19000, "EventGoalScored") });
match.Observe(tiedBeforeGoal, 0, false, referenceRecordings.HasRecording);
var lateCommentary = match.ObserveAfterGoalDetails(leadLate, 1, false, referenceRecordings.HasRecording).Next;
if (lateCommentary?.Scene != CommentaryScene.Goal ||
    referenceRecordings.Select(lateCommentary)?.Name != "take-lead-late.wav")
    throw new InvalidDataException("The late score context did not find the specific decoded recording.");
match.Reset();
var signoffOnly = match.Observe(europeanClosing, 0, false, referenceRecordings.HasRecording).Next;
if (signoffOnly?.Scene != CommentaryScene.FullTimeChampionsLeagueSignoff ||
    referenceRecordings.Select(signoffOnly.Scene, signoffOnly.AudioPosition)?.Name != "champions-league-signoff.wav")
    throw new InvalidDataException("Missing result audio prevented the independently available closing recording.");
Console.WriteLine("Playback routing: verified game input through matching decoded audio for crosses, lead context and closing.");

await PlaybackLogExportCheck.Run();
await MatchLogReplayCheck.Run();
await MatchLogDiagnosisCheck.Run();

var loggingDirectory = Directory.CreateTempSubdirectory("fm-ai-log-check-");
var logPath = Path.Combine(loggingDirectory.FullName, "probe.log");
try
{
    var logWarnings = new List<string>();
    var blockedLog = new PlaybackLog(loggingDirectory.FullName, logWarnings.Add, writeRetry: TimeSpan.Zero);
    blockedLog.Enqueue("插件已加载");
    blockedLog.Enqueue("已开播");
    if (!blockedLog.TryFlush(TimeSpan.FromSeconds(3)) || logWarnings.Count != 1)
        throw new InvalidDataException("An unavailable playback log should report one warning without interrupting playback.");
    var workingLog = new PlaybackLog(logPath, logWarnings.Add);
    workingLog.Enqueue("插件已加载，第一次");
    workingLog.Enqueue("已开播");
    workingLog.Enqueue("相邻同句已拦截");
    if (!workingLog.TryFlush(TimeSpan.FromSeconds(3)))
        throw new InvalidDataException("The first session must finish writing.");
    var reopenedLog = new PlaybackLog(logPath, logWarnings.Add);
    reopenedLog.Enqueue("插件已加载，第二次");
    reopenedLog.Enqueue("已开播");
    var expectedLog = new[] { "插件已加载，第一次", "已开播", "相邻同句已拦截", "插件已加载，第二次", "已开播" };
    string[] ReadMessages() => File.ReadLines(logPath).Select(line =>
    {
        var separator = line.IndexOf(" | ", StringComparison.Ordinal);
        return separator < 0 ? line : line[(separator + 3)..];
    }).ToArray();
    if (!reopenedLog.TryFlush(TimeSpan.FromSeconds(3)) || !ReadMessages().SequenceEqual(expectedLog) || logWarnings.Count != 1)
        throw new InvalidDataException("The shared log must preserve playback and blocked repeats across sessions.");

    var oldLines = new[] { new string('旧', 45), "已开播：球员名", "相邻同句已拦截：跳过" };
    var timestamp = $"{DateTimeOffset.UtcNow:O} | ";
    var cappedBytes = oldLines.Sum(line => System.Text.Encoding.UTF8.GetByteCount(timestamp + line + Environment.NewLine));
    File.Delete(logPath);
    var cappedLog = new PlaybackLog(logPath, logWarnings.Add, cappedBytes);
    foreach (var line in oldLines)
        cappedLog.Enqueue(line);
    if (!cappedLog.TryFlush(TimeSpan.FromSeconds(3)) || !ReadMessages().SequenceEqual(oldLines))
        throw new InvalidDataException("A full log should retain all entries until the next write would exceed the limit.");
    var rolloverLog = new PlaybackLog(logPath, logWarnings.Add, cappedBytes);
    rolloverLog.Enqueue("插件已加载，另一次");
    var recentLines = new[] { "较早日志已按容量上限淘汰。", oldLines[1], oldLines[2], "插件已加载，另一次" };
    if (!rolloverLog.TryFlush(TimeSpan.FromSeconds(3)) || new FileInfo(logPath).Length > cappedBytes ||
        !ReadMessages().SequenceEqual(recentLines) || logWarnings.Count != 1)
        throw new InvalidDataException("Trimming a shared log after reopening must preserve recent, complete UTF-8 lines.");
}
finally
{
    File.Delete(logPath);
    loggingDirectory.Delete();
}

var sharedNumberRecordings = new RecordingCatalog(new FirstChoiceRandom());
sharedNumberRecordings.Add(CommentaryScene.PassDownLine, "pass-down-line.wav", audio);
sharedNumberRecordings.Add(CommentaryScene.ClubWorldCupIntroduction, "club-world-cup.wav", audio);
match.Reset();
var downLineFrame = new MatchSnapshot(500, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 500, "EventPassMediumLeftWingIntoPath") });
var downLineCue = match.Observe(downLineFrame, 0, false, sharedNumberRecordings.HasRecording).Next;
if (downLineCue == null || sharedNumberRecordings.Reserve(downLineCue)?.Clip.Name != "pass-down-line.wav")
    throw new InvalidDataException("A pass down the line did not reach its own recording pool.");
match.Reset();
var clubWorldCupLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "ClubWorldCup", lineupVisible: true);
var clubWorldCupCue = match.Observe(clubWorldCupLineup, 0, false, sharedNumberRecordings.HasRecording).Next;
if (clubWorldCupCue != null)
    throw new InvalidDataException("Legacy tournament recordings must not start a second introduction.");

wav.SetLength(wav.Length - 1);
wav.Position = 0;
try
{
    WavePcm.Read(wav);
    throw new Exception("A truncated recording was accepted.");
}
catch (InvalidDataException)
{
    Console.WriteLine("Valid audio decoded and truncated audio rejected.");
}

if (args.Length == 2 && args[0] == "--baseline-dir")
{
    var standaloneLines = packagedLines.Where(line => line.Position == null).ToArray();
    foreach (var line in standaloneLines)
    {
        var folder = Path.Combine(args[1], RecordingCatalog.DefaultPosition(line.Scene));
        using var localRecording = File.OpenRead(Path.Combine(folder, "baseline.wav"));
        if (!WavePcm.Read(localRecording).Samples.Any(sample => Math.Abs(sample) > 0.001f))
            throw new InvalidDataException($"The baseline recording for {line.Scene} is silent.");
    }
    Console.WriteLine($"Decoded and checked {standaloneLines.Length} local baseline recordings.");
}
else foreach (var filename in args)
{
    using var localRecording = File.OpenRead(filename);
    var testAudio = WavePcm.Read(localRecording);
    Console.WriteLine($"{Path.GetFileName(filename)}: {testAudio.SampleRate} Hz, {testAudio.Channels} channel(s), {testAudio.Samples.Length} samples.");
}

sealed class TestHttpHandler : System.Net.Http.HttpMessageHandler
{
    private readonly Func<System.Net.Http.HttpRequestMessage, System.Threading.CancellationToken,
        System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage>> send;

    internal TestHttpHandler(Func<System.Net.Http.HttpRequestMessage,
        System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage>> send) : this((request, _) => send(request)) { }

    internal TestHttpHandler(Func<System.Net.Http.HttpRequestMessage, System.Threading.CancellationToken,
        System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage>> send) => this.send = send;

    protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
        System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellationToken) => send(request, cancellationToken);
}

sealed class FirstChoiceRandom : Random
{
    public override int Next(int maxValue) => 0;
}

sealed class HeldSpeechResponse : MemoryStream
{
    private readonly System.Threading.Tasks.TaskCompletionSource complete = new(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly byte[] first;
    private readonly byte[] last;
    private int firstOffset;
    private int lastOffset;
    internal System.Threading.Tasks.TaskCompletionSource FirstRead { get; } =
        new(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);

    internal HeldSpeechResponse(byte[] firstAudio = null, byte[] lastAudio = null)
    {
        first = System.Text.Encoding.UTF8.GetBytes(AudioEvent(firstAudio ?? new byte[] { 0, 128 }));
        last = System.Text.Encoding.UTF8.GetBytes((lastAudio == null ? "" : AudioEvent(lastAudio)) +
            "{\"event\":\"final\",\"is_final\":true,\"reason\":\"TTS_STREAM_FINAL_REASON_CLOSED\"}\n");
    }

    private static string AudioEvent(byte[] bytes) => $"{{\"event\":\"audio\",\"audio\":\"{Convert.ToBase64String(bytes)}\"}}\n";

    public void Finish() => complete.TrySetResult();

    public override async System.Threading.Tasks.ValueTask<int> ReadAsync(Memory<byte> buffer,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (firstOffset < first.Length)
        {
            var count = Math.Min(buffer.Length, first.Length - firstOffset);
            first.AsMemory(firstOffset, count).CopyTo(buffer);
            firstOffset += count;
            if (firstOffset == first.Length)
                FirstRead.TrySetResult();
            return count;
        }
        await complete.Task.WaitAsync(cancellationToken);
        var length = Math.Min(buffer.Length, last.Length - lastOffset);
        last.AsMemory(lastOffset, length).CopyTo(buffer);
        lastOffset += length;
        return length;
    }
}

static class GoalDetailTest
{
    internal static CommentaryDecision ObserveAfterGoalDetails(this MatchCommentary match, MatchSnapshot frame,
        double now, bool playing, Func<CommentaryCue, bool> hasRecording,
        CommentaryCue liveReservation = null)
    {
        var decision = match.Observe(frame, now, playing, hasRecording, liveReservation);
        return decision.Next == null && match.WaitingForGoalDetails(now)
            ? match.Observe(frame, now + 0.05, playing, hasRecording, liveReservation)
            : decision;
    }
}
