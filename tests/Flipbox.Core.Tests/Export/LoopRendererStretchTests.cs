using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class LoopRendererStretchTests
{
    private const int Sr = 44100;
    private static readonly BeatGrid Grid = new(109.5, 3, 0.028);

    /// <summary>Deterministic stand-in: out[i] = in[round(i * ratio)] (pitch ignored), length round(N / ratio).
    /// Records what it was given so the renderer's region, trim and seam can be checked sample-exactly.</summary>
    private sealed class FakeProcessor : ITimePitchProcessor
    {
        public AudioClip? Input;
        public AudioClip? Output;
        public double Ratio;
        public int Semitones;
        public int Calls;

        public AudioClip Process(AudioClip input, double tempoRatio, int semitones)
        {
            Calls++;
            Input = input; Ratio = tempoRatio; Semitones = semitones;
            int n = (int)Math.Round(input.Length / tempoRatio);
            Output = new AudioClip(input.Channels.Select(ch =>
            {
                var o = new float[n];
                for (int i = 0; i < n; i++) o[i] = ch[Math.Min(ch.Length - 1, (int)Math.Round(i * tempoRatio))];
                return o;
            }).ToArray(), input.SampleRate);
            return Output;
        }
    }

    private static int SongStart(int bar) => (int)Math.Round(Grid.BarStartSec(bar) * Sr);
    private static int Pad => (int)Math.Round(Grid.BarSec * Sr);

    [Fact]
    public void Stretched_ClicksLandOnTheNewGrid()
    {
        var src = TestSignals.ClickTrack(109.5, 3, 0.028, 40);
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, 5, 8, 150, true, 0), new SoundTouchProcessor());
        Assert.Equal(564480, r.Audio.Length); // round(8*240/150*44100)
        var ks = Enumerable.Range(1, 23).ToArray();
        SoundTouchTests.AssertClicksAligned(src,
            ks.Select(k => Grid.BarStartSec(5) + k * Grid.BeatSec).ToArray(),
            r.Audio,
            ks.Select(k => k * Grid.BeatSec * (146.0 / 150)).ToArray());
    }

    [Fact]
    public void CleanPlusPitch_KeepsCleanLength()
    {
        var r = LoopRenderer.Render(TestSignals.ClickTrack(109.5, 3, 0.028, 40),
            new LoopRequest(Grid, 5, 8, 146, false, 2), new SoundTouchProcessor());
        Assert.Equal(579945, r.Audio.Length);
        Assert.True(r.Audio.Channels.SelectMany(c => c).Max(Math.Abs) <= 0.891251f);
    }

    [Fact]
    public void CleanPlusPitch_ClicksStayOnTheCleanGrid()
    {
        var src = TestSignals.ClickTrack(109.5, 3, 0.028, 40);
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, 5, 8, 146, false, -3), new SoundTouchProcessor());
        var ks = Enumerable.Range(1, 23).ToArray();
        SoundTouchTests.AssertClicksAligned(src,
            ks.Select(k => Grid.BarStartSec(5) + k * Grid.BeatSec).ToArray(),
            r.Audio,
            ks.Select(k => k * Grid.BeatSec).ToArray());
    }

    [Fact]
    public void Stretched_AtSongEnd_DoesNotThrow()
    {
        var src = TestSignals.ClickTrack(109.5, 3, 0.028, 40);
        int lastStart = Grid.BarCount(src.DurationSec) - 7;
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, lastStart, 8, 150, true, 0), new SoundTouchProcessor());
        Assert.Equal(564480, r.Audio.Length);
        Assert.Equal(564480, r.Raw.Length);
    }

    [Fact]
    public void Stretched_SourceEndsAtLoopEnd_NoCrossfade()
    {
        var src = LoopRendererCleanTests.HotNoise(50).Slice(0, SongStart(5) + 579945);
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, 5, 8, 150, true, 0), new SoundTouchProcessor());
        Assert.Equal(564480, r.Audio.Length);
        Assert.Equal(0, r.CrossfadeSamples);
    }

    [Fact]
    public void Stretched_ProcessesPaddedRegion_TrimsAndCrossfadesFromProcessedTail()
    {
        var src = LoopRendererCleanTests.HotNoise(50);
        var fake = new FakeProcessor();
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, 5, 8, 150, true, 1), fake);

        double ratio = CleanTempoCalculator.PlanStretch(Grid, 150).Ratio;
        Assert.Equal(1, fake.Calls);
        Assert.Equal(ratio, fake.Ratio, 12);
        Assert.Equal(1, fake.Semitones);

        // Region: the song bars plus one song bar each side.
        int regionStart = SongStart(5) - Pad;
        Assert.Equal(579945 + 2 * Pad, fake.Input!.Length);
        for (int c = 0; c < 2; c++)
            Assert.True(src.Channels[c].AsSpan(regionStart, fake.Input.Length).SequenceEqual(fake.Input.Channels[c]));

        // Raw: the processed audio from the (stretched) loop start, exactly the output length.
        int offset = (int)Math.Round(Pad / ratio);
        Assert.Equal(564480, r.Raw.Length);
        for (int c = 0; c < 2; c++)
            Assert.True(fake.Output!.Channels[c].AsSpan(offset, 564480).SequenceEqual(r.Raw.Channels[c]));

        // Seam: same equal-power crossfade, tail taken from the processed audio after the loop end; then gain.
        int xf = r.CrossfadeSamples, end = offset + 564480;
        Assert.Equal(662, xf);
        float g = (float)r.Gain;
        Assert.True(r.Gain < 1);
        for (int c = 0; c < 2; c++)
        {
            var p = fake.Output!.Channels[c];
            Assert.Equal(p[end] * g, r.Audio.Channels[c][0], 6);
            foreach (int i in new[] { 1, xf / 2, xf - 1 })
            {
                double t = (double)i / xf;
                Assert.Equal(g * (p[offset + i] * Math.Sin(t * Math.PI / 2) + p[end + i] * Math.Cos(t * Math.PI / 2)),
                    r.Audio.Channels[c][i], 6);
            }
            for (int j = xf; j < r.Audio.Length; j += 997)
                Assert.Equal(r.Raw.Channels[c][j] * g, r.Audio.Channels[c][j], 6);
        }
        Assert.Equal(Math.Pow(10, -1 / 20.0), r.Audio.Channels.SelectMany(ch => ch).Max(Math.Abs), 1e-5);
    }

    [Fact]
    public void Stretched_ReportsPlan()
    {
        var r = LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50), new LoopRequest(Grid, 5, 8, 150, true, 0),
            new FakeProcessor());
        Assert.Equal(146, r.CleanBpm, 9);
        Assert.Equal(8, r.FlBars);
        Assert.Equal(Grid.BeatSec / (150 / 146.0), r.OutputBeatSec, 9);
    }

    [Fact]
    public void Stretched_FromSnappedBase_RatioUsesExactBase()
    {
        // Clean base 4/3 x 109.494 = 145.992, shown as 146; the stretch lands the content exactly on 150.
        var grid = new BeatGrid(109.494, 3, 0.028);
        var fake = new FakeProcessor();
        var r = LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50, 48000), new LoopRequest(grid, 5, 8, 150, true, 0),
            fake);
        double exact = 4.0 / 3 * 109.494;
        Assert.Equal(150 / exact, fake.Ratio, 9);
        Assert.Equal(146, r.CleanBpm);
        Assert.Equal(8, r.FlBars);
        Assert.Equal((int)Math.Round(8 * 240 / 150.0 * 48000), r.Audio.Length);
        Assert.Equal(grid.BeatSec / (150 / exact), r.OutputBeatSec, 9);
        // The region fed to the processor is the 8 song bars (at the exact base) plus a song bar of padding each side.
        long s = (long)Math.Round(grid.BarStartSec(5) * 48000), pad = (long)Math.Round(grid.BarSec * 48000);
        Assert.Equal((long)Math.Round(8 * 240 / exact * 48000) + 2 * pad, fake.Input!.Length);
        Assert.True(s > pad);
    }

    [Fact]
    public void Stretched_AtSongStart_PaddingClampsToFileStart()
    {
        var src = LoopRendererCleanTests.HotNoise(50);
        var fake = new FakeProcessor();
        var r = LoopRenderer.Render(src, new LoopRequest(Grid, 1, 8, 150, true, 0), fake);
        Assert.Equal(SongStart(1) + 579945 + Pad, fake.Input!.Length);
        Assert.True(src.Channels[0].AsSpan(0, fake.Input.Length).SequenceEqual(fake.Input.Channels[0]));
        int offset = (int)Math.Round(SongStart(1) / fake.Ratio);
        Assert.True(fake.Output!.Channels[0].AsSpan(offset, 564480).SequenceEqual(r.Raw.Channels[0]));
    }

    [Fact]
    public void CleanPlusPitch_UsesRatioOneAndCleanBase()
    {
        var fake = new FakeProcessor();
        var r = LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50), new LoopRequest(Grid, 5, 8, 146, false, -2), fake);
        Assert.Equal(1.0, fake.Ratio);
        Assert.Equal(-2, fake.Semitones);
        Assert.Equal(579945, r.Audio.Length);
        Assert.Equal(146, r.CleanBpm);
        Assert.Equal(Grid.BeatSec, r.OutputBeatSec);
        Assert.Equal(8, r.FlBars);
    }

    [Fact]
    public void Stretched_FlBarsUseCleanBase_NonWholeThrows()
    {
        // Target 75 plans from clean 73 (one song bar = half an FL bar), so 3 song bars are 1.5 FL bars.
        Assert.Throws<ArgumentException>(() => LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50),
            new LoopRequest(Grid, 5, 3, 75, true, 0), new FakeProcessor()));
    }

    [Fact]
    public void Stretched_48k_LengthUsesSourceRate()
    {
        var r = LoopRenderer.Render(LoopRendererCleanTests.HotNoise(50, 48000), new LoopRequest(Grid, 5, 8, 150, true, 0),
            new FakeProcessor());
        Assert.Equal(48000, r.Audio.SampleRate);
        Assert.Equal(614400, r.Audio.Length); // 8*240/150*48000
    }

    [Fact]
    public void Stretched_MonoSource_ExportsIdenticalStereo()
    {
        var r = LoopRenderer.Render(TestSignals.ClickTrack(109.5, 3, 0.028, 40, channels: 1),
            new LoopRequest(Grid, 5, 8, 150, true, 0), new SoundTouchProcessor());
        Assert.Equal(2, r.Audio.ChannelCount);
        Assert.Equal(r.Audio.Channels[0], r.Audio.Channels[1]);
    }

    [Fact]
    public void Stretched_LoopEndPastFile_Throws()
    {
        var src = LoopRendererCleanTests.HotNoise(50).Slice(0, SongStart(5) + 579945 - 1);
        Assert.Throws<ArgumentException>(() =>
            LoopRenderer.Render(src, new LoopRequest(Grid, 5, 8, 150, true, 0), new FakeProcessor()));
    }
}
