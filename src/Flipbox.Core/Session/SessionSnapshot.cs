using Flipbox.Core.Analysis;

namespace Flipbox.Core.Session;

/// <summary>
/// Everything in a <see cref="SongSession"/> that depends on the grid or the trap range, as one immutable value.
/// The session publishes a new snapshot whole on every change, so values read from one snapshot always belong
/// together (e.g. <c>Features[i]</c> is bar i+1 of <see cref="Grid"/>), even while another thread changes the grid.
/// </summary>
public sealed record SessionSnapshot(GridAnalysis Analysis, IReadOnlyList<BarFeature> Features,
    IReadOnlyList<LoopSuggestion> Suggestions, IReadOnlyList<CleanTempo> CleanTempos, KeyResult SongKey,
    double TrapMin, double TrapMax)
{
    /// <summary>The grid these results were computed for (<see cref="GridAnalysis.Grid"/> of <see cref="Analysis"/>).</summary>
    public BeatGrid Grid => Analysis.Grid;

    /// <summary>
    /// Key of bars <paramref name="startBar"/> .. startBar + bars - 1 (1-based, clipped to the song) from their
    /// averaged chroma. Silent bars, or a range with no bars, give an unclear key.
    /// </summary>
    public KeyResult KeyFor(int startBar, int bars) => KeyOf(Features, startBar, bars);

    internal static KeyResult KeyOf(IReadOnlyList<BarFeature> features, int startBar, int bars)
    {
        int first = Math.Max(1, startBar);
        int last = (int)Math.Min(features.Count, (long)startBar + bars - 1);
        var chroma = new double[12];
        for (int b = first; b <= last; b++)
        {
            var c = features[b - 1].Chroma;
            for (int i = 0; i < 12; i++) chroma[i] += c[i];
        }
        // Detect is scale-invariant, so the sum serves as the mean; an empty range stays all-zero (unclear).
        return KeyDetector.Detect(chroma);
    }
}
