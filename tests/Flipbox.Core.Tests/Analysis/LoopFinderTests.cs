using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class LoopFinderTests
{
    private static BarFeature Bar(int bar, double db, double density, double[] chroma, double? bands = null) =>
        new(bar, db, density, 3.0, 1000, chroma, Enumerable.Repeat(bands ?? db / 10, 24).ToArray());

    private static double[] Chroma(int k)
    {
        var c = new double[12];
        c[k % 12] = 1;
        return c;
    }

    private static (List<BarFeature> f, bool[] steady) Song()
    {
        var f = new List<BarFeature>();
        for (int b = 1; b <= 40; b++)
            f.Add(b <= 20 ? Bar(b, -10, 1.0, Chroma(b % 4)) : Bar(b, -25, 0.2, Chroma(b % 4)));
        var steady = Enumerable.Repeat(true, 40).ToArray();
        for (int i = 0; i < 4; i++) steady[i] = false;
        return (f, steady);
    }

    private static void AssertNoOverlapPerLabel(IReadOnlyList<LoopSuggestion> s)
    {
        foreach (var g in s.GroupBy(x => x.Label))
        {
            var l = g.ToList();
            for (int i = 0; i < l.Count; i++)
                for (int j = i + 1; j < l.Count; j++)
                    Assert.False(l[i].StartBar < l[j].StartBar + l[j].Bars && l[j].StartBar < l[i].StartBar + l[i].Bars);
        }
    }

    [Fact]
    public void Suggest_PlacesLabelsInTheRightHalves()
    {
        var (f, steady) = Song();
        var s = LoopFinder.Suggest(f, steady);
        Assert.NotEmpty(s.Where(x => x.Label == LoopLabel.DarkCalm));
        Assert.NotEmpty(s.Where(x => x.Label == LoopLabel.FullLoud));
        Assert.All(s.Where(x => x.Label == LoopLabel.DarkCalm), x => Assert.True(x.StartBar >= 21));
        Assert.All(s.Where(x => x.Label == LoopLabel.FullLoud), x => Assert.True(x.StartBar >= 5 && x.StartBar + x.Bars - 1 <= 20));
        Assert.All(s, x => Assert.Contains(x.Bars, new[] { 4, 8 }));
        Assert.All(s, x => Assert.False(x.WeakSeam));
        Assert.All(s, x => Enumerable.Range(x.StartBar, x.Bars).ToList().ForEach(b => Assert.True(steady[b - 1])));
        AssertNoOverlapPerLabel(s);
    }

    [Fact]
    public void Suggest_OrdersByLabel()
    {
        var (f, steady) = Song();
        var labels = LoopFinder.Suggest(f, steady).Select(x => x.Label).ToList();
        Assert.Equal(labels.OrderBy(l => (int)l).ToList(), labels);
    }

    [Fact]
    public void Suggest_PicksEightBarLoopsBeforeFourBarOnes()
    {
        // The calmest bars (29-32) lie inside the quiet half: the best 8-bar calm loop must contain them, not be
        // pushed aside by a 4-bar pick of the same bars.
        var (f, steady) = Song();
        for (int b = 29; b <= 32; b++) f[b - 1] = f[b - 1] with { OnsetDensity = 0.05 };
        var calm = LoopFinder.Suggest(f, steady).Where(x => x.Label == LoopLabel.DarkCalm).ToList();
        Assert.Contains(calm, x => x.Bars == 8 && x.StartBar <= 29 && x.StartBar + x.Bars - 1 >= 32);
        AssertNoOverlapPerLabel(calm);
    }

    [Fact]
    public void Stars_Mapping()
    {
        Assert.Equal(5, LoopFinder.Stars(0.918));
        Assert.Equal(4, LoopFinder.Stars(0.877));
        Assert.Equal(3, LoopFinder.Stars(0.822));
        Assert.Equal(2, LoopFinder.Stars(0.75));
        Assert.Equal(1, LoopFinder.Stars(0.5));
    }

    private static List<BarFeature> RandomBars(int n, int seed)
    {
        var rng = new Random(seed);
        var list = new List<BarFeature>();
        for (int b = 1; b <= n; b++)
        {
            var c = Enumerable.Range(0, 12).Select(_ => rng.NextDouble()).ToArray();
            double norm = Math.Sqrt(c.Sum(v => v * v));
            c = c.Select(v => v / norm).ToArray();
            list.Add(new BarFeature(b, -20 + rng.NextDouble() * 5, rng.NextDouble(), 3, 1000, c,
                Enumerable.Range(0, 24).Select(_ => -3 + rng.NextDouble() * 2).ToArray()));
        }
        return list;
    }

    [Fact]
    public void Suggest_NoGoodSeam_FallsBackToWeakSeams()
    {
        var s = LoopFinder.Suggest(RandomBars(30, seed: 7), Enumerable.Repeat(true, 30).ToArray());
        Assert.InRange(s.Count, 1, 3);
        Assert.All(s, x => Assert.True(x.WeakSeam));
    }

    /// <summary>Final review fix (spec §13: suggestions only from bars that match the song grid): with no steady bar
    /// there is nothing to suggest, not even weak-seam picks.</summary>
    [Fact]
    public void Suggest_AllBarsUnsteady_ReturnsEmpty()
    {
        Assert.Empty(LoopFinder.Suggest(RandomBars(30, seed: 7), new bool[30]));
        var (f, _) = Song();
        Assert.Empty(LoopFinder.Suggest(f, new bool[40]));
    }

    [Fact]
    public void Suggest_Fallback_OnlySteadyBars_NoOverlap()
    {
        // Steady bars 11-30 only; random features give no seam >= 0.8, so this is the fallback.
        var steady = new bool[30];
        for (int b = 11; b <= 30; b++) steady[b - 1] = true;
        var s = LoopFinder.Suggest(RandomBars(30, seed: 7), steady);
        Assert.InRange(s.Count, 1, 3);
        Assert.All(s, x => Assert.All(Enumerable.Range(x.StartBar, x.Bars), b => Assert.True(steady[b - 1])));
        for (int i = 0; i < s.Count; i++)
            for (int j = i + 1; j < s.Count; j++)
                Assert.False(s[i].StartBar < s[j].StartBar + s[j].Bars && s[j].StartBar < s[i].StartBar + s[i].Bars,
                    $"{s[i]} overlaps {s[j]}");
    }

    /// <summary>Every bar of the only steady stretch loops perfectly (seam 1), but scores below average for every
    /// label (quieter than average, yet busier and duller), so no label picks it and the fallback runs. Its picks
    /// have good seams and must not be flagged weak, nor overlap.</summary>
    [Fact]
    public void Suggest_Fallback_GoodSeam_IsNotWeak()
    {
        var f = new List<BarFeature>();
        for (int b = 1; b <= 20; b++)
            f.Add(b <= 10
                ? new BarFeature(b, -5, 0.0, 10, 1000, Chroma(b % 4), Enumerable.Repeat(-0.5, 24).ToArray())
                : new BarFeature(b, -10, 1.0, 1, 3000, Chroma(b % 4), Enumerable.Repeat(-1.0, 24).ToArray()));
        var steady = new bool[20];
        for (int b = 11; b <= 20; b++) steady[b - 1] = true;

        var s = LoopFinder.Suggest(f, steady);

        Assert.NotEmpty(s);
        Assert.All(s, x => Assert.True(x.StartBar >= 11));
        Assert.Contains(s, x => x.Seam >= LoopFinder.MinSeam);
        Assert.All(s, x => Assert.Equal(x.Seam < LoopFinder.MinSeam, x.WeakSeam));
        for (int i = 0; i < s.Count; i++)
            for (int j = i + 1; j < s.Count; j++)
                Assert.False(s[i].StartBar < s[j].StartBar + s[j].Bars && s[j].StartBar < s[i].StartBar + s[i].Bars,
                    $"{s[i]} overlaps {s[j]}");
    }

    [Fact]
    public void Suggest_SilentBarsAreNeverUsed_AndCalmLandsInQuietSection()
    {
        var f = new List<BarFeature>();
        for (int b = 1; b <= 48; b++)
        {
            if (b <= 4 || b > 44) f.Add(new BarFeature(b, -120, 0, 0, 0, new double[12], Enumerable.Repeat(-9.0, 24).ToArray()));
            else if (b <= 24) f.Add(Bar(b, -10, 1.0, Chroma(b % 4)));
            else f.Add(Bar(b, -30, 0.3, Chroma(b % 4)));
        }
        var s = LoopFinder.Suggest(f, Enumerable.Repeat(true, 48).ToArray());
        Assert.NotEmpty(s);
        Assert.All(s, x => Assert.All(Enumerable.Range(x.StartBar, x.Bars), b => Assert.True(f[b - 1].RmsDb >= LoopFinder.SilenceRmsDb)));
        var calm = s.Where(x => x.Label == LoopLabel.DarkCalm).ToList();
        Assert.NotEmpty(calm);
        Assert.All(calm, x => Assert.True(x.StartBar >= 25 && x.StartBar + x.Bars - 1 <= 44));
    }

    [Fact]
    public void Similarity_ZeroChroma_IsZeroCosineNotNaN()
    {
        var a = Bar(1, -10, 1, new double[12]);
        var b = Bar(2, -10, 1, Chroma(0));
        Assert.Equal(0.0, LoopFinder.Similarity(a, b));
        Assert.Equal(0.0, LoopFinder.Similarity(a, a));
    }

    [Fact]
    public void Suggest_ZeroVarianceFeatures_DoNotProduceNaN()
    {
        var f = Enumerable.Range(1, 20).Select(b => Bar(b, -15, 0.5, Chroma(b % 4))).ToList();
        var s = LoopFinder.Suggest(f, Enumerable.Repeat(true, 20).ToArray());
        Assert.NotEmpty(s);
        Assert.All(s, x => Assert.False(double.IsNaN(x.Seam)));
    }

    [Fact]
    public void Suggest_AllSilent_ReturnsEmpty()
    {
        var f = Enumerable.Range(1, 20)
            .Select(b => new BarFeature(b, -120, 0, 0, 0, new double[12], Enumerable.Repeat(-9.0, 24).ToArray())).ToList();
        Assert.Empty(LoopFinder.Suggest(f, Enumerable.Repeat(true, 20).ToArray()));
    }
}
