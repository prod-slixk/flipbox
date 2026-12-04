using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>The loop selection and its settings: snapping and rounding, local grids, the clean tempo, stretch target
/// and pitch, and the suggestion and selection display.</summary>
public partial class MainViewModel
{
    /// <summary>Pitch shift limits, in semitones.</summary>
    public const int MaxPitch = 12;

    /// <summary>The selection as picked (snapped to bars, before rounding to whole FL bars): rounding is redone from
    /// it whenever the clean tempo or stretch setting changes, so a rounded-up selection can round back down.</summary>
    private sealed record Span(BeatGrid Grid, int StartBar, int Bars, LoopLabel Label, bool Local);

    private Span? _span;
    private double _songDurationSec;
    private long _songSamples;
    private int _songSampleRate;
    /// <summary>Why the selection can't be cut (not even one whole FL bar fits before the end of the song); empty
    /// when it can. While set, there is no loop to preview or save.</summary>
    private string _noFitText = "";
    /// <summary>Set while <see cref="Refresh"/> writes the tempo settings, so their change hooks don't re-enter it.</summary>
    private bool _refreshing;

    /// <summary>The loop to preview and save; null until the user picks one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayPreviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(RedetectSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveLoopCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveChopsCommand))]
    private Selection? _selection;

    /// <summary>Clean trap tempos of the grid in use: the selection's local grid, else the song's.</summary>
    [ObservableProperty]
    private IReadOnlyList<CleanTempo> _cleanTempos = Array.Empty<CleanTempo>();

    /// <summary>The clean tempo a clean loop is cut at (one of <see cref="CleanTempos"/>). Defaults to the primary one,
    /// or, with none in the trap range, to the one <see cref="StretchTarget"/> is stretched from.</summary>
    [ObservableProperty]
    private CleanTempo? _chosenClean;

    /// <summary>Tempo of a stretched loop; pre-filled with the in-range tempo needing the smallest stretch.</summary>
    [ObservableProperty]
    private double _stretchTarget;

    /// <summary>The Stretch box; <see cref="ApplyStretchTargetCommand"/> applies what is typed.</summary>
    [ObservableProperty]
    private string _stretchTargetText = "";

    /// <summary>Preview and save the stretched loop instead of the clean one (clean is the default).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseClean))]
    private bool _useStretch;

    /// <summary>Pitch shift in semitones, -<see cref="MaxPitch"/> .. +<see cref="MaxPitch"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PitchText))]
    private int _pitch;

    /// <summary>"⚠ -10.5%" when stretching to <see cref="StretchTarget"/> changes the tempo by more than 8%, else empty.</summary>
    [ObservableProperty]
    private string _stretchWarning = "";

    [ObservableProperty]
    private IReadOnlyList<SuggestionRow> _suggestionRows = Array.Empty<SuggestionRow>();

    [ObservableProperty]
    private IReadOnlyList<CleanTempoRow> _cleanTempoRows = Array.Empty<CleanTempoRow>();

    /// <summary>e.g. "Bars 5–12 (8) · 0:06.9–0:20.1 · 8 FL bars at 146 BPM"; a hint with no selection.</summary>
    [ObservableProperty]
    private string _selectionText = "";

    public bool UseClean
    {
        get => !UseStretch;
        set => UseStretch = !value;
    }

    public string PitchText => Pitch == 0 ? "0 st" : Pitch.ToString("+0;-0", CultureInfo.InvariantCulture) + " st";

    /// <summary>
    /// Selects the bars between <paramref name="startSec"/> and <paramref name="endSec"/>: both ends snap to the
    /// nearest bar start (a click, start = end, selects the bar it falls in), at least 1 bar, inside the song. If any
    /// selected bar is unsteady, the grid is re-detected for the range (<see cref="SongSession.LocalGrid"/>) and the
    /// selection snaps to that instead. The bar count is then rounded up so the loop is whole FL bars (down, at the
    /// end of the song, to the most whole FL bars that fit).
    /// </summary>
    public void SelectRange(double startSec, double endSec)
    {
        var snapshot = Snapshot;
        var session = Session;
        if (snapshot is null || session is null || !double.IsFinite(startSec) || !double.IsFinite(endSec)) return;
        if (endSec < startSec) (startSec, endSec) = (endSec, startSec);

        var grid = snapshot.Grid;
        var (start, bars) = Snap(grid, startSec, endSec);
        var steady = snapshot.Analysis.SteadyBars;
        bool unsteady = false;
        for (int b = start; b < start + bars && !unsteady; b++) unsteady = b > steady.Length || !steady[b - 1];
        if (!unsteady)
        {
            SetSpan(new Span(grid, start, bars, LoopLabel.Custom, false), snapshot);
            return;
        }
        // A click (or a drag shorter than a bar) re-detects over the bars it snapped to.
        if (endSec - startSec < grid.BarSec) (startSec, endSec) = (grid.BarStartSec(start), grid.BarStartSec(start + bars));
        var local = session.LocalGrid(startSec, endSec, grid);
        var (ls, lb) = Snap(local, startSec, endSec);
        SetSpan(new Span(local, ls, lb, LoopLabel.Custom, true), snapshot);
    }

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

