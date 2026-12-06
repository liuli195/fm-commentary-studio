using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace FmAiCommentary;

internal sealed record LibraryEntry(string Id, string Kind, string Subject, string Text, string Source, string Title,
    string Url, string GameDate, string SaveDate, string EventDate, string PublishedDate, string Freshness,
    DateTime CheckedUtc, DateTime SavedUtc, string Career)
{
    public string Topic { get; init; }

    // Some older files named the web publication title explicitly.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string SourceTitle { get => null; init { if (Title == null) Title = value; } }

    internal string ForWriter()
    {
        var dates = new List<string>(2);
        if (Source == "game")
        {
            if (!string.IsNullOrWhiteSpace(GameDate)) dates.Add("游戏事件" + GameDate);
            if (!string.IsNullOrWhiteSpace(SaveDate)) dates.Add("存档截至" + SaveDate);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(EventDate)) dates.Add("现实事件" + EventDate);
            if (!string.IsNullOrWhiteSpace(PublishedDate)) dates.Add((dates.Count == 0 ? "现实报道发布" : "发布") + PublishedDate);
        }
        var reference = dates.Count == 0 ? (Source == "game" ? "存档资料" : "现实资料") : string.Join("，", dates);
        return string.IsNullOrWhiteSpace(Topic) ? $"（{reference}）{Text}" : $"（{reference}）{Topic}：{Text}";
    }

    public string SavedVersionKey { get; init; }
    public long SaveRevision { get; init; }
    public BackgroundSubject LegacySubject { get; init; }
}
internal sealed record BackgroundSelection(string[] General, Dictionary<int, string[]> Players);
internal sealed record LibraryChange(string Action, string Id, string Subject, string Topic, string Text, string Source, string Title,
    string Url, string Freshness)
{
    internal static Uri SourceAddress(string url) => Uri.TryCreate(url, UriKind.Absolute, out var address) &&
        address.Scheme is "http" or "https" && address.Host.Length > 0 && address.UserInfo.Length == 0 ? address : null;

    internal bool HasSource(bool searched) => Source != "web" || searched && SourceAddress(Url) != null;
}
internal sealed record BackgroundRevision(LibraryChange[] Players, LibraryChange[] Teams, LibraryChange[] Competitions,
    string[] General, Dictionary<int, string[]> ByPlayer)
{
    internal IEnumerable<LibraryChange> Changes() => (Players ?? Array.Empty<LibraryChange>())
        .Concat(Teams ?? Array.Empty<LibraryChange>()).Concat(Competitions ?? Array.Empty<LibraryChange>());
    internal const int MaxEntryCharacters = 100;

    internal bool WithinProseBudget(bool searched)
    {
        var total = 0;
        foreach (var row in Changes().Where(r => (r?.Action is "add" or "replace") && r.HasSource(searched)))
        {
            var length = row.Text?.EnumerateRunes().Count() ?? 0;
            total += length;
            if (length > MaxEntryCharacters || total > 400) return false;
        }
        return true;
    }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool GameOnlyRecovery { get; init; }
    internal bool PreservePreviousWebSelection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool PreserveGeneralForPlayerSupplement { get; init; }
    public string[] Checked { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool Searched { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool ToolFailed { get; init; }
    internal bool SearchDeclined { get; init; }
}
internal sealed record BackgroundLibrary(Dictionary<string, LibraryEntry> Entries, Dictionary<string, BackgroundSelection> Matches)
{
    [System.Text.Json.Serialization.JsonIgnore]
    private bool RestoredPrevious { get; init; }

    public Dictionary<string, string> CareerByVersion { get; init; } = new();

    internal BackgroundLibrary WithVersion(BackgroundScope scope)
    {
        if (scope.SavedVersionKey == null || scope.Career == null || scope.SavedVersionKey == scope.Career ||
            CareerByVersion.ContainsKey(scope.SavedVersionKey)) return this;
        var origin = CareerByVersion.GetValueOrDefault(scope.Career, scope.Career);
        return this with { CareerByVersion = new(CareerByVersion) { [scope.SavedVersionKey] = origin } };
    }

    private string Origin(BackgroundScope scope) => scope.Career == null ? null : CareerByVersion.GetValueOrDefault(scope.Career, scope.Career);

    internal string CanonicalMatchKey(BackgroundScope scope) => (scope with { Career = Origin(scope) }).MatchKey;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Subject(BackgroundSubject subject) => subject.GameId > 0 ? subject.GameId.ToString(System.Globalization.CultureInfo.InvariantCulture) : subject.Name;

    internal static Dictionary<string, HashSet<string>> Objects(BackgroundScope scope) => new()
    {
        ["player"] = scope.Roster.Where(p => p.Id > 0).Select(p => p.Id.ToString()).ToHashSet(),
        ["team"] = scope.Subjects.Where(s => s.Kind == "球队").Select(Subject).ToHashSet(),
        ["competition"] = scope.Subjects.Where(s => s.Kind == "赛事").Select(Subject).ToHashSet()
    };

    internal LibraryEntry[] Relevant(BackgroundScope scope)
    {
        var objects = Objects(scope);
        var origin = Origin(scope);
        var relevant = new List<LibraryEntry>();
        foreach (var row in Entries.Values)
        {
            var entry = row;
            if (entry.LegacySubject is { } old)
            {
                if (old.Kind == "球员")
                {
                    var people = (scope.Saved?.People ?? Array.Empty<SavedPersonIdentity>())
                        .Where(p => p.FullName == old.Name && p.BirthDate == old.Born).Take(2).ToArray();
                    if (people.Length != 1) continue;
                    entry = entry with { Subject = people[0].PlayerId.ToString() };
                }
                else if (old.Question == "双方交锋往事" || old.Kind == "比赛")
                {
                    if (old.Key != scope.Opponents()?.Key && old.Key != scope.Fixture()?.Key) continue;
                    entry = entry with { Subject = Subject(scope.Team("Home")) };
                }
                else
                {
                    var match = scope.Subjects.Where(s => s.Kind == old.Kind &&
                        (old.GameId > 0 && s.GameId > 0 ? old.GameId == s.GameId : old.Name == s.Name)).Take(2).ToArray();
                    if (match.Length != 1) continue;
                    entry = entry with { Subject = Subject(match[0]) };
                }
            }
            if (objects.TryGetValue(entry.Kind, out var keys) && keys.Contains(entry.Subject) &&
                (entry.Source == "game" ? ((entry.Career == scope.Career || entry.Career != null && CareerByVersion.GetValueOrDefault(entry.Career, entry.Career) == origin) && entry.SaveRevision <= scope.SaveRevision ||
                    entry.SavedVersionKey != null && entry.SavedVersionKey == scope.SavedVersionKey) : entry.Kind != "player" ||
                scope.Roster.Any(p => p.KnownRealPlayer && p.Id.ToString() == entry.Subject))) relevant.Add(entry);
        }
        return relevant.ToArray();
    }

    internal IEnumerable<string> Select(BackgroundScope scope, int player, IEnumerable<string> saved)
    {
        var relevant = Relevant(scope).ToDictionary(e => e.Id);
        var playerEntries = relevant.Values.Where(e => e.Kind == "player" && player > 0 && e.Subject == player.ToString());
        if (Matches.TryGetValue(scope.MatchKey, out var selection) || Matches.TryGetValue(CanonicalMatchKey(scope), out selection))
        {
            if (selection.Players.TryGetValue(player, out var priority))
                return priority.Concat(selection.General).Distinct().Where(relevant.ContainsKey).Select(id => relevant[id].ForWriter());
            var general = selection.General.Where(relevant.ContainsKey).Select(id => relevant[id]);
            return playerEntries.Select(e => e.ForWriter()).Concat(saved).Concat(general.Select(e => e.ForWriter())).Distinct();
        }
        return playerEntries.Select(e => e.ForWriter()).Concat(saved).Concat(relevant.Values.Where(e => e.Kind != "player").Select(e => e.ForWriter()));
    }

    internal BackgroundLibrary Apply(BackgroundScope scope, BackgroundRevision revision, DateTime now, out bool keptPreviousSelection)
    {
        keptPreviousSelection = false;
        if (revision.Players == null || revision.Teams == null || revision.Competitions == null ||
            revision.General == null || revision.ByPlayer == null)
            throw new InvalidDataException("背景整理回复缺少变更或选材清单。");
        if (!revision.WithinProseBudget(revision.Searched)) throw new InvalidDataException("背景整理正文超过字数。");
        if (revision.ToolFailed && revision.Players.Length == 0 && revision.Teams.Length == 0 &&
            revision.Competitions.Length == 0 && revision.General.Length == 0 && revision.ByPlayer.Count == 0)
        {
            keptPreviousSelection = true;
            return WithVersion(scope);
        }
        var entries = new Dictionary<string, LibraryEntry>(Entries);
        var previousEntries = Relevant(scope);
        var known = previousEntries.ToDictionary(e => e.Id, e => e.Id);
        var objects = Objects(scope);
        var changed = new HashSet<string>();
        var missingWebEvidence = revision.ToolFailed;
        foreach (var (kind, changes) in new[] { ("player", revision.Players), ("team", revision.Teams), ("competition", revision.Competitions) })
        foreach (var row in changes)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Id) || !changed.Add(row.Id))
                throw new InvalidDataException("背景变更编号缺失或重复。");
            var existing = entries.GetValueOrDefault(row.Id);
            if (row.Action == "add" ? known.ContainsKey(row.Id) || existing != null :
                row.Action is not ("replace" or "remove") || !known.ContainsKey(row.Id) || existing?.Kind != kind)
                throw new InvalidDataException("背景变更引用了无效编号。");
            if (row.Action != "add" && revision.PreservePreviousWebSelection && existing?.Source == "web")
                continue;
            if (row.Action == "remove")
            {
                entries.Remove(row.Id);
                known.Remove(row.Id);
                continue;
            }
            if (!row.HasSource(revision.Searched))
            {
                missingWebEvidence |= !revision.Searched;
                continue;
            }
            if (string.IsNullOrWhiteSpace(row.Topic) || string.IsNullOrWhiteSpace(row.Text) || row.Subject == null || !objects[kind].Contains(row.Subject) ||
                row.Source is not ("game" or "web") || row.Source == "game" && scope.Saved == null ||
                kind == "player" && row.Source == "web" && !scope.Roster.Any(p => p.KnownRealPlayer && p.Id.ToString() == row.Subject) ||
                row.Source == "web" && row.Freshness is not (null or "recent" or "long"))
                throw new InvalidDataException("背景正文、对象或来源格式错误。");
            var id = row.Action == "add" ? Guid.NewGuid().ToString("N") : row.Id;
            known[row.Id] = id;
            var game = row.Source == "game";
            var sameWebSource = !game && existing?.Source == "web" && existing.Url == row.Url;
            entries[id] = new(id, kind, row.Subject, row.Text, row.Source,
                game ? null : row.Title ?? (sameWebSource ? existing.Title : null), game ? null : row.Url, null,
                game ? scope.Saved.SavedDate : null, null, null,
                game ? null : row.Freshness ?? (sameWebSource ? existing.Freshness : null) ?? "recent", now, now, game ? Origin(scope) : null)
                { Topic = row.Topic, SaveRevision = game ? scope.SaveRevision : 0, SavedVersionKey = game ? scope.SavedVersionKey : null };
        }

        if (revision.Searched)
            foreach (var id in revision.Checked ?? Array.Empty<string>())
                if (id != null && known.TryGetValue(id, out var stable) && entries[stable].Source == "web")
                    entries[stable] = entries[stable] with { CheckedUtc = now, SavedUtc = now };
        string[] Resolve(string[] ids) => (ids ?? Array.Empty<string>()).Where(id => id != null && known.ContainsKey(id))
            .Select(id => known[id]).Distinct().ToArray();
        var general = Resolve(revision.General);
        var byPlayer = revision.ByPlayer.Where(pair => objects["player"].Contains(pair.Key.ToString()))
            .Select(pair => KeyValuePair.Create(pair.Key, Resolve(pair.Value)))
            .Where(pair => !revision.GameOnlyRecovery || pair.Value.Length > 0).ToDictionary(pair => pair.Key, pair => pair.Value);
        if (missingWebEvidence && general.Length == 0 && byPlayer.Values.All(ids => ids.Length == 0))
        {
            keptPreviousSelection = true;
            return (this with { Entries = entries }).WithVersion(scope);
        }
        if (!Matches.TryGetValue(scope.MatchKey, out var previous))
            Matches.TryGetValue(CanonicalMatchKey(scope), out previous);
        if (revision.GameOnlyRecovery && previous != null)
        {
            string[] KeepSelected(string[] selected, string[] earlier) => selected.Concat(Resolve(earlier)).Distinct().ToArray();
            general = KeepSelected(general, previous.General);
            foreach (var pair in previous.Players.Where(p => objects["player"].Contains(p.Key.ToString())))
            {
                var retained = byPlayer.TryGetValue(pair.Key, out var selected) ? KeepSelected(selected, pair.Value) : Resolve(pair.Value);
                if (retained.Length > 0) byPlayer[pair.Key] = retained;
            }
        }
        if (revision.PreservePreviousWebSelection)
        {
            string[] KeepWeb(string[] selected, string[] earlier) => selected.Concat(
                Resolve(earlier).Where(id => entries[id].Source == "web")).Distinct().ToArray();
            var priorGeneral = previous?.General ?? previousEntries.Where(entry => entry.Kind != "player").Select(entry => entry.Id).ToArray();
            general = KeepWeb(general, priorGeneral);
            var existingPlayerSelections = previous?.Players ?? new Dictionary<int, string[]>();
            foreach (var id in byPlayer.Keys.Concat(existingPlayerSelections.Keys).Distinct().ToArray())
            {
                var player = id.ToString();
                if (!objects["player"].Contains(player)) continue;
                var earlier = existingPlayerSelections.GetValueOrDefault(id) ??
                    previousEntries.Where(entry => entry.Kind == "player" && entry.Subject == player).Select(entry => entry.Id).ToArray();
                var retained = KeepWeb(byPlayer.GetValueOrDefault(id) ?? Array.Empty<string>(), earlier);
                if (retained.Length > 0) byPlayer[id] = retained;
            }
        }
        var playerSupplement = revision.PreserveGeneralForPlayerSupplement && revision.General.Length == 0 &&
            revision.Teams.Length == 0 && revision.Competitions.Length == 0 && revision.Players.Length > 0 &&
            revision.Players.All(row => row is { Source: "game", Action: "add" or "replace" });
        if (!revision.GameOnlyRecovery && general.Length == 0 && (missingWebEvidence || playerSupplement || revision.General.Length > 0))
        {
            var retained = previous?.General ?? (missingWebEvidence || playerSupplement
                ? previousEntries.Where(e => e.Kind != "player").Select(e => e.Id).ToArray() : Array.Empty<string>());
            general = Resolve(retained);
        }
        if (missingWebEvidence && !revision.GameOnlyRecovery)
        {
            foreach (var id in byPlayer.Where(pair => pair.Value.Length == 0).Select(pair => pair.Key).ToArray())
                byPlayer.Remove(id);
            if (previous != null)
                foreach (var pair in previous.Players.Where(p => objects["player"].Contains(p.Key.ToString())))
                    byPlayer.TryAdd(pair.Key, Resolve(pair.Value));
        }
        var matches = new Dictionary<string, BackgroundSelection>(Matches)
        {
            [scope.MatchKey] = new(general, byPlayer)
        };
        if (scope.SavedVersionKey != null && scope.SavedVersionKey != scope.Career)
        {
            var exact = scope with { Career = scope.SavedVersionKey };
            matches[exact.MatchKey] = matches[scope.MatchKey];
        }
        return (this with { Entries = entries, Matches = matches }).WithVersion(scope);
    }

    internal static BackgroundLibrary Load(string folder, Action<string> report)
    {
        var path = Path.Combine(folder, "library.json");
        foreach (var candidate in new[] { path, path + ".previous" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var library = JsonSerializer.Deserialize<BackgroundLibrary>(File.ReadAllText(candidate), Json);
                if (library?.CareerByVersion == null || library.Entries == null || library.Matches == null || library.Entries.Any(p => p.Value?.Id != p.Key) ||
                    library.Matches.Values.Any(v => v?.General == null || v.Players == null || v.Players.Values.Any(x => x == null)))
                    throw new InvalidDataException();
                return library with { RestoredPrevious = candidate != path };
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
            { report("背景库读取失败，尝试上一版本。"); }
        }
        if (File.Exists(path) || File.Exists(path + ".previous")) throw new InvalidDataException("无法读取已有背景库，保留原文件。");
        var entries = new Dictionary<string, LibraryEntry>();
        if (Directory.Exists(folder))
        foreach (var dir in Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d).Length == 64))
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            var selection = Path.GetFileName(file) == "selection.json";
            if (!selection && !char.IsDigit(Path.GetFileName(file)[0])) continue;
            try
            {
                var raw = File.ReadAllText(file);
                var legacy = selection ? JsonSerializer.Deserialize<BackgroundFact[]>(JsonSerializer.Deserialize<string>(raw)) :
                    new[] { JsonSerializer.Deserialize<BackgroundFact>(raw) };
                foreach (var fact in legacy ?? Array.Empty<BackgroundFact>())
                {
                    if (fact?.Subject == null || string.IsNullOrWhiteSpace(fact.Text)) continue;
                    var kind = fact.Subject.Kind switch { "球队" or "比赛" => "team", "球员" => "player", "赛事" => "competition", _ => null };
                    if (kind == null) continue;
                    var id = fact.TraceId;
                    entries[id] = new(id, kind, Subject(fact.Subject), fact.Text, "web", fact.SourceTitle, fact.Url,
                        null, null, fact.EventDate, null, fact.Subject.IsNews ? "recent" : "long", fact.CheckedUtc, fact.CheckedUtc, null) { LegacySubject = fact.Subject };
                }
            }
            catch (Exception e) when (e is IOException or JsonException or ArgumentException or UnauthorizedAccessException)
            { report("旧背景条目无法转换，已保留原文件。"); }
        }
        return new(entries, new());
    }

    internal void Save(string folder, Action<Func<BackgroundLibrary>> publish)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "library.json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, this, Json);
                file.Flush(true);
            }
            publish(() =>
            {
                if (File.Exists(path)) File.Replace(temp, path, RestoredPrevious ? null : path + ".previous");
                else File.Move(temp, path);
                return this with { RestoredPrevious = false };
            });
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
