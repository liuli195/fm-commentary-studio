using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record AdaptiveWritingTask(CommentaryScene Scene, string Position, int Count, IReadOnlyList<string> Existing,
    bool Initial = false);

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
        string position, CancellationToken cancellation, string style = null, Guid? matchId = null)
    {
        var tasks = new[] { new AdaptiveWritingTask(scene, position, 1, null) };
        var lines = await WriteAsync(client, profile, tasks, cancellation, immediate: true, style: style, matchId: matchId).ConfigureAwait(false);
        return lines[0].Length == 1 ? lines[0][0] : throw InvalidResult();
    }

    internal static async Task<BaseVoiceLine[][]> WriteAsync(TextModelClient client, ModelChoice profile,
        IReadOnlyList<AdaptiveWritingTask> tasks, CancellationToken cancellation, bool immediate = false, string style = null, Guid? matchId = null)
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
        var output = await client.WriteAsync(profile, prompt, cancellation, backgroundWork: true, matchId: matchId).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(output);
            if (immediate)
                return new[] { new[] { ReadDraft(tasks[0], document.RootElement, 3) } };
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw InvalidResult();
            var lines = tasks.Select(_ => new List<BaseVoiceLine>()).ToArray();
            var seen = tasks.Select(task => (task.Existing ?? Array.Empty<string>())
                .Select(AdaptiveRecordingRun.Normalize).ToHashSet(StringComparer.Ordinal)).ToArray();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("taskId", out var identifier) ||
                    identifier.ValueKind != JsonValueKind.String)
                    continue;
                var index = Array.IndexOf(taskIds, identifier.GetString());
                if (index < 0 || lines[index].Count >= tasks[index].Count)
                    continue;
                var task = tasks[index];
                try
                {
                    var line = ReadDraft(task, item, 4);
                    if (seen[index].Add(AdaptiveRecordingRun.Normalize(line.Text)))
                        lines[index].Add(line);
                }
                catch (InvalidDataException) { }
            }
            return lines.Select(items => items.ToArray()).ToArray();
        }
        catch (JsonException)
        {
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
        return $"【解说风格】\n\n{selectedStyle}\n\n{scenes}\n\n【输出规范】\n\n{output}\n\n{shape}\n\n{fields}";
    }

    private static BaseVoiceLine ReadDraft(AdaptiveWritingTask task, JsonElement item, int fieldCount)
    {
        var line = ParseLine(task.Scene, task.Position, item, fieldCount);
        if (task.Initial && line.Text.Length > InitialOrdinaryTextLimit)
            throw InvalidResult();
        return line with { WritingRequest = MatchDiagnostics.Current?.LastRequest };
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
        if (root.ValueKind != JsonValueKind.Object || !UniqueFields(root, fieldCount) ||
            !root.TryGetProperty("text", out var statement) || statement.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("direction", out var cue) || cue.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Object ||
            !UniqueFields(parameters, 3))
            throw InvalidResult();
        var original = statement.GetString().Trim();
        var text = original;
        if (CalloutScript.Role(scene, position).HasValue)
        {
            if (!original.StartsWith(CalloutScript.Slot, StringComparison.Ordinal)) throw InvalidResult();
            text = NormalizeDraftText(original);
            if (!CalloutScript.HasBodyAfterSlot(text)) throw InvalidResult();
        }
        var direction = cue.GetString().Trim();
        var silent = scene == CommentaryScene.TacticalAnalysis && text is "无" or "「无」";
        if (!SingleLine(text, textLimit) ||
            scene == CommentaryScene.TacticalAnalysis && DoubaoSpeechClient.EstimateBillableCharacters(text) > textLimit || !(silent && direction.Length == 0) && !SingleLine(direction, DirectionLimit))
            throw InvalidResult();
        var delivery = new VoiceDelivery();
        foreach (var field in parameters.EnumerateObject())
        {
            // Older writing prompts allowed pitch; accept the field without applying it.
            if (field.NameEquals("pitch"))
                continue;
            if (field.Value.ValueKind != JsonValueKind.Number)
                throw InvalidResult();
            delivery = field.Name switch
            {
                "speed" when field.Value.TryGetDouble(out var speed) => delivery with { Speed = speed },
                "volume" when field.Value.TryGetDouble(out var volume) => delivery with { Volume = volume },
                _ => throw InvalidResult(),
            };
        }
        if (!delivery.IsValid)
            throw InvalidResult();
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

    private static bool SingleLine(string value, int limit) =>
        value.Length > 0 && value.Length <= limit && value.IndexOfAny(new[] { '\r', '\n', '{', '}', '<', '>' }) < 0;

    private static InvalidDataException InvalidResult() => new("写词结果缺少可用的台词、语气或配音参数。");
}