    /// <summary>The spec's "re-detect for selection": re-detects tempo, meter and downbeat over the selection's time
    /// range and snaps the selection to that local grid.</summary>
    [RelayCommand(CanExecute = nameof(CanRedetect))]
    private void RedetectSelection()
    {
        if (_span is not { } span || Session is not { } session || Snapshot is not { } snapshot || IsBusy) return;
        double a = span.Grid.BarStartSec(span.StartBar), b = span.Grid.BarStartSec(span.StartBar + span.Bars);
        var local = session.LocalGrid(a, b, snapshot.Grid);
        var (start, bars) = Snap(local, a, b);
        SetSpan(new Span(local, start, bars, span.Label, true), snapshot);
    }

    private bool CanRedetect() => Selection is not null && !IsBusy;

    /// <summary>Uses a clean tempo (and clean mode).</summary>
    [RelayCommand]
    private void ChooseClean(CleanTempo? tempo)
    {
        if (tempo is null) return;
        _refreshing = true;
        try
        {
            UseStretch = false;
            ChosenClean = tempo;
        }
        finally { _refreshing = false; }
        Refresh(Snapshot);
    }

    /// <summary>Applies the tempo typed in <see cref="StretchTargetText"/>.</summary>
    [RelayCommand]
    private void ApplyStretchTarget()
    {
        if (StretchTargetText == FormatNumber(StretchTarget)) return; // nothing new typed
        if (TryParseNumber(StretchTargetText, out double bpm) && bpm >= MinBpm && bpm <= MaxBpm)
        {
            ErrorMessage = "";
            StretchTarget = bpm;
            StretchTargetText = FormatNumber(bpm);
            return;
        }
        ErrorMessage = $"Type the tempo to stretch to in BPM, e.g. 150 (between {MinBpm} and {MaxBpm}).";
        StretchTargetText = FormatNumber(StretchTarget);
    }

    [RelayCommand]
    private void PitchUp() => Pitch = Math.Min(MaxPitch, Pitch + 1);

    [RelayCommand]
    private void PitchDown() => Pitch = Math.Max(-MaxPitch, Pitch - 1);

    partial void OnSnapshotChanged(SessionSnapshot? value)
    {
        Refresh(value);
        RebuildSuggestionRows();
    }

    partial void OnSelectionChanged(Selection? value) => RebuildSuggestionRows();

    partial void OnChosenCleanChanged(CleanTempo? value)
    {
        if (!_refreshing) Refresh(Snapshot);
    }

    partial void OnUseStretchChanged(bool value)
    {
        if (!_refreshing) Refresh(Snapshot);
    }

    partial void OnStretchTargetChanged(double value)
    {
        StretchTargetText = FormatNumber(value);
        if (!_refreshing) Refresh(Snapshot);
    }

    partial void OnPitchChanged(int value)
    {
        if (!_refreshing) Refresh(Snapshot);
    }

    /// <summary>A new song: no selection, preview off, default settings (chosen when its snapshot is shown).</summary>
    private void ResetLoopState(AudioClip song)
    {
        StopPreview();
        _songDurationSec = song.DurationSec;
        _songSamples = song.Length;
        _songSampleRate = song.SampleRate;
        _span = null;
        _noFitText = "";
        _refreshing = true;
        try
        {
            CleanTempos = Array.Empty<CleanTempo>(); // so the new song's tempos count as new and get the defaults
            ChosenClean = null;
            UseStretch = false;
            Pitch = 0;
        }
        finally { _refreshing = false; }
    }

