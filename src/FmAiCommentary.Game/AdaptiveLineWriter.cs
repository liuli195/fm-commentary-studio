using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record AdaptiveWritingTask(CommentaryScene Scene, string Position, int Count, IReadOnlyList<string> Existing,
    bool Initial = false, bool Rotation = false);

internal static class AdaptiveLineWriter
{
    internal const int BackgroundLinesPerRequest = 8;
    internal const int TextLimit = 90;
    internal const int InitialOrdinaryTextLimit = 22;
    internal const int DirectionLimit = 160;

    private const string Output =
        "交付可以在同类镜头里复用的解说。把【场景描述】中给出的关键动作和有辨识度的细节写进正文；如果交代了动作先后，就按这个顺序写。只使用对应场景给出的事实。\n\n" +
        "同一场景需要多条时，每条须独立可播，几条之间也要明显不同。只确认进球、未提供比分时，省去比分播报。";

    private const string ParameterField =
        "parameters：配音参数对象。只可填写 speed（语速，0.5 至 2）或 volume（音量，0.5 至 2）。使用默认设置时返回空对象 {}。音高使用服务默认值，语气指令也不要要求改变音高。";

    private static string DeliveryFields(PromptSettings settings) =>
        "text：实际播出的中文台词，按该任务的篇幅和名称要求填写。\n" +
        $"direction：给配音模型的情绪指令，最多 {DirectionLimit} 个字符。{settings.写词情绪.固定解说}\n" +
        ParameterField;

    internal static async Task<BaseVoiceLine> WriteAsync(TextModelClient client, ModelChoice profile, CommentaryScene scene,
        string position, CancellationToken cancellation, string style = null, Guid? matchId = null, bool rotation = false,
        Action<Guid> onRequest = null)
    {
        var tasks = new[] { new AdaptiveWritingTask(scene, position, 1, null, Rotation: rotation) };
        var lines = await WriteAsync(client, profile, tasks, cancellation, immediate: true, style: style,
            matchId: matchId, onRequest: onRequest).ConfigureAwait(false);
        return lines[0].Length == 1 ? lines[0][0] : throw InvalidResult();
    }

    internal static async Task<BaseVoiceLine[][]> WriteAsync(TextModelClient client, ModelChoice profile,
        IReadOnlyList<AdaptiveWritingTask> tasks, CancellationToken cancellation, bool immediate = false, string style = null,
        Guid? matchId = null, Action<Guid> onRequest = null)
    {
        if (tasks.Count == 0)
            return Array.Empty<BaseVoiceLine[]>();
        if (tasks.Any(task => task.Count < 1) ||
            (immediate ? tasks.Count != 1 || tasks[0].Count != 1 : tasks.Sum(task => task.Count) > BackgroundLinesPerRequest))
            throw new ArgumentException("写词条数超出本次请求范围。", nameof(tasks));
        var taskIds = Enumerable.Range(1, tasks.Count).Select(index =>
            index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var scenes = tasks.Select((task, index) =>
            (immediate ? "" : $"【任务 {taskIds[index]}｜需要 {task.Count} 条】\n") +
            $"【场景描述】\n\n{AdaptiveSceneDescription.Describe(task.Scene, task.Position)}");
        var settings = client.Prompts?.ForTask("固定写词") ?? PromptSettings.Defaults;
        var rules = tasks.Select((task, index) => (immediate ? "" : $"任务 {taskIds[index]}：") + WritingRules(task, settings));
        var prompt = FormatPrompt(style, string.Join("\n\n", scenes),
            Output + "\n\n" + string.Join("\n", rules), immediate, settings: settings);
        var trace = new TextModelClient.WritingTrace(client, profile, settings.Version, new[] { prompt }) { OnRequest = onRequest };
        var positions = immediate ? tasks[0].Position : string.Join(",", tasks.Select((task, index) =>
            $"{taskIds[index]}{(task.Rotation ? "换新" : "")}={task.Position}"));
        var purpose = tasks[0].Initial ? "首次打底" : immediate ? tasks[0].Rotation ? "换新单条" : "单条" : "批量";
        var output = await trace.Receive(client.WriteAsync(profile, prompt, cancellation, backgroundWork: true,
            matchId: matchId, trace: trace), purpose, positions, cancellation).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(output);
            if (immediate)
                return new[] { new[] { ReadDraft(tasks[0], document.RootElement, 3, trace.Request) } };
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw InvalidResult("格式", "批量文稿应为数组");
            var lines = tasks.Select(_ => new List<BaseVoiceLine>()).ToArray();
            var seen = tasks.Select(task => (task.Existing ?? Array.Empty<string>())
                .Select(AdaptiveRecordingRun.Normalize).ToHashSet(StringComparer.Ordinal)).ToArray();
            var number = 0;
            foreach (var item in document.RootElement.EnumerateArray())
            {
                number++;
                var index = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("taskId", out var identifier) &&
                    identifier.ValueKind == JsonValueKind.String ? Array.IndexOf(taskIds, identifier.GetString()) : -1;
                if (index < 0)
                {
                    trace.Note("任务编号", "缺少有效的 taskId 或编号不在本批任务中", purpose, null, item: number);
                    continue;
                }
                var task = tasks[index];
                var label = (task.Rotation ? "换新" : "") + purpose + " " + taskIds[index];
                try
                {
                    if (lines[index].Count >= task.Count)
                        throw InvalidResult("数量", "该任务已收齐");
                    var line = ReadDraft(task, item, 4, trace.Request);
                    if (!seen[index].Add(AdaptiveRecordingRun.Normalize(line.Text)))
                        throw InvalidResult("重复", "与已有录音或同批文稿重复");
                    lines[index].Add(line);
                    trace.Note("通过", "文稿可用", label, task.Position, item: number);
                }
                catch (InvalidDataException error)
                {
                    trace.Rejected(error, label, task.Position, number);
                }
            }
            for (var i = 0; i < tasks.Count; i++)
                if (lines[i].Count < tasks[i].Count)
                    trace.Note("数量", $"可用 {lines[i].Count}/{tasks[i].Count} 条", purpose + " " + taskIds[i], tasks[i].Position);
            return lines.Select(items => items.ToArray()).ToArray();
        }
        catch (InvalidDataException error)
        {
            trace.Rejected(error, purpose, positions);
            throw;
        }
        catch (JsonException)
        {
            trace.Note("格式", "文稿不是有效的 JSON", purpose, positions);
            throw InvalidResult();
        }
    }

