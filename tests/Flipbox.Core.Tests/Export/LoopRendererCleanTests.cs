using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class LoopRendererCleanTests
{
    /// <summary>Seeded uniform noise with peaks up to 1.2.</summary>
    internal static AudioClip HotNoise(double seconds, int sampleRate = 44100, int channels = 2, int seed = 7)
    {
        var rng = new Random(seed);
        int n = (int)(seconds * sampleRate);
        var data = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            data[c] = new float[n];
            for (int i = 0; i < n; i++) data[c][i] = (float)((rng.NextDouble() * 2 - 1) * 1.2);
            data[c][n / 3 + c] = 1.2f;
        }
        return new AudioClip(data, sampleRate);
    }

    private static LoopRequest Req() => new(new BeatGrid(109.5, 3, 0.028), 5, 8, 146, false, 0);

    [Fact]
    public void Clean_ExactLengthGainAndBitIdentity()
    {
        var src = HotNoise(50);
        var req = Req();
        var r = LoopRenderer.Render(src, req, null);
        Assert.Equal(579945, r.Audio.Length);
        Assert.Equal(662, r.CrossfadeSamples);
        Assert.Equal(8, r.FlBars);
        Assert.Equal(146, r.CleanBpm);
        Assert.Equal(req.Grid.BeatSec, r.OutputBeatSec);
        Assert.True(r.Gain < 1);
        Assert.True(r.Audio.Channels.SelectMany(c => c).Max(Math.Abs) <= 0.891251f);
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        for (int c = 0; c < 2; c++)
            for (int i = r.CrossfadeSamples; i < r.Audio.Length; i += 997)
                Assert.Equal(src.Channels[c][s + i] * (float)r.Gain, r.Audio.Channels[c][i], 6);
    }

    [Fact]
    public void Clean_PeakLandsAtCeiling()
    {
        var r = LoopRenderer.Render(HotNoise(50), Req(), null);
        Assert.True(r.Gain < 1);
        Assert.Equal(Math.Pow(10, -1 / 20.0), r.Audio.Channels.SelectMany(c => c).Max(Math.Abs), 1e-5);
    }

    [Fact]
    public void Clean_SeamCrossfadeIsEqualPower()
    {
        var src = HotNoise(50);
        var req = Req();
        var r = LoopRenderer.Render(src, req, null);
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        int e = s + r.Audio.Length, xf = r.CrossfadeSamples;
        float g = (float)r.Gain;
        for (int c = 0; c < 2; c++)
        {
            Assert.Equal(src.Channels[c][e] * g, r.Audio.Channels[c][0], 6);
            foreach (int i in new[] { 1, 100, xf / 2, xf - 1 })
            {
                double t = (double)i / xf;
                double expected = g * (src.Channels[c][s + i] * Math.Sin(t * Math.PI / 2)
                                       + src.Channels[c][e + i] * Math.Cos(t * Math.PI / 2));
                Assert.Equal(expected, r.Audio.Channels[c][i], 6);
            }
        }
    }

    /// <summary>Final review fix: with (almost) nothing after the loop end there is no seam crossfade, so the wrap
    /// jumped straight from the last sample to the first and clicked. A ~2 ms fade-out at the end and fade-in at the
    /// start replace it; the rest is the plain cut.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(50)] // about 1.1 ms of tail: too short to crossfade
    public void Clean_SourceEndsAtLoopEnd_FadesTheEdges(int tail)
    {
        var req = Req();
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        var src = HotNoise(50).Slice(0, s + 579945 + tail);
        var r = LoopRenderer.Render(src, req, null);
        Assert.Equal(0, r.CrossfadeSamples);
        Assert.Equal(579945, r.Audio.Length);
        int edge = (int)Math.Round(0.002 * 44100);
        float g = (float)r.Gain;
        for (int c = 0; c < 2; c++)
        {
            var o = r.Audio.Channels[c];
            Assert.Equal(0f, o[0]);
            Assert.Equal(0f, o[^1]);
            for (int i = 1; i < edge; i++)
            {
                Assert.True(Math.Abs(o[i]) <= Math.Abs(src.Channels[c][s + i] * g) + 1e-6);
                Assert.True(Math.Abs(o[^(i + 1)]) <= Math.Abs(src.Channels[c][s + 579945 - 1 - i] * g) + 1e-6);
            }
            for (int i = edge; i < o.Length - edge; i += 997)
                Assert.Equal(src.Channels[c][s + i] * g, o[i], 6);
            Assert.Equal(src.Channels[c][s + edge] * g, o[edge], 6);
            Assert.Equal(src.Channels[c][s + 579945 - 1 - edge] * g, o[^(edge + 1)], 6);
        }
    }

    [Fact]
    public void Clean_RawIsUnprocessedRegion()
    {
        var src = HotNoise(50);
        var r = LoopRenderer.Render(src, Req(), null);
        int s = (int)Math.Round(Req().Grid.BarStartSec(5) * 44100);
        Assert.Equal(r.Audio.Length, r.Raw.Length);
        Assert.Equal(2, r.Raw.ChannelCount);
        for (int c = 0; c < 2; c++)
            Assert.True(src.Channels[c].AsSpan(s, r.Raw.Length).SequenceEqual(r.Raw.Channels[c]));
    }

    [Fact]
    public void Clean_WrapIsContinuous()
    {
        var r = LoopRenderer.Render(HotNoise(50), Req(), null);
        foreach (var ch in r.Audio.Channels)
        {
            var diffs = new double[ch.Length - 1];
            for (int i = 1; i < ch.Length; i++) diffs[i - 1] = Math.Abs(ch[i] - ch[i - 1]);
            Array.Sort(diffs);
            double p99 = diffs[(int)(diffs.Length * 0.99)];
            Assert.True(Math.Abs(ch[0] - ch[^1]) <= p99);
        }
    }

    [Fact]
    public void Clean_QuietSourceIsNeverBoosted()
    {
        var hot = HotNoise(50);
        var quiet = new AudioClip(hot.Channels.Select(c => c.Select(v => v / 2.4f).ToArray()).ToArray(), 44100);
        Assert.True(quiet.Channels.SelectMany(c => c).Max(Math.Abs) <= 0.5001f);
        var r = LoopRenderer.Render(quiet, Req(), null);
        Assert.Equal(1.0, r.Gain);
    }

    [Fact]
    public void Clean_AtSongEnd_ShrinksCrossfade()
    {
        var req = Req();
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        var trimmed = HotNoise(50).Slice(0, s + 579945 + 100);
        var r = LoopRenderer.Render(trimmed, req, null);
        Assert.Equal(100, r.CrossfadeSamples);
        Assert.Equal(579945, r.Audio.Length);
    }

    [Fact]
    public void Clean_LoopEndPastFile_Throws()
    {
        var req = Req();
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        var src = HotNoise(50).Slice(0, s + 579945 - 1);
        Assert.Throws<ArgumentException>(() => LoopRenderer.Render(src, req, null));
    }

    [Fact]
    public void FitsSource_MatchesWhatRenderAccepts()
    {
        var req = Req();
        int s = (int)Math.Round(req.Grid.BarStartSec(5) * 44100);
        Assert.True(LoopRenderer.FitsSource(req, s + 579945, 44100));
        Assert.False(LoopRenderer.FitsSource(req, s + 579945 - 1, 44100));
        // Snapped down (exact 146.04 shown as 146): the cut is longer than the 8 song bars it starts from.
        var grid = new BeatGrid(109.53, 3, 0.028);
        int start = (int)Math.Round(grid.BarStartSec(5) * 48000), songBars = (int)Math.Round(8 * grid.BarSec * 48000);
        Assert.False(LoopRenderer.FitsSource(new LoopRequest(grid, 5, 8, 146, false, 0), start + songBars, 48000));
        Assert.True(LoopRenderer.FitsSource(new LoopRequest(grid, 5, 8, 146, false, 0), start + 631233, 48000));
    }

    [Fact]
    public void Clean_MonoSource_ExportsIdenticalStereo()
    {
        var r = LoopRenderer.Render(HotNoise(50, channels: 1), Req(), null);
        Assert.Equal(2, r.Audio.ChannelCount);
        Assert.Equal(r.Audio.Channels[0], r.Audio.Channels[1]);
    }

    [Fact]
    public void Clean_48k_LengthUsesSourceRate()
    {
        var r = LoopRenderer.Render(HotNoise(50, 48000), Req(), null);
        Assert.Equal(48000, r.Audio.SampleRate);
        Assert.Equal((int)Math.Round(8 * 240 / 146.0 * 48000), r.Audio.Length);
        Assert.Equal(631233, r.Audio.Length);
    }

    [Fact]
    public void Clean_SnappedTempo_CutsExactFlBarsAt146_BitIdentical()
    {
        // Sir Alonne-like: clean = 4/3 x 109.494 = 145.992, snapped to 146. The cut is 8 FL bars at 146.
        var grid = new BeatGrid(109.494, 3, 0.028);
        var src = HotNoise(50, 48000);
        var req = new LoopRequest(grid, 5, 8, 146, false, 0);
        var r = LoopRenderer.Render(src, req, null);
        Assert.Equal((int)Math.Round(8 * 240 / 146.0 * 48000), r.Audio.Length);
        Assert.Equal(631233, r.Audio.Length);
        Assert.Equal(8, r.FlBars);
        Assert.Equal(146, r.CleanBpm);
        Assert.Equal(grid.BeatSec, r.OutputBeatSec);
        Assert.True(r.Audio.Channels.SelectMany(c => c).Max(Math.Abs) <= 0.891251f);
        int s = (int)Math.Round(grid.BarStartSec(5) * 48000);
        for (int c = 0; c < 2; c++)
            for (int i = r.CrossfadeSamples; i < r.Audio.Length; i++)
                Assert.Equal(src.Channels[c][s + i] * (float)r.Gain, r.Audio.Channels[c][i]);
    }

    [Fact]
    public void Clean_NonWholeFlBars_Throws() =>
        Assert.Throws<ArgumentException>(() => LoopRenderer.Render(HotNoise(50),
            new LoopRequest(new BeatGrid(109.5, 3, 0), 5, 3, 73, false, 0), null));

    [Theory]
    [InlineData(0, 8)]
    [InlineData(5, 0)]
    public void Clean_InvalidBars_Throw(int startBar, int songBars) =>
        Assert.Throws<ArgumentException>(() => LoopRenderer.Render(HotNoise(50),
            new LoopRequest(new BeatGrid(109.5, 3, 0.028), startBar, songBars, 146, false, 0), null));

    [Fact]
    public void StretchOrPitch_NotSupportedYet()
    {
        var g = new BeatGrid(109.5, 3, 0.028);
        Assert.Throws<NotSupportedException>(() => LoopRenderer.Render(HotNoise(50), new LoopRequest(g, 5, 8, 146, true, 0), null));
        Assert.Throws<NotSupportedException>(() => LoopRenderer.Render(HotNoise(50), new LoopRequest(g, 5, 8, 146, false, 2), null));
    }

    [Fact]
    public void Gain_PeakNormalize_OneFactorForAllClips()
    {
        var a = new AudioClip(new[] { new[] { 0.5f, -2.0f } }, 44100);
        var b = new AudioClip(new[] { new[] { 1.0f } }, 44100);
        double g = Gain.PeakNormalize(a, b);
        Assert.Equal(Math.Pow(10, -1 / 20.0) / 2.0, g, 9);
        Assert.Equal(1.0, Gain.PeakNormalize(new AudioClip(new[] { new float[10] }, 44100)));
        Assert.Equal(1.0, Gain.PeakNormalize(new AudioClip(new[] { new[] { 0.3f } }, 44100)));
    }
}
