using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class MatchLogReplayCheck
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("fm-log-replay-");
        try
        {
            var match = Guid.NewGuid();
            var writer = new PlaybackLog(Path.Combine(folder.FullName, "source.log"), _ => { }, wholeMatches: true);
            writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 11, openingObserved = true });
            writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 18, 7, 25, 1, 2, 160, 6));
            var frame = new MatchSnapshot(0, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(1, 0, "EventKickOff") });
            writer.EnqueueEvidence(match, 1, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlights", 1, null, null, false, false));
            writer.EnqueueEvidence(match, 1, "catalog", new
            {
                id = 1,
                inventory = new RecordingReplayInventory(false,
                    new[] { new RecordingReplayClip("kickoff", "clip-1", "比赛开始。", false, null, 1.5, "key-1") },
                    Array.Empty<string>(), new(), Array.Empty<string>(), new()),
            });
            writer.EnqueueEvidence(match, 1, "cue", new { action = "开播", cue = 81L, scene = "Kickoff",
                signalIndex = 1, line = "clip-1", text = "比赛开始。" });
            writer.EnqueueEvidence(match, 2.5, "cue", new { action = "结束", cue = 81L, scene = "Kickoff",
                signalIndex = 1, detail = "播完" });
            if (!writer.TryFlush(TimeSpan.FromSeconds(3)))
                throw new InvalidDataException("The live fixture must be saved before opening it.");
            var livePath = Path.Combine(folder.FullName, "source.log.matches", $"{match:N}.open.log");
            using (var liveWriter = File.Open(livePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                var originalLength = liveWriter.Length;
                liveWriter.Write(Encoding.UTF8.GetBytes("重放证据：{"));
                liveWriter.Flush();
                var live = MatchLogReplay.Read(livePath);
                if (live.IntegrityOf(match).Status != "进行中" || live.Issues.Count != 0 || live.Original(match).Length != 2)
                    throw new InvalidDataException("A log being written must replay complete lines and show it is still open.");
                liveWriter.SetLength(originalLength);
            }
            string file;
            using (File.Open(livePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                writer.FinishMatch(match, 4, complete: true, reason: "测试完成");
                file = await writer.ExportAsync(folder.FullName);
                var sealedWhileOpening = MatchLogReplay.Read(livePath);
                var exported = MatchLogReplay.Read(file);
                if (sealedWhileOpening.IntegrityOf(match).Status != "完整" ||
                    !sealedWhileOpening.Original(match).SequenceEqual(exported.Original(match)))
                    throw new InvalidDataException("The old path must resolve to the sealed match while another reader still holds it.");
            }
            var source = MatchLogReplay.Read(file);
            var restored = source.Original(match);
            var replay = source.Run(match);
            if (restored.Length != 2 || restored.Any(item => item.Text != "比赛开始。") ||
                replay.Playback.All(item => item.Kind != "开播" || item.Text != "比赛开始。" || item.Signal != 1) ||
                replay.Playback.All(item => item.Kind != "结束" || item.Second != 2.5))
                throw new InvalidDataException("A single exported match must drive the actual kickoff selection with virtual audio.");
            if (!replay.Playback.SequenceEqual(source.Run(match).Playback))
                throw new InvalidDataException("Replaying the same evidence again must give the same schedule.");
            if (MatchLogReplayCommand.Compare(restored, replay.Playback).Length != 0)
                throw new InvalidDataException("Ordinary endings must use the original opening words for comparison.");
            var oldFormat = Path.Combine(folder.FullName, "old-format.log");
            File.WriteAllText(oldFormat, "2026-12-07T00:00:01.0000000Z | 播放时序：2026-12-07T00:00:01Z，运行秒 1.000，开播，Kickoff，EventKickOff");
            using var oldOutput = new StringWriter();
            if (MatchLogReplayCommand.Run(new[] { oldFormat }, oldOutput, TextWriter.Null) != 0 ||
                !oldOutput.ToString().Contains("Kickoff", StringComparison.Ordinal))
                throw new InvalidDataException("Historical diagnostic playback remains available with explicit limitations.");
            await CheckTacticalReplay(writer, folder.FullName, failedDuringPlayback: false);
            await CheckTacticalReplay(writer, folder.FullName, failedDuringPlayback: true);
            await CheckTacticalReplay(writer, folder.FullName, failedDuringPlayback: false, joinedHeard: true);
            await CheckTacticalReplay(writer, folder.FullName, failedDuringPlayback: false, joinedHeard: false);
            await CheckCalloutPreference(writer, folder.FullName);
            await CheckHighlightTakeover(writer, folder.FullName, usableRecording: true);
            await CheckHighlightTakeover(writer, folder.FullName, usableRecording: true, missingDuration: true);
            await CheckHighlightTakeover(writer, folder.FullName, usableRecording: false);
            foreach (var variant in new[] { "ambiguous", "different", "silent", "wrong-number", "shared-number" })
                await CheckHighlightTakeover(writer, folder.FullName, usableRecording: true, variant: variant);
            await CheckRejectedHighlightWriting(writer, folder.FullName);
            await CheckTrendWriting(writer, folder.FullName, rejected: false);
            await CheckTrendWriting(writer, folder.FullName, rejected: true);
            await CheckTrendWriting(writer, folder.FullName, rejected: false, disableAt: 8.3);
            await CheckTrendWriting(writer, folder.FullName, rejected: false, disableAt: 8.1);
            await CheckTrendWriting(writer, folder.FullName, rejected: false, disableAt: 8.6);
            await CheckReplayFade(writer, folder.FullName);
            await CheckDeviceFailure(writer, folder.FullName, "无法写入录音数据", startingPlayer: false);
            await CheckDeviceFailure(writer, folder.FullName, "播放器未启动", startingPlayer: true);
            await CheckChangedRule(writer, folder.FullName);
            await MatchLogContinuityCheck.Run(writer, folder.FullName);
            await CheckSeparateProcess(folder.FullName, file, match);
            await CheckUnsealedFile(folder.FullName);
            await CheckUnavailableCaptureMarker(folder.FullName);
            Console.WriteLine("整场文字重放检查通过。");
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
                file.Delete();
            foreach (var child in folder.EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(path => path.FullName.Length))
                child.Delete();
            folder.Delete();
        }
    }

    private static async Task CheckUnsealedFile(string target)
    {
        var path = Path.Combine(target, "unsealed.log");
        var writer = new PlaybackLog(path, _ => { }, wholeMatches: true);
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { });
        if (!writer.TryFlush(TimeSpan.FromSeconds(3)))
            throw new InvalidDataException("The unsealed fixture must be ready.");
        var open = Path.Combine(path + ".matches", $"{match:N}.open.log");
        var tornRow = $"{DateTimeOffset.UtcNow:O} | {PlaybackLog.EvidencePrefix}{{";
        File.AppendAllText(open, tornRow);

        var direct = MatchLogReplay.Read(open);
        var export = await writer.ExportAsync(target);
        if (direct.IntegrityOf(match).Status != "进行中" || direct.Issues.Count != 0 ||
            File.ReadLines(export).Any(line => line == tornRow || line.Contains("重放证据无法读取")))
            throw new InvalidDataException("Direct replay and export must both skip a torn live row.");
        if (!writer.TryFlush(TimeSpan.FromSeconds(3), exiting: true))
            throw new InvalidDataException("The writer must release its ownership marker on exit.");

        direct = MatchLogReplay.Read(open);
        var restarted = new PlaybackLog(path, _ => { }, wholeMatches: true);
        var afterExit = await restarted.ExportAsync(target);
        if (direct.IntegrityOf(match).Status != "未完成" ||
            MatchLogReplay.Read(afterExit).IntegrityOf(match).Status != direct.IntegrityOf(match).Status ||
            File.ReadLines(afterExit).Any(line => line == tornRow || line.Contains("重放证据无法读取")))
            throw new InvalidDataException("An unsealed log without a running owner must show incomplete in both reading paths.");
    }

    private static async Task CheckUnavailableCaptureMarker(string target)
    {
        var path = Path.Combine(target, "capture-marker-blocked.log");
        var match = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(path + ".matches", $"{match:N}.active"));
        var warned = false;
        var writer = new PlaybackLog(path, message => warned |= message.Contains("运行状态"), wholeMatches: true);
        writer.EnqueueEvidence(match, 0, "match-start", new { });
        writer.EnqueueEvidence(match, 1, "frame", new { });
        writer.FinishMatch(match, 2, true, "测试结束");
        var snapshot = File.ReadAllText(await writer.ExportAsync(target));
        if (!warned || !snapshot.Contains($"比赛日志状态：完整，场次 {match:N}"))
            throw new InvalidDataException("An unavailable ownership marker must not block the actual match log.");
    }

    private static async Task CheckTacticalReplay(PlaybackLog writer, string target, bool failedDuringPlayback, bool? joinedHeard = null)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 18, 7, 0, 1, 2, 160, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[] { joinedHeard.HasValue
                    ? new RecordingReplayClip("woodwork/post", "post", "打中门柱！", false, null, 0.5, "post")
                    : new RecordingReplayClip("vargoalconfirmed", "confirmed", "裁判确认进球有效。", false, null, 0.5, "confirmed") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        var signal = joinedHeard.HasValue ? new MatchSignal(1445, 18299, "EventShotHitsPost", team: "Home")
            : new MatchSignal(1445, 18299, "EventVarResultRefIsGoal");
        if (joinedHeard.HasValue)
        {
            writer.EnqueueEvidence(match, 30, "cue", new { cue = 7L, action = "开播", scene = "Woodwork",
                signalIndex = 1445, text = "小林！打中门柱！", line = "post", counted = true });
            writer.EnqueueEvidence(match, 30, "fixed-audio", new { cue = 7L, signal = 1445, clock = 18299,
                source = signal.Code, scene = "Woodwork", line = "post", nameText = "小林！", seconds = 1.2 });
            if (joinedHeard.Value)
                writer.EnqueueEvidence(match, 30.75, "body-audible", new { cue = 7L });
        }
        foreach (var second in failedDuringPlayback ? new[] { 30.0, 30.2, 30.4, 30.6 } : new[] { 30.0, 30.2, 30.4, 30.6, 31.0, 31.4, 32.0 })
        {
            var frame = new MatchSnapshot(18299, 1, 0, MatchMode.Highlights, new[] { signal });
            writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, true, false));
            if (second == 30.0)
                writer.EnqueueEvidence(match, second, "cue", new { cue = 8L, action = "开始写词", signalIndex = 1445 });
            if (second == 30.2)
            {
                writer.EnqueueEvidence(match, second, "writing-return", new { cue = 8L, line = "live-8", text = "这个进球让他们取得领先。" });
                writer.EnqueueEvidence(match, second, "cue", new { cue = 8L, action = "请求" });
            }
            if (second == 30.4)
                writer.EnqueueEvidence(match, second, "cue", new { cue = 8L, action = "声音就绪" });
        }
        writer.EnqueueEvidence(match, 30.6, "cue", new { cue = 8L, action = "开播", scene = "TacticalAnalysis",
            signalIndex = 1445, line = "live-8", text = "这个进球让他们取得领先。" });
        writer.EnqueueEvidence(match, failedDuringPlayback ? 31 : 32, "voice-result", new
        {
            cue = 8L, playableSeconds = failedDuringPlayback ? (double?)null : 0.7,
            response = failedDuringPlayback ? "失败" : "已收完",
            reason = failedDuringPlayback ? PlaybackTimeline.VoiceStoppedOutcome : "播完", started = true,
        });
        if (failedDuringPlayback)
            writer.EnqueueEvidence(match, 31, "cue", new { cue = 8L, action = "结束", scene = "TacticalAnalysis",
                signalIndex = 1445, detail = PlaybackTimeline.VoiceStoppedOutcome });
        writer.FinishMatch(match, 33, complete: true, reason: "测试完成");
        var source = MatchLogReplay.Read(await writer.ExportAsync(target));
        var replay = source.Run(match);
        var started = replay.Playback.Where(item => item.Kind == "开播").ToArray();
        if (joinedHeard.HasValue)
        {
            if (source.Original(match).First(play => play.Kind == "开播").Counted != joinedHeard ||
                started.Length != (joinedHeard.Value ? 2 : 1) || started[0].Text != "小林！打中门柱！" ||
                started[0].Counted != joinedHeard || (joinedHeard.Value && started[1].Second < 31.2))
                throw new InvalidDataException("Follow-up must wait for the joined clip and require a heard body. " +
                    string.Join(", ", replay.Playback));
            return;
        }
        if (started.Length != 2 || started[0].Text != "裁判确认进球有效。" ||
            started[1].Text != "这个进球让他们取得领先。" || started[1].Signal != source.Original(match).Single(item => item.Kind == "开播").Signal ||
            started[1].Signal != 1445 || started[1].Second < 30.5)
            throw new InvalidDataException("Recorded writing and speech delays must feed the same follow-up rule after the original clip.");
        var ending = replay.Playback.Last(item => item.Kind == "结束");
        if (failedDuringPlayback ? Math.Abs(ending.Second - 31) > 0.0001 || ending.Reason != source.Original(match).Single(item => item.Kind == "结束").Reason :
            !replay.Complete || ending.Reason != "播完")
            throw new InvalidDataException("A recorded voice service failure must release playback at the failure, without reporting natural completion.");
    }

    private static async Task CheckCalloutPreference(PlaybackLog writer, string target)
    {
        foreach (var role in new[] { "Shooter", "Keeper", "JoinFailure", "Legacy", null })
        {
            var match = Guid.NewGuid();
            writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 11, openingObserved = true });
            writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 0, 0, 0, 1, 2, 0, 6));
            writer.EnqueueEvidence(match, 0, "catalog", new
            {
                id = 1,
                inventory = new RecordingReplayInventory(false, new[]
                {
                    new RecordingReplayClip("woodwork/post", "other", "击中立柱！", true, null, 1, "other", "{球员}击中立柱！"),
                    new RecordingReplayClip("woodwork/post", "new", "打中门柱！", true, null, 1, "new", "{球员}打中门柱！"),
                    new RecordingReplayClip("woodwork/post", "old", "门柱！", false, null, 1, "old"),
                }, Array.Empty<string>(), new(), Array.Empty<string>(), new()),
            });
            writer.EnqueueEvidence(match, 0, "selection-history", new
            {
                history = new PlaybackRepetition().Export(),
                current = role == "Legacy" ? Array.Empty<RepetitionPlay>() : new[]
                {
                    new RepetitionPlay("woodwork/post", "new", true, Sentence: "text:打中门柱"),
                    new RepetitionPlay("woodwork/post", "other", true, Sentence: "text:击中立柱"),
                    new RepetitionPlay("woodwork/post", "other", true, Sentence: "text:击中立柱"),
                },
            });
            var frame = new MatchSnapshot(370, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(3, 370, "EventShotHitsPost", team: "Away", playerId: 42) });
            writer.EnqueueEvidence(match, 3, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, false, false));
            if (role != null)
                writer.EnqueueEvidence(match, 3, "callout", new { cue = 3L, signal = 3, clock = 370,
                    source = "EventShotHitsPost", scene = "Woodwork", id = 42,
                    role = role is "JoinFailure" or "Legacy" ? "Shooter" : role, selected = role != "JoinFailure",
                    eligibleRole = role switch { "JoinFailure" => "Shooter", "Legacy" => null, _ => role } });
            writer.FinishMatch(match, 10, complete: true, reason: "测试完成");
            var playback = MatchLogReplay.Read(await writer.ExportAsync(target)).Run(match).Playback;
            if (playback.Single(item => item.Kind == "开播").Text != (role is "Shooter" or "JoinFailure" or "Legacy" ? "打中门柱！" : "门柱！"))
                throw new InvalidDataException("Replay must prefer a reusable body only for the recorded eligible role: " + role);
        }
    }

    private static async Task CheckHighlightTakeover(PlaybackLog writer, string target, bool usableRecording, bool missingDuration = false, string variant = null)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 11, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 0, 0, 0, 1, 2, 0, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[]
                {
                    new RecordingReplayClip("kickoff", "opening", "比赛开始。", false, null, 7, "opening"),
                    new RecordingReplayClip("cornerawarded", "corner", "获得角球。", false, null, 1, "corner"),
                    new RecordingReplayClip("woodwork/post", "post", "球打在门柱上。", false, null, 1, "post"),
                },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        Frame(1, 0, new MatchSignal(1, 0, "EventKickOff"));
        Frame(2, 360, new MatchSignal(2, 360, "EventRestartCorner", team: "Home"));
        Frame(3, 370, new MatchSignal(3, 370, "EventShotHitsPost", team: "Away"));
        if (usableRecording)
        {
            writer.EnqueueEvidence(match, 1, "cue", new { cue = 1L, action = "开播", scene = "Kickoff",
                signalIndex = 1, text = "比赛开始。", line = "opening" });
            writer.EnqueueEvidence(match, 3, "cue", new { cue = 1L, action = "接管",
                replacementCue = 3L, replacementSignal = 3, replacementHighlight = true });
            writer.EnqueueEvidence(match, 3, "cue", new { cue = 1L, action = "结束", scene = "Kickoff",
                signalIndex = 1, detail = "比赛事件接管" });
            writer.EnqueueEvidence(match, 1, "callout", new { cue = 2L, id = 42, selected = true });
            writer.EnqueueEvidence(match, 1.5, "audible", new { cue = 2L, observed = true, nameAt = 1.5 });
            // Wall-clock drift must not sever the identity of the original attempt.
            writer.EnqueueEvidence(match, 3.1, "callout", new { cue = 3L, id = 42, decisionAt = 3.1, scene = "Woodwork",
                signal = 3, clock = 370, source = "EventShotHitsPost",
                code = "EventShotHitsPost", candidate = "小林！", interval = 5, exceptions = true, selected = true, bypass = false });
            if (variant == "ambiguous")
                writer.EnqueueEvidence(match, 3.2, "callout", new { cue = 4L, signal = 3, clock = 370,
                    source = "EventShotHitsPost", scene = "Woodwork", selected = true });
            writer.EnqueueEvidence(match, 3.1, "fixed-audio", new { cue = variant == "wrong-number" ? 9L : 3L, signal = 3, clock = 370,
                source = "EventShotHitsPost", scene = "Woodwork", line = variant == "different" ? "other" : "post", nameText = "小林！",
                seconds = missingDuration ? (double?)null : 1.75 });
            if (variant == "shared-number")
                writer.EnqueueEvidence(match, 3.15, "fixed-audio", new { cue = 3L, signal = 4, clock = 400,
                    source = "EventShotHitsPost", scene = "Woodwork", line = "post", nameText = "小林！", seconds = 1.75 });
            writer.EnqueueEvidence(match, 3.2, "audible", new { cue = 3L, observed = variant != "silent", nameAt = variant == "silent" ? (double?)null : 3.15 });
            writer.EnqueueEvidence(match, 3.9, "body-audible", new { cue = 3L });
            writer.EnqueueEvidence(match, 3, "cue", new { cue = 3L, action = "开播", scene = "Woodwork",
                signalIndex = 3, text = "小林！球打在门柱上。", line = "post" });
            if (missingDuration)
                Frame(4.1, 390, new MatchSignal(4, 390, "EventRestartCorner", team: "Away"));
            else
                writer.EnqueueEvidence(match, 4.75, "cue", new { cue = 3L, action = "结束", scene = "Woodwork",
                    signalIndex = 3, detail = "播完" });
        }
        else
            writer.EnqueueEvidence(match, 3, "device-failure", new { reason = "无法创建录音",
                signal = 3, clock = 370, source = "EventShotHitsPost", scene = "Woodwork", line = "post", startingPlayer = false });
        Frame(8, 400);
        writer.FinishMatch(match, 10, complete: true, reason: "测试完成");

        var input = MatchLogReplay.Read(await writer.ExportAsync(target));
        var playback = input.Run(match).Playback;
        var end = playback.Single(item => item.Scene == "Kickoff" && item.Kind == "结束");
        if (playback.Any(item => item.Scene == "CornerAwarded" && item.Kind == "开播" && item.Second < 3))
            throw new InvalidDataException("A routine corner must not take over an ongoing sentence.");
        if (variant != null)
        {
            if (!playback.Any(item => item.Kind == "开播" && item.Scene == "Woodwork" && item.Text == "球打在门柱上。") ||
                input.Run(match).Missing.Length == 0)
                throw new InvalidDataException($"Unresolved attempt must not supply an unrelated name: {variant}");
            return;
        }
        if (missingDuration)
        {
            if (playback.Any(item => item.Kind == "开播" && item.Second > 3) ||
                !playback.Any(item => item.Scene == "Woodwork" && item.Kind == "结束" && item.Reason == "配音结束时刻未取得"))
                throw new InvalidDataException("A joined clip without a duration must stay active until its end is known.");
            return;
        }
        if (usableRecording)
        {
            if (input.Run(match).Callouts.Single(item => item.Cue == 3) is not { Expected: false, Different: true } ||
                !playback.Any(item => item.Scene == "Woodwork" && item.Kind == "结束" &&
                item.Second == 4.75 && item.Text == "小林！球打在门柱上。"))
                throw new InvalidDataException("Replay must include the joined name and its added duration.");
            if (end.Second != 3 || end.Reason != "比赛事件接管" ||
                MatchLogReplayCommand.Compare(input.Original(match),
                    playback.Where(item => item.Scene is "Kickoff" or "Woodwork")).Length != 0)
                throw new InvalidDataException("A ready important highlight must take over immediately.");
        }
        else if (end.Second != 8 || end.Reason != "播完" ||
            !playback.Any(item => item.Scene == "Woodwork" && item.Kind == "开播失败"))
            throw new InvalidDataException("A highlight whose audio fails to prepare must not cut the current sentence.");

        void Frame(double second, int clock, params MatchSignal[] signals)
        {
            var frame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, signals);
            writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, false, false));
        }
    }

    private static async Task CheckRejectedHighlightWriting(PlaybackLog writer, string target)
    {
        var match = Guid.NewGuid();
        const long cue = 19;
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 18, 7, 0, 1, 2, 100, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[] { new RecordingReplayClip("vargoalconfirmed", "confirmed", "裁判确认进球有效。", false, null, 0.5, "confirmed") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        var frame = new MatchSnapshot(18299, 1, 0, MatchMode.Highlights,
            new[] { new MatchSignal(1445, 18299, "EventVarResultRefIsGoal") });
        foreach (var second in new[] { 30.0, 30.2, 30.4 })
            writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, true, false));
        writer.EnqueueEvidence(match, 30, "cue", new { cue, action = "开始写词", signalIndex = 1445 });
        writer.EnqueueEvidence(match, 30.1, "writing-rejected", new { cue, reason = "正文超过计费字数上限" });
        writer.EnqueueEvidence(match, 30.4, "cue", new { cue, action = "未播放", detail = "写词失败或取消，写词失败（InvalidDataException）" });
        writer.FinishMatch(match, 32, complete: true, reason: "测试完成");

        var source = MatchLogReplay.Read(await writer.ExportAsync(target));
        var replay = source.Run(match);
        var followUp = replay.Playback.SingleOrDefault(item => item.Scene == "TacticalAnalysis");
        if (!replay.Complete || followUp?.Kind != "未播放" || followUp.Second != 30.2 || followUp.Signal != 1445 ||
            !followUp.Reason.Contains("写词失败（InvalidDataException）", StringComparison.Ordinal))
            throw new InvalidDataException("A rejected highlight follow-up must be handled on the first frame after the recorded response.");
    }

    private static async Task CheckTrendWriting(PlaybackLog writer, string target, bool rejected, double? disableAt = null)
    {
        var match = Guid.NewGuid();
        const long cue = 120;
        const int clock = 2084;
        const string analysis = "主队正在耐心组织。";
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 0, 0, 0, 1, 2, 100, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[] { new RecordingReplayClip("passingsequence", "pass-chain", "他们连续传球。", false, null, 0.5, "pass-chain") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        for (var i = 0; i < 8; i++)
        {
            var at = 2000 + i * 12;
            WriteFrame(1 + i, at, new[] { new MatchSignal(i + 1, at, "EventPassShortForward", team: "Home") });
        }
        writer.EnqueueEvidence(match, 8, "cue", new { cue, action = "开始写词", clock });
        if (disableAt == 8.1)
            writer.EnqueueEvidence(match, 8.1, "writing-cancelled", new { cue });
        else if (rejected)
            writer.EnqueueEvidence(match, 8.2, "writing-rejected", new { cue, reason = "正文超过计费字数上限", text = new string('字', 101) });
        else
        {
            writer.EnqueueEvidence(match, 8.2, "writing-return", new { cue, line = "analysis", text = analysis });
            writer.EnqueueEvidence(match, 8.25, "cue", new { cue, action = "请求" });
            writer.EnqueueEvidence(match, 8.5, "cue", new { cue, action = "声音就绪" });
            if (disableAt == 8.6)
            {
                writer.EnqueueEvidence(match, 8.5, "cue", new { cue, action = "开播", scene = "TacticalAnalysis", counted = true });
                writer.EnqueueEvidence(match, 8.6, "voice-result", new { cue, response = "已收完", playableSeconds = 0.5,
                    started = true, stoppedBeforeSound = true, playerSample = 0, firstPlayableSample = 128 });
            }
            else
                writer.EnqueueEvidence(match, 10, "voice-result", new { cue, response = "已收完", playableSeconds = 0.5 });
        }
        WriteFrame(8.25, clock + 1, Array.Empty<MatchSignal>());
        if (rejected)
            writer.EnqueueEvidence(match, 8.5, "cue", new { cue, action = "未播放", detail = "写词失败（InvalidDataException），耗时 0.500 秒" });
        if (disableAt is double off)
        {
            writer.EnqueueEvidence(match, off, "rules", new MatchReplayRules("测试", 0, 0, 0, 1, 2, 100, 6, false));
            writer.EnqueueEvidence(match, off + 0.1, "rules", new MatchReplayRules("测试", 0, 0, 0, 1, 2, 100, 6, true));
        }
        WriteFrame(8.5, clock + 2, Array.Empty<MatchSignal>());
        WriteFrame(9, clock + 3, Array.Empty<MatchSignal>());
        writer.FinishMatch(match, 11, complete: true, reason: "测试完成");
        var source = MatchLogReplay.Read(await writer.ExportAsync(target));
        var replay = source.Run(match);
        var tactical = replay.Playback.Where(item => item.Scene == "TacticalAnalysis").ToArray();
        if (disableAt.HasValue)
        {
            if (disableAt == 8.6 && source.Original(match).Any(item => item.Cue == cue && item.Counted == true))
                throw new InvalidDataException("A switch before first sound cannot count as heard.");
            if (!replay.Complete || !tactical.Any(item => item.Kind == "未播放") || tactical.Any(item => item.Kind == "开播"))
                throw new InvalidDataException($"Switching off at {disableAt} must cancel pending work without a replay gap. " + string.Join(", ", replay.Missing));
            return;
        }
        if (!replay.Complete || (rejected
                ? tactical.Length != 1 || tactical[0].Kind != "未播放" || tactical[0].Second != 8.25 ||
                    !tactical[0].Reason.Contains("写词失败（InvalidDataException）", StringComparison.Ordinal)
                : !tactical.Any(item => item.Kind == "开播" && item.Text == analysis)))
            throw new InvalidDataException("Replay must use the trend queued after the frame and retain the recorded writing outcome.");

        void WriteFrame(double second, int at, MatchSignal[] signals)
        {
            var frame = new MatchSnapshot(at, 0, 0, MatchMode.Highlights, signals);
            writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, true, false));
        }
    }

    private static async Task CheckReplayFade(PlaybackLog writer, string target)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 11, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 18, 7, 25, 1, 2, 160, 6));
        writer.EnqueueEvidence(match, 1, "catalog", new
        {
            inventory = new RecordingReplayInventory(false,
                new[] { new RecordingReplayClip("kickoff", "clip", "比赛开始。", false, null, 3, "clip") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        var kickoff = new MatchSnapshot(0, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 0, "EventKickOff") });
        var replayFrame = new MatchSnapshot(400, 0, 0, MatchMode.Replay, Array.Empty<MatchSignal>());
        writer.EnqueueEvidence(match, 1, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(kickoff, true), "Highlight", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 2, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(replayFrame, false), "Replay", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 2.5, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(replayFrame, false), "Replay", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 1, "cue", new { action = "开播", cue = 22L, scene = "Kickoff",
            signalIndex = 1, line = "clip", text = "比赛开始。" });
        writer.EnqueueEvidence(match, 2 + (double)PlaybackTimeline.FadeSeconds, "cue",
            new { action = "结束", cue = 22L, scene = "Kickoff", signalIndex = 1, detail = PlaybackTimeline.FadeOutcome });
        writer.FinishMatch(match, 4, complete: true, reason: "测试完成");
        var input = MatchLogReplay.Read(await writer.ExportAsync(target));
        var replay = input.Run(match);
        var ended = replay.Playback.Single(item => item.Kind == "结束");
        if (Math.Abs(ended.Second - (2 + (double)PlaybackTimeline.FadeSeconds)) > 0.0001 ||
            ended.Reason != PlaybackTimeline.FadeOutcome || MatchLogReplayCommand.Compare(input.Original(match), replay.Playback).Length != 0)
            throw new InvalidDataException("Entering the replay must fade a fixed line without releasing its channel early.");
    }

    private static async Task CheckDeviceFailure(PlaybackLog writer, string target, string reason, bool startingPlayer)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 11, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 18, 7, 25, 1, 2, 160, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[]
                {
                    new RecordingReplayClip("kickoff", "kickoff", "比赛开始。", false, null, 3, "kickoff"),
                    new RecordingReplayClip("goal", "goal", "球进了！", false, null, 1, "goal"),
                },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        var kickoff = new MatchSnapshot(0, 0, 0, MatchMode.Highlights, new[] { new MatchSignal(1, 0, "EventKickOff") });
        var goal = new MatchSnapshot(250, 1, 0, MatchMode.Highlights, new[] { new MatchSignal(2, 250, "EventGoalScored", team: "Home") });
        writer.EnqueueEvidence(match, 1, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(kickoff, true), "Highlight", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 1.9, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(goal, true), "Highlight", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 1.9, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(goal, true), "Highlight", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 2, "frame", new MatchReplayObservation(
            MatchReplayFrame.From(goal, true), "Highlight", 1, null, null, false, false));
        writer.EnqueueEvidence(match, 1, "cue", new { action = "开播", cue = 90L, scene = "Kickoff",
            signalIndex = 1, text = "比赛开始。" });
        writer.EnqueueEvidence(match, 4, "cue", new { action = "结束", cue = 90L, scene = "Kickoff",
            signalIndex = 1, detail = "播完" });
        writer.EnqueueEvidence(match, 2, "device-failure", new
        {
            signal = 2, clock = 250, source = "EventGoalScored", scene = "Goal", line = "goal", reason, startingPlayer,
        });

        writer.EnqueueEvidence(match, 2, "cue", new { action = "开播失败", cue = 91L, scene = "Goal",
            signalIndex = 2, text = "球进了！", detail = reason });
        writer.FinishMatch(match, 5, complete: true, reason: "测试完成");
        var input = MatchLogReplay.Read(await writer.ExportAsync(target));
        var playback = input.Run(match).Playback;
        if (playback.SingleOrDefault(item => item.Kind == "开播失败")?.Reason != reason ||
            MatchLogReplayCommand.Compare(input.Original(match), playback).Length != 0)
            throw new InvalidDataException("The previous clip must finish if preparing or starting its replacement failed. " + JsonSerializer.Serialize(playback));
    }

    private static async Task CheckChangedRule(PlaybackLog writer, string target)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 1, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new MatchReplayRules("测试", 0, 7, 25, 1, 2, 160, 6));
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            inventory = new RecordingReplayInventory(false,
                new[] { new RecordingReplayClip("shortpass", "pass", "横传找到了队友。", false, null, 0.4, "pass") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        foreach (var i in new[] { 0, 1 })
        {
            var clock = 1200 + 100 * i;
            var frame = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights,
                new[] { new MatchSignal(i + 1, clock, "EventAttemptPassFloor") });
            writer.EnqueueEvidence(match, 10 + i * 2, "frame", new MatchReplayObservation(
                MatchReplayFrame.From(frame, true), "Highlight", 1, null, null, false, false));
        }
        writer.FinishMatch(match, 20, complete: true, reason: "测试完成");
        var source = MatchLogReplay.Read(await writer.ExportAsync(target));
        if (source.Run(match).Playback.Count(item => item.Kind == "开播") != 2 ||
            source.Run(match, routineIntervalOverride: 10).Playback.Count(item => item.Kind == "开播") != 1)
            throw new InvalidDataException("The same external input must produce a real change when the active playback rule changes.");
    }

    private static async Task CheckSeparateProcess(string target, string file, Guid match)
    {
        var isolated = Directory.CreateDirectory(Path.Combine(target, "isolated"));
        var input = Path.Combine(isolated.FullName, "match.log");
        File.Copy(file, input);
        async Task<string> ReplayFile()
        {
            var command = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = isolated.FullName, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[] { Assembly.GetExecutingAssembly().Location, "--match-log-replay", input, match.ToString() })
                command.ArgumentList.Add(arg);
            using var process = Process.Start(command);
            var normal = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
                throw new InvalidDataException(await errors);
            return await normal;
        }
        var first = await ReplayFile();
        if (first != await ReplayFile())
            throw new InvalidDataException("Independent replay processes must produce identical reports.");
        using var report = JsonDocument.Parse(first);
        var item = report.RootElement.GetProperty("matches")[0];
        if (!item.GetProperty("replay").GetProperty("complete").GetBoolean() ||
            item.GetProperty("replay").GetProperty("cumulativeHistory").GetString() != "未知" ||
            item.GetProperty("original")[0].GetProperty("text").GetString() != "比赛开始。")
            throw new InvalidDataException("The public command must restore recorded words and rerun using only the exported file. " + first);
    }
}
