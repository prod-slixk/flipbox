using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class GridAnalyzerTests
{
    [Theory]
    [InlineData(72, 4, 44100)] [InlineData(95, 3, 44100)] [InlineData(140, 4, 44100)] [InlineData(150, 3, 44100)]
    [InlineData(95, 4, 48000)] [InlineData(140, 3, 48000)]
    public void Analyze_ClickTrack_FindsTempoMeterDownbeat(double bpm, int bpb, int sr)
    {
        var clip = TestSignals.ClickTrack(bpm, bpb, 0.37, 60, sr);
        var a = GridAnalyzer.Analyze(clip, OnsetEnvelope.Compute(clip.MixToMono(), sr));
        Assert.InRange(a.Grid.Bpm, bpm - 0.05, bpm + 0.05); Assert.Equal(bpb, a.Grid.BeatsPerBar);
        Assert.InRange(a.Grid.FirstDownbeatSec, 0.365, 0.375); Assert.Equal(Confidence.High, a.Confidence);
        Assert.Equal(a.Grid.BarCount(clip.DurationSec), a.SteadyBars.Length);
        Assert.All(a.SteadyBars, Assert.True);
    }

    [Fact]
    public void Analyze_Silence_IsLowConfidenceAndDoesNotThrow()
    {
        var clip = TestSignals.Silence(5);
        var a = GridAnalyzer.Analyze(clip, OnsetEnvelope.Compute(clip.MixToMono(), 44100));
        Assert.Equal(Confidence.Low, a.Confidence);
        Assert.Equal(new BeatGrid(120, 4, 0), a.Grid);
    }

    [Fact]
    public void Analyze_ClipShorterThan4s_IsLowWithDefaultGrid()
    {
        var clip = TestSignals.ClickTrack(140, 4, 0.37, 3.5);
        var a = GridAnalyzer.Analyze(clip, OnsetEnvelope.Compute(clip.MixToMono(), 44100));
        Assert.Equal(Confidence.Low, a.Confidence);
        Assert.Equal(new BeatGrid(120, 4, 0), a.Grid);
    }

    [Fact]
    public void FineDownbeatSec_BeatlessWindow_KeepsTheApproxDownbeat()
    {
        var clip = TestSignals.Silence(10);
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var approx = new BeatGrid(120, 4, 0.37);
        Assert.Equal(0.37, GridAnalyzer.FineDownbeatSec(env, approx, 0, env.Values.Length), 9);
    }

    /// <summary>
    /// The clip ends 22 ms after its last (weak) click, whose envelope peak lands on the envelope's last frame,
    /// where <see cref="OnsetEnvelope.Interp"/> returns 0. Shifts that put that beat in [n-1, n) must drop it
    /// (as MeterDetector and TempoEstimator do), not count it as a zero: counting it pulled the downbeat 2 ms early.
    /// </summary>
    [Fact]
    public void FineDownbeatSec_BeatInTheLastFrame_IsNotCountedAsZero()
    {
        var clip = TestSignals.ClickTrack(120, 4, 0.368, 9.89);
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        int n = env.Values.Length;
        int start = (int)(n - 4.5 * env.FramesPerSecond * 0.5);
        Assert.InRange(GridAnalyzer.FineDownbeatSec(env, new BeatGrid(120, 4, 0.368), start, n), 0.3675, 0.3685);
    }

    /// <summary>
    /// Beats in 3/4 (downbeats accented) plus off-beat 8ths louder than the weak beats: the off-beats carry the most
    /// flux on average, but only the beats line up with the bar accents. A grid fitted from the best mean-flux
    /// phase alone locked half a beat off (in 4/4, as the even off-beats show no meter).
    /// </summary>
    [Theory]
    [InlineData(109.5, 0.370)] [InlineData(109.5, 0.376)] [InlineData(140, 0.370)] [InlineData(140, 0.374)]
    public void Analyze_StrongOffBeatEighths_LocksToTheBeats(double bpm, double downbeat)
    {
        var clip = TestSignals.ClickTrack(bpm, 3, downbeat, 60);
        var offBeats = TestSignals.ClickTrack(bpm, 1, downbeat + 30 / bpm, 60); // every click at 0.9
        for (int c = 0; c < 2; c++)
            for (int i = 0; i < clip.Length; i++) clip.Channels[c][i] += 0.5f / 0.9f * offBeats.Channels[c][i];
        var a = GridAnalyzer.Analyze(clip, OnsetEnvelope.Compute(clip.MixToMono(), 44100));
        Assert.InRange(a.Grid.Bpm, bpm - 0.05, bpm + 0.05); Assert.Equal(3, a.Grid.BeatsPerBar);
        Assert.InRange(a.Grid.FirstDownbeatSec, downbeat - 0.005, downbeat + 0.005);
    }
}
