using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record AdaptiveWritingTask(CommentaryScene Scene, string Position, int Count, IReadOnlyList<string> Existing,
    LiveScene? Live = null, bool Initial = false)
{
    internal static AdaptiveWritingTask ForLive(LiveScene scene, int count, LiveLineTemplate[] existing) =>
        new(default, LiveLineLibrary.Position(scene), count, existing.Select(line => line.Text).ToArray(), scene);
}

internal static class AdaptiveLineWriter
{
    internal const int BackgroundLinesPerRequest = 8;
    internal const int TextLimit = 90;
    internal const int InitialOrdinaryTextLimit = 22;
    internal const int HighlightTextLimit = 45;
    internal const int DirectionLimit = 160;
    private const string OrdinaryStyleName = "普通解说";
    private const string HighlightStyleName = "精彩镜头";

    private const string Style =
        "你是一名有鲜明个人风格的中文足球直播解说员。让观众听见你在追着球看：场面一步步打开时带起期待，关键动作发生时把情绪推上去，结果落定后用一句有画面、有态度的感叹收住。\n\n" +
        "用口语写出情绪起伏。进球这样的高潮，要把兴奋推到最高，再用有力量的感叹收住。可以反问、感叹、重复或打比方。落空时要有真切的惋惜，改判时要让人听出兴奋突然落下来的反差。常规动作也要有现场感，把爆发力留给真正的高潮。\n\n" +
        "风格参考（这段画面已经确认连过防守、推进和破门）：「他还在往前！过去了，再过一个！机会来了，有机会啊！起脚！进了！天哪，防线被他一路撕开，这一脚把整场比赛都点燃了！」根据【场景描述】给出的动作、细节和结果，把情绪跟着动作一步步推起来。借鉴它如何跟着动作起伏，篇幅遵守对应任务的要求。";

    private const string Output =
        "交付可以在同类镜头里复用的解说。把【场景描述】中给出的关键动作和有辨识度的细节写进正文；如果交代了动作先后，就按这个顺序写。只使用对应场景给出的事实。\n\n" +
        "有旧台词时换一个表达角度，避免只改一两个字。同一场景需要多条时，每条须独立可播，几条之间也要明显不同。只确认进球、未提供比分时，省去比分播报。";

    private static readonly string DeliveryFields =
        "text：实际播出的中文台词，遵守该任务的篇幅和占位要求。允许点名的任务留一个 {球员}，放在符合动作角色且句子读起来最自然的位置；拿掉它后正文仍须能独立播出。\n" +
        $"direction：给配音模型的情绪指令，最多 {DirectionLimit} 个字符。用一两句话描述场上处境和整段想要的听感，不逐字指定重读或停顿，不指定人名、音色或配音服务。\n" +
        "parameters：配音参数对象。可填写 speed（语速，0.5 至 2）、volume（音量，0.5 至 2）或 pitch（音高，-12 至 12 的整数）。使用默认设置时返回空对象 {}。";

    internal static async Task<BaseVoiceLine> WriteAsync(TextModelClient client, ModelChoice profile, CommentaryScene scene,
        string position, CancellationToken cancellation, IReadOnlyList<string> existingStatements = null, string style = null)
    {
        var tasks = new[] { new AdaptiveWritingTask(scene, position, 1, existingStatements) };
        var lines = await WriteAsync(client, profile, tasks, cancellation, immediate: true, style: style).ConfigureAwait(false);
        return lines[0].Length == 1 ? lines[0][0] : throw InvalidResult();
    }

