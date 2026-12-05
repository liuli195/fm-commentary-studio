using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record BackgroundSubject(string Kind, string Name, string Hint, string Question, string Born = null, long GameId = 0, string Context = null)
{
    // The tournament/opponent can help identify a club on the web; neither changes what a club history is about.
    internal string Key => Context == null ? JsonSerializer.Serialize(new { Kind, Name, Question, Born, GameId }) :
        JsonSerializer.Serialize(new { Kind, Name, Question, Born, GameId, Context });
    internal bool SelectsPlayers => Question == "本场焦点球员";
    internal bool IsFormerClub => Kind == "球员" && Question == "是否曾效力对手";
    internal string FormerClubStatement => $"这名球员曾经效力于{Hint}。";
    internal const int NewsWindowDays = 30;
    internal bool IsNews => Question == "近期新闻";
}
internal sealed record BackgroundFact(BackgroundSubject Subject, string EventDate, string Text, string SourceTitle, string Url, DateTime CheckedUtc)
{
    public bool VerifiedFormerClub { get; init; }
    internal string EvidenceKey => (Subject.Kind + "/" + Subject.Name + "/" + Subject.Born + "/" + Subject.GameId) +
        "/" + EventDate + "/" + SpokenLine.TextKey(Text);
    internal string[] EquivalentKeys { get; init; } = Array.Empty<string>();
    internal string TraceId => BaseVoiceCache.VoiceKey(EvidenceKey)[..12];
    internal bool Applies(BackgroundSubject subject, string date) => subject != null && Subject?.Key == subject.Key && BackgroundScope.ValidDate(date) &&
        BackgroundScope.ValidDate(EventDate) && string.CompareOrdinal(EventDate, date) <= 0 &&
        (!subject.IsNews || (DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) -
            DateTime.ParseExact(EventDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days <= BackgroundSubject.NewsWindowDays) &&
        (!subject.IsFormerClub || VerifiedFormerClub && !string.IsNullOrWhiteSpace(subject.Hint) && Subject.Hint == subject.Hint &&
            Text == subject.FormerClubStatement && BackgroundScope.ValidDate(subject.Born) && string.CompareOrdinal(EventDate, subject.Born) >= 0) &&
        CheckedUtc != default && CheckedUtc <= DateTime.UtcNow.AddMinutes(1) && string.CompareOrdinal(EventDate, CheckedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) <= 0 &&
        !string.IsNullOrWhiteSpace(Text) && Text.Length <= 300 && !string.IsNullOrWhiteSpace(SourceTitle) &&
        SourceTitle.Length <= 300 && Url?.Length <= 2000 && Uri.TryCreate(Url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && !uri.IsLoopback;
}
internal sealed record MatchBackgroundMaterials(SavedMatchFact[] Saved, BackgroundFact[] Reality)
{
    internal IEnumerable<string> Selected { get; init; }
    internal string Render(int limit)
    {
        const string header = "\n可选背景：";
        var result = new System.Text.StringBuilder();
        var used = header.Length;
        var candidates = Selected ?? Saved.Select(s => $"截至{s.存档日期}，{s.球员}曾为{s.效力过的球队}在联赛出场{s.该条历史记录的联赛出场数}次。")
            .Concat(Reality.Select(f => f.Text));
        foreach (var entry in candidates.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            var length = entry.EnumerateRunes().Count();
            if (length + 1 > limit - used) continue;
            if (result.Length == 0) result.Append(header);
            result.Append('\n').Append(entry);
            used += length + 1;
        }
        return result.ToString();
    }
}

internal sealed record BackgroundScope(string Date, BackgroundSubject[] Subjects)
{
    internal Guid? UsageMatchId { get; init; }
    internal string Career { get; init; }
    private SaveFileVersion SavedVersion { get; init; }
    private SaveHistorySession SaveSession { get; init; }
    internal string SavedVersionKey => SavedVersion?.Key;
    internal string ExactMatchKey => SavedVersionKey == null || SavedVersionKey == Career ? MatchKey : (this with { Career = SavedVersionKey }).MatchKey;
    internal long SaveRevision => SavedVersion?.Written.Ticks ?? 0;
    internal bool SaveStillCurrent => SavedVersion == null || SaveSession?.CurrentFile == SavedVersion;
    internal BackgroundScope ForCareer(SaveFileVersion file, string session, LeagueFixture? identity, SaveHistorySession saveSession = null)
    {
        if (file != null)
        {
            var origin = saveSession?.CareerVersion ?? file;
            return this with { SavedVersion = file, SaveSession = saveSession,
                Career = origin.Key, FixtureId = identity?.MatchId };
        }
        return this with { FixtureId = identity?.MatchId, Career = session, PublicOnly = true,
            SavedVersion = null, Saved = null, SavedFacts = Array.Empty<SavedMatchFact>() };
    }
    internal bool WaitingForSave { get; init; }
    internal long? FixtureId { get; init; }
    private bool PublicOnly { get; init; }
    internal BackgroundSubject[] KnownPeople { get; init; } = Array.Empty<BackgroundSubject>();
    internal string MatchKey => FixtureId > 0 ? JsonSerializer.Serialize(new { Career, FixtureId }) : JsonSerializer.Serialize(new { Career, Date, FixtureId, Teams = Subjects.Where(s => s.Kind == "球队")
        .Select(s => s.Key).Take(2).ToArray(), Competition = Subjects.FirstOrDefault(s => s.Kind == "赛事")?.Key });
    internal BackgroundSubject Team(string side) => side is "Home" or "Away"
        ? Subjects.Where(s => s.Kind == "球队").ElementAtOrDefault(side == "Home" ? 0 : 1) : null;

    internal BackgroundSubject Opponents()
    {
        var teams = Subjects.Where(s => s.Kind == "球队").OrderBy(s => s.Name, StringComparer.Ordinal).Take(2).ToArray();
        return teams.Length == 2 ? new("球队", teams[0].Name + "与" + teams[1].Name, "足球俱乐部", "双方交锋往事",
            Context: JsonSerializer.Serialize(teams.Select(t => t.Key))) : null;
    }

    internal BackgroundSubject Fixture()
    {
        var home = Team("Home");
        var away = Team("Away");
        var cup = Subjects.FirstOrDefault(s => s.Kind == "赛事");
        return home != null && away != null && cup != null ? new("比赛", home.Name + "对" + away.Name, cup.Name,
            "本场比赛的赛前背景", Context: JsonSerializer.Serialize(new[] { home.Key, away.Key, cup.Key, Date })) : null;
    }

    internal SavedMatchHistory Saved { get; init; }
    internal SavedMatchFact[] SavedFacts { get; init; } = Array.Empty<SavedMatchFact>();
    internal IReadOnlyList<MatchPlayer> Roster { get; init; } = Array.Empty<MatchPlayer>();
    internal IEnumerable<BackgroundSubject> Preparation()
    {
        if (Opponents() is not { } pair) return Subjects;
        var topics = new List<BackgroundSubject> { pair };
        if (Subjects.FirstOrDefault(s => s.Kind == "赛事") is { } cup) topics.Add(cup);
        if (!PublicOnly && KnownPeople.Length > 0)
            topics.Add(pair with { Kind = "比赛", Question = "本场焦点球员", Context = JsonSerializer.Serialize(new { Career, Date, Pair = pair.Key }) });
        return topics;
    }

    internal object GameEvidence()
    {
        var confirmed = PublicOnly ? Array.Empty<MatchPlayer>() : Roster.Where(p => BackgroundScope.Person(p, Roster, Saved) != null).ToArray();
        return new { 比赛日期 = Date, 主队 = Team("Home")?.Name, 客队 = Team("Away")?.Name,
            赛事 = Subjects.FirstOrDefault(s => s.Kind == "赛事")?.Name,
            存档资料 = SavedFacts.Where(row => confirmed.Any(p => p.Id == row.球员编号)), 已核实球员 = confirmed.Select(p =>
            {
                var person = Saved.People.First(row => row.PlayerId == p.Id);
                var club = Team(p.Side);
                return new { 球员编号 = p.Id, 姓名 = person.FullName, 出生日期 = person.BirthDate, 游戏内球队 = club?.Name };
            }).ToArray() };
    }

    internal static bool ValidDate(string value) => DateTime.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    internal static BackgroundScope For(FixtureDisplayNames? fixture, string date, IReadOnlyList<MatchPlayer> players, SavedMatchHistory saved, LeagueFixture? identity = null)
    {
        var subjects = new List<BackgroundSubject>();
        var knownPeople = new List<BackgroundSubject>();
        if (ValidDate(date) && fixture is { } names && !string.IsNullOrWhiteSpace(names.Home) &&
            !string.IsNullOrWhiteSpace(names.Away) && names.Home != names.Away)
        {
            subjects.Add(new("球队", names.Home, names.Competition ?? names.Away, "球队历史",
                GameId: identity?.UserIsHome == true ? identity.Value.TeamId : 0));
            subjects.Add(new("球队", names.Away, names.Competition ?? names.Home, "球队历史",
                GameId: identity?.UserIsHome == false ? identity.Value.TeamId : 0));
            if (!string.IsNullOrWhiteSpace(names.Competition))
                subjects.Add(new("赛事", names.Competition, "", "赛事历史", GameId: identity?.CompetitionId ?? 0));
            if (saved?.People != null && ValidDate(saved.SavedDate) && string.CompareOrdinal(saved.SavedDate, date) <= 0)
            {
                knownPeople.AddRange(players.Select(p => Person(p, players, saved)).Where(p => p != null));
            }
        }
        return new(date, subjects.ToArray()) { KnownPeople = knownPeople.ToArray(), Roster = players, Saved = ValidDate(saved?.SavedDate) && ValidDate(date) && string.CompareOrdinal(saved.SavedDate, date) <= 0 ? saved : null };
    }

    internal bool Allows(BackgroundSubject subject)
    {
        if (subject == null || PublicOnly && subject.Kind == "球员") return false;
        if (Subjects.Any(s => s.Key == subject.Key)) return true;
        if (subject.Kind == "球员" && KnownPeople.FirstOrDefault(p => p.Name == subject.Name && p.Born == subject.Born) is { } player)
        {
            if (subject.Key == player.Key || subject.Key == (player with { Question = "近期新闻" }).Key) return true;
            return Subjects.Where(s => s.Kind == "球队").Any(team =>
                subject.Key == (player with { Question = "是否曾效力对手", Hint = team.Name, Context = team.Key }).Key);
        }
        return subject.Key == Opponents()?.Key || subject.Key == Fixture()?.Key ||
            Subjects.Any(s => s.Kind == "球队" && subject.Key == (s with { Question = "近期新闻" }).Key);
    }

    internal static BackgroundSubject Person(MatchPlayer player, IReadOnlyList<MatchPlayer> roster, SavedMatchHistory saved)
    {
        if (!player.KnownRealPlayer || player.Id <= 0 || string.IsNullOrWhiteSpace(player.Name) ||
            roster.Count(p => p.Id == player.Id || p.Name == player.Name) != 1 || saved?.People == null) return null;
        var matches = saved.People.Where(p => p != null && p.PlayerId == player.Id).Take(2).ToArray();
        if (matches.Length != 1 || !ValidDate(matches[0].BirthDate) ||
            string.IsNullOrWhiteSpace(matches[0].FullName) || matches[0].FullName.Length > 120 ||
            matches[0].FullName == player.Name && player.Name.Length <= 2 ||
            saved.People.Count(p => p?.FullName == matches[0].FullName && p.BirthDate == matches[0].BirthDate) != 1)
            return null;
        return new("球员", matches[0].FullName, "足球运动员", "有据可查的球员往事", matches[0].BirthDate);
    }
}

internal sealed class MatchBackground : IDisposable
{
    private sealed record Work(string MatchKey, BackgroundSubject Subject, string Date, bool Gap, DateTime After)
    {
        internal bool LoadLocal { get; set; } = true;
        public string Occasion { get; init; }
        internal string Key => MatchKey + Subject.Key;
    }
    private sealed record Review(string Remove, string Keep);
    private readonly Dictionary<string, string> reviewed = new();
    private sealed record Miss(string SubjectKey, string Date, DateTime Until);

    private readonly string directory;
    private readonly BackgroundSearchClient client;
    private readonly Action<string> report;
    private readonly Func<DateTime> utc;
    private readonly object gate = new();
    private readonly Dictionary<string, List<BackgroundFact>> available = new();
    private readonly Dictionary<string, BackgroundFact> matchFacts = new();
    private readonly Dictionary<string, Work> queue = new();
    private readonly Dictionary<string, Task> registrations = new();
    private readonly HashSet<string> initial = new(), signals = new();
    private BackgroundScope current;
    private BackgroundSearchSettings configured;
    private CancellationTokenSource request;
    private DateTime? retryAfter;
    private long settingsRevision;
    private bool recover, running, disposed, searchUnavailable;

    internal MatchBackground(string directory, BackgroundSearchClient client, Action<string> report, Func<DateTime> utc = null)
    {
        this.directory = directory;
        this.client = client;
        this.report = report;
        this.utc = utc ?? (() => DateTime.UtcNow);
    }

    private BackgroundLibrary library;
    private BackgroundScope libraryScope;
    private BackgroundSearchSettings librarySettings;
    private CancellationTokenSource libraryRequest;
    private bool libraryStarted;
    private string lastVersionAttempt;
    private readonly HashSet<string> organizedMatches = new(StringComparer.Ordinal);
    private bool legacy;
    internal bool UsesLegacyFlash { get { lock (gate) return legacy; } }

    internal void Prepare(BackgroundScope scope, BackgroundSearchSettings settings)
    {
        lock (gate)
        {
            if (disposed) return;
            if (settings?.UsesFlashSearch == true)
            {
                libraryRequest?.Cancel();
                libraryScope = null;
                libraryStarted = false;
                legacy = true;
                PrepareLegacy(scope, settings);
                return;
            }
            if (legacy) PrepareLegacy(null, null);
            legacy = false;
            if (scope?.MatchKey != libraryScope?.MatchKey || librarySettings == null && settings != null)
            {
                libraryRequest?.Cancel();
                libraryStarted = false;
            }
            else if (settings != librarySettings) libraryRequest?.Cancel();
            var saved = scope?.Saved;
            if (saved != null)
                scope = scope with { SavedFacts = ReferenceEquals(saved, libraryScope?.Saved) && ReferenceEquals(scope.Roster, libraryScope?.Roster)
                    ? libraryScope.SavedFacts : saved.For(scope.Date, scope.Roster) };
            libraryScope = scope;
            librarySettings = settings;
            if (scope == null) return;
            var canonicalKey = library?.CanonicalMatchKey(scope) ?? scope.MatchKey;
            var alreadyOrganized = organizedMatches.Contains(canonicalKey) || organizedMatches.Contains(scope.MatchKey) ||
                organizedMatches.Contains(scope.ExactMatchKey);
            if (alreadyOrganized) organizedMatches.Add(scope.ExactMatchKey);
            if (scope.Subjects.Length == 0 || scope.WaitingForSave) return;
            if (libraryStarted || settings != null && alreadyOrganized)
            {
                // A verified same-path save can advance while this fixture already has its selections.
                if (libraryRequest != null || scope.SavedVersionKey == null || scope.SavedVersionKey == scope.Career ||
                    scope.SavedVersionKey == lastVersionAttempt || library?.CareerByVersion.ContainsKey(scope.SavedVersionKey) == true) return;
                settings = null;
            }
            libraryStarted = true;
            lastVersionAttempt = scope.SavedVersionKey;
            if (settings != null)
            {
                organizedMatches.Add(canonicalKey);
                organizedMatches.Add(scope.MatchKey);
                organizedMatches.Add(scope.ExactMatchKey);
            }
            var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            libraryRequest = stop;
            _ = Task.Run(() => PrepareLibrary(scope, settings, stop));
        }
    }

    private async Task PrepareLibrary(BackgroundScope scope, BackgroundSearchSettings settings, CancellationTokenSource stop)
    {
        try
        {
            BackgroundLibrary previous;
            lock (gate) previous = library;
            previous ??= BackgroundLibrary.Load(directory, report);
            lock (gate)
            {
                stop.Token.ThrowIfCancellationRequested();
                library = previous;
            }
            var updated = previous.WithVersion(scope);
            BackgroundRevision revision = null;
            var existingCount = 0;
            if (settings != null)
            {
                var existing = updated.Relevant(scope);
                existingCount = existing.Length;
                revision = await client.Organize(scope, existing, settings, utc(), report, stop.Token).ConfigureAwait(false);
                updated = updated.Apply(scope, revision, utc());
            }
            else if (ReferenceEquals(updated, previous)) return;
            updated.Save(directory, commit =>
            {
                lock (gate)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    if (disposed || libraryScope?.MatchKey != scope.MatchKey || !scope.SaveStillCurrent)
                        throw new OperationCanceledException();
                    library = commit();
                }
            });
            if (revision == null) report("已记录本次确认保存的背景库版本。");
            else report($"本场背景整理完成：原有相关条目 {existingCount}，通用选材 {revision.General.Length} 条，球员清单 {revision.ByPlayer.Count} 份。");
        }
        catch (OperationCanceledException) { report("背景整理已取消或超时，沿用已有资料。"); }
        catch (BackgroundSearchRejected error) { report($"背景服务拒绝请求（{(int?)error.StatusCode}），沿用已有资料。"); }
        catch (Exception error) { report($"背景整理失败（{error.GetType().Name}），沿用已有资料。"); }
        finally
        {
            lock (gate) { if (ReferenceEquals(libraryRequest, stop)) libraryRequest = null; }
            stop.Dispose();
        }
    }

    internal MatchBackgroundMaterials ForWriting(BackgroundScope scope, int player)
    {
        BackgroundLibrary snapshot;
        BackgroundScope currentScope;
        lock (gate)
        {
            if (legacy) return ForWriting(scope);
            snapshot = library;
            currentScope = libraryScope;
        }
        if (scope == null || currentScope?.MatchKey != scope.MatchKey || !scope.SaveStillCurrent)
            return new(Array.Empty<SavedMatchFact>(), Array.Empty<BackgroundFact>());
        var saved = currentScope.SavedFacts.Where(f => f.球员编号 == player)
            .Select(f => $"截至{f.存档日期}，{f.球员}曾为{f.效力过的球队}在联赛出场{f.该条历史记录的联赛出场数}次。");
        return new(currentScope.SavedFacts, Array.Empty<BackgroundFact>())
            { Selected = snapshot?.Select(currentScope, player, saved) ?? saved };
    }

    private void PrepareLegacy(BackgroundScope scope, BackgroundSearchSettings settings)
    {
        lock (gate)
        {
            if (disposed) return;
            if (configured != settings)
            {
                configured = settings;
                searchUnavailable = settings != null && (settings.SearchEndpoint == null || string.IsNullOrWhiteSpace(settings.Model));
                if (searchUnavailable) report("当前模型配置未启用可用的网页搜索接口，仅使用已有背景资料。");
                settingsRevision++;
                retryAfter = null;
                initial.Clear();
                foreach (var job in queue.Values.ToArray())
                    queue[job.Key] = job with { After = default, LoadLocal = true };
                request?.Cancel();
            }
            if (current?.MatchKey != scope?.MatchKey)
            {
                initial.Clear();
                signals.Clear();
                matchFacts.Clear();
                reviewed.Clear();
                recover = scope != null;
                foreach (var stale in queue.Values.Where(job => job.MatchKey != scope?.MatchKey).ToArray())
                {
                    queue.Remove(stale.Key);
                    registrations.Remove(stale.Key);
                }
            }
            if (scope != null && current != null && !current.KnownPeople.SequenceEqual(scope.KnownPeople))
                recover = true;
            if (scope?.Saved != null)
            {
                var reuse = current?.MatchKey == scope.MatchKey && ReferenceEquals(scope.Saved, current.Saved) && ReferenceEquals(scope.Roster, current.Roster);
                scope = scope with { SavedFacts = reuse ? current.SavedFacts : scope.Saved.For(scope.Date, scope.Roster) };
            }
            current = scope;
            if (scope == null) return;
            foreach (var subject in scope.Preparation())
                if (initial.Add(subject.Key)) Enqueue(scope, subject, false);
            Start();
        }
    }

    internal void ObserveIncident(BackgroundScope scope, MatchSnapshot frame, CommentaryCue goal = null)
    {
        if (!UsesLegacyFlash || frame.Mode == MatchMode.Replay || scope?.Saved == null) return;
        if (goal != null)
        {
            if (MatchCommentary.IsScoredGoal(goal.Scene))
                Register(goal.Team, goal.Player, $"镜头/{goal.SignalIndex}/{goal.Clock}", "已确认进球");
            return;
        }
        foreach (var signal in frame.Signals)
            if (MatchSignal.IsConfirmedSubstitution(signal.Code) && signal.Clock <= frame.Clock && frame.Clock - signal.Clock <= 250)
                foreach (var player in signal.IncomingPlayers)
                    Register(signal.Team, player.Name, $"表现/{signal.Index}/{signal.Clock}", "已确认替补登场", player.Id);

        void Register(string side, string name, string signal, string eventName, int? id = null)
        {
            if (string.IsNullOrEmpty(name) || side is not ("Home" or "Away")) return;
            var player = scope.Roster.FirstOrDefault(p => p.Side == side && p.Name == name && (id == null || p.Id == id));
            var person = BackgroundScope.Person(player, scope.Roster, scope.Saved);
            var opponent = scope.Team(side == "Home" ? "Away" : "Home");
            if (person == null || opponent == null || !scope.Allows(person)) return;
            var question = scope.Saved.FormerClub(player.Id, opponent.Name, opponent.GameId).HasValue
                ? person with { Question = "近期新闻" }
                : person with { Question = "是否曾效力对手", Hint = opponent.Name, Context = opponent.Key };
            RegisterGap(scope, question, signal, formerClub: null, occasion: $"{eventName}，{scope.Team(side)?.Name}的{person.Name}面对{opponent.Name}，本场比分{frame.HomeGoals}:{frame.AwayGoals}");
        }
    }

    internal MatchBackgroundMaterials Opening(BackgroundScope scope, BackgroundSubject question, string signal, BackgroundSubject formerClub = null, string occasion = null)
    {
        RegisterGap(scope, question, signal, formerClub, occasion);
        return ForWriting(scope);
    }

    private void RegisterGap(BackgroundScope scope, BackgroundSubject question, string signal, BackgroundSubject formerClub, string occasion)
    {
        lock (gate)
        {
            if (scope == null || scope.MatchKey != current?.MatchKey) return;
            if (formerClub != null && question?.Key != formerClub.Key)
                IncludeAvailable(scope.MatchKey, formerClub, scope.Date);

            if (question != null && signal != null && signals.Add(signal + question.Key))
            {
                var local = IncludeAvailable(scope.MatchKey, question, scope.Date);
                if (!Fresh(local, question))
                {
                    if (Enqueue(scope, question, true, occasion)) report($"背景资料缺口：{question.Kind}，{question.Question}。");
                    Start();
                }
                else report($"背景资料复用：{question.Kind}，{question.Question}。");
            }
        }
    }

    internal MatchBackgroundMaterials ForWriting(BackgroundScope scope)
    {
        if (!UsesLegacyFlash) return ForWriting(scope, 0);
        var publicOnly = scope?.SaveStillCurrent == false;
        lock (gate)
            return publicOnly ? new(Array.Empty<SavedMatchFact>(), Ready(scope).Where(f => f.Subject.Kind != "球员").ToArray()) :
                new(scope != null && scope.MatchKey == current?.MatchKey ? current.SavedFacts : Array.Empty<SavedMatchFact>(), Ready(scope));
    }

    internal BackgroundFact[] Ready(BackgroundScope scope)
    {
        lock (gate)
        {
            if (scope == null || scope.MatchKey != current?.MatchKey) return Array.Empty<BackgroundFact>();
            var applicable = matchFacts.Values.Where(f => scope.Allows(f.Subject) && f.Applies(f.Subject, scope.Date)).ToArray();
            if (reviewed.Count == 0) return applicable;
            var aliases = reviewed.Keys.ToLookup(Representative);
            return applicable.GroupBy(f => Representative(f.EvidenceKey)).Where(group => group.Key.Length > 0)
                .Select(group =>
                {
                    var fact = group.FirstOrDefault(f => f.EvidenceKey == group.Key) ?? group.First();
                    return fact with { EquivalentKeys = aliases[group.Key].Append(group.Key).Where(key => key != fact.EvidenceKey).ToArray() };
                }).ToArray();
        }
    }

    private string Representative(string key)
    {
        for (var remaining = reviewed.Count; reviewed.TryGetValue(key, out var next); remaining--)
        {
            if (remaining == 0) return ""; // An invalid cycle on disk cannot supply verified evidence.
            key = next;
        }
        return key;
    }

    private void Include(string matchKey, BackgroundFact fact)
    {
        if (fact == null || current?.MatchKey != matchKey || !current.Allows(fact.Subject)) return;
        // Identical generic wording can describe different clubs. Require two named match entities to merge across subjects.
        var shared = fact.Subject.Kind != "球员" && current.Subjects.Where(s => s.Kind is "球队" or "赛事")
            .Select(s => s.Name).Distinct(StringComparer.Ordinal).Count(name => fact.Text.Contains(name, StringComparison.Ordinal)) >= 2;
        var key = shared ? fact.EventDate + "/" + SpokenLine.TextKey(fact.Text) : fact.EvidenceKey;
        if (!matchFacts.TryGetValue(key, out var existing) || existing.EvidenceKey == fact.EvidenceKey && existing.CheckedUtc <= fact.CheckedUtc)
            matchFacts[key] = fact;
    }

    private IEnumerable<BackgroundFact> Applicable(BackgroundSubject subject, string date) =>
        available.TryGetValue(subject.Key, out var rows) ? rows.Where(row => row.Applies(subject.SelectsPlayers ? row.Subject : subject, date))
            .OrderByDescending(row => row.EventDate, StringComparer.Ordinal).ThenByDescending(row => row.CheckedUtc) : Enumerable.Empty<BackgroundFact>();

    private BackgroundFact IncludeAvailable(string matchKey, BackgroundSubject subject, string date)
    {
        BackgroundFact latest = null;
        foreach (var row in Applicable(subject, date))
        {
            latest ??= row;
            Include(matchKey, row);
        }
        return latest;
    }

    private bool Fresh(BackgroundFact fact, BackgroundSubject subject) =>
        fact != null && (!subject.IsNews || utc() < fact.CheckedUtc.AddDays(7));

    private bool Enqueue(BackgroundScope scope, BackgroundSubject subject, bool gap, string occasion = null)
    {
        var work = new Work(scope.MatchKey, subject, scope.Date, gap, default) { Occasion = occasion };
        if (!queue.TryAdd(work.Key, work)) return false;
        if (gap)
        {
            registrations[work.Key] = Task.Run(() =>
            {
                try { if (!File.Exists(PendingFile(work))) SavePending(work); }
                catch (Exception) { report("背景待办保存失败。"); }
            });
        }
        return true;
    }

    private bool Due(Work work) => work.MatchKey == current?.MatchKey &&
        (work.LoadLocal || configured != null && !searchUnavailable && work.After <= utc() && !(retryAfter > utc()));

    private void Start()
    {
        if (running || disposed || (!recover && !queue.Values.Any(Due))) return;
        running = true;
        _ = Task.Run(Process);
    }

    private async Task Process()
    {
        while (true)
        {
            Work work = null;
            string restore = null;
            BackgroundScope scope;
            BackgroundSearchSettings settings;
            CancellationTokenSource stopRequest = null;
            CancellationTokenSource timedRequest = null;
            long revision;
            lock (gate)
            {
                if (!disposed && current != null && recover)
                {
                    restore = current.MatchKey;
                    recover = false;
                }
                else if (!disposed && current != null)
                    work = queue.Values.FirstOrDefault(Due);
                if (restore == null && work == null)
                {
                    running = false;
                    return;
                }
                scope = current;
                settings = configured;
                revision = settingsRevision;
                if (work != null)
                {
                    request = stopRequest = new CancellationTokenSource();
                    timedRequest = CancellationTokenSource.CreateLinkedTokenSource(stopRequest.Token);
                    timedRequest.CancelAfter(TimeSpan.FromSeconds(25));
                }
            }
            if (restore != null)
            {
                try { Restore(scope); } catch (Exception) { report("背景待办读取失败。"); }
                continue;
            }
            var token = timedRequest.Token;
            Task registration;
            lock (gate) registrations.Remove(work.Key, out registration);
            if (registration != null) await registration.ConfigureAwait(false);
            try
            {
                var folder = SubjectFolder(work.Subject);
                if (work.LoadLocal)
                {
                    Load(folder, work.Subject, scope);
                    lock (gate) work.LoadLocal = false;
                }
                bool fresh;
                lock (gate)
                {
                    var local = IncludeAvailable(work.MatchKey, work.Subject, work.Date);
                    fresh = Fresh(local, work.Subject);
                }
                var missed = !fresh && ReadMiss(folder, work);
                var prior = Ready(scope);
                var stampFile = Path.Combine(ReviewFolder(work.MatchKey), "inputs.txt");
                var stamp = ReviewStamp(prior, scope);
                var reviewOnly = (fresh || missed) && !work.Gap && settings != null && !searchUnavailable &&
                    prior.Length > 0 && work.Subject.Key == scope.Preparation().LastOrDefault()?.Key &&
                    Read<string>(stampFile) != stamp;
                if (fresh && !reviewOnly)
                {
                    report($"背景资料复用：{work.Subject.Kind}，{work.Subject.Question}，本场编号 [{string.Join(",", prior.Select(f => f.TraceId))}]。");
                    Complete(work);
                    continue;
                }
                if (missed && !reviewOnly)
                {
                    report("背景资料等待：上次没有可靠来源。");
                    Complete(work);
                    continue;
                }
                // Record genuine gaps before dispatch so turning search off, leaving the match or restarting retains them.
                if (work.Gap) SavePending(work);
                lock (gate)
                    if (settings == null || searchUnavailable || configured != settings || current?.MatchKey != work.MatchKey ||
                        work.After > utc() || retryAfter > utc()) continue;
                token.ThrowIfCancellationRequested();
                if (!scope.SaveStillCurrent)
                {
                    Defer(work, revision, TimeSpan.FromSeconds(2));
                    report("背景查询暂缓：存档版本已变化，等待本场资料刷新。");
                    continue;
                }
                if (work.Gap) SavePending(work with { After = utc().AddMinutes(2) });
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var applied = 0;
                report($"{(reviewOnly ? "背景缓存纯整理" : "背景搜索发起")}：{work.Subject.Kind}，{work.Subject.Question}，对象 {work.Subject.Name}。");
                var answer = await client.SearchMatch(work.Subject, work.Date, settings, report, token, scope, prior,
                    work.Occasion, reviewOnly, () => stopRequest.IsCancellationRequested ? "背景搜索取消" : "背景搜索等待超时",
                    stopRequest.Token).ConfigureAwait(false);
                stopRequest.Token.ThrowIfCancellationRequested();
                foreach (var decision in answer.Decisions.OrderBy(d => d.Keep == 0))
                {
                    var remove = prior[decision.Remove - 1].EvidenceKey;
                    var keep = decision.Keep > 0 ? prior[decision.Keep - 1].EvidenceKey : "";
                    lock (gate)
                    {
                        if (current?.MatchKey != work.MatchKey) continue;
                        remove = Representative(remove);
                        keep = Representative(keep);
                        if (remove.Length == 0 || remove == keep) continue;
                    }
                    var review = new Review(remove, keep);
                    WriteAtomic(Path.Combine(ReviewFolder(work.MatchKey), Hash(remove) + ".json"), review);
                    lock (gate)
                    {
                        if (current?.MatchKey != work.MatchKey) continue;
                        reviewed[remove] = keep;
                    }
                    applied++;
                    report(decision.Keep > 0 ? $"背景资料合并：{prior[decision.Remove - 1].TraceId} → {prior[decision.Keep - 1].TraceId}。" :
                        $"背景资料与游戏冲突：停用 {prior[decision.Remove - 1].TraceId}。");
                }
                if (!reviewOnly && answer.Facts.Length == 0)
                {
                    if (answer.RetryPages)
                    {
                        Defer(work, revision, TimeSpan.FromMinutes(2));
                        continue;
                    }
                    WriteAtomic(MissFile(folder, work), new Miss(work.Subject.Key, work.Date, utc().AddHours(24)));
                    report("背景搜索没有可核实的事实。");
                }
                foreach (var row in answer.Facts)
                {
                    var fact = row with { CheckedUtc = utc() };
                    var target = SubjectFolder(fact.Subject);
                    WriteAtomic(FactFile(target, fact), fact);
                    Remember(fact);

                    lock (gate) Include(work.MatchKey, fact);
                    report($"背景资料已就绪：{work.Subject.Kind}，{work.Subject.Question}，对象 {fact.Subject.Name}，编号 {fact.TraceId}。");
                }
                if (work.Subject.SelectsPlayers && answer.Facts.Length > 0)
                {
                    var selections = answer.Facts.Select(f => f with { CheckedUtc = utc() }).ToArray();
                    WriteAtomic(Path.Combine(folder, "selection.json"), JsonSerializer.Serialize(selections));
                    foreach (var selection in selections) Remember(selection, work.Subject.Key);
                }
                var remaining = Ready(scope);
                if (remaining.All(f => prior.Concat(answer.Facts).Any(input => input.EvidenceKey == f.EvidenceKey)))
                    WriteAtomic(stampFile, ReviewStamp(remaining, scope));
                Complete(work);
                report($"背景查询完成：{work.Subject.Question}，耗时 {watch.ElapsedMilliseconds} 毫秒，新增 {answer.Facts.Length} 条，整理 {applied} 条。");
            }
            catch (BackgroundSearchUnavailable)
            {
                lock (gate) if (revision == settingsRevision) searchUnavailable = true;
                Defer(work, revision, TimeSpan.Zero);
                report("当前写词服务或模型未接受网页搜索，仅使用已有背景资料。");
            }
            catch (BackgroundSearchSkipped)
            {
                Defer(work, revision, TimeSpan.FromMinutes(2));
                report("本次模型没有执行网页搜索，仅使用已有背景资料。");
            }
            catch (OperationCanceledException)
            {
                Defer(work, revision, TimeSpan.FromMinutes(2));
                report("背景搜索超时或已取消。");
            }
            catch (BackgroundSearchRejected error) when ((int?)error.StatusCode is 401 or 402 or 403 or 429)
            {
                var delay = TimeSpan.FromSeconds(Math.Clamp((error.Wait ?? TimeSpan.FromMinutes(5)).TotalSeconds, 1, 86400));
                lock (gate) if (revision == settingsRevision) retryAfter = utc() + delay;
                Defer(work, revision, delay);
                report($"背景搜索失败：{(int)error.StatusCode}，其余查询暂缓。");
            }
            catch (HttpRequestException error)
            {
                Defer(work, revision, TimeSpan.FromMinutes(2));
                report($"背景搜索失败：{(error.StatusCode is { } s ? ((int)s).ToString() : "网络不可用")}。");
            }
            catch (Exception)
            {
                report("背景资料读取、响应或保存失败。");
                Defer(work, revision, TimeSpan.FromMinutes(2));
            }
            finally
            {
                lock (gate)
                {
                    timedRequest.Dispose();
                    stopRequest.Dispose();
                    request = null;
                }
            }
        }
    }

    private void Defer(Work work, long revision, TimeSpan delay)
    {
        lock (gate)
        {
            work = work with { After = revision == settingsRevision ? utc() + delay : default, LoadLocal = false };
            if (work.MatchKey == current?.MatchKey) queue[work.Key] = work;
        }
        if (work.Gap)
        {
            try { SavePending(work); } catch (Exception) { report("背景待办保存失败。"); }
        }
    }

    private void Complete(Work work)
    {
        lock (gate) queue.Remove(work.Key);
        RemovePending(work);
    }

    private static string ReviewStamp(BackgroundFact[] facts, BackgroundScope scope) =>
        Hash(JsonSerializer.Serialize(scope.GameEvidence()) + JsonSerializer.Serialize(facts.Select(f => f.EvidenceKey + f.Url).OrderBy(k => k, StringComparer.Ordinal)));

    private string ReviewFolder(string matchKey) => Path.Combine(directory, "reviews", Hash(matchKey));

    private void Restore(BackgroundScope scope)
    {
        var matchKey = scope.MatchKey;
        var reviews = ReviewFolder(matchKey);
        if (Directory.Exists(reviews))
            foreach (var path in Directory.EnumerateFiles(reviews, "*.json"))
                if (Read<Review>(path) is { Remove: not null, Keep: not null } review)
                    lock (gate) if (current?.MatchKey == matchKey) reviewed[review.Remove] = review.Keep;
        var additional = scope.Subjects.Where(s => s.Kind == "球队").Concat(scope.KnownPeople).Select(s => s with { Question = "近期新闻" });
        var former = scope.Roster.Select(player => (Person: BackgroundScope.Person(player, scope.Roster, scope.Saved),
            Opponent: scope.Team(player.Side == "Home" ? "Away" : "Home"))).Where(row => row.Person != null && row.Opponent != null)
            .Select(row => row.Person with { Question = "是否曾效力对手", Hint = row.Opponent.Name, Context = row.Opponent.Key });
        foreach (var subject in scope.Subjects.Concat(scope.KnownPeople).Concat(scope.Preparation()).Concat(additional).Concat(former).Append(scope.Fixture())
            .Where(s => s != null && scope.Allows(s)).DistinctBy(s => s.Key))
        {
            Load(SubjectFolder(subject), subject, scope);
            lock (gate) IncludeAvailable(matchKey, subject, scope.Date);
        }
        var folder = PendingFolder(matchKey);
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var job = Read<Work>(file);
            if (job?.MatchKey != matchKey || job.Subject == null || !BackgroundScope.ValidDate(job.Date) || !job.Gap ||
                job.After > utc().AddDays(1).AddMinutes(1)) continue;
            lock (gate)
            {
                if (current?.MatchKey != matchKey || !current.Allows(job.Subject)) continue;
                if (!queue.TryGetValue(job.Key, out var existing) || !existing.Gap || existing.After < job.After)
                    queue[job.Key] = job with { LoadLocal = true };
            }
        }
    }