    internal static string FormatPrompt(string style, string scenes, string output, bool immediate = true,
        bool tactical = false, PromptSettings settings = null)
    {
        var shape = immediate
            ? "只返回一个 JSON 对象，包含 text、direction、parameters 三项。对象外不加说明或代码框。"
            : "只返回一个 JSON 数组。每条包含 taskId、text、direction、parameters 四项。数组外不加说明或代码框。\n\n" +
              "taskId：原样返回任务标题中的编号字符串。同一任务需要多条时使用同一个编号。";
        settings ??= PromptSettings.Defaults;
        var fields = DeliveryFields(settings);
        if (tactical)
        {
            shape = "只返回一个 JSON 对象，包含 text、direction、parameters 和 canDeferAcrossHighlight。对象外不加说明或代码框。";
            fields = $"text：实际播出的中文台词。\ndirection：{settings.写词情绪.智能解说}，最多 {DirectionLimit} 个字符。\n" + ParameterField +
                "\ncanDeferAcrossHighlight：在比分和阶段不变时，再过一个精彩镜头仍可播出这句原话，填 true；否则或不确定时填 false。";
        }
        var selectedStyle = string.IsNullOrWhiteSpace(style) ? PluginConfiguration.DefaultStyle : style;
        return $"【解说风格】\n\n{selectedStyle}\n\n{scenes}\n\n【输出规范】\n\n{output}\n\n请注意同音字可能造成的听觉歧义，避免听众仅凭声音误解比赛事实。\n\n{shape}\n\n{fields}";
    }

    private static BaseVoiceLine ReadDraft(AdaptiveWritingTask task, JsonElement item, int fieldCount, Guid? request)
    {
        var line = ParseLine(task.Scene, task.Position, item, fieldCount);
        if (task.Initial && line.Text.Length > InitialOrdinaryTextLimit)
            throw InvalidResult("正文", $"首次打底超过 {InitialOrdinaryTextLimit} 个字符");
        return line with { WritingRequest = request };
    }

    private static string WritingRules(AdaptiveWritingTask task, PromptSettings settings)
    {
        var highlight = MatchCommentary.IsShotOutcome(task.Scene) ||
                task.Scene is CommentaryScene.Penalty or CommentaryScene.PenaltyTaken or CommentaryScene.ShootoutScored or
                    CommentaryScene.ShootoutMissed or CommentaryScene.ShootoutFirstMiss;
        var focus = highlight ? settings.精彩镜头写词 : settings.普通镜头写词;
        var role = CalloutScript.Role(task.Scene, task.Position);
        var length = task.Initial
            ? $"首次打底，预先整句录制。正文最多 {InitialOrdinaryTextLimit} 个字符" + (role.HasValue ? "。" : "，不留通配符。")
            : $"正文最多 {TextLimit} 个字符，长度跟着镜头走，可以包含几个连贯的短句。";
        return focus + length + (role.HasValue
            ? $"本任务点名对象是{CalloutScript.Subject(role.Value)}，正文起句须与此人动作一致。\n{settings.点名正文衔接}" : "");
    }

