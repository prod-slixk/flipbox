using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;

namespace Flipbox.Core.Tests.Session;

public class SongSessionTests
{
    /// <summary>Writes <paramref name="clip"/> to a temp WAV, opens it and deletes the file (the session keeps the audio in memory).</summary>
    static SongSession OpenClip(AudioClip clip, double trapMin = 120, double trapMax = 170,
        IProgress<string>? progress = null, string name = "")
    {
        var p = Path.Combine(Path.GetTempPath(), name + Guid.NewGuid() + ".wav");
        try
        {
            WavWriter.Write24(p, clip);
            return SongSession.Open(p, trapMin, trapMax, progress);
        }
        finally { File.Delete(p); }
    }

    /// <summary>Collects reports synchronously (<see cref="Progress{T}"/> would post them to the thread pool).</summary>
    sealed class ListProgress : IProgress<string>
    {
        public List<string> Items { get; } = new();
        public void Report(string value) => Items.Add(value);
    }

    [Fact]
    public void SetGrid_DoublingTempoDoublesBarCount()
    {
        var s = OpenClip(TestSignals.ClickTrack(95, 4, 0.37, 60));
        int bars = s.Features.Count; s.SetGrid(s.Grid.WithBpm(s.Grid.Bpm * 2));
        Assert.InRange(s.Features.Count, bars * 2 - 1, bars * 2 + 1);
    }

    [Fact]
    public void Open_ClickTrack_FillsEveryResult()
    {
        var progress = new ListProgress();
        var s = OpenClip(TestSignals.ClickTrack(95, 3, 0.37, 60), 120, 170, progress, "My Song - ");

        Assert.StartsWith("My Song - ", s.SongName);
        Assert.DoesNotContain(".wav", s.SongName);
        Assert.Equal(44100, s.Clip.SampleRate);
        Assert.Equal(s.Grid, s.Analysis.Grid);
        Assert.InRange(s.Grid.Bpm, 94.95, 95.05); Assert.Equal(3, s.Grid.BeatsPerBar);
        int bars = s.Grid.BarCount(s.Clip.DurationSec);
        Assert.Equal(bars, s.Features.Count);
        Assert.Equal(bars, s.Analysis.SteadyBars.Length);
        Assert.Equal(CleanTempoCalculator.Compute(s.Grid, 120, 170), s.CleanTempos);
        Assert.Equal(LoopFinder.Suggest(s.Features, s.Analysis.SteadyBars), s.Suggestions);
        Assert.Equal(s.KeyFor(1, s.Features.Count), s.SongKey);
        Assert.NotEmpty(progress.Items);
    }

