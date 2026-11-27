using System;
using System.Collections.Generic;
using System.Linq;

namespace FmAiCommentary;

internal static class VoiceAudioQuality
{
    internal static string Rejection(WavePcm audio, BaseVoiceLine line)
    {
        var samples = audio.Samples;
        if (samples.All(sample => sample == 0f))
            return "无声录音";
        var clipped = samples.Count(sample => Math.Abs(sample) >= 32760f / 32768f);
        if (clipped >= Math.Max(2, audio.SampleRate * audio.Channels / 1000) && clipped * 200L >= samples.Length)
            return "录音出现明显削波";

        var duration = (double)samples.Length / audio.Channels / audio.SampleRate;
        var position = line.Position ?? "";
        if (position.StartsWith("named-fragments/number/", StringComparison.Ordinal) && duration > 1.5)
            return "单个数字录音明显超长";
        if (!position.StartsWith("names/player/", StringComparison.Ordinal))
            return null;

        var letters = line.Text.Count(char.IsLetterOrDigit);
        if (duration < 1.3 || letters > 3 && duration <= Math.Max(5, letters * 0.5))
            return null;
        var speech = SpeechRanges(audio);
        if (duration > Math.Max(5, letters * 0.5) && speech.Count >= 3)
            return "姓名录音明显超长且分成多段";
        if (letters <= 3 && speech.Count >= 2)
        {
            var first = speech[0];
            var second = speech[1];
            var shorter = Math.Min(first.End - first.Start, second.End - second.Start);
            var longer = Math.Max(first.End - first.Start, second.End - second.Start);
            if (second.Start - first.End >= 15 && shorter >= 13 && shorter * 3 >= longer * 2)
                return "短姓名分成两段相近的读音，疑似重复念名";
        }
        return null;
    }

    private static List<(int Start, int End)> SpeechRanges(WavePcm audio)
    {
        var frame = Math.Max(1, audio.SampleRate / 50) * audio.Channels;
        var levels = new List<double>();
        for (var offset = 0; offset < audio.Samples.Length; offset += frame)
        {
            var length = Math.Min(frame, audio.Samples.Length - offset);
            var energy = 0d;
            for (var i = offset; i < offset + length; i++)
                energy += audio.Samples[i] * audio.Samples[i];
            levels.Add(Math.Sqrt(energy / length));
        }
        var threshold = Math.Max(85d / 32768, levels.Max() * 0.06);
        var speech = new List<(int Start, int End)>();
        for (var i = 0; i < levels.Count; i++)
        {
            if (levels[i] < threshold)
                continue;
            if (speech.Count == 0 || i - speech[^1].End >= 8)
                speech.Add((i, i + 1));
            else
                speech[^1] = (speech[^1].Start, i + 1);
        }
        return speech.Where(segment => segment.End - segment.Start >= 3).ToList();
    }
}
