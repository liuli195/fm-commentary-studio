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

if (args.Length == 2 && args[0] == "--check-game-settings")
{
    using var assembly = new PEReader(File.OpenRead(args[1]));
    var metadata = assembly.GetMetadataReader();
    if (metadata.ManifestResources.Any(resource => metadata.GetString(metadata.GetManifestResource(resource).Name) ==
            "FmAiCommentary.BaseLines.zh-CN"))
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
    Console.WriteLine("Game settings: no native FontDefinition comparison operators in the compiled plugin.");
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
    match.Observe(prematchLineup, 1, false, _ => true).Next?.Scene != CommentaryScene.MatchIntroduction ||
    match.Observe(prematchLineup, 2, true, _ => true).Next != null ||
    match.Observe(prematchLineup, 9, false, _ => true).Next?.Scene != CommentaryScene.PremierLeagueIntroduction ||
    match.Observe(prematchLineup, 10, false, _ => true).Next != null)
    throw new InvalidDataException("Lineup did not play the welcome and the competition in order, just once.");
match.Reset();
match.Observe(prematchLineup, 1, false, _ => true);
if (match.Observe(opening, 2, true, _ => true).Next?.Scene != CommentaryScene.Kickoff ||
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
    ("", CommentaryScene.LeagueIntroduction),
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
    if (match.Observe(lineup, 0, false, _ => true).Next?.Scene != CommentaryScene.MatchIntroduction ||
        match.Observe(lineup, 1, false, _ => true).Next?.Scene != scene)
        throw new InvalidDataException($"The lineup for {competition} did not select its competition announcement.");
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
    match.Observe(weatherLineup, 1, false, _ => true);
    var cue = match.Observe(weatherLineup, 2, false, _ => true).Next;
    if (cue?.Scene != CommentaryScene.DynamicIntroductionFlavour ||
        cue.AudioPosition != "team-intros/weather/compact/core/" + position ||
        match.Observe(weatherLineup, 3, false, _ => true).Next != null)
        throw new InvalidDataException("The lineup did not select the appropriate weather introduction exactly once.");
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
    match.Observe(confirmedGoalAndCelebration, 3, false, _ => true).Next?.Scene != CommentaryScene.GoalCelebration)
    throw new InvalidDataException("The celebration must wait for a confirmed, completed scoring announcement.");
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
    if (match.ObserveAfterGoalDetails(scored, 0.5, false, _ => true).Next?.Scene != CommentaryScene.Goal ||
        match.Observe(scored, 6.49, false, _ => true).Next != null)
        throw new InvalidDataException("The initial goal was lost or the additional score context appeared too soon.");
    var cue = match.Observe(scored, 6.5, false, _ => true).Next;
    if (cue?.Scene != expected || cue.AudioPosition != position ||
        match.Observe(scored, 7, false, _ => true).Next != null)
        throw new InvalidDataException($"Expected the transition {oldHome}:{oldAway} to {home}:{away} to select {expected} once.");
}
match.Reset();
var firstContextGoal = new MatchSnapshot(1000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventGoalScored") });
var quickEqualiserGoal = new MatchSnapshot(2250, 1, 1, MatchMode.Highlights,
    new[] { new MatchSignal(2, 2250, "EventGoalScored") });
match.ObserveAfterGoalDetails(firstContextGoal, 0, false, _ => true);
if (match.Observe(firstContextGoal, 6, false, _ => true).Next?.Scene != CommentaryScene.EarlyGoalContext ||
    match.ObserveAfterGoalDetails(quickEqualiserGoal, 7, false, _ => true).Next?.Scene != CommentaryScene.Goal ||
    match.Observe(quickEqualiserGoal, 13, false, _ => true).Next?.Scene != CommentaryScene.QuickEqualiser)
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
Console.WriteLine("Goal context: verified the previous score, timing and delayed follow-up.");
foreach (var (competition, previousGoals, expected) in new[]
{
    ("PremierLeague", 1, (CommentaryScene?)CommentaryScene.FirstHalfTwoGoalLead),
    ("PremierLeague", 2, (CommentaryScene?)CommentaryScene.FirstHalfCommandingLead),
    ("DomesticCup", 1, null),
    ("", 1, null),
})
{
    match.Reset();
    var leagueBuildUp = new MatchSnapshot(9999, previousGoals, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), competition);
    var marginGoal = new MatchSnapshot(10000, previousGoals + 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 10000, "EventGoalScored") }, competition);
    match.Observe(leagueBuildUp, 0, false, _ => true);
    match.ObserveAfterGoalDetails(marginGoal, 1, false, _ => true);
    if (match.Observe(marginGoal, 7, false, _ => true).Next?.Scene != expected)
        throw new InvalidDataException("A first-half two-goal margin used the wrong competition context.");
}

foreach (var (code, gap, shotScene, goalScene) in new[]
{
    ("EventShotVolleyRightFoot", 12, CommentaryScene.VolleyShot, CommentaryScene.VolleyGoal),
    ("EventShotHalfVolley", 13, CommentaryScene.HalfVolleyShot, CommentaryScene.Goal),
})
{
    match.Reset();
    var originalShot = new MatchSnapshot(700, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 700, code) });
    var result = new MatchSnapshot(700 + gap, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 700 + gap, "EventGoalScored") });
    if (match.Observe(originalShot, 0, false, _ => true).Next?.Scene != shotScene ||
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
    ("EventIntoSideNetting", 8, CommentaryScene.ShotMissSequence, "shotmisssequence/close"),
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
    curlingShotOver.AudioPosition != "shotmisssequence/normal")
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
    if (match.Observe(new MatchSnapshot(14010, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(2, 14010, "EventSubstitution", team: "Home") }), 1, false, _ => true)
            .Next?.Scene != CommentaryScene.InjurySubstitution ||
        match.Observe(new MatchSnapshot(14010 + gap, 0, 0, MatchMode.Highlights,
            new[] { new MatchSignal(3, 14010 + gap, "EventReplacingInjuredPlayer", team: "Home") }), 2, false, _ => true)
            .Next != null)
        throw new InvalidDataException("An explicit notice must not repeat a matching injury replacement already signaled.");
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
match.Observe(review, 0, false, _ => true);
var videoConfirmed = new MatchSnapshot(116, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(32, 116, "EventVarResultRefIsGoal") });
if (match.Observe(videoConfirmed, 1, true, _ => true).Next?.Scene != CommentaryScene.VarGoalConfirmed ||
    match.Observe(videoConfirmed, 1.5, false, _ => true).Next != null)
    throw new InvalidDataException("Video confirmation did not replace its queued review or generated a duplicate goal.");
if (match.Observe(replayFromGoal, 2, false, _ => true).Next?.Scene != CommentaryScene.VarGoalReplay)
    throw new InvalidDataException("The replay of a reviewed goal did not get the review-specific recording.");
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
    ("EventVarDecisionRefIsConsultingWithTheVar", 1000, CommentaryScene.VarReview, "varreview/consulting"),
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
if (match.Observe(goalLineReview, 0, false, _ => true).Next?.AudioPosition != "goallinetechnology/not-goal" ||
    match.Observe(beforeDecision, 2.7, false, _ => true).Next != null ||
    match.Observe(beforeDecision, 2.75, false, _ => true).Next?.AudioPosition != "goallinetechnology/sequence/wait" ||
    match.Observe(beforeDecision, 5.5, true, _ => true).Next != null ||
    match.Observe(beforeDecision, 6, false, _ => true).Next?.AudioPosition != "goallinetechnology/sequence/no-goal" ||
    match.Observe(goalLineReview, 7, false, _ => true).Next != null)
    throw new InvalidDataException("Goal-line technology did not preserve the close call, check and verdict sequence across replay.");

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
if (sendingOff.Next?.Scene != CommentaryScene.RefereeRedAfterWarning || !sendingOff.StopCurrent ||
    sendingOff.Next.AudioPosition != "redcard/early")
    throw new InvalidDataException("The early sending-off did not stop the preceding commentary or preserve its audio position.");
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
    ("EventShotFromAngleHeader", CommentaryScene.HeaderShot),
    ("EventShotFromDistanceBanana", CommentaryScene.LongRangeShot),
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
    match.Observe(nextAttempt, 1, true, _ => true).Next?.Scene != CommentaryScene.Shot)
    throw new InvalidDataException("The new shot did not replace a still-playing miss from the preceding attempt.");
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
if (match.Observe(looseBeforeShot, 0, false, _ => true).Next?.Scene != CommentaryScene.Shot ||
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
    new[] { new MatchSignal(2, 6602, "EventDefaultShot") });
if (match.Observe(quietCue, 1, false, _ => true).Next?.Scene != CommentaryScene.QuietSpell ||
    match.Observe(quietAttack, 1.25, true, _ => true).Next != null ||
    match.Observe(quietShot, 1.5, true, _ => true).Next?.Scene != CommentaryScene.Shot)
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
if (match.Observe(brokenMove, 7.5, true, _ => true).Next?.Scene != CommentaryScene.PassInterceptedSequence)
    throw new InvalidDataException("A pass sequence continued after an interception broke the move.");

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
    match.Observe(finalLineup, 1, false, _ => true);
    var flavour = match.Observe(finalLineup, 2, false, _ => true).Next;
    var expectedPosition = finalFolder == null ? null : $"team-intros/finals/{finalFolder}";
    if (flavour?.AudioPosition != expectedPosition)
        throw new InvalidDataException($"Wrong final introduction recording for {competition}.");
}

match.Reset();
var aggregateIntro = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "DomesticCup SemiFinal",
    lineupVisible: true, aggregate: (1, 3));
match.Observe(aggregateIntro, 0, false, _ => true);
match.Observe(aggregateIntro, 1, false, _ => true);
var aggregateLine = match.Observe(aggregateIntro, 2, false, _ => true).Next;
if (aggregateLine?.Scene != CommentaryScene.AggregateIntroduction || aggregateLine.AudioPosition != "aggregateintroduction/away-two-goal-leading")
    throw new InvalidDataException("Second-leg introductions did not report the aggregate score.");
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
match.ObserveAfterGoalDetails(aggregateGoal, 1, false, _ => true);
var aggregateFollowUp = match.Observe(aggregateScoreUpdated, 7, false, _ => true).Next;
if (aggregateFollowUp?.Scene != CommentaryScene.AggregateGoalContext ||
    aggregateFollowUp.AudioPosition != "aggregategoalcontext/home-pulls-one-back")
    throw new InvalidDataException("The delayed goal context overlooked the updated aggregate score.");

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
    ("EventShotFromDistanceFreeKick", 0, 0, CommentaryScene.FreeKickTaken),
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
        new MatchSignal(1, decisionClock, "EventRestartFreekick"),
        new MatchSignal(2, 14000, "EventFoulTrip"),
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
Console.WriteLine("Foul decisions: verified combination, nonmatching free kicks and the penalty override.");

match.Reset();
CommentaryScene? ObserveKick(string code, int clock, string team = "", string competition = "", MatchMode mode = MatchMode.Idle)
{
    var frame = new MatchSnapshot(clock, 1, 1, mode, new[] { new MatchSignal(clock, clock, code, team: team) }, competition);
    var decision = match.Observe(frame, clock, false, _ => true);
    return (decision.Next ?? match.Observe(frame, clock + 0.2, false, _ => true).Next)?.Scene;
}
if (ObserveKick("EventShootoutScored", 29990, "Home") != null ||
    ObserveKick("EventAnnouncePenalties", 30000) != CommentaryScene.ShootoutIntroduction ||
    ObserveKick("EventTakePenalty", 30001, "Home") != CommentaryScene.ShootoutFirstKick ||
    ObserveKick("EventShootoutScored", 30002, "Home") != CommentaryScene.ShootoutScored ||
    ObserveKick("EventShootoutScoredComment", 30002, "Home") != CommentaryScene.ShootoutFirstAdvantage ||
    ObserveKick("EventTakePenalty", 30003, "Away") != CommentaryScene.ShootoutKick ||
    ObserveKick("EventSavesPenalty", 30004, "Home") != CommentaryScene.PenaltySave ||
    ObserveKick("EventMissedInShootout", 30005, "Away") != CommentaryScene.ShootoutFirstMiss ||
    ObserveKick("EventTakePenalty", 30007, "Home") != CommentaryScene.ShootoutKick)
    throw new InvalidDataException("Shootout flow confused the first kick, a result, or the duplicate following a save.");

match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
if (ObserveKick("EventMissedInShootout", 30002, "Home") != CommentaryScene.ShootoutMissed ||
    ObserveKick("EventMissedInShootout", 30002, "Home") != CommentaryScene.ShootoutFirstMiss ||
    ObserveKick("EventMissedInShootout", 30002, "Home") != null)
    throw new InvalidDataException("A missed kick did not play once before the first-miss follow-up.");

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
if (resultHold.Next != null || !resultHold.StopCurrent ||
    match.Observe(scoredWhilePreparing, 30002.19, false, _ => true).Next != null ||
    match.Observe(scoredWhilePreparing, 30002.2, false, _ => true).Next?.Scene != CommentaryScene.ShootoutScored ||
    match.Observe(new MatchSnapshot(30002, 1, 1, MatchMode.Idle,
            new[] { new MatchSignal(3, 30002, "EventShootoutScoredComment") }), 30002.21, false, _ => true)
        .Next?.Scene != CommentaryScene.ShootoutFirstAdvantage ||
    match.Observe(scoredWhilePreparing, 30002.5, false, _ => true).Next != null)
    throw new InvalidDataException("A shootout result was blocked by preparation or counted again without team details.");
match.Reset();
ObserveKick("EventAnnouncePenalties", 30000);
ObserveKick("EventTakePenalty", 30001, "Home");
match.Observe(scoredWhilePreparing, 30002, true, _ => true);
var confirmedWinner = new MatchSnapshot(30003, 1, 1, MatchMode.Idle,
    new[] { new MatchSignal(4, 30003, "EventWinTheShootout") });
if (match.Observe(confirmedWinner, 30002.1, false, _ => true).Next?.Scene != CommentaryScene.ShootoutWon ||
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
match.Reset();
var longAddedTime = new MatchSnapshot(22600, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", "至少补时十三分钟") });
var dynamicAddedTime = match.Observe(longAddedTime, 0, false, _ => true).Next;
if (dynamicAddedTime?.AudioParts == null || !dynamicAddedTime.AudioParts.SequenceEqual(new[]
    { "named-fragments/added-time", "named-fragments/number/10", "named-fragments/number/3", "named-fragments/minutes" }))
    throw new InvalidDataException("Stoppage time did not assemble the stated minutes from shared clips.");
var stoppageRecordings = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
var stoppageAudio = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "generic-added-time.wav", stoppageAudio);
match.Reset();
var genericAddedTime = match.Observe(longAddedTime, 0, false, stoppageRecordings.HasRecording).Next;
if (genericAddedTime == null || stoppageRecordings.Select(genericAddedTime)?.Name != "generic-added-time.wav")
    throw new InvalidDataException("Missing number recordings should keep the generic stoppage call available.");
var shortAddedTime = new MatchSnapshot(22600, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", "至少补时两分钟") });
foreach (var position in new[] { "named-fragments/added-time", "named-fragments/number/2", "named-fragments/minutes" })
    stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "part.wav", stoppageAudio, position);
stoppageRecordings.Add(CommentaryScene.AddedTimeLevel, "exact-two-minutes.wav", stoppageAudio, "addedtime/minutes2");
match.Reset();
var exactAddedTime = match.Observe(shortAddedTime, 0, false, stoppageRecordings.HasRecording).Next;
if (exactAddedTime == null || stoppageRecordings.Select(exactAddedTime)?.Name != "exact-two-minutes.wav")
    throw new InvalidDataException("Ready exact stoppage recordings should keep their reference priority over assembled clips.");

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
var idleHalfCue = match.Observe(idleWhistle, 1, true, _ => true).Next;
if (idleHalfCue?.Scene != CommentaryScene.HalfTimeScoreless)
    throw new InvalidDataException("A confirmed halftime whistle outside highlights did not replace the live action.");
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

var repeatHistory = new PlaybackRepetition();
repeatHistory.Played(new RecordingSelection(null, new[] { ("names/player/a", "name-a", ""), ("shot", "line-a", "") }));
repeatHistory.Played(new RecordingSelection(null, new[] { ("names/player/b", "name-b", ""), ("shot", "line-a", "") }));
repeatHistory.Played("shot", "line-b");
repeatHistory.FinishMatch();
repeatHistory.FinishMatch();
repeatHistory.BeginMatch();
repeatHistory.Played("pass", "other");
repeatHistory.FinishMatch();
if (repeatHistory.Measure("shot") is not { Matches: 2, Appeared: 1, MaxPlays: 3, AverageRepeats: 0.5 })
    throw new InvalidDataException("The same match must finish once and a match without shots must count as zero.");
repeatHistory.BeginMatch();
repeatHistory.Played("shot", "line-a");
repeatHistory.Played("shot", "line-a");
repeatHistory.BeginMatch();
if (repeatHistory.Measure("shot").Matches != 2)
    throw new InvalidDataException("Leaving an unfinished match must not add it to completed repeat statistics.");
for (var index = 0; index < 4; index++)
{
    repeatHistory.FinishMatch();
    repeatHistory.BeginMatch();
}
if (repeatHistory.Measure("shot") is not { Matches: 5, Appeared: 0, AverageRepeats: 0 })
    throw new InvalidDataException("The oldest match must leave the rolling five-match window.");
repeatHistory.Window = 2;
if (repeatHistory.Measure("shot").Matches != 2)
    throw new InvalidDataException("A shorter configured window must immediately change the measured sample size.");
var repetitionCatalog = new RecordingCatalog(new Random(0));
repetitionCatalog.Add(CommentaryScene.Shot, "only-shot.wav", stoppageAudio);
var planningHistory = new PlaybackRepetition();
for (var game = 0; game < 2; game++)
{
    for (var eventIndex = 0; eventIndex < 3; eventIndex++)
        planningHistory.Played("shot", "only-shot.wav");
    planningHistory.FinishMatch();
    planningHistory.BeginMatch();
}
if (planningHistory.AdditionsNeeded("shot", repetitionCatalog, target: 1.2) != 1 ||
    planningHistory.AdditionsNeeded("shot", repetitionCatalog, target: 1.2, alreadyPreparing: 1) != 0 ||
    planningHistory.AdditionsNeeded("unobserved", repetitionCatalog, target: 1.2) != 0)
    throw new InvalidDataException("Prediction must plan the minimum needed using the same selector and count pending clips.");
var frequentShotHistory = new PlaybackRepetition();
for (var eventIndex = 0; eventIndex < 25; eventIndex++)
    frequentShotHistory.Played("shot", "only-shot.wav");
frequentShotHistory.FinishMatch();
if (frequentShotHistory.Plan(repetitionCatalog, 1.2) is not
    [{ Position: "shot", AverageRepeats: 24, Remaining: 27 }] ||
    frequentShotHistory.AdditionsNeeded("shot", repetitionCatalog, target: 1.2, alreadyPreparing: 26) != 1)
    throw new InvalidDataException("A high-repeat scene must stay in the plan when reaching the target needs more variants than single-match plays.");
try
{
    frequentShotHistory.Plan(repetitionCatalog, 1.2, new System.Threading.CancellationToken(canceled: true));
    throw new InvalidDataException("An obsolete repeat plan must stop before producing a result.");
}
catch (OperationCanceledException) { }
var planningAfterNewAudio = repetitionCatalog.Snapshot();
planningAfterNewAudio.Add(CommentaryScene.Shot, "new-shot.wav", stoppageAudio);
if (planningHistory.Plan(planningAfterNewAudio, 1.2).Length != 0 ||
    planningHistory.Plan(repetitionCatalog, 1.2).Length != 1)
    throw new InvalidDataException("New audio can make a repeat plan unnecessary even before another match finishes.");
var repeatBacklog = new RepeatBacklog();
repeatBacklog.Replace("voice-a", planningHistory.Plan(repetitionCatalog, 1.2));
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

var rotationHistory = new PlaybackRepetition();
for (var game = 0; game <= 10; game++)
{
    if (game % 2 == 0)
        rotationHistory.Played("shot", "same-line.wav");
    rotationHistory.Played("pass", "same-pass.wav");
    rotationHistory.Played("pass", "same-pass.wav");
    rotationHistory.FinishMatch();
    rotationHistory.BeginMatch();
    if (game < 10 && rotationHistory.RotationCandidates(1.2, 1).Length != 0)
        throw new InvalidDataException("Rotation needs the configured number of actual appearances.");
}
if (rotationHistory.Snapshot().RotationCandidates(1.2, 1) is not
    [{ Position: "shot", RepeatedStatement: "same-line.wav", Share: 1 }])
    throw new InvalidDataException("A low-frequency line can qualify across gaps. A frequent line must not qualify.");
var rotationCatalog = new RecordingCatalog(new Random(0));
rotationCatalog.Add(CommentaryScene.Shot, new Recording("same-line.wav", stoppageAudio, adaptive: true));
if (rotationHistory.PlanRotations(rotationCatalog, 1.2, 1).ToArray() is not [{ Rotation: true, Retired: null }])
    throw new InvalidDataException("The sole existing line must be kept when low-frequency coverage grows to two lines.");
rotationCatalog.Add(CommentaryScene.Shot, "other-line.wav", stoppageAudio);
if (rotationHistory.PlanRotations(rotationCatalog, 1.2, 1).ToArray() is not [{ Rotation: true, Retired: "same-line.wav" }])
    throw new InvalidDataException("A frequently repeated adaptive line should be replaced when an alternative exists.");
var baselineRotation = new RecordingCatalog(new Random(0));
var alternateFormat = WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 48000)));
baselineRotation.Add(CommentaryScene.Shot, "same-line.wav", stoppageAudio);
baselineRotation.Add(CommentaryScene.Shot, "other-line.wav", alternateFormat);
if (rotationHistory.PlanRotations(baselineRotation, 1.2, 1).ToArray() is not
    [{ Rotation: true, Retired: null, SupersededStarter: "same-line.wav" }])
    throw new InvalidDataException("A recurring starter must be moved to standby instead of being deleted.");
