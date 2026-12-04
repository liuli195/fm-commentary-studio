using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FmAiCommentary;

internal static class PlaybackLogExportCheck
{
    internal static async Task Run()
    {
        Check(PlaybackLog.CapacityBytes == 33_554_432, "Live diagnostics must be capped at 32 MiB.");
        var root = Directory.CreateTempSubdirectory("fm-diagnostic-export-").FullName;
        try
        {
            var source = Path.Combine(root, "probe.log");
            File.WriteAllLines(source, new[]
            {
                "已读到比赛事件：EventVarResultRefIsGoal，18299，编号 1445",
                "未知旧日志，sample-private-legacy",
            });
            var log = new PlaybackLog(source, _ => { });
            log.Enqueue("比赛资料：场次甲，海港对阵青岛");
            log.Enqueue(@"模型故障：API Key: sample-private-key，https://example.invalid/api，路径 C:\Users\fake-person\secret.fm");
            log.Enqueue("场次乙，选定快照前");
            var chosen = Path.Combine(root, "比赛反馈");
            var saving = log.ExportAsync(chosen, "本场诊断.log");
            log.Enqueue("场次乙，选定快照后");
            var result = await saving;
            var exported = File.ReadAllText(result);
            Check(result == Path.Combine(chosen, "本场诊断.log") && exported.Contains("记录时间：") &&
                exported.Contains("场次甲") && exported.Contains("选定快照前") &&
                exported.Contains("编号 1445") && !exported.Contains("选定快照后"),
                "Saving in the chosen directory must copy the retained records at the requested instant.");
            Check(!exported.Contains("sample-private") && !exported.Contains("example.invalid") &&
                !exported.Contains("fake-person") && exported.Contains("未导出 1 条"),
                "Both current and uncertain historical private content must stay out of exports.");
            Check(log.TryFlush(TimeSpan.FromSeconds(3)) && File.ReadAllText(source).Contains("选定快照后") &&
                !File.ReadAllText(source).Contains("sample-private-key"), "Logging must continue and omit sensitive values.");

            var unavailable = Path.Combine(root, "not-a-folder");
            File.WriteAllText(unavailable, "已有内容");
            try
            {
                await log.ExportAsync(unavailable);
                throw new InvalidDataException("An unavailable destination cannot report success.");
            }
            catch (IOException) { }
            Check(File.ReadAllText(unavailable) == "已有内容" &&
                File.Exists(await log.ExportAsync(chosen)), "A failed export must preserve the data and allow retry.");

            var restart = Path.Combine(root, "rotating.log");
            var limited = new PlaybackLog(restart, _ => { }, maxBytes: 1024);
            limited.Enqueue("插件开始加载：版本 A");
            limited.Enqueue("比赛资料：场次乙");
            for (var i = 0; i < 50; i++)
                limited.Enqueue($"滚动条目 {i:D2}，{new string('球', 19)}");
            Check(limited.TryFlush(TimeSpan.FromSeconds(3)), "The queued records must finish before restarting.");
            var reopened = new PlaybackLog(restart, _ => { }, maxBytes: 1024);
            reopened.Enqueue("重启后继续记录");
            var tail = File.ReadAllText(await reopened.ExportAsync(chosen));
            Check(new FileInfo(restart).Length <= 1024 && tail.Contains("较早日志已按容量上限淘汰") &&
                tail.Contains("插件开始加载：版本 A") && tail.Contains("滚动条目 49") &&
                tail.Contains("重启后继续记录") && !tail.Contains("滚动条目 00") && !tail.Contains('\uFFFD'),
                "Rotation and restart must preserve recent complete Chinese records and show the gap.");

            var broken = Path.Combine(root, "broken.log");
            Directory.CreateDirectory(broken);
            var warnings = new List<string>();
            var recoverable = new PlaybackLog(broken, warnings.Add, writeRetry: TimeSpan.Zero);
            recoverable.Enqueue("受阻记录");
            Check(recoverable.TryFlush(TimeSpan.FromSeconds(3)) && warnings.Count == 1, "Log failures should be visible.");
            Directory.Delete(broken);
            recoverable.Enqueue("恢复后记录");
            var recovered = File.ReadAllText(await recoverable.ExportAsync(chosen));
            Check(recovered.Contains("遗漏 1 条记录") && recovered.Contains("恢复后记录") && !recovered.Contains("受阻记录"),
                "The same writer must recover and report the missing records.");
            Check(!Directory.EnumerateFiles(chosen).Any(path => path.EndsWith(".tmp", StringComparison.Ordinal)),
                "Export must leave only complete final files in the chosen folder.");
            Console.WriteLine("诊断日志检查通过：滚动、重启、恢复、过滤及快照导出。");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.Delete(file);
            foreach (var directory in Directory.EnumerateDirectories(root))
                Directory.Delete(directory);
            Directory.Delete(root);
        }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed)
            throw new InvalidDataException(message);
    }
}
