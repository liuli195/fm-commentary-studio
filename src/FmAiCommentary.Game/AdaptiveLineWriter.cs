using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class AdaptiveLineWriter
{
    private const string Instructions = @"你是有激情的现场足球解说员。用简体中文口语写一句可复用的短解说。
跟着场上动作起情绪。普通动作短而自然，过人、好机会、扑救和进球可以有情绪起伏或修辞。
只说该场景能确认的事。别编球员、球队、比分、人数、伤情或比赛背景。
正文最多 90 个字符，省略球员名也要能独立播。可以在动作正文开头加一个 {球员}，其他位置不用占位符。
合成指令最多 160 个字符，只描述处境和希望听起来怎样。别写特定人名、音色、服务、停顿时长或逐字重读规则。
只返回一个 JSON 对象，包含 text、direction、parameters 三项，无额外文字。
parameters 为对象；可写 speed（0.5 至 2）、volume（0.5 至 2）或 pitch（-12 至 12 的整数）。默认值留空对象。
参考以下不同场景的表达和三项分工，避免照抄例句：
二过一 {""text"":""哎，这一下还真让他们钻过去了！"",""direction"":""配合突然加快，句子利落，听得出赞叹。"",""parameters"":{""speed"":1.13}}
抢断 {""text"":""把球掏走了！这一下抢得漂亮！"",""direction"":""球权突然易手，带一点惊喜。"",""parameters"":{""speed"":1.12}}
单刀 {""text"":""机会来了！就看这一脚了！"",""direction"":""进攻突然提速，现场一下紧张起来。"",""parameters"":{""speed"":1.16}}
扑救 {""text"":""挡住了！这也能扑到啊！"",""direction"":""惊险之后松口气，带点意外和佩服。"",""parameters"":{""speed"":1.13}}
进球 {""text"":""进了！全场一下子沸腾了！"",""direction"":""跟着进球后的欢呼，声音兴奋而连贯。"",""parameters"":{""speed"":1.15,""volume"":1.05}}
改判 {""text"":""等等，这球不算！裁判有手势了。"",""direction"":""从兴奋收回来，意外但交代清楚。"",""parameters"":{""speed"":1.06}}
受伤 {""text"":""先停一停，看看场上的情况。"",""direction"":""带关切，放缓语速，先给球员一点时间。"",""parameters"":{""speed"":1.02}}";

    internal static async Task<BaseVoiceLine> WriteAsync(TextModelClient client, ModelChoice profile, CommentaryScene scene,
        string position, CancellationToken cancellation, IReadOnlyList<string> existingStatements = null)
    {
        var existing = existingStatements == null || existingStatements.Count == 0 ? "" :
            $"\n已有表述（只作避重参考）：{JsonSerializer.Serialize(existingStatements)}";
        var situation = position switch
        {
            "goallinetechnology/not-goal" => "门线复核开始。球是否越过球门线还待确认，先交代疑问。",
            "goallinetechnology/sequence/wait" => "门线复核正在等待结果。短句承接上文，暂不宣布结果。",
            "goallinetechnology/sequence/no-goal" => "门线复核已确认球没有整体过线，进球无效。不得解说成越位或犯规。",
            _ => scene.ToString(),
        };
        var result = await client.WriteAsync(profile, Instructions,
            $"场景：{situation}\n选音位置：{position}。写一条适合此位置的原创解说。{existing}", cancellation).ConfigureAwait(false);
        return Parse(scene, position, result);
    }

    internal static BaseVoiceLine Parse(CommentaryScene scene, string position, string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !UniqueFields(root, 3) ||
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
        catch (JsonException)
        {
            throw InvalidResult();
        }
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