baselineRotation.Add(CommentaryScene.Shot,
    new Recording("new-line.wav", alternateFormat, adaptive: true, supersededStarter: "same-line.wav"));
if (baselineRotation.RecordingCount("shot") != 2 || rotationHistory.PlanRotations(baselineRotation, 1.2, 1).Any() ||
    Enumerable.Range(0, 12).Any(_ => baselineRotation.Select(CommentaryScene.Shot)?.Name == "same-line.wav"))
    throw new InvalidDataException("A standby starter should be skipped by ordinary selection and subsequent rotation.");
baselineRotation.Add(CommentaryScene.Shot, "player.wav", stoppageAudio, "names/player/demo");
var onlyStarterFits = new CommentaryCue(CommentaryScene.Shot, "demo", 0, 0, requiresParts: true,
    sharedBodyNamePosition: "names/player/demo");
if (baselineRotation.Select(onlyStarterFits)?.Name != "player.wav + same-line.wav")
    throw new InvalidDataException("A standby starter should still be selectable if it is the only compatible recording.");
rotationHistory.Played("shot", "new-line.wav");
rotationHistory.FinishMatch();
if (rotationHistory.RotationCandidates(1.2, 1).Length != 0 ||
    rotationHistory.RotationCandidates(1.2, 0.8) is not [{ Position: "shot" }])
    throw new InvalidDataException("A changed line must break a unanimous sample. A lower configured threshold may still qualify.");
rotationHistory.Clear();
if (rotationHistory.RotationCandidates(1.2, 0.8).Length != 0)
    throw new InvalidDataException("Leaving a save must clear that save's in-memory rotation history.");

var historyDirectory = Directory.CreateTempSubdirectory("fm-repetition-");
try
{
    var store = new RepetitionStore(historyDirectory.FullName);
    var history = new PlaybackRepetition();
    for (var completed = 0; completed < 6; completed++)
    {
        history.Played(new RecordingSelection(null, new[]
            { ("names/player/private-sample", "private-name.wav", ""), ("shot", "same-shot.wav", "") }), CommentaryScene.Shot);
        if (!history.FinishMatch() || history.FinishMatch())
            throw new InvalidDataException("Each completed run counts once, even when the terminal event repeats.");
        var beforeSignoff = history.Revision;
        if (!history.Played(new RecordingSelection(null, new[] { ("fulltimesignoff", "goodnight.wav", "") }),
                CommentaryScene.FullTimeSignoff) || history.Revision == beforeSignoff)
            throw new InvalidDataException("A closing line played after the terminal signal must update the completed match.");
        history.BeginMatch();
    }
    history.MarkRotated("voice-a");
    history.Played("shot", "unfinished.wav");
    store.Write("test/save-a", history.Export());
    var legacyPath = Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("test/save-a") + ".json");
    var legacyState = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(legacyPath)).AsObject();
    legacyState["RecentMatchIds"] = new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonValue.Create(105));
    File.WriteAllText(legacyPath, legacyState.ToJsonString());
    var otherCareer = new PlaybackRepetition();
    otherCareer.Played("shot", "separate.wav");
    otherCareer.FinishMatch();
    store.Write("test/save-b", otherCareer.Export());
    var reopened = new RepetitionStore(historyDirectory.FullName);
    var reconstructed = new PlaybackRepetition();
    reconstructed.Restore(reopened.Read("test/save-a"));
    if (reconstructed.Measure("shot") is not { Matches: 5, Appeared: 5, AverageRepeats: 0 } ||
        !reconstructed.RotationCandidates(1.2, 1).Select(item => item.RepeatedStatement).ToHashSet()
            .SetEquals(new[] { "same-shot.wav", "goodnight.wav" }) ||
        reconstructed.CanRotate("voice-a", 1) || !reconstructed.CanRotate("voice-b", 1))
        throw new InvalidDataException("Completed matches, cross-match observations and the last rotation must survive restart.");
    reconstructed.Played("shot", "same-shot.wav");
    reconstructed.Played("shot", "same-shot.wav");
    if (!reconstructed.FinishMatch() || reconstructed.FinishMatch() || reconstructed.FinishedTotal != 7 ||
        reconstructed.Measure("shot") is not { Matches: 5, Appeared: 5, AverageRepeats: 0.2 })
        throw new InvalidDataException("A new playthrough counts against the five-run window after reloading old history.");
    if (!reconstructed.CanRotate("voice-a", 1))
        throw new InvalidDataException("One completed match after restart must release the default rotation gap.");
    var beforeSwitch = reconstructed.Revision;
    reconstructed.Restore(reopened.Read("test/save-b"));
    if (reconstructed.CompletedMatches != 1 || reconstructed.RotationCandidates(1.2, 1).Length != 0 ||
        reconstructed.Revision == beforeSwitch || !reconstructed.CanRotate("voice-a", 1) || reopened.Read(null) != null)
        throw new InvalidDataException("Switching saves must not reuse another save's evidence, rotation gap or in-flight plan.");
    var files = historyDirectory.GetFiles();
    if (files.Length != 2 || files.Any(file => file.Extension != ".json" || file.Name.Length != 69 ||
        File.ReadAllText(file.FullName).Contains("private-name", StringComparison.Ordinal) ||
        File.ReadAllText(file.FullName).Contains("unfinished", StringComparison.Ordinal)))
        throw new InvalidDataException("Only completed general recordings should be stored, under an opaque save key.");
    var pathA = Path.Combine(historyDirectory.FullName, BaseVoiceCache.VoiceKey("test/save-a") + ".json");
    File.WriteAllText(pathA, "{");
    if (reopened.Read("test/save-a") != null || reopened.Read("test/save-b") == null)
        throw new InvalidDataException("A corrupt history must not affect another save.");

    var saveA = Path.Combine(historyDirectory.FullName, "a.fm");
    var saveB = Path.Combine(historyDirectory.FullName, "b.fm");
    File.WriteAllText(saveA, "original a");
    File.WriteAllText(saveB, "original b");
    var identityA = SaveStatisticsSession.Identify(new[] { saveA, saveA, "old.fm", historyDirectory.FullName });
    var identityB = SaveStatisticsSession.Identify(new[] { saveB });
    if (identityA == null || identityB == null || identityA == identityB ||
        SaveStatisticsSession.Identify(new[] { saveA, saveB }) != null ||
        SaveStatisticsSession.Identify(new[] { "a.fm", historyDirectory.FullName }) != null)
        throw new InvalidDataException("A load record must identify one existing absolute save path.");
    var selectedFile = SaveStatisticsSession.FileEntryPath(historyDirectory.FullName, "a.fm");
    if (SaveStatisticsSession.Identify(new[] { selectedFile }) != identityA ||
        SaveStatisticsSession.FileEntryPath(saveA, null) != saveA ||
        SaveStatisticsSession.FileEntryPath("relative", "a.fm") != null ||
        SaveStatisticsSession.FileEntryPath(historyDirectory.FullName, "../a.fm") != null)
        throw new InvalidDataException("A selected file browser entry must identify its own save directly.");
    if (!SaveStatisticsSession.MatchesSelectedFileName("a.fm", saveA) ||
        SaveStatisticsSession.MatchesSelectedFileName("b.fm", saveA) ||
        SaveStatisticsSession.MatchesSelectedFileName("another/a.fm", saveA))
        throw new InvalidDataException("A selected file mapped by the game can only corroborate the name in the actual read record.");
    var otherDirectory = Directory.CreateDirectory(Path.Combine(historyDirectory.FullName, "other"));
    try
    {
        var duplicate = Path.Combine(otherDirectory.FullName, "a.fm");
        if (SaveStatisticsSession.Identify(new[] { "comment", "a.fm" }, new[] { historyDirectory.FullName, historyDirectory.FullName }) != identityA ||
            SaveStatisticsSession.Identify(new[] { "../a.fm" }, new[] { otherDirectory.FullName }) != null ||
            SaveStatisticsSession.Identify(new[] { "a.fm" }, new[] { otherDirectory.FullName, historyDirectory.FullName }) != null ||
            SaveStatisticsSession.Identify(new[] { "a.fm", "b.fm" }, new[] { historyDirectory.FullName }) != null)
            throw new InvalidDataException("Only the selected leaf file name should use known browser directories.");
        File.WriteAllText(duplicate, "independent save");
        if (SaveStatisticsSession.Identify(new[] { "a.fm" }, new[] { historyDirectory.FullName, otherDirectory.FullName }) != null ||
            SaveStatisticsSession.Identify(new[] { saveA, "a.fm" }, new[] { otherDirectory.FullName }) != identityA)
            throw new InvalidDataException("Two different matching files must remain ambiguous unless the game supplied an exact path.");
        var explicitSubfolder = SaveStatisticsSession.Identify(new[] { "other/a.fm" }, new[] { historyDirectory.FullName });
        if (explicitSubfolder != SaveStatisticsSession.Identify(new[] { duplicate }) ||
            SaveStatisticsSession.Identify(new[] { "other/../a.fm" }, new[] { historyDirectory.FullName }) != null)
            throw new InvalidDataException("A relative path must stay under the game directory and retain its declared folder.");
        if (OperatingSystem.IsWindows() &&
            (SaveStatisticsSession.Identify(new[] { @"other\a.fm" }, new[] { historyDirectory.FullName }) != explicitSubfolder ||
             SaveStatisticsSession.Identify(new[] { @"other.\a.fm" }, new[] { historyDirectory.FullName }) != null ||
             SaveStatisticsSession.Identify(new[] { @"other \a.fm" }, new[] { historyDirectory.FullName }) != null))
            throw new InvalidDataException("Windows path separators are allowed, while ambiguous directory aliases must be rejected.");
        var localized = Path.Combine(otherDirectory.FullName, "球队 名称.fm");
        File.WriteAllText(localized, "localized sample");
        var listedName = SaveStatisticsSession.SplitRecordPath(new[] { "球队 名称", "", ".fm" });
        var ambiguousName = SaveStatisticsSession.SplitRecordPath(new[] { "a", "", ".fm" });
        if (SaveStatisticsSession.SplitRecordPath(new[] { "球队 名称", ".fm", otherDirectory.FullName }) != localized ||
            SaveStatisticsSession.SplitRecordPath(new[] { historyDirectory.FullName, ".fm", "a" }) != saveA ||
            SaveStatisticsSession.SplitRecordPath(new[] { otherDirectory.FullName, "a", ".fm" }) != duplicate ||
            SaveStatisticsSession.SplitRecordPath(new[] { "not-present", ".fm", otherDirectory.FullName }) != null ||
            SaveStatisticsSession.SplitRecordPath(new[] { "../a", ".fm", otherDirectory.FullName }) != null ||
            SaveStatisticsSession.SplitRecordPath(new[] { historyDirectory.FullName, ".fm", otherDirectory.FullName }) != null ||
            listedName != "球队 名称.fm" ||
            SaveStatisticsSession.Identify(new[] { listedName }, new[] { otherDirectory.FullName, historyDirectory.FullName }) !=
                SaveStatisticsSession.Identify(new[] { localized }) ||
            SaveStatisticsSession.Identify(new[] { listedName }, new[] { historyDirectory.FullName, otherDirectory.FullName }) != null ||
            SaveStatisticsSession.Identify(new[] { ambiguousName }, new[] { historyDirectory.FullName, otherDirectory.FullName }) != null ||
            SaveStatisticsSession.SplitRecordPath(new[] { "a", "relative-dir", ".fm" }) != null ||
            SaveStatisticsSession.SplitRecordPath(new[] { "../a", "", ".fm" }) != null ||
            SaveStatisticsSession.Identify(new[] { ".fm", localized }, new[] { historyDirectory.FullName }) !=
                SaveStatisticsSession.Identify(new[] { localized }) ||
            SaveStatisticsSession.Identify(new[] { localized, saveA }) != null)
            throw new InvalidDataException("Native save records must resolve their directory, name and extension without confusing same-name saves.");
    }
    finally
    {
        foreach (var file in otherDirectory.GetFiles()) file.Delete();
        otherDirectory.Delete();
    }
    var loadSession = new SaveStatisticsSession();
    loadSession.Loading(identityA, currentlyInWorld: false);
    if (!loadSession.Observe(inWorld: true, atMenu: false) || loadSession.Active != identityA)
        throw new InvalidDataException("A confirmed file may be bound after successful loading.");
    var roundTrip = new PlaybackRepetition();
    roundTrip.Played("shot", "normal-shot.wav");
    roundTrip.FinishMatch();
    store.Write(loadSession.Active, roundTrip.Export());
    var restarted = new SaveStatisticsSession();
    restarted.Loading(identityA, currentlyInWorld: false);
    if (!restarted.Observe(inWorld: true, atMenu: false))
        throw new InvalidDataException("A restarted plugin did not accept its confirmed save selection.");
    var readAfterRestart = new PlaybackRepetition();
    readAfterRestart.Restore(new RepetitionStore(historyDirectory.FullName).Read(restarted.Active));
    if (readAfterRestart.Measure("shot") is not { Matches: 1, Appeared: 1 } ||
        new RepetitionStore(historyDirectory.FullName).Read(identityB) != null)
        throw new InvalidDataException("Playback statistics must survive a full simulated relaunch and remain isolated from other saves.");
    loadSession.Observe(inWorld: false, atMenu: true);
    loadSession.Loading(identityA, currentlyInWorld: false);
    if (loadSession.Observe(inWorld: false, atMenu: true) || loadSession.Active != null ||
        !loadSession.Observe(inWorld: true, atMenu: false) || loadSession.Active != identityA)
        throw new InvalidDataException("A selected save may only activate when the game enters the world.");
    loadSession.Loading(identityB, currentlyInWorld: true);
    if (loadSession.Observe(inWorld: true, atMenu: false) || loadSession.Active != identityA || loadSession.WritableIdentity != null)
        throw new InvalidDataException("An in-world selection must wait for the actual world to change.");
    loadSession.ConfirmLoaded();
    loadSession.Failed();
    if (loadSession.Observe(inWorld: true, atMenu: false) || loadSession.WritableIdentity != identityA)
        throw new InvalidDataException("A failed load must not activate the new save.");
    var generation = loadSession.Generation;
    loadSession.Loading(identityB, currentlyInWorld: true);
    loadSession.Observe(inWorld: false, atMenu: false);
    if (!loadSession.Observe(inWorld: true, atMenu: false) || loadSession.Active != identityB ||
        loadSession.Generation == generation || !loadSession.Observe(inWorld: false, atMenu: true) ||
        loadSession.Active != null || loadSession.Observe(inWorld: true, atMenu: false) ||
        File.ReadAllText(saveA) != "original a" || File.ReadAllText(saveB) != "original b")
        throw new InvalidDataException("A successful switch must isolate the two saves and leave their files unchanged.");
    loadSession.Loading(identityA, currentlyInWorld: false);
    loadSession.Observe(inWorld: true, atMenu: false);
    loadSession.Loading(identityB, currentlyInWorld: true);
    loadSession.ConfirmLoaded();
    if (!loadSession.Observe(inWorld: true, atMenu: false) || loadSession.WritableIdentity != identityB)
        throw new InvalidDataException("An in-world load can complete on the game's successful load notification.");
}
finally
{
    foreach (var file in historyDirectory.GetFiles())
        file.Delete();
    historyDirectory.Delete();
}

var missingAudio = new MissingAudio();
var adaptiveRetry = new AdaptiveRetry();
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
var missingParts = new CommentaryCue(CommentaryScene.NamedScoreline, "test", 600, 0,
    audioParts: new[] { "names/team/test", "named-fragments/number/2" }, requiresParts: true);
