using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Session;

/// <summary>
/// One loaded song and everything analysed from it: the decoded audio, onset envelope, detected grid, the current
/// (possibly user-edited) grid, and the bar features, loop suggestions, clean tempos and key that follow from it.
/// Not thread-safe: <see cref="Open"/> takes seconds on a full song, so callers run it off the UI thread, then use
/// the session from one thread.
/// </summary>
public sealed class SongSession
{
    private readonly float[] _mono;
    private double _trapMin, _trapMax;

    private SongSession(string songName, AudioClip clip, float[] mono, OnsetEnvelope envelope, GridAnalysis analysis,
        double trapMin, double trapMax)
    {
        SongName = songName;
        Clip = clip;
        _mono = mono;
        Envelope = envelope;
        Analysis = analysis;
        Grid = analysis.Grid;
        (_trapMin, _trapMax) = (trapMin, trapMax);
    }

    /// <summary>File name without extension.</summary>
    public string SongName { get; }
    public AudioClip Clip { get; }
    public OnsetEnvelope Envelope { get; }

    /// <summary>
    /// The detection result. After <see cref="SetGrid"/>, its <see cref="GridAnalysis.Grid"/> and
    /// <see cref="GridAnalysis.SteadyBars"/> describe the current grid (so <c>SteadyBars[i]</c> is always bar i+1 of
    /// <see cref="Grid"/>); <see cref="GridAnalysis.Confidence"/> and <see cref="GridAnalysis.MeterRatio"/> stay as detected.
    /// </summary>
    public GridAnalysis Analysis { get; private set; }

    /// <summary>The current grid: detected, or as set by <see cref="SetGrid"/>.</summary>
    public BeatGrid Grid { get; private set; }

    /// <summary>One entry per whole bar of <see cref="Grid"/>.</summary>
    public IReadOnlyList<BarFeature> Features { get; private set; } = Array.Empty<BarFeature>();
    public IReadOnlyList<LoopSuggestion> Suggestions { get; private set; } = Array.Empty<LoopSuggestion>();
    public IReadOnlyList<CleanTempo> CleanTempos { get; private set; } = Array.Empty<CleanTempo>();
    /// <summary>Key of the whole song (the chroma of every bar averaged).</summary>
    public KeyResult SongKey { get; private set; }

    /// <summary>Decodes and analyses <paramref name="path"/>. Throws <see cref="AudioLoadException"/> if it can't be read.</summary>
    public static SongSession Open(string path, double trapMin, double trapMax, IProgress<string>? progress = null)
    {
        CheckRange(trapMin, trapMax);
        progress?.Report("Decoding audio");
        var clip = AudioLoader.Load(path);
        var mono = clip.MixToMono();
        progress?.Report("Finding onsets");
        var env = OnsetEnvelope.Compute(mono, clip.SampleRate);
        progress?.Report("Finding tempo, meter and downbeat");
        var analysis = GridAnalyzer.Analyze(clip, env);
        var session = new SongSession(Path.GetFileNameWithoutExtension(path), clip, mono, env, analysis, trapMin, trapMax);
        progress?.Report("Finding loops and key");
        session.RecomputeFromGrid();
        return session;
    }

    /// <summary>Uses <paramref name="grid"/> from now on: recomputes steadiness, features, suggestions, clean tempos and key (no re-decode).</summary>
    public void SetGrid(BeatGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var steady = SteadinessAnalyzer.SteadyBars(Envelope, grid, Clip.DurationSec);
        Analysis = Analysis with { Grid = grid, SteadyBars = steady };
        Grid = grid;
        RecomputeFromGrid();
    }

    /// <summary>Changes the trap tempo range; only the clean tempos depend on it.</summary>
    public void SetTrapRange(double min, double max)
    {
        CheckRange(min, max);
        (_trapMin, _trapMax) = (min, max);
        CleanTempos = CleanTempoCalculator.Compute(Grid, min, max);
    }

    /// <summary>
    /// Key of bars <paramref name="startBar"/> .. startBar + bars - 1 (1-based, clipped to the song) from their
    /// averaged chroma. Silent bars, or a range with no bars, give an unclear key.
    /// </summary>
    public KeyResult KeyFor(int startBar, int bars)
    {
        int first = Math.Max(1, startBar);
        int last = (int)Math.Min(Features.Count, (long)startBar + bars - 1);
        var chroma = new double[12];
        for (int b = first; b <= last; b++)
        {
            var c = Features[b - 1].Chroma;
            for (int i = 0; i < 12; i++) chroma[i] += c[i];
        }
        // Detect is scale-invariant, so the sum serves as the mean; an empty range stays all-zero (unclear).
        return KeyDetector.Detect(chroma);
    }

    /// <summary>Tempo, meter and downbeat re-detected for [startSec, endSec] (see <see cref="GridAnalyzer.AnalyzeRegion"/>).</summary>
    public BeatGrid LocalGrid(double startSec, double endSec) =>
        GridAnalyzer.AnalyzeRegion(Envelope, Grid, startSec, endSec);

    private void RecomputeFromGrid()
    {
        Features = BarFeatureExtractor.Extract(_mono, Clip.SampleRate, Envelope, Grid, Grid.BarCount(Clip.DurationSec));
        Suggestions = LoopFinder.Suggest(Features, Analysis.SteadyBars);
        CleanTempos = CleanTempoCalculator.Compute(Grid, _trapMin, _trapMax);
        SongKey = KeyFor(1, Features.Count);
    }

    private static void CheckRange(double min, double max)
    {
        if (!(min > 0)) throw new ArgumentOutOfRangeException(nameof(min), min, "The trap tempo range must be above 0 BPM.");
        if (!(max >= min)) throw new ArgumentOutOfRangeException(nameof(max), max, "The trap tempo range's maximum is below its minimum.");
    }
}
