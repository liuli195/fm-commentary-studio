using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FmAiCommentary;

internal static class TacticalFollowUpCheck
{
    internal static async Task Run(ModelChoice voice, string response)
    {
        static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static MatchSnapshot Frame(int clock, int index = 0, string code = null, int home = 0,
            MatchMode mode = MatchMode.Highlights, bool fast = false) =>
            new MatchSnapshot(clock, home, 0, mode, code == null ? Array.Empty<MatchSignal>() :
                new[] { new MatchSignal(index, clock, code, team: "Home", playerText: "林海") }) { FastForwarding = fast };

        var preparation = new TacticalPreparation();
        var match = new MatchCommentary(reportHighlightQueued: preparation.OfferHighlight);
        match.SetPlaybackIntervals(0, 0, 25);
        using var handler = new LocalSpeech();
        using var http = new HttpClient(handler);
        var speech = new DoubaoSpeechClient(http);
        const string text = "林海这脚打中立柱，他曾经为海港踢过联赛。";
        var line = new LiveLine("tactics/sample", text, "", default, new SpokenLine(text), true);
        var budget = new MatchStreamingBudget(DoubaoSpeechClient.EstimateBillableCharacters(text) * MatchStreamingBudget.YuanPerCharacter);

        CommentaryCue Select(MatchSnapshot frame, double now, bool playing = false, bool recordings = true, bool timing = true) =>
            preparation.Observe(match, frame, now, playing, _ => recordings, _ => true,
                timing, budget.CanRequest, out _).Next;

        LiveSpeechAudio Send(CommentaryCue cue) => new(speech, voice, cue, cue.LiveLine,
            allowDispatch: characters => preparation.ReserveSpeech(cue.LiveLine.Speech, budget, characters));

        var diagnosticDirectory = System.IO.Directory.CreateTempSubdirectory("fm-commentary-diagnostic-");
        var diagnosticPath = System.IO.Path.Combine(diagnosticDirectory.FullName, "probe.log");
        try
        {
            var diagnostics = new PlaybackLog(diagnosticPath, _ => { });
            foreach (var scenario in new[] { "写词留白", "写词失败", "写词仍未完成", "回放", "快进", "重点播报接管" })
            {
                var diagnosticTimeline = new PlaybackTimeline();
                void RecordEvidence(CommentaryCue cue, double? now, string action, string detail)
                {
                    diagnostics.Enqueue(diagnosticTimeline.Note(cue, now ?? 33, DateTimeOffset.UnixEpoch, action, detail));
                    diagnosticTimeline.RecordCueEvidence(diagnostics, cue, now ?? 33, action, detail);
                }
                var samplePreparation = new TacticalPreparation { ReportDiagnostic = RecordEvidence };
                void RecordCue(CommentaryCue cue, string action, string detail) => RecordEvidence(cue, 33, action, detail);
                var sampleMatch = new MatchCommentary((cue, reason) => RecordCue(cue, "未播放", reason),
                    reportHighlightQueued: samplePreparation.OfferHighlight, reportQueued: cue => RecordCue(cue, "入队", ""));
                sampleMatch.SetPlaybackIntervals(0, 0, 25);
                var incident = Frame(18299, 1445, "EventVarResultRefIsGoal", home: 1);
                var confirmed = samplePreparation.Observe(sampleMatch, incident, 30, false, _ => true, _ => true, true, true, out _).Next;
                Check(confirmed?.Scene == CommentaryScene.VarGoalConfirmed, "The sample must play the confirmed goal first.");
                sampleMatch.MarkPlaybackStarted(confirmed, 30);
                samplePreparation.RememberHighlightText(confirmed, "裁判确认进球有效。");
                var draft = new TaskCompletionSource<LiveLine>();
                Check(samplePreparation.TryStartWriting(sampleMatch, incident, 30, 0, (_, _) => draft.Task, followUpSeconds: 0),
                    "The confirmed goal must start the follow-up.");
                if (scenario is "写词留白" or "写词失败")
                {
                    if (scenario == "写词失败") draft.SetException(new InvalidOperationException("测试写词失败"));
                    else draft.SetResult(null);
                    samplePreparation.AdvanceWriting(sampleMatch, incident, 31, 0,
                        _ => throw new InvalidOperationException("An empty draft cannot reach speech."), _ => { });
                }
                else if (scenario == "写词仍未完成")
                    samplePreparation.EndOriginal(confirmed, 33.052, natural: true);
                else if (scenario == "重点播报接管")
                {
                    var urgent = samplePreparation.Observe(sampleMatch, Frame(18300, 1450, "EventShotHitsPost", home: 1),
                        33, false, _ => true, _ => true, true, true, out _).Next;
                    Check(urgent?.Scene == CommentaryScene.Woodwork, "The new shot must take precedence.");
                }
                else
                    samplePreparation.Observe(sampleMatch, Frame(18299, home: 1,
                        mode: scenario == "回放" ? MatchMode.Replay : MatchMode.Highlights, fast: scenario == "快进"), 33,
                        true, _ => true, _ => true, false, true, out _);
                var substitution = new MatchSnapshot(18304, 1, 0, MatchMode.Highlights, new[]
                {
                    new MatchSignal(1446, 18304, "EventDoubleSubstitution"),
                    new MatchSignal(1447, 18304, "EventTripleSubstitution"),
                });
                var next = samplePreparation.Observe(sampleMatch, substitution, 33.471, false, _ => true, _ => true,
                    true, true, out _).Next;
                Check(next?.SignalIndex is 1446 or 1447, $"Expected a distinct substitution, received {next?.Source ?? "none"}.");
                RecordCue(next, "开播", "");
                sampleMatch.MarkPlaybackStarted(next, 33.471);
                sampleMatch.SetPlaybackIntervals(18, 0, 25);
                samplePreparation.Observe(sampleMatch, Frame(18307, home: 1), 33.7, true, _ => true, _ => true,
                    true, true, out _);
                Check(diagnostics.TryFlush(TimeSpan.FromSeconds(3)), "The production log must finish writing during shutdown.");
                var export = await diagnostics.ExportAsync(diagnosticDirectory.FullName, $"诊断-{scenario}.log");
                var exported = System.IO.File.ReadAllLines(export);
                var entries = exported.Where(item => item.Contains($"场次 {diagnosticTimeline.Match:N}")).ToArray();
                var evidence = exported.Where(item => item.Contains(PlaybackLog.EvidencePrefix)).ToArray();
                System.IO.File.Delete(export);
                Check(evidence.Any(item => item.Contains(diagnosticTimeline.Match.ToString("D")) &&
                    item.Contains($"\"originalCue\":{confirmed.DiagnosticId},") && item.Contains("\"action\":\"未播放\"")),
                    $"Exported structured evidence must retain the rejected follow-up in the {scenario} case.");
                var expected = scenario is "快进" or "回放" ? "没有适用的播放时机" : scenario;
                Check(entries.Count(item => item.Contains("未播放") && item.Contains("原候选") && item.Contains("事件 1445")) == 1 &&
                    entries.Any(item => item.Contains(expected) && item.Contains("事件 1445")),
                    $"The on-disk follow-up record must explain {scenario} and link it to the original match event.");
                Check(new[] { 1446, 1447 }.All(index => entries.Any(item => item.Contains($"事件 {index}，") &&
                    (item.Contains("开播") || item.Contains("未播放")))), "Same-clock game events must both keep their own outcomes on disk.");
            }
        }
        finally
        {
            System.IO.File.Delete(diagnosticPath);
            diagnosticDirectory.Delete();
        }

        var source = Frame(1000, 1, "EventShotHitsPost");
        var missing = new TacticalPreparation();
        var missingMatch = new MatchCommentary(reportHighlightQueued: missing.OfferHighlight);
        Check(missing.Observe(missingMatch, source, 30, false, _ => false, _ => true, true, true, out _).Next == null,
            "A missing fixed recording should remain silent.");
        Check(!missing.TryStartWriting(missingMatch, source, 30, 0,
            (_, _) => throw new InvalidOperationException("Do not write a follow-up when no fixed recording opened.")),
            "A missing fixed recording cannot start a follow-up.");
        var openedOriginal = Select(source, 30.2);
        Check(openedOriginal?.Scene == CommentaryScene.Woodwork, "Use the existing fixed highlight selector.");
        match.MarkPlaybackStarted(openedOriginal, 30.2);
        preparation.RememberHighlightText(openedOriginal, "打中横梁。");
        var written = new TaskCompletionSource<LiveLine>();
        var writes = 0;
        (CommentaryCue Cue, string OriginalText)? offered = null;
        Check(preparation.TryStartWriting(match, Frame(1010), 30.2, 0, (topic, _) =>
        {
            Check(topic?.Cue == openedOriginal && topic.Value.OriginalText == "打中横梁。",
                "Writing receives only the confirmed, actually started recording's text.");
            offered = topic;
            writes++;
            return written.Task;
        }), "An actually started highlight should enter the unified preparation path.");
        preparation.CancelFollowUp();
        preparation.OfferWhole();
        Check(preparation.TryStartWriting(match, Frame(1010), 30.3, 0, (_, _) => written.Task),
            "A later whole-match opportunity uses the same writing interface.");

        var throwIn = Select(Frame(1080, 2, "EventRestartThrowIn"), 34);
        Check(throwIn?.Scene == CommentaryScene.ThrowInAwarded, "Writing must not block ordinary playback.");
        match.MarkPlaybackStarted(throwIn, 34);
        var sample = new SavedLeagueAppearance(42, 73, "海港", 2);
        var saved = new SavedMatchHistory("2027-02-02", new[] { sample });
        var names = new[] { new MatchPlayer(42, "Home", "林海") };
        var offlineRoster = MatchPlayer.UpdateRoster(Array.Empty<MatchPlayer>(), names);
        Check(offlineRoster.Length == 1 && saved.For("2027-02-03", offlineRoster).Length == 1,
            "With no selected voice the live roster did not reach saved match history.");
        Check(saved.For(null, names).Length == 0 && saved.For("2027-02-01", names).Length == 0 &&
            saved.For("2027-02-03", names.Append(new MatchPlayer(42, "Away", "同编号")).ToArray()).Length == 0 &&
            saved.For("2027-02-03", Array.Empty<MatchPlayer>()).Length == 0 &&
            saved.For("2027-02-03", new[] { new MatchPlayer(81, "Home", "林海") }).Length == 0,
            "Missing date, rewind, duplicate IDs, empty roster and another identity must omit saved history.");
        var introductions = 0;
        using var introHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var prompt = string.Join("", json.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));
            introductions++;
            if (introductions == 1)
                Check(prompt.Contains("毛毛雨") && prompt.Contains("替补出场次数") && prompt.Contains("进球数") &&
                    !prompt.Contains("PlayerId"), "The actual introduction needs translated weather and season totals.");
            Check(prompt.EndsWith("【本次写词任务】\n请写一段本场比赛的赛前介绍，先点明赛事和对阵双方，像电视直播那样讲出一个值得期待的看点。可以从球队近况、双方交锋或首发球员的赛季表现中自由选择一个切入点。只用资料中能核实的事实，数字要准确，不要罗列人名。") && prompt.Split("请写一段本场比赛的赛前介绍").Length == 2 && !prompt.Contains("赛前介绍解说侧重") && prompt.Contains("首发名单") &&
                prompt.Contains("最多 60") && prompt.Contains("自选解说风格"), "Prematch writing must share the configured style and limit.");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { message = new {
                content = System.Text.Json.JsonSerializer.Serialize(new { text = "无", direction = "自然", parameters = new { } }) } } } })) };
        }));
        var expectSaved = true;
        using var writerHttp = new HttpClient(new TestHttpHandler(async request =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsStringAsync());
            var prompt = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
            Check(prompt.Contains("海港") && prompt.Contains("2027-02-02") &&
                prompt.Contains("2027-02-03") &&
                prompt.Contains("游戏内信息和现实信息有冲突时，以游戏内信息为准。"), "Every normal writing request receives the current match history.");
            var reply = System.Text.Json.JsonSerializer.Serialize(new { text = expectSaved ? text : "无", direction = "平静地说。", parameters = new { }, canDeferAcrossHighlight = true });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(
                new { choices = new[] { new { message = new { content = reply } } } })) };
        }));
        var model = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://example.invalid","model":"test"}""").AsObject());
        var writing = new TacticalCommentary();
        var sameName = new[] { new MatchPlayer(42, "Home", "林海") { Starter = true, Captain = true },
            new MatchPlayer(73, "Home", "林海") };
        var totals = new[] { new SeasonLine(42, 1775, 14, 10, 6, 5, 7.88m) };
        await writing.WriteAsync(new TextModelClient(introHttp), model, new MatchSnapshot(0, 0, 0, MatchMode.Idle, Array.Empty<MatchSignal>(), weather: "Drizzle"), "赛前", new FixtureDisplayNames("主队", "客队", "联赛"),
            sameName, style: "自选解说风格", maxCharacters: 120, prematchFacts: new { 本赛季各项赛事合计 = totals },
            reportWritingInput: (facts, _) =>
            {
                var intro = facts["赛前资料"];
                var starter = intro["首发名单"].AsArray().Single();
                Check(starter["球员编号"].GetValue<int>() == 42 && starter["当场队长"].GetValue<bool>() &&
                    intro["比赛背景"]["本赛季各项赛事合计"][0]["Goals"].GetValue<int>() == 6,
                    "The starting captain must be distinguishable from a substitute with the same name.");
            });
        Check(introductions == 1, "No duplicate request for player statistics.");
        var segmented = new ModelChoice("test", "test", System.Text.Json.Nodes.JsonNode.Parse("""{"endpoint":"https://api.deepseek.com/chat/completions","model":"deepseek-flash"}""").AsObject());
        await writing.WriteAsync(new TextModelClient(introHttp), segmented, Frame(0), "赛前", new FixtureDisplayNames("主队", "客队", "联赛"),
            new[] { sameName[0] with { Starter = false, Captain = false }, sameName[1] with { Starter = true, Captain = true } },
            style: "自选解说风格", maxCharacters: 120, reportWritingInput: (facts, _) =>
                Check(facts["赛前资料"]["首发名单"][0]["球员编号"].GetValue<int>() == 73 &&
                    facts["赛前资料"]["比赛背景"] == null, "A changed captain must not inherit missing facts."));
        Check(introductions == 2, "Missing statistics must not cause another request.");
        var generated = await writing.WriteAsync(new TextModelClient(writerHttp), model, source, "上半场", null, names,
            highlight: offered, matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>()));
        Check(generated?.Text == text, "Saved history should be playable using the original slot.");
        var recentShot = Frame(1002, 9, "EventDefaultShot");
        writing.Observe(recentShot);
        Check((await writing.WriteAsync(new TextModelClient(writerHttp), model, recentShot, "上半场", null, names,
            matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>())))?.Text == text, "A whole-match opportunity can follow a recent named shot.");
        expectSaved = false;
        var touch = Frame(1400, 10, "EventRunPastOpponent");
        writing.Observe(touch);
        Check(await writing.WriteAsync(new TextModelClient(writerHttp), model, touch, "上半场", null, names,
            matchDate: "2027-02-03", materials: new(saved.For("2027-02-03", names), Array.Empty<BackgroundFact>())) == null, "An unrelated touch cannot revive the old subject and may stay silent.");
        written.SetResult(generated);
        preparation.AdvanceWriting(match, Frame(1080), 34, 0, Send, _ => throw new InvalidOperationException());
        using var paid = preparation.Speech;
        Check(paid != null && !paid.Ready && handler.Calls == 1 && !budget.CanRequest,
            "One request can consume the full budget while its audio is still waiting.");

        var nextOrdinary = Select(Frame(1100, 3, "EventRestartThrowIn"), 37);
        Check(nextOrdinary?.Scene == CommentaryScene.ThrowInAwarded,
            "Waiting for tactical sound must not hold an otherwise playable throw-in.");
        match.MarkPlaybackStarted(nextOrdinary, 37);
        handler.Complete(response);
        await paid.Response.WaitAsync(TimeSpan.FromSeconds(3));
        Check(Select(Frame(1101), 37.5, playing: true) == null, "A ready tactic must not interrupt an ordinary line.");

        var anotherHighlight = Select(Frame(1110, 4, "EventShotHitsBar"), 38);
        Check(anotherHighlight?.Scene == CommentaryScene.Woodwork, "A newly eligible highlight keeps its priority.");
        match.MarkPlaybackStarted(anotherHighlight, 38);
        var ordinaryDuringTimingLoss = Select(Frame(1120, 5, "EventRestartThrowIn"), 40, timing: false);
        Check(ordinaryDuringTimingLoss?.Scene == CommentaryScene.ThrowInAwarded,
            $"When timing prevents tactical playback, ordinary playback retains its existing rules. Got {ordinaryDuringTimingLoss?.Scene}.");
        var selected = Select(Frame(1140, 6, "EventRestartThrowIn"), 41);
        Check(ReferenceEquals(selected, paid.Cue) && Select(Frame(1140), 41, playing: true) == null &&
            paid.Dispatched?.RequestId == handler.RequestId && handler.Calls == 1,
            "Pick the ready paid tactic before ordinary playback after the original scene, even with no remaining budget.");
        match.MarkPlaybackStarted(selected, 41);
        preparation.DetachSpeech();
        Check(Select(Frame(1140), 41.3)?.Scene == CommentaryScene.ThrowInAwarded,
            "The unselected ordinary cue remains available to the same queue.");
        Check(!match.TacticalIntervalElapsed(65.99) && match.TacticalIntervalElapsed(66),
            "The actual tactical opening starts the unchanged interval.");
        Check(!preparation.ReserveSpeech(line.Speech, budget, 1), "A paid sentence must not be charged again.");
        var shortBudget = new MatchStreamingBudget(MatchStreamingBudget.YuanPerCharacter * 2);
        Check(!shortBudget.CanFit(3) && shortBudget.CanRequest && shortBudget.Used == 0,
            "Preflight must not change the budget while confirming whether the candidate is still valid.");
        shortBudget.StopIfUnaffordable(3);
        Check(!shortBudget.CanRequest && shortBudget.Used == 0 && !shortBudget.TryReserve(1),
            "A still-valid unaffordable draft stops an insufficient budget without charging.");

        var invalidated = new TacticalPreparation();
        var invalidatedMatch = new MatchCommentary(reportHighlightQueued: invalidated.OfferHighlight);
        invalidated.OfferWhole();
        var stale = new TaskCompletionSource<LiveLine>();
        Check(invalidated.TryStartWriting(invalidatedMatch, Frame(1400), 70, 0, (topic, _) =>
        {
            Check(topic == null, "Whole-match evidence uses the same preparation entrance.");
            writes++;
            return stale.Task;
        }), "Whole-match writing must still work.");
        stale.SetResult(line);
        invalidated.AdvanceWriting(invalidatedMatch, Frame(1410, home: 1), 71, 0,
            _ => throw new InvalidOperationException("A changed score cannot request speech for a stale draft."), _ => { });
        Check(invalidated.Speech == null && writes == 2 && handler.Calls == 1,
            "Stale replies must not charge or prevent later legitimate work.");

        var review = new TacticalPreparation();
        var reviewMatch = new MatchCommentary(reportHighlightQueued: review.OfferHighlight);
        MatchSnapshot awardedFrame = Frame(1500, 20, "EventVarResultRefIsPenalty");
        var award = review.Observe(reviewMatch, awardedFrame, 72, false, _ => true, _ => true, true, true, out _).Next;
        Check(award?.Scene == CommentaryScene.VarPenaltyConfirmed, "The confirmed penalty must supply a topic.");
        reviewMatch.MarkPlaybackStarted(award, 72);
        review.RememberHighlightText(award, "裁判确认点球。");
        var pendingPenalty = new TaskCompletionSource<LiveLine>();
        Check(review.TryStartWriting(reviewMatch, awardedFrame, 72, 0, (topic, _) =>
        {
            Check(topic?.Cue == award, "The penalty's source should be preserved.");
            return pendingPenalty.Task;
        }), "Start preparing the confirmed penalty.");
        review.OfferWhole();
        var denied = new MatchSnapshot(1511, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(21, 1504, "EventVarResultFoulNotInTheBox"),
            new MatchSignal(22, 1510, "EventRestartFreekick"),
            new MatchSignal(23, 1511, "EventVarResultRefIsPenalty"),
        });
        var nextPenalty = review.Observe(reviewMatch, denied, 74, false, _ => true, _ => true, true, true, out _).Next;
        Check(nextPenalty?.SignalIndex == 23 && nextPenalty.Scene == CommentaryScene.VarPenaltyConfirmed,
            "The next confirmed penalty must stay eligible while the old decision is invalidated.");
        pendingPenalty.SetResult(line);
        review.AdvanceWriting(reviewMatch, denied, 74, 0,
            _ => throw new InvalidOperationException("A reversed penalty cannot request speech."), _ => { });
        review.Observe(reviewMatch, Frame(1512), 75, false, _ => true, _ => true, true, true, out _);
        Check(review.TryStartWriting(reviewMatch, Frame(1512), 75, 0, (topic, _) =>
        {
            Check(topic == null, "The earlier highlight must leave the waiting whole-match topic intact.");
            return Task.FromResult<LiveLine>(null);
        }), "A second topic should still advance when the first becomes obsolete.");

        var interval = new TacticalPreparation();
        var intervalMatch = new MatchCommentary();
        var ready = new CommentaryCue(CommentaryScene.TacticalAnalysis, "tactics", 1600, 80)
        {
            LiveLine = line,
            TacticalContext = ("上半场", 0, 0, 1600, 0, 0),
        };
        intervalMatch.MarkPlaybackStarted(ready, 80);
        var intervalFrame = Frame(1640);
        interval.OfferWhole();
        Check(!interval.TryStartWriting(intervalMatch, intervalFrame, 124.99, 0,
            (_, _) => throw new InvalidOperationException("Writing must still use the existing interval.")),
            "The same existing interval governs preparation, even if the queue is empty.");
        Check(!interval.TryStartWriting(intervalMatch, intervalFrame, 125, 0,
            (_, _) => throw new InvalidOperationException("An old opportunity cannot return at the interval boundary.")),
            "An opportunity skipped inside the interval is dropped.");
        Check(intervalMatch.Observe(intervalFrame, 124.99, false, _ => true, ready).Next == null &&
            ReferenceEquals(intervalMatch.Observe(intervalFrame, 125, false, _ => true, ready).Next, ready),
            "The production selector chooses a ready line only when the actual interval elapses.");
        intervalMatch.MarkPlaybackFailed(false);
        Check(ReferenceEquals(intervalMatch.Observe(intervalFrame, 125.01, false, _ => true, ready).Next, ready),
            "A failed start does not reset the interval.");

        var resetFlow = new TacticalPreparation();
        var resetMatch = new MatchCommentary(reportHighlightQueued: resetFlow.OfferHighlight);
        var lateDraft = new TaskCompletionSource<LiveLine>();
        CancellationToken pendingToken = default;
        resetFlow.OfferWhole();
        Check(resetFlow.TryStartWriting(resetMatch, intervalFrame, 106, 0, (_, token) =>
        {
            pendingToken = token;
            return lateDraft.Task;
        }), "A write may still be pending when the player leaves.");
        resetFlow.Reset();
        lateDraft.SetResult(line);
        resetFlow.AdvanceWriting(resetMatch, intervalFrame, 107, 0,
            _ => throw new InvalidOperationException("A prior match cannot be billed."), _ => { });
        Check(pendingToken.IsCancellationRequested && resetFlow.Speech == null,
            "Leaving the match cancels writing and ignores late results.");

        var switchFlow = new TacticalPreparation();
        void StopWaiting(string reason) => switchFlow.DetachSpeech().Dispose();
        var switchMatch = new MatchCommentary(reportHighlightQueued: switchFlow.OfferHighlight);
        var late = new TaskCompletionSource<LiveLine>();
        CancellationToken pendingSwitch = default;
        switchFlow.OfferWhole();
        Check(switchFlow.TryStartWriting(switchMatch, intervalFrame, 110, 0, (_, token) =>
        {
            pendingSwitch = token;
            return late.Task;
        }), "Before switch-off a request can be pending.");
        switchFlow.SetEnabled(false, switchMatch, StopWaiting);
        Check(pendingSwitch.IsCancellationRequested, "Switching off must cancel the pending request.");
        switchFlow.OfferWhole();
        Check(!switchFlow.TryStartWriting(switchMatch, intervalFrame, 111, 0,
            (_, _) => throw new Exception("Disabled commentary sent a request.")), "Do not start while off.");
        switchFlow.SetEnabled(true, switchMatch, StopWaiting);
        late.SetResult(line);
        switchFlow.AdvanceWriting(switchMatch, intervalFrame, 112, 0,
            _ => throw new Exception("Late result reached voice dispatch."), _ => { });
        Check(!switchFlow.TryStartWriting(switchMatch, intervalFrame, 112, 0,
            (_, _) => Task.FromResult(line)), "Do not replay a missed opportunity.");
        switchFlow.OfferWhole();
        Check(switchFlow.TryStartWriting(switchMatch, intervalFrame, 113, 0,
            (_, _) => Task.FromResult(line)), "Resume with a new opportunity.");
        var switchBudget = new MatchStreamingBudget(100);
        Check(switchFlow.ReserveSpeech(line.Speech, switchBudget, 20), "Reserve before switch-off.");
        switchFlow.AdvanceWriting(switchMatch, intervalFrame, 114, 0,
            cue => new LiveSpeechAudio(cue, Task.FromResult(Array.Empty<byte>()), () => true), _ => { });
        Check(switchFlow.Speech != null, "A prepared line must exist before switch-off.");
        switchFlow.SetEnabled(false, switchMatch, StopWaiting);
        Check(switchFlow.Speech == null && switchBudget.Used == 20 && !switchFlow.CanDispatch(line.Speech),
            "Disable must retire waiting audio without resetting spend or dispatch history.");
        var fixedOnly = switchFlow.Observe(switchMatch, Frame(1650, 17, "EventShotHitsBar"), 115, false,
            _ => true, _ => true, true, false, out _).Next;
        Check(fixedOnly?.Scene == CommentaryScene.Woodwork && !fixedOnly.FollowUpContext.HasValue,
            "A disabled switch must preserve fixed playback and skip the follow-up.");
        switchFlow.SetEnabled(true, switchMatch, StopWaiting);
        switchFlow.RememberHighlightText(fixedOnly, "测试录音。");
        Check(!switchFlow.TryStartWriting(switchMatch, Frame(1651), 116, 0, (_, _) => Task.FromResult(line)),
            "Do not revive a highlight from the disabled period.");

        var speaking = new TacticalPreparation();
        var speakingMatch = new MatchCommentary();
        speaking.OfferWhole();
        Check(speaking.TryStartWriting(speakingMatch, intervalFrame, 117, 0, (_, _) => Task.FromResult(line)),
            "Prepare a line for the already playing case.");
        speaking.AdvanceWriting(speakingMatch, intervalFrame, 118, 0,
            cue => new LiveSpeechAudio(cue, Task.FromResult(Array.Empty<byte>()), () => true), e => throw e);
        speaking.Speech.Started = true;
        speaking.SetEnabled(false, speakingMatch, _ => throw new Exception("Do not interrupt a playing line."));
        Check(speaking.Speech?.Started == true && !speaking.ReserveSpeech(line.Speech, switchBudget, 1),
            "Keep the playing line but refuse any new dispatch.");
        speaking.DetachSpeech().Dispose();

        // The file reader used by the game supplies the same window for old and new configurations.
        var configPath = System.IO.Path.GetTempFileName();
        try
        {
            foreach (var (json, seconds) in new[]
            {
                ("""{"schemaVersion":1}""", 3.0),
                ("""{"highlightFollowUpWindowSeconds":1}""", 1.0),
                ("""{"highlightFollowUpWindowSeconds":0.75}""", 0.75),
            })
            {
                System.IO.File.WriteAllText(configPath, json);
                Check(PluginConfiguration.Load(configPath).HighlightFollowUpWindowSeconds == seconds,
                    "Read the fallback or configured follow-up window through the game configuration entry.");
            }
            foreach (var invalid in new[] { """{"highlightFollowUpWindowSeconds":-1}""", """{"highlightFollowUpWindowSeconds":"late"}""" })
            {
                System.IO.File.WriteAllText(configPath, invalid);
                try
                {
                    PluginConfiguration.Load(configPath);
                    throw new InvalidOperationException("Invalid windows must follow existing interval validation.");
                }
                catch (System.IO.InvalidDataException) { }
            }
        }
        finally { System.IO.File.Delete(configPath); }

        foreach (var (readyAt, window, newHighlight, expected) in new[]
        {
            (11.99, 1.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (12.0, 0.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (12.99, 1.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (13.0, 1.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (13.001, 1.0, false, (CommentaryScene?)null),
            (14.99, 3.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (15.0, 3.0, false, (CommentaryScene?)CommentaryScene.TacticalAnalysis),
            (15.001, 3.0, false, (CommentaryScene?)null),
            (12.5, 1.0, true, (CommentaryScene?)CommentaryScene.Woodwork),
        })
        {
            var follow = new TacticalPreparation();
            var selector = new MatchCommentary(reportHighlightQueued: follow.OfferHighlight);
            using var followHandler = new LocalSpeech();
            using var followHttp = new HttpClient(followHandler);
            var followVoice = new DoubaoSpeechClient(followHttp);
            CommentaryCue Next(MatchSnapshot frame, double now, bool playing = false) =>
                follow.Observe(selector, frame, now, playing, _ => true, _ => true, true, true, out _).Next;

            var frame = Frame(1700, 1, "EventShotHitsPost");
            var original = Next(frame, 10);
            Check(original?.Scene == CommentaryScene.Woodwork, "The fixed highlight opens first.");
            selector.MarkPlaybackStarted(original, 10);
            follow.RememberHighlightText(original, "射门打在门柱上。");
            Check(follow.TryStartWriting(selector, frame, 10, 0, (_, _) => Task.FromResult(line), window),
                "Start writing while the original is speaking.");
            follow.AdvanceWriting(selector, frame, 10.2, 0,
                cue => new LiveSpeechAudio(followVoice, voice, cue, line), _ => throw new InvalidOperationException());
            using var audio = follow.Speech;
            if (readyAt <= 12)
            {
                followHandler.Complete(response);
                await audio.Response.WaitAsync(TimeSpan.FromSeconds(3));
                if (readyAt < 12)
                    Check(Next(Frame(1701), readyAt, playing: true) == null, "An early reply cannot interrupt the original.");
            }
            Check(follow.EndOriginal(original, 12, natural: true), "The real finish starts the window.");
            if (readyAt > 12)
                Check(Next(Frame(1702, 2, "EventRestartThrowIn"), 12) == null,
                    "Ordinary candidates arriving during the window are skipped.");
            if (readyAt > 12)
            {
                followHandler.Complete(response);
                await audio.Response.WaitAsync(TimeSpan.FromSeconds(3));
            }
            var after = newHighlight ? Frame(1703, 3, "EventShotHitsBar") :
                Frame(1703, mode: readyAt == 12.99 ? MatchMode.Idle : MatchMode.Highlights);
            var next = Next(after, Math.Max(12, readyAt));
            Check(next?.Scene == expected, $"Select exactly the eligible line at {readyAt}, window {window}. Got {next?.Scene}.");
            if (next?.Scene == CommentaryScene.TacticalAnalysis)
            {
                selector.MarkPlaybackStarted(next, Math.Max(12, readyAt));
                if (readyAt == 12.99)
                    Check(selector.CanContinueTactical(next, Frame(1703, mode: MatchMode.Idle), normalTacticalTiming: true),
                        "A follow-up that starts during a normal pause can finish.");
            }
            follow.DetachSpeech();
            if (!newHighlight)
                Check(Next(Frame(1704), Math.Max(readyAt, 12 + window) + 1.5) == null,
                    "Neither the follow-up nor skipped ordinary cues can be replayed.");
        }

        foreach (var (window, resumed, eligible) in new[] { (0.0, 12.2, false), (1.0, 13.2, false), (1.0, 12.8, true) })
        {
            var flow = new TacticalPreparation();
            var selector = new MatchCommentary(reportHighlightQueued: flow.OfferHighlight);
            var frame = Frame(1700, 1, "EventShotHitsPost");
            var original = flow.Observe(selector, frame, 10, false, _ => true, _ => true, true, true, out _).Next;
            selector.MarkPlaybackStarted(original, 10);
            flow.RememberHighlightText(original, "小林！打中门柱！");
            flow.TryStartWriting(selector, frame, 10, 0, (_, _) => Task.FromResult(line), window);
            flow.AdvanceWriting(selector, frame, 10.2, 0,
                cue => new LiveSpeechAudio(cue, Task.FromResult(Array.Empty<byte>()), () => true),
                _ => throw new InvalidOperationException());
            using var audio = flow.Speech;
            Check(audio.Ready, "The reply is ready when the stalled frame resumes.");
            var ended = flow.EndOriginal(original, resumed, natural: true, completedAt: 12);
            var next = flow.Observe(selector, Frame(1701), resumed, false, _ => true, _ => true, true, true, out _,
                followUpNow: ended && flow.FollowUpHasNoWait ? flow.FollowUpDeadline : resumed).Next;
            Check((next?.Scene == CommentaryScene.TacticalAnalysis) == eligible,
                $"A recovered finish at 12 cannot reopen a {window}s window at {resumed}.");
        }

        var choiceFlow = new TacticalPreparation();
        var sameRound = new MatchCommentary(reportHighlightQueued: choiceFlow.OfferHighlight);
        var twoResults = new MatchSnapshot(1812, 0, 0, MatchMode.Highlights, new[]
        {
            new MatchSignal(10, 1800, "EventDefaultShot", team: "Home"),
            new MatchSignal(11, 1801, "EventShotHitsPost", team: "Home"),
            new MatchSignal(12, 1810, "EventDefaultShot", team: "Away"),
            new MatchSignal(13, 1812, "EventGoodSaveHeld", team: "Away"),
        });
        var winner = choiceFlow.Observe(sameRound, twoResults, 20, false, _ => true, _ => true, true, true, out _).Next;
        Check(winner?.Scene == CommentaryScene.Woodwork, "The first, higher-priority fixed result wins.");
        sameRound.MarkPlaybackStarted(winner, 20);
        choiceFlow.RememberHighlightText(winner, "第一脚打在门柱。");
        var failedWriter = new TaskCompletionSource<LiveLine>();
        Check(choiceFlow.TryStartWriting(sameRound, twoResults, 20, 0, (topic, _) =>
        {
            Check(ReferenceEquals(topic?.Cue, winner) && topic.Value.OriginalText == "第一脚打在门柱。",
                "The last reported event must not overwrite the selected fixed result.");
            return failedWriter.Task;
        }), "Start only the selected result's follow-up.");
        choiceFlow.Reset();
        foreach (var (writerFaulted, checkedAt, shouldCheckBudget) in new[]
        {
            (false, 25.1, true), (true, 25.1, false), (false, 28.1, false),
        })
        {
            var flow = new TacticalPreparation();
            var single = new MatchCommentary(reportHighlightQueued: flow.OfferHighlight);
            var originalFrame = Frame(1900, 30, "EventShotHitsBar");
            var original = flow.Observe(single, originalFrame, 20, false, _ => true, _ => true, true, true, out _).Next;
            single.MarkPlaybackStarted(original, 20);
            flow.RememberHighlightText(original, "打中横梁。");
            var writingResult = new TaskCompletionSource<LiveLine>();
            Func<string> explainCancellation = null;
            Check(flow.TryStartWriting(single, originalFrame, 20, 0, (_, _, reason, _) =>
            {
                explainCancellation = reason;
                return writingResult.Task;
            }),
                "Prepare the just-started fixed result.");
            flow.EndOriginal(original, 25, natural: true);
            if (writerFaulted)
                writingResult.SetException(new InvalidOperationException("simulated writer failure"));
            else
                writingResult.SetResult(line);
            var budgetChecked = false;
            var recovered = flow.Observe(single, Frame(1925, 31, "EventRestartThrowIn"), checkedAt, false,
                _ => true, _ => true, true, true, out _, canPrepare: _ =>
                {
                    budgetChecked = true;
                    return false;
                }).Next;
            Check(recovered?.Scene == CommentaryScene.ThrowInAwarded && budgetChecked == shouldCheckBudget,
                "A failed or unusable draft releases the slot immediately, and an expired draft cannot touch the budget.");
            if (checkedAt > 28)
                Check(explainCancellation() == "请求取消（超过接话窗口）", "The expired request keeps the actual cancellation reason.");
        }

        Console.WriteLine("Tactical playback: shared topic preparation, bounded highlight follow-up, real opening interval and paid speech verified.");
    }

    private sealed class LocalSpeech : HttpMessageHandler
    {
        private readonly TaskCompletionSource<HttpResponseMessage> response = new();
        internal int Calls { get; private set; }
        internal Guid RequestId { get; private set; }

        internal void Complete(string json) =>
            response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            RequestId = Guid.Parse(request.Headers.GetValues("X-Request-Id").Single());
            return response.Task;
        }
    }
}