if (missingAudio.Record("test-voice", missingParts))
    throw new InvalidDataException("Several missing audio pieces must not become a single generic recording request.");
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
            await AdaptiveRecordingRun.DraftAsync(adaptiveCache, "test-voice", firstMissing.Value,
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
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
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
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
            (request, _, _) => Task.FromResult(new BaseVoiceLine(request.Scene, " 已有台词。 ", request.Position, "自然地报出。")),
            (_, _) =>
            {
                synthesisCalls++;
                throw new InvalidOperationException("A duplicate line reached the speech service.");
            }, default, existingStatements: new[] { "已有台词。" });
        throw new InvalidOperationException("Duplicate writing unexpectedly succeeded.");
    }
    catch (InvalidDataException) { }
    var prepared = await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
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
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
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
    var overflow = await AdaptiveRecordingRun.DraftAsync(adaptiveCache, "test-voice", firstMissing.Value,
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
    var secondAdaptive = await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value,
        (request, _, _) => Task.FromResult(new BaseVoiceLine(request.Scene, "又一次把球断下来了。", request.Position, "自然。")),
        (_, _) => Task.FromResult(waveBytes), default);
    if (secondAdaptive.Recording == null || Directory.GetFiles(indexFolder, "*.wav").Length != 2)
        throw new InvalidDataException("An audio file fitting the remaining bytes must not be blocked by the separate name library.");

    Task<BaseVoiceLine> WriteReplacement(MissingRecording request, IReadOnlyList<string> _, CancellationToken __) =>
        Task.FromResult(new BaseVoiceLine(request.Scene, "看准这一下，球权换人了！", request.Position, "自然。"));
    try
    {
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => Task.FromResult(new byte[12]), default, retired: prepared.Recording.Name);
        throw new InvalidOperationException("Invalid replacement audio was accepted.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.InvalidAudio) { }
    try
    {
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0, 2, 0 }), 24000)),
            default, retired: prepared.Recording.Name);
        throw new InvalidOperationException("A replacement larger than its available space was accepted.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
    if (!File.ReadAllBytes(wavePath).SequenceEqual(waveBytes) || adaptiveCache.ReadAdaptive("test-voice").Count != 2)
        throw new InvalidDataException("A failed replacement must keep the old file and its index readable.");
    try
    {
        await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
            (_, _) => throw new InvalidOperationException("A clip without an adaptive index must never be replaced."),
            default, retired: "starter.wav");
        throw new InvalidOperationException("A starter or unknown clip was accepted for replacement.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.Capacity) { }
    var oldIndex = File.ReadAllBytes(wavePath + ".adaptive.json");
    var replaced = await AdaptiveRecordingRun.PrepareAsync(adaptiveCache, "test-voice", firstMissing.Value, WriteReplacement,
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

var comparisonFolder = Directory.CreateTempSubdirectory("fm-adaptive-comparison-");
try
{
    const string voice = "comparison-voice";
    var passPosition = RecordingCatalog.DefaultPosition(CommentaryScene.ForwardPass);
    var challengePosition = RecordingCatalog.DefaultPosition(CommentaryScene.ImportantChallenge);
    var seedCache = new BaseVoiceCache(comparisonFolder.FullName);
    var challenge = new MissingRecording(BaseVoiceCache.VoiceKey(voice), CommentaryScene.ImportantChallenge, challengePosition, 1);
    var pass = new MissingRecording(challenge.VoiceKey, CommentaryScene.ForwardPass, passPosition, 0);
    var writes = 0;
    var clips = 0;
    var chars = 0;
    const int comparisonMatches = 6;
    Task<byte[]> MockSpeech(BaseVoiceLine line, CancellationToken _)
    {
        clips++;
        chars += line.Text.Length;
        return Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { (byte)clips, 0 }), 24000));
    }
    Task<BaseVoiceLine> MockWriter(MissingRecording request, IReadOnlyList<string> known, CancellationToken _)
    {
        writes++;
        var statement = request.Position == passPosition
            ? new[] { "这一下传得挺有想法。", "一脚送向前场，看看能不能接上！", "球交了出去，进攻接着往前走。" }
                .First(text => !known.Contains(text))
            : new[] { "卡得真准！一下就把球权抢过来了。", "硬是抢下来了！这一下真漂亮。" }
                .First(text => !known.Contains(text));
        return Task.FromResult(new BaseVoiceLine(request.Scene, statement, request.Position, "现场解说，利落自然。"));
    }
    RecordingCatalog ReadComparisonCatalog(BaseVoiceCache cache, bool includeAdaptive)
    {
        var catalog = new RecordingCatalog(new Random(0));
        catalog.Add(CommentaryScene.ForwardPass, "starter-pass.wav", stoppageAudio, passPosition);
        if (includeAdaptive)
            foreach (var (line, recording) in cache.ReadAdaptive(voice))
                catalog.Add(line.Scene, recording, line.Position);
        return catalog;
    }
    (PlaybackRepetition Repetition, int Played, int Missing) ReplayComparison(RecordingCatalog catalog)
    {
        var history = new PlaybackRepetition();
        var missing = 0;
        var played = 0;
        for (var game = 0; game < comparisonMatches; game++)
        {
            var playback = new MatchCommentary(reportMissing: cue =>
            {
                if (cue.Scene == CommentaryScene.ImportantChallenge)
                    missing++;
            });
            for (var phase = 0; phase < 5; phase++)
            {
                var clock = 200 + phase * 500;
                var signal = new MatchSignal(phase + 1, clock, phase == 4 ? "EventKeyChallenge" : "EventPassShortForward");
                var frame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, new[] { signal });
                var cue = playback.Observe(frame, phase * 20, false, catalog.HasRecording).Next;
                if (cue != null && catalog.Reserve(cue) is { } choice)
                {
                    played++;
                    catalog.MarkPlayed(choice);
                    history.Played(choice, cue.Scene);
                }
            }
            history.FinishMatch();
            history.BeginMatch();
        }
        return (history, played, missing);
    }

    await AdaptiveRecordingRun.PrepareAsync(seedCache, voice, pass, MockWriter, MockSpeech, default);
    await AdaptiveRecordingRun.PrepareAsync(seedCache, voice, challenge, MockWriter, MockSpeech, default);
    var baselineCatalog = ReadComparisonCatalog(seedCache, includeAdaptive: false);
    var baselineOnly = ReplayComparison(baselineCatalog);
    var reopenComparison = new BaseVoiceCache(comparisonFolder.FullName);
    var reusedCatalog = ReadComparisonCatalog(reopenComparison, includeAdaptive: true);
    var beforeReplay = (writes, clips, chars);
    var reused = ReplayComparison(reusedCatalog);
    var baselinePlan = baselineOnly.Repetition.AdditionsNeeded(passPosition, baselineCatalog, 1.2);
    var reusePlan = reused.Repetition.AdditionsNeeded(passPosition, reusedCatalog, 1.2);
    if ((writes, clips, chars) != beforeReplay || baselinePlan != 3 || reusePlan != 2)
        throw new InvalidDataException($"Replay must reuse stored audio and predict smaller batches. " +
            $"Plans {baselinePlan}/{reusePlan}, played {baselineOnly.Played}/{reused.Played}, " +
            $"observed {baselineOnly.Repetition.Measure(passPosition)}/{reused.Repetition.Measure(passPosition)}.");
    for (var added = 0; added < reusePlan; added++)
        await AdaptiveRecordingRun.PrepareAsync(reopenComparison, voice, pass, MockWriter, MockSpeech, default);
    var rotations = reused.Repetition.PlanRotations(reusedCatalog, 1.2, 1).ToArray();
    if (baselineOnly.Repetition.RotationCandidates(1.2, 0).Length != 0 ||
        reused.Repetition.RotationCandidates(1.2, 1) is not [{ Share: 1 }] ||
        rotations is not [{ Scene: CommentaryScene.ImportantChallenge, Remaining: 1, Rotation: true,
            Retired: null, SupersededStarter: null }] || rotations[0].Position != challengePosition)
        throw new InvalidDataException("Six appearances of the same low-frequency recording must add a second option.");
    var rotation = rotations[0];
    var rotationRequest = new MissingRecording(challenge.VoiceKey, rotation.Scene, rotation.Position, 0);
    await AdaptiveRecordingRun.PrepareAsync(reopenComparison, voice, rotationRequest, MockWriter, MockSpeech, default);
    var extended = ReplayComparison(ReadComparisonCatalog(reopenComparison, includeAdaptive: true));
    var basisRepeats = baselineOnly.Repetition.Measure(passPosition).AverageRepeats;
    var reuseRepeats = reused.Repetition.Measure(passPosition).AverageRepeats;
    var extraRepeats = extended.Repetition.Measure(passPosition).AverageRepeats;
    var crossMatch = extended.Repetition.RotationCandidates(1.2, 0);
    if ((baselineOnly.Played, baselineOnly.Missing, basisRepeats) != (24, 6, 3.0) ||
        (reused.Played, reused.Missing, reuseRepeats) != (30, 0, 2.0) ||
        (extended.Played, extended.Missing, extraRepeats) != (30, 0, 1.0))
        throw new InvalidDataException($"The same game events must show less repetition and fewer missing calls. " +
            $"Played {baselineOnly.Played}/{reused.Played}/{extended.Played}, " +
            $"missing {baselineOnly.Missing}/{reused.Missing}/{extended.Missing}, " +
            $"repeats {basisRepeats}/{reuseRepeats}/{extraRepeats}.");
    if (crossMatch is not [{ Share: 0.5 }] || crossMatch[0].Position != challengePosition)
        throw new InvalidDataException("The two challenge recordings must play in three matches each.");
    var addedUsage = (Writes: writes - beforeReplay.writes, Clips: clips - beforeReplay.clips, Characters: chars - beforeReplay.chars);
    if (addedUsage != (reusePlan + 1, reusePlan + 1, 43))
        throw new InvalidDataException($"Unexpected added draft requests, speech requests or characters: {addedUsage}.");
    Console.WriteLine($"Adaptive replay: 30 events per run, missing {baselineOnly.Missing}/{reused.Missing}/{extended.Missing}, " +
        $"average pass repeats {basisRepeats}/{reuseRepeats}/{extraRepeats}, dominant challenge share 100%/{crossMatch[0].Share:P0}. " +
        $"Added {addedUsage.Characters} mock speech characters.");
}
finally
{
    comparisonFolder.Delete(recursive: true);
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
var initialFoul = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventFoulTrip") });
match.MarkPlaybackStarted(match.Observe(initialFoul, 0, false, _ => true).Next, 0);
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

var configDirectory = Directory.CreateTempSubdirectory("fm-ai-config-");
try
{
    var configPath = Path.Combine(configDirectory.FullName, "config.json");
    File.WriteAllText(configPath, """
        {
          "enabled": true,
          "textModels": [{"id":"a","name":"First","model":"test-a","endpoint":"https://example.invalid/v1/chat/completions","apiKey":"sample-only"},{"id":"b","name":"Second","model":"test-b"}],
          "voiceProfiles": [
            {"id":"voice","name":"Voice","voice":"sample","provider":"sample-provider","apiKey":"voice-sample-only"},
            {"id":"voice-alt","name":"Other voice","voice":"sample-alt","style":"excited","provider":"sample-provider","apiKey":"other-sample-only"}
          ],
          "activeTextModel": "a",
          "activeVoiceProfile": "voice",
          "untouched": {"limit": 256}
        }
        """);
    var loaded = PluginConfiguration.Load(configPath);
    if (!loaded.Enabled || loaded.NameLibraryCapacityMb != 64 || loaded.ActiveTextModel != "a" || loaded.TextModels.Count != 2 ||
        loaded.ActiveVoiceProfile != "voice" || loaded.VoiceProfiles.Count != 2 ||
        loaded.SelectedTextModel is not { Model: "test-a", Endpoint: "https://example.invalid/v1/chat/completions", ApiKey: "sample-only" } ||
        loaded.SelectedVoice is not { Provider: "sample-provider", Voice: "sample" } ||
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
    var writtenLine = await new TextModelClient(fakeTextClient).WriteAsync(loaded.SelectedTextModel, "写一句开球解说");
    if (writtenLine != "哨响了，比赛开始。")
        throw new InvalidDataException("The text-writing response did not supply the generated line.");
    var expectedConfig = JsonNode.Parse(File.ReadAllText(configPath));
    expectedConfig["activeTextModel"] = "b";
    var selected = PluginConfiguration.Select(configPath, ModelChoices.Text, "b");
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
    expectedConfig["nameLibraryCapacityMb"] = 96;
    expectedConfig["crossMatchWindow"] = 8;
    expectedConfig["crossMatchRepeatRatio"] = 0.875;
    expectedConfig["crossMatchRotationGap"] = 2;
    File.WriteAllText(configPath, expectedConfig.ToJsonString());
    PluginConfiguration.Select(configPath, ModelChoices.Text, "a");
    if (PluginConfiguration.Load(configPath) is not
        { NameLibraryCapacityMb: 96, CrossMatchWindow: 8, CrossMatchRepeatRatio: 0.875, CrossMatchRotationGap: 2 })
        throw new InvalidDataException("Capacity and rotation settings must survive model changes.");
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

match.Reset();
var shootoutRecordings = new RecordingCatalog(new Random(1));
foreach (var scene in new[] { CommentaryScene.ShootoutDecidingKick, CommentaryScene.ShootoutReprieve, CommentaryScene.ShootoutMatchPoint })
    shootoutRecordings.Add(scene, scene + ".wav", audio);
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

var packagedLines = BaseVoiceCache.LoadPackagedLines();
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
    var good = QualityWave((9600, 6000));
    var clipped = QualityWave((4800, short.MaxValue));
    var digit = CommentaryNumbers.Fragments[4];
    var name = new NameVoiceLibrary(qualityRoot.FullName).Player(new MatchPlayer(1, "Home", "示例名"));
    var longDigit = QualityWave((48000, 6000));
    var duplicatedName = QualityWave((9600, 6000), (9600, 0), (9600, 6000), (9600, 0));
    var starter = packagedLines[0];
    var linesToCheck = new[] { starter, digit, name, packagedLines[2], packagedLines[1] };
    var inputs = new Dictionary<BaseVoiceLine, byte[]>
    {
        [starter] = quiet, [digit] = longDigit, [name] = duplicatedName, [packagedLines[2]] = clipped, [packagedLines[1]] = good,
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
    var names = new NameVoiceLibrary(transcriptRoot.FullName, Verify);
    var pedri = names.Player(new MatchPlayer(1, "Home", "佩德里"));
    foreach (var wrong in new[] { "佩德罗", "佩德里，佩德里", "佩德里，进球了", "" })
    {
        transcript = wrong;
        var rejected = await names.Cache.PrepareAsync("voice", new[] { pedri }, (_, _) => Task.FromResult(wave));
        if (rejected.Failure != VoiceServiceFailure.InvalidAudio || rejected.Ready != 0 ||
            names.Cache.ReadAvailable("voice", new[] { pedri }).Count != 0)
            throw new InvalidDataException("Wrong, repeated, extra or unconfirmed name speech must not be saved.");
    }
    transcript = "佩德里！";
    var accepted = await names.Cache.PrepareAsync("voice", new[] { pedri }, (_, _) => Task.FromResult(wave));
    if (accepted.Generated != 1)
        throw new InvalidDataException("A matching name should be saved.");
    var digit = CommentaryNumbers.Fragments[3];
    transcript = "４";
    var wrongDigit = await general.PrepareAsync("voice", new[] { digit }, (_, _) => Task.FromResult(wave));
    transcript = "３。";
    var rightDigit = await general.PrepareAsync("voice", new[] { digit }, (_, _) => Task.FromResult(wave));
    if (wrongDigit.Failure != VoiceServiceFailure.InvalidAudio || rightDigit.Generated != 1)
        throw new InvalidDataException("Digits must match the expected spoken value.");
    offline = true;
    try
    {
        await general.PrepareAdaptiveAudio(packagedLines[0], (_, _) => Task.FromResult(wave), default);
        throw new InvalidDataException("A missing transcript service must not publish a new clip.");
    }
    catch (VoiceServiceException error) when (error.Failure == VoiceServiceFailure.TranscriptUnavailable) { }
    if (requests != 8)
        throw new InvalidDataException("All pre-write content checks must be observed.");
    Console.WriteLine("Speech content: rejected wrong, repeated and extra words, checked digits, and blocked publication without the verifier.");
}
finally { transcriptRoot.Delete(recursive: true); }
var modelGoal = AdaptiveLineWriter.Parse(CommentaryScene.Goal, "goal", """
    {"text":"进了！全场一下子沸腾了！","direction":"看到球进了，兴奋地跟上现场欢呼。","parameters":{"speed":1.15,"volume":1.05}}
    """);
var modelDecision = AdaptiveLineWriter.Parse(CommentaryScene.DisallowedGoal, "disallowedgoal", """
    {"text":"等等，这球不算！裁判已经给了手势。","direction":"从刚才的兴奋收回来，听起来意外但清楚。","parameters":{}}
    """);
if (modelGoal.Scene != CommentaryScene.Goal || modelGoal.Text != "进了！全场一下子沸腾了！" ||
    modelGoal.Position != "goal" || modelGoal.Direction == modelDecision.Direction ||
    modelGoal.Delivery != new VoiceDelivery(Speed: 1.15, Volume: 1.05) || modelDecision.Delivery != default)
    throw new InvalidDataException("Writing must preserve the separate statement, scene direction and delivery parameters.");
foreach (var invalid in new[]
{
    """{"text":"进了！","direction":"激动。"}""",
    """{"text":"进了！","direction":17,"parameters":{}}""",
    """{"text":"进了！","direction":"激动。","parameters":{"speed":4}}""",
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
        !prompt.Contains("把兴奋推到最高", StringComparison.Ordinal) ||
        !prompt[..sceneAt].Contains("根据【场景描述】给出的动作、细节和结果", StringComparison.Ordinal) ||
        !prompt[outputAt..].Contains("把【场景描述】中给出的关键动作和有辨识度的细节写进正文", StringComparison.Ordinal) ||
        prompt.Contains("当前镜头", StringComparison.Ordinal) ||
        prompt.Contains("ImportantChallenge", StringComparison.Ordinal) ||
        previousAt >= 0 && (previousAt <= sceneAt || outputAt <= previousAt))
        throw new InvalidDataException("The writer must receive the same delivery template and the requested scene.");
    capturedWritingPrompts.Add(prompt);
    var response = System.Text.Json.JsonSerializer.Serialize(new
    {
        choices = new[]
        {
            new
            {
                message = new { content = """{"text":"这一下抢得漂亮！","direction":"利落地报出球权转换。","parameters":{"speed":1.12}}""" },
            },
        },
    });
    return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
    {
        Content = new System.Net.Http.StringContent(response),
    };
})))
{
    var line = await AdaptiveLineWriter.WriteAsync(new TextModelClient(draftHttp), draftProfile,
        CommentaryScene.ImportantChallenge, "importantchallenge", default,
        new[] { "这一下拼得真凶！", "双方都没让，这球争得够激烈！" });
    if (line.Text != "这一下抢得漂亮！" || line.Delivery.Speed != 1.12 || line.Position != "importantchallenge")
        throw new InvalidDataException("A structured model reply must reach the requested recording position.");
    var writer = new TextModelClient(draftHttp);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.Goal, "goal", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.Woodwork, "woodwork/bar", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.FirstTimeCross, "cross", default);
    await AdaptiveLineWriter.WriteAsync(writer, draftProfile, CommentaryScene.OneTwoPass, "onetwopass", default);
    if (!capturedWritingPrompts[0].Contains("争夺球权", StringComparison.Ordinal) ||
        !capturedWritingPrompts[0].Contains("【已有台词】\n\n- 这一下拼得真凶！", StringComparison.Ordinal) ||
        capturedWritingPrompts.Skip(1).Any(prompt => prompt.Contains("【已有台词】", StringComparison.Ordinal)) ||
        !capturedWritingPrompts[1].Contains("进球已确认", StringComparison.Ordinal) ||
        !capturedWritingPrompts[2].Contains("击中了横梁", StringComparison.Ordinal) ||
        !capturedWritingPrompts[3].Contains("把球传向球门前", StringComparison.Ordinal) ||
        !capturedWritingPrompts[4].Contains("把球交给队友，随即向前跑，队友把球回给他", StringComparison.Ordinal))
        throw new InvalidDataException("The captured prompt must contain the facts for its scene and only attach existing lines when supplied.");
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
    var titles = new[] { "关键对抗（有旧台词）", "确认进球", "射门中横梁", "共用传中", "二过一", "门线复核开始", "门线复核等待", "门线复核进球无效" };
    Console.WriteLine("BEGIN WRITING PROMPTS");
    foreach (var (title, prompt) in titles.Zip(capturedWritingPrompts.Concat(goalLinePrompts)))
        Console.WriteLine($"## {title}\n\n```text\n{prompt}\n```\n");
    Console.WriteLine("END WRITING PROMPTS");
    return;
}
await AdaptiveBatchCheck.Run(draftProfile);
await AdaptiveBatchCheck.RunMixed(draftProfile);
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
    var newAudio = await AdaptiveRecordingRun.DraftAsync(liveCache, selectedSignature, pending.Value,
        (item, known, token) => AdaptiveLineWriter.WriteAsync(writer, draftProfile, item.Scene, item.Position, token, known),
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
var sampleDirection = sampleDelivery.Direction;
var expectedInstruction = "你是足球解说员，请保持激情和快速的解说风格。 " + sampleDirection;
var fragments = NameVoiceLibrary.FixedFragments.ToArray();
var nextFragment = 0;
using (var fragmentHttp = new HttpClient(new TestHttpHandler(async request =>
{
    using var payload = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
    var body = payload.RootElement;
    var settings = body.GetProperty("voice_settings");
    var instruction = nextFragment < 11 ? null : nextFragment < 20 ? "只念正文一次，语气自然清楚。" :
        "只念正文一次，语气专注，稍带紧张。";
    var sent = settings.GetProperty("instructions");
    if (body.GetProperty("text").GetString() != fragments[nextFragment++].Text ||
        (instruction == null ? sent.GetArrayLength() != 0 : sent.GetArrayLength() != 1 || sent[0].GetString() != instruction) ||
        settings.TryGetProperty("speed", out _))
        throw new InvalidDataException("A fixed fragment must send its own text and instruction without the shared background.");
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(completedResponse) };
})))
{
    var fragmentSpeech = new DoubaoSpeechClient(fragmentHttp);
    foreach (var fragment in fragments)
        await fragmentSpeech.SynthesizeAsync(doubaoProfile, fragment, default);
}
var speechStatus = System.Net.HttpStatusCode.OK;
var speechResponse = completedResponse;
int? expectedPitch = null;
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
        body["voice_settings"]["pitch"]?.GetValue<int>() != expectedPitch ||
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
    expectedPitch = 3;
    await speech.SynthesizeAsync(doubaoProfile, "进了！<回放>&继续", default, sampleDirection,
        sampleDelivery.Delivery with { Pitch = expectedPitch }, purpose: SpeechPurpose.Adaptive);
    expectedPitch = null;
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
var publicNames = new NameVoiceLibrary(".");
await LiveSpeechTransitionCheck.Run();
EventRepeatCheck.Run();
PlaybackPolicyCheck.Run();
await TacticalCommentaryCheck.Run();
SentenceRepetitionCheck.Run();

