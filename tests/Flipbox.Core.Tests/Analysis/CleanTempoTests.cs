using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class CleanTempoTests
{
    [Fact] public void SirAlonne_146PrimaryAnd73() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(109.5, 3, 0), 120, 170);
        Assert.Equal(2, t.Count);
        Assert.Equal(146.0, t[0].Bpm, 2); Assert.True(t[0].Primary); Assert.True(t[0].InRange); Assert.Equal(0, t[0].Exponent);
        Assert.Equal(73.0, t[1].Bpm, 2); Assert.False(t[1].InRange); Assert.Equal(1, t[1].Exponent);
    }
    [Fact] public void Song95_NoneInRange_PrefillsStretchTo170() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(95, 4, 0), 120, 170);
        Assert.Equal(new[] { 190.0, 95.0 }, t.Select(x => Math.Round(x.Bpm, 2)));
        Assert.DoesNotContain(t, x => x.Primary);
        Assert.Equal(170, CleanTempoCalculator.SuggestStretchTarget(t, 120, 170));
    }
    [Fact] public void PlanStretch_PicksNearestCleanBase() {
        var p = CleanTempoCalculator.PlanStretch(new BeatGrid(95, 4, 0), 170);
        Assert.Equal(190, p.CleanBpm, 2); Assert.Equal(-10.53, p.PercentChange, 2); Assert.True(p.Warn);
        var q = CleanTempoCalculator.PlanStretch(new BeatGrid(109.5, 3, 0), 150);
        Assert.Equal(146, q.CleanBpm, 2); Assert.Equal(2.74, q.PercentChange, 2); Assert.False(q.Warn);
    }
    [Fact] public void FlBarsAndFormat() {
        var g = new BeatGrid(109.5, 3, 0);
        Assert.Equal(8, CleanTempoCalculator.FlBars(g, 8, 146), 6); Assert.Equal(4, CleanTempoCalculator.FlBars(g, 8, 73), 6);
        Assert.False(CleanTempoCalculator.IsWholeFlBars(g, 3, 73));
        Assert.Equal("146", CleanTempoCalculator.FormatBpm(145.996)); Assert.Equal("145.99", CleanTempoCalculator.FormatBpm(145.99));
        Assert.Equal("73.33", CleanTempoCalculator.FormatBpm(73.333));
    }
    [Fact] public void FormatBpm_UsesInvariantCulture() {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("73.33", CleanTempoCalculator.FormatBpm(73.333));
        } finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }
    [Fact] public void IsWholeFlBars_RequiresAtLeastOne() {
        var g = new BeatGrid(109.5, 3, 0);
        Assert.True(CleanTempoCalculator.IsWholeFlBars(g, 8, 73));
        Assert.False(CleanTempoCalculator.IsWholeFlBars(g, 1, 73));
    }
    [Fact] public void SuggestStretchTarget_InRangeCleanTempoIsItself() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(109.5, 3, 0), 120, 170);
        Assert.Equal(146.0, CleanTempoCalculator.SuggestStretchTarget(t, 120, 170), 2);
    }
    [Fact] public void SirAlonneLike_PrimarySnapsToWhole146() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(109.494, 3, 0), 120, 170);
        var p = Assert.Single(t, x => x.Primary);
        Assert.Equal(146.0, p.Bpm);
        Assert.Equal(4.0 / 3 * 109.494, p.ExactBpm, 9);
        Assert.Equal("146", CleanTempoCalculator.FormatBpm(p.Bpm));
        var half = Assert.Single(t, x => x.Exponent == 1);
        Assert.Equal(73.0, half.Bpm);
        Assert.Equal(2.0 / 3 * 109.494, half.ExactBpm, 9);
        Assert.Equal(0.05, CleanTempoCalculator.SnapToleranceBpm);
    }
    [Fact] public void CleanTempoMidwayBetweenIntegers_StaysExact() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(151.37, 4, 0), 120, 170);
        var p = Assert.Single(t, x => x.Primary);
        Assert.Equal(151.37, p.ExactBpm, 9);
        Assert.Equal(p.ExactBpm, p.Bpm);
        Assert.Equal("151.37", CleanTempoCalculator.FormatBpm(p.Bpm));
    }
    [Fact] public void Snap_OnlyWithinTolerance() {
        Assert.Equal(146.0, CleanTempoCalculator.Snap(145.96));
        Assert.Equal(146.0, CleanTempoCalculator.Snap(146.04));
        Assert.Equal(145.94, CleanTempoCalculator.Snap(145.94));
        Assert.Equal(146.06, CleanTempoCalculator.Snap(146.06));
    }
    [Fact] public void FlBars_DependOnTheExponent_NotOnSnapping() {
        var g = new BeatGrid(109.494, 3, 0);
        Assert.Equal(8.0, CleanTempoCalculator.FlBars(g, 8, 146));
        Assert.True(CleanTempoCalculator.IsWholeFlBars(g, 8, 146));
        Assert.Equal(4.0, CleanTempoCalculator.FlBars(g, 8, 73));
        Assert.True(CleanTempoCalculator.IsWholeFlBars(g, 8, 73));
        Assert.False(CleanTempoCalculator.IsWholeFlBars(g, 3, 73));
        // The exact (unsnapped) tempo is the same clean tempo.
        Assert.Equal(8.0, CleanTempoCalculator.FlBars(g, 8, 4.0 / 3 * 109.494));
    }
    [Fact] public void NearMissTempo_IsNotTheSnappedCleanTempo() {
        var g = new BeatGrid(109.494, 3, 0);
        Assert.False(CleanTempoCalculator.IsWholeFlBars(g, 8, 145.95));
        Assert.NotEqual(8.0, CleanTempoCalculator.FlBars(g, 8, 145.95));
    }
    [Fact] public void RangeEdge_SnappedTempoIsInRange() {
        // Exact clean tempo 170.04 (4/4 at 170.04) is shown as 170, which is inside 120-170.
        var t = CleanTempoCalculator.Compute(new BeatGrid(170.04, 4, 0), 120, 170);
        var top = Assert.Single(t, x => x.Exponent == 0);
        Assert.Equal(170.04, top.ExactBpm, 9);
        Assert.Equal(170.0, top.Bpm);
        Assert.True(top.InRange);
        Assert.True(top.Primary);
    }
    [Fact] public void PlanStretch_FromSnappedBase_RatioUsesExactBase() {
        var p = CleanTempoCalculator.PlanStretch(new BeatGrid(109.494, 3, 0), 150);
        Assert.Equal(146.0, p.CleanBpm);
        Assert.Equal(4.0 / 3 * 109.494, p.ExactCleanBpm, 9);
        Assert.Equal(150 / (4.0 / 3 * 109.494), p.Ratio, 9);
        Assert.Equal((150 / (4.0 / 3 * 109.494) - 1) * 100, p.PercentChange, 9);
    }
    [Fact] public void SuggestStretchTarget_InRangeSnappedTempoIsItself() {
        var t = CleanTempoCalculator.Compute(new BeatGrid(109.494, 3, 0), 120, 170);
        Assert.Equal(146.0, CleanTempoCalculator.SuggestStretchTarget(t, 120, 170));
    }
}
