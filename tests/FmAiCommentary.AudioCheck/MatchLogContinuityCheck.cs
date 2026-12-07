using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class MatchLogContinuityCheck
{
    private sealed record View(int Clock, int Event, string Mode, int Home = 0, int[] Earlier = null, string Code = "EventWait");

    private const string LegacyRewind = "比赛直播时钟倒退，记录含重复时段";

    internal static async Task Run(PlaybackLog writer, string folder)
    {
        var bounce = await Check("完整", "时钟短暂回摆", legacyReason: LegacyRewind,
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight"));
        await Check("完整", "时钟短暂回摆", null,
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight"));
        var fastForward = await Check("完整", null, null,
            new(100, 10, "Highlight"), new(450, 40, "BetweenHighlightsFast"), new(900, 80, "Highlight"));
        await Check("完整", null, null,
            new(100, 10, "Highlight"), new(10, 1, "Replay"), new(8, 1, "ReplaySlowMo"), new(105, 11, "BetweenHighlightsFast"));
        await Check("完整", null, null,
            new(100, 10, "Highlight"), new(10, 1, "Replay"), new(900, 80, "BetweenHighlightsFast"));
        await Check("完整", null, null,
            new(100, 10, "Highlight", Earlier: new[] { 5 }), new(10, 1, "Replay"),
            new(105, 5, "BetweenHighlightsFast", Code: "EventSubstitution"),
            new(110, 5, "BetweenHighlightsFast", Code: "EventSubstitution"), new(200, 20, "Highlight"));
        await Check("完整", "时钟短暂回摆", null,
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight", Home: 1));
        await Check("未完成", "直播回退待确认", null,
            new(101, 10, "Highlight", Earlier: new[] { 8, 9 }), new(100, 10, "Highlight", Earlier: new[] { 8 }),
            new(102, 11, "Highlight", Earlier: new[] { 8, 9, 10 }));
        await Check("未完成", "直播回退重播", null,
            new(80, 8, "Highlight"), new(100, 10, "Highlight"), new(10, 1, "Replay"),
            new(80, 8, "Highlight"), new(110, 11, "Highlight"));
        await Check("完整", null, null,
            new(100, 10, "Highlight"), new(10, 1, "Replay"),
            new(99, 10, "Highlight"), new(99, 10, "Highlight"), new(105, 11, "Highlight"));
        await Check("未完成", "回放后未接回直播", null,
            new(100, 10, "Highlight", Home: 1), new(10, 1, "Replay"),
            new(105, -1, "BetweenHighlightsFast"), new(110, -1, "BetweenHighlightsFast"));
        await Check("完整", null, null,
            new(100, 10, "Highlight", Home: 1), new(10, 1, "Replay"), new(105, 11, "Highlight", Code: "EventGoalDisallowed"));
        await Check("未完成", "回放后未接回直播", null,
            new(100, 10, "Highlight", Home: 5), new(10, 1, "Replay"),
            new(105, 11, "Highlight", Home: 1, Code: "EventGoalDisallowed"), new(110, 12, "Highlight", Home: 1));
        await Check("未完成", "回放后未接回直播", null,
            new(100, 10, "Highlight"), new(10, 1, "Replay"), new(900, 80, "Highlight"), new(901, 81, "Highlight"));
        await Check("未完成", "直播回退重播", null,
            new(80, 8, "Highlight"), new(90, 9, "Highlight"), new(100, 10, "Highlight"),
            new(80, 8, "Highlight"), new(90, 9, "Highlight"), new(102, 11, "Highlight"));
        await Check("未完成", "回放后未接回直播", null,
            new(100, 10, "Highlight"), new(10, 1, "Replay"), new(20, 2, "Highlight"), new(30, 3, "Highlight"));
        await Check("未完成", "直播回退待确认", null,
            new(101, 10, "Highlight"), new(100, 9, "Highlight"), new(102, 11, "Highlight"));
        await Check("未完成", "时钟短暂回摆", "比赛日志缺少起止记录或部分内容",
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight"));
        await Check("未完成", "时钟短暂回摆", "未确认终场",
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight"));
        await CheckMatch("未完成", "时钟短暂回摆", LegacyRewind, true,
            new(101, 10, "Highlight"), new(100, 10, "Highlight"), new(102, 11, "Highlight"));

        var archive = Directory.GetFiles(Path.Combine(folder, "source.log.matches"), $"{bounce:N}.incomplete.log").Single();
        using var output = new StringWriter();
        if (MatchLogReplayCommand.Run(new[] { archive, bounce.ToString() }, output, TextWriter.Null) != 0)
            throw new InvalidDataException("The sealed archive must be readable directly.");
        using var json = JsonDocument.Parse(output.ToString());
        var report = json.RootElement.GetProperty("matches")[0];
        if (report.GetProperty("status").GetString() != "完整" ||
            report.GetProperty("integrity").GetProperty("recordedStatus").GetString() != "未完成")
            throw new InvalidDataException("A covered legacy bounce must be recovered without changing the recorded status.");

        var sealedFastForward = Path.Combine(folder, "source.log.matches", $"{fastForward:N}.complete.log");
        var damaged = Path.Combine(folder, "damaged-evidence.log");
        File.Copy(sealedFastForward, damaged);
        var badEvidence = JsonSerializer.Serialize(new { version = 1, match = fastForward, data = "不是证据对象" });
        File.AppendAllText(damaged, PlaybackLog.EvidencePrefix + badEvidence + Environment.NewLine);
        var badFrame = JsonSerializer.Serialize(new
        {
            version = 1, match = fastForward, kind = "frame",
            data = new { frame = new { clock = "无法读取的时钟" } },
        });
        File.AppendAllText(damaged, PlaybackLog.EvidencePrefix + badFrame + Environment.NewLine);
        File.AppendAllText(damaged, File.ReadAllText(archive));
        using var combined = new StringWriter();
        if (MatchLogReplayCommand.Run(new[] { damaged }, combined, TextWriter.Null) != 0)
            throw new InvalidDataException("One malformed frame must not make the entire report unreadable.");
        using var combinedReport = JsonDocument.Parse(combined.ToString());
        var results = combinedReport.RootElement.GetProperty("matches").EnumerateArray().ToArray();
        var assessment = results.Single(item => item.GetProperty("match").GetGuid() == fastForward).GetProperty("integrity");
        var intact = results.Single(item => item.GetProperty("match").GetGuid() == bounce);
        if (assessment.GetProperty("status").GetString() != "未完成" ||
            assessment.GetProperty("recordedStatus").GetString() != "完整" ||
            assessment.GetProperty("reason").GetString() != "本场有无法读取的证据记录。" ||
            intact.GetProperty("status").GetString() != "完整" ||
            intact.GetProperty("replay").GetProperty("missing").EnumerateArray().Any(item =>
                item.GetString().Contains("无法读取", StringComparison.Ordinal)))
            throw new InvalidDataException("Malformed evidence must affect only the owning match.");

        var noClock = Path.Combine(folder, "missing-clock.log");
        File.Copy(sealedFastForward, noClock);
        var incompleteFrame = JsonSerializer.Serialize(new
        {
            version = 1, match = fastForward, kind = "frame", data = new { frame = new { signals = Array.Empty<object>() } },
        });
        File.AppendAllText(noClock, PlaybackLog.EvidencePrefix + incompleteFrame + Environment.NewLine);
        var missingClock = MatchLogReplay.Read(noClock).IntegrityOf(fastForward);
        if (missingClock.Status != "未完成" || missingClock.Reason != "本场有无法读取的证据记录。")
            throw new InvalidDataException("No recorded match clock must not fall back to zero.");

        Task<Guid> Check(string status, string finding, string legacyReason,
            params View[] sequence) =>
            CheckMatch(status, finding, legacyReason, false, sequence);

        async Task<Guid> CheckMatch(string status, string finding, string legacyReason, bool writeGap,
            params View[] sequence)
        {
            var match = Guid.NewGuid();
            writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
            var second = 0.0;
            WriteFrame(new View(0, 0, "Highlight"));
            for (var index = 0; index < sequence.Length; index++)
            {
                var view = sequence[index];
                if (legacyReason == LegacyRewind && index > 0 && view.Clock < sequence[index - 1].Clock)
                    writer.EnqueueEvidence(match, second, "clock-rewind", new { from = sequence[index - 1].Clock, to = view.Clock });
                WriteFrame(view);
            }
            WriteFrame(new View(23000, 100, "Highlight"), fullTime: true);
            writer.EnqueueEvidence(match, second, "cue", new { action = "开播", cue = 800, scene = "FullTimeSignoff", text = "比赛结束。" });
            writer.EnqueueEvidence(match, second + 1, "cue", new { action = "结束", cue = 800, scene = "FullTimeSignoff", detail = "播完" });
            if (writeGap)
                writer.EnqueueMatchText(match, $"比赛日志写入缺口：场次 {match:N}，写入故障遗漏 18 条。");
            writer.FinishMatch(match, second + 2, complete: legacyReason == null, reason: legacyReason ?? "完整比赛");
            var path = await writer.ExportAsync(folder);
            using var text = new StringWriter();
            if (MatchLogReplayCommand.Run(new[] { path, match.ToString() }, text, TextWriter.Null) != 0)
                throw new InvalidDataException("The exported log must remain readable.");
            using var document = JsonDocument.Parse(text.ToString());
            var report = document.RootElement.GetProperty("matches")[0];
            var assessment = report.GetProperty("integrity");
            if (report.GetProperty("status").GetString() != status ||
                assessment.GetProperty("findings").EnumerateArray().Select(row => row.GetProperty("kind").GetString()).SingleOrDefault() != finding ||
                writeGap && assessment.GetProperty("reason").GetString() != "写入故障遗漏 18 条。")
                throw new InvalidDataException($"Expected {status} / {finding}. Actual: {assessment}.");
            return match;

            void WriteFrame(View view, bool fullTime = false)
            {
                var replay = view.Mode.StartsWith("Replay", StringComparison.Ordinal);
                var fast = view.Mode == "BetweenHighlightsFast";
                var signals = (view.Earlier ?? Array.Empty<int>()).Select(signal => new MatchSignal(signal, signal, "EventWait"));
                if (view.Event >= 0)
                    signals = signals.Append(new MatchSignal(view.Event, view.Code == "EventWait" ? view.Event : view.Clock, view.Code));
                var frame = new MatchSnapshot(view.Clock, view.Home, 0, replay ? MatchMode.Replay : fast ? MatchMode.Idle : MatchMode.Highlights,
                    signals.ToArray())
                {
                    Identity = (912, 2027, 31), FastForwarding = fast, AtFullTime = fullTime,
                };
                writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                    MatchReplayFrame.From(frame, !replay && !fast), view.Mode, fast ? 5 : 1, null, null, false, false));
                second += 0.25;
            }
        }
    }
}
