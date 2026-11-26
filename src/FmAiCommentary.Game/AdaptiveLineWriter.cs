using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal sealed record AdaptiveWritingTask(CommentaryScene Scene, string Position, int Count, IReadOnlyList<string> Existing);

internal static class AdaptiveLineWriter
{
    private const string Style =
        "你是一名有鲜明个人风格的中文足球直播解说员。让观众听见你在追着球看：场面一步步打开时带起期待，关键动作发生时把情绪推上去，结果落定后用一句有画面、有态度的感叹收住。\n\n" +
        "用口语写出强烈的情绪起伏。精彩镜头可以连说几句，追着动作一层层往上推；进球这样的高潮，要把兴奋推到最高，再用有力量的感叹收住。可以反问、感叹、重复或打比方。落空时要有真切的惋惜，改判时要让人听出兴奋突然落下来的反差。常规动作也要有现场感，把爆发力留给真正的高潮。长度跟着镜头变，动作推进和情绪反应都值得写出来。\n\n" +
        "风格参考（这段画面已经确认连过防守、推进和破门）：「他还在往前！过去了，再过一个！机会来了，有机会啊！起脚！进了！天哪，防线被他一路撕开，这一脚把整场比赛都点燃了！」根据【场景描述】给出的动作、细节和结果，把情绪跟着动作一步步推起来。";

    private const string Output =
        "交付一条可以在同类镜头里复用的解说。把【场景描述】中给出的关键动作和有辨识度的细节写进正文；如果交代了动作先后，就按这个顺序写。只使用【场景描述】给出的事实。有旧台词时换一个表达角度，避免只改一两个字。\n\n" +
        "只返回一个 JSON 对象，包含 text、direction、parameters 三项。对象外不加说明或代码框。\n\n" +
        DeliveryFields;

    private const string DeliveryFields =
        "text：实际播出的中文台词。正文最多 90 个字符，可以包含几个连贯的短句。如需点名，只能在句首放一个 {球员}，由插件填入；去掉它后正文仍须能独立播出。\n" +
        "direction：给配音模型的情绪指令，最多 160 个字符。用一两句话描述场上处境和整段想要的听感，不逐字指定重读或停顿，不指定人名、音色或配音服务。\n" +
        "parameters：配音参数对象。可填写 speed（语速，0.5 至 2）、volume（音量，0.5 至 2）或 pitch（音高，-12 至 12 的整数）。使用默认设置时返回空对象 {}。";

    internal static async Task<BaseVoiceLine> WriteAsync(TextModelClient client, ModelChoice profile, CommentaryScene scene,
        string position, CancellationToken cancellation, IReadOnlyList<string> existingStatements = null)
    {
        var situation = AdaptiveSceneDescription.Describe(scene, position);
        var existing = ExistingSection(existingStatements);
        var prompt = $"【解说风格】\n\n{Style}\n\n【场景描述】\n\n{situation}{existing}\n\n【输出规范】\n\n{Output}";
        var result = await client.WriteAsync(profile, prompt, cancellation).ConfigureAwait(false);
        return Parse(scene, position, result);
    }

    internal static async Task<BaseVoiceLine[][]> WriteBatchAsync(TextModelClient client, ModelChoice profile,
        IReadOnlyList<AdaptiveWritingTask> tasks, CancellationToken cancellation)
    {
        var taskIds = Enumerable.Range(1, tasks.Count).Select(index => index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var scenes = tasks.Select((task, index) =>
            $"【任务 {taskIds[index]}｜需要 {task.Count} 条】\n\n【场景描述】\n\n" +
            $"{AdaptiveSceneDescription.Describe(task.Scene, task.Position)}{ExistingSection(task.Existing)}");
        var prompt = $"【解说风格】\n\n{Style.Replace("根据【场景描述】", "根据每个任务的【场景描述】", StringComparison.Ordinal)}" +
            $"\n\n{string.Join("\n\n", scenes)}\n\n【输出规范】\n\n" +
            "按每个任务标明的条数，交付可以在同类镜头里复用的解说。把该任务【场景描述】中给出的关键动作和有辨识度的细节写进正文；如果交代了动作先后，就按这个顺序写。只使用该任务给出的事实，场景和旧台词按任务各自使用。\n\n" +
            "该任务有旧台词时，换一个表达角度，避免只改一两个字。同一任务需要多条时，每条都是可以单独播出的完整说法，几条之间也要明显不同。\n\n" +
            "只返回一个 JSON 数组。每条包含 taskId、text、direction、parameters 四项。数组外不加说明或代码框。\n\n" +
            "taskId：这一条对应的任务编号，用字符串原样返回，例如 \"01\"。同一任务需要多条时，这几条都填同一个任务编号。\n" +
            DeliveryFields;
        var output = await client.WriteAsync(profile, prompt, cancellation).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw InvalidResult();
            var lines = tasks.Select(_ => new List<BaseVoiceLine>()).ToArray();
            var seen = tasks.Select(task => (task.Existing ?? Array.Empty<string>()).Select(AdaptiveRecordingRun.Normalize).ToHashSet(StringComparer.Ordinal)).ToArray();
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
                    var line = ParseLine(task.Scene, task.Position, item, fieldCount: 4);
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

    private static string ExistingSection(IReadOnlyList<string> statements) => statements == null || statements.Count == 0
        ? "" : $"\n\n【已有台词】\n\n- {string.Join("\n- ", statements)}";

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

    private static BaseVoiceLine ParseLine(CommentaryScene scene, string position, JsonElement root, int fieldCount)
    {
        if (root.ValueKind != JsonValueKind.Object || !UniqueFields(root, fieldCount) ||
            !root.TryGetProperty("text", out var statement) || statement.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("direction", out var cue) || cue.ValueKind != JsonValueKind.String ||
            !root.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Object ||
            !UniqueFields(parameters, 3))
            throw InvalidResult();
        var text = statement.GetString().Trim();
        if (text.StartsWith("{球员}", StringComparison.Ordinal))
            text = text["{球员}".Length..].TrimStart();
        var direction = cue.GetString().Trim();
        if (!SingleLine(text, 90) || !SingleLine(direction, 160))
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
