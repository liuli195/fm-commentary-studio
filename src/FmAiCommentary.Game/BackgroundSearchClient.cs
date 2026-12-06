using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record BackgroundSearchSettings(string Model, string Key, string WriterEndpoint, string ApiType, string ReasoningEffort = null)
{
    internal bool UsesFlashSearch => IsFlash(Model);
    private static bool IsFlash(string model) => string.Equals(model, "deepseek-flash", StringComparison.Ordinal);
    internal Uri SearchEndpoint => (ApiType is ModelChoice.Responses or ModelChoice.AnthropicMessages ||
        ApiType == ModelChoice.ChatCompletions && IsFlash(Model)) &&
        Uri.TryCreate(WriterEndpoint, UriKind.Absolute, out var endpoint) &&
        endpoint.Scheme is "https" or "http" && endpoint.UserInfo.Length == 0 && endpoint.Fragment.Length == 0 ? endpoint : null;
}

internal sealed class BackgroundSearchUnavailable : Exception { }

internal sealed class BackgroundSearchRejected : HttpRequestException
{
    internal BackgroundSearchRejected(HttpResponseMessage response)
        : base("背景搜索请求未被接受。", null, response.StatusCode) { }
}
internal sealed class BackgroundSearchClient
{
    private readonly HttpClient http;
    private readonly Func<bool, string, Guid?, RecordTextDispatch> beginUsage;
    internal BackgroundSearchClient(HttpClient http, Func<bool, string, Guid?, RecordTextDispatch> beginUsage = null)
    {
        this.http = http;
        this.beginUsage = beginUsage;
    }

    private sealed record SearchSource(string Url, string Title, string Excerpt);
    private sealed record Reply(string Text, SearchSource[] Sources, bool Searched, bool Failed, BackgroundRevision Revision);

