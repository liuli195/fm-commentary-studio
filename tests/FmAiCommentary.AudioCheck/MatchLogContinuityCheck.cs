using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class MatchLogContinuityCheck
{
    private const string LegacyRewind = "比赛直播时钟倒退，记录含重复时段";

    internal static async Task Run(PlaybackLog writer, string folder)
    {
        var bounce = await Check("完整", "时钟短暂回摆", legacyReason: LegacyRewind,
            (101, 10, "Highlight"), (100, 10, "Highlight"), (102, 11, "Highlight"));
        await Check("完整", "时钟短暂回摆", null,
            (101, 10, "Highlight"), (100, 10, "Highlight"), (100, 10, "Highlight"), (102, 11, "Highlight"));
        await Check("完整", null, null,
            (100, 10, "Highlight"), (450, 40, "BetweenHighlightsFast"), (900, 80, "Highlight"));
        await Check("完整", null, null,
            (100, 10, "Highlight"), (10, 1, "Replay"), (8, 1, "ReplaySlowMo"), (105, 11, "BetweenHighlightsFast"));
        await Check("完整", null, null,
            (100, 10, "Highlight"), (10, 1, "Replay"), (900, 80, "BetweenHighlightsFast"));
        await Check("未完成", "回放后未接回直播", null,
            (100, 10, "Highlight"), (10, 1, "Replay"), (900, 80, "Highlight"), (901, 81, "Highlight"));
        await Check("未完成", "直播回退重播", null,
            (80, 8, "Highlight"), (90, 9, "Highlight"), (100, 10, "Highlight"),
            (80, 8, "Highlight"), (90, 9, "Highlight"), (102, 11, "Highlight"));
        await Check("未完成", "回放后未接回直播", null,
            (100, 10, "Highlight"), (10, 1, "Replay"), (20, 2, "Highlight"), (30, 3, "Highlight"));
        await Check("未完成", "直播回退待确认", null,
            (101, 10, "Highlight"), (100, 9, "Highlight"), (102, 11, "Highlight"));
        await Check("未完成", "时钟短暂回摆", "比赛日志缺少起止记录或部分内容",
            (101, 10, "Highlight"), (100, 10, "Highlight"), (102, 11, "Highlight"));
        await Check("未完成", "时钟短暂回摆", "未确认终场",
            (101, 10, "Highlight"), (100, 10, "Highlight"), (102, 11, "Highlight"));
        await CheckMatch("未完成", "时钟短暂回摆", LegacyRewind, true,
            (101, 10, "Highlight"), (100, 10, "Highlight"), (102, 11, "Highlight"));

        var archive = Directory.GetFiles(Path.Combine(folder, "source.log.matches"), $"{bounce:N}.incomplete.log").Single();
        using var output = new StringWriter();
        if (MatchLogReplayCommand.Run(new[] { archive, bounce.ToString() }, output, TextWriter.Null) != 0)
            throw new InvalidDataException("The sealed archive must be readable directly.");
        using var json = JsonDocument.Parse(output.ToString());
        var report = json.RootElement.GetProperty("matches")[0];
        if (report.GetProperty("status").GetString() != "完整" ||
            report.GetProperty("integrity").GetProperty("recordedStatus").GetString() != "未完成")
            throw new InvalidDataException("A covered legacy bounce must be recovered without changing the recorded status.");

        Task<Guid> Check(string status, string finding, string legacyReason,
            params (int Clock, int Event, string Mode)[] sequence) =>
            CheckMatch(status, finding, legacyReason, false, sequence);

        async Task<Guid> CheckMatch(string status, string finding, string legacyReason, bool writeGap,
            params (int Clock, int Event, string Mode)[] sequence)
        {
            var match = Guid.NewGuid();
            writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
            var second = 0.0;
            WriteFrame(0, 0, "Highlight");
            for (var index = 0; index < sequence.Length; index++)
            {
                var (clock, signal, mode) = sequence[index];
                if (legacyReason == LegacyRewind && index > 0 && clock < sequence[index - 1].Clock)
                    writer.EnqueueEvidence(match, second, "clock-rewind", new { from = sequence[index - 1].Clock, to = clock });
                WriteFrame(clock, signal, mode);
            }
            WriteFrame(23000, 100, "Highlight", fullTime: true);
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

            void WriteFrame(int clock, int signal, string mode, bool fullTime = false)
            {
                var replay = mode.StartsWith("Replay", StringComparison.Ordinal);
                var fast = mode == "BetweenHighlightsFast";
                var frame = new MatchSnapshot(clock, 0, 0, replay ? MatchMode.Replay : fast ? MatchMode.Idle : MatchMode.Highlights,
                    new[] { new MatchSignal(signal, clock, "EventWait") })
                {
                    Identity = (912, 2027, 31), FastForwarding = fast, AtFullTime = fullTime,
                };
                writer.EnqueueEvidence(match, second, "frame", new MatchReplayObservation(
                    MatchReplayFrame.From(frame, !replay && !fast), mode, fast ? 5 : 1, null, null, false, false));
                second += 0.25;
            }
        }
    }
}
