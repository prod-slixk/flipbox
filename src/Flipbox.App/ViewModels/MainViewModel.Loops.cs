using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Controls;
using Flipbox.Core.Analysis;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>The suggested-loops list: its rows and filter, and picking from it by mouse or keyboard.</summary>
public partial class MainViewModel
{
    /// <summary>Bars in a row's small waveform.</summary>
    private const int RowWaveBars = 28;

    /// <summary>The suggestions <see cref="LoopFilter"/> lets through.</summary>
    [ObservableProperty]
    private IReadOnlyList<SuggestionRow> _suggestionRows = Array.Empty<SuggestionRow>();

    /// <summary>Goes back to All for a new song.</summary>
    [ObservableProperty]
    private LoopFilter _loopFilter;

    /// <summary>Why the list is empty; "" when it isn't.</summary>
    [ObservableProperty]
    private string _loopListNote = "";

    /// <summary>Selects a suggested loop (on the song-wide grid, where suggestions come from).</summary>
    public void SelectSuggestion(LoopSuggestion s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (Snapshot is not { } snapshot) return;
        SetSpan(new Span(snapshot.Grid, s.StartBar, s.Bars, s.Label, false), snapshot);
    }

    [RelayCommand]
    private void PickSuggestion(LoopSuggestion? s)
    {
        if (s is not null) SelectSuggestion(s);
    }

    /// <summary>Selects a suggestion and starts the preview.</summary>
    [RelayCommand]
    private void PlaySuggestion(LoopSuggestion? s)
    {
        if (s is null) return;
        SelectSuggestion(s);
        PlayPreview();
    }

    /// <summary>Plays the loop below (<paramref name="direction"/> 1) or above (-1) the selected one and returns its row.
    /// With none of them selected it starts at that end of the list. Null, changing nothing, past the last one.</summary>
    public SuggestionRow? StepLoop(int direction)
    {
        var rows = SuggestionRows;
        int at = rows.Count - 1;
        while (at >= 0 && !rows[at].IsSelected) at--;
        int next = at >= 0 ? at + direction : direction > 0 ? 0 : rows.Count - 1;
        if (next < 0 || next >= rows.Count) return null;
        PlaySuggestion(rows[next].Suggestion);
        return rows[next];
    }

    partial void OnLoopFilterChanged(LoopFilter value) => RebuildSuggestionRows();

    partial void OnSelectionChanged(Selection? value)
    {
        foreach (var row in SuggestionRows) row.IsSelected = IsSelected(row.Suggestion);
    }

    private bool IsSelected(LoopSuggestion s) =>
        Selection is { LocalGrid: false } sel && sel.Grid == Snapshot?.Grid && sel.StartBar == s.StartBar
        && sel.SongBars == s.Bars && sel.Label == s.Label;

    private void RebuildSuggestionRows()
    {
        var label = LoopFilter switch
        {
            LoopFilter.Calm => LoopLabel.DarkCalm,
            LoopFilter.Loud => LoopLabel.FullLoud,
            LoopFilter.Sparse => LoopLabel.Sparse,
            _ => (LoopLabel?)null,
        };
        SuggestionRows = Snapshot is { } snapshot
            ? snapshot.Suggestions.Where(s => label is null || s.Label == label).Select(s => Row(snapshot, s)).ToList()
            : Array.Empty<SuggestionRow>();
        LoopListNote = Snapshot is null || SuggestionRows.Count > 0 ? ""
            : label is null ? "No loops to suggest in this song. Drag on the waveform to pick your own."
            : $"No {LoopFilter.ToString().ToLowerInvariant()} loops in this song.";
    }

    private SuggestionRow Row(SessionSnapshot snapshot, LoopSuggestion s)
    {
        double start = snapshot.Grid.BarStartSec(s.StartBar), end = snapshot.Grid.BarStartSec(s.StartBar + s.Bars);
        return new SuggestionRow(s, LabelText(s.Label), $"{s.Bars} bars", $"from {FormatTime(start)}",
            new string('★', s.Stars) + new string('☆', 5 - s.Stars) + (s.WeakSeam ? "  weak seam" : ""),
            IsSelected(s), snapshot.KeyFor(s.StartBar, s.Bars),
            Peaks is { } peaks ? WaveformBars.Compute(peaks, RowWaveBars, start, end) : null);
    }
}
