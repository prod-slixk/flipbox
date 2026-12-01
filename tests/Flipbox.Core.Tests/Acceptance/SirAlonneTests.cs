using Flipbox.Core.Analysis;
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
        Assert.Contains(s.CleanTempos, t => t.Primary && Math.Abs(t.Bpm - 146) < 0.05);
        for (int b = 1; s.Grid.BarStartSec(b) < 18; b++) Assert.False(s.Analysis.SteadyBars[b - 1]);
        bool Overlaps(LoopSuggestion x, double a, double z) => s.Grid.BarStartSec(x.StartBar) < z && s.Grid.BarStartSec(x.StartBar + x.Bars) > a;
        Assert.Contains(s.Suggestions, x => x.Label == LoopLabel.DarkCalm && Overlaps(x, 78.9, 92.1));
        Assert.Contains(s.Suggestions, x => x.Label == LoopLabel.FullLoud && Overlaps(x, 113.5, 126.6));

        // AWAITING CONTROLLER RULING (Task 14): measured 0.0473 s. The spec's 0.028 s was measured by the prototype
        // without the onset-bias correction (+9.7 ms) on a browser decode that also skipped the MP3's 576-sample
        // LAME encoder delay (+12.0 ms at 48 kHz), which MediaFoundationReader keeps. Checked last so the other
        // acceptance checks still run. Tolerance deliberately not widened.
        Assert.InRange(s.Grid.FirstDownbeatSec, 0.018, 0.038);
    }
}