var streamingMatch = new MatchCommentary();
if (LiveCommentaryLines.StarterCount != 30)
    throw new InvalidDataException("The first installation must have 27 live text starters and three verified slide-tackle lines.");
var liveSave = streamingMatch.Observe(new MatchSnapshot(110, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 110, "EventGreatSave") }, liveEnabled: true), 1, false, _ => true).Next;
if (liveSave?.LiveLine is not { Scene: LiveScene.Save } saveFacts ||
    !LiveCommentaryLines.Choose(saveFacts, null).Text.StartsWith("扑出来了！", StringComparison.Ordinal))
    throw new InvalidDataException("A confirmed great save must offer a live line without a player name.");
var ordinaryDuringLive = streamingMatch.Observe(new MatchSnapshot(111, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 111, "EventPassShortForward") }, liveEnabled: true), 1.25, true, _ => true, liveSave);
if (ordinaryDuringLive.Next != null)
    throw new InvalidDataException("An ordinary pass must not interrupt a pending or playing live sentence.");
var latestHighlight = new MatchCommentary();
var originalHighlight = latestHighlight.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 100, "EventGreatSave") }, liveEnabled: true), 1, false, _ => true).Next;
var followupHighlights = new MatchSnapshot(110, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(2, 104, "EventRunPastOpponentWithPace"),
    new MatchSignal(3, 109, "EventCreateSpaceWithSkillMove"),
}, liveEnabled: true);
if (latestHighlight.Observe(followupHighlights, 1.2, true, _ => true, originalHighlight).Next != null)
    throw new InvalidDataException("A still-pending highlight must not be cut by another equal-tier event.");
latestHighlight.MarkPlaybackStarted(originalHighlight, 1.3);
var latestHighlightCue = latestHighlight.Observe(followupHighlights, 1.4, true, _ => true, originalHighlight).Next;
if (latestHighlightCue?.LiveLine?.Scene != LiveScene.Skill || latestHighlightCue.Clock != 109 ||
    MatchCommentary.IsHighlightTakeover(latestHighlightCue, originalHighlight))
    throw new InvalidDataException("A started highlight must yield to the newest valid equal-tier event, never to an older event.");
if (latestHighlight.Observe(followupHighlights, 1.6, false, _ => true).Next?.LiveLine?.Scene == LiveScene.Pace)
    throw new InvalidDataException("Earlier queued highlights must not come back after the newer scene took over.");
var equalClockHighlights = new MatchCommentary();
var equalClockStart = equalClockHighlights.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 100, "EventGreatSave") }, liveEnabled: true), 1, false, _ => true).Next;
equalClockHighlights.MarkPlaybackStarted(equalClockStart, 1);
var newerAtSameClock = equalClockHighlights.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 100, "EventRunPastOpponentWithPace"),
    new MatchSignal(3, 100, "EventRunPastOpponentWithPace"),
    new MatchSignal(4, 100, "EventCreateSpaceWithSkillMove"),
}, liveEnabled: true), 1.3, true, _ => true, equalClockStart).Next;
if (newerAtSameClock?.LiveLine?.Scene != LiveScene.Skill || newerAtSameClock.SignalIndex != 4 ||
    MatchCommentary.IsHighlightTakeover(newerAtSameClock, equalClockStart))
    throw new InvalidDataException("Highlights at the same clock must follow the game's event order.");
var matchingHighlight = new MatchCommentary();
var activeHighlight = matchingHighlight.Observe(new MatchSnapshot(100, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 100, "EventGreatSave") }, liveEnabled: true), 1, false, _ => true).Next;
matchingHighlight.MarkPlaybackStarted(activeHighlight, 1);
var onlyLine = new LiveLineTemplate("matched", "漂亮！这一球处理得太好了。", "比赛解说。", default);
var repeatGuard = new RecentCommentary();
repeatGuard.MarkStarted(LiveCommentaryLines.Choose(activeHighlight.LiveLine, null, new[] { onlyLine }).Speech);
var blockedTakeover = matchingHighlight.Observe(followupHighlights, 1.3, true, _ => true, activeHighlight, cue =>
    LiveCommentaryLines.Choose(cue.LiveLine, null, new[] { onlyLine },
        option => !repeatGuard.WouldRepeat(option.Speech, 1.3)) != null);
if (blockedTakeover.Next != null || blockedTakeover.StopCurrent || blockedTakeover.FadeCurrent)
    throw new InvalidDataException("Matching text without another variant must leave the started highlight alone.");
var anonymousShortGoal = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Goal), null);
if (anonymousShortGoal.Named || !anonymousShortGoal.Text.StartsWith("球进了！", StringComparison.Ordinal) ||
    LiveLineLibrary.CanUse(LiveScene.Goal,
        new LiveLineTemplate("Goal/long", new string('啊', AdaptiveLineWriter.HighlightTextLimit + 1), "很兴奋。", default)))
    throw new InvalidDataException("A short goal must read naturally without a name and reject long replacements.");
var goalDuringLive = streamingMatch.ObserveAfterGoalDetails(new MatchSnapshot(120, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 120, "EventGoalScored", team: "Home", nativeAnyGoal: true) },
    liveEnabled: true), 2, true, _ => true, liveSave);
if (goalDuringLive.Next?.Source != "EventGoalScored" ||
    goalDuringLive.Next.LiveLine is not { Scene: LiveScene.Goal, Detail: "" } liveGoalFacts ||
    LiveCommentaryLines.Choose(liveGoalFacts, null).Text.Contains("比分", StringComparison.Ordinal))
    throw new InvalidDataException("A confirmed goal must replace the current line with one live goal reaction that does not read the score.");
streamingMatch.MarkPlaybackStarted(goalDuringLive.Next, 2);
var noSecondGoal = streamingMatch.Observe(new MatchSnapshot(121, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(4, 121, "EventGoalOneHappy", team: "Home") }, liveEnabled: true), 9, false, _ => true).Next;
if (noSecondGoal?.Scene == CommentaryScene.GoalCelebration || noSecondGoal?.LiveLine?.Scene == LiveScene.Goal)
    throw new InvalidDataException("A single live goal-and-score sentence must not add a separate celebration or score reading.");
var lateLiveReview = new MatchCommentary();
var provisionalLiveGoal = lateLiveReview.ObserveAfterGoalDetails(new MatchSnapshot(21000, 2, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 21000, "EventGoalScored", team: "Home") }, liveEnabled: true), 1, false, _ => true).Next;
if (provisionalLiveGoal?.LiveLine?.Scene != LiveScene.Goal)
    throw new InvalidDataException("The late review must start with a pending goal-and-score stream.");
var questionLiveGoal = lateLiveReview.Observe(new MatchSnapshot(21001, 2, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 21001, "EventVarPreDecisionWasItOffside") }, liveEnabled: true),
    1.3, true, _ => true, provisionalLiveGoal);
if (!questionLiveGoal.StopCurrent || questionLiveGoal.Next?.LiveLine?.Scene == LiveScene.Goal)
    throw new InvalidDataException("A late review must take over an unspoken goal-and-score stream.");
var rejectLiveGoal = lateLiveReview.Observe(new MatchSnapshot(21002, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 21002, "EventVarResultRefIsNotGoalOffside") }, liveEnabled: true), 2, false, _ => true);
if (rejectLiveGoal.Next?.Scene != CommentaryScene.VarGoalOverturnedOffside)
    throw new InvalidDataException("The late overturned goal must only announce the ruling.");
foreach (var (writtenMinutes, number) in new[] { ("两", "2"), ("十三", "13") })
{
    var stoppageLiveMatch = new MatchCommentary();
    var validStoppage = stoppageLiveMatch.Observe(new MatchSnapshot(22600, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 22600, "EventTimeAddedOn", $"至少补时{writtenMinutes}分钟") },
        liveEnabled: true), 1, false, _ => true).Next;
    if (validStoppage?.LiveLine is not { Scene: LiveScene.AddedTime } stoppageFacts ||
        !LiveCommentaryLines.Choose(stoppageFacts, null).Text.Contains($"至少还有{number}分钟", StringComparison.Ordinal))
        throw new InvalidDataException("Live stoppage time must keep the number in the game event.");
}
var reviewMatch = new MatchCommentary();
var liveRun = reviewMatch.Observe(new MatchSnapshot(150, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 150, "EventRunPastOpponentWithPace", playerText: "甲球员") },
    liveEnabled: true), 3, false, _ => true).Next;
if (liveRun?.LiveLine is not { Scene: LiveScene.Pace } || MatchCommentary.HasExpired(liveRun, 4) ||
    !MatchCommentary.HasExpired(liveRun, 4.01))
    throw new InvalidDataException("A live dribble must retain its one-second start window.");
var oldQueueInterception = new CommentaryCue(CommentaryScene.Interception, "test", 150, 3);
var liveQueueInterception = new CommentaryCue(CommentaryScene.Interception, "test", 150, 3)
    { LiveLine = new LiveLineFacts(LiveScene.Interception) };
if (MatchCommentary.HasExpired(oldQueueInterception, 6.8) || MatchCommentary.HasExpired(liveQueueInterception, 6.8) ||
    !MatchCommentary.HasExpired(oldQueueInterception, 7.01) || !MatchCommentary.HasExpired(liveQueueInterception, 7.01))
    throw new InvalidDataException("Local and live interceptions must share the old queue expiration.");
var penaltyReviewDuringLive = reviewMatch.Observe(new MatchSnapshot(151, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 151, "EventVarPreDecisionWasFoulInTheBox") }, liveEnabled: true),
    3.25, true, _ => true, liveRun);
if (penaltyReviewDuringLive.Next?.Scene != CommentaryScene.VarPenaltyReview)
    throw new InvalidDataException("A penalty review must interrupt a live dribble without waiting for the audio.");

var woodworkMatch = new MatchCommentary();
var earlyWoodwork = woodworkMatch.Observe(new MatchSnapshot(160, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 160, "EventShotHitsBar", team: "Home") }, liveEnabled: true),
    5, false, _ => true).Next;
if (earlyWoodwork?.LiveLine is not { Scene: LiveScene.Woodwork, Detail: "横梁" })
    throw new InvalidDataException("Woodwork can start directly in live mode without requiring a local shot announcement.");
var localShot = woodworkMatch.Observe(new MatchSnapshot(180, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 180, "EventDefaultShot", team: "Home", playerText: "甲球员") },
    liveEnabled: true), 6, false, _ => true).Next;
if (localShot != null)
    throw new InvalidDataException("The local shot should wait briefly to see whether a live result will supersede it.");
var matchingWoodwork = woodworkMatch.Observe(new MatchSnapshot(184, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(3, 184, "EventShotHitsBar", team: "Home") }, liveEnabled: true),
    6.25, false, _ => true).Next;
if (matchingWoodwork?.LiveLine is not { Scene: LiveScene.Woodwork, Player: "甲球员", Detail: "横梁" })
    throw new InvalidDataException("The only statement must use the previous shooter and the exact woodwork.");
var loneShotMatch = new MatchCommentary();
var loneShotFrame = new MatchSnapshot(180, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 180, "EventDefaultShot", team: "Home") }, liveEnabled: true);
var heldShot = loneShotMatch.Observe(loneShotFrame, 1, false, _ => true).Next;
var soleLocalShot = loneShotMatch.Observe(loneShotFrame, 1.5, false, _ => true).Next;
if (heldShot != null || soleLocalShot is not { Scene: CommentaryScene.Shot, LiveLine: null })
    throw new InvalidDataException("A shot with no confirmed live result must still play its one local reaction.");
loneShotMatch.MarkPlaybackStarted(soleLocalShot, 1.5);
var lateResult = loneShotMatch.Observe(new MatchSnapshot(184, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 184, "EventShotHitsBar", team: "Home") }, liveEnabled: true), 1.55, true, _ => true).Next;
if (lateResult is not { Scene: CommentaryScene.Woodwork, LiveLine: null, ShotResultOnly: true })
    throw new InvalidDataException("A later woodwork event may use a result-only recording but cannot request another full shot line.");
var liveTackle = new MatchCommentary().Observe(new MatchSnapshot(160, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 160, "EventPerfectSlideTackle") }, liveEnabled: true), 1, false, _ => true).Next;
if (liveTackle?.LiveLine?.Scene != LiveScene.Tackle)
    throw new InvalidDataException("A confirmed clean slide tackle must be eligible for live commentary.");
Console.WriteLine("Live commentary: verified text starters, optional name, queue reservation, confirmed goal, penalty review, dribble deadline, woodwork and slide tackle.");
if (!MatchCommentary.CanStillBeAtLineup(0, MatchMode.Idle) ||
    MatchCommentary.CanStillBeAtLineup(0, MatchMode.Highlights) ||
    MatchCommentary.ShouldStopLiveForMotion(MatchMode.Highlights, jumped: false, spedUp: true,
        protectedIntroduction: true, introductionEnteredPlay: false) ||
    MatchCommentary.ShouldStopLiveForMotion(MatchMode.Idle, jumped: false, spedUp: true,
        protectedIntroduction: true, introductionEnteredPlay: true) ||
    !MatchCommentary.ShouldStopLiveForMotion(MatchMode.Highlights, jumped: false, spedUp: true,
        protectedIntroduction: true, introductionEnteredPlay: true) ||
    !MatchCommentary.ShouldStopLiveForMotion(MatchMode.Idle, jumped: true, spedUp: false,
        protectedIntroduction: true, introductionEnteredPlay: false) ||
    !MatchCommentary.ShouldStopLiveForMotion(MatchMode.Idle, jumped: false, spedUp: true,
        protectedIntroduction: false, introductionEnteredPlay: false))
    throw new InvalidDataException("The first highlight at clock zero and automatic between-highlight speed changes must not cut a spoken introduction.");

foreach (var streaming in new[] { false, true })
{
    var interceptionSkips = new List<string>();
    var interceptionMatch = new MatchCommentary((_, reason) => interceptionSkips.Add(reason));
    MatchSnapshot Interception(int id, int clock) => new(clock, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(id, clock, "EventGoodIntercept") }, liveEnabled: streaming);
    var openingInterception = interceptionMatch.Observe(Interception(1, 150), 1, false, _ => true).Next;
    if (openingInterception == null)
        throw new InvalidDataException("A first interception must be able to play.");
    interceptionMatch.MarkPlaybackStarted(openingInterception, 1);
    if (interceptionMatch.Observe(Interception(2, 152), 5.99, false, _ => true).Next != null ||
        (streaming && !interceptionSkips.Contains("拦截组播报间隔不足 5 秒")) ||
        interceptionMatch.Observe(Interception(3, 156), streaming ? 6 : 20, false, _ => true).Next?.Scene != CommentaryScene.Interception)
        throw new InvalidDataException("The reference five-second interception rule must apply equally to local and live events.");
}
var sameSpeech = new RecentCommentary();
var skillFacts = new LiveLineFacts(LiveScene.Skill, "甲球员");
var firstSkill = LiveCommentaryLines.Choose(skillFacts, null);
var namelessSkill = LiveCommentaryLines.Choose(skillFacts with { Player = "" }, null);
sameSpeech.MarkStarted(namelessSkill.Speech);
sameSpeech.MarkEnded(2);
var permittedSkill = LiveCommentaryLines.Choose(skillFacts, null, LiveCommentaryLines.Starters(LiveScene.Skill),
    candidate => !sameSpeech.WouldRepeat(candidate.Speech, 3));
if (!sameSpeech.WouldRepeat(firstSkill.Speech, 3) || sameSpeech.WouldRepeat(firstSkill.Speech, 3.01) ||
    permittedSkill?.Id != LiveCommentaryLines.Starters(LiveScene.Skill)[1].Id)
    throw new InvalidDataException("A live sentence must avoid the same body as the preceding nameless line for one second.");
sameSpeech.MarkStarted(firstSkill.Speech);
if (!sameSpeech.WouldRepeat(namelessSkill.Speech, 9) ||
    sameSpeech.WouldRepeat(LiveCommentaryLines.Choose(skillFacts with { Player = "乙球员" }, null).Speech, 9))
    throw new InvalidDataException("A live named line must block a matching generic line, while allowing distinct named players.");
Console.WriteLine("Shared playback rules: verified interception cooldown, both directions of named-to-generic repetition and live alternatives.");
var liveStats = new PlaybackRepetition();
var livePosition = LiveLineLibrary.Position(LiveScene.Interception);
for (var i = 0; i < 6; i++)
    liveStats.Played(livePosition, LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Interception, "球员" + i), null).Id);
liveStats.FinishMatch();
if (liveStats.Measure(livePosition).AverageRepeats != 5 || liveStats.LiveAdditionsNeeded(livePosition, 3, 1.2) != 2)
    throw new InvalidDataException("Different filled names must count as one line, then calculate enough alternatives in one batch.");
var liveRotation = new PlaybackRepetition();
for (var round = 1; round <= 6; round++)
{
    liveRotation.Played(livePosition, "Interception/0");
    liveRotation.FinishMatch();
    if (round < 6)
        liveRotation.BeginMatch();
}
if (liveRotation.RotationCandidates(1.2, 1).SingleOrDefault().RepeatedStatement != "Interception/0")
    throw new InvalidDataException("The same low-frequency live line must become eligible for rotation after six appearances.");
