using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class SoundTouchTests
{
    /// <summary>Frequency (1 Hz steps, 50-2000 Hz) with the most energy in the middle second of channel 0.</summary>
    internal static double DominantHz(AudioClip clip, int sampleRate)
    {
        var x = clip.Channels[0];
        int n = Math.Min(sampleRate / 2, x.Length / 2), start = (x.Length - n) / 2;
        double bestHz = 0, bestPower = -1;
        for (int hz = 50; hz <= 2000; hz++)
        {
            double w = 2 * Math.PI * hz / sampleRate, re = 0, im = 0;
            for (int i = 0; i < n; i++)
            {
                re += x[start + i] * Math.Cos(w * i);
                im += x[start + i] * Math.Sin(w * i);
            }
            double p = re * re + im * im;
            if (p > bestPower) { bestPower = p; bestHz = hz; }
        }
        return bestHz;
    }

    /// <summary>|x| smoothed by a centred 1 ms moving average.</summary>
    private static double[] Envelope(float[] x, int sampleRate)
    {
        int half = sampleRate / 2000;
        var prefix = new double[x.Length + 1];
        for (int i = 0; i < x.Length; i++) prefix[i + 1] = prefix[i] + Math.Abs(x[i]);
        var env = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(x.Length, i + half + 1);
            env[i] = (prefix[b] - prefix[a]) / (b - a);
        }
        return env;
    }

    /// <summary>Time of the envelope maximum within +/-20 ms of <paramref name="sec"/>.</summary>
    private static double PeakNear(double[] env, double sec, int sampleRate)
    {
        int c = (int)Math.Round(sec * sampleRate), w = (int)Math.Round(0.020 * sampleRate);
        int best = Math.Max(0, c - w);
        for (int i = Math.Max(0, c - w); i <= Math.Min(env.Length - 1, c + w); i++)
            if (env[i] > env[best]) best = i;
        return (double)best / sampleRate;
    }

    /// <summary>
    /// For each click k, the output's envelope peak near <paramref name="expectedOutSec"/>[k] lies within
    /// <paramref name="tolSec"/> of where it should be. The envelope peak sits a few ms after the click start, so
    /// that per-click offset is measured on the input (around <paramref name="srcClickSec"/>[k]) and added.
    /// On average the clicks must also be within <paramref name="meanTolSec"/>: WSOLA moves single transients by
    /// a few ms either way, but a systematic latency (uncompensated, 2-3 ms here) shows up in the mean.
    /// </summary>
    internal static void AssertClicksAligned(AudioClip input, double[] srcClickSec, AudioClip output,
        double[] expectedOutSec, double tolSec = 0.005, double meanTolSec = 0.0015)
    {
        int sr = input.SampleRate;
        var inEnv = Envelope(input.Channels[0], sr);
        var outEnv = Envelope(output.Channels[0], sr);
        double sum = 0;
        for (int k = 0; k < srcClickSec.Length; k++)
        {
            double bias = PeakNear(inEnv, srcClickSec[k], sr) - srcClickSec[k];
            double expected = expectedOutSec[k] + bias;
            double measured = PeakNear(outEnv, expectedOutSec[k], sr);
            Assert.True(Math.Abs(measured - expected) <= tolSec,
                $"click {k}: expected {expected * 1000:0.0} ms, measured {measured * 1000:0.0} ms");
            sum += measured - expected;
        }
        double mean = sum / srcClickSec.Length;
        Assert.True(Math.Abs(mean) <= meanTolSec, $"mean click offset {mean * 1000:0.00} ms");
    }

    [Fact]
    public void PitchUpOctave_Sine440Becomes880()
    {
        var o = new SoundTouchProcessor().Process(TestSignals.Sine(440, 0.5, 2), 1.0, 12);
        Assert.InRange(DominantHz(o, 44100), 870, 890);
        Assert.InRange(o.Length, 88200 * 0.99, 88200 * 1.01);
    }

    [Fact]
    public void Tempo125_ShortensBy20Percent()
    {
        var o = new SoundTouchProcessor().Process(TestSignals.Sine(440, 0.5, 4), 1.25, 0);
        Assert.InRange(o.Length, 141120 * 0.99, 141120 * 1.01);
    }

    [Fact]
    public void Tempo125_PreservesPitch()
    {
        var o = new SoundTouchProcessor().Process(TestSignals.Sine(440, 0.5, 4), 1.25, 0);
        Assert.InRange(DominantHz(o, 44100), 435, 445);
    }

    [Theory]
    [InlineData(1.25, 0)]
    [InlineData(0.8, 0)]
    [InlineData(1.0, 3)]
    [InlineData(1.1, -2)]
    public void Process_OutputIsAlignedToInputTimeZero(double ratio, int semitones)
    {
        var input = TestSignals.ClickTrack(120, 4, 0.1, 6);
        var o = new SoundTouchProcessor().Process(input, ratio, semitones);
        Assert.Equal((int)Math.Round(input.Length / ratio), o.Length);
        var clicks = TestSignals.ClickTimes(120, 4, 0.1, 5.5);
        AssertClicksAligned(input, clicks, o, clicks.Select(t => t / ratio).ToArray());
    }

    [Fact]
    public void Process_IdenticalChannelsStayIdentical()
    {
        var mono = TestSignals.ClickTrack(120, 4, 0.1, 3, channels: 1).Channels[0];
        var o = new SoundTouchProcessor().Process(new AudioClip(new[] { mono, (float[])mono.Clone() }, 44100), 1.07, 2);
        Assert.Equal(2, o.ChannelCount);
        Assert.Equal(o.Channels[0], o.Channels[1]);
    }

    [Fact]
    public void Process_KeepsSampleRateAndChannelCount()
    {
        var mono = TestSignals.ClickTrack(120, 4, 0.1, 2, sampleRate: 48000, channels: 1);
        var o = new SoundTouchProcessor().Process(mono, 1.25, 0);
        Assert.Equal(48000, o.SampleRate);
        Assert.Equal(1, o.ChannelCount);
        Assert.Equal((int)Math.Round(mono.Length / 1.25), o.Length);
    }
}
