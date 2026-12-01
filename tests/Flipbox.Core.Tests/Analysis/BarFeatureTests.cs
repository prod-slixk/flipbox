using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class BarFeatureTests
{
    static float[] SilenceThenSine() => TestSignals.Concat(TestSignals.Silence(8), TestSignals.Sine(220, 0.5, 8)).MixToMono();

    [Fact]
    public void Extract_SilenceThenSine()
    {
        var mono = SilenceThenSine(); var env = OnsetEnvelope.Compute(mono, 44100);
        var f = BarFeatureExtractor.Extract(mono, 44100, env, new BeatGrid(120, 4, 0), 8);
        Assert.Equal(8, f.Count);
        Assert.True(f[0].RmsDb < -90); Assert.InRange(f[5].RmsDb, -9.25, -8.8);
        Assert.Equal(9, Array.IndexOf(f[5].Chroma, f[5].Chroma.Max()));
        Assert.Equal(6, f[5].Bar);
        Assert.InRange(f[5].CentroidHz, 200, 240);
        Assert.Equal(24, f[5].BandsLog.Length);
    }

    [Fact]
    public void Extract_SilentAndShortBars_AreAllFinite()
    {
        var mono = SilenceThenSine(); var env = OnsetEnvelope.Compute(mono, 44100);
        // 2400 bpm gives 0.1 s bars (4410 samples), shorter than one 8192-point frame.
        var shortGrid = new BeatGrid(2400, 4, 0);
        foreach (var grid in new[] { new BeatGrid(120, 4, 0), shortGrid })
            foreach (var b in BarFeatureExtractor.Extract(mono, 44100, env, grid, 6))
            {
                Assert.True(double.IsFinite(b.RmsDb) && double.IsFinite(b.OnsetDensity) && double.IsFinite(b.PeakToMean)
                    && double.IsFinite(b.CentroidHz), $"bar {b.Bar}");
                Assert.All(b.Chroma, v => Assert.True(double.IsFinite(v)));
                Assert.All(b.BandsLog, v => Assert.True(double.IsFinite(v)));
            }
        var silent = BarFeatureExtractor.Extract(mono, 44100, env, new BeatGrid(120, 4, 0), 1)[0];
        Assert.Equal(0, silent.CentroidHz); Assert.All(silent.Chroma, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Extract_CountsABarsOwnDownbeatHit()
    {
        var clip = TestSignals.ClickTrack(120, 4, 0.5, 20); var mono = clip.MixToMono();
        var env = OnsetEnvelope.Compute(mono, 44100);
        var grid = new BeatGrid(120, 4, 0.5);
        var f = BarFeatureExtractor.Extract(mono, 44100, env, grid, 8);
        Assert.All(f.Skip(1), b => Assert.True(b.PeakToMean > 2, $"bar {b.Bar} p/m {b.PeakToMean}"));
        Assert.All(f, b => Assert.True(b.OnsetDensity > 0));
    }

    [Fact]
    public void Extract_InParallel_IsBitIdenticalToSerial()
    {
        var mono = TestSignals.Concat(TestSignals.ClickTrack(95, 3, 0.37, 12), TestSignals.Sine(220, 0.5, 8)).MixToMono();
        var env = OnsetEnvelope.Compute(mono, 44100);
        var grid = new BeatGrid(95, 3, 0.37);
        int bars = grid.BarCount(mono.Length / 44100.0);
        var serial = BarFeatureExtractor.Extract(mono, 44100, env, grid, bars, parallel: false);
        var parallel = BarFeatureExtractor.Extract(mono, 44100, env, grid, bars);
        Assert.Equal(bars, parallel.Count);
        for (int i = 0; i < bars; i++)
        {
            var (a, b) = (serial[i], parallel[i]);
            Assert.Equal((a.Bar, a.RmsDb, a.OnsetDensity, a.PeakToMean, a.CentroidHz), (b.Bar, b.RmsDb, b.OnsetDensity, b.PeakToMean, b.CentroidHz));
            Assert.Equal(a.Chroma, b.Chroma);
            Assert.Equal(a.BandsLog, b.BandsLog);
        }
    }
}