    [Fact]
    public void SetGrid_RecomputesSteadinessFeaturesSuggestionsAndTempos()
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 40));
        Assert.All(s.Analysis.SteadyBars, Assert.True);
        var detected = s.Analysis;

        var off = s.Grid.Nudged(25); // beyond the steadiness phase limit: every bar becomes unsteady
        s.SetGrid(off);

        Assert.Equal(off, s.Grid);
        Assert.Equal(off, s.Analysis.Grid);
        Assert.Equal(detected.Confidence, s.Analysis.Confidence);
        Assert.All(s.Analysis.SteadyBars, Assert.False);
        Assert.Equal(off.BarCount(s.Clip.DurationSec), s.Features.Count);
        Assert.Equal(LoopFinder.Suggest(s.Features, s.Analysis.SteadyBars), s.Suggestions);
        Assert.Equal(CleanTempoCalculator.Compute(off, 120, 170), s.CleanTempos);
    }

    [Fact]
    public void SetGrid_FeaturesAndKeyFollowTheNewGrid()
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 30));
        var before = s.Features;
        var half = s.Grid.WithBpm(s.Grid.Bpm / 2); // 4-s bars: each bar now spans two old ones
        s.SetGrid(half);

        var expected = BarFeatureExtractor.Extract(s.Clip.MixToMono(), s.Clip.SampleRate, s.Envelope, half,
            half.BarCount(s.Clip.DurationSec));
        Assert.Equal(expected.Select(f => (f.Bar, f.RmsDb, f.OnsetDensity, f.CentroidHz)),
            s.Features.Select(f => (f.Bar, f.RmsDb, f.OnsetDensity, f.CentroidHz)));
        Assert.Equal(expected[2].Chroma, s.Features[2].Chroma);
        Assert.NotEqual(before[2].RmsDb, s.Features[2].RmsDb);
        var chroma = new double[12];
        foreach (var f in expected) for (int i = 0; i < 12; i++) chroma[i] += f.Chroma[i];
        Assert.Equal(KeyDetector.Detect(chroma), s.SongKey);
    }

    [Fact]
    public void Snapshot_IsOneImmutableStateSwappedWholeBySetGrid()
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 20));
        var before = s.Snapshot;
        Assert.Same(before, s.Snapshot);
        Assert.Equal(s.Grid, before.Grid);
        Assert.Same(s.Analysis, before.Analysis);
        Assert.Same(s.Features, before.Features);
        Assert.Same(s.Suggestions, before.Suggestions);
        Assert.Same(s.CleanTempos, before.CleanTempos);
        Assert.Equal(s.SongKey, before.SongKey);
        Assert.Equal((120.0, 170.0), (before.TrapMin, before.TrapMax));
        Assert.Equal(s.KeyFor(1, 4), before.KeyFor(1, 4));

        var half = before.Grid.WithBpm(before.Grid.Bpm / 2);
        s.SetGrid(half);

        var after = s.Snapshot;
        Assert.NotSame(before, after);
        Assert.Equal(half, after.Grid);
        Assert.Equal(half.BarCount(s.Clip.DurationSec), after.Features.Count);
        // The old snapshot is untouched: a reader holding it still sees one consistent state.
        Assert.NotEqual(half, before.Grid);
        Assert.Equal(before.Grid.BarCount(s.Clip.DurationSec), before.Features.Count);
    }

    public static TheoryData<BeatGrid> InvalidGrids => new()
    {
        new BeatGrid(0, 4, 0.37), new BeatGrid(double.NaN, 4, 0.37), new BeatGrid(double.PositiveInfinity, 4, 0.37),
        new BeatGrid(120, 0, 0.37), new BeatGrid(120, 4, double.NaN),
    };

    [Theory]
    [MemberData(nameof(InvalidGrids))]
    public void SetGrid_InvalidGrid_ThrowsAndLeavesTheStateIntact(BeatGrid bad)
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 10));
        var (grid, analysis, features, suggestions, tempos, key) =
            (s.Grid, s.Analysis, s.Features, s.Suggestions, s.CleanTempos, s.SongKey);

        Assert.Throws<ArgumentOutOfRangeException>(() => s.SetGrid(bad));

        Assert.Same(grid, s.Grid);
        Assert.Same(analysis, s.Analysis);
        Assert.Same(features, s.Features);
        Assert.Same(suggestions, s.Suggestions);
        Assert.Same(tempos, s.CleanTempos);
        Assert.Equal(key, s.SongKey);
    }

    [Fact]
    public void SetTrapRange_Invalid_ThrowsAndKeepsTheTempos()
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 10));
        var tempos = s.CleanTempos;
        Assert.Throws<ArgumentOutOfRangeException>(() => s.SetTrapRange(170, 120));
        Assert.Same(tempos, s.CleanTempos);
    }

    [Fact]
    public void SetTrapRange_OnlyRecomputesCleanTempos()
    {
        var s = OpenClip(TestSignals.ClickTrack(95, 4, 0.37, 30));
        var (analysis, features, suggestions, key) = (s.Analysis, s.Features, s.Suggestions, s.SongKey);

        s.SetTrapRange(60, 100);

        Assert.Equal(CleanTempoCalculator.Compute(s.Grid, 60, 100), s.CleanTempos);
        Assert.Contains(s.CleanTempos, t => t.Primary && Math.Abs(t.ExactBpm - s.Grid.Bpm) < 1e-9);
        Assert.Same(analysis, s.Analysis);
        Assert.Same(features, s.Features);
        Assert.Same(suggestions, s.Suggestions);
        Assert.Equal(key, s.SongKey);
    }

    [Fact]
    public void KeyFor_SilentBars_IsUnclear()
    {
        // A held A-minor triad, then digital silence.
        var tone = TestSignals.Sine(220, 0.3, 12);
        foreach (var hz in new[] { 261.63, 329.63 })
        {
            var t = TestSignals.Sine(hz, 0.3, 12);
            for (int c = 0; c < 2; c++)
                for (int i = 0; i < tone.Length; i++) tone.Channels[c][i] += t.Channels[c][i];
        }
        var s = OpenClip(TestSignals.Concat(tone, TestSignals.Silence(12)));

        int firstSilent = s.Grid.BarAt(12) + 1, lastBar = s.Features.Count; // first bar wholly after the tone
        Assert.True(lastBar - firstSilent >= 1);
        Assert.False(s.KeyFor(firstSilent, lastBar - firstSilent + 1).Clear);
        Assert.True(s.KeyFor(1, 2).Clear);
    }

    [Fact]
    public void KeyFor_RangePastTheEnds_IsClampedToTheSong()
    {
        var s = OpenClip(TestSignals.ClickTrack(120, 4, 0.37, 20));
        Assert.Equal(s.SongKey, s.KeyFor(-5, s.Features.Count + 20));
        Assert.False(s.KeyFor(s.Features.Count + 1, 4).Clear);
        Assert.False(s.KeyFor(1, 0).Clear);
    }

    [Fact]
    public void LocalGrid_RedetectsTheRegion()
    {
        var clip = TestSignals.Concat(TestSignals.ClickTrack(118, 4, 0.2, 20), TestSignals.ClickTrack(109.5, 3, 0.0, 60));
        var s = OpenClip(clip);
        var local = s.LocalGrid(4, 16);
        Assert.InRange(local.Bpm, 117.9, 118.1); Assert.Equal(4, local.BeatsPerBar);
        Assert.Equal(GridAnalyzer.AnalyzeRegion(s.Envelope, s.Grid, 4, 16), local);
    }

    /// <summary>Final review fix: LocalGrid fell back to (and padded with) the session's current grid, which a grid
    /// edit on another thread may already have replaced; the caller's snapshot grid is used instead.</summary>
    [Fact]
    public void LocalGrid_FallsBackToTheGivenGrid()
    {
        var s = OpenClip(TestSignals.Concat(TestSignals.ClickTrack(120, 4, 0.37, 20), TestSignals.Silence(30)));
        var snapshotGrid = s.Grid;
        s.SetGrid(s.Grid.WithBpm(s.Grid.Bpm / 2)); // the session moved on since the snapshot was read

        Assert.Equal(snapshotGrid, s.LocalGrid(30, 40, snapshotGrid)); // silence: nothing to detect
        Assert.Equal(GridAnalyzer.AnalyzeRegion(s.Envelope, snapshotGrid, 4, 16), s.LocalGrid(4, 16, snapshotGrid));
        Assert.Equal(s.Grid, s.LocalGrid(30, 40));
    }

    [Theory]
    [InlineData(0, 170)] [InlineData(170, 120)] [InlineData(double.NaN, 170)]
    public void Open_InvalidTrapRange_Throws(double min, double max)
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav");
        try
        {
            WavWriter.Write24(p, TestSignals.ClickTrack(120, 4, 0.37, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => SongSession.Open(p, min, max));
        }
        finally { File.Delete(p); }
    }
}
