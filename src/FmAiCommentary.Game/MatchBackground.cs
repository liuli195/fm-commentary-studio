using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record BackgroundSubject(string Kind, string Name, string Hint, string Question, string Born = null, long GameId = 0, string Context = null)
{
    // The tournament/opponent can help identify a club on the web; neither changes what a club history is about.
    internal string Key => Context == null ? JsonSerializer.Serialize(new { Kind, Name, Question, Born, GameId }) :
        JsonSerializer.Serialize(new { Kind, Name, Question, Born, GameId, Context });
    internal bool IsNews => Question == "近期新闻";
}
internal sealed record BackgroundFact(BackgroundSubject Subject, string EventDate, string Text, string SourceTitle, string Url, DateTime CheckedUtc)
{
    internal string EvidenceKey => (Subject.Kind + "/" + Subject.Name + "/" + Subject.Born + "/" + Subject.GameId) +
        "/" + EventDate + "/" + SpokenLine.TextKey(Text);
    internal string TraceId => BaseVoiceCache.VoiceKey(EvidenceKey)[..12];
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
    internal object GameEvidence()
    {
        var confirmed = PublicOnly ? Array.Empty<MatchPlayer>() : Roster.Where(p => BackgroundScope.Person(p, Roster, Saved) != null).ToArray();
        return new { 比赛日期 = Date, 主队 = Team("Home")?.Name, 客队 = Team("Away")?.Name,
            赛事 = Subjects.FirstOrDefault(s => s.Kind == "赛事")?.Name,
            已核实球员 = confirmed.Select(p =>
            {
                var person = Saved.People.First(row => row.PlayerId == p.Id);
                var club = Team(p.Side);
                return new { 球员编号 = p.Id, 姓名 = person.FullName, 出生日期 = person.BirthDate, 游戏内球队 = club?.Name };
            }).ToArray() };
    }

    internal object ArchiveRows() => SavedFacts.Select(row => new
    {
        row.来源, 资料场景 = "球员归档履历", 统计范围 = "该条归档记录的联赛出场", 事件日期 = (string)null, 存档截至 = row.存档日期,
        row.球员编号, row.球员, row.本场球队位置, row.历史球队编号, row.效力过的球队,
        row.该条历史记录的联赛出场数, row.归档年份标记_赛季起止未核实, row.资料键
    });