    internal static BaseVoiceLine Parse(CommentaryScene scene, string position, string output) =>
        Parse(scene, position, output, out _);

    internal static BaseVoiceLine Parse(CommentaryScene scene, string position, string output, out bool canDeferAcrossHighlight,
        int textLimit = TextLimit, Action<string> reportCandidateText = null)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            if (reportCandidateText != null && root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("text", out var rawText) && rawText.ValueKind == JsonValueKind.String)
                reportCandidateText(rawText.GetString());
            var fields = 3;
            canDeferAcrossHighlight = false;
            if (scene == CommentaryScene.TacticalAnalysis && root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("canDeferAcrossHighlight", out var permission))
            {
                canDeferAcrossHighlight = permission.ValueKind == JsonValueKind.True;
                fields++;
            }
            return ParseLine(scene, position, root, fieldCount: fields, textLimit: textLimit);
        }
        catch (JsonException)
        {
            throw InvalidResult();
        }
    }

    private static BaseVoiceLine ParseLine(CommentaryScene scene, string position, JsonElement root, int fieldCount, int textLimit = TextLimit)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw InvalidResult("格式", "文稿应为对象");
        var statement = Required(root, "text", JsonValueKind.String);
        var cue = Required(root, "direction", JsonValueKind.String);
        var parameters = Required(root, "parameters", JsonValueKind.Object);
        if (!UniqueFields(root, fieldCount))
            throw InvalidResult("字段", "文稿字段重复或过多");
        if (!UniqueFields(parameters, 3))
            throw InvalidResult("配音参数", "参数重复或过多");
        var original = statement.GetString().Trim();
        var text = original;
        if (CalloutScript.Role(scene, position).HasValue)
        {
            if (!original.StartsWith(CalloutScript.Slot, StringComparison.Ordinal)) throw InvalidResult("占位符", "开头缺少{球员}");
            text = NormalizeDraftText(original);
            if (!CalloutScript.HasBodyAfterSlot(text)) throw InvalidResult("占位符", "占位符后缺少有效正文");
        }
        var direction = cue.GetString().Trim();
        var silent = scene == CommentaryScene.TacticalAnalysis && text is "无" or "「无」";
        CheckLine(text, textLimit, "正文");
        if (scene == CommentaryScene.TacticalAnalysis && DoubaoSpeechClient.EstimateBillableCharacters(text) > textLimit)
            throw InvalidResult("正文", "超过计费字数上限");
        if (!(silent && direction.Length == 0))
            CheckLine(direction, DirectionLimit, "语气");
        var delivery = new VoiceDelivery();
        foreach (var field in parameters.EnumerateObject())
        {
            // Older writing prompts allowed pitch; accept the field without applying it.
            if (field.NameEquals("pitch"))
                continue;
            if (!field.NameEquals("speed") && !field.NameEquals("volume"))
                throw InvalidResult("配音参数", "不支持的参数名");
            if (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetDouble(out var value))
                throw InvalidResult("配音参数", field.Name + " 须为数字");
            delivery = field.NameEquals("speed") ? delivery with { Speed = value } : delivery with { Volume = value };
            if (!delivery.IsValid)
                throw InvalidResult("配音参数", field.Name + " 超出 0.5 至 2");
        }
        return new BaseVoiceLine(scene, text, position, direction, delivery)
            { OriginalText = text == original ? null : original };
    }

    internal static string NormalizeDraftText(string statement)
    {
        var text = statement.Trim();
        return text.StartsWith(CalloutScript.Slot, StringComparison.Ordinal) ? text[CalloutScript.Slot.Length..].TrimStart() : text;
    }

    private static bool UniqueFields(JsonElement element, int maximum)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in element.EnumerateObject())
            if (!names.Add(field.Name) || names.Count > maximum)
                return false;
        return true;
    }

    private static JsonElement Required(JsonElement root, string name, JsonValueKind kind)
    {
        if (!root.TryGetProperty(name, out var field)) throw InvalidResult("字段", "缺少 " + name);
        if (field.ValueKind != kind) throw InvalidResult("字段", name + " 类型不符");
        return field;
    }

    private static void CheckLine(string value, int limit, string stage)
    {
        if (value.Length == 0) throw InvalidResult(stage, "内容为空");
        if (value.Length > limit) throw InvalidResult(stage, $"超过 {limit} 个字符");
        if (value.IndexOfAny(new[] { '\r', '\n', '{', '}', '<', '>' }) >= 0)
            throw InvalidResult(stage, "含换行、花括号或尖括号");
    }

    private static InvalidDataException InvalidResult(string stage = "格式", string reason = "文稿不是有效的 JSON") =>
        new("写词结果无效。") { Data = { ["stage"] = stage, ["reason"] = reason } };
}
