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
            writer.EnqueueEvidence(match, 0, "rules", new { routineCommentaryIntervalSeconds = 18,
                stateOfPlayCommentaryIntervalSeconds = 25, tacticalAnalysisIntervalSeconds = 25, sentencePlaysPerMatch = 2 });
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
            writer.FinishMatch(match, 4, complete: true, reason: "测试完成");
            var file = await writer.ExportAsync(folder.FullName);
            var source = MatchLogReplay.Read(file);
            var restored = source.Original(match);
            var replay = source.Run(match);
            if (restored.Single().Text != "比赛开始。" ||
                replay.Playback.All(item => item.Kind != "开播" || item.Text != "比赛开始。" || item.Signal != 1) ||
                replay.Playback.All(item => item.Kind != "结束" || item.Second != 2.5))
                throw new InvalidDataException("A single exported match must drive the actual kickoff selection with virtual audio.");
            if (!replay.Playback.SequenceEqual(source.Run(match).Playback))
                throw new InvalidDataException("Replaying the same evidence again must give the same schedule.");
            await CheckTacticalReplay(writer, folder.FullName);
            await CheckSeparateProcess(folder.FullName, file, match);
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

    private static async Task CheckTacticalReplay(PlaybackLog writer, string target)
    {
        var match = Guid.NewGuid();
        writer.EnqueueEvidence(match, 0, "match-start", new { selectionSeed = 4, openingObserved = true });
        writer.EnqueueEvidence(match, 0, "rules", new { tacticalAnalysisIntervalSeconds = 0,
            highlightFollowUpWindowSeconds = 1, sentencePlaysPerMatch = 2 });
        writer.EnqueueEvidence(match, 0, "catalog", new
        {
            id = 1,
            inventory = new RecordingReplayInventory(false,
                new[] { new RecordingReplayClip("vargoalconfirmed", "confirmed", "裁判确认进球有效。", false, null, 0.5, "confirmed") },
                Array.Empty<string>(), new(), Array.Empty<string>(), new()),
        });
        var signal = new MatchSignal(1445, 18299, "EventVarResultRefIsGoal");
        foreach (var second in new[] { 30.0, 30.2, 30.4, 30.6, 31.0, 31.4, 32.0 })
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
        writer.EnqueueEvidence(match, 32, "voice-result", new { cue = 8L, playableSeconds = 0.7, response = "已收完" });
        writer.FinishMatch(match, 33, complete: true, reason: "测试完成");
        var replay = MatchLogReplay.Read(await writer.ExportAsync(target)).Run(match);
        var started = replay.Playback.Where(item => item.Kind == "开播").ToArray();
        if (started.Length != 2 || started[0].Text != "裁判确认进球有效。" ||
            started[1].Text != "这个进球让他们取得领先。" || started[1].Second < 30.5 || !replay.Complete)
            throw new InvalidDataException("Recorded writing and speech delays must feed the same follow-up rule after the original clip.");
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
            item.GetProperty("original")[0].GetProperty("text").GetString() != "比赛开始。")
            throw new InvalidDataException("The public command must restore recorded words and rerun using only the exported file. " + first);
    }
}
