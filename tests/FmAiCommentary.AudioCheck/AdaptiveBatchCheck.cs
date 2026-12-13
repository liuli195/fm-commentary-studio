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
    internal static void CheckRetry()
    {
        var status = new AdaptiveStatus();
        var denial = AdaptiveRetry.PauseReason(new HttpRequestException(null, null, HttpStatusCode.Unauthorized));
        status.Pause(denial);
        status.Update("暂时失败");
        if (!status.Paused || !status.Message.Contains("401"))
            throw new InvalidDataException("A concurrent retry must not lift a service pause.");
        status.Update(null);
        if (!status.Paused || !status.Message.Contains("401"))
            throw new InvalidDataException("A concurrent publish must preserve the service pause reason.");
        status.Reset();
        if (status.Paused || status.Message != null)
            throw new InvalidDataException("Reloading configuration must clear a service pause.");

        var missing = new MissingAudio();
        missing.Record("a", new CommentaryCue(CommentaryScene.Woodwork, "test", 1, 0, "woodwork/post"));
        var post = missing.Next("a").Value;
        var task = AdaptiveDraftTask.Missing(post);
        var retries = new AdaptiveDraftRetries();
        retries.Result(task, 0, 0, 1);
        missing.Record("a", new CommentaryCue(CommentaryScene.Goal, "test", 2, 0, "goal"));
        missing.Record("a", new CommentaryCue(CommentaryScene.HeldSave, "test", 3, 0, "heldsave"));
        foreach (var scene in new[] { CommentaryScene.Goal, CommentaryScene.HeldSave })
        {
            var next = missing.Next("a", eligible: entry => retries.Allows(AdaptiveDraftTask.Missing(entry), 29));
            if (next?.Scene != scene || !missing.Complete(next.Value))
                throw new InvalidDataException("Other repairs must finish during the post retry delay.");
        }
        if (retries.Allows(task, 29) || !retries.Allows(task, 30) ||
            !retries.Allows(task with { Voice = "b" }, 1) || !retries.Allows(task with { Repeat = true }, 1))
            throw new InvalidDataException("A rejected draft must wait 30 seconds only for its own voice and purpose.");
        retries.Result(task, 30, 0, 1);
        retries.Result(task, 60, 0, 1);
        if (retries.Allows(task, 3600)) throw new InvalidDataException("Stop after three rejected drafts.");
        retries.Reset();
        if (!retries.Allows(task, 61)) throw new InvalidDataException("Reload must allow a corrected draft.");
        retries.Result(task, 61, 0, 1);
        string restored = null;
        retries.Result(task, 91, 1, 1, record: message => restored = message);
        if (restored == null || !restored.Contains("第 2 次") || !restored.Contains("重试") || !restored.Contains("恢复成功"))
            throw new InvalidDataException("Identify the retry attempt and recovery in the writing log.");
        if (retries.Attempt(task) != 1) throw new InvalidDataException("Recovery must clear the failure count.");

        var backlog = new RepeatBacklog();
        var drafts = new AdaptiveBatchDrafts();
        var rotation = new RepetitionPlanItem(post.Scene, post.Position, 2, 0, Rotation: true, Retired: "clip-a");
        backlog.Replace("a", new[] { rotation });
        var target = AdaptiveBatchTarget.From(rotation);
        var ready = new BaseVoiceLine(post.Scene, "击中立柱！", post.Position, "自然。");
        drafts.Accept("a", target, 2, Array.Empty<BaseVoiceLine>(), retries, 0);
        drafts.Accept("a", target, 2, Array.Empty<BaseVoiceLine>(), retries, 30);
        drafts.Accept("a", target, 2, new[] { ready }, retries, 60);
        if (drafts.Plan(backlog.Pending("a"), retries, "a", 3600).Length != 0 ||
            backlog.Next("a", item => drafts.Has(AdaptiveBatchTarget.From(item))) != rotation ||
            drafts.Take(target) != ready ||
            !retries.Allows(new("a", target with { Retired = "clip-b" }, true), 61))
            throw new InvalidDataException("The final attempt must preserve valid replies and other replacement jobs.");
    }

    internal static async Task CheckCalloutFormat(ModelChoice profile)
    {
        await CheckRequestIds(profile);
        var folder = Directory.CreateTempSubdirectory("fm-callout-script-");
        try
        {
            var cache = new BaseVoiceCache(folder.FullName);
            using var pcm = new MemoryStream(new byte[] { 80, 1, 100, 1, 130, 1 });
            var audio = WavePcm.WrapMono16(pcm, 24000);
            foreach (var body in new[] { "起脚打门！", "他将球扑出！", "哈兰德打进乌龙球！", "Haaland scores!", "10号染红！", "⚽ゴール！" })
            {
                var original = "{球员}" + body;
                using var http = new HttpClient(new TestHttpHandler(async request =>
                {
                    var prompt = (string)JsonNode.Parse(await request.Content.ReadAsStringAsync())["messages"][0]["content"];
                    if (!prompt.Contains("点名对象是进球者") || !prompt.Contains("两种播报方式") || !prompt.Contains("不要填写具体球员姓名"))
                        throw new InvalidDataException("The model needs the subject and dual-use script instructions.");
                    var content = JsonSerializer.Serialize(new { text = original, direction = "自然。", parameters = new { } });
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })),
                    };
                }));
                var draft = await AdaptiveLineWriter.WriteAsync(new TextModelClient(http), profile, CommentaryScene.Goal, "goal", default);
                var prepared = await cache.PrepareAdaptiveAudio(draft, (line, _) => line.Text == body ? Task.FromResult(audio) :
                    throw new InvalidDataException("Speech must receive only the body."), default);
                var signature = Guid.NewGuid().ToString();
                cache.TryCommitAdaptive(signature, prepared, null, default);
                var catalog = new RecordingCatalog(new Random(0));
                var (saved, clip) = new BaseVoiceCache(folder.FullName).ReadAdaptive(signature).Single();
                catalog.Add(saved.Scene, clip, saved.Position);
                var selected = catalog.Reserve(new CommentaryCue(CommentaryScene.Goal, "EventGoal", 100, 1));
                if (selected?.Subject != CalloutRole.Scorer || selected.Clip.Text != body || selected.Clip.OriginalText != original)
                    throw new InvalidDataException("A valid slot must survive recording and selection: " + original);
            }
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckRequestIds(ModelChoice profile)
    {
        var retries = new AdaptiveDraftRetries();
        var task = AdaptiveDraftTask.Missing(new MissingRecording("a", CommentaryScene.Goal, "goal", 1));
        foreach (var batch in new[] { false, true })
        {
            string sent = null;
            Guid? received = null;
            string log = null;
            using var http = new HttpClient(new TestHttpHandler(request =>
            {
                sent = request.Headers.GetValues("X-Client-Request-Id").Single();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"choices":[{"message":{"content":"[]"}}]}""")
                });
            }));
            var writer = new TextModelClient(http, (_, _, _) =>
                new RecordTextDispatch(Guid.NewGuid(), () => (_, _, _, _, _) => { }, _ => { }));
            if (batch)
            {
                var lines = await AdaptiveLineWriter.WriteAsync(writer, profile,
                    new[] { new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 2, null) }, default,
                    onRequest: id => received = id);
                new AdaptiveBatchDrafts().Accept("a", task.Target, 2, lines.Single(), retries, 0,
                    request: received, record: message => log = message);
            }
            else
            {
                try
                {
                    await AdaptiveLineWriter.WriteAsync(writer, profile, CommentaryScene.Goal, "goal", default,
                        onRequest: id => received = id);
                    throw new Exception("Expected a malformed single draft.");
                }
                catch (InvalidDataException)
                {
                    retries.Result(task, 0, 0, 1, request: received, record: message => log = message);
                }
            }
            if (sent == null || log == null || !log.Contains(sent) || !log.Contains("等待30秒"))
                throw new InvalidDataException("Retry diagnostics must use the dispatched request outside a match.");
        }
    }

    internal static async Task RunMixed(ModelChoice profile)
    {
        var ordinary = new AdaptiveWritingTask(CommentaryScene.OneTwoPass, "onetwopass", 1, null);
        var goal = new AdaptiveWritingTask(CommentaryScene.Goal, "goal", 1, null);
        var backgroundEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBackground = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new TestHttpHandler(async request =>
        {
            var body = JsonNode.Parse(await request.Content.ReadAsStringAsync());
            var prompt = body["messages"][0]["content"].GetValue<string>();
            if (prompt.Contains("pitch", StringComparison.Ordinal) ||
                !prompt.Contains("语气指令也不要要求改变音高", StringComparison.Ordinal))
                throw new InvalidDataException("Fixed recording prompts must use the speech service's default pitch.");
            string content;
            if (prompt.Contains("【任务 01｜需要 1 条】", StringComparison.Ordinal))
            {
                backgroundEntered.SetResult(true);
                await releaseBackground.Task;
                if (!prompt.Contains("任务 01：普通镜头：", StringComparison.Ordinal) ||
                    !prompt.Contains("任务 02：精彩镜头：", StringComparison.Ordinal) ||
                    prompt.Split("{球员}").Length != 2 || prompt.IndexOf("{球员}", StringComparison.Ordinal) < prompt.IndexOf("任务 02：", StringComparison.Ordinal))
                    throw new InvalidDataException("Only the goal in a mixed batch should require a player slot.");
                content = """
                    [
                      {"taskId":"02","text":"{球员}球进网了！","direction":"兴奋。","parameters":{}},
                      {"taskId":"01","text":"给出去，人往前，球又回来了！","direction":"跟着跑动推进。","parameters":{"speed":1.15,"volume":0.9,"pitch":-3}}
                    ]
                    """;
            }
            else
                content = """{"text":"好一个二过一！","direction":"眼看着球一路传回来。","parameters":{"speed":0.92,"volume":1.1,"pitch":"旧格式忽略"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } })),
            };
        }));
        var client = new TextModelClient(http);
        var batch = AdaptiveLineWriter.WriteAsync(client, profile, new[] { ordinary, goal }, default);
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
            first[1].Single().Position != goal.Position || first[1].Single().Text != "球进网了！")
            throw new InvalidDataException("A mixed batch must route fixed highlights and ordinary lines to their task.");
        if (urgent.Delivery != new VoiceDelivery(0.92, 1.1) ||
            first[0].Single().Delivery != new VoiceDelivery(1.15, 0.9))
            throw new InvalidDataException("An old pitch setting must not affect the speed and volume of fixed recordings.");
        Console.WriteLine("Shared writer: verified urgent single and mixed fixed recording batch.");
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
                  {"taskId":"01","text":"{球员}起脚！进了！这一脚把全场都点燃了！","direction":"结果确认后爆发。","parameters":{"speed":1.15}},
                  {"taskId":"02","text":"{球员}这一脚砸中横梁！","direction":"意外。","parameters":{"speed":7}},
                  {"taskId":"03","text":"传出去，再接回来，配合漂亮！","direction":"和旧台词重复。","parameters":{}},
                  {"taskId":"03","text":"他传完就跑，队友再把球送回去！","direction":"追着传跑节奏。","parameters":{}}
                ]
                """ : """
                [
                  {"taskId":"02","text":"先给队友，再往防守身后钻，回球真及时！","direction":"传跑衔接很快。","parameters":{}},
                  {"taskId":"01","text":"{球员}这一脚砸中横梁！","direction":"打中横梁时遗憾又惊讶。","parameters":{}}
                ]
                """;
            var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }));
        var writer = new TextModelClient(http);
        try
        {
            var retries = new AdaptiveDraftRetries();
            async Task<int[]> WritePending(float now)
            {
                var plan = draftStore.Plan(backlog.Pending(key), retries, key, now);
                var tasks = plan.Select(item => new AdaptiveWritingTask(item.Target.Scene, item.Target.Position, item.Count,
                    AdaptiveRecordingRun.ReadKnownStatements(cache, signature, item.Target.Position,
                        Starter(item.Target.Position), default))).ToArray();
                var result = await AdaptiveLineWriter.WriteAsync(writer, profile, tasks, default);
                for (var index = 0; index < result.Length; index++)
                    draftStore.Accept(key, plan[index].Target, plan[index].Count, result[index], retries, now);
                return result.Select(lines => lines.Length).ToArray();
            }

            async Task PublishReady()
            {
                while (backlog.Next(key, item => draftStore.Has(AdaptiveBatchTarget.From(item))) is { } pending)
                {
                    var line = draftStore.Take(AdaptiveBatchTarget.From(pending)).Value;
                    if (line.Scene != pending.Scene || line.Position != pending.Position)
                        throw new InvalidDataException("Writing reply was associated with the wrong recording position.");
                    await AdaptiveRecordingCheck.PrepareAsync(cache, signature,
                        new MissingRecording(key, pending.Scene, pending.Position, 0),
                        (_, _, _) => Task.FromResult(line), (_, _) =>
                        {
                            speechCalls++;
                            return Task.FromResult(WavePcm.WrapMono16(new MemoryStream(new byte[] { 1, 0 }), 24000));
                        }, default, Starter(pending.Position));
                    backlog.Complete(key, pending.Position);
                }
            }

            var first = await WritePending(0);
            if (!first.SequenceEqual(new[] { 1, 0, 2 }) ||
                draftStore.Plan(backlog.Pending(key)).Sum(item => item.Count) != 2)
                throw new InvalidDataException("Valid shuffled replies, missing items and duplicates were handled incorrectly.");
            await PublishReady();
            if (draftStore.Plan(backlog.Pending(key), retries, key, 29).Length != 0)
                throw new InvalidDataException("Only unavailable batch items must wait before writing again.");
            var remaining = draftStore.Plan(backlog.Pending(key), retries, key, 30);
            if (speechCalls != 3 || remaining.Select(item => (item.Target.Position, item.Count))
                .SequenceEqual(new[] { ("woodwork/bar", 1), ("onetwopass", 1) }) == false)
                throw new InvalidDataException("The accepted lines were not published before requesting only the missing items.");
            if (!(await WritePending(30)).SequenceEqual(new[] { 1, 1 }))
                throw new InvalidDataException("The second reply must fill exactly the remaining tasks.");
            await PublishReady();
            if (writerCalls != 2 || speechCalls != 5 || backlog.Pending(key).Any() ||
                cache.ReadAdaptiveStatements(signature, "goal", default).Length != 1 ||
                cache.ReadAdaptiveStatements(signature, "woodwork/bar", default).Length != 1 ||
                cache.ReadAdaptiveStatements(signature, "onetwopass", default).Length != 3 ||
                !capturedPrompts[0].Contains("【任务 03｜需要 3 条】", StringComparison.Ordinal) ||
                capturedPrompts.Any(prompt => prompt.Contains("【已有台词】", StringComparison.Ordinal) ||
                    prompt.Contains(previous, StringComparison.Ordinal)) ||
                capturedPrompts[1].Contains("【任务 03", StringComparison.Ordinal) ||
                capturedPrompts[1].Contains("进球已确认", StringComparison.Ordinal) ||
                capturedPrompts[1].Contains("给出去，人往前走，球又回来了！", StringComparison.Ordinal))
                throw new InvalidDataException("Batching must preserve scenes, counts and local duplicate checks without sending existing lines.");
            Console.WriteLine("Batch writing: 5 requested, accepted 3 from shuffled partial reply; published those 3; requested only 2 missing; published 5 total.");
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }
}