var liveDraftPath = Directory.CreateTempSubdirectory("fm-live-draft-");
try
{
    foreach (var scene in StarterDrafts.LiveScenes)
        if (LiveCommentaryLines.Starters(scene).Any(line => !LiveLineLibrary.CanUse(scene, line)))
            throw new InvalidDataException($"Every packaged live template must survive persistence validation: {scene}.");
    if (LiveLineLibrary.CanUse(LiveScene.AddedTime, new LiveLineTemplate("bad-time",
            "补时只有{细节}分钟，马上结束。", "照现场说。", default)) ||
        LiveLineLibrary.CanUse(LiveScene.Goal, new LiveLineTemplate("bad-score", "反超了！现在{细节}。", "很兴奋。", default)))
        throw new InvalidDataException("Generated text must not invent that a confirmed score is a lead or that added time is exact.");
    using var liveWriterHttp = new System.Net.Http.HttpClient(new TestHttpHandler(_ =>
    {
        const string content = """[{"taskId":"01","text":"{球员}漂亮！这一断把球权拿回来了！","direction":"像现场看到球权易手，醒目利落。","parameters":{"speed":1.1}}]""";
        var reply = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
        return System.Threading.Tasks.Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new System.Net.Http.StringContent(reply) });
    }));
    var liveWriterProfile = new ModelChoice("draft", "测试写词", JsonNode.Parse("""
        {"endpoint":"https://example.invalid/v1/chat/completions","model":"test"}
        """).AsObject());
    var file = Path.Combine(liveDraftPath.FullName, "live-lines.json");
    var keptGoal = new LiveLineTemplate("Goal/previous-new", "{球员}哎哟，球进了！这一声我憋了好一会儿！", "看到进网时激动起来。", default);
    File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new Dictionary<LiveScene, LiveLineTemplate[]>
    {
        [LiveScene.Goal] = new[]
        {
            new LiveLineTemplate("Goal/0", "{球员}现在的比分是{细节}。", "报出比分。", default),
            new LiveLineTemplate("Goal/previous-score", "球进了！比分来到{细节}。", "报出比分。", default),
            new LiveLineTemplate("Goal/previous-unbound", "球进啦！连我都站起来了。", "自然地喊出来。", default),
            keptGoal,
        },
    }));
    var library = new LiveLineLibrary(file);
    if (!library.Lines(LiveScene.Goal).SequenceEqual(new[] { LiveCommentaryLines.Starters(LiveScene.Goal)[0], keptGoal }))
        throw new InvalidDataException("Upgrade must refresh active starters, keep usable drafts, and avoid reviving retired starters.");
    var tasks = new[] { AdaptiveWritingTask.ForLive(LiveScene.Interception, 1, library.Lines(LiveScene.Interception)) };
    var drafts = await AdaptiveLineWriter.WriteAsync(new TextModelClient(liveWriterHttp), liveWriterProfile, tasks, default);
    var retiredInterception = LiveCommentaryLines.Starters(LiveScene.Interception)[0].Id;
    if (library.Apply(LiveScene.Interception, drafts[0].Select(line => LiveLineLibrary.Draft(LiveScene.Interception, line)), retiredInterception) != 1)
        throw new InvalidDataException("A valid live draft should replace one old line without requesting sound.");
    var reopened = new LiveLineLibrary(file).Lines(LiveScene.Interception);
    if (reopened.Length != 3 || reopened.Any(line => line.Id == retiredInterception) ||
        reopened.All(line => !line.Text.Contains("把球权拿回来了")))
        throw new InvalidDataException("The replaced live line must survive restart.");
    var introduction = new LiveLineTemplate("Introduction/new",
        "{赛事}请看这场对决，{主队}碰上{客队}！", "热情地把队名说清楚。", default);
    var woodwork = new LiveLineTemplate("Woodwork/new",
        "{球员}撞上{细节}了！哎呀，叫人心里一紧！", "有惊呼，也有惋惜。", default);
    if (library.Apply(LiveScene.Introduction, new[] { introduction }) != 1 ||
        library.Apply(LiveScene.Woodwork, new[] { woodwork }) != 1)
        throw new InvalidDataException("The introduction and woodwork should accept the extra text.");
    var reopenedLibrary = new LiveLineLibrary(file);
    if (reopenedLibrary.Lines(LiveScene.Introduction).Length != 4 ||
        reopenedLibrary.Lines(LiveScene.Woodwork).Length != 4)
        throw new InvalidDataException("Optional slots followed by required slots must not invalidate a group on restart.");
}
finally
{
    liveDraftPath.Delete(recursive: true);
}
Console.WriteLine("Live writing: verified name-independent repeat counts, batch size, rotation, text-only update and reload.");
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
using (var liveAudio = new LiveSpeechAudio(new DoubaoSpeechClient(streamingHttp), doubaoProfile, liveSave,
    LiveCommentaryLines.Choose(saveFacts, null)))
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
using (var liveAudio = new LiveSpeechAudio(new DoubaoSpeechClient(streamingHttp), doubaoProfile, liveSave,
    LiveCommentaryLines.Choose(saveFacts, null), capture: true))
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
    var abandoned = new LiveSpeechAudio(new DoubaoSpeechClient(http), doubaoProfile, liveRun,
        LiveCommentaryLines.Choose(liveRun.LiveLine, null));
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
var portableLines = new[]
{
    sampleDelivery,
    publicNames.Player(new MatchPlayer(123, "Home", "示例球员")),
    publicNames.Team("示例球队"),
    publicNames.Competition("示例联赛"),
};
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
Console.WriteLine("Voice portability: two isolated sample accounts used identical instructions for a scene, player, team and competition.");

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
            var exactCue = new CommentaryCue(line.Scene, "full-library", 0, 0, audioParts: new[] { position }, requiresParts: true);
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
        if (nextIntroduction?.Scene != CommentaryScene.MatchIntroduction ||
            initialMatchLibrary.HasRecording(nextIntroduction) ||
            nextMatchLibrary.Reserve(nextIntroduction)?.Clip.Audio.Samples.SequenceEqual(audio.Samples) != true)
            throw new InvalidDataException("The next match could not select its newly generated introduction.");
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
    if (!starterCatalog.HasRecording(new CommentaryCue(CommentaryScene.HeaderShot, "test", 0, 0)) ||
        starterCatalog.Select(CommentaryScene.HeaderShot)?.Name != starterCatalog.Select(CommentaryScene.Shot)?.Name ||
        starterCatalog.Select(CommentaryScene.LongRangeGoalReplay)?.Name != starterCatalog.Select(CommentaryScene.GoalReplay)?.Name ||
        starterCatalog.Select(CommentaryScene.VarGoalOverturnedOffside)?.Name == starterCatalog.Select(CommentaryScene.VarGoalConfirmed)?.Name ||
        starterCatalog.Select(CommentaryScene.DisallowedGoal)?.Name == starterCatalog.Select(CommentaryScene.Goal)?.Name ||
        starterCatalog.Reserve(new CommentaryCue(CommentaryScene.VarReview, "test", 0, 0,
            "varreview/penalty-not-awarded", audioParts: new[] { "varreview/penalty-not-awarded" }, requiresParts: true)) == null ||
        starterCatalog.Select(CommentaryScene.ShootoutAdvances)?.Name != starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Select(CommentaryScene.ShootoutTournamentWon)?.Name != starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Select(CommentaryScene.ShootoutLost)?.Name == starterCatalog.Select(CommentaryScene.ShootoutWon)?.Name ||
        starterCatalog.Reserve(new CommentaryCue(CommentaryScene.TrophyLift, "test", 0, 0,
            "trophycelebration/beat-0", audioParts: new[] { "trophycelebration/beat-0" }, requiresParts: true)) == null ||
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
    if (rain?.AudioPosition != "team-intros/weather/compact/core/light-rain" ||
        weatherCatalog.Reserve(rain)?.History.Single().Position != rain.AudioPosition)
        throw new InvalidDataException("The prepared rain recording did not play in the Premier League introduction position.");

    await cache.PrepareAsync("verdict-voice", genericVerdicts, VerdictAudio);
    var verdictCatalog = cache.ReadAvailable("verdict-voice", verdictLines);
    match.Reset();
    if (match.Observe(goalLineReview, 0, false, verdictCatalog.HasRecording).Next != null)
        throw new InvalidDataException("An incomplete goal-line sequence could play an offside or generic review verdict.");
    await cache.PrepareAsync("verdict-voice", verdictLines, VerdictAudio);
    verdictCatalog = cache.ReadAvailable("verdict-voice", verdictLines);
    match.Reset();
    foreach (var (at, position) in new[]
    {
        (0.0, "goallinetechnology/not-goal"),
        (2.75, "goallinetechnology/sequence/wait"),
        (5.5, "goallinetechnology/sequence/no-goal"),
    })
    {
        var verdict = match.Observe(goalLineReview, at, false, verdictCatalog.HasRecording).Next;
        if (verdict?.AudioPosition != position || verdictCatalog.Reserve(verdict) is not { } selected ||
            selected.History.Single().Position != position)
            throw new InvalidDataException($"A generated verdict did not select its own recording position: {position}.");
    }
    Console.WriteLine("Baseline recordings: verified packaged lines, partial initialization, failures, retries and match locking.");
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
var initialRunLine = recentSpeech.Reserve(quickCatalog, running, true, 0, out var initialDuplicate);
if (initialRunLine?.Clip.Name != "run-a.wav" || initialDuplicate != null)
    throw new InvalidDataException("The first line should be eligible.");
recentSpeech.MarkStarted(initialRunLine);
var secondRun = new CommentaryCue(CommentaryScene.Run, "EventRunPastOpponent", 4772, 2.25);
if (recentSpeech.Reserve(quickCatalog, secondRun, true, 2.25, out var repeatedRun) != null || repeatedRun?.Name != "run-a.wav")
    throw new InvalidDataException("A line still playing must not interrupt itself.");
recentSpeech.MarkEnded(2.5);
recentSpeech.MarkEnded(3);
var dribbleCue = new CommentaryCue(CommentaryScene.Dribble, "EventCreateSpaceWithSkillMove", 4776, 3);
if (recentSpeech.Reserve(quickCatalog, dribbleCue, true, 3, out var repeatedElsewhere) != null ||
    repeatedElsewhere?.Name != "other-position.wav")
    throw new InvalidDataException("A copy of the same spoken words in another position cannot evade the guard.");
quickCatalog.Add(CommentaryScene.Dribble, "new-line.wav", audio);
var different = recentSpeech.Reserve(quickCatalog, dribbleCue, true, 3, out var replacedLine);
if (different?.Clip.Name != "new-line.wav" || replacedLine?.Name != "other-position.wav")
    throw new InvalidDataException("A different line should still be available.");
if (recentSpeech.Reserve(quickCatalog, secondRun, true, 3.5, out _) != null ||
    recentSpeech.Reserve(quickCatalog, secondRun, true, 3.501, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("The one-second window must start at actual playback end and not extend after skips.");
recentSpeech.MarkStarted(different);
if (recentSpeech.Reserve(quickCatalog, secondRun, true, 3.4, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("An intervening line must release the older line.");
recentSpeech.MarkStarted(initialRunLine);
recentSpeech.Clear();
if (recentSpeech.Reserve(quickCatalog, secondRun, true, 2.25, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("The new match should not inherit the previous match's short-term guard.");

quickCatalog.Add(CommentaryScene.Run, new Recording("player-a.wav", audio, text: "佩德里！"), "names/player/a");
quickCatalog.Add(CommentaryScene.Run, "player-b.wav", audio, "names/player/b");
var namedA = new CommentaryCue(CommentaryScene.Run, "run", 1, 0, sharedBodyNamePosition: "names/player/a");
var namedB = new CommentaryCue(CommentaryScene.Run, "run", 2, 0, sharedBodyNamePosition: "names/player/b");
var firstNamed = recentSpeech.Reserve(quickCatalog, namedA, true, 4, out _);
recentSpeech.MarkStarted(firstNamed);
if (firstNamed.History.Length != 2 ||
    recentSpeech.Reserve(quickCatalog, namedA, true, 4, out _) != null ||
    recentSpeech.Reserve(quickCatalog, namedB, true, 4, out _)?.History[0].Name != "player-b.wav" ||
    recentSpeech.Reserve(quickCatalog, namedA, false, 4, out var unnamedRepeat) != null || unnamedRepeat?.Name != "run-a.wav")
    throw new InvalidDataException("An adjacent unnamed copy of the same body must be blocked without suppressing a different player.");
recentSpeech.MarkEnded(5);
if (recentSpeech.Reserve(quickCatalog, secondRun, true, 6, out _) != null ||
    recentSpeech.Reserve(quickCatalog, secondRun, true, 6.01, out _)?.Clip.Name != "run-a.wav")
    throw new InvalidDataException("Mixed naming must use the same one-second boundary.");
recentSpeech.MarkStarted(initialRunLine);
if (recentSpeech.Reserve(quickCatalog, namedA, true, 7, out var namedRepeat) != null ||
    namedRepeat?.Name != "player-a.wav + run-a.wav")
    throw new InvalidDataException("The named recording must also be blocked after the same unnamed body.");
recentSpeech.MarkStarted(firstNamed);
quickCatalog.Add(CommentaryScene.RightPass, new Recording("whole-line.wav", audio, text: "佩德里，前面有空档！"));
var wholeLine = new CommentaryCue(CommentaryScene.RightPass, "different-event", 4, 0);
if (recentSpeech.Reserve(quickCatalog, wholeLine, true, 4, out var rejectedWhole)?.Clip != null ||
    rejectedWhole?.Name != "whole-line.wav")
    throw new InvalidDataException("Matching spoken words must be recognized regardless of how the sentence was recorded.");
var namedParts = new CommentaryCue(CommentaryScene.Run, "run", 3, 0,
    audioParts: new[] { "names/player/a", "run" }, requiresParts: true);
quickCatalog.Add(CommentaryScene.Run, new Recording("run-alt.wav", audio, text: "带球冲起来了！"));
var alternateUnnamed = recentSpeech.Reserve(quickCatalog, secondRun, true, 4.1, out var rejectedUnnamed);
if (alternateUnnamed?.Clip.Name != "run-alt.wav" || rejectedUnnamed?.Name != "run-a.wav")
    throw new InvalidDataException("A blocked unnamed body should select a genuinely different line.");
recentSpeech.MarkStarted(initialRunLine);
var alternateNamed = recentSpeech.Reserve(quickCatalog, namedParts, true, 4.1, out var rejectedNamed);
if (alternateNamed?.Clip.Name != "player-a.wav + run-alt.wav" || rejectedNamed?.Name != "player-a.wav + run-a.wav")
    throw new InvalidDataException("A multipart line should keep the player and use an eligible different body.");
Console.WriteLine("Short playback repetition: verified timing, alternatives, interruption, match reset and name playback.");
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
WavePcm PaddedPhrase(short amplitude, int lead = 3600, int duration = 2600, int tail = 21600)
{
    using var raw = new MemoryStream();
    using var writer = new BinaryWriter(raw);
    for (var frame = 0; frame < lead + duration + tail; frame++)
        writer.Write(frame >= lead && frame < lead + duration ? amplitude : (short)0);
    return WavePcm.Read(new MemoryStream(WavePcm.WrapMono16(raw, 24000)));
}
var nameVoice = PaddedPhrase(8000);
var actionVoice = PaddedPhrase(-8000);
var rawJoin = WavePcm.Join(new[] { nameVoice, actionVoice });
var originalNameCatalog = new RecordingCatalog(new Random(0));
const string originalNamePosition = "names/player/Attack/raw-fixture";
originalNameCatalog.Add(CommentaryScene.Shot, "original-name.wav", nameVoice, originalNamePosition, "original-name.wav");
originalNameCatalog.Add(CommentaryScene.Shot, "original-body.wav", actionVoice);
originalNameCatalog.Add(CommentaryScene.PenaltyTaken, "penalty-body.wav", actionVoice, NameVoiceLibrary.PenaltyFragment.Position);
var rawNameShot = new CommentaryCue(CommentaryScene.Shot, "fixture", 0, 0, sharedBodyNamePosition: originalNamePosition);
var rawNamePenalty = new CommentaryCue(CommentaryScene.PenaltyTaken, "fixture", 0, 0,
    audioParts: NameVoiceLibrary.BindPenalty(originalNamePosition), requiresParts: true);
var originalSeam = WavePcm.JoinSpeech(new[] { nameVoice, actionVoice });
foreach (var namedRoute in new[] { rawNameShot, rawNamePenalty })
{
    if (originalNameCatalog.Reserve(namedRoute)?.Clip.Audio.Samples.SequenceEqual(originalSeam.Samples) != true)
        throw new InvalidDataException("Named playback must preserve original pitch, speed and samples outside the seam.");
}
if (!ReferenceEquals(originalNameCatalog.Reserve(rawNameShot, allowSharedBodyName: false)?.Clip.Audio, actionVoice))
    throw new InvalidDataException("Unvoiced names must leave the original statement unchanged.");

var smoothJoin = WavePcm.JoinSpeech(new[] { nameVoice, actionVoice });
var firstWordEnd = Array.FindLastIndex(smoothJoin.Samples, sample => sample > 0.2f);
var nextWordStart = Array.FindIndex(smoothJoin.Samples, sample => sample < -0.2f);
if (smoothJoin.Samples.Length >= rawJoin.Samples.Length ||
    smoothJoin.Samples.Count(sample => sample > 0.2f) != 2600 ||
    smoothJoin.Samples.Count(sample => sample < -0.2f) != 2600 ||
    nextWordStart - firstWordEnd > 480)
    throw new InvalidDataException("A name seam must shorten the audible gap without trimming either spoken segment.");

foreach (var nameLength in new[] { 480, 2500, 29000 })
foreach (var paddingLength in new[] { 0, 240, 3600, 23000 })
{
    var actor = PaddedPhrase(8000, paddingLength, nameLength, paddingLength);
    var actionClip = PaddedPhrase(-8000, paddingLength, 6100, paddingLength);
    var speechPair = WavePcm.JoinSpeech(new[] { actor, actionClip });
    var softBoundaryFrames = speechPair.Samples.Count(sample => sample is > -0.2f and < 0.2f);
    if (speechPair.Samples.Any(sample => !float.IsFinite(sample)) || softBoundaryFrames > 1200 ||
        speechPair.Samples.Count(sample => sample >= 0.2f) < nameLength - 192 ||
        speechPair.Samples.Count(sample => sample <= -0.2f) < 6100 - 192)
        throw new InvalidDataException("The joined name and action must remain intact across short and long boundary cases.");
}

var sharedBody = new RecordingCatalog(new Random(0));
sharedBody.Add(CommentaryScene.Shot, "raw-name.wav", nameVoice, "names/player/test");
sharedBody.Add(CommentaryScene.Shot, "regular-shot.wav", DistinctAudio(22050, 4096));
var preferredTemplate = new CommentaryCue(CommentaryScene.Shot, "test", 0, 0,
    "shot/special", sharedBodyNamePosition: "names/player/test");
if (sharedBody.Select(preferredTemplate)?.Name != "regular-shot.wav")
    throw new InvalidDataException("An incompatible name must fall back to the regular body.");
sharedBody.Add(CommentaryScene.Shot, "special-shot.wav", actionVoice, "shot/special");
if (!ReferenceEquals(sharedBody.Select(CommentaryScene.Shot, "shot/special")?.Audio, actionVoice) ||
    sharedBody.Select(preferredTemplate)?.Audio.Samples.SequenceEqual(smoothJoin.Samples) != true)
    throw new InvalidDataException("The selector must use the same scene-specific audio with and without a name.");

var sustainedAction = PaddedPhrase(-8000, duration: 12000);
var neutralSpeech = WavePcm.JoinSpeech(new[] { nameVoice, sustainedAction });
foreach (var scene in new[] { CommentaryScene.Run, CommentaryScene.Shot, CommentaryScene.Goal, CommentaryScene.PenaltyTaken })
{
    const string namePosition = "names/player/voice-test";
    var sharesBody = scene != CommentaryScene.PenaltyTaken;
    var positions = sharesBody ? null : NameVoiceLibrary.BindPenalty(namePosition);
    var speechCatalog = new RecordingCatalog(new Random(0));
    speechCatalog.Add(scene, "spoken-name.wav", nameVoice, namePosition);
    speechCatalog.Add(scene, "spoken-action.wav", sustainedAction, sharesBody ? null : positions[1]);
    var played = speechCatalog.Reserve(new CommentaryCue(scene, "test", 0, 0,
        audioParts: positions, sharedBodyNamePosition: sharesBody ? namePosition : null),
        allowSharedBodyName: sharesBody).Clip.Audio;
    if (!played.Samples.SequenceEqual(neutralSpeech.Samples))
        throw new InvalidDataException("Named action deliveries must keep their original sound.");
}

var assembled = new CommentaryCue(CommentaryScene.MatchIntroduction, "fixture-names", 0, 0,
    audioParts: new[] { "fixture/home", "fixture/connector", "fixture/away" });
referenceRecordings.Add(assembled.Scene, "team-home.wav", audio, "fixture/home");
referenceRecordings.Add(assembled.Scene, "plain-intro.wav", audio);
var connectorAudio = DistinctAudio(22050, 4096);
var awayAudio = DistinctAudio(22050, 8192);
referenceRecordings.Add(assembled.Scene, "joiner.wav", connectorAudio, "fixture/connector");
if (!referenceRecordings.HasRecording(assembled) || referenceRecordings.Select(assembled)?.Name != "plain-intro.wav")
    throw new InvalidDataException("A partially available named introduction did not fall back to the complete generic line.");
referenceRecordings.Add(assembled.Scene, "wrong-format-team-away.wav", DistinctAudio(24000, 8192), "fixture/away");
if (referenceRecordings.Select(assembled)?.Name != "plain-intro.wav")
    throw new InvalidDataException("A recording with a different sample rate was included in the assembled line.");
referenceRecordings.Add(assembled.Scene, "team-away.wav", awayAudio, "fixture/away");
var joined = referenceRecordings.Select(assembled);
if (!referenceRecordings.HasRecording(assembled) || joined?.Name != "team-home.wav + joiner.wav + team-away.wav" ||
    !joined.Audio.Samples.SequenceEqual(audio.Samples.Concat(connectorAudio.Samples).Concat(awayAudio.Samples)))
    throw new InvalidDataException("The fixture name lead-in, connector and tail did not form a single complete clip.");

FixtureDisplayNames? boundFixture = null;
var partialFixture = new FixtureDisplayNames("主队", "客队", null);
var completeFixture = partialFixture with { Competition = "杯赛" };
if (FixtureDisplayNames.ReadName("<link=\"0\"><style=\"Norml\">瓦伦西亚</style></link>") != "瓦伦西亚" ||
    FixtureDisplayNames.ReadName("<color=\"#FFFFFF\"><link=\"0\"><style=\"Norml\">西甲联赛</style></link></color>") != "西甲联赛" ||
    FixtureDisplayNames.ReadName("<b> </b>") != null ||
    FixtureDisplayNames.ReadName(" FC <X> ") != "FC <X>")
    throw new InvalidDataException("Fixture names must strip UI markup before lookup and synthesis.");
if (!FixtureDisplayNames.TryMerge(ref boundFixture, partialFixture) ||
    !FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture) ||
    !FixtureDisplayNames.TryMerge(ref boundFixture, partialFixture) || boundFixture != completeFixture ||
    FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture with { Away = "其他队" }) ||
    FixtureDisplayNames.TryMerge(ref boundFixture, completeFixture with { Competition = "其他赛事" }) ||
    boundFixture != completeFixture)
    throw new InvalidDataException("A late competition name may complete the same teams only, and conflicting panels must be rejected.");

var fixtureNames = new FixtureNameAudio("fixture/home", "fixture/away", "fixture/connector");
match.Reset();
var namedLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague",
    lineupVisible: true, names: fixtureNames);
if (match.Observe(namedLineup, 0, false, referenceRecordings.HasRecording).Next is not { Scene: CommentaryScene.NamedFixtureIntroduction } fixtureCue ||
    referenceRecordings.Select(fixtureCue)?.Name != joined.Name)
    throw new InvalidDataException("The lineup did not send its named introduction to the assembled recording.");

var lateLineupCatalog = new RecordingCatalog(new Random(0));
var cachedFixture = new FixtureNameAudio("names/team/home", "names/team/away", fixtureNames.Connector);
var lateNamedLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague",
    lineupVisible: true, names: cachedFixture);
lateLineupCatalog.Add(CommentaryScene.MatchIntroduction, "plain-intro.wav", audio);
lateLineupCatalog.Add(CommentaryScene.NamedFixtureIntroduction, "intro-home.wav", audio, cachedFixture.Home);
lateLineupCatalog.Add(CommentaryScene.NamedFixtureIntroduction, "intro-connector.wav", audio, cachedFixture.Connector);
var lineupVoice = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
lineupVoice.Offer("lineup-voice", lateLineupCatalog, complete: true);
bool HasLineupAudio(CommentaryCue cue) => lineupVoice.ForCue(cue, "lineup-voice").HasRecording(cue);
var lateLineup = new MatchCommentary();
if (lateLineup.Observe(lateNamedLineup, 0, false, HasLineupAudio).Next?.Scene != CommentaryScene.MatchIntroduction ||
    lateLineup.Observe(lateNamedLineup, 1, false, HasLineupAudio).Next != null)
    throw new InvalidDataException("The plain introduction must play before both team names are available.");
var awayLine = new BaseVoiceLine(CommentaryScene.NamedFixtureIntroduction, "客队", cachedFixture.Away);
lineupVoice.PublishRecording("other-voice", awayLine, new Recording("wrong-voice-away.wav", audio));
if (lateLineup.Observe(lateNamedLineup, 2, false, HasLineupAudio).Next != null)
    throw new InvalidDataException("A team name from a different voice must not enter the lineup.");
var waitingLineup = new MatchCommentary();
if (waitingLineup.Observe(lateNamedLineup, 2, true, HasLineupAudio).Next != null)
    throw new InvalidDataException("The generic introduction must wait while a recording is already playing.");
lineupVoice.PublishRecording("lineup-voice", awayLine, new Recording("intro-away.wav", audio));
if (waitingLineup.Observe(lateNamedLineup, 3, false, HasLineupAudio).Next?.Scene != CommentaryScene.NamedFixtureIntroduction ||
    waitingLineup.Observe(lateNamedLineup, 4, false, HasLineupAudio).Next != null)
    throw new InvalidDataException("A late named introduction must replace the waiting generic introduction.");
var lateIntroduction = lateLineup.Observe(lateNamedLineup, 3, false, HasLineupAudio).Next;
if (lateIntroduction?.Scene != CommentaryScene.NamedFixtureIntroduction ||
    lineupVoice.ForCue(lateIntroduction, "lineup-voice").Select(lateIntroduction)?.Name != "intro-home.wav + intro-connector.wav + intro-away.wav" ||
    lateLineup.Observe(lateNamedLineup, 4, false, HasLineupAudio).Next != null)
    throw new InvalidDataException("Both team names must play once if their clips become available while the lineup is visible.");
var closedLineup = new MatchCommentary();
closedLineup.Observe(lateNamedLineup, 0, false, cue => cue.Scene != CommentaryScene.NamedFixtureIntroduction &&
    HasLineupAudio(cue));
var afterLineup = new MatchSnapshot(1, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>(), names: cachedFixture);
if (closedLineup.Observe(afterLineup, 3, false, HasLineupAudio).Next?.Scene ==
    CommentaryScene.NamedFixtureIntroduction)
    throw new InvalidDataException("A missing introduction must not play after leaving the lineup.");

foreach (var streaming in new[] { false, true })
{
    var protectedOpening = new MatchCommentary();
    var lineups = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(),
        lineupVisible: true, fixtureText: new FixtureDisplayNames("主队", "客队", "联赛"), liveEnabled: streaming);
    var introduction = protectedOpening.Observe(lineups, 0, false, _ => true).Next;
    if (introduction?.Scene != CommentaryScene.MatchIntroduction || (introduction.LiveLine != null) != streaming)
        throw new InvalidDataException("The opening regression must exercise both local and live introductions.");
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    var reservation = streaming ? introduction : null;
    var kickoff = new MatchSnapshot(2, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 2, "EventKickOff") }, liveEnabled: streaming);
    var skippedLineup = protectedOpening.Observe(kickoff, 0.45, true, _ => true, reservation);
    var betweenOpeningHighlights = new MatchSnapshot(3, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), liveEnabled: streaming);
    var idleDecision = protectedOpening.Observe(betweenOpeningHighlights, 0.7, true, _ => true, reservation);
    if (skippedLineup.Next != null || skippedLineup.StopCurrent || skippedLineup.FadeCurrent ||
        idleDecision.Next != null || idleDecision.StopCurrent || idleDecision.FadeCurrent)
        throw new InvalidDataException("Skipping the lineup and starting play must let the spoken introduction finish.");
    if (protectedOpening.Observe(betweenOpeningHighlights, 16, true, _ => true, reservation).Next != null ||
        protectedOpening.Observe(betweenOpeningHighlights, 17, false, _ => true).Next?.Scene != CommentaryScene.Kickoff ||
        protectedOpening.Observe(kickoff, 18, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("Kickoff must play once after the opening introduction.");

    protectedOpening.Reset();
    introduction = protectedOpening.Observe(lineups, 0, false, _ => true).Next;
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    protectedOpening.Observe(kickoff, 0.45, true, _ => true, streaming ? introduction : null);
    var earlyGoal = new MatchSnapshot(15, 1, 0, MatchMode.Highlights,
        new[] { new MatchSignal(2, 15, "EventGoalScored", team: "Home") }, liveEnabled: streaming);
    if (protectedOpening.ObserveAfterGoalDetails(earlyGoal, 0.8, true, _ => true, streaming ? introduction : null).Next?.Scene != CommentaryScene.Goal)
        throw new InvalidDataException("A confirmed goal must still take over a spoken introduction.");
    if (protectedOpening.Observe(betweenOpeningHighlights, 3, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("A goal taking over must not be followed by the stale opening kickoff.");

    protectedOpening.Reset();
    introduction = protectedOpening.Observe(lineups, 0, false, _ => true).Next;
    protectedOpening.MarkPlaybackStarted(introduction, 0);
    protectedOpening.Observe(kickoff, 0.45, true, _ => true, streaming ? introduction : null);
    var openingReplay = new MatchSnapshot(2, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>(), liveEnabled: streaming);
    if (!protectedOpening.Observe(openingReplay, 0.8, true, _ => true, streaming ? introduction : null).FadeCurrent ||
        protectedOpening.Observe(betweenOpeningHighlights, 3, false, _ => true).Next?.Scene == CommentaryScene.Kickoff)
        throw new InvalidDataException("A replay may stop an opening introduction and discard the queued kickoff.");
}

lineupVoice.ObserveMatch(14, startsAgain: false);
lineupVoice.ObserveMatch(0, startsAgain: true);
lineupVoice.ReleaseNames();
lineupVoice.ObserveMatch(14, startsAgain: false);
var otherFixture = cachedFixture with { Away = "names/team/other-away" };
var otherLineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague",
    lineupVisible: true, names: otherFixture);
lateLineup.Reset();
if (lateLineup.Observe(otherLineup, 0, false, HasLineupAudio).Next?.Scene != CommentaryScene.MatchIntroduction ||
    lateLineup.Observe(otherLineup, 1, false, HasLineupAudio).Next != null ||
    lineupVoice.ForMatch("lineup-voice").HasRecordingAt(cachedFixture.Away))
    throw new InvalidDataException("Reusing a match ID after the main menu must not reuse the old opposing team.");
lineupVoice.PublishRecording("lineup-voice", awayLine with { Text = "主队", Position = otherFixture.Home },
    new Recording("intro-home.wav", audio));
lineupVoice.PublishRecording("lineup-voice", awayLine with { Position = otherFixture.Away },
    new Recording("other-away.wav", audio));
var otherIntroduction = lateLineup.Observe(otherLineup, 2, false, HasLineupAudio).Next;
if (otherIntroduction?.Scene != CommentaryScene.NamedFixtureIntroduction ||
    lineupVoice.ForCue(otherIntroduction, "lineup-voice").Select(otherIntroduction)?.Name !=
        "intro-home.wav + intro-connector.wav + other-away.wav")
    throw new InvalidDataException("A later fixture may reuse its home team, but must introduce its own opponent.");

foreach (var side in new[] { "Home", "Away" })
{
    var scoredBy = new MatchSignal(29, 110, "EventGoalScored", team: side,
        nameAudio: new PlayerNameAudio(null, null, "names/player/scorer"));
    var confirmed = new MatchSnapshot(111, 1, 0, MatchMode.Highlights, new[] { scoredBy });
    var cue = new MatchCommentary().ObserveAfterGoalDetails(confirmed, 0, false, _ => true).Next;
    if (cue?.Scene != CommentaryScene.Goal || (cue.SharedBodyNamePosition != null) != (side == "Home"))
        throw new InvalidDataException("Only the player on the side confirmed by the score may be named as scorer.");

    var eventFirst = new MatchSnapshot(110, 0, 0, MatchMode.Highlights, new[] { scoredBy });
    var scoreAfter = new MatchSnapshot(111, 0, 1, MatchMode.Highlights, Array.Empty<MatchSignal>());
    var delayed = new MatchCommentary();
    if (delayed.Observe(eventFirst, 0, false, _ => true).Next != null)
        throw new InvalidDataException("Naming the scorer must wait for a confirmed score.");
    var delayedCue = delayed.Observe(scoreAfter, 0.25, false, _ => true).Next;
    if (delayedCue?.Scene != CommentaryScene.Goal || (delayedCue.SharedBodyNamePosition != null) != (side == "Away"))
        throw new InvalidDataException("A delayed away goal may only name a player on the side confirmed by the score.");
}

var scoringIdentity = new MatchSignal(1, 120, "EventGoalScored", team: "Home",
    nameAudio: new PlayerNameAudio(null, null, "names/player/scorer"));
var attackingGoal = new MatchSignal(2, 120, "EventCounterAttackGoal", team: "Home");
foreach (var events in new[] { new[] { scoringIdentity, attackingGoal }, new[] { attackingGoal, scoringIdentity } })
{
    var frame = new MatchSnapshot(121, 1, 0, MatchMode.Highlights, events);
    var cue = new MatchCommentary().ObserveAfterGoalDetails(frame, 0, false, _ => true).Next;
    if (cue?.Scene != CommentaryScene.CounterAttackGoal || cue.SharedBodyNamePosition != "names/player/scorer")
        throw new InvalidDataException("The explicit goal scene must retain the confirmed name from the same scoring event.");
}
var ambiguousAttack = new MatchSignal(2, 120, "EventCounterAttackGoal", team: "Home",
    nameAudio: new PlayerNameAudio(null, null, "names/player/another"));
foreach (var conflicting in new[] { ambiguousAttack, new MatchSignal(2, 120, "EventOwnGoal", team: "Home"),
    new MatchSignal(2, 120, "EventCounterAttackGoal", team: "Away") })
{
    var frame = new MatchSnapshot(121, 1, 0, MatchMode.Highlights, new[] { scoringIdentity, conflicting });
    var cue = new MatchCommentary().ObserveAfterGoalDetails(frame, 0, false, _ => true).Next;
    if (cue == null || cue.SharedBodyNamePosition != null)
        throw new InvalidDataException("Conflicting scorer identities or an own goal must use the generic goal recording.");
}
var conflictingGoalKinds = new MatchSnapshot(121, 1, 0, MatchMode.Highlights, new[]
{
    scoringIdentity, new MatchSignal(3, 120, "EventOwnGoal", team: "Home"), attackingGoal,
});
if (new MatchCommentary().ObserveAfterGoalDetails(conflictingGoalKinds, 0, false, _ => true).Next?.SharedBodyNamePosition != null)
    throw new InvalidDataException("A later explicit description must not restore naming where an own goal was signalled.");
var wrongTeamThenCorrect = new MatchSnapshot(121, 1, 0, MatchMode.Highlights, new[]
{
    scoringIdentity, new MatchSignal(3, 120, "EventCounterAttackGoal", team: "Away"), attackingGoal,
});
if (new MatchCommentary().ObserveAfterGoalDetails(wrongTeamThenCorrect, 0, false, _ => true).Next?.SharedBodyNamePosition != null)
    throw new InvalidDataException("A later matching team must not restore naming after conflicting goal teams.");

var sameNamedPlayers = new[] { new MatchPlayer(11, "Home", "小林"), new MatchPlayer(22, "Away", "小林"),
    new MatchPlayer(33, "Home", "小林") };
if (MatchPlayer.ReadSpokenName(" 张琳芃 ", "张") != "张琳芃" ||
    MatchPlayer.ReadSpokenName("Virgil van Dijk", " Van Dijk ") != "Van Dijk" ||
    MatchPlayer.ReadSpokenName("João Félix", "Félix") != "Félix" ||
    !string.IsNullOrWhiteSpace(MatchPlayer.ReadSpokenName("Kevin De Bruyne", "")) ||
    MatchPlayer.ReadSpokenName(null, "Salah") != "Salah")
    throw new InvalidDataException("Use Chinese names in full and use the game's actual shirt name for Latin-script names.");
var identified = MatchPlayer.Resolve("Home", new[] { 22, 11 }, sameNamedPlayers);
var lateBench = MatchPlayer.UpdateRoster(sameNamedPlayers, new[]
{
    new MatchPlayer(44, "Away", "后到的替补"), sameNamedPlayers[0] with { Name = "更新后的名字" },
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
    if (!NameVoiceLibrary.CanBreakScoringAttribution(conflict))
        throw new InvalidDataException($"The earlier shot cannot identify the scorer after {conflict}.");
var penaltyUse = NameVoiceLibrary.PlayerUseForEvent("EventTakePenalty", goal: false);
var kickName = penaltyUse switch
{
    PlayerNameUse.Penalty => new PlayerNameAudio("names/player/penalty", null, null),
    PlayerNameUse.Attack => new PlayerNameAudio(null, "names/player/attack", null),
    _ => default,
};
var namedPenaltyFrame = new MatchSnapshot(16000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 16000, "EventTakePenalty", team: "Home", nameAudio: kickName) });
var penaltyCatalog = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
penaltyCatalog.Add(CommentaryScene.PenaltyTaken, "penalty-statement.wav", audio, NameVoiceLibrary.PenaltyFragment.Position);
var penaltyWithoutName = new MatchCommentary().Observe(namedPenaltyFrame, 0, false, penaltyCatalog.HasRecording).Next;
penaltyCatalog.Add(CommentaryScene.PenaltyTaken, "penalty-player.wav", audio, "names/player/penalty");
var penaltyWithName = new MatchCommentary().Observe(namedPenaltyFrame, 0, false, penaltyCatalog.HasRecording).Next;
if (penaltyWithName?.Scene != CommentaryScene.PenaltyTaken ||
    penaltyWithName.AudioParts == null ||
    !penaltyWithName.AudioParts.SequenceEqual(new[] { "names/player/penalty", "named-fragments/player-penalty" }) ||
    penaltyWithoutName?.Scene != CommentaryScene.PenaltyTaken || penaltyWithoutName.AudioParts != null ||
    penaltyCatalog.Select(penaltyWithoutName)?.Name != "penalty-statement.wav" ||
    penaltyCatalog.Select(penaltyWithName)?.Name != "penalty-player.wav + penalty-statement.wav")
    throw new InvalidDataException("A regular penalty may name its known taker and must fall back when that name is unavailable.");
penaltyCatalog.Add(CommentaryScene.PenaltyTaken, "late-penalty.wav", audio, "penaltytaken/late");
var lateNamedPenalty = new MatchSnapshot(20001, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 20001, "EventTakePenalty", team: "Home", nameAudio: kickName) });
var preferredPenalty = new MatchCommentary().Observe(lateNamedPenalty, 0, false, penaltyCatalog.HasRecording).Next;
if (preferredPenalty == null || penaltyCatalog.Select(preferredPenalty)?.Name != "late-penalty.wav")
    throw new InvalidDataException("The shared penalty wording must not replace an available late-penalty recording.");

