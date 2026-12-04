using System.Globalization;
using Flipbox.Core.Analysis;

namespace Flipbox.App.ViewModels;

/// <summary>
/// The loop being previewed (and later saved): <paramref name="SongBars"/> bars of <paramref name="Grid"/> from
/// <paramref name="StartBar"/>. <paramref name="Grid"/> is the song-wide grid, or a grid re-detected for this
/// selection when <paramref name="LocalGrid"/> is set; cuts, snapping and clean tempos always use it.
/// </summary>
public sealed record Selection(BeatGrid Grid, int StartBar, int SongBars, LoopLabel Label, bool LocalGrid)
{
    public double StartSec => Grid.BarStartSec(StartBar);
    public double EndSec => Grid.BarStartSec(StartBar + SongBars);
}

/// <summary>One line of the suggested-loops list: "dark/calm · 8 bars · 1:19–1:32 · ★★★★☆".</summary>
public sealed record SuggestionRow(LoopSuggestion Suggestion, string LabelText, string BarsText, string TimeText,
    string Stars, bool IsSelected)
{
    public string SeamToolTip => Suggestion.WeakSeam
        ? "Weak seam: no section of the song loops cleanly, so this is the best of what there is"
        : string.Create(CultureInfo.InvariantCulture,
            $"Seam score {Suggestion.Seam:0.00}: how smoothly the end runs back into the start");
}

/// <summary>One clean trap tempo choice.</summary>
public sealed record CleanTempoRow(CleanTempo Tempo, string Text, bool IsChosen, string ToolTip);