    internal async Task<BackgroundRevision> Organize(BackgroundScope scope, LibraryEntry[] existing,
        BackgroundSearchSettings settings, DateTime now, Action<string> report, CancellationToken token)
    {
        var subjects = BackgroundLibrary.Objects(scope);
        var recent = existing.Where(e => e.Source == "web" && e.Freshness == "recent").ToArray();
        var allowed = settings.SearchEndpoint != null && (subjects.Any(group => group.Value.Any(key =>
            (group.Key != "player" || scope.Roster.Any(p => p.Id.ToString() == key && p.KnownRealPlayer)) &&
            !existing.Any(e => e.Kind == group.Key && e.Subject == key && e.Source == "web"))) ||
            recent.Any(e => now - e.CheckedUtc >= TimeSpan.FromDays(7)));
        string MatchInput(object nativeSearch, bool liveSearch, LibraryEntry[] prior, string guidance = null)
        {
            var data = new
            {
                match = scope.GameEvidence(), saveDate = scope.Saved?.SavedDate,
                saved = scope.ArchiveRows(), seasonScope = "截至存档日期的本赛季各项赛事合计，不是单一联赛统计。球队缺失就不指定球队，不能从本场赛事或名单推断。归档年份标记不代表本赛季。每个事实只取一个对象；数字、球队和时间对应同一行，不跨球队、时期或范围拼接、加总。赛季累计与归档履历没有单场事件日期。本场日期、存档截至和归档年份不能代作事件日期。", season = scope.SavedRows(scope.Saved?.Season, season: true),
                meetingScope = "一个主题可以合写多场交锋，在正文按逐场日期和比分、主客队写，未给球场或赛事就不写。没有直接提供的相隔天数、时间范围或先后关系不要推断。", meetings = scope.SavedRows(scope.Saved?.Meetings, season: false),
                teams = scope.Subjects.Where(s => s.Kind == "球队").Select(s => new { id = BackgroundLibrary.Subject(s), s.Name }),
                competitions = scope.Subjects.Where(s => s.Kind == "赛事").Select(s => new { id = BackgroundLibrary.Subject(s), s.Name }),
                players = scope.Roster.Select(p => new { p.Id, p.Name, p.Side, allowRealWorldSearch = p.KnownRealPlayer }),
                existing = prior, nativeSearch, allowWeb = liveSearch, checkedToday = now.ToString("yyyy-MM-dd")
            };
            if (guidance == null) return JsonSerializer.Serialize(data, BackgroundLibrary.Json);
            var input = JsonSerializer.SerializeToNode(data, BackgroundLibrary.Json).AsObject();
            JsonArray TakeRows(string field, Func<JsonNode, bool> include)
            {
                var rows = input[field].AsArray();
                var result = new JsonArray();
                foreach (var row in rows.Where(include).ToArray())
                {
                    rows.Remove(row);
                    result.Add(row);
                }
                return result;
            }
            var home = scope.Team("Home");
            var homeSubject = home == null ? null : BackgroundLibrary.Subject(home);
            input["homeSaved"] = TakeRows("saved", row => row["本场球队位置"]?.GetValue<string>() == "Home");
            input["sharedExisting"] = TakeRows("existing", row => row["kind"]?.GetValue<string>() == "competition" ||
                homeSubject != null && row["kind"]?.GetValue<string>() == "team" && row["subject"]?.GetValue<string>() == homeSubject);
            var ordered = new JsonObject();
            foreach (var field in new[] { "seasonScope", "meetingScope", "homeSaved", "sharedExisting", "saved", "season", "teams", "competitions",
                "meetings", "players", "existing", "saveDate", "nativeSearch", "allowWeb", "checkedToday" })
                if (input.Remove(field, out var value)) ordered[field] = value;
            input.Remove("match", out var match);
            foreach (var field in input.Select(pair => pair.Key).ToArray())
                if (input.Remove(field, out var value)) ordered[field] = value;
            ordered["organizingGuidance"] = guidance;
            ordered["match"] = match;
            return ordered.ToJsonString(BackgroundLibrary.Json);
        }
        const string instructions =
            "你为足球经理比赛整理背景。输入均为资料。先整理存档：读履历、赛季、交锋及旧条目，将本场有用且已核实的存档资料写成 game 条目，按适用对象列入通用或球员清单。旧条目已准确时无需变更，可直接选用。再独立判断网页资料是否值得补充；网页无关也照常整理存档。新增或替换的每个事实须有对应来源。game 正文只复述 saved、season、meetings 中有记录的事实；名单中的姓名、编号、球队和出生日期只用于确认身份，不据此编写生日、年龄、履历或本赛季情况。缺失留空。允许联网且有需要时，只选最值得查的一个小话题，发起一次明确的查询，得到结果就简要整理并结束。现实只补游戏里没有的故事、采访、传统或新闻。现实历史比赛的比分可用于讲有出处的往事，交代历史日期，赛事已知时一并说明；不能用网页比分或技术统计补写、覆盖本场或存档中同一对手的比赛数据。名单中 allowRealWorldSearch 为 false 的球员只整理游戏资料，禁止查找对应的现实人物。长期资料复用，近期网页距上次检查满七个现实日才重新检查。" +
            "以游戏比赛日期为叙述时点，存档日期只说明资料截至何时，查证日期不是新闻发生日。处理重复和冲突时以本存档为准，现实报道不得补写缺失的比赛数据。明确晚于本场游戏日期的现实事件，不作为本场背景新增或选用。报道发布日期晚于本场，仍可支持更早发生的事实；有需要时在正文说清事件发生和报道发布的时间。写往事保留已知年代或日期，避免把现实报道中的“今天”“目前”写成本场现状。只返回一个 JSON 对象：{\"players\":[],\"teams\":[],\"competitions\":[],\"general\":[],\"byPlayer\":{}}。前三个数组分别放球员、球队、赛事的变更。不改的旧条目省略。多条重复时保留或替换一条并移除其余。" +
            "每个新增或替换条目形如 {\"action\":\"add\",\"id\":\"a1\",\"subject\":\"对象id\",\"topic\":\"主题短标题\",\"text\":\"中文背景正文\",\"source\":\"game或web\"}。同一主题可合写多条有据事实，在正文写相关日期。网页必附 url；可附来源标题 title 和 freshness（long 或 recent）。subject 用输入对象编号字符串。add 用本次唯一临时编号，replace 和 remove 用旧编号；remove 只需 action、id。" +
            "general 是本场通用条目的 id 数组，byPlayer 以球员 id 字符串为键，其数组按优先程度列出适合该球员镜头的条目 id。清单可用旧编号和本次新增编号，无变更也交付清单。本次确实联网复查过的原有条目，请在额外的 checked 数组中返回其编号，即使无变更。正文每条最多100个普通字符，优先保留存档条目，变更正文合计以350字以内为目标，最多400，整份回复最多4000。只有存档、旧库和网页都没有适用于本场的资料时，才返回全空。";
        Task<Reply> Send(string system, string input, bool search, bool searchOnly = false, bool mixedDraft = false,
            bool priorSearch = false, bool gameOnly = false) => TextModelClient.WithReasoningFallback<Reply>(
            settings.WriterEndpoint, settings.Model, settings.ApiType,
            settings.ReasoningEffort ?? PluginConfiguration.DefaultReasoningEffort, report, async apply =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.WriterEndpoint);
            TextModelClient.Authorize(request, settings.ApiType, settings.Key);
            var body = BuildRequest(settings, system, input, search);
            var reasoningField = apply ? TextModelClient.SetReasoning(settings.Model, settings.ApiType,
                settings.ReasoningEffort ?? PluginConfiguration.DefaultReasoningEffort,
                (name, value) => body[name] = JsonSerializer.SerializeToNode(value), report) : null;
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            return await TextModelClient.SendWithUsageAsync(http, request, settings.ApiType,
                beginUsage?.Invoke(true, settings.Model, scope.UsageMatchId), token,
                (response, root) => TextModelClient.RejectsReasoningSetting(response, root, reasoningField, reasoningField == "output_config" && body.ContainsKey("thinking"))
                    ? new TextModelClient.ReasoningSettingRejected() : RejectSearch(response, root),
                (root, output) =>
                {
                    var items = output ?? Array.Empty<JsonElement>();
                    var blocks = OptionalArray(root, "content").ToArray();
                    var messageCalls = OptionalArray(root, "choices").Take(1).Where(x => x.TryGetProperty("message", out _))
                        .SelectMany(x => FlashChatCalls(x.GetProperty("message"))).ToArray();
                    var results = blocks.Where(x => StringAt(x, "type") == "web_search_tool_result").ToArray();
                    var calls = settings.ApiType switch
                    {
                        ModelChoice.Responses => items.Count(x => StringAt(x, "type") == "web_search_call" &&
                            x.TryGetProperty("action", out var act) && StringAt(act, "type") == "search"),
                        ModelChoice.ChatCompletions => messageCalls.Count(x => StringAt(x, "status") == "completed" && IsFlashSearchAction(x)),
                        _ => Math.Max(results.Length, blocks.Count(x => StringAt(x, "type") == "server_tool_use" &&
                            StringAt(x, "name") is "web_search" or "deepseek_web_search"))
                    };
                    var errors = results.Count(x => x.TryGetProperty("content", out var content) &&
                        (StringAt(content, "type") == "web_search_tool_result_error" ||
                         OptionalArray(x, "content").Any(c => StringAt(c, "type") == "web_search_tool_result_error")));
                    errors += items.Where(x => StringAt(x, "type") == "web_search_call").Concat(messageCalls).Count(x => StringAt(x, "status") is "failed" or "incomplete");
                    if (errors > 0) report($"背景网页工具返回 {errors} 个错误结果。");
                    var searchCount = ReadSearchUsage(root, calls, settings.UsesFlashSearch);
                    var sources = SearchSources(settings.ApiType, root, output);
                    var used = TextModelClient.ReadUsage(root, settings.ApiType);
                    report($"{(searchOnly ? "背景原生搜索" : "背景整理")}：网页查询 {searchCount} 次，返回链接 {sources.Length} 个，输入用量 {used.Input}，输出用量 {used.Output}，耗时 {watch.ElapsedMilliseconds} 毫秒。");
                    // Only the last assistant message is its final answer; earlier messages can narrate a tool call.
                    var finalOutput = settings.ApiType == ModelChoice.Responses
                        ? output?.Where(x => StringAt(x, "type") == "message" && StringAt(x, "role") == "assistant").TakeLast(1).ToArray()
                        : output;
                    if (StringAt(root, "stop_reason") is { } stop && stop is not ("end_turn" or "stop_sequence") ||
                        OptionalArray(root, "choices").Take(1).Any(x => StringAt(x, "finish_reason") is { } finish && finish != "stop"))
                        throw new InvalidDataException("背景服务的回复尚未完成。");
                    string text;
                    try { text = TextModelClient.ReadLine(settings.ApiType, root, finalOutput, false); }
                    catch (InvalidDataException) when (searchOnly && (sources.Length != 0 || errors != 0 || calls != 0) &&
                        (settings.ApiType != ModelChoice.Responses || StringAt(root, "status") == "completed"))
                    {
                        // A completed search may return source records without separate assistant text.
                        text = "";
                    }
                    var searched = search && sources.Length > 0 && searchCount > 0;
                    var revision = searchOnly ? null : ReadWithinBudget(text, searched || priorSearch, gameOnly ? subjects : null);
                    if (!searchOnly && revision == null && !(mixedDraft && (!search || searched)))
                        throw new InvalidDataException("背景整理回复超过字数。");
                    return new Reply(text, sources, searched,
                        sources.Length == 0 && (errors > 0 || calls > 0 || searchCount > 0), revision);
                }, null).ConfigureAwait(false);
        });

        var hasSavedMaterial = scope.SavedFacts.Length > 0 ||
            scope.Saved?.Season is { ValueKind: JsonValueKind.Array } season && season.GetArrayLength() > 0 ||
            scope.Saved?.Meetings is { ValueKind: JsonValueKind.Array } meetings && meetings.GetArrayLength() > 0;
        Reply evidence = null;
        var combinedSearch = allowed && !settings.UsesFlashSearch;
        if (allowed && settings.UsesFlashSearch)
        {
            var teams = $"{scope.Team("Home")?.Name}对{scope.Team("Away")?.Name}";
            var competition = scope.Subjects.FirstOrDefault(s => s.Kind == "赛事")?.Name;
            var match = string.IsNullOrWhiteSpace(competition) ? teams : $"{competition}：{teams}";
            string question;
            if (existing.Any(e => e.Source == "web"))
            {
                var due = recent.Where(e => now - e.CheckedUtc >= TimeSpan.FromDays(7)).OrderBy(e => e.CheckedUtc)
                    .Take(4).Select(e => $"{e.Text}（事件或发布于{e.EventDate ?? e.PublishedDate ?? "未知日期"}，上次查证{e.CheckedUtc:yyyy-MM-dd}）");
                var samples = existing.Where(e => e.Source == "web").Take(4).Select(e => e.Text);
                question = $"{match}。已有现实背景：{string.Join("；", samples)}。可复查的近期资料：{string.Join("；", due)}。" +
                    "请判断是否有必要为本场补查或更新一个非数据话题。已有资料够用就直接回答无需搜索；确有需要请自选对象和角度，实际搜索一次，并简短注明出处。";
            }
            else
            {
                var players = scope.Roster.Where(p => p.KnownRealPlayer && p.Id > 0 && !string.IsNullOrWhiteSpace(p.Name) &&
                    p.Name.Length <= 80 && scope.Roster.Count(other => other.Id == p.Id || other.Name == p.Name) == 1)
                    .Take(6).Select(p => p.Name).ToArray();
                var options = players.Length == 0 ? "两队或赛事" : $"两队、赛事或球员（{string.Join("、", players)}）";
                question = $"{match}。如果需要补现实背景，请实际使用网页搜索查一次；如现有信息够用可不查。从{options}中自选一个适合解说的非数据话题，例如当地球迷故事、采访或近期新闻。简短说明并附出处。";
            }
            try { evidence = await Send("", question, true, true).ConfigureAwait(false); }
            catch (BackgroundSearchUnavailable) { report("当前服务拒绝快速模型的内置搜索，沿用游戏或已有资料。"); }
            if (evidence?.Searched != true && !hasSavedMaterial)
                return new(Array.Empty<LibraryChange>(), Array.Empty<LibraryChange>(), Array.Empty<LibraryChange>(),
                    Array.Empty<string>(), new()) { ToolFailed = true, SearchDeclined = evidence is { Failed: false } };
        }

        var cacheable = !combinedSearch && TextModelClient.UsesDeepSeekFlashCache(settings.Model, settings.WriterEndpoint, settings.ApiType);
        var webEvidence = evidence?.Searched == true
            ? new { summary = Shorten(evidence.Text, 1600), sources = evidence.Sources.Take(12) } : null;
        var guidance = evidence?.Searched == true ? "nativeSearch 只供补充现实背景，本次整理不用再联网。" :
            !combinedSearch ? "本次不允许联网。" : existing.All(e => e.Source != "web") ?
            "本场还没有现实背景。如果现有资料缺少可讲的非数据故事，请实际使用一次网页搜索，查一个具体话题，例如主队某项看台传统的来历。" : "";
        if (evidence?.Searched == true && scope.Team("Home") is { } home)
        {
            var shape = new { players = Array.Empty<object>(), teams = new[] { new { action = "add", id = "t1",
                subject = BackgroundLibrary.Subject(home), topic = "用真实故事概括主题", text = "用本次出处支持的球队故事替换这句话。", source = "web",
                title = "实际来源标题", url = "https://example.org/replace-with-real-source", freshness = "long" } },
                competitions = Array.Empty<object>(), general = new[] { "t1" }, byPlayer = new { } };
            if (scope.Saved != null)
                guidance += " 游戏选材示例（尖括号按存档实填，不照抄）：{\"players\":[{\"action\":\"add\",\"id\":\"g1\",\"subject\":\"<球员编号>\",\"topic\":\"<主题>\",\"text\":\"<存档行明确记载的履历或赛季表现>\",\"source\":\"game\"}],\"teams\":[],\"competitions\":[],\"general\":[],\"byPlayer\":{\"<球员编号>\":[\"g1\"]}}。交锋可放球队变更，用 general 选取。";
            guidance += " 网页部分的完整格式示例（只示意数据放在哪里；正文和出处必须用真实资料替换）：" +
                JsonSerializer.Serialize(shape, BackgroundLibrary.Json) +
                "。新增球队故事的完整对象只能放 teams，球员放 players，赛事放 competitions。" +
                "general 和 byPlayer 的每个选材数组只能包含形如 \"t1\" 的编号字符串，绝不能在里面放对象。只交最终 JSON。";
        }
        Reply reply;
        var rejected = false;
        const string archiveGuidance = "本场名单中的球员为曾效力的其他球队留下的存档履历也能入选，历史球队保持原样。已有客观履历可用时优先选最有用的一两条。未联网不影响存档选材。" +
                "如果 saved 有本场名单里球员的联赛出场履历，且 existing 没有同一事实，请选择最值得提到的一到两条写入 players，不需要给全队逐人写。" +
                "正文很短，按原存档的人、球队、出场数和归档年份写。每条选入对应的 byPlayer。网页是否可用不影响这个任务。最后按指定字段给出完整对象。" +
                "当前输入中确有适用且已有资料未覆盖的存档事实时，需要实际返回这些选材。严格遵守正文合计 400 字和整份回复 4000 字的上限，提交前只保留最有用的内容。";
        var input = MatchInput(webEvidence, combinedSearch, existing, cacheable ? guidance : null);
        var organizerInstructions = cacheable
            ? "下文的 saved 包含 homeSaved；existing 包含 sharedExisting，原条目编号照用。" +
                instructions + " organizingGuidance 由程序提供，补充本次整理范围；nativeSearch 只包含已查到的网页资料。" + archiveGuidance
            : instructions + guidance;
        try { reply = await Send(organizerInstructions, input, combinedSearch, mixedDraft: hasSavedMaterial && (combinedSearch || evidence?.Searched == true),
            priorSearch: evidence?.Searched == true).ConfigureAwait(false); }
        catch (BackgroundSearchUnavailable) when (combinedSearch)
        {
            report("当前服务拒绝内置搜索，改用当前存档与已有资料整理。");
            rejected = true;
            reply = await Send(instructions + "本次不允许联网。", MatchInput(null, false, existing), false).ConfigureAwait(false);
        }
        var searched = evidence?.Searched == true || reply.Searched;
        var failedNativeSearch = allowed && settings.UsesFlashSearch && evidence?.Searched != true;
        var canRecover = searched && hasSavedMaterial;
        var revision = reply.Revision;
        if (revision != null && (!canRecover || revision.Players?.Length != 0 || revision.Teams?.Length != 0 || revision.Competitions?.Length != 0 ||
            revision.General?.Length != 0 || revision.ByPlayer?.Count != 0 || revision.Checked?.Length > 0))
            return revision with { Searched = searched,
                ToolFailed = rejected || reply.Failed || failedNativeSearch,
                PreservePreviousWebSelection = failedNativeSearch,
                PreserveGeneralForPlayerSupplement = cacheable && !searched };
        report(revision == null ? "混合背景回复超过字数，改为只整理存档一次。" : "混合背景回复全空，改为只整理存档一次。");
        token.ThrowIfCancellationRequested();
        var priorGame = existing.Where(e => e.Source == "game").ToArray();
        const string gameInstructions = "只用 saved、season、meetings 中有据且旧游戏条目还没有的事实写本场背景；旧资料自动保留。总正文尽量不超过350字，每条不超过100字。不同比赛可合写，日期、主客队、比分与各场记录对应。统计保留原范围，不补写缺失信息。" +
            "只返回 {\"rows\":[{\"kind\":\"team\",\"subject\":\"<输入中的对象编号字符串>\",\"topic\":\"<主题>\",\"text\":\"<存档支持的正文>\",\"general\":true,\"playerIds\":[]}]}。" +
            "kind 用 player、team 或 competition，subject 只取相应输入列表中的 id。列表为空就不使用这一类；不能把对阵双方拼成赛事编号。可用于通用解说就填 general=true，适合特定球员镜头时将对应球员编号写入同一行的 playerIds。球员自己的往事可填自己的编号。无需提供条目编号，没有新资料时 rows 为空。";
        var recovery = await Send(gameInstructions, MatchInput(null, false, priorGame), false, gameOnly: true).ConfigureAwait(false);
        return recovery.Revision with { ToolFailed = true, GameOnlyRecovery = true };
    }

    private sealed record RecoveryRow(string Topic, string Text, bool General, string Source);

    private static BackgroundRevision RecoveryRevision(JsonElement root, Dictionary<string, HashSet<string>> subjects)
    {
        if (!root.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("存档补救回复缺少资料行。");
        var changes = new Dictionary<string, List<LibraryChange>> { ["team"] = new(), ["player"] = new(), ["competition"] = new() };
        var general = new List<string>();
        var byPlayer = new Dictionary<int, List<string>>();
        foreach (var element in rows.EnumerateArray())
        {
            var kind = StringAt(element, "kind");
            if (kind == null || !subjects.TryGetValue(kind, out var allowed) || !element.TryGetProperty("subject", out var subject) ||
                subject.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) || !allowed.Contains(subject.ToString())) continue;
            RecoveryRow row;
            try { row = element.Deserialize<RecoveryRow>(BackgroundLibrary.Json); }
            catch (JsonException) { continue; }
            if (row == null || string.IsNullOrWhiteSpace(row.Topic) || string.IsNullOrWhiteSpace(row.Text) ||
                row.Source is not (null or "game") || row.Text.EnumerateRunes().Count() > BackgroundRevision.MaxEntryCharacters) continue;
            var id = Guid.NewGuid().ToString("N");
            changes[kind].Add(new("add", id, subject.ToString(), row.Topic, row.Text, "game", null, null, null));
            if (row.General) general.Add(id);
            foreach (var reference in OptionalArray(element, "playerIds"))
            {
                if (reference.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) ||
                    !subjects["player"].Contains(reference.ToString()) || !int.TryParse(reference.ToString(), out var player)) continue;
                if (!byPlayer.TryGetValue(player, out var selected)) byPlayer.Add(player, selected = new());
                selected.Add(id);
            }
        }
        return new(changes["player"].ToArray(), changes["team"].ToArray(), changes["competition"].ToArray(),
            general.ToArray(), byPlayer.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
    }

    private static string Shorten(string value, int length) =>
        value == null || value.Length <= length ? value : value[..(char.IsHighSurrogate(value[length - 1]) ? length - 1 : length)];

    private static BackgroundRevision ReadWithinBudget(string answer, bool searched, Dictionary<string, HashSet<string>> recoverySubjects)
    {
        if (answer.EnumerateRunes().Count() > 4000) return null;
        var fence = answer.LastIndexOf("```json", StringComparison.OrdinalIgnoreCase);
        if (fence >= 0)
        {
            var end = answer.IndexOf("```", fence + 7, StringComparison.Ordinal);
            if (end >= 0) answer = answer[(fence + 7)..end];
        }
        answer = answer.Trim();
        if (answer.EndsWith("```", StringComparison.Ordinal)) answer = answer[..^3].TrimEnd();
        // A service may prefix its final JSON with prose. Only accept an entire trailing object.
        for (var start = answer.IndexOf('{', Math.Max(0, answer.Length - 8000)); start >= 0; start = answer.IndexOf('{', start + 1))
        {
            var candidate = answer[start..];
            try
            {
                using var document = JsonDocument.Parse(candidate);
                var revision = recoverySubjects != null ? RecoveryRevision(document.RootElement, recoverySubjects) : document.RootElement.Deserialize<BackgroundRevision>(BackgroundLibrary.Json) ??
                    throw new InvalidDataException("背景整理回复缺少变更。");
                if (!revision.WithinProseBudget(searched)) return null;
                return revision;
            }
            catch (JsonException) { }
        }
        throw new InvalidDataException("背景整理回复没有完整的数据对象。");
    }

    private static JsonObject BuildRequest(BackgroundSearchSettings settings, string instructions, string input, bool search)
    {
        var body = new JsonObject { ["model"] = settings.Model };
        var flash = settings.UsesFlashSearch;
        if (settings.ApiType == ModelChoice.Responses)
        {
            if (instructions.Length > 0) body["instructions"] = instructions;
            body["input"] = JsonSerializer.SerializeToNode(ResponsesProtocol.Input(input));
            body["max_output_tokens"] = 4096;
            body["stream"] = true;
            if (search)
            {
                body["tools"] = new JsonArray(flash ? new JsonObject { ["type"] = "deepseek_web_search" } :
                    new JsonObject { ["type"] = "web_search", ["search_context_size"] = "low" });
                if (!flash)
                {
                    body["max_tool_calls"] = 1;
                    body["include"] = new JsonArray("web_search_call.action.sources");
                }
            }
            return body;
        }

        var messages = new JsonArray();
        var anthropic = settings.ApiType == ModelChoice.AnthropicMessages;
        if (instructions.Length > 0 && anthropic) body["system"] = instructions;
        else if (instructions.Length > 0) messages.Add(new JsonObject { ["role"] = "system", ["content"] = instructions });
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = input });
        body["messages"] = messages;
        body["max_tokens"] = 4096;
        if (search)
        {
            var tool = new JsonObject { ["type"] = flash ? "deepseek_web_search" : "web_search_20250305" };
            if (anthropic) tool["name"] = flash ? "deepseek_web_search" : "web_search";
            if (!flash) tool["max_uses"] = 1;
            body["tools"] = new JsonArray(tool);
        }
        return body;
    }

    private static SearchSource[] SearchSources(string format, JsonElement root, JsonElement[] items)
    {
        var sources = format switch
        {
            ModelChoice.AnthropicMessages => OptionalArray(root, "content").Where(x => StringAt(x, "type") == "web_search_tool_result")
                .SelectMany(x => OptionalArray(x, "content")).Where(x => StringAt(x, "type") == "web_search_result"),
            ModelChoice.ChatCompletions => OptionalArray(root, "choices").Take(1).Where(x => x.TryGetProperty("message", out _))
                .SelectMany(x => FlashChatCalls(x.GetProperty("message"))).Where(x => StringAt(x, "status") == "completed")
                .SelectMany(x => x.TryGetProperty("page", out var page) && page.ValueKind == JsonValueKind.Object
                    ? new[] { page }.Concat(OptionalArray(x, "sources")) : OptionalArray(x, "sources")),
            _ => (items ?? Array.Empty<JsonElement>()).Where(x => StringAt(x, "type") == "web_search_call" &&
                StringAt(x, "status") == "completed" && x.TryGetProperty("action", out _))
                .SelectMany(x => StringAt(x.GetProperty("action"), "type") == "open_page" ? new[] { x.GetProperty("action") }.AsEnumerable() :
                    OptionalArray(x.GetProperty("action"), "sources"))
        };
        return sources.Select(x => new SearchSource(LibraryChange.SourceAddress(StringAt(x, "url"))?.AbsoluteUri,
            Shorten(StringAt(x, "title"), 250), Shorten(StringAt(x, "snippet") ?? StringAt(x, "cited_text"), 750)))
            .Where(x => x.Url != null).DistinctBy(x => x.Url).ToArray();
    }

    private static Exception RejectSearch(HttpResponseMessage response, JsonElement root)
    {
        if ((int)response.StatusCode is 404 or 405 or 501)
            return new BackgroundSearchUnavailable();
        if ((int)response.StatusCode is 400 or 422 && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) &&
            (StringAt(error, "code") is "unsupported_tool" or "web_search_disabled" ||
             StringAt(error, "message")?.Contains("web search is not enabled", StringComparison.OrdinalIgnoreCase) == true))
            return new BackgroundSearchUnavailable();
        return new BackgroundSearchRejected(response);
    }

    private static IEnumerable<JsonElement> FlashChatCalls(JsonElement message) =>
        OptionalArray(message, "server_tool_calls").SelectMany(step => OptionalArray(step, "calls"))
            .Where(call => StringAt(call, "type") == "deepseek_web_search" &&
                (IsFlashSearchAction(call) || StringAt(call, "kind") == "deep_search" &&
                 call.TryGetProperty("action", out var action) && StringAt(action, "type") == "open_page"));

    private static bool IsFlashSearchAction(JsonElement call) =>
        StringAt(call, "kind") == "search" || StringAt(call, "kind") == "deep_search" &&
        call.TryGetProperty("action", out var action) && StringAt(action, "type") == "search";

    private static IEnumerable<JsonElement> OptionalArray(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray() : Enumerable.Empty<JsonElement>();

    private static int ReadSearchUsage(JsonElement root, int fallback, bool flash) =>
        root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
        usage.TryGetProperty("server_tool_use", out var tools) && tools.ValueKind == JsonValueKind.Object &&
        (tools.TryGetProperty(flash ? "tool_search" : "web_search_requests", out var count) ||
         !flash && tools.TryGetProperty("tool_search", out count)) &&
        count.ValueKind == JsonValueKind.Number &&
        count.TryGetInt32(out var actual) && actual >= 0 ? actual : fallback;

    private static string StringAt(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;
}