var savedNameRoot = Directory.CreateTempSubdirectory("fm-ai-name-check-");
try
{
    var localNames = new NameVoiceLibrary(savedNameRoot.FullName);
    var otherSave = new NameVoiceLibrary(savedNameRoot.FullName);
    var sharedVoice = new BaseVoiceCache(savedNameRoot.FullName, TimeSpan.Zero);
    var firstPlayer = localNames.Player(identified.Value);
    var sameName = localNames.Player(sameNamedPlayers[2]);
    var otherSavePlayer = otherSave.Player(identified.Value with { Id = 1001 });
    var notYetRecorded = localNames.Player(identified.Value with { Name = "另一球员" });
    if (firstPlayer != sameName || firstPlayer != otherSavePlayer)
        throw new InvalidDataException("Identical names must share audio across saves.");
    if (firstPlayer.Text != "小林" ||
        firstPlayer.Delivery != new VoiceDelivery(Speed: 1.10) ||
        !firstPlayer.Direction.StartsWith("只读一次球员姓名。", StringComparison.Ordinal) ||
        NameVoiceLibrary.PenaltyFragment.Scene != CommentaryScene.PenaltyTaken)
        throw new InvalidDataException("Player templates must reuse a separate name and the appropriate action fragment.");
    if (localNames.Team("同名") == localNames.Competition("同名"))
        throw new InvalidDataException("A team's delivery must be separate from a competition's delivery.");

    var matchRoster = new[] { "Home", "Away" }.SelectMany((side, team) =>
        Enumerable.Range(1, 23).Select(number => new MatchPlayer(100 * (team + 1) + number, side, $"示例-{side}-{number}")))
        .ToArray();
    var lineupBatch = localNames.PrepareRoster(matchRoster);
    var rosterNames = lineupBatch.Where(line => line.Position.StartsWith("names/player/", StringComparison.Ordinal)).ToArray();
    var allNamesReady = await localNames.Cache.PrepareAsync("roster-sample", rosterNames, (_, _) =>
        Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
    if (lineupBatch.Length != 46 || allNamesReady.Generated != 46 ||
        matchRoster.Any(player => rosterNames.Count(line => line.Text == player.Name) != 1) ||
        localNames.Cache.ReadAvailable("roster-sample", rosterNames).Count != 46)
        throw new InvalidDataException("Both full roster lists must prepare one recording per name, including players after the first eleven.");
    var fixedLines = BaseVoiceCache.LoadPackagedLines().Concat(NameVoiceLibrary.FixedFragments).ToArray();
    if (fixedLines.Length != 110 || NameVoiceLibrary.FixedFragments.Distinct().Count() != 21)
        throw new InvalidDataException("Startup must prepare 89 complete lines and 21 fixed speech fragments.");

    var calls = 0;
    var nameReady = await localNames.Cache.PrepareAsync("voice-one", new[] { firstPlayer }, (_, _) =>
    {
        calls++;
        return System.Threading.Tasks.Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000));
    });
    var reopened = new NameVoiceLibrary(savedNameRoot.FullName);
    var nextRun = reopened.Cache.ReadAvailable("voice-one", new[] { firstPlayer });
    var afterSaveSwitch = await otherSave.Cache.PrepareAsync("voice-one", new[] { otherSavePlayer }, (_, _) =>
        throw new InvalidDataException("The same spoken name and use in another save must not generate another recording."));
    if (calls != 1 || nameReady.Ready != 1 || nextRun.Count != 1 ||
        afterSaveSwitch.Ready != 1 || afterSaveSwitch.Generated != 0 ||
        reopened.Cache.ReadAvailable("voice-two", new[] { firstPlayer }).Count != 0 ||
        reopened.Cache.ReadAvailable("voice-one", new[] { notYetRecorded }).Count != 0 ||
        reopened.Cache.ReadAvailable("voice-one", new[] { firstPlayer with { Text = "改读法" } }).Count != 0 ||
        otherSave.Cache.ReadAvailable("voice-one", new[] { otherSavePlayer }).Count != 1)
        throw new InvalidDataException("Name recordings must reopen across saves only for the matching voice and pronunciation.");

    var olderLine = firstPlayer with { Text = "旧缓存", Delivery = default };
    var currentLine = olderLine with { Delivery = NameVoiceLibrary.PlayerDelivery };
    await localNames.Cache.PrepareAsync("voice-one", new[] { olderLine }, (_, _) =>
        Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 2, 0 }), 24000)));
    var reusedName = await reopened.Cache.PrepareAsync("voice-one", new[] { currentLine }, (_, _) =>
        throw new InvalidDataException("An existing default-speed recording must not trigger a new paid request."));
    if (reusedName.Ready != 1 || reusedName.Generated != 0 ||
        reopened.Cache.ReadAvailable("voice-one", new[] { currentLine }).Count != 1 ||
        reopened.Cache.ReadAvailable("voice-two", new[] { currentLine }).Count != 0)
        throw new InvalidDataException("Only the corresponding cached player name may be reused after the speed change.");

    var fragment = NameVoiceLibrary.FixtureFragments[0];
    var fragmentCache = localNames.CacheFor(fragment, sharedVoice);
    var number = CommentaryNumbers.Fragments.First();
    var team = localNames.Team("球队");
    var competition = localNames.Competition("赛事");
    var pendingNameLines = new List<BaseVoiceLine> { number, firstPlayer, fragment, team, competition };
    var introductionFragments = localNames.TakePreparationBatch(pendingNameLines, sharedVoice);
    var introductionNames = localNames.TakePreparationBatch(pendingNameLines, sharedVoice);
    var playerBatch = localNames.TakePreparationBatch(pendingNameLines, sharedVoice);
    var remainingFragments = localNames.TakePreparationBatch(pendingNameLines, sharedVoice);
    if (introductionFragments.Cache != sharedVoice || !introductionFragments.Lines.SequenceEqual(new[] { fragment }) ||
        introductionNames.Cache != localNames.Cache || !introductionNames.Lines.SequenceEqual(new[] { team, competition }) ||
        playerBatch.Cache != localNames.Cache || !playerBatch.Lines.SequenceEqual(new[] { firstPlayer }) ||
        remainingFragments.Cache != sharedVoice || !remainingFragments.Lines.SequenceEqual(new[] { number }) || pendingNameLines.Count != 0)
        throw new InvalidDataException("On cold start, introduction fragments and names must be ready before player and number batches.");
    var fragmentReady = await fragmentCache.PrepareAsync("voice-one", new[] { fragment }, (_, _) =>
        System.Threading.Tasks.Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
    if (fragmentReady.Ready != 1 || otherSave.CacheFor(fragment, sharedVoice).ReadAvailable("voice-one", new[] { fragment }).Count != 1 ||
        otherSave.CacheFor(otherSavePlayer, sharedVoice).ReadAvailable("voice-one", new[] { otherSavePlayer }).Count != 1 ||
        otherSave.CacheFor(fragment, sharedVoice).ReadAvailable("voice-two", new[] { fragment }).Count != 0)
        throw new InvalidDataException("Name phrase fragments must be shared across saves only for the same voice.");

    var currentVoice = new RecordingCatalog(new Random(0));
    currentVoice.Add(CommentaryScene.Shot, "generic-shot.wav", DistinctAudio(24000, 4096));
    var nameLock = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    nameLock.Offer("voice-one", currentVoice, complete: true);
    var liveMatch = new MatchCommentary();
    bool HasLiveRecording(CommentaryCue cue) => nameLock.ForCue(cue, "voice-one").HasRecording(cue);
    var shotWithName = new MatchSnapshot(3000, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, 3000, "EventDefaultShot", team: "Home",
            nameAudio: new PlayerNameAudio(null, firstPlayer.Position, null)),
    });
    var oldCue = liveMatch.Observe(shotWithName, 0, false, HasLiveRecording).Next;
    using var nameRun = new BaseVoiceRun(reopened.Cache, "voice-one", new[] { firstPlayer });
    await nameRun.Completion;
    if (nameRun.DrainInto(currentVoice, (line, clip) => nameLock.PublishRecording("voice-one", line, clip))?.Ready != 1)
        throw new InvalidDataException("A stored name was not added to the available voice.");
    var anotherShot = new MatchSnapshot(3400, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(2, 3400, "EventDefaultShot", team: "Home",
            nameAudio: new PlayerNameAudio(null, firstPlayer.Position, null)),
    });
    var namedCue = liveMatch.Observe(anotherShot, 8, false, HasLiveRecording).Next;
    var namedSelection = namedCue == null ? null : nameLock.ForCue(namedCue, "voice-one").Reserve(namedCue);
    if (oldCue == null || nameLock.ForCue(oldCue, "voice-one").Select(oldCue)?.Name != "generic-shot.wav" ||
        namedCue?.SharedBodyNamePosition != firstPlayer.Position || namedSelection?.History.Length != 2 ||
        namedSelection.History[0].Position != firstPlayer.Position || namedSelection.History[1].Name != "generic-shot.wav")
        throw new InvalidDataException("The next shot in the same match must use the new name without changing the old cue.");

    nameLock.ForCue(namedCue, "voice-one").MarkPlayed(namedSelection);
    nameLock.PublishRecording("voice-one", new BaseVoiceLine(CommentaryScene.Shot, "直接起脚！"),
        new Recording("fresh-shot.wav", DistinctAudio(24000, 4096)));
    var laterShot = new MatchSnapshot(3800, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(3, 3800, "EventDefaultShot", team: "Home",
            nameAudio: new PlayerNameAudio(null, firstPlayer.Position, null)),
    });
    var laterCue = liveMatch.Observe(laterShot, 16, false, HasLiveRecording).Next;
    var laterSelection = laterCue == null ? null : nameLock.ForCue(laterCue, "voice-one").Reserve(laterCue);
    if (laterSelection?.History.Length != 2 || laterSelection.History[1].Name != "fresh-shot.wav" ||
        nameLock.ForCue(namedCue, "voice-one").Reserve(namedCue)?.History.Last().Name != "generic-shot.wav")
        throw new InvalidDataException("A new shot body must enter the choice pool without changing an older named cue.");

    var optionalName = new CommentaryCue(CommentaryScene.Shot, "", 0, 0, sharedBodyNamePosition: firstPlayer.Position);
    var mismatchedRate = new RecordingCatalog(new Random(0));
    mismatchedRate.Add(CommentaryScene.Shot, "generic-shot.wav", DistinctAudio(24000, 4096));
    mismatchedRate.Add(CommentaryScene.Shot, "name-low-rate.wav", DistinctAudio(22050, 4096), firstPlayer.Position);
    var plainSelection = mismatchedRate.Reserve(optionalName);
    if (plainSelection?.History.Length != 1 || plainSelection.Clip.Name != "generic-shot.wav")
        throw new InvalidDataException("An incompatible name must leave the ordinary body playable.");
    var plainPlayback = new MatchCommentary();
    plainPlayback.MarkPlaybackStarted(optionalName, 1, plainSelection.History.Any(part =>
        part.Position.StartsWith("names/player/", StringComparison.Ordinal)));
    if (!plainPlayback.CanPlaySharedBodyName(optionalName, 2))
        throw new InvalidDataException("Plain playback after a format mismatch must not start the naming interval.");
    var nameOnly = new RecordingCatalog(new Random(0));
    nameOnly.Add(CommentaryScene.Shot, "name-only.wav", DistinctAudio(24000, 4096), firstPlayer.Position);
    if (nameOnly.HasRecording(optionalName) || nameOnly.Reserve(optionalName) != null)
        throw new InvalidDataException("A name must never play without a body.");

    var standardLine = new BaseVoiceLine(CommentaryScene.CornerAwarded, "角球！");
    var originalCatalog = nameLock.ForMatch("voice-one");
    nameLock.PublishRecording("voice-two", standardLine, new Recording("wrong-voice.wav", audio));
    if (nameLock.ForMatch("voice-two") != originalCatalog ||
        originalCatalog.Select(standardLine.Scene) != null)
        throw new InvalidDataException("Changing voice settings during a match must not mix recordings from two voices.");
    using var standardRun = new BaseVoiceRun(sharedVoice, "voice-one", new[] { standardLine },
        (_, _) => Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000)));
    await standardRun.Completion;
    standardRun.DrainInto(currentVoice, (line, clip) => nameLock.PublishRecording("voice-one", line, clip));
    var cornerFrame = new MatchSnapshot(3600, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(3, 3600, "EventRestartCorner", team: "Home") });
    var cornerCue = liveMatch.Observe(cornerFrame, 15, false, HasLiveRecording).Next;
    if (originalCatalog.Select(standardLine.Scene) != null || cornerCue?.Scene != CommentaryScene.CornerAwarded ||
        nameLock.ForCue(cornerCue, "voice-one").Select(cornerCue) == null)
        throw new InvalidDataException("A confirmed standard recording must play on the next matching event in the same match.");

    var silentOpening = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    var emptyAtOpening = silentOpening.ForMatch("voice-one");
    silentOpening.PublishRecording("voice-one", standardLine, new Recording("first-ready.wav", audio));
    if (emptyAtOpening.Count != 0 ||
        silentOpening.ForMatch("voice-one").Select(standardLine.Scene)?.Name != "first-ready.wav")
        throw new InvalidDataException("An empty opening must accept the selected voice's first available recording in the same match.");

    var restoredVoice = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    var restoredBaseline = new RecordingCatalog(new Random(0));
    restoredBaseline.Add(CommentaryScene.Shot, "restored-shot.wav", audio);
    restoredVoice.RestoreFallback(BaseVoiceCache.VoiceKey("voice-one"), restoredBaseline, complete: true);
    var queuedFallback = restoredVoice.ForMatch("voice-two");
    restoredVoice.ReadFallbackParts("voice-two", reopened.Cache, new[] { firstPlayer, notYetRecorded });
    var liveFallback = restoredVoice.ForMatch("voice-two");
    if (queuedFallback.HasRecordingAt(firstPlayer.Position) ||
        !liveFallback.HasRecordingAt(firstPlayer.Position) ||
        liveFallback.HasRecordingAt(notYetRecorded.Position) ||
        !restoredBaseline.HasRecordingAt(firstPlayer.Position))
        throw new InvalidDataException("Cached fallback names must be offered only to future cues of their own voice and name.");
    restoredVoice.ReadFallbackParts("voice-two", fragmentCache, new[] { fragment });
    if (!restoredVoice.ForMatch("voice-two").HasRecordingAt(fragment.Position))
        throw new InvalidDataException("A restored voice must also load its fixed phrase fragments.");
    restoredVoice.PublishRecording("voice-two", standardLine, new Recording("other-voice.wav", audio));
    if (restoredVoice.ForMatch("voice-two").Select(standardLine.Scene) != null)
        throw new InvalidDataException("A recording of a different voice must not leak into a restored voice.");
    restoredVoice.PublishRecording("voice-one", standardLine, new Recording("restored-matching.wav", audio));
    if (restoredVoice.ForMatch("voice-two").Select(standardLine.Scene)?.Name != "restored-matching.wav")
        throw new InvalidDataException("A matching recording must be accepted by the restored voice used for the match.");
    var replacement = new RecordingCatalog(new Random(0));
    replacement.Add(CommentaryScene.Shot, "replacement-shot.wav", audio);
    restoredVoice.Offer("voice-two", replacement, complete: true);
    restoredVoice.ResetMatch();
    restoredVoice.ReadFallbackParts("voice-two", reopened.Cache, new[] { firstPlayer });
    if (restoredVoice.ForMatch("voice-two").HasRecordingAt(firstPlayer.Position))
        throw new InvalidDataException("A ready replacement voice must not inherit names from its predecessor.");

}

