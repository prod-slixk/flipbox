using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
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

/// <summary>The selection in short, with <paramref name="Tempo"/> by itself so it can stand out.</summary>
public sealed record SelectionSummary(string Before, string Tempo = "", string After = "")
{
    public override string ToString() => Before + Tempo + After;
}

/// <summary>Which suggested loops the list shows.</summary>
public enum LoopFilter { All, Calm, Loud, Sparse }

/// <summary>
/// One line of the suggested-loops list: "dark/calm · 8 bars · from 1:19 · Fmin · ★★★★☆", with <paramref name="wave"/> as
/// its picture (bar heights, 0 to 1, on the song's scale). Only <see cref="IsSelected"/> changes, so the line on screen,
/// and the keyboard focus on it, stay put when another loop is picked.
/// </summary>
public sealed partial class SuggestionRow(LoopSuggestion suggestion, string labelText, string barsText, string timeText,
    string stars, bool isSelected, KeyResult key = default, double[]? wave = null) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected = isSelected;

    public LoopSuggestion Suggestion { get; } = suggestion;
    public string LabelText { get; } = labelText;
    public string BarsText { get; } = barsText;
    public string TimeText { get; } = timeText;
    public string Stars { get; } = stars;
    public double[] Wave { get; } = wave ?? Array.Empty<double>();

    /// <summary>The key of the loop's own bars, as in file names: "Fmin", or "unclear".</summary>
    public string KeyText { get; } = key.Clear ? key.ShortName : "unclear";
    /// <summary><see cref="KeyText"/> in full, for screen readers.</summary>
    public string KeyName { get; } = key.Clear ? key.DisplayName : "key unclear";

    public string SeamToolTip => Suggestion.WeakSeam
        ? "Weak seam: no section of the song loops cleanly, so this is the best of what there is"
        : string.Create(CultureInfo.InvariantCulture,
            $"Seam score {Suggestion.Seam:0.00}: how smoothly the end runs back into the start");
}

/// <summary>One line of the "My beat is in" menu; "Any key" has no <paramref name="Key"/>.</summary>
public sealed record BeatKeyChoice(string Text, KeyResult? Key);

/// <summary>One clean trap tempo choice.</summary>
public sealed record CleanTempoRow(CleanTempo Tempo, string Text, bool IsChosen, string ToolTip);