    private void SetSpan(Span span, SessionSnapshot snapshot)
    {
        _span = span;
        Refresh(snapshot);
    }

    /// <summary>Bars [start, start + bars) of <paramref name="grid"/> nearest [a, b] (a = b: the bar a falls in),
    /// at least one, within the song's whole bars.</summary>
    private (int Start, int Bars) Snap(BeatGrid grid, double a, double b)
    {
        int last = Math.Max(1, grid.BarCount(_songDurationSec));
        int start = Math.Clamp(a == b ? grid.BarAt(a) : NearestBar(grid, a), 1, last);
        int end = Math.Clamp(a == b ? start + 1 : NearestBar(grid, b), start + 1, last + 1);
        return (start, end - start);
    }

    private static int NearestBar(BeatGrid grid, double sec)
    {
        double bars = Math.Round((sec - grid.FirstDownbeatSec) / grid.BarSec, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(bars + 1, int.MinValue / 2, int.MaxValue / 2);
    }

    /// <summary>
    /// Recomputes what follows from <paramref name="snapshot"/>, the selection and the tempo settings: the clean
    /// tempos (and, when they change, the default choice and stretch target), the stretch warning, the rounded
    /// <see cref="Selection"/>, the display text, and the preview.
    /// </summary>
    private void Refresh(SessionSnapshot? snapshot)
    {
        _refreshing = true;
        try
        {
            var span = snapshot is null ? null : _span;
            var grid = span is { Local: true } ? span.Grid : snapshot?.Grid;
            if (snapshot is null || grid is null)
            {
                CleanTempos = Array.Empty<CleanTempo>();
                ChosenClean = null;
                StretchWarning = "";
                _noFitText = "";
                Selection = null;
            }
            else
            {
                var tempos = span is { Local: true }
                    ? CleanTempoCalculator.Compute(grid, snapshot.TrapMin, snapshot.TrapMax)
                    : snapshot.CleanTempos;
                if (!tempos.SequenceEqual(CleanTempos))
                {
                    CleanTempos = tempos;
                    StretchTarget = CleanTempoCalculator.SuggestStretchTarget(tempos, snapshot.TrapMin, snapshot.TrapMax);
                    double target = StretchTarget;
                    ChosenClean = tempos.FirstOrDefault(t => t.Primary)
                                  ?? tempos.MinBy(t => Math.Abs(Math.Log(target / t.Bpm)));
                }
                var plan = CleanTempoCalculator.PlanStretch(grid, StretchTarget);
                StretchWarning = plan.Warn
                    ? $"⚠ {plan.PercentChange.ToString("+0.0;-0.0", CultureInfo.InvariantCulture)}%"
                    : "";
                var (selection, fits) = span is null ? (null, true) : Rounded(span);
                _noFitText = fits || selection is null
                    ? ""
                    : $"No whole FL bar from bar {selection.StartBar} fits before the end of the song at "
                      + $"{CleanTempoCalculator.FormatBpm(CutCleanBpm(selection.Grid) ?? 0)} BPM: start the selection earlier.";
                Selection = selection;
            }
        }
        finally { _refreshing = false; }

        CleanTempoRows = CleanTempos
            .Select(t => new CleanTempoRow(t, CleanTempoCalculator.FormatBpm(t.Bpm), t == ChosenClean,
                t.Primary ? "The best fit in your trap tempo range"
                : t.InRange ? "Also fits the song's bars exactly"
                : "Fits the song's bars exactly, but is outside your trap tempo range"))
            .ToList();
        SelectionText = DescribeSelection();
        RestartPreview();
    }

    /// <summary>The clean tempo the loop is cut at: <see cref="ChosenClean"/>, or when stretching, the clean tempo
    /// <see cref="LoopRenderer"/> stretches from.</summary>
    private double? CutCleanBpm(BeatGrid grid) =>
        UseStretch ? CleanTempoCalculator.PlanStretch(grid, StretchTarget).CleanBpm : ChosenClean?.Bpm;

    /// <summary>
    /// <paramref name="span"/> with its bar count rounded up to whole FL bars at the cut's clean tempo, as long as
    /// the cut fits in the file; else down to the most whole FL bars that fit (a clean tempo snapped to a whole BPM
    /// can make the cut run a few ms past the song bars, and so past the end of the file). <c>Fits</c> is false when
    /// not even one whole FL bar fits: the selection is then rounded up as picked, and can't be cut.
    /// </summary>
    private (Selection Selection, bool Fits) Rounded(Span span)
    {
        int bars = span.Bars;
        bool fits = true;
        if (CutCleanBpm(span.Grid) is double clean)
        {
            bool Whole(int n) => CleanTempoCalculator.IsWholeFlBars(span.Grid, n, clean);
            bool Ok(int n) => Whole(n) && FitsSong(span, n, clean);
            if (!Ok(bars))
            {
                int up = bars;
                while (!Whole(up) && up < span.Bars + 64) up++;
                int down = bars - 1;
                while (down >= 1 && !Ok(down)) down--;
                if (Ok(up)) bars = up;
                else if (down >= 1) bars = down;
                else (bars, fits) = (up, false);
            }
        }
        return (new Selection(span.Grid, span.StartBar, bars, span.Label, span.Local), fits);
    }

    /// <summary>Whether <paramref name="bars"/> song bars from the span's start, cut as whole FL bars at
    /// <paramref name="clean"/> (or stretched from it), lie inside the song's audio.</summary>
    private bool FitsSong(Span span, int bars, double clean) =>
        _songSampleRate <= 0 || LoopRenderer.FitsSource(
            new LoopRequest(span.Grid, span.StartBar, bars, UseStretch ? StretchTarget : clean, UseStretch, 0),
            _songSamples, _songSampleRate);

    private void RebuildSuggestionRows()
    {
        var snapshot = Snapshot;
        if (snapshot is null)
        {
            SuggestionRows = Array.Empty<SuggestionRow>();
            return;
        }
        var g = snapshot.Grid;
        var sel = Selection;
        SuggestionRows = snapshot.Suggestions
            .Select(s => new SuggestionRow(s, LabelText(s.Label), $"{s.Bars} bars",
                $"{FormatTime(g.BarStartSec(s.StartBar))}–{FormatTime(g.BarStartSec(s.StartBar + s.Bars))}",
                new string('★', s.Stars) + new string('☆', 5 - s.Stars) + (s.WeakSeam ? "  weak seam" : ""),
                sel is { LocalGrid: false } && sel.Grid == g && sel.StartBar == s.StartBar
                && sel.SongBars == s.Bars && sel.Label == s.Label))
            .ToList();
    }

    private string DescribeSelection()
    {
        if (Selection is not { } sel)
            return Snapshot is null ? "" : "Drag on the waveform to pick bars, or pick a suggested loop below.";
        var text = $"Bars {sel.StartBar}–{sel.StartBar + sel.SongBars - 1} ({sel.SongBars}) · "
                   + $"{FormatTime(sel.StartSec, tenths: true)}–{FormatTime(sel.EndSec, tenths: true)}";
        if (CutCleanBpm(sel.Grid) is double clean)
        {
            double flBars = CleanTempoCalculator.FlBars(sel.Grid, sel.SongBars, clean);
            text += UseStretch
                ? $" · {FormatNumber(flBars)} FL bars stretched to {FormatNumber(StretchTarget)} BPM"
                : $" · {FormatNumber(flBars)} FL bars at {CleanTempoCalculator.FormatBpm(clean)} BPM";
        }
        if (sel.LocalGrid)
            text += $" · local grid {sel.Grid.Bpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM {sel.Grid.BeatsPerBar}/4";
        if (_noFitText.Length > 0)
            text += " · too close to the end of the song for a whole FL bar";
        return text;
    }

    public static string LabelText(LoopLabel label) => label switch
    {
        LoopLabel.DarkCalm => "dark/calm",
        LoopLabel.FullLoud => "full/loud",
        LoopLabel.Sparse => "sparse",
        _ => "custom",
    };

    /// <summary>"1:19", or "1:19.4" with <paramref name="tenths"/>.</summary>
    private static string FormatTime(double sec, bool tenths = false)
    {
        sec = Math.Max(0, sec);
        if (tenths)
        {
            double t = Math.Round(sec, 1);
            return $"{(int)(t / 60)}:{(t % 60).ToString("00.0", CultureInfo.InvariantCulture)}";
        }
        int s = (int)Math.Round(sec);
        return $"{s / 60}:{s % 60:00}";
    }
}
