using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Session;

/// <summary>
/// One loaded song and everything analysed from it: the decoded audio, onset envelope, detected grid, the current
/// (possibly user-edited) grid, and the bar features, loop suggestions, clean tempos and key that follow from it.
/// <see cref="Open"/> takes seconds on a full song, and <see cref="SetGrid"/> up to a second, so callers run them off
/// the UI thread. The grid-dependent results live in one immutable <see cref="SessionSnapshot"/> that is swapped in
/// whole: a reader on another thread sees either the old or the new state, never a mix, and a failed recompute leaves
/// the old one. To read several values that must belong together, read <see cref="Snapshot"/> once and use it; two
/// separate property reads (e.g. <see cref="Grid"/> then <see cref="Features"/>) may straddle a swap.
/// </summary>
public sealed class SongSession
{
    private readonly float[] _mono;
    private readonly object _writeLock = new();
    private SessionSnapshot _state;

    private SongSession(string songName, AudioClip clip, float[] mono, OnsetEnvelope envelope, SessionSnapshot state)
    {
        SongName = songName;
        Clip = clip;
        _mono = mono;
        Envelope = envelope;
        _state = state;
    }

    /// <summary>The current grid-dependent state, read in one go. See <see cref="SessionSnapshot"/>.</summary>
    public SessionSnapshot Snapshot => Volatile.Read(ref _state);

    private SessionSnapshot Current => Snapshot;

    /// <summary>File name without extension.</summary>
    public string SongName { get; }
    public AudioClip Clip { get; }
    public OnsetEnvelope Envelope { get; }

    /// <summary>
    /// The detection result. After <see cref="SetGrid"/>, its <see cref="GridAnalysis.Grid"/> and
    /// <see cref="GridAnalysis.SteadyBars"/> describe the current grid (so <c>SteadyBars[i]</c> is always bar i+1 of
    /// <see cref="Grid"/>); <see cref="GridAnalysis.Confidence"/> and <see cref="GridAnalysis.MeterRatio"/> stay as detected.
    /// </summary>
    public GridAnalysis Analysis => Current.Analysis;

    /// <summary>The current grid: detected, or as set by <see cref="SetGrid"/>.</summary>
    public BeatGrid Grid => Current.Analysis.Grid;

    /// <summary>One entry per whole bar of <see cref="Grid"/>.</summary>
    public IReadOnlyList<BarFeature> Features => Current.Features;
    public IReadOnlyList<LoopSuggestion> Suggestions => Current.Suggestions;
    public IReadOnlyList<CleanTempo> CleanTempos => Current.CleanTempos;
    /// <summary>Key of the whole song (the chroma of every bar averaged).</summary>
    public KeyResult SongKey => Current.SongKey;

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
        progress?.Report("Finding loops and key");
        var state = Compute(mono, clip, env, analysis, trapMin, trapMax);
        return new SongSession(Path.GetFileNameWithoutExtension(path), clip, mono, env, state);
    }

    /// <summary>
    /// Uses <paramref name="grid"/> from now on: recomputes steadiness, features, suggestions, clean tempos and key
    /// (no re-decode), then publishes them all at once. Throws <see cref="ArgumentOutOfRangeException"/> for a grid
    /// with a non-positive or non-finite tempo, no beats per bar or a non-finite downbeat; the state is then unchanged.
    /// </summary>
    public void SetGrid(BeatGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (!(grid.Bpm > 0) || double.IsInfinity(grid.Bpm))
            throw new ArgumentOutOfRangeException(nameof(grid), grid.Bpm, "The tempo must be a positive number.");
        if (grid.BeatsPerBar < 1)
            throw new ArgumentOutOfRangeException(nameof(grid), grid.BeatsPerBar, "A bar needs at least one beat.");
        if (!double.IsFinite(grid.FirstDownbeatSec))
            throw new ArgumentOutOfRangeException(nameof(grid), grid.FirstDownbeatSec, "The downbeat must be a finite time.");

        lock (_writeLock)
        {
            var old = Current;
            var steady = SteadinessAnalyzer.SteadyBars(Envelope, grid, Clip.DurationSec);
            var analysis = old.Analysis with { Grid = grid, SteadyBars = steady };
            Volatile.Write(ref _state, Compute(_mono, Clip, Envelope, analysis, old.TrapMin, old.TrapMax));
        }
    }

    /// <summary>Changes the trap tempo range; only the clean tempos depend on it.</summary>
    public void SetTrapRange(double min, double max)
    {
        CheckRange(min, max);
        lock (_writeLock)
        {
            var old = Current;
            var tempos = CleanTempoCalculator.Compute(old.Analysis.Grid, min, max);
            Volatile.Write(ref _state, old with { CleanTempos = tempos, TrapMin = min, TrapMax = max });
        }
    }

    /// <summary>
    /// Key of bars <paramref name="startBar"/> .. startBar + bars - 1 (1-based, clipped to the song) from their
    /// averaged chroma. Silent bars, or a range with no bars, give an unclear key.
    /// </summary>
    public KeyResult KeyFor(int startBar, int bars) => Current.KeyFor(startBar, bars);

    /// <summary>Tempo, meter and downbeat re-detected for [startSec, endSec] (see <see cref="GridAnalyzer.AnalyzeRegion"/>),
    /// padded with and falling back to the current <see cref="Grid"/>.</summary>
    public BeatGrid LocalGrid(double startSec, double endSec) => LocalGrid(startSec, endSec, Grid);

    /// <summary>As <see cref="LocalGrid(double, double)"/>, padded with and falling back to <paramref name="fallback"/>:
    /// pass the grid of the <see cref="SessionSnapshot"/> the range was read from, since another thread may have
    /// changed the current grid since.</summary>
    public BeatGrid LocalGrid(double startSec, double endSec, BeatGrid fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return GridAnalyzer.AnalyzeRegion(Envelope, fallback, startSec, endSec);
    }

    private static SessionSnapshot Compute(float[] mono, AudioClip clip, OnsetEnvelope env, GridAnalysis analysis,
        double trapMin, double trapMax)
    {
        var grid = analysis.Grid;
        var features = BarFeatureExtractor.Extract(mono, clip.SampleRate, env, grid, grid.BarCount(clip.DurationSec));
        var suggestions = LoopFinder.Suggest(features, analysis.SteadyBars);
        var tempos = CleanTempoCalculator.Compute(grid, trapMin, trapMax);
        return new SessionSnapshot(analysis, features, suggestions, tempos,
            SessionSnapshot.KeyOf(features, 1, features.Count), trapMin, trapMax);
    }

    private static void CheckRange(double min, double max)
    {
        if (!(min > 0)) throw new ArgumentOutOfRangeException(nameof(min), min, "The trap tempo range must be above 0 BPM.");
        if (!(max >= min)) throw new ArgumentOutOfRangeException(nameof(max), max, "The trap tempo range's maximum is below its minimum.");
    }
}
