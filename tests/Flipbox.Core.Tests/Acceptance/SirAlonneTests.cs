using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;

namespace Flipbox.Core.Tests.Acceptance;

/// <summary>The spec's acceptance check on the user's reference song (read from FLIPBOX_REF_SIR_ALONNE; skipped when unset).</summary>
public class SirAlonneTests
{
    [SkippableFact]
    public void SirAlonne_MeetsSpecAcceptance()
    {
        Skip.If(RefSong.Path is null, "FLIPBOX_REF_SIR_ALONNE not set");
        var s = SongSession.Open(RefSong.Path!, 120, 170);
        Assert.InRange(s.Grid.Bpm, 109.45, 109.55); Assert.Equal(3, s.Grid.BeatsPerBar);
        // The spec's 0.028 s came from the prototype: no onset-bias correction, and a browser decode that skips the
        // MP3's 576-sample LAME encoder delay, which Media Foundation keeps. The same physical downbeat in our
        // timeline is 0.028 + OnsetBiasSec + 576/48000 = 0.0497 s; the spec's +-10 ms tolerance is kept.
        double expected = 0.028 + GridAnalyzer.OnsetBiasSec + 576.0 / 48000;
        Assert.InRange(s.Grid.FirstDownbeatSec, expected - 0.010, expected + 0.010);
        Assert.Equal(146.0, Assert.Single(s.CleanTempos, t => t.Primary).Bpm); // snapped to a whole BPM (Task 18)
        for (int b = 1; s.Grid.BarStartSec(b) < 18; b++) Assert.False(s.Analysis.SteadyBars[b - 1]);
        bool Overlaps(LoopSuggestion x, double a, double z) => s.Grid.BarStartSec(x.StartBar) < z && s.Grid.BarStartSec(x.StartBar + x.Bars) > a;
        Assert.Contains(s.Suggestions, x => x.Label == LoopLabel.DarkCalm && Overlaps(x, 78.9, 92.1));
        Assert.Contains(s.Suggestions, x => x.Label == LoopLabel.FullLoud && Overlaps(x, 113.5, 126.6));
    }

    /// <summary>
    /// The same audio delayed by 0-12 ms (12 ms covers the decoders' priming differences; Mp3FileReader is 11 ms
    /// behind Media Foundation) must give the same grid, moved by the delay. At 11 ms it once locked half a beat off.
    /// The bar lines are compared mid-song (+-3 ms), where the grid is fitted: the downbeat at 0 s sits ~94 s of
    /// music away, so the +-0.006 BPM the tempo fit varies by between delays moves it by up to ~6 ms; it is held
    /// to the spec's +-10 ms downbeat tolerance.
    /// </summary>
    [SkippableFact]
    public void SirAlonne_SmallDelays_KeepTheSameGrid()
    {
        Skip.If(RefSong.Path is null, "FLIPBOX_REF_SIR_ALONNE not set");
        var clip = AudioLoader.Load(RefSong.Path!);
        var g0 = GridAnalyzer.Analyze(clip, OnsetEnvelope.Compute(clip.MixToMono(), clip.SampleRate)).Grid;
        double Wrap(double d, BeatGrid g) => d - Math.Round(d / g.BarSec) * g.BarSec; // modulo one bar
        var failures = new List<string>();
        for (int ms = 0; ms <= 12; ms++)
        {
            int shift = ms * clip.SampleRate / 1000;
            double shiftSec = (double)shift / clip.SampleRate;
            var delayed = new AudioClip(clip.Channels.Select(c =>
            {
                var o = new float[c.Length + shift];
                c.CopyTo(o, shift);
                return o;
            }).ToArray(), clip.SampleRate);
            var g = GridAnalyzer.Analyze(delayed, OnsetEnvelope.Compute(delayed.MixToMono(), delayed.SampleRate)).Grid;
            double mid = g0.BarStartSec(g0.BarAt(clip.DurationSec / 2)) + shiftSec;
            double midOff = Wrap(g.BarStartSec(g.BarAt(mid)) - mid, g);
            double startOff = Wrap(g.FirstDownbeatSec - (g0.FirstDownbeatSec + shiftSec), g);
            if (g.Bpm < 109.45 || g.Bpm > 109.55 || g.BeatsPerBar != 3 || Math.Abs(midOff) > 0.003 || Math.Abs(startOff) > 0.010)
                failures.Add($"{ms} ms: {g.Bpm:0.0000} BPM {g.BeatsPerBar}/4, bar line mid-song {midOff * 1000:+0.0;-0.0} ms, " +
                             $"downbeat {startOff * 1000:+0.0;-0.0} ms");
        }
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }
}
