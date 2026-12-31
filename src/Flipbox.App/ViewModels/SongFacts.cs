using System.Globalization;
using Flipbox.Core.Analysis;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>
/// What the window says about the open song: "109.5", "3/4", "F minor", "likely". <paramref name="KeyNote"/> is empty
/// when no key is clear. <paramref name="CheckGrid"/> is set when the grid was detected with less than high confidence
/// and the user hasn't edited it since. <paramref name="HasOffTempoParts"/> is set when some bars don't follow the grid.
/// </summary>
public sealed record SongFacts(string Bpm, string Meter, string Key, string KeyNote, bool CheckGrid, bool HasOffTempoParts)
{
    /// <param name="snapshot">The song's current state.</param>
    /// <param name="gridEditedByUser">They have taken control, so the detection's confidence no longer applies.</param>
    public static SongFacts From(SessionSnapshot snapshot, bool gridEditedByUser = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var (grid, key) = (snapshot.Grid, snapshot.SongKey);
        return new SongFacts(
            grid.Bpm.ToString("0.#", CultureInfo.InvariantCulture),
            $"{grid.BeatsPerBar}/4",
            key.Clear ? key.DisplayName : "Key unclear",
            key.Clear ? "likely" : "",
            snapshot.Analysis.Confidence != Confidence.High && !gridEditedByUser,
            snapshot.Analysis.SteadyBars.Contains(false));
    }

    /// <summary>"109.5 BPM · 3/4 · F minor (likely)", "key unclear" without a clear key, then " · check the grid" when
    /// <see cref="CheckGrid"/> is set.</summary>
    public string HeaderText =>
        $"{Bpm} BPM · {Meter} · {(KeyNote.Length > 0 ? $"{Key} ({KeyNote})" : "key unclear")}{(CheckGrid ? " · check the grid" : "")}";
}
