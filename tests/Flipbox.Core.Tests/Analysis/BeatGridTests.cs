using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class BeatGridTests
{
    [Fact]
    public void BeatGrid_SirAlonneMath()
    {
        var g = new BeatGrid(109.5, 3, 0.028);
        Assert.Equal(1.643836, g.BarSec, 6); Assert.Equal(100.302, g.BarStartSec(62), 3);
        Assert.Equal(114, g.BarCount(188.488)); Assert.Equal(62, g.BarAt(100.31));
        Assert.Equal(0.038, g.Nudged(10).FirstDownbeatSec, 6);
    }

    [Theory]
    [InlineData(109.5, 3, 0.028)] [InlineData(140, 4, 0.37)] [InlineData(95.37, 4, 0.11)]
    public void BarAtAndBarCount_RoundTripExactBarStarts(double bpm, int bpb, double first)
    {
        var g = new BeatGrid(bpm, bpb, first);
        for (int n = 1; n <= 300; n++)
        {
            Assert.Equal(n, g.BarAt(g.BarStartSec(n)));
            Assert.Equal(n, g.BarCount(g.BarStartSec(n + 1)));
        }
    }

    [Fact]
    public void Nudged_BeforeZero_FoldsToEarliestDownbeatAtOrAfterZero()
    {
        var g = new BeatGrid(120, 4, 0.005).Nudged(-10);
        Assert.Equal(2.0 - 0.005, g.FirstDownbeatSec, 9);
    }

    [Fact]
    public void WithBpmAndWithMeter_ChangeOnlyThatFieldAndKeepTheDownbeatInFirstBar()
    {
        var g = new BeatGrid(100, 4, 0.5);
        Assert.Equal(new BeatGrid(120, 4, 0.5), g.WithBpm(120));
        Assert.Equal(new BeatGrid(100, 3, 0.5), g.WithMeter(3));
        // 3/4 at 100 BPM: bar = 1.8 s, so a downbeat at 2.0 s folds back to 0.2 s.
        Assert.Equal(0.2, new BeatGrid(100, 4, 2.0).WithMeter(3).FirstDownbeatSec, 9);
    }
}
