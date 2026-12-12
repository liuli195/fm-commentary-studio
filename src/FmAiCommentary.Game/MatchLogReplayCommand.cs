using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FmAiCommentary;

internal static class MatchLogReplayCommand
{
    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length is < 1 or > 2 || args[0] == "--help")
        {
            output.WriteLine("用法：--match-log-replay <导出的文字日志> [场次编号]");
            return args.Length == 1 && args[0] == "--help" ? 0 : 2;
        }
        try
        {
            var log = MatchLogReplay.Read(args[0]);
            var matches = log.Matches;
            if (args.Length == 2)
            {
                if (!Guid.TryParse(args[1], out var match) || !matches.Contains(match))
                {
                    error.WriteLine("日志中找不到请求的场次编号。");
                    return 2;
                }
                matches = new[] { match };
            }
            var report = matches.Select(match =>
            {
                var integrity = log.IntegrityOf(match);
                var original = log.Original(match);
                var replay = log.Run(match);
                return new
                {
                    match, status = integrity.Status, integrity, original, replay,
                    differences = Compare(original, replay.Playback),
                    calloutDifferences = replay.Callouts.Where(check => check.Different == true),
                    diagnosis = MatchLogDiagnosis.Run(log.Evidence(match)),
                    callouts = MatchDiagnostics.Report(log.Evidence(match)),
                };
            }).ToArray();
            output.WriteLine(JsonSerializer.Serialize(new
            {
                matches = report, legacy = log.LegacyPlayback,
                missing = matches.Length == 0 ? log.Issues.Append("旧日志缺少可独立重跑的比赛输入。").ToArray() : log.Issues,
            }, PlaybackLog.EvidenceJson));
            return matches.Length == 0 && log.LegacyPlayback.Count == 0 ? 2 : 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            JsonException or ArgumentException or InvalidOperationException)
        {
            error.WriteLine($"日志无法重放：{exception.Message}");
            return 2;
        }
    }

    internal static object[] Compare(IEnumerable<MatchLogPlayback> original, IEnumerable<MatchLogPlayback> reproduced)
    {
        var first = original.Where(IsPlayback).ToLookup(Key);
        var second = reproduced.Where(IsPlayback).ToLookup(Key);
        return first.Select(group => group.Key).Concat(second.Select(group => group.Key)).Distinct()
            .SelectMany(key => first[key].ZipAligned(second[key]))
            .Where(pair => pair.Left?.Text != pair.Right?.Text || pair.Left?.Second != pair.Right?.Second ||
                pair.Left?.Reason != pair.Right?.Reason)
            .Select(pair => (object)new { original = pair.Left, reproduced = pair.Right })
            .ToArray();

        static bool IsPlayback(MatchLogPlayback item) => item.Kind is "开播" or "结束" or "开播失败";
        static (string, string, int?) Key(MatchLogPlayback item) => (item.Kind, item.Scene, item.Signal);
    }

    private static IEnumerable<(MatchLogPlayback Left, MatchLogPlayback Right)> ZipAligned(
        this IEnumerable<MatchLogPlayback> left, IEnumerable<MatchLogPlayback> right)
    {
        using var first = left.GetEnumerator();
        using var second = right.GetEnumerator();
        while (true)
        {
            var hasFirst = first.MoveNext();
            var hasSecond = second.MoveNext();
            if (!hasFirst && !hasSecond)
                yield break;
            yield return (hasFirst ? first.Current : null, hasSecond ? second.Current : null);
        }
    }
}
