using Flipbox.Core.Analysis;
using Flipbox.Core.Dsp;

namespace Flipbox.Core.Tests.Analysis;

public class OnsetEnvelopeTests
{
    [Fact]
    public void Fft_SineAtBin37_PeaksAt37()
    {
        int n = 1024; var re = new float[n]; var im = new float[n];
        for (int i = 0; i < n; i++) re[i] = MathF.Sin(2 * MathF.PI * 37 * i / n);
        Fft.Transform(re, im);
        int arg = Enumerable.Range(1, n / 2 - 1).MaxBy(k => re[k] * re[k] + im[k] * im[k]);
        Assert.Equal(37, arg);
    }

    [Fact]
    public void Envelope_ClickTrack_PeaksWithin2FramesOfEachClick()
    {
        var clip = TestSignals.ClickTrack(120, 4, 0.5, 10);
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        Assert.Equal(44100 / 256.0, env.FramesPerSecond, 6);
        foreach (var t in TestSignals.ClickTimes(120, 4, 0.5, 10))
        {
            int f = (int)Math.Round(env.SecToFrame(t));
            int peak = Enumerable.Range(f - 6, 13).MaxBy(i => env.Values[i]);
            Assert.InRange(peak, f - 2, f + 2);
        }
    }

    [Fact]
    public void FrameMapping_RoundTripsAndInterpIsZeroOutside()
    {
        var env = OnsetEnvelope.Compute(TestSignals.ClickTrack(120, 4, 0.5, 3).MixToMono(), 48000);
        Assert.Equal(48000 / 256.0, env.FramesPerSecond, 6);
        Assert.Equal(1024.0 / 48000, env.FrameCenterSec, 9);
        Assert.Equal(2.0, env.SecToFrame(env.FrameToSec(2.0)), 9);
        Assert.Equal(0f, env.Interp(-1));
        Assert.Equal(0f, env.Interp(env.Values.Length + 5));
        double mid = 10.5;
        Assert.Equal((env.Values[10] + env.Values[11]) / 2, env.Interp(mid), 5);
    }

    [Fact]
    public void Compute_ClipShorterThanOneFrame_ReturnsEmpty() =>
        Assert.Empty(OnsetEnvelope.Compute(new float[100], 44100).Values);

    [Fact]
    public void Compute_ParallelChunks_AreBitIdenticalToOneSerialPass()
    {
        var mono = TestSignals.Concat(TestSignals.ClickTrack(95, 3, 0.37, 20), TestSignals.Sine(330, 0.3, 5)).MixToMono();
        var serial = OnsetEnvelope.Compute(mono, 44100, int.MaxValue).Values;
        Assert.Equal(serial, OnsetEnvelope.Compute(mono, 44100).Values);
        Assert.Equal(serial, OnsetEnvelope.Compute(mono, 44100, 7).Values);
    }

    [Theory]
    [InlineData(2)] [InlineData(4)] [InlineData(1024)] [InlineData(8192)]
    public void RealForward_MatchesTheComplexTransform(int n)
    {
        var rng = new Random(n);
        var x = Enumerable.Range(0, n).Select(_ => (float)(rng.NextDouble() * 2 - 1)).ToArray();
        float[] cre = (float[])x.Clone(), cim = new float[n], rre = (float[])x.Clone(), rim = new float[n];
        Fft.Transform(cre, cim);
        Fft.RealForward(rre, rim);
        double tol = 1e-5 * Math.Sqrt(n) * Math.Log2(n);
        for (int k = 0; k <= n / 2; k++)
        {
            Assert.InRange(rre[k] - cre[k], -tol, tol);
            Assert.InRange(rim[k] - cim[k], -tol, tol);
        }
    }
}
