using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class AdaptiveBatchCheck
{
    internal static async Task RunMixed(ModelChoice profile)
    {
        var old = LiveCommentaryLines.Starters(LiveScene.Goal);
        var ordinary = new AdaptiveWritingTask(CommentaryScene.OneTwoPass, "onetwopass", 1, Array.Empty<string>());
        var live = AdaptiveWritingTask.ForLive(LiveScene.Goal, 2, old);
        var interception = AdaptiveWritingTask.ForLive(LiveScene.Interception, 1, Array.Empty<LiveLineTemplate>());
        string previousHighlightStyle = null;
        string previousHighlightRules = null;
        var requests = 0;
        var backgroundEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBackground = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            var prompt = body["messages"][0]["content"].GetValue<string>();
            var number = System.Threading.Interlocked.Increment(ref requests);
            if (prompt.Split("【解说风格】", StringSplitOptions.None).Length != 2 ||
                prompt.Split("【输出规范】", StringSplitOptions.None).Length != 2 ||
                !prompt.Contains("把兴奋推到最高", StringComparison.Ordinal))
                throw new InvalidDataException("Every kind of request must share one style and one output section.");
            if (number is 1 or 3)
            {
                var paragraphs = prompt.Split("\n\n", StringSplitOptions.None);
                var style = paragraphs.Single(paragraph => paragraph.StartsWith("精彩镜头：", StringComparison.Ordinal));
                var rules = paragraphs.Single(paragraph => paragraph.StartsWith("采用「精彩镜头」的任务", StringComparison.Ordinal));
                if (prompt.Contains("精彩镜头（任务", StringComparison.Ordinal) ||
                    number == 3 && (style != previousHighlightStyle || rules != previousHighlightRules))
                    throw new InvalidDataException("Changing task numbers must leave the shared highlight style and output rules identical.");
                previousHighlightStyle = style;
                previousHighlightRules = rules;
            }
            if (number == 1)
            {
                backgroundEntered.SetResult(true);
                await releaseBackground.Task;
                var tasksAt = prompt.IndexOf("【任务 01", StringComparison.Ordinal);
                var outputAt = prompt.IndexOf("【输出规范】", StringComparison.Ordinal);
                var styleAt = prompt.IndexOf("直接跟着一个已知动作讲", StringComparison.Ordinal);
                var lengthAt = prompt.IndexOf("最多 45 个字符", StringComparison.Ordinal);
                var namingAt = prompt.IndexOf("句首必须保留一个 {球员}", StringComparison.Ordinal);
                if (!prompt.Contains("【任务 02｜需要 2 条】", StringComparison.Ordinal) ||
                    !prompt.Contains("【任务 01｜需要 1 条】\n采用风格：普通解说\n\n【场景描述】", StringComparison.Ordinal) ||
                    !prompt.Contains("【任务 02｜需要 2 条】\n采用风格：精彩镜头\n\n【场景描述】", StringComparison.Ordinal) ||
                    !prompt.Contains("【任务 03｜需要 1 条】\n采用风格：精彩镜头\n\n【场景描述】", StringComparison.Ordinal) ||
                    !prompt.Contains("省去比分播报", StringComparison.Ordinal) ||
                    styleAt < 0 || styleAt >= tasksAt || lengthAt <= outputAt || namingAt <= outputAt ||
                    !prompt.Contains("不要自行编造或写入任何具体球员姓名", StringComparison.Ordinal) ||
                    prompt.Split("【已有台词】", StringSplitOptions.None).Length != 2)
                    throw new InvalidDataException("A mixed batch must keep dramatic style in the style section, length in the output section, and each task's facts and old lines together.");
            }
            if (number == 2 && (prompt.Contains("【任务 ", StringComparison.Ordinal) ||
                !prompt.Contains("采用风格：普通解说\n\n【场景描述】", StringComparison.Ordinal)))
                throw new InvalidDataException("An urgent request must use the single object format even while a batch is waiting.");
            if (number == 3 && (!prompt.Contains("【任务 01｜需要 1 条】", StringComparison.Ordinal) ||
                prompt.Contains("【任务 02", StringComparison.Ordinal) ||
                !prompt.Contains("球进网了！我都顾不上喘气了！", StringComparison.Ordinal)))
                throw new InvalidDataException("Retry must only ask for the still-missing line and include the accepted text.");
            var content = number switch
            {
                1 => """
                    [
                      {"taskId":"03","text":"{球员}传球才过半道，球就被截走了！","direction":"像当场看到球权突然易手。","parameters":{}},
                      {"taskId":"02","text":"{球员}球进网了！我都顾不上喘气了！","direction":"让兴奋一下冲出来。","parameters":{}},
                      {"taskId":"02","text":"{球员}球进网了，我都顾不上喘气了！","direction":"同一句。","parameters":{}},
                      {"taskId":"02","text":"哎哟，终于进了！","direction":"缺少占位。","parameters":{}},
                      {"taskId":"02","text":"这球进了！{球员}真行！","direction":"位置错误。","parameters":{}},
                      {"taskId":"02","text":"{球员}{球员}球进了！","direction":"重复占位。","parameters":{}},
                      {"taskId":"02","text":"{球员}，进了！","direction":"删名后标点悬空。","parameters":{}},
                      {"taskId":"02","text":"{球员}进了！现在的比分是{细节}。","direction":"播报比分。","parameters":{}},
                      {"taskId":"01","text":"给出去，人往前，球又回来了！","direction":"跟着跑动推进。","parameters":{"speed":1.15}}
                    ]
                    """,
                2 => """{"text":"好一个二过一！","direction":"眼看着球一路传回来。","parameters":{}}""",
                3 => """[{"taskId":"01","text":"{球员}球进了！哎哟，这一嗓子喊得我自己都吓一跳！","direction":"惊喜过后仍很兴奋。","parameters":{}}]""",
                _ => throw new InvalidDataException("Unexpected extra offline request."),
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })),
            };
        }));
        var client = new TextModelClient(http);
        var batch = AdaptiveLineWriter.WriteAsync(client, profile, new[] { ordinary, live, interception }, default);
        await backgroundEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        BaseVoiceLine urgent;
        try
        {
            urgent = await AdaptiveLineWriter.WriteAsync(client, profile, ordinary.Scene, ordinary.Position, default)
                .WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { releaseBackground.TrySetResult(true); }
        var first = await batch;
        if (urgent.Text != "好一个二过一！" || first[0].Single().Position != ordinary.Position ||
            first[2].Single().Position != interception.Position ||
            first[1].Single().Text != "{球员}球进网了！我都顾不上喘气了！")
            throw new InvalidDataException("Mixed results must map to their tasks, preserving only a live name slot and rejecting duplicate or score copy.");
        var accepted = LiveLineLibrary.Draft(LiveScene.Goal, first[1][0]);
        var remaining = AdaptiveWritingTask.ForLive(LiveScene.Goal, live.Count - first[1].Length, old.Append(accepted).ToArray());
        var retry = await AdaptiveLineWriter.WriteAsync(client, profile, new[] { remaining }, default);
        if (retry[0].Length != 1 || requests != 3)
            throw new InvalidDataException("One follow-up must fill the missing live draft.");
        foreach (var template in new[] { accepted, LiveLineLibrary.Draft(LiveScene.Goal, retry[0][0]) })
        {
            var named = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Goal, "佩德里"), null, new[] { template });
            var unnamed = LiveCommentaryLines.Choose(new LiveLineFacts(LiveScene.Goal), null, new[] { template });
            if (!named.Named || unnamed.Named || named.Text != "佩德里！" + unnamed.Text ||
                unnamed.Text != template.Text["{球员}".Length..] || named.Speech.WithoutPlayer != unnamed.Speech.Full)
                throw new InvalidDataException("The same new draft must play with the game's name and without the name.");
        }
        try
        {
            await AdaptiveLineWriter.WriteAsync(client, profile,
                new[] { live with { Count = AdaptiveLineWriter.BackgroundLinesPerRequest }, ordinary }, default);
            throw new InvalidDataException("An oversized batch must be split before reaching the writer.");
        }
        catch (ArgumentException) when (requests == 3) { }
        Console.WriteLine("Shared writer: urgent single did not wait for the mixed batch; shuffled results mapped and only the reject was requested again.");
    }

    internal static async Task Run(ModelChoice profile)
    {
        const string signature = "offline-batch-test";
        var key = BaseVoiceCache.VoiceKey(signature);
        var draftStore = new AdaptiveBatchDrafts();
        var backlog = new RepeatBacklog();
        backlog.Replace(key, new[]
        {
            new RepetitionPlanItem(CommentaryScene.Goal, "goal", 1, 4),
            new RepetitionPlanItem(CommentaryScene.Woodwork, "woodwork/bar", 1, 3),
            new RepetitionPlanItem(CommentaryScene.OneTwoPass, "onetwopass", 3, 2),
        });
        var workspace = Directory.CreateTempSubdirectory("fm-batch-writing-");
        var cache = new BaseVoiceCache(workspace.FullName);
        var writerCalls = 0;
        var speechCalls = 0;
        var capturedPrompts = new string[2];
        const string previous = "传出去，再接回来，配合漂亮！";
        string[] Starter(string position) => position == "onetwopass" ? new[] { previous } : Array.Empty<string>();
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            var messages = body["messages"].AsArray();
            if (request.RequestUri.Host != "example.invalid" || messages.Count != 1 ||
                messages[0]["role"].GetValue<string>() != "user")
                throw new InvalidDataException("Expected one offline writing message.");
            var prompt = messages[0]["content"].GetValue<string>();
            capturedPrompts[writerCalls] = prompt;
            var content = writerCalls++ == 0 ? """
                [
                  {"taskId":"03","text":"给出去，人往前走，球又回来了！","direction":"跟着跑动推进。","parameters":{}},
                  {"taskId":"99","text":"未知任务。","direction":"测试。","parameters":{}},
                  {"taskId":"03","text":"{球员}给出去，人往前走，球又回来了！","direction":"重复台词。","parameters":{}},
                  {"taskId":"01","text":"起脚！进了！这一脚把全场都点燃了！","direction":"结果确认后爆发。","parameters":{"speed":1.15}},
                  {"taskId":"02","text":"这一脚砸中横梁！","direction":"意外。","parameters":{"speed":7}},
                  {"taskId":"03","text":"传出去，再接回来，配合漂亮！","direction":"和旧台词重复。","parameters":{}},
                  {"taskId":"03","text":"他传完就跑，队友再把球送回去！","direction":"追着传跑节奏。","parameters":{}}
                ]
                """ : """
                [
                  {"taskId":"02","text":"先给队友，再往防守身后钻，回球真及时！","direction":"传跑衔接很快。","parameters":{}},
                  {"taskId":"01","text":"哎呀，横梁！这一声可真响！","direction":"打中横梁时遗憾又惊讶。","parameters":{}}
                ]
                """;
            var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }));
        var writer = new TextModelClient(http);
        try
        {
            async Task<int[]> WritePending()
            {
                var plan = draftStore.Plan(backlog.Pending(key));
                var tasks = plan.Select(item => new AdaptiveWritingTask(item.Target.Scene, item.Target.Position, item.Count,
                    AdaptiveRecordingRun.ReadKnownStatements(cache, signature, item.Target.Position,
                        Starter(item.Target.Position), default))).ToArray();
                var result = await AdaptiveLineWriter.WriteAsync(writer, profile, tasks, default);
                for (var index = 0; index < result.Length; index++)
                    draftStore.Add(plan[index].Target, result[index]);
                return result.Select(lines => lines.Length).ToArray();
            }

            async Task PublishReady()
            {
                while (backlog.Next(key, item => draftStore.Has(AdaptiveBatchTarget.From(item))) is { } pending)
                {
                    var line = draftStore.Take(AdaptiveBatchTarget.From(pending)).Value;
                    if (line.Scene != pending.Scene || line.Position != pending.Position)
                        throw new InvalidDataException("Writing reply was associated with the wrong recording position.");
                    await AdaptiveRecordingRun.PrepareAsync(cache, signature,
                        new MissingRecording(key, pending.Scene, pending.Position, 0),
                        (_, _, _) => Task.FromResult(line), (_, _) =>
                        {
                            speechCalls++;
                            return Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000));
                        }, default, Starter(pending.Position));
                    backlog.Complete(key, pending.Position);
                }
            }

            var first = await WritePending();
            if (!first.SequenceEqual(new[] { 1, 0, 2 }) ||
                draftStore.Plan(backlog.Pending(key)).Sum(item => item.Count) != 2)
                throw new InvalidDataException("Valid shuffled replies, missing items and duplicates were handled incorrectly.");
            await PublishReady();
            var remaining = draftStore.Plan(backlog.Pending(key));
            if (speechCalls != 3 || remaining.Select(item => (item.Target.Position, item.Count))
                .SequenceEqual(new[] { ("woodwork/bar", 1), ("onetwopass", 1) }) == false)
                throw new InvalidDataException("The accepted lines were not published before requesting only the missing items.");
            if (!(await WritePending()).SequenceEqual(new[] { 1, 1 }))
                throw new InvalidDataException("The second reply must fill exactly the remaining tasks.");
            await PublishReady();
            if (writerCalls != 2 || speechCalls != 5 || backlog.Pending(key).Any() ||
                cache.ReadAdaptiveStatements(signature, "goal", default).Length != 1 ||
                cache.ReadAdaptiveStatements(signature, "woodwork/bar", default).Length != 1 ||
                cache.ReadAdaptiveStatements(signature, "onetwopass", default).Length != 3 ||
                !capturedPrompts[0].Contains("【任务 03｜需要 3 条】", StringComparison.Ordinal) ||
                capturedPrompts[0].Split("【已有台词】", StringSplitOptions.None).Length != 2 ||
                capturedPrompts[1].Contains("【任务 03", StringComparison.Ordinal) ||
                capturedPrompts[1].Contains("进球已确认", StringComparison.Ordinal) ||
                !capturedPrompts[1].Contains("给出去，人往前走，球又回来了！", StringComparison.Ordinal))
                throw new InvalidDataException("Batching did not preserve scenes, counts and already accepted statements.");
            Console.WriteLine("Batch writing: 5 requested, accepted 3 from shuffled partial reply; published those 3; requested only 2 missing; published 5 total.");
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }
}
