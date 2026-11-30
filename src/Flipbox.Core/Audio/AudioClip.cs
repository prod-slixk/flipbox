namespace Flipbox.Core.Audio;

/// <summary>Immutable-by-convention container of planar float audio (one array per channel).</summary>
public sealed class AudioClip
{
    public AudioClip(float[][] channels, int sampleRate)
    {
        if (channels.Length == 0) throw new ArgumentException("At least one channel is required.", nameof(channels));
        if (channels.Any(c => c.Length != channels[0].Length))
            throw new ArgumentException("All channels must have the same length.", nameof(channels));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        Channels = channels;
        SampleRate = sampleRate;
    }

    public float[][] Channels { get; }
    public int SampleRate { get; }
    public int ChannelCount => Channels.Length;
    public int Length => Channels[0].Length;
    public double DurationSec => (double)Length / SampleRate;

    public float[] MixToMono()
    {
        var mono = new float[Length];
        foreach (var ch in Channels)
            for (int i = 0; i < mono.Length; i++) mono[i] += ch[i];
        if (ChannelCount > 1)
            for (int i = 0; i < mono.Length; i++) mono[i] /= ChannelCount;
        return mono;
    }

    public AudioClip ToStereo()
    {
        if (ChannelCount == 2) return this;
        var left = ChannelCount == 1 ? Channels[0] : MixToMono();
        return new AudioClip(new[] { left, (float[])left.Clone() }, SampleRate);
    }

    public AudioClip Slice(int start, int length)
    {
        if (start < 0 || length < 0 || start + length > Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        return new AudioClip(Channels.Select(c => c[start..(start + length)]).ToArray(), SampleRate);
    }
}