finally
{
    savedNameRoot.Delete(recursive: true);
}

var limitedNameRoot = Directory.CreateTempSubdirectory("fm-ai-name-limit-");
try
{
    var names = new NameVoiceLibrary(limitedNameRoot.FullName);
    var first = names.Team("刚播过");
    var obsolete = names.Competition("很久没用");
    var protectedLine = names.Team("本场球队");
    var nextLine = names.Team("下一场球队");
    var bytes = WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000);
    Task<byte[]> SynthesizeName(BaseVoiceLine _, CancellationToken __) => Task.FromResult(bytes);
    names.Cache.SetNameCapacity(bytes.LongLength);
    await names.Cache.PrepareAsync("voice-old", new[] { first }, SynthesizeName);
    var voiceAtCapacity = new MatchVoiceLock(new RecordingCatalog(new Random(0)));
    var former = new RecordingCatalog(new Random(0));
    var selected = new RecordingCatalog(new Random(0));
    former.Add(CommentaryScene.Shot, "old.wav", audio);
    selected.Add(CommentaryScene.Shot, "selected.wav", audio);
    voiceAtCapacity.RestoreFallback(BaseVoiceCache.VoiceKey("voice-old"), former, complete: true);
    voiceAtCapacity.Offer("voice-selected", selected, complete: true);
    voiceAtCapacity.ReadFallbackParts("voice-selected", names.Cache, new[] { first });
    var currentName = await names.Cache.PrepareAsync("voice-selected", new[] { first }, SynthesizeName);
    if (currentName.Ready != 1 || names.Cache.ReadAvailable("voice-old", new[] { first }).Count != 0)
        throw new InvalidDataException("An unused fallback name must remain evictable when the selected voice is ready.");
    names.Cache.SetNameCapacity(bytes.LongLength * 3);
    await names.Cache.PrepareAsync("voice-a", new[] { first, protectedLine }, SynthesizeName);
    await names.Cache.PrepareAsync("voice-b", new[] { obsolete }, SynthesizeName);
    string NameFile(BaseVoiceLine line, string voice)
    {
        string result = null;
        names.Cache.ReadAvailable(voice, new[] { line }, (_, recording) => result = recording.NamePath);
        return result;
    }
    File.SetLastWriteTimeUtc(NameFile(first, "voice-a"), DateTime.UtcNow.AddDays(-3));
    File.SetLastWriteTimeUtc(NameFile(protectedLine, "voice-a"), DateTime.UtcNow.AddDays(-2));
    File.SetLastWriteTimeUtc(NameFile(obsolete, "voice-b"), DateTime.UtcNow.AddDays(-1));
    var played = names.Cache.ReadAvailable("voice-a", new[] { first })
        .Reserve(new CommentaryCue(first.Scene, "", 0, 0, first.Position));
    BaseVoiceCache.MarkNamePlayed(played.History.Single().NamePath);
    names.Cache.ProtectName("voice-a", protectedLine);
    var invalid = await names.Cache.PrepareAsync("voice-a", new[] { nextLine }, (_, _) => Task.FromResult(Array.Empty<byte>()));
    if (invalid.Failure != VoiceServiceFailure.InvalidAudio || NameFile(obsolete, "voice-b") == null)
        throw new InvalidDataException("Failed synthesis must keep existing name recordings.");
    var replaced = await names.Cache.PrepareAsync("voice-a", new[] { nextLine }, SynthesizeName);
    if (replaced.Ready != 1 || NameFile(obsolete, "voice-b") != null || NameFile(first, "voice-a") == null ||
        NameFile(protectedLine, "voice-a") == null || NameFile(nextLine, "voice-a") == null)
        throw new InvalidDataException("At capacity the oldest unused clip should leave before played or protected clips.");
    names.Cache.ProtectName("voice-a", first);
    names.Cache.ProtectName("voice-a", nextLine);
    var over = await names.Cache.PrepareAsync("voice-b", new[] { obsolete }, SynthesizeName);
    if (over.Failure != VoiceServiceFailure.Storage || NameFile(obsolete, "voice-b") != null ||
        limitedNameRoot.EnumerateFiles("*.wav", SearchOption.AllDirectories).Sum(file => file.Length) != bytes.LongLength * 3)
        throw new InvalidDataException("At capacity with three protected files the cache must decline to grow.");
    names.Cache.ReleaseNames();
    if (OperatingSystem.IsWindows())
    {
        var oldestPath = NameFile(protectedLine, "voice-a");
        var secondOldestPath = NameFile(first, "voice-a");
        File.SetLastWriteTimeUtc(secondOldestPath, DateTime.UtcNow.AddDays(-1));
        names.Cache.SetNameCapacity(bytes.LongLength * 2);
        using var busy = new FileStream(secondOldestPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var failedEviction = await names.Cache.PrepareAsync("voice-b", new[] { obsolete }, SynthesizeName);
        if (failedEviction.Failure != VoiceServiceFailure.Storage || !File.Exists(oldestPath) ||
            !File.Exists(secondOldestPath) || NameFile(obsolete, "voice-b") != null)
            throw new InvalidDataException("An occupied file must roll back earlier changes when a multi-file eviction fails.");
        names.Cache.SetNameCapacity(bytes.LongLength * 3);
    }
    var recovered = await names.Cache.PrepareAsync("voice-b", new[] { obsolete }, SynthesizeName);
    if (recovered.Ready != 1 || NameFile(protectedLine, "voice-a") != null)
        throw new InvalidDataException("The previous match's files should be eligible for removal after release.");
    var kept = NameFile(first, "voice-a");
    var staged = kept + ".recovery.evicted";
    File.WriteAllBytes(staged, bytes);
    File.SetAttributes(kept, File.GetAttributes(kept) | FileAttributes.ReadOnly);
    names.Cache.ProtectName("voice-a", nextLine);
    names.Cache.ProtectName("voice-b", obsolete);
    var leftover = await names.Cache.PrepareAsync("voice-a", new[] { protectedLine }, SynthesizeName);
    File.SetAttributes(kept, File.GetAttributes(kept) & ~FileAttributes.ReadOnly);
    if (leftover.Failure != VoiceServiceFailure.Storage || !File.Exists(staged) || NameFile(protectedLine, "voice-a") != null)
        throw new InvalidDataException("Leftover staged files must count against the limit, and read-only audio must be left in place.");
}
finally
{
    limitedNameRoot.Delete(recursive: true);
}

referenceRecordings.Add(CommentaryScene.NamedFixtureIntroduction, "welcome.wav", audio, "named-fragments/intro-welcome");
referenceRecordings.Add(CommentaryScene.NamedFixtureIntroduction, "competition.wav", audio, "fixture/competition");
referenceRecordings.Add(CommentaryScene.NamedFixtureIntroduction, "fixture-prefix.wav", audio, "named-fragments/intro-fixture");
var competitionNames = fixtureNames with { Competition = "fixture/competition" };
foreach (var (fixture, expected) in new[]
{
    (competitionNames, "welcome.wav + competition.wav + fixture-prefix.wav + team-home.wav + joiner.wav + team-away.wav"),
    (competitionNames with { Home = "fixture/away", Away = "fixture/home" },
        "welcome.wav + competition.wav + fixture-prefix.wav + team-away.wav + joiner.wav + team-home.wav"),
    (competitionNames with { Competition = "fixture/missing-competition" }, joined.Name),
})
{
    match.Reset();
    var lineup = new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), "PremierLeague", lineupVisible: true, names: fixture);
    var introduction = match.Observe(lineup, 0, false, referenceRecordings.HasRecording).Next;
    if (introduction?.Scene != CommentaryScene.NamedFixtureIntroduction || referenceRecordings.Select(introduction)?.Name != expected)
        throw new InvalidDataException($"The ready named lineup must play first. Expected {expected}.");
    if (match.Observe(lineup, 1, false, referenceRecordings.HasRecording).Next?.Scene is
        CommentaryScene.MatchIntroduction or CommentaryScene.NamedFixtureIntroduction)
        throw new InvalidDataException("A ready named introduction must replace the generic welcome and must not play twice.");
}

