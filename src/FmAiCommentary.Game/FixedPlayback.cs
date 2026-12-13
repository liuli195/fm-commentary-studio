using System;

namespace FmAiCommentary;

internal sealed class FixedPlayback
{
    internal RecordingSelection Body { get; }
    internal CalloutDecision Decision { get; }
    internal WavePcm Audio { get; }
    internal string Text { get; }
    internal int? NameSample { get; }
    internal int? BodySample { get; }
    internal bool NameHeard { get; private set; }
    internal double? NameAt { get; private set; }
    internal bool BodyHeard { get; private set; }
    private double? expectedEnd;
    internal void Started(double dspTime) => expectedEnd = dspTime + Seconds;

    internal (int Samples, double SecondsSinceEnd)? CompletedSamples(bool uninterrupted, int position, double dspTime)
    {
        var length = Audio.Samples.Length / Audio.Channels;
        if (!uninterrupted || expectedEnd is not double end || dspTime < end || position != 0 && position < length)
            return null;
        return (length, dspTime - end);
    }

    internal bool Observe(int played, double now, CalloutPolicy policy)
    {
        if (!NameHeard && NameSample is int name && played > name)
        {
            NameHeard = true;
            NameAt = now - (double)(played - name) / Audio.SampleRate;
            policy.NameAudible(Decision, NameAt.Value);
        }
        if (BodyHeard || BodySample is not int body || played <= body) return false;
        BodyHeard = true;
        return true;
    }
    internal double Seconds => (double)Audio.Samples.Length / Audio.Channels / Audio.SampleRate;
    internal static string SpokenText(Recording clip, string name) => name == null ? clip.Text : name + clip.Text;

    internal FixedPlayback(RecordingSelection body, CalloutDecision decision)
    {
        Body = body;
        Decision = decision;
        Audio = body.Clip.Audio;
        Text = body.Clip.Text;
        BodySample = Audio.FirstSound();
        if (decision.Name == null) return;
        if (decision.Name.Audio is not { } name || name.Channels != Audio.Channels || name.SampleRate != Audio.SampleRate ||
            name.FirstSound() is not int first || BodySample is not int bodyFirst)
        {
            Decision = decision with { Name = null, Reason = "名字和正文格式不兼容或无声" };
            return;
        }
        try
        {
            var joined = Audio.WithName(name, bodyFirst, out var offset);
            Text = SpokenText(body.Clip, decision.Name.Text);
            NameSample = first;
            BodySample = offset;
            Audio = joined;
        }
        catch (Exception error) when (error is OverflowException or OutOfMemoryException or ArgumentException)
        {
            Decision = decision with { Name = null, Reason = "拼接失败" };
        }
    }
}
