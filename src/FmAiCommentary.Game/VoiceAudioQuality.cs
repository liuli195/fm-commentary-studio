using System;
using System.Linq;

namespace FmAiCommentary;

internal static class VoiceAudioQuality
{
    internal static string Rejection(WavePcm audio)
    {
        var samples = audio.Samples;
        if (samples.All(sample => sample == 0f))
            return "无声录音";
        var clipped = samples.Count(sample => Math.Abs(sample) >= 32760f / 32768f);
        if (clipped >= Math.Max(2, audio.SampleRate * audio.Channels / 1000) && clipped * 200L >= samples.Length)
            return "录音出现明显削波";

        return null;
    }
}