referenceRecordings.Add(CommentaryScene.Run, "carrier.wav", audio, "players/carrier");
referenceRecordings.Add(CommentaryScene.Shot, "shooter.wav", audio, "players/shooter");
referenceRecordings.Add(CommentaryScene.Run, "run-body.wav", audio);
referenceRecordings.Add(CommentaryScene.WaitOnBall, "wait-body.wav", audio);
referenceRecordings.Add(CommentaryScene.Shot, "shot-body.wav", audio);
match.Reset();
var waiting = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventWait", nameAudio: new PlayerNameAudio("players/carrier", null, null)) });
var waitingCue = match.Observe(waiting, 0, false, referenceRecordings.HasRecording).Next;
if (NameVoiceLibrary.PlayerUseForEvent("EventWait", goal: false) != null ||
    waitingCue?.Scene != CommentaryScene.WaitOnBall || referenceRecordings.Select(waitingCue)?.Name != "wait-body.wav")
    throw new InvalidDataException("Waiting on the ball should use plain commentary even if a name is known.");
referenceRecordings.Add(CommentaryScene.ForwardPass, "pass-body.wav", audio);
var plainPass = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 1000, "EventPassShortForward", team: "Home",
        nameAudio: new PlayerNameAudio("players/carrier", null, null)),
});
var plainPassMatch = new MatchCommentary();
var plainPassCue = plainPassMatch.Observe(plainPass, 0, false, referenceRecordings.HasRecording).Next ??
    plainPassMatch.Observe(plainPass, 0.5, false, referenceRecordings.HasRecording).Next;
if (NameVoiceLibrary.PlayerUseForEvent("EventPassShortForward", goal: false) != null ||
    plainPassCue?.Scene != CommentaryScene.ForwardPass || referenceRecordings.Select(plainPassCue)?.Name != "pass-body.wav")
    throw new InvalidDataException("Routine passing must remain plain commentary even if a name is known.");

var interceptEvent = NameVoiceLibrary.InterceptionEvent;
if (NameVoiceLibrary.PlayerUseForEvent(interceptEvent, goal: false) != PlayerNameUse.Possession ||
    MatchPlayer.Resolve("Home", new[] { 11 }, sameNamedPlayers, requireSingleParticipant: true)?.Id != 11 ||
    MatchPlayer.Resolve("Home", new[] { 22 }, sameNamedPlayers, requireSingleParticipant: true) != null ||
    MatchPlayer.Resolve("Home", new[] { 11, 22 }, sameNamedPlayers, requireSingleParticipant: true) != null)
    throw new InvalidDataException("An interception must name a single identified participant on the event side.");
var interceptCatalog = new RecordingCatalog(new Random(0), shareStarterRecordings: true);
interceptCatalog.Add(CommentaryScene.Run, "interceptor.wav", audio, "players/interceptor");
interceptCatalog.Add(CommentaryScene.PassInterceptedSequence, "passive-interception.wav", audio);
interceptCatalog.Add(CommentaryScene.ForwardPass, "pass-body.wav", audio);
Recording ReadInterception(int clock, string name)
{
    var play = new MatchCommentary();
    play.Observe(plainPass, 0, false, interceptCatalog.HasRecording);
    var frame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(2, clock, interceptEvent, team: "Home", nameAudio: new PlayerNameAudio(name, null, null)),
    });
    var cue = play.Observe(frame, 1, false, interceptCatalog.HasRecording).Next;
    return cue == null ? null : interceptCatalog.Select(cue);
}
if (ReadInterception(1010, "players/interceptor")?.Name != "passive-interception.wav")
    throw new InvalidDataException("A passive interception line must not be used to name the interceptor.");
interceptCatalog.Add(CommentaryScene.Interception, "active-interception.wav", audio);
if (ReadInterception(1010, "players/interceptor")?.Name != "interceptor.wav + active-interception.wav" ||
    ReadInterception(1010, null)?.Name != "active-interception.wav" ||
    ReadInterception(1011, "players/interceptor")?.Name != "interceptor.wav + active-interception.wav")
    throw new InvalidDataException("Named and anonymous interceptions must be able to reuse the same active wording.");

match.Reset();
var carrier = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventRunPastOpponent", nameAudio: new PlayerNameAudio("players/carrier", null, null)) });
var shooting = new MatchSnapshot(1001, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(2, 1001, "EventDefaultShot", nameAudio: new PlayerNameAudio(null, "players/shooter", null)) });
var carrierCue = match.Observe(carrier, 0, false, referenceRecordings.HasRecording).Next;
if (carrierCue == null || referenceRecordings.Select(carrierCue)?.Name != "carrier.wav + run-body.wav")
    throw new InvalidDataException("A running name must use the actual action.");
match.MarkPlaybackStarted(carrierCue, 0, namedPlayer: true);
var immediateGoal = new CommentaryCue(CommentaryScene.Goal, "test", 1, 1, sharedBodyNamePosition: "players/scorer");
if (!match.CanPlaySharedBodyName(immediateGoal, 1))
    throw new InvalidDataException("A confirmed goal can name its scorer during the normal interval.");
var quickShot = match.Observe(shooting, 4.99, false, referenceRecordings.HasRecording).Next;
if (quickShot == null || referenceRecordings.Reserve(quickShot, match.CanPlaySharedBodyName(quickShot, 4.99))?.Clip.Name != "shot-body.wav")
    throw new InvalidDataException("A name actually heard on the field starts the five-second interval.");
var nextShot = new MatchSnapshot(1200, 0, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(3, 1200, "EventDefaultShot", nameAudio: new PlayerNameAudio(null, "players/shooter", null)),
});
var nextShotCue = match.Observe(nextShot, 5, false, referenceRecordings.HasRecording).Next;
if (nextShotCue == null || referenceRecordings.Reserve(nextShotCue, match.CanPlaySharedBodyName(nextShotCue, 5))?.Clip.Name !=
    "shooter.wav + shot-body.wav")
    throw new InvalidDataException("The next shot in the same match should allow a name at the five-second boundary.");
match.Reset();
match.Observe(carrier, 0, false, referenceRecordings.HasRecording);
match.MarkPlaybackFailed(stillPlaying: false);
var shotAfterSkippedName = match.Observe(shooting, 1, false, referenceRecordings.HasRecording).Next;
if (shotAfterSkippedName == null ||
    referenceRecordings.Reserve(shotAfterSkippedName, match.CanPlaySharedBodyName(shotAfterSkippedName, 1))?.Clip.Name !=
        "shooter.wav + shot-body.wav")
    throw new InvalidDataException("An aborted named cue must not consume the next player's naming interval.");
referenceRecordings.Add(CommentaryScene.RunAtPace, "pace-body.wav", audio);
referenceRecordings.Add(CommentaryScene.Dribble, "dribble-body.wav", audio);
foreach (var (code, scene, body) in new[]
{
    ("EventRunPastOpponentWithPace", CommentaryScene.RunAtPace, "pace-body.wav"),
    ("EventCreateSpaceWithSkillMove", CommentaryScene.Dribble, "dribble-body.wav"),
    ("EventPlayBallAheadAndRunOntoWithSkillMoveBasic", CommentaryScene.Dribble, "dribble-body.wav"),
})
{
    var use = NameVoiceLibrary.PlayerUseForEvent(code, goal: false);
    var move = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, 1000, code, nameAudio: new PlayerNameAudio("players/carrier", null, null)),
    });
    var moveCue = new MatchCommentary().Observe(move, 0, false, referenceRecordings.HasRecording).Next;
    if (use != PlayerNameUse.Possession || moveCue?.Scene != scene ||
        referenceRecordings.Select(moveCue)?.Name != "carrier.wav + " + body)
        throw new InvalidDataException($"The named action {code} must play its own body.");
}
match.Reset();
var shootingCue = match.Observe(shooting, 5, false, referenceRecordings.HasRecording).Next;
if (shootingCue == null || referenceRecordings.Select(shootingCue)?.Name != "shooter.wav + shot-body.wav")
    throw new InvalidDataException("A named shot did not choose the attack name recording.");
referenceRecordings.Add(CommentaryScene.VolleyShot, "volley-body.wav", audio);
referenceRecordings.Add(CommentaryScene.LongRangeShot, "long-shot-body.wav", audio);
foreach (var (code, scene, body) in new[]
{
    ("EventShotLowDrive", CommentaryScene.Shot, "shot-body.wav"),
    ("EventShotBanana", CommentaryScene.Shot, "shot-body.wav"),
    ("EventShotVolley", CommentaryScene.VolleyShot, "volley-body.wav"),
    ("EventShotFromDistanceBanana", CommentaryScene.LongRangeShot, "long-shot-body.wav"),
    ("EventShotFromDistanceHope", CommentaryScene.LongRangeShot, "long-shot-body.wav"),
})
{
    var frame = new MatchSnapshot(14000, 0, 0, MatchMode.Highlights, new[]
    {
        new MatchSignal(1, 14000, code, team: "Home", nameAudio: new PlayerNameAudio(null, "players/shooter", null)),
    });
    var namedShot = new MatchCommentary().Observe(frame, 0, false, referenceRecordings.HasRecording).Next;
    if (NameVoiceLibrary.PlayerUseForEvent(code, goal: false) != PlayerNameUse.Attack ||
        namedShot?.Scene != scene || referenceRecordings.Select(namedShot)?.Name != "shooter.wav + " + body)
        throw new InvalidDataException($"The shot action {code} must have its own named playback route.");
}
match.Reset();
var missingCarrier = new MatchSnapshot(1000, 0, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 1000, "EventRunPastOpponent", nameAudio: new PlayerNameAudio("players/missing", null, null)) });
var fallbackCarrierCue = match.Observe(missingCarrier, 0, false, referenceRecordings.HasRecording).Next;
var recoveryShootingCue = match.Observe(shooting, 1, false, referenceRecordings.HasRecording).Next;
if (fallbackCarrierCue == null || referenceRecordings.Select(fallbackCarrierCue)?.Name != "run-body.wav" ||
    recoveryShootingCue == null || referenceRecordings.Select(recoveryShootingCue)?.Name != "shooter.wav + shot-body.wav")
    throw new InvalidDataException("A missing name suppressed a later available name instead of playing the generic fallback.");

referenceRecordings.Add(CommentaryScene.Goal, "scorer.wav", audio, "players/scorer");
referenceRecordings.Add(CommentaryScene.Goal, "goal-body.wav", audio);
referenceRecordings.Add(CommentaryScene.ShotGoalSequence, "shot-goal-body.wav", audio);
referenceRecordings.Add(CommentaryScene.NamedScoreline, "takes-the-lead.wav", audio, "scorelines/lead/score_1_0");
match.Reset();
var namedGoal = new MatchSnapshot(9000, 1, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 9000, "EventGoalScored", team: "Home", nameAudio: new PlayerNameAudio(null, null, "players/scorer")) },
    "PremierLeague", names: fixtureNames);
var scorerCue = match.ObserveAfterGoalDetails(namedGoal, 0, false, referenceRecordings.HasRecording).Next;
if (scorerCue == null || referenceRecordings.Select(scorerCue)?.Name != "scorer.wav + goal-body.wav")
    throw new InvalidDataException("A confirmed goal did not play its complete named reaction.");
var headedGoal = new MatchSnapshot(9202, 1, 0, MatchMode.Highlights, new[]
{
    new MatchSignal(1, 9200, "EventShotFromAngleHeader", team: "Home"),
    new MatchSignal(2, 9202, "EventGoalScored", team: "Home", nameAudio: new PlayerNameAudio(null, null, "players/scorer")),
});
var headedGoalCue = new MatchCommentary().ObserveAfterGoalDetails(headedGoal, 0, false, referenceRecordings.HasRecording).Next;
if (headedGoalCue?.Scene != CommentaryScene.ShotGoalSequence ||
    referenceRecordings.Select(headedGoalCue)?.Name != "scorer.wav + shot-goal-body.wav")
    throw new InvalidDataException("A headed goal must retain its normal scene-specific body after adding the scorer.");
var scorelineCue = match.Observe(namedGoal, 6, false, referenceRecordings.HasRecording).Next;
if (scorelineCue?.Scene != CommentaryScene.NamedScoreline ||
    referenceRecordings.Select(scorelineCue)?.Name != "team-home.wav + takes-the-lead.wav")
    throw new InvalidDataException("The confirmed Premier League goal did not resolve the scoring team and scoreline tail.");

referenceRecordings.Add(CommentaryScene.NamedScoreline, "leads-with.wav", audio, "named-fragments/score-lead-prefix");
referenceRecordings.Add(CommentaryScene.NamedScoreline, "versus.wav", audio, "named-fragments/score-connector");
referenceRecordings.Add(CommentaryScene.NamedScoreline, "ahead.wav", audio, "named-fragments/score-lead-end");
referenceRecordings.Add(CommentaryScene.NamedScoreline, "zero.wav", audio, "named-fragments/number/0");
referenceRecordings.Add(CommentaryScene.NamedScoreline, "two.wav", audio, "named-fragments/number/2");
match.Reset();
match.Observe(new MatchSnapshot(8950, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false, referenceRecordings.HasRecording);
var secondGoal = new MatchSnapshot(9000, 2, 0, MatchMode.Highlights,
    new[] { new MatchSignal(1, 9000, "EventGoalScored", team: "Home", nameAudio: new PlayerNameAudio(null, null, "players/scorer")) },
    "PremierLeague", names: fixtureNames);
match.ObserveAfterGoalDetails(secondGoal, 1, false, referenceRecordings.HasRecording);
var composedScore = match.Observe(secondGoal, 7, false, referenceRecordings.HasRecording).Next;
if (composedScore?.Scene != CommentaryScene.NamedScoreline ||
    referenceRecordings.Select(composedScore)?.Name != "team-home.wav + leads-with.wav + two.wav + versus.wav + zero.wav + ahead.wav")
    throw new InvalidDataException("The goal score did not use independent number fragments when the exact line was absent.");

var partialScoreRecordings = new RecordingCatalog(new Random(0));
partialScoreRecordings.Add(CommentaryScene.NamedScoreline, "team-home.wav", audio, fixtureNames.Home);
partialScoreRecordings.Add(CommentaryScene.NamedScoreline, "two.wav", audio, "named-fragments/number/2");
partialScoreRecordings.Add(CommentaryScene.FirstHalfTwoGoalLead, "generic-lead.wav", audio);
match.Reset();
match.Observe(new MatchSnapshot(8950, 1, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), 0, false,
    partialScoreRecordings.HasRecording);
match.ObserveAfterGoalDetails(secondGoal, 1, false, partialScoreRecordings.HasRecording);
var unnumberedScore = match.Observe(secondGoal, 7, false, partialScoreRecordings.HasRecording).Next;
if (unnumberedScore?.Scene != CommentaryScene.FirstHalfTwoGoalLead ||
    partialScoreRecordings.Select(unnumberedScore)?.Name != "generic-lead.wav" ||
    match.Observe(secondGoal, 8, false, partialScoreRecordings.HasRecording).Next != null)
    throw new InvalidDataException("A missing score fragment must leave the normal score reaction available without playing a partial score.");

referenceRecordings.Add(CommentaryScene.CornerAwarded, "corner-tail.wav", audio, "gameplay-team-tails/corner");
var namedCorner = new MatchCommentary(nameRandom: new Random(0));
var namedCorners = 0;
for (var attempt = 0; attempt < 30; attempt++)
{
    namedCorner.Reset();
    var corner = new MatchSnapshot(5000, 0, 0, MatchMode.Highlights,
        new[] { new MatchSignal(1, 5000, "EventRestartCorner", team: "Away") }, "PremierLeague", names: fixtureNames);
    var cornerCue = namedCorner.Observe(corner, attempt, false, referenceRecordings.HasRecording).Next;
    if (cornerCue == null)
        continue;
    if (referenceRecordings.Select(cornerCue)?.Name != "team-away.wav + corner-tail.wav")
        throw new InvalidDataException("A named corner selected the wrong team or tail.");
    namedCorners++;
}
if (namedCorners == 0 || namedCorners == 30)
    throw new InvalidDataException("Named corners were never offered or bypassed their sampling rule.");

WavePcm DistinctAudio(int rate, short firstSample)
{
    using var stream = new MemoryStream(wav.ToArray());
    using var writer = new BinaryWriter(stream);
    stream.Position = 34;
    writer.Write(rate);
    writer.Write(rate * sizeof(short));
    stream.Position = stream.Length - 2 * sizeof(short);
    writer.Write(firstSample);
    stream.Position = 0;
    return WavePcm.Read(stream);
}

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
match.ObserveAfterGoalDetails(leadLate, 1, false, referenceRecordings.HasRecording);
var lateCommentary = match.Observe(leadLate, 7, false, referenceRecordings.HasRecording).Next;
if (lateCommentary?.Scene != CommentaryScene.GoAheadGoal ||
    referenceRecordings.Select(lateCommentary.Scene, lateCommentary.AudioPosition)?.Name != "take-lead-late.wav")
    throw new InvalidDataException("The late score context did not find the specific decoded recording.");
match.Reset();
var signoffOnly = match.Observe(europeanClosing, 0, false, referenceRecordings.HasRecording).Next;
if (signoffOnly?.Scene != CommentaryScene.FullTimeChampionsLeagueSignoff ||
    referenceRecordings.Select(signoffOnly.Scene, signoffOnly.AudioPosition)?.Name != "champions-league-signoff.wav")
    throw new InvalidDataException("Missing result audio prevented the independently available closing recording.");
Console.WriteLine("Playback routing: verified game input through matching decoded audio for crosses, lead context and closing.");

var loggingDirectory = Directory.CreateTempSubdirectory("fm-ai-log-check-");
var logPath = Path.Combine(loggingDirectory.FullName, "probe.log");
try
{
    var logWarnings = new List<string>();
    var blockedLog = new PlaybackLog(loggingDirectory.FullName, logWarnings.Add);
    blockedLog.Write("插件已加载");
    blockedLog.Write("已开播");
    if (logWarnings.Count != 1)
        throw new InvalidDataException("An unavailable playback log should report one warning without interrupting playback.");
    var workingLog = new PlaybackLog(logPath, logWarnings.Add);
    workingLog.Write("插件已加载，第一次");
    workingLog.Write("已开播");
    workingLog.Write("相邻同句已拦截");
    var reopenedLog = new PlaybackLog(logPath, logWarnings.Add);
    reopenedLog.Write("插件已加载，第二次");
    reopenedLog.Write("已开播");
    var expectedLog = new[] { "插件已加载，第一次", "已开播", "相邻同句已拦截", "插件已加载，第二次", "已开播" };
    if (!File.ReadAllLines(logPath).SequenceEqual(expectedLog) || logWarnings.Count != 1)
        throw new InvalidDataException("The shared log must preserve playback and blocked repeats across sessions.");

    var oldLines = new[] { new string('旧', 45), "已开播：球员名", "相邻同句已拦截：跳过" };
    var cappedBytes = System.Text.Encoding.UTF8.GetByteCount(string.Join(Environment.NewLine, oldLines) + Environment.NewLine);
    File.Delete(logPath);
    var cappedLog = new PlaybackLog(logPath, logWarnings.Add, cappedBytes);
    foreach (var line in oldLines)
        cappedLog.Write(line);
    if (!File.ReadAllLines(logPath).SequenceEqual(oldLines))
        throw new InvalidDataException("A full log should retain all entries until the next write would exceed the limit.");
    new PlaybackLog(logPath, logWarnings.Add, cappedBytes).Write("插件已加载，另一次");
    var recentLines = new[] { oldLines[1], oldLines[2], "插件已加载，另一次" };
    if (new FileInfo(logPath).Length > cappedBytes ||
        !File.ReadAllLines(logPath).SequenceEqual(recentLines) || logWarnings.Count != 1)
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
if (clubWorldCupCue == null || sharedNumberRecordings.Reserve(clubWorldCupCue)?.Clip.Name != "club-world-cup.wav")
    throw new InvalidDataException("The Club World Cup introduction did not reach its own recording pool.");
Console.WriteLine("Shared reference number: verified independent recording selection for passing down the line and the Club World Cup introduction.");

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
        CommentaryCue liveReservation = null, Predicate<CommentaryCue> canReplaceHighlight = null)
    {
        var decision = match.Observe(frame, now, playing, hasRecording, liveReservation, canReplaceHighlight);
        return decision.Next == null && match.WaitingForGoalDetails(now)
            ? match.Observe(frame, now + 0.05, playing, hasRecording, liveReservation, canReplaceHighlight)
            : decision;
    }
}
