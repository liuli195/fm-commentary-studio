using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace FmAiCommentary;

internal sealed record PromptSettings
{
    internal static readonly PromptSettings Defaults = new();
    internal string Version => BaseVoiceCache.VoiceKey(JsonSerializer.Serialize(this));
    internal string SpeechInstruction(string direction) =>
        string.IsNullOrWhiteSpace(direction) ? null : 普通解说配音 + " " + direction;
    public string 赛前介绍 { get; init; } = "请写一段本场比赛的赛前介绍，先点明赛事和对阵双方，像电视直播那样讲出一个值得期待的看点。可以从球队近况、双方交锋或首发球员的赛季表现中自由选择一个切入点。只用资料中能核实的事实，数字要准确，不要罗列人名。";
    public string 普通战术分析 { get; init; } = "根据当前比赛数据和走势进行战术分析和点评，写一段符合解说风格的中文解说词。";
    public string 精彩镜头点评 { get; init; } = "请针对这个精彩镜头写一段能自然接在「{原播报}」后面的战术分析或点评。不要用类似的解说台词复述已播台词的内容，要求已播台词+战术分析整段衔接流程自然。";
    public string 普通镜头写词 { get; init; } = "普通镜头：自然地跟着画面，把发生的事讲清楚。";
    public string 精彩镜头写词 { get; init; } = "精彩镜头：让观众第一时间听清关键动作或已经确认的结果，把现场反应落在这一刻；结果未知就停在已看到的动作。具体措辞和语气由你决定。";
    public string 点名正文衔接 { get; init; } = "请在每条解说词的最前面固定放置一个 `{球员}` 占位符，用于表示完成关键动作的球员。\n\n正文必须同时满足两种播报方式：在最前面加上球员名字时自然流畅，去掉球员名字后也能独立成立、语义完整、听起来自然。\n\n正文直接从关键动作或已经确认的结果开始，避免重复介绍动作执行者。不要填写具体球员姓名，不要在占位符后添加逗号、感叹号等连接标点，不要在正文其他位置添加姓名占位符。";
    public EmotionSettings 写词情绪 { get; init; } = new();
    public string 普通解说配音 { get; init; } = BaseVoiceLine.CommentaryBackground;
    public CalloutSettings 球员点名 { get; init; } = new();

    internal sealed record EmotionSettings
    {
        public string 固定解说 { get; init; } = "用一两句话描述场上处境和整段想要的听感，不逐字指定重读或停顿，不指定人名、音色或配音服务。";
        public string 智能解说 { get; init; } = "给配音模型的情绪指令";
    }

    internal sealed record CalloutSettings
    {
        public string 提示词 { get; init; } = "你是足球解说员，请保持激情和快速的解说风格。 用足球现场直播的方式喊出球员的名字，前面的几个字保持快速、清晰、连贯的语调，把情绪和力量集中在最后两个字上，最后两个字明显向上扬起，在最高处收住。";
        public double 语速 { get; init; } = 1.10;
        public double 音量 { get; init; } = 1.00;
        public double 间隔秒数 { get; init; } = 5;
        public bool 关键事件例外 { get; init; } = true;
    }
}

internal sealed class PromptSettingsFile
{
    private readonly string path;
    private readonly Action<string> report;
    private PromptSettings current = PromptSettings.Defaults;

    internal PromptSettingsFile(string directory, Action<string> report)
    {
        path = Path.Combine(directory, "prompts.json");
        this.report = report;
        if (File.Exists(path))
        {
            Read();
            return;
        }
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(file, current, new JsonSerializerOptions
                { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            report?.Invoke("prompts.json 创建失败，沿用默认提示词。");
        }
    }

    private static readonly JsonElement Template = JsonSerializer.SerializeToElement(PromptSettings.Defaults);
    private readonly object gate = new();
    private string lastContents;
    private MatchDiagnostics diagnostics;
    private double attachedAt;
    private readonly System.Diagnostics.Stopwatch elapsed = new();
    private string failure;

    internal void Attach(MatchDiagnostics next, double now)
    {
        lock (gate)
        {
            if (diagnostics == next) return;
            diagnostics = next;
            attachedAt = now;
            elapsed.Restart();
            RecordSettings("加载", failure);
        }
    }

    private void RecordSettings(string action, string error)
    {
        failure = error;
        diagnostics?.Add(attachedAt + elapsed.Elapsed.TotalSeconds, "callout-settings", new
        {
            action, version = current.Version, fallback = error != null, error,
            interval = current.球员点名.间隔秒数, exceptions = current.球员点名.关键事件例外,
        });
    }

    internal PromptSettings ForTask(string task, PromptSettings snapshot = null)
    {
        var settings = snapshot ?? Read();
        if (MatchDiagnostics.Current is { } job) job.Settings = settings.Version;
        report?.Invoke($"提示词版本：{task}，{settings.Version}");
        return settings;
    }

    internal PromptSettings Read()
    {
        lock (gate)
        {
            try
            {
                var contents = File.ReadAllText(path);
                if (contents == lastContents) return current;
                lastContents = contents;
                using var document = JsonDocument.Parse(contents);
                Validate(document.RootElement, Template, "$");
                var next = document.RootElement.Deserialize<PromptSettings>();
                if (next.精彩镜头点评.IndexOf("{原播报}", StringComparison.Ordinal) !=
                    next.精彩镜头点评.LastIndexOf("{原播报}", StringComparison.Ordinal))
                    throw new InvalidDataException("精彩镜头点评中的重复{原播报}");
                var callout = next.球员点名;
                if (!new VoiceDelivery(callout.语速).IsValid) throw new InvalidDataException("球员点名.语速");
                if (!new VoiceDelivery(Volume: callout.音量).IsValid) throw new InvalidDataException("球员点名.音量");
                if (!double.IsFinite(callout.间隔秒数) || callout.间隔秒数 < 0) throw new InvalidDataException("球员点名.间隔秒数");
                current = next;
                RecordSettings("生效", null);
            }
            catch (JsonException error)
            {
                RecordSettings("回退", $"格式错误，第 {error.LineNumber + 1} 行，第 {error.BytePositionInLine + 1} 字节");
                report?.Invoke($"prompts.json 第 {error.LineNumber + 1} 行，第 {error.BytePositionInLine + 1} 字节 {error.Path} 格式错误，沿用上一版有效提示词。");
            }
            catch (InvalidDataException error)
            {
                RecordSettings("回退", "提示词设置无效");
                report?.Invoke($"prompts.json {error.Message} 无效，沿用上一版有效提示词。");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                lastContents = null;
                RecordSettings("回退", "无法读取提示词");
                report?.Invoke("prompts.json 暂时无法读取，沿用上一版有效提示词。");
            }
            return current;
        }
    }

    private static void Validate(JsonElement value, JsonElement template, string field)
    {
        if (template.ValueKind == JsonValueKind.True && value.ValueKind == JsonValueKind.False) return;
        try
        {
            if (value.ValueKind != template.ValueKind ||
                value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
                throw new InvalidDataException(field);
            if (value.ValueKind != JsonValueKind.Object) return;
            var seen = new HashSet<string>();
            foreach (var item in value.EnumerateObject())
            {
                if (!template.TryGetProperty(item.Name, out var rule))
                    throw new InvalidDataException(field + " 中存在未知项");
                if (!seen.Add(item.Name)) throw new InvalidDataException(field + "." + item.Name);
                Validate(item.Value, rule, field + "." + item.Name);
            }
        }
        catch (InvalidOperationException error)
        {
            // JsonDocument defers decoding escaped Unicode in both property names and string values.
            throw new InvalidDataException(field, error);
        }
    }
}
