using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    internal bool ClearlyQuotedBy(string line) => SpokenLine.TextKey(Text) is { Length: > 9 } key &&
        SpokenLine.TextKey(line)?.Contains(key[5..], StringComparison.Ordinal) == true;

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
internal sealed record BackgroundScope(string Date, BackgroundSubject[] Subjects)
{
    internal string Career { get; init; }
    internal BackgroundScope ForCareer(SaveFileVersion file, string session, LeagueFixture? identity)
    {
        if (file != null)
            return this with { Career = BaseVoiceCache.VoiceKey(file.Path + "/" + file.Size + "/" + file.Written.Ticks) };
        // Only public work can survive an unknown career. Require the game's own match, season, club and competition identities.
        var verified = identity is { MatchId: > 0, Season: > 0, TeamId: > 0, CompetitionId: > 0 } && ValidDate(Date) && Fixture() != null;
        return this with { Career = verified ? "public/" + JsonSerializer.Serialize(identity) : session, PublicOnly = true };
    }
    private bool PublicOnly { get; init; }
    internal BackgroundSubject[] KnownPeople { get; init; } = Array.Empty<BackgroundSubject>();
    internal string MatchKey => JsonSerializer.Serialize(new { Career, Date, Teams = Subjects.Where(s => s.Kind == "球队")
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
                foreach (var side in new[] { "Home", "Away" })
                {
                    var candidates = players.Where(p => p.Side == side).OrderByDescending(p => p.Captain)
                        .Select(p => Person(p, players, saved)).Where(candidate => candidate != null).ToArray();
                    knownPeople.AddRange(candidates);
                    if (candidates.Length != 0) subjects.Add(candidates[0]);
                }
            }
        }
        return new(date, subjects.ToArray()) { KnownPeople = knownPeople.ToArray() };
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
        internal string Key => MatchKey + Subject.Key;
    }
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

    internal void Prepare(BackgroundScope scope, BackgroundSearchSettings settings)
    {
        lock (gate)
        {
            if (disposed) return;
            if (configured != settings)
            {
                configured = settings;
                searchUnavailable = settings != null && (settings.SearchEndpoint == null || string.IsNullOrWhiteSpace(settings.Model));
                if (searchUnavailable) report("当前模型配置未启用可用的响应式网页搜索接口，仅使用已有背景资料。");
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
                recover = scope != null;
                foreach (var stale in queue.Values.Where(job => job.MatchKey != scope?.MatchKey).ToArray())
                {
                    queue.Remove(stale.Key);
                    registrations.Remove(stale.Key);
                }
            }
            if (scope != null && current != null && !current.KnownPeople.SequenceEqual(scope.KnownPeople))
                recover = true;
            current = scope;
            if (scope == null) return;
            foreach (var subject in scope.Subjects)
                if (initial.Add(subject.Key)) Enqueue(scope, subject, false);
            Start();
        }
    }

    internal BackgroundFact[] Opening(BackgroundScope scope, BackgroundSubject question, string signal, BackgroundSubject formerClub = null)
    {
        lock (gate)
        {
            if (scope == null || scope.MatchKey != current?.MatchKey) return Array.Empty<BackgroundFact>();
            if (formerClub != null && question?.Key != formerClub.Key)
                IncludeAvailable(scope.MatchKey, formerClub, scope.Date);

            if (question != null && signal != null && signals.Add(signal + question.Key))
            {
                var local = IncludeAvailable(scope.MatchKey, question, scope.Date);
                if (!Fresh(local, question))
                {
                    if (Enqueue(scope, question, true)) report($"背景资料缺口：{question.Kind}，{question.Question}。");
                    Start();
                }
                else report($"背景资料复用：{question.Kind}，{question.Question}。");
            }
            return Ready(scope);
        }
    }

    internal BackgroundFact[] Ready(BackgroundScope scope)
    {
        lock (gate)
            return scope == null || scope.MatchKey != current?.MatchKey ? Array.Empty<BackgroundFact>() :
                matchFacts.Values.Where(f => scope.Allows(f.Subject) && f.Applies(f.Subject, scope.Date)).ToArray();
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
        available.TryGetValue(subject.Key, out var rows) ? rows.Where(row => row.Applies(subject, date))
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

    private bool Enqueue(BackgroundScope scope, BackgroundSubject subject, bool gap)
    {
        var work = new Work(scope.MatchKey, subject, scope.Date, gap, default);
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
            BackgroundSearchSettings settings;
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
                settings = configured;
                revision = settingsRevision;
                if (work != null) request = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            }
            if (restore != null)
            {
                try { Restore(restore); } catch (Exception) { report("背景待办读取失败。"); }
                continue;
            }
            var token = request.Token;
            Task registration;
            lock (gate) registrations.Remove(work.Key, out registration);
            if (registration != null) await registration.ConfigureAwait(false);
            try
            {
                var folder = SubjectFolder(work.Subject);
                if (work.LoadLocal)
                {
                    Load(folder, work.Subject);
                    lock (gate) work.LoadLocal = false;
                }
                bool fresh;
                lock (gate)
                {
                    var local = IncludeAvailable(work.MatchKey, work.Subject, work.Date);
                    fresh = Fresh(local, work.Subject);
                }
                if (fresh)
                {
                    report($"背景资料复用：{work.Subject.Kind}，{work.Subject.Question}。");
                    Complete(work);
                    continue;
                }
                if (ReadMiss(folder, work))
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
                if (work.Gap) SavePending(work with { After = utc().AddMinutes(2) });
                report($"背景搜索发起：{work.Subject.Kind}，{work.Subject.Question}。");
                var fact = await client.Search(work.Subject, work.Date, settings, report, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (fact == null)
                {
                    WriteAtomic(Path.Combine(folder, "missing-" + work.Date + ".json"), new Miss(work.Subject.Key, work.Date, utc().AddHours(24)));
                    report("背景搜索没有可核实的事实。");
                }
                else
                {
                    fact = fact with { CheckedUtc = utc() };
                    WriteAtomic(FactFile(folder, fact), fact);
                    Remember(fact);
                    lock (gate) Include(work.MatchKey, fact);
                    report($"背景资料已就绪：{work.Subject.Kind}，{work.Subject.Question}。");
                }
                Complete(work);
            }
            catch (BackgroundSearchUnavailable)
            {
                lock (gate) if (revision == settingsRevision) searchUnavailable = true;
                Defer(work, revision, TimeSpan.Zero);
                report("当前写词服务或模型未接受网页搜索，仅使用已有背景资料。");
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
                    request.Dispose();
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

    private void Restore(string matchKey)
    {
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

    private bool ReadMiss(string folder, Work job)
    {
        var miss = Read<Miss>(Path.Combine(folder, "missing-" + job.Date + ".json")) ?? Read<Miss>(Path.Combine(folder, "missing.json"));
        return miss?.SubjectKey == job.Subject.Key && miss.Until > utc() && miss.Until <= utc().AddHours(24).AddMinutes(1) &&
            miss.Date == job.Date;
    }

    private void Load(string folder, BackgroundSubject subject)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var path in Directory.EnumerateFiles(folder, "????-??-??*.json"))
        {
            var fact = Read<BackgroundFact>(path);
            if (fact?.Applies(subject, fact.EventDate) == true) Remember(fact);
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

    private void Remember(BackgroundFact fact)
    {
        lock (gate)
        {
            if (!available.TryGetValue(fact.Subject.Key, out var list))
                available.Add(fact.Subject.Key, list = new List<BackgroundFact>());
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
            current = null;
            request?.Cancel();
        }
    }
}
