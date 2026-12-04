using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Controls;
using Flipbox.App.Services;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>
/// The main window's state: the loaded song, its grid header, tempo editing and the remembered settings.
/// Opening a song and changing the grid take seconds, so they run through the background runner while
/// <see cref="IsBusy"/> is set; every edit command is disabled (and ignored) until the running one finishes, so
/// edits never overlap. After a load or edit the view model reads <see cref="SongSession.Snapshot"/> once and
/// shows only that, so the header never mixes two grids. Call the public members on the UI thread.
/// <para>
/// The loop workflow lives here too: <see cref="Selection"/>, the clean tempo / stretch / pitch settings and the
/// looping preview. Dispose the view model to stop the preview and close the audio device.
/// </para>
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>Edits that would leave the tempo outside this range are refused.</summary>
    public const double MinBpm = 20, MaxBpm = 400;

    /// <summary>File types the Open dialog and the drop zone accept.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".mp3", ".wav", ".flac", ".m4a", ".aac" };

    private readonly SettingsStore _store;
    private readonly Func<Action, Task> _runInBackground;
    private readonly Action<Action> _runOnUi;
    private readonly Func<ILoopPlayer> _playerFactory;

    /// <param name="store">Where settings are loaded from and saved to.</param>
    /// <param name="runInBackground">Runs slow work off the UI thread; defaults to <see cref="Task.Run(Action)"/>.
    /// The view model awaits it, so results are applied on the caller's (UI) context.</param>
    /// <param name="runOnUi">Posts progress updates from the background work to the UI thread; defaults to the
    /// <see cref="SynchronizationContext"/> current at construction, or running inline when there is none.</param>
    /// <param name="playerFactory">Makes the preview player the first time a loop is previewed; defaults to a
    /// <see cref="PreviewPlayer"/> on the default audio device.</param>
    public MainViewModel(SettingsStore store, Func<Action, Task>? runInBackground = null, Action<Action>? runOnUi = null,
        Func<ILoopPlayer>? playerFactory = null)
    {
        _store = store;
        _playerFactory = playerFactory ?? (() => new PreviewPlayer());
        _runInBackground = runInBackground ?? (work => Task.Run(work));
        if (runOnUi is null)
        {
            var context = SynchronizationContext.Current;
            runOnUi = context is null ? ui => ui() : ui => context.Post(_ => ui(), null);
        }
        _runOnUi = runOnUi;
        _settings = store.Load();
        _trapMinText = FormatNumber(_settings.TrapMin);
        _trapMaxText = FormatNumber(_settings.TrapMax);
    }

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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSession))]
    private SongSession? _session;

    /// <summary>The state shown: one read of <see cref="SongSession.Snapshot"/>, taken after each load or change.</summary>
    [ObservableProperty]
    private SessionSnapshot? _snapshot;

    [ObservableProperty]
    private AppSettings _settings;

    /// <summary>e.g. "109.5 BPM · 3/4 · D minor (likely)"; empty with no song.</summary>
    [ObservableProperty]
    private string _headerText = "";

    /// <summary>File name and length, e.g. "Sir Alonne (Title).mp3 · 3:08".</summary>
    [ObservableProperty]
    private string _songInfo = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoad))]
    private bool _isBusy;

    /// <summary>What the background work is doing, while <see cref="IsBusy"/>.</summary>
    [ObservableProperty]
    private string _progressText = "";

    /// <summary>The tempo box: shows the current tempo, and <see cref="ApplyBpmTextCommand"/> applies what is typed.</summary>
    [ObservableProperty]
    private string _bpmText = "";

    [ObservableProperty]
    private string _trapMinText;

    [ObservableProperty]
    private string _trapMaxText;

    public bool HasSession => Session is not null;
    public bool HasError => ErrorMessage.Length > 0;
    /// <summary>A song can be opened (nothing is running).</summary>
    public bool CanLoad => !IsBusy;

    public static bool IsSupportedFile(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Opens and analyses <paramref name="path"/> in the background, reporting progress in <see cref="ProgressText"/>.
    /// On failure sets <see cref="ErrorMessage"/> and keeps the song that was open (if any). Ignored while busy.
    /// </summary>
    public async Task LoadAsync(string path)
    {
        if (IsBusy) return;
        ErrorMessage = "";
        IsBusy = true;
        ProgressText = "Opening the song";
        var (min, max) = (Settings.TrapMin, Settings.TrapMax);
        var progress = new UiProgress(text => _runOnUi(() => { if (IsBusy) ProgressText = text; }));
        try
        {
            SongSession? opened = null;
            WaveformPeaks? peaks = null;
            await _runInBackground(() =>
            {
                opened = SongSession.Open(path, min, max, progress);
                peaks = WaveformPeaks.Compute(opened.Clip);
            });
            // Publish the new song's state before Session itself, so a Session listener never sees the old song's.
            _gridEditedByUser = false;
            ResetLoopState(opened!.Clip.DurationSec);
            Peaks = peaks;
            Show(opened.Snapshot);
            SongInfo = $"{Path.GetFileName(path)} · {FormatDuration(opened.Clip.DurationSec)}";
            Session = opened;
        }
        catch (AudioLoadException e)
        {
            ErrorMessage = e.Message;
        }
        catch (Exception e)
        {
            ErrorMessage = $"Something went wrong analysing \"{Path.GetFileName(path)}\": {e.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressText = "";
        }
    }

    /// <summary>Uses [<paramref name="min"/>, <paramref name="max"/>] BPM as the trap tempo range from now on (for
    /// the open song's clean tempos and every later song) and saves it. An invalid range, or a call while a load or
    /// grid change is running, sets <see cref="ErrorMessage"/> and changes nothing.</summary>
    public void SetTrapRange(double min, double max)
    {
        if (IsBusy)
        {
            ErrorMessage = "Wait for the current update to finish, then set the trap tempo range again.";
            return;
        }
        if (!(min > 0) || !double.IsFinite(max) || !(max >= min))
        {
            ErrorMessage = "The trap tempo range needs a lowest tempo above 0 and a highest tempo at least as high.";
            return;
        }
        ErrorMessage = "";
        Settings = Settings with { TrapMin = min, TrapMax = max };
        TrapMinText = FormatNumber(min);
        TrapMaxText = FormatNumber(max);
        if (Session is { } session)
        {
            session.SetTrapRange(min, max);
            Show(session.Snapshot);
        }
        SaveSettings();
    }

    [RelayCommand(CanExecute = nameof(CanApplyTrapRange))]
    private void ApplyTrapRange()
    {
        if (TryParseNumber(TrapMinText, out double min) && TryParseNumber(TrapMaxText, out double max))
            SetTrapRange(min, max);
        else
            ErrorMessage = "Type the trap tempo range as two numbers, e.g. 120 and 170.";
    }

    private bool CanApplyTrapRange() => !IsBusy;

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

    [RelayCommand]
    private void DismissError() => ErrorMessage = "";

    private bool CanEdit() => Session is not null && !IsBusy;

    partial void OnSessionChanged(SongSession? value) => NotifyCommands();

    partial void OnIsBusyChanged(bool value) => NotifyCommands();

    private void NotifyCommands()
    {
        foreach (var c in new IRelayCommand[]
                 {
                     DoubleTempoCommand, HalveTempoCommand, ToggleMeterCommand, NudgeCommand, ShiftHalfBeatCommand,
                     SetBpmCommand, ApplyBpmTextCommand, SetDownbeatAtCommand, ApplyTrapRangeCommand,
                     RedetectSelectionCommand,
                 })
            c.NotifyCanExecuteChanged();
    }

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

    /// <summary>Shows <paramref name="snapshot"/> (one read of a session's state): Snapshot, header and tempo box.</summary>
    private void Show(SessionSnapshot? snapshot)
    {
        Snapshot = snapshot;
        HeaderText = snapshot is null ? "" : FormatHeader(snapshot, _gridEditedByUser);
        BpmText = snapshot is null ? "" : snapshot.Grid.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>"109.5 BPM · 3/4 · D minor (likely)", "key unclear" without a clear key, then " · check the grid"
    /// when the grid was detected with less than high confidence and the user hasn't edited it since
    /// (<paramref name="gridEditedByUser"/>: they have taken control, so the detection's confidence no longer applies).</summary>
    public static string FormatHeader(SessionSnapshot snapshot, bool gridEditedByUser = false)
    {
        var grid = snapshot.Grid;
        var key = snapshot.SongKey;
        var text = $"{grid.Bpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM · {grid.BeatsPerBar}/4 · "
                   + (key.Clear ? $"{key.DisplayName} (likely)" : "key unclear");
        return snapshot.Analysis.Confidence == Confidence.High || gridEditedByUser ? text : text + " · check the grid";
    }

    // --- Loop selection, tempo settings and preview -------------------------------------------------------------

    /// <summary>Pitch shift limits, in semitones.</summary>
    public const int MaxPitch = 12;

    private static readonly SoundTouchProcessor Processor = new();

    /// <summary>The selection as picked (snapped to bars, before rounding to whole FL bars): rounding is redone from
    /// it whenever the clean tempo or stretch setting changes, so a rounded-up selection can round back down.</summary>
    private sealed record Span(BeatGrid Grid, int StartBar, int Bars, LoopLabel Label, bool Local);

    /// <summary>What the preview plays: the loop request (and its source) and the click settings.</summary>
    private sealed record PreviewJob(AudioClip Clip, LoopRequest Request, bool Click);

    private Span? _span;
    private double _songDurationSec;
    /// <summary>Set while <see cref="Refresh"/> writes the tempo settings, so their change hooks don't re-enter it.</summary>
    private bool _refreshing;
    private ILoopPlayer? _player;
    /// <summary>The job playing or being rendered; null while the preview is off.</summary>
    private PreviewJob? _previewJob;
    private bool _previewLoopRunning;
    private bool _disposed;

    /// <summary>The song's waveform envelope (computed once per song).</summary>
    [ObservableProperty]
    private WaveformPeaks? _peaks;

    /// <summary>The loop to preview and save; null until the user picks one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayPreviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(RedetectSelectionCommand))]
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

    /// <summary>The preview is on: the selection loops, and every committed change re-renders it.</summary>
    [ObservableProperty]
    private bool _isPreviewOn;

    /// <summary>A preview render is running in the background.</summary>
    [ObservableProperty]
    private bool _isRendering;

    public bool UseClean
    {
        get => !UseStretch;
        set => UseStretch = !value;
    }

    public string PitchText => Pitch == 0 ? "0 st" : Pitch.ToString("+0;-0", CultureInfo.InvariantCulture) + " st";

    /// <summary>Preview plays a click on the beats at the target tempo (remembered).</summary>
    public bool ClickOn
    {
        get => Settings.ClickOn;
        set
        {
            if (value == Settings.ClickOn) return;
            Settings = Settings with { ClickOn = value };
            OnPropertyChanged();
            SaveSettings();
            RestartPreview();
        }
    }

    /// <summary>
    /// Selects the bars between <paramref name="startSec"/> and <paramref name="endSec"/>: both ends snap to the
    /// nearest bar start (a click, start = end, selects the bar it falls in), at least 1 bar, inside the song. If any
    /// selected bar is unsteady, the grid is re-detected for the range (<see cref="SongSession.LocalGrid"/>) and the
    /// selection snaps to that instead. The bar count is then rounded up so the loop is whole FL bars.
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
        var local = session.LocalGrid(startSec, endSec);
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
        var local = session.LocalGrid(a, b);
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

    /// <summary>Turns the preview on: renders the selection in the background and loops it.</summary>
    [RelayCommand(CanExecute = nameof(CanPreview))]
    private void PlayPreview()
    {
        if (Selection is null) return;
        IsPreviewOn = true;
        _previewJob = null; // render afresh even if this loop was playing
        RestartPreview();
    }

    private bool CanPreview() => Selection is not null;

    [RelayCommand]
    private void StopPreview()
    {
        IsPreviewOn = false;
        _previewJob = null;
        _player?.Stop();
    }

    /// <summary>
    /// The current loop rendered exactly as it will be saved: the selection's own grid and bars, at
    /// <see cref="ChosenClean"/> (clean) or <see cref="StretchTarget"/> (stretched), with <see cref="Pitch"/>.
    /// Null with no selection; on a render error sets <see cref="ErrorMessage"/> and returns null.
    /// Runs on the calling thread (a stretched 8-bar render takes most of a second).
    /// </summary>
    public RenderedLoop? RenderCurrent()
    {
        if (Session is not { } session || CurrentRequest() is not { } request) return null;
        try { return Render(session.Clip, request); }
        catch (ArgumentException e)
        {
            ErrorMessage = $"Couldn't make this loop: {e.Message}";
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopPreview();
        _player?.Dispose();
        _player = null;
    }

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
    private void ResetLoopState(double songDurationSec)
    {
        StopPreview();
        _songDurationSec = songDurationSec;
        _span = null;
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
                Selection = span is null ? null : Rounded(span);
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

    /// <summary><paramref name="span"/> with its bar count rounded up to whole FL bars at the cut's clean tempo
    /// (down instead if rounding up would run past the song's end, as long as that leaves at least one FL bar).</summary>
    private Selection Rounded(Span span)
    {
        int bars = span.Bars;
        if (CutCleanBpm(span.Grid) is double clean && !CleanTempoCalculator.IsWholeFlBars(span.Grid, bars, clean))
        {
            bool Whole(int n) => CleanTempoCalculator.IsWholeFlBars(span.Grid, n, clean);
            int up = bars;
            while (!Whole(up) && up < span.Bars + 64) up++;
            int down = bars;
            while (down > 0 && !Whole(down)) down--;
            int songBars = span.Grid.BarCount(_songDurationSec) - span.StartBar + 1;
            bars = up <= songBars || down < 1 ? up : down;
        }
        return new Selection(span.Grid, span.StartBar, bars, span.Label, span.Local);
    }

    private LoopRequest? CurrentRequest()
    {
        if (Selection is not { } sel) return null;
        if (UseStretch) return new LoopRequest(sel.Grid, sel.StartBar, sel.SongBars, StretchTarget, true, Pitch);
        return ChosenClean is { } clean
            ? new LoopRequest(sel.Grid, sel.StartBar, sel.SongBars, clean.Bpm, false, Pitch)
            : null;
    }

    private static RenderedLoop Render(AudioClip clip, LoopRequest request) => LoopRenderer.Render(clip, request, Processor);

    /// <summary>
    /// With the preview on, starts the current loop if it differs from the one playing: the old one stops at once,
    /// the new one renders in the background and starts when ready. Changes made during a render queue one more
    /// render of the latest state, so the slow render never runs for every keystroke.
    /// </summary>
    private void RestartPreview()
    {
        var job = IsPreviewOn && Session is { } session && CurrentRequest() is { } request
            ? new PreviewJob(session.Clip, request, ClickOn)
            : null;
        if (job is null)
        {
            // Off, or nothing to play any more (e.g. the selection is gone).
            if (_previewJob is not null) _player?.Stop();
            _previewJob = null;
            IsPreviewOn = false;
            return;
        }
        if (job == _previewJob) return;
        _previewJob = job;
        _player?.Stop();
        _ = RenderPreviewAsync();
    }

    private async Task RenderPreviewAsync()
    {
        if (_previewLoopRunning) return; // the running render picks up the latest job when it finishes
        _previewLoopRunning = true;
        IsRendering = true;
        try
        {
            while (_previewJob is { } job)
            {
                RenderedLoop? loop = null;
                Exception? error = null;
                try { await _runInBackground(() => loop = Render(job.Clip, job.Request)); }
                catch (Exception e) { error = e; }
                if (job != _previewJob) continue; // changed while rendering: render the latest state
                if (error is not null)
                {
                    ErrorMessage = $"Couldn't preview this loop: {error.Message}";
                    StopPreview();
                    break;
                }
                try
                {
                    if (_disposed) break;
                    _player ??= _playerFactory();
                    _player.Play(loop!, job.Request.TargetBpm, job.Click);
                }
                catch (Exception e)
                {
                    ErrorMessage = $"Couldn't play the preview: {e.Message}";
                    StopPreview();
                }
                break;
            }
        }
        finally
        {
            _previewLoopRunning = false;
            IsRendering = false;
        }
    }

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
                ? $" · {flBars:0.##} FL bars stretched to {FormatNumber(StretchTarget)} BPM"
                : $" · {flBars:0.##} FL bars at {CleanTempoCalculator.FormatBpm(clean)} BPM";
        }
        if (sel.LocalGrid)
            text += $" · local grid {sel.Grid.Bpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM {sel.Grid.BeatsPerBar}/4";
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

    private void SaveSettings()
    {
        try { _store.Save(Settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ErrorMessage = $"Couldn't save your settings to {_store.FilePath}: {e.Message}";
        }
    }

    private static string FormatDuration(double sec)
    {
        var t = TimeSpan.FromSeconds(Math.Floor(sec)); // like a media player: 3:08.6 shows as 3:08
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    private static string FormatNumber(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool TryParseNumber(string? text, out double value) =>
        double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value);

    /// <summary>Hands each report to a callback at once (<see cref="Progress{T}"/> would post it to the thread pool
    /// when constructed off the UI thread); the callback marshals it.</summary>
    private sealed class UiProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