    internal static async Task<BaseVoiceLine[][]> WriteAsync(TextModelClient client, ModelChoice profile,
        IReadOnlyList<AdaptiveWritingTask> tasks, CancellationToken cancellation, bool immediate = false, string style = null)
    {
        if (tasks.Count == 0)
            return Array.Empty<BaseVoiceLine[]>();
        if (tasks.Any(task => task.Count < 1) ||
            (immediate ? tasks.Count != 1 || tasks[0].Count != 1 : tasks.Sum(task => task.Count) > BackgroundLinesPerRequest))
            throw new ArgumentException("写词条数超出本次请求范围。", nameof(tasks));
        var taskIds = Enumerable.Range(1, tasks.Count).Select(index =>
            index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var isHighlight = tasks.Select(task => task.Live is { } scene && LiveCommentaryLines.IsHighlight(scene)).ToArray();
        var scenes = tasks.Select((task, index) =>
            (immediate ? "" : $"【任务 {taskIds[index]}｜需要 {task.Count} 条】\n") +
            $"采用风格：{(isHighlight[index] ? HighlightStyleName : OrdinaryStyleName)}\n\n" +
            (task.Initial && !task.Live.HasValue
                ? $"首次打底，预先整句录制。正文最多 {InitialOrdinaryTextLimit} 个字符，不留通配符。\n\n" : "") +
            $"【场景描述】\n\n{Describe(task)}{ExistingSection(task.Existing)}");
        var shape = immediate
            ? "只返回一个 JSON 对象，包含 text、direction、parameters 三项。对象外不加说明或代码框。"
            : "只返回一个 JSON 数组。每条包含 taskId、text、direction、parameters 四项。数组外不加说明或代码框。\n\n" +
              "taskId：原样返回任务标题中的编号字符串。同一任务需要多条时使用同一个编号。";
        var hasHighlights = isHighlight.Contains(true);
        var hasOrdinary = isHighlight.Contains(false);
        var highlightStyle = hasHighlights
            ? $"\n\n{HighlightStyleName}：直接跟着一个已知动作讲，把惊讶、兴奋或惋惜落在这个结果上。语气比常规解说鲜明，有现场画面，少做事后追述。" : "";
        var ordinaryStyle = hasOrdinary
            ? $"\n\n{OrdinaryStyleName}：用自然的现场口语，把动作和结果说清楚。常规传球、接球不用强行感叹。" : "";
        var highlightRules = hasHighlights
            ? $"\n\n采用「{HighlightStyleName}」的任务每条写一两句，含占位符最多 {HighlightTextLimit} 个字符。必须保留一个 {LiveCommentaryLines.PlayerSlot}，只出现一次。按正常口语安排位置，例如「球居然被{LiveCommentaryLines.PlayerSlot}断走了！」。插件只填入执行该动作的球员；身份未知时直接去掉占位，整句仍须通顺。不要自行编造或写入任何具体球员姓名。" : "";
        var ordinaryRules = hasOrdinary
            ? $"\n\n采用「{OrdinaryStyleName}」的任务正文最多 {TextLimit} 个字符，长度跟着镜头走，可以包含几个连贯的短句。" : "";
        var selectedStyle = string.IsNullOrWhiteSpace(style) ? Style : style;
        var prompt = $"【解说风格】\n\n{selectedStyle}{ordinaryStyle}{highlightStyle}\n\n{string.Join("\n\n", scenes)}\n\n【输出规范】\n\n{Output}{highlightRules}{ordinaryRules}\n\n{shape}\n\n{DeliveryFields}";
        var output = await client.WriteAsync(profile, prompt, cancellation).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(output);
            if (immediate)
                return new[] { new[] { ReadDraft(tasks[0], document.RootElement, 3) } };
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw InvalidResult();
            var lines = tasks.Select(_ => new List<BaseVoiceLine>()).ToArray();
            var seen = tasks.Select(task => (task.Existing ?? Array.Empty<string>())
                .Select(text => Normalize(task, text)).ToHashSet(StringComparer.Ordinal)).ToArray();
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
                    if (seen[index].Add(Normalize(task, line.Text)))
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

    private static BaseVoiceLine ReadDraft(AdaptiveWritingTask task, JsonElement item, int fieldCount)
    {
        var line = ParseLine(task.Scene, task.Position, item, fieldCount, keepSlots: task.Live.HasValue);
        if (task.Initial && !task.Live.HasValue && line.Text.Length > InitialOrdinaryTextLimit)
            throw InvalidResult();
        if (task.Live is { } scene && !LiveLineLibrary.CanUse(scene, new LiveLineTemplate("draft", line.Text, line.Direction, line.Delivery)))
            throw InvalidResult();
        return line;
    }

    private static string Normalize(AdaptiveWritingTask task, string text) =>
        task.Live.HasValue ? LiveLineLibrary.Normalize(text) : AdaptiveRecordingRun.Normalize(text);

    private static string ExistingSection(IReadOnlyList<string> statements) => statements == null || statements.Count == 0
        ? "" : $"\n\n【已有台词】\n\n- {string.Join("\n- ", statements)}";

    private static string Describe(AdaptiveWritingTask task) => task.Live switch
    {
        LiveScene.Save => "门将做出精彩扑救。只确认把球挡住或扑出，别猜用了什么部位、球去了哪里，也别说已经抱稳。",
        LiveScene.TippedSave => "门将伸手把来球托出去，险情随这一托化解。具体方向和结果未知。",
        LiveScene.Woodwork => "射门击中球门框，具体是横梁还是立柱由 {细节} 填入，必须保留。只确认撞框，最终结果未知。",
        LiveScene.Pace => "带球球员突然加速，甩开身边一名防守球员。后续动作未知。",
        LiveScene.Skill => "带球球员用脚下技术晃出一个可以处理球的空当。只确认晃出空当，尚未确认过人。",
        LiveScene.Interception => "对方传球在途中被截下，球还没到接应队员脚下，球权已经易手。位置和后续动作未知。",
        LiveScene.Tackle => "防守球员滑铲，准确碰到并铲走对方脚下的球。只确认这一动作。",
        LiveScene.Goal => "进球已确认，只听到球进了这一项结果。此前经过、射门方式和比分均未提供；这个场景没有 {细节} 可填。",
        LiveScene.Introduction => "开赛前介绍两队，必须使用 {主队} 和 {客队}，句首可用 {赛事}。比分、比赛时段和两队既往交锋未知。这一场景不点球员。",
        LiveScene.AddedTime => "裁判组公布该阶段补时。必须用「至少」和「{细节}分钟」交代最低时长，不能断言比赛将在这个数结束。这一场景不点球员。",
        _ => AdaptiveSceneDescription.Describe(task.Scene, task.Position),
    };
    internal static BaseVoiceLine Parse(CommentaryScene scene, string position, string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            return ParseLine(scene, position, document.RootElement, fieldCount: 3);
        }
        catch (JsonException)
        {
            throw InvalidResult();
        }
    }

    private static BaseVoiceLine ParseLine(CommentaryScene scene, string position, JsonElement root, int fieldCount, bool keepSlots = false)
    {
        if (root.ValueKind != JsonValueKind.Object || !UniqueFields(root, fieldCount) ||
            !root.TryGetProperty("text", out var statement) || statement.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("direction", out var cue) || cue.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Object ||
            !UniqueFields(parameters, 3))
            throw InvalidResult();
        var text = statement.GetString().Trim();
        if (!keepSlots && text.StartsWith("{球员}", StringComparison.Ordinal))
            text = text["{球员}".Length..].TrimStart();
        var direction = cue.GetString().Trim();
        if ((!keepSlots && !SingleLine(text, TextLimit)) || !SingleLine(direction, DirectionLimit))
            throw InvalidResult();
        var delivery = new VoiceDelivery();
        foreach (var field in parameters.EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.Number)
                throw InvalidResult();
            delivery = field.Name switch
            {
                "speed" when field.Value.TryGetDouble(out var speed) => delivery with { Speed = speed },
                "volume" when field.Value.TryGetDouble(out var volume) => delivery with { Volume = volume },
                "pitch" when field.Value.TryGetInt32(out var pitch) => delivery with { Pitch = pitch },
                _ => throw InvalidResult(),
            };
        }
        if (!delivery.IsValid)
            throw InvalidResult();
        return new BaseVoiceLine(scene, text, position, direction, delivery);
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
