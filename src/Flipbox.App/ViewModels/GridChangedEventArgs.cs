using Flipbox.Core.Analysis;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>
/// The grid was edited. Bar numbers may have shifted: the grid modifiers fold the first downbeat back into bar 1,
/// so anything kept by bar number (a selection, a chosen loop) must be re-derived by time, e.g. its start time under
/// <see cref="OldGrid"/> mapped with <see cref="BeatGrid.BarAt"/> of <see cref="NewGrid"/>.
/// </summary>
public sealed class GridChangedEventArgs(BeatGrid oldGrid, BeatGrid newGrid, SessionSnapshot snapshot) : EventArgs
{
    public BeatGrid OldGrid { get; } = oldGrid;
    public BeatGrid NewGrid { get; } = newGrid;
    /// <summary>The session state the new grid belongs to (the view model's <c>Snapshot</c>).</summary>
    public SessionSnapshot Snapshot { get; } = snapshot;
}
