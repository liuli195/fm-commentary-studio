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

internal sealed record BackgroundSubject(string Kind, string Name, string Hint, string Question, string Born = null, long GameId = 0)
{
    // The tournament/opponent can help identify a club on the web; neither changes what a club history is about.
    internal string Key => JsonSerializer.Serialize(new { Kind, Name, Question, Born, GameId });
}
internal sealed record BackgroundFact(BackgroundSubject Subject, string EventDate, string Text, string SourceTitle, string Url, DateTime CheckedUtc)
{
    internal bool Applies(BackgroundSubject subject, string date) => subject != null && Subject?.Key == subject.Key && BackgroundScope.ValidDate(date) &&
        BackgroundScope.ValidDate(EventDate) && string.CompareOrdinal(EventDate, date) <= 0 &&
        CheckedUtc != default && CheckedUtc <= DateTime.UtcNow.AddMinutes(1) && string.CompareOrdinal(EventDate, CheckedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) <= 0 &&
        !string.IsNullOrWhiteSpace(Text) && Text.Length <= 300 && !string.IsNullOrWhiteSpace(SourceTitle) &&
        SourceTitle.Length <= 300 && Url?.Length <= 2000 && Uri.TryCreate(Url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && !uri.IsLoopback;
}
internal sealed record BackgroundScope(string Date, BackgroundSubject[] Subjects)
{
    internal static bool ValidDate(string value) => DateTime.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    internal static BackgroundScope For(FixtureDisplayNames? fixture, string date, IReadOnlyList<MatchPlayer> players, SavedMatchHistory saved, LeagueFixture? identity = null)
    {
        var subjects = new List<BackgroundSubject>();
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
                    foreach (var player in players.Where(p => p.Side == side).OrderByDescending(p => p.Captain))
                    {
                        if (Person(player, players, saved) is not { } candidate) continue;
                        subjects.Add(candidate);
                        break;
                    }
                }
            }
        }
        return new(date, subjects.ToArray());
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
    private readonly string directory;
    private readonly BackgroundSearchClient client;
    private readonly Action<string> report;
    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<string, List<BackgroundFact>> available = new();
    private readonly HashSet<(string Subject, string Date)> attempted = new();
    private BackgroundScope current;
    private BackgroundSearchSettings configured;
    private CancellationTokenSource request;
    private DateTime? retryAfter;
    private bool running;
    private bool disposed;

    internal MatchBackground(string directory, BackgroundSearchClient client, Action<string> report)
    {
        this.directory = directory;
        this.client = client;
        this.report = report;
    }

    internal void Prepare(BackgroundScope scope, BackgroundSearchSettings settings)
    {
        lock (gate)
        {
            if (disposed) return;
            if (configured != settings)
            {
                configured = settings;
                retryAfter = null;
                attempted.Clear();
                request?.Cancel();
            }
            if (retryAfter <= DateTime.UtcNow)
            {
                retryAfter = null;
                attempted.Clear();
            }
            current = scope;
            if (running || scope == null || scope.Subjects.All(subject => attempted.Contains((subject.Key, scope.Date))))
                return;
            running = true;
            _ = Task.Run(Process);
        }
    }

    internal BackgroundFact[] Ready(BackgroundScope scope, BackgroundSubject person = null)
    {
        lock (gate)
        {
            if (scope == null) return Array.Empty<BackgroundFact>();
            return scope.Subjects.Where(s => s.Kind != "球员" || s.Key == person?.Key)
                .OrderByDescending(s => s.Kind == "球员").Select(subject => Find(subject, scope.Date))
                .Where(fact => fact != null).Take(3).ToArray();
        }
    }

    private BackgroundFact Find(BackgroundSubject subject, string date) =>
        available.TryGetValue(subject.Key, out var values) ? values.Where(fact => fact.Applies(subject, date))
            .OrderByDescending(fact => fact.EventDate, StringComparer.Ordinal).FirstOrDefault() : null;

    private async Task Process()
    {
        while (true)
        {
            BackgroundSubject subject;
            string date;
            BackgroundSearchSettings settings;
            CancellationTokenSource timeout;
            lock (gate)
            {
                date = current?.Date;
                subject = current?.Subjects.FirstOrDefault(s => attempted.Add((s.Key, date)));
                if (disposed || subject == null)
                {
                    running = false;
                    return;
                }
                settings = configured;
                timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                request = timeout;
            }
            try
            {
                var folder = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(subject.Key))));
                Load(folder, subject);
                lock (gate)
                {
                    if (Find(subject, date) != null)
                    {
                        report($"背景资料复用：{subject.Kind}。");
                        continue;
                    }
                    if (retryAfter > DateTime.UtcNow) continue;
                }
                if (settings == null || timeout.IsCancellationRequested) continue;
                report($"背景搜索发起：{subject.Kind}，{subject.Question}。");
                var fact = await client.Search(subject, date, settings, report, timeout.Token).ConfigureAwait(false);
                if (fact == null)
                {
                    report("背景搜索没有可核实的事实。");
                    continue;
                }
                timeout.Token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, fact.EventDate + ".json");
                var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, JsonSerializer.Serialize(fact));
                    var validated = Read(temporary, subject);
                    if (validated == null || validated != fact) throw new InvalidDataException();
                    File.Move(temporary, target, overwrite: true);
                    Remember(validated);
                    report($"背景资料已就绪：{subject.Kind}。");
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            catch (OperationCanceledException) { report("背景搜索超时或已取消。"); }
            catch (BackgroundSearchRejected error) when ((int?)error.StatusCode is 400 or 401 or 402 or 403 or 404 or 422 or 429)
            {
                var suggested = error.Wait ?? TimeSpan.FromMinutes(5);
                var pause = TimeSpan.FromSeconds(Math.Clamp(suggested.TotalSeconds, 1, 86400));
                lock (gate)
                {
                    if (configured == settings) retryAfter = DateTime.UtcNow + pause;
                }
                report($"背景搜索失败：{(int)error.StatusCode}，其余查询暂缓。");
            }
            catch (HttpRequestException error) { report($"背景搜索失败：{(error.StatusCode is { } s ? ((int)s).ToString() : "网络不可用")}。"); }
            catch (Exception) { report("背景资料读取、响应或保存失败。"); }
            finally
            {
                lock (gate) request = null;
                timeout.Dispose();
            }
        }
    }

    private void Load(string folder, BackgroundSubject subject)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            if (Read(path, subject) is { } fact) Remember(fact);
    }

    private static BackgroundFact Read(string path, BackgroundSubject subject)
    {
        try
        {
            if (new FileInfo(path).Length > 32768) return null;
            var fact = JsonSerializer.Deserialize<BackgroundFact>(File.ReadAllText(path));
            return fact?.Applies(subject, fact.EventDate) == true ? fact : null;
        }
        catch (Exception) { return null; }
    }

    private void Remember(BackgroundFact fact)
    {
        lock (gate)
        {
            if (!available.TryGetValue(fact.Subject.Key, out var list))
                available.Add(fact.Subject.Key, list = new List<BackgroundFact>());
            list.RemoveAll(old => old.EventDate == fact.EventDate);
            list.Add(fact);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            current = null;
            stop.Cancel();
            stop.Dispose();
        }
    }
}