    internal IEnumerable<Dictionary<string, object>> SavedRows(JsonElement? rows, bool season)
    {
        if (rows is not { ValueKind: JsonValueKind.Array } array) return null;
        var names = Roster.Where(p => p.Id > 0).ToLookup(p => p.Id, p => p.Name);
        return array.EnumerateArray().Select(row =>
        {
            var result = new Dictionary<string, object>
            {
                ["来源"] = "游戏存档", ["资料场景"] = season ? "球员赛季表现" : "历史交锋",
                ["统计范围"] = season ? "本赛季各项赛事合计" : "该场比赛的主客队和比分",
                ["存档截至"] = Saved.SavedDate
            };
            foreach (var field in row.EnumerateObject())
            {
                var label = field.Name switch
                {
                    "PlayerId" => "球员编号", "Club" => "球队", "Starts" => "首发", "Subs" => "替补出场",
                    "Goals" => "进球", "Assists" => "助攻", "Rating" => "平均评分", "Date" => "比赛日期",
                    "Home" => "主队", "Away" => "客队", "HomeGoals" => "主队进球", "AwayGoals" => "客队进球",
                    "Competition" => "赛事", _ => field.Name
                };
                result[label] = field.Value;
            }
            if (season)
            {
                result["事件日期"] = null;
                if (row.TryGetProperty("PlayerId", out var player) && player.ValueKind == JsonValueKind.Number &&
                    player.TryGetInt32(out var id) && names[id].Count() == 1)
                    result["球员"] = names[id].First();
            }
            return result;
        });
    }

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
        }
        return new(date, subjects.ToArray()) { Roster = players, Saved = ValidDate(saved?.SavedDate) && ValidDate(date) && string.CompareOrdinal(saved.SavedDate, date) <= 0 ? saved : null };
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
    private readonly Func<DateTime> utc;
    private readonly object gate = new();
    private bool disposed;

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
    private readonly Dictionary<string, BackgroundSearchSettings> lastModelAttempt = new(StringComparer.Ordinal);
    internal void Prepare(BackgroundScope scope, BackgroundSearchSettings settings)
    {
        lock (gate)
        {
            if (disposed) return;
            var waiting = scope != null && (scope.WaitingForSave ||
                scope.SavedVersionKey != null && !scope.Roster.Any(p => p.Id > 0));
            var changedMatch = scope?.MatchKey != libraryScope?.MatchKey;
            // Cold starts can read the local library before paid organization becomes eligible.
            if (waiting && (changedMatch || !libraryStarted || librarySettings == null)) settings = null;
            if (changedMatch || settings != librarySettings)
            {
                libraryRequest?.Cancel();
                libraryStarted = false;
            }
            var saved = scope?.Saved;
            if (saved != null)
                scope = scope with { SavedFacts = ReferenceEquals(saved, libraryScope?.Saved) && ReferenceEquals(scope.Roster, libraryScope?.Roster)
                    ? libraryScope.SavedFacts : saved.For(scope.Date, scope.Roster) };
            libraryScope = scope;
            librarySettings = settings;
            if (scope == null) return;
            var canonicalKey = library?.CanonicalMatchKey(scope) ?? scope.MatchKey;
            var matchKeys = new[] { canonicalKey, scope.MatchKey, scope.ExactMatchKey };
            var alreadyOrganized = matchKeys.Any(organizedMatches.Contains);
            var sameModelAttempted = settings != null && matchKeys.Any(key => lastModelAttempt.GetValueOrDefault(key) == settings);
            if (alreadyOrganized) organizedMatches.Add(scope.ExactMatchKey);
            if (sameModelAttempted) lastModelAttempt[scope.ExactMatchKey] = settings;
            if (scope.Subjects.Length == 0 || waiting && (settings != null || library != null || libraryStarted)) return;
            if (libraryStarted || settings != null && (alreadyOrganized || sameModelAttempted))
            {
                // A verified same-path save can advance while this fixture already has its selections.
                if (libraryRequest != null || scope.SavedVersionKey == null || scope.SavedVersionKey == scope.Career ||
                    scope.SavedVersionKey == lastVersionAttempt || library?.CareerByVersion.ContainsKey(scope.SavedVersionKey) == true) return;
                settings = null;
            }
            libraryStarted = true;
            lastVersionAttempt = scope.SavedVersionKey;
            if (settings != null)
                foreach (var key in matchKeys) lastModelAttempt[key] = settings;
            var stop = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            libraryRequest = stop;
            _ = Task.Run(() => PrepareLibrary(scope, settings, stop, waiting));
        }
    }

    private async Task PrepareLibrary(BackgroundScope scope, BackgroundSearchSettings settings, CancellationTokenSource stop, bool loadOnly)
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
            if (loadOnly) return;
            var updated = previous.WithVersion(scope);
            BackgroundRevision revision = null;
            var keptPreviousSelection = false;
            var existingCount = 0;
            if (settings != null)
            {
                var existing = updated.Relevant(scope);
                existingCount = existing.Length;
                revision = await client.Organize(scope, existing, settings, utc(), report, stop.Token).ConfigureAwait(false);
                updated = updated.Apply(scope, revision, utc(), out keptPreviousSelection);
            }
            else if (ReferenceEquals(updated, previous)) return;
            var organized = revision != null && (!keptPreviousSelection || revision.SearchDeclined);
            updated.Save(directory, commit =>
            {
                lock (gate)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    if (disposed || libraryScope?.MatchKey != scope.MatchKey || !scope.SaveStillCurrent)
                        throw new OperationCanceledException();
                    library = commit();
                    if (organized)
                    {
                        organizedMatches.Add(library.CanonicalMatchKey(scope));
                        organizedMatches.Add(scope.MatchKey);
                        organizedMatches.Add(scope.ExactMatchKey);
                        organizedMatches.Add(libraryScope.ExactMatchKey);
                    }
                }
            });
            if (revision == null) report("已记录本次确认保存的背景库版本。");
            else if (!organized) report("本次背景整理未取得结果，沿用已有资料。");
            else report($"本场背景整理完成：原有相关条目 {existingCount}，模型返回通用编号 {revision.General.Length} 个，球员清单 {revision.ByPlayer.Count} 份。");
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

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            libraryRequest?.Cancel();
        }
    }
}
