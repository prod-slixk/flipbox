using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class ChopRendererTests
{
    private const int Sr = 44100;

    private static RenderedLoop Loop() => LoopRenderer.Render(TestSignals.ClickTrack(109.5, 3, 0.028, 40),
        new LoopRequest(new BeatGrid(109.5, 3, 0.028), 5, 4, 146, false, 0), null);

    private static RenderedLoop Synthetic(AudioClip raw, double beatSec) =>
        new(raw, raw, 1.0, 0, beatSec, 1, 120, (int)Math.Ceiling(raw.DurationSec / beatSec - 1e-9)); // every partial beat counts

    [Fact]
    public void Beat_TwelveChopsOfOneBeat()
    {
        var c = ChopRenderer.Render(Loop(), 3, ChopMode.Beat);
        Assert.Equal(12, c.Count);
        Assert.All(c, x => Assert.InRange(x.Length, 24164 - 1, 24164 + 1));
        Assert.All(c, x =>
        {
            Assert.Equal(2, x.ChannelCount);
            Assert.Equal(Sr, x.SampleRate);
            Assert.Equal(0f, x.Channels[0][0]);
            Assert.True(Math.Abs(x.Channels[0][^1]) < 1e-4);
        });
    }

    [Fact]
    public void Bar_FourChops() => Assert.Equal(4, ChopRenderer.Render(Loop(), 3, ChopMode.Bar).Count);

    [Fact]
    public void SnappedDownCleanTempo_NoSliverChopPastTheLastSongBeat()
    {
        // 95.04 BPM 4/4 snaps to 95: 16 FL bars at 95 are 817 samples (17 ms) longer than the 64 song beats.
        var grid = new BeatGrid(95.04, 4, 0.028);
        var loop = LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50, 48000),
            new LoopRequest(grid, 1, 16, 95, false, 0), null);
        Assert.Equal((int)Math.Round(16 * 240 / 95.0 * 48000), loop.Audio.Length);
        Assert.Equal(64, loop.SongBeats);

        var beats = ChopRenderer.Render(loop, 4, ChopMode.Beat);
        Assert.Equal(64, beats.Count);
        Assert.Equal(loop.Raw.Length, beats.Sum(c => c.Length)); // the last chop absorbs the extra ms
        var bars = ChopRenderer.Render(loop, 4, ChopMode.Bar);
        Assert.Equal(16, bars.Count);
        Assert.Equal(loop.Raw.Length, bars.Sum(c => c.Length));
    }

    [Fact]
    public void Transient_OneChopPerClick_StartingAtZeroCrossingWithin2ms()
    {
        var loop = Loop();
        var c = ChopRenderer.Render(loop, 3, ChopMode.Transient);
        Assert.Equal(12, c.Count);
        // Chops are consecutive and the last ends at Raw's end, so each start follows from the lengths.
        double beatSamples = loop.OutputBeatSec * Sr;
        int pos = loop.Raw.Length - c.Sum(x => x.Length);
        var offsets = new List<double>();
        for (int k = 0; k < c.Count; k++)
        {
            offsets.Add(pos - k * beatSamples);
            pos += c[k].Length;
        }
        Assert.True(offsets.All(o => o <= 3 && o >= -88 - 3), "start offsets vs click (samples): " + string.Join(", ", offsets.Select(o => o.ToString("F1"))));
    }

    [Fact]
    public void SharedGain_KeepsRelativeLevels()
    {
        var c = ChopRenderer.Render(Loop(), 3, ChopMode.Beat);
        float Peak(AudioClip x) => x.Channels.SelectMany(ch => ch).Max(Math.Abs);
        double down = new[] { 0, 3, 6, 9 }.Average(i => Peak(c[i]));
        double other = Enumerable.Range(0, 12).Where(i => i % 3 != 0).Average(i => Peak(c[i]));
        Assert.InRange(down / other, 0.9 / 0.35 * 0.9, 0.9 / 0.35 * 1.1);
        Assert.True(c.Max(Peak) <= 0.891251 + 1e-6);
    }

    [Fact]
    public void LastChopShorterThan10ms_IsDropped()
    {
        // 3 beats of 0.5 s plus 5 ms tail.
        var raw = TestSignals.Sine(220, 0.5, 1.505);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Beat);
        Assert.Equal(3, c.Count);
    }

    [Fact]
    public void ShortChop_ScalesFadesToFit()
    {
        // 0.5 s beats plus a 12 ms tail: the short last chop is kept and its fades fit.
        var raw = TestSignals.Sine(220, 0.5, 0.512);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Beat);
        Assert.Equal(2, c.Count);
        var tail = c[1];
        Assert.Equal(0f, tail.Channels[0][0]);
        Assert.Equal(0f, tail.Channels[0][^1]);
    }

    [Fact]
    public void Fades_AreLinearOnSine()
    {
        var raw = TestSignals.Sine(100, 0.5, 1.0);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Beat);
        var x = c[0];
        // After the 2 ms fade-in (88 samples) and before the 5 ms fade-out (220), samples equal gain * source.
        double gain = 0.891251 / 0.5;
        gain = Math.Min(1.0, gain);
        int mid = 5000;
        Assert.Equal(raw.Channels[0][mid] * (float)gain, x.Channels[0][mid], 1e-5f);
        Assert.True(Math.Abs(x.Channels[0][43]) <= Math.Abs(raw.Channels[0][43]) * 0.55 * gain + 1e-6);
    }

    [Fact]
    public void Transient_CutsAtZeroCrossingJustBeforeOnset()
    {
        // Silence with two decaying 500 Hz bursts that start abruptly at 0.5 s and 1.0 s.
        int n = 2 * Sr;
        var data = new float[n];
        foreach (double t0 in new[] { 0.5, 1.0 })
        {
            int s0 = (int)(t0 * Sr);
            for (int i = 0; i < 0.3 * Sr; i++)
                data[s0 + i] = (float)(0.8 * Math.Exp(-i / (0.03 * Sr)) * Math.Sin(2 * Math.PI * 500 * i / Sr + 0.7));
        }
        var raw = new AudioClip(new[] { data, (float[])data.Clone() }, Sr);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Transient);
        Assert.Equal(3, c.Count); // the leading silence is chop 0: the first chop always starts at sample 0
        Assert.Equal(0, n - c.Sum(x => x.Length));
        int pos = c[0].Length;
        Assert.InRange(pos, 22050 - 3 * 44, 22050);
        pos += c[1].Length;
        Assert.InRange(pos, 44100 - 3 * 44, 44100);
        Assert.All(c, x => Assert.Equal(0f, x.Channels[0][0]));
    }

    private static AudioClip BedWithBursts(double bedAmp, double[] burstSec, double durationSec)
    {
        int n = (int)(durationSec * Sr);
        var data = new float[n];
        for (int i = 0; i < n; i++) data[i] = (float)(bedAmp * Math.Sin(2 * Math.PI * 100 * i / Sr));
        foreach (double t0 in burstSec)
        {
            int s0 = (int)(t0 * Sr);
            for (int i = 0; i < 0.2 * Sr && s0 + i < n; i++)
                data[s0 + i] += (float)(0.8 * Math.Exp(-i / (0.03 * Sr)) * Math.Sin(2 * Math.PI * 500 * i / Sr + 0.7));
        }
        return new AudioClip(new[] { data, (float[])data.Clone() }, Sr);
    }

    private static void AssertStartsNear(IReadOnlyList<AudioClip> chops, int total, double[] clickSec, int firstChopIndex)
    {
        int pos = total - chops.Sum(x => x.Length);
        Assert.Equal(0, pos);
        for (int k = 0; k < firstChopIndex; k++) pos += chops[k].Length;
        foreach (double t in clickSec)
        {
            int click = (int)(t * Sr);
            Assert.InRange(pos, click - 88, click + 3);
            pos += chops[firstChopIndex++].Length;
        }
    }

    [Fact]
    public void Transient_SustainedBed_DoesNotPullCutsEarly()
    {
        var clicks = new[] { 0.5, 1.0, 1.5 };
        var raw = BedWithBursts(0.3, clicks, 2.0);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Transient);
        Assert.Equal(4, c.Count);
        AssertStartsNear(c, raw.Length, clicks, 1);
    }

    [Fact]
    public void Transient_ToneFromSampleZero_StillFindsOnsetsInFirstHalfSecond()
    {
        var clicks = new[] { 0.15, 0.3, 0.45, 1.0 };
        var raw = BedWithBursts(0.3, clicks, 1.5);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Transient);
        Assert.Equal(5, c.Count);
        AssertStartsNear(c, raw.Length, clicks, 1);
    }

    [Fact]
    public void Assemble_DropsFinalChopUnder10ms_ForAnyCutList()
    {
        // Cut list as transient mode would produce it, with the last onset 5 ms (220 samples) before the end.
        var raw = TestSignals.Sine(220, 0.5, 1.0);
        var c = ChopRenderer.Assemble(raw, new[] { 0, 20000, raw.Length - 220 });
        Assert.Equal(2, c.Count);
        Assert.Equal(20000, c[0].Length);
        Assert.Equal(raw.Length - 220 - 20000, c[1].Length);
    }

    [Fact]
    public void Transient_HitWithinFirst10ms_IsAbsorbedByFirstChop()
    {
        var raw = BedWithBursts(0.0, new[] { 0.003, 0.5 }, 1.0);
        var c = ChopRenderer.Render(Synthetic(raw, 0.5), 4, ChopMode.Transient);
        Assert.Equal(2, c.Count);
        Assert.All(c, x => Assert.True(x.Length >= (int)Math.Ceiling(0.010 * Sr)));
        // the first chop contains the burst (it starts at or before 3 ms and carries its energy)
        Assert.True(c[0].Channels[0].Max(Math.Abs) > 0.3f);
        Assert.True(raw.Length - c.Sum(x => x.Length) <= (int)(0.003 * Sr));
    }
}
