using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Tests.Analysis;

public class SteadinessTests
{
    static AudioClip TwoTempoSong() => TestSignals.Concat(
        TestSignals.ClickTrack(118, 4, 0.2, 20), TestSignals.ClickTrack(109.5, 3, 0.0, 60));

    [Fact]
    public void Analyze_FlagsTheOffTempoIntro()
    {
        var clip = TwoTempoSong(); var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var a = GridAnalyzer.Analyze(clip, env);
        Assert.InRange(a.Grid.Bpm, 109.45, 109.55); Assert.Equal(3, a.Grid.BeatsPerBar);
        for (int bar = 1; bar <= a.SteadyBars.Length; bar++)
        {
            double t = a.Grid.BarStartSec(bar);
            if (t < 18) Assert.False(a.SteadyBars[bar - 1], $"bar {bar} at {t:0.0}s");
            if (t > 32 && t < 75) Assert.True(a.SteadyBars[bar - 1], $"bar {bar} at {t:0.0}s");
        }
    }

    [Fact]
    public void SteadyBars_OffTempoOpening_IsFlaggedRightFromTheFileStart()
    {
        // 8 s at 117 BPM, then 60 s at 109.5: the opening bars' windows must not be slid onto the steady part.
        var clip = TestSignals.Concat(TestSignals.ClickTrack(117, 4, 0.1, 8), TestSignals.ClickTrack(109.5, 3, 0.0, 60));
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var a = GridAnalyzer.Analyze(clip, env);
        Assert.InRange(a.Grid.Bpm, 109.45, 109.55);
        for (int bar = 1; a.Grid.BarStartSec(bar) < 2; bar++)
            Assert.False(a.SteadyBars[bar - 1], $"bar {bar} at {a.Grid.BarStartSec(bar):0.0}s");
    }

    [Fact]
    public void AnalyzeRegion_FindsTheIntroTempo()
    {
        var clip = TwoTempoSong(); var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var global = GridAnalyzer.Analyze(clip, env).Grid;
        var local = GridAnalyzer.AnalyzeRegion(env, global, 4, 16);
        Assert.InRange(local.Bpm, 117.9, 118.1); Assert.Equal(4, local.BeatsPerBar);
    }

    [Fact]
    public void AnalyzeRegion_SilentRegion_KeepsTheGlobalGrid()
    {
        var clip = TestSignals.Concat(TestSignals.ClickTrack(120, 4, 0.37, 30), TestSignals.Silence(40));
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var global = new BeatGrid(120, 4, 0.37);
        Assert.Equal(global, GridAnalyzer.AnalyzeRegion(env, global, 50, 60));
    }

    [Fact]
    public void SteadyBars_SilentWindowsAreNotSteady()
    {
        var clip = TestSignals.Concat(TestSignals.ClickTrack(120, 4, 0.37, 30), TestSignals.Silence(40));
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        var grid = new BeatGrid(120, 4, 0.37);
        var steady = SteadinessAnalyzer.SteadyBars(env, grid, clip.DurationSec);
        Assert.Equal(grid.BarCount(clip.DurationSec), steady.Length);
        for (int bar = 1; bar <= steady.Length; bar++)
        {
            double t = grid.BarStartSec(bar);
            if (t < 18) Assert.True(steady[bar - 1], $"bar {bar} at {t:0.0}s");
            if (t > 42) Assert.False(steady[bar - 1], $"bar {bar} at {t:0.0}s");
        }
    }

    [Fact]
    public void SteadyBars_GridOffByMoreThanThePhaseLimit_IsNotSteady()
    {
        var clip = TestSignals.ClickTrack(120, 4, 0.37, 40);
        var env = OnsetEnvelope.Compute(clip.MixToMono(), 44100);
        Assert.All(SteadinessAnalyzer.SteadyBars(env, new BeatGrid(120, 4, 0.37), clip.DurationSec), Assert.True);
        Assert.All(SteadinessAnalyzer.SteadyBars(env, new BeatGrid(120, 4, 0.37 + 0.025), clip.DurationSec), Assert.False);
    }
}