    private static string MissFile(string folder, Work job) => Path.Combine(folder, "missing-" + job.Date + "-" + Hash(job.MatchKey) + ".json");

    private bool ReadMiss(string folder, Work job)
    {
        var miss = Read<Miss>(MissFile(folder, job));
        return miss?.SubjectKey == job.Subject.Key && miss.Until > utc() && miss.Until <= utc().AddHours(24).AddMinutes(1) &&
            miss.Date == job.Date;
    }

    private void Load(string folder, BackgroundSubject subject, BackgroundScope scope)
    {
        if (!Directory.Exists(folder)) return;
        if (subject.SelectsPlayers)
        {
            var batch = Read<string>(Path.Combine(folder, "selection.json"));
            if (batch != null)
                foreach (var fact in JsonSerializer.Deserialize<BackgroundFact[]>(batch))
                    if (scope.KnownPeople.Any(p => p.Key == fact.Subject.Key) && fact.Applies(fact.Subject, scope.Date)) Remember(fact, subject.Key);
            return;
        }
        foreach (var path in Directory.EnumerateFiles(folder, "????-??-??*.json"))
        {
            var fact = Read<BackgroundFact>(path);
            if (fact == null || !fact.Applies(subject.SelectsPlayers ? fact.Subject : subject, fact.EventDate)) continue;
            if (subject.SelectsPlayers && !scope.KnownPeople.Any(p => p.Key == fact.Subject.Key)) continue;
            Remember(fact, subject.Key);
        }
    }

