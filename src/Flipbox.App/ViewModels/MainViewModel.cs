using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Services;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>
/// The main window's state: the loaded song, its grid header, tempo editing and the remembered settings.
/// Opening a song and changing the grid take seconds, so they run through the background runner while
/// <see cref="IsBusy"/> is set; every edit command is disabled (and ignored) until the running one finishes, so
/// edits never overlap. After a load or edit the view model reads <see cref="SongSession.Snapshot"/> once and
/// shows only that, so the header never mixes two grids. Call the public members on the UI thread.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    /// <summary>Edits that would leave the tempo outside this range are refused.</summary>
    public const double MinBpm = 20, MaxBpm = 400;

    /// <summary>File types the Open dialog and the drop zone accept.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".mp3", ".wav", ".flac", ".m4a", ".aac" };

    private readonly SettingsStore _store;
    private readonly Func<Action, Task> _runInBackground;
    private readonly Action<Action> _runOnUi;

    /// <param name="store">Where settings are loaded from and saved to.</param>
    /// <param name="runInBackground">Runs slow work off the UI thread; defaults to <see cref="Task.Run(Action)"/>.
    /// The view model awaits it, so results are applied on the caller's (UI) context.</param>
    /// <param name="runOnUi">Posts progress updates from the background work to the UI thread; defaults to the
    /// <see cref="SynchronizationContext"/> current at construction, or running inline when there is none.</param>
    public MainViewModel(SettingsStore store, Func<Action, Task>? runInBackground = null, Action<Action>? runOnUi = null)
    {
        _store = store;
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
            await _runInBackground(() => opened = SongSession.Open(path, min, max, progress));
            // Publish the new song's state before Session itself, so a Session listener never sees the old song's.
            _gridEditedByUser = false;
            Show(opened!.Snapshot);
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
        // The re-snap hook runs first, while Snapshot still shows the old grid, so state kept by bar number is
        // re-derived before anything bound to Snapshot sees the new grid.
        GridChanged?.Invoke(this, new GridChangedEventArgs(old, snapshot.Grid, snapshot));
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
