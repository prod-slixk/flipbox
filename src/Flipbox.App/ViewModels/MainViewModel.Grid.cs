using CommunityToolkit.Mvvm.Input;
using Flipbox.Core.Analysis;

namespace Flipbox.App.ViewModels;

/// <summary>Grid editing: the tempo, meter and downbeat commands, <see cref="GridChanged"/>, and re-snapping the
/// selection to an edited grid.</summary>
public partial class MainViewModel
{
    /// <summary>
    /// Raised on the UI thread after every successful grid edit, BEFORE <see cref="Snapshot"/>, <see cref="HeaderText"/>
    /// and <see cref="BpmText"/> change: during the handler <see cref="Snapshot"/> is still the old state and
    /// <see cref="GridChangedEventArgs.Snapshot"/> is the new one. Bar numbers may have shifted (see
    /// <see cref="GridChangedEventArgs"/>): re-derive anything kept by bar number from its time here, so that
    /// Snapshot listeners then see state that already matches the new grid. Not raised for a newly loaded song
    /// (watch <see cref="Session"/>, which changes after Snapshot and the header are already the new song's).
    /// </summary>
    public event EventHandler<GridChangedEventArgs>? GridChanged;

    /// <summary>The user has edited the grid since the song was loaded (so the header stops asking to check it).</summary>
    private bool _gridEditedByUser;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task DoubleTempo() => EditGridAsync(g => g.WithBpm(g.Bpm * 2));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task HalveTempo() => EditGridAsync(g => g.WithBpm(g.Bpm / 2));

    /// <summary>3/4 becomes 4/4; anything else becomes 3/4.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ToggleMeter() => EditGridAsync(g => g.WithMeter(g.BeatsPerBar == 3 ? 4 : 3));

    /// <summary>Moves the downbeat <paramref name="ms"/> milliseconds later (negative: earlier).</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task Nudge(double ms) => EditGridAsync(g => g.Nudged(ms));

    /// <summary>
    /// Moves the downbeat half a beat later (<paramref name="direction"/> &gt; 0) or earlier (&lt; 0), folded into
    /// the first bar. For songs whose grid locked onto the off-beats.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ShiftHalfBeat(int direction) => EditGridAsync(g => g.Nudged(Math.Sign(direction) * g.BeatSec / 2 * 1000));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task SetBpm(double bpm) => EditGridAsync(g => g.WithBpm(bpm));

    /// <summary>Applies the tempo typed in <see cref="BpmText"/> ("109.5" or "109,5").</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task ApplyBpmText()
    {
        if (TryParseNumber(BpmText, out double bpm)) return SetBpm(bpm);
        ErrorMessage = $"Type a tempo in BPM, e.g. 109.5 (between {MinBpm} and {MaxBpm}).";
        return Task.CompletedTask;
    }

    /// <summary>Puts a downbeat at <paramref name="sec"/> seconds (e.g. a tap on the waveform), keeping tempo and meter.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task SetDownbeatAt(double sec) => EditGridAsync(g => g.Nudged((sec - g.FirstDownbeatSec) * 1000));

    private bool CanEdit() => Session is not null && !IsBusy;

    /// <summary>Applies <paramref name="edit"/> to the current grid and recomputes the session in the background.</summary>
    private async Task EditGridAsync(Func<BeatGrid, BeatGrid> edit)
    {
        var session = Session;
        if (session is null || IsBusy) return; // one edit at a time
        var old = session.Snapshot.Grid;
        BeatGrid? next = null;
        try { next = edit(old); }
        catch (ArgumentOutOfRangeException) { } // e.g. a tempo of 0: refused below
        if (next is null || !(next.Bpm >= MinBpm && next.Bpm <= MaxBpm))
        {
            ErrorMessage = $"The tempo has to stay between {MinBpm} and {MaxBpm} BPM.";
            return;
        }

        ErrorMessage = "";
        IsBusy = true;
        ProgressText = "Updating the grid";
        bool changed = false;
        try
        {
            await _runInBackground(() => session.SetGrid(next));
            changed = true;
        }
        catch (Exception e)
        {
            ErrorMessage = $"Couldn't change the grid: {e.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressText = "";
        }
        if (!changed) return;

        _gridEditedByUser = true;
        var snapshot = session.Snapshot; // one read
        // The re-snap hooks run first, while Snapshot still shows the old grid, so state kept by bar number is
        // re-derived before anything bound to Snapshot sees the new grid. The selection is re-snapped here first.
        var args = new GridChangedEventArgs(old, snapshot.Grid, snapshot);
        ResnapAfterGridEdit(args);
        GridChanged?.Invoke(this, args);
        Show(snapshot);
    }

    /// <summary>
    /// Re-snaps the selection after a grid edit, by time: its start and end under the old grid snap to the new grid's
    /// nearest bars, since bar numbers may have shifted. A selection on a local grid keeps its own grid. Uses the
    /// edit's snapshot (the view model's still shows the old one).
    /// </summary>
    private void ResnapAfterGridEdit(GridChangedEventArgs e)
    {
        if (_span is { Local: false } span)
        {
            double a = e.OldGrid.BarStartSec(span.StartBar), b = e.OldGrid.BarStartSec(span.StartBar + span.Bars);
            var (start, bars) = Snap(e.NewGrid, a, b);
            _span = span with { Grid = e.NewGrid, StartBar = start, Bars = bars };
        }
        Refresh(e.Snapshot);
    }
}