    private static T Read<T>(string path) where T : class
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length <= 32768 ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception) { return null; }
    }

    private static void WriteAtomic<T>(string path, T value) where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            if (!value.Equals(Read<T>(temporary))) throw new InvalidDataException();
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static string FactFile(string folder, BackgroundFact fact)
    {
        var first = Path.Combine(folder, fact.EventDate + ".json");
        var existing = Read<BackgroundFact>(first);
        return existing?.Subject != null && existing.EvidenceKey == fact.EvidenceKey ? first :
            Path.Combine(folder, fact.EventDate + "-" + Hash(fact.EvidenceKey) + ".json");
    }

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
    private string SubjectFolder(BackgroundSubject subject) => Path.Combine(directory, Hash(subject.Key));
    private string PendingFolder(string matchKey) => Path.Combine(directory, "pending", Hash(matchKey));
    private string PendingFile(Work job) => Path.Combine(PendingFolder(job.MatchKey), Hash(job.Subject.Key) + ".json");
    private void SavePending(Work job) => WriteAtomic(PendingFile(job), job with { LoadLocal = true });
    private void RemovePending(Work job)
    {
        if (job.Gap && File.Exists(PendingFile(job))) File.Delete(PendingFile(job));
    }

    private void Remember(BackgroundFact fact, string key = null)
    {
        lock (gate)
        {
            key ??= fact.Subject.Key;
            if (!available.TryGetValue(key, out var list))
                available.Add(key, list = new List<BackgroundFact>());
            if (list.Any(old => old.EvidenceKey == fact.EvidenceKey && old.CheckedUtc > fact.CheckedUtc)) return;
            list.RemoveAll(old => old.EvidenceKey == fact.EvidenceKey);
            list.Add(fact);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            libraryRequest?.Cancel();
            current = null;
            request?.Cancel();
        }
    }
}
