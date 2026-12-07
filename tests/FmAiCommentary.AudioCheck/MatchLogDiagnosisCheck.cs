using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class MatchLogDiagnosisCheck
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("fm-log-diagnosis-");
        try
        {
            var match = Guid.NewGuid();
            var writer = new PlaybackLog(Path.Combine(folder.FullName, "source.log"), _ => { }, wholeMatches: true);
            writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
            AddLine(1, 2, 100, 1.2, "打偏了。", soundFrom: 2, soundTo: 2);
            AddLine(2, 5, 200, 4, "打偏了！", soundFrom: 5, soundTo: 5);
            AddLine(3, 9, 300, 7, "射偏了，唉。", soundFrom: 9, soundTo: 9);
            AddLine(4, 11, 400, 10, "射偏了，皮球出了底线。", soundFrom: 11, soundTo: 11, ending: "中断", takeover: true);
            AddLine(5, 13, 500, 12, "打偏了。", soundFrom: 13, soundTo: 13);
            AddLine(6, 16, 600, 15, "球进了！", soundFrom: 16.5, soundTo: 16.5);
            AddLine(7, 19, 700, null, "比分是二比一。", soundFrom: 19, soundTo: 19);
            AddLine(8, 22, 800, null, "比分是零比零。", soundFrom: 22, soundTo: 22);
            AddLine(9, 25, 900, null, null, soundFrom: 25, soundTo: 25, ending: "中断");
            AddLine(10, 28, 1000, 27, "球进了！", soundFrom: null, soundTo: null);
            AddLine(11, 31, 1100, 30, "打偏了！", soundFrom: 31, soundTo: 31, beforeOffset: 0);
            AddLine(12, 34, 1200, 33, "这是场精彩的较量。", 34, 34, ending: "中断", takeover: true, replacementFailed: true);
            AddLine(13, 37, 1300, 36.2, "他在调整节奏。", 37, 37, ending: "淡出", naturalEnd: true);
            AddLine(14, 40, 1400, 39.2, "他在调整节奏准备向前。", 40, 40);
            AddLine(15, 43, 1500, 42.2, "球被回传。", 43, 43, ending: "中断", takeover: true, replacementSilent: true);
            AddLine(16, 47, 1600, 45, "一脚横传。", 47, 47, otherHighlight: true);
            AddLine(17, 50, 1700, 49.2, "比分是一比零。", 50, 50, code: "EventGoalScored", homeAfter: 1);
            AddLine(18, 53, 1800, 52.2, "球进了！不过越位在先，进球无效。", 53, 53, code: "EventVarResultRefIsNotGoalOffside");
            AddLine(19, 56, 1900, 55.2, "比赛节奏明显加快，比分是二比一。", 56, 56, ending: "中断", takeover: false);
            AddLine(20, 59, 2000, 58.2, "门将把球抱住了。", 59, 59, code: "EventGoalkeeperTippedWide");
            AddLine(21, 62, 2100, 61.2, "比分是一比零。", 62, 62, scoreMissing: true);
            AddLine(22, 65, 2200, 63, "任意球。", 65, 65, beforeOffset: 0, highlightAfterFirstFrame: true);
            AddLine(23, 68, 2300, 67.2, "比分扳平了。", 68, 68, code: "EventGoalScored", homeAfter: 0);
            AddLine(24, 71, 2400, 70.2, "他们把比分追平了。", 71, 71, code: "EventGoalScored", homeAfter: 0);
            AddLine(25, 74, 2500, 73.2, "好家伙！", 74, 74);
            AddLine(26, 77, 2600, 76.2, "好家伙。", 77, 77);
            AddLine(27, 80, 2700, 79.2, "进球有效！不过越位在先，进球无效。", 80, 80, code: "EventVarResultRefIsNotGoalOffside");
            AddLine(28, 83, 2800, 82.2, "比分是一比零。", 83, 83, code: "EventGoalScored", replayHome: 1);
            AddLine(29, 86, 2900, 85.2, "比分是二比一。", 86, 86, otherScoreFrame: true);
            AddLine(30, 89, 3000, 88.2, "打偏了。", 89, 89);
            AddLine(31, 92, 3100, 91.2, "打偏了，真可惜。", 92, 92);
            writer.FinishMatch(match, 94, complete: true, reason: "测试完成");
            var path = await writer.ExportAsync(folder.FullName);
            using var output = new StringWriter();
            using var error = new StringWriter();
            if (MatchLogReplayCommand.Run(new[] { path, match.ToString() }, output, error) != 0)
                throw new InvalidDataException(error.ToString());
            using var report = JsonDocument.Parse(output.ToString());
            var problems = report.RootElement.GetProperty("matches")[0].GetProperty("diagnosis").EnumerateArray().ToArray();
            var rows = problems.SelectMany(problem => problem.GetProperty("findings").EnumerateArray()).ToArray();
            Require(1, "延时", null);
            Require(2, "重复", "轻微");
            Require(3, "重复", "轻微");
            Require(3, "异常打断", null);
            Require(3, "延时", "一般");
            Require(4, "重复", null);
            Require(4, "异常打断", null);
            Require(5, "重复", null);
            Require(6, "解说错误", "严重");
            Require(6, "延时", "一般");
            Require(7, "解说错误", "严重");
            Require(7, "延时", "待确认");
            Require(8, "解说错误", null);
            Require(9, "重复", "待确认");
            Require(9, "异常打断", "一般");
            Require(9, "解说错误", "待确认");
            Require(10, "延时", "待确认");
            Require(10, "解说错误", "待确认");
            Require(11, "延时", null);
            Require(12, "异常打断", "一般");
            Require(13, "异常打断", null);
            Require(14, "重复", "待确认");
            Require(15, "异常打断", "待确认");
            Require(16, "延时", "待确认");
            Require(17, "解说错误", null);
            Require(18, "解说错误", null);
            Require(19, "解说错误", "待确认");
            Require(19, "异常打断", "一般");
            Require(20, "解说错误", "严重");
            Require(21, "解说错误", "待确认");
            Require(22, "延时", "待确认");
            Require(24, "重复", "轻微");
            Require(26, "重复", "轻微");
            Require(27, "解说错误", "待确认");
            Require(28, "解说错误", null);
            Require(29, "解说错误", "待确认");
            Require(31, "重复", "轻微");
            var combined = problems.Single(problem => problem.GetProperty("line").GetProperty("cue").GetInt64() == 9);
            if (combined.GetProperty("status").GetString() != "待确认" ||
                combined.GetProperty("severity").ValueKind != JsonValueKind.Null ||
                combined.GetProperty("findings").GetArrayLength() < 2)
                throw new InvalidDataException("One item must group all categories and remain open for review if any are uncertain.");
            if (rows.Any(row => row.GetProperty("basis").GetArrayLength() == 0 ||
                row.GetProperty("line").GetProperty("order").GetInt64() <= 0 ||
                row.GetProperty("line").GetProperty("at").ValueKind != JsonValueKind.String ||
                row.GetProperty("line").GetProperty("clock").ValueKind != JsonValueKind.Number))
                throw new InvalidDataException("Diagnosis must identify the original log records and match and real times.");
            Console.WriteLine("四类解说诊断检查通过。");

            void AddLine(int id, double start, int clock, double? sceneAt, string text,
                double? soundFrom, double? soundTo, string ending = "播完", bool? takeover = null, double beforeOffset = 0.1,
                bool replacementFailed = false, bool naturalEnd = false,
                bool replacementSilent = false, bool otherHighlight = false, string code = "EventShotWide",
                int? homeAfter = null, bool scoreMissing = false, bool highlightAfterFirstFrame = false,
                int? replayHome = null, bool otherScoreFrame = false)
            {
                var signal = new MatchSignal(id, clock, code, team: "Home");
                var at = sceneAt ?? start;
                var camera = new { start = otherHighlight ? id + 1 : id, end = otherHighlight ? id + 1 : id,
                    endClock = clock, mode = "Highlight", clock = clock - 1 };
                if (sceneAt.HasValue && !highlightAfterFirstFrame)
                    writer.EnqueueEvidence(match, at - beforeOffset, "highlight", camera);
                writer.EnqueueEvidence(match, at - beforeOffset, "frame", new MatchReplayObservation(
                    MatchReplayFrame.From(new MatchSnapshot(clock - 1, 0, 0, MatchMode.Highlights, Array.Empty<MatchSignal>()), true),
                    "Highlight", 1, null, null, false, false));
                if (highlightAfterFirstFrame)
                    writer.EnqueueEvidence(match, at, "highlight", camera);
                else if (!sceneAt.HasValue)
                    writer.EnqueueEvidence(match, at, "highlight", new { mode = "Highlight", clock });
                var snapshot = new MatchSnapshot(clock, 0, 0, MatchMode.Highlights, new[] { signal });
                var scene = new MatchReplayObservation(MatchReplayFrame.From(snapshot, true), "Highlight", 1, null, null, false, false);
                if (scoreMissing)
                {
                    var evidence = JsonSerializer.SerializeToNode(scene, PlaybackLog.EvidenceJson);
                    evidence["frame"].AsObject().Remove("homeGoals");
                    writer.EnqueueEvidence(match, at, "frame", evidence);
                }
                else
                    writer.EnqueueEvidence(match, at, "frame", scene);
                if (replayHome is int displayed)
                {
                    writer.EnqueueEvidence(match, start, "highlight", new { mode = "Replay", replayClock = clock, clock });
                    writer.EnqueueEvidence(match, start, "frame", scene with
                    {
                        Frame = scene.Frame with { Mode = MatchMode.Replay, HomeGoals = displayed },
                    });
                }
                writer.EnqueueEvidence(match, start, "cue", new { action = "开播", cue = id, scene = "ShotMissSequence",
                    clock, signalIndex = id, text, replay = replayHome.HasValue ? new ReplayEvent(id, clock) : (ReplayEvent?)null });
                if (homeAfter is int home)
                    writer.EnqueueEvidence(match, start, "frame", scene with { Frame = scene.Frame with { HomeGoals = home } });
                if (otherScoreFrame)
                {
                    writer.EnqueueEvidence(match, start, "highlight", new { start = id + 1, end = id + 1, mode = "Highlight" });
                    writer.EnqueueEvidence(match, start, "frame", scene with
                    {
                        Frame = scene.Frame with { Signals = Array.Empty<MatchReplaySignal>() },
                    });
                }
                if (soundTo is double observed)
                    writer.EnqueueEvidence(match, observed, "audible", new { cue = id, observed = true, notBefore = soundFrom });
                else
                    writer.EnqueueEvidence(match, start + 0.1, "audible", new { cue = id, observed = false });
                var next = 1000 + id;
                if (takeover.HasValue)
                    writer.EnqueueEvidence(match, start + 0.8, "cue", new { action = "接管", cue = id, replacementHighlight = takeover,
                        replacementCue = next });
                writer.EnqueueEvidence(match, start + 0.8, "cue", new { action = "结束", cue = id, detail = ending, naturalEnd = naturalEnd || ending == "播完" });
                if (takeover == true)
                {
                    writer.EnqueueEvidence(match, start + 0.8, "cue", new
                    {
                        action = replacementFailed ? "开播失败" : "开播", cue = next, scene = "Goal", clock, text = "精彩瞬间！",
                    });
                    if (!replacementFailed)
                    {
                        writer.EnqueueEvidence(match, start + 0.9, "audible", new { cue = next, observed = !replacementSilent, notBefore = start + 0.8 });
                        writer.EnqueueEvidence(match, start + 1.5, "cue", new { action = "结束", cue = next, detail = "播完" });
                    }
                }
            }

            void Require(int id, string category, string severity)
            {
                var selected = rows.Where(row => row.GetProperty("line").GetProperty("cue").GetInt64() == id &&
                    row.GetProperty("category").GetString() == category).ToArray();
                if (severity == null ? selected.Length != 0 : selected.Length != 1 ||
                    (severity == "待确认" ? selected[0].GetProperty("status").GetString() != severity ||
                        selected[0].GetProperty("severity").ValueKind != JsonValueKind.Null
                        : selected[0].GetProperty("severity").GetString() != severity))
                    throw new InvalidDataException($"Cue {id}: expected {category} {severity}. Actual: {JsonSerializer.Serialize(selected)}");
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
