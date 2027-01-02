using System.Diagnostics;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Controls;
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
/// <para>
/// The class is split by responsibility: this file (song loading, header, settings), <c>.Grid</c> (grid edits and
/// re-snapping), <c>.Selection</c> (selection and loop settings), <c>.Loops</c> (the suggested-loops list),
/// <c>.KeyMatch</c> (fitting the song to the beat's key), <c>.Preview</c> (rendering and playback), <c>.Pads</c> (the
/// chop pads) and <c>.Export</c> (saving and dragging out loops and chops, and the output folder).
/// Dispose the view model to stop playing and close the audio device.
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
    private readonly Func<IPadPlayer> _padPlayerFactory;
    private readonly Action<string> _openFolder;

    /// <param name="store">Where settings are loaded from and saved to.</param>
    /// <param name="runInBackground">Runs slow work off the UI thread; defaults to <see cref="Task.Run(Action)"/>.
    /// The view model awaits it, so results are applied on the caller's (UI) context.</param>
    /// <param name="runOnUi">Posts progress updates from the background work to the UI thread; defaults to the
    /// <see cref="SynchronizationContext"/> current at construction, or running inline when there is none.</param>
    /// <param name="playerFactory">Makes the preview player the first time a loop is previewed; defaults to a
    /// <see cref="PreviewPlayer"/> on the default audio device.</param>
    /// <param name="openFolder">Shows a folder to the user; defaults to File Explorer.</param>
    /// <param name="padPlayerFactory">Makes the chop player the first time a pad is played; defaults to a
    /// <see cref="PadPlayer"/> on the default audio device.</param>
    public MainViewModel(SettingsStore store, Func<Action, Task>? runInBackground = null, Action<Action>? runOnUi = null,
        Func<ILoopPlayer>? playerFactory = null, Action<string>? openFolder = null, Func<IPadPlayer>? padPlayerFactory = null)
    {
        _store = store;
        _playerFactory = playerFactory ?? (() => new PreviewPlayer());
        _padPlayerFactory = padPlayerFactory ?? (() => new PadPlayer());
        _openFolder = openFolder
                      ?? (folder => Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose());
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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSession))]
    private SongSession? _session;

    /// <summary>The state shown: one read of <see cref="SongSession.Snapshot"/>, taken after each load or change.</summary>
    [ObservableProperty]
    private SessionSnapshot? _snapshot;

    [ObservableProperty]
    private AppSettings _settings;

    /// <summary>The tempo, meter and key as shown in large type; null with no song.</summary>
    [ObservableProperty]
    private SongFacts? _facts;

    /// <summary><see cref="Facts"/> as one line for screen readers, e.g. "109.5 BPM · 3/4 · D minor (likely)"; empty with no song.</summary>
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
    [NotifyPropertyChangedFor(nameof(CanDragTiles))]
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
    /// The preview stops as the load starts (the old song shouldn't play, or finish a render, during the load).
    /// </summary>
    public async Task LoadAsync(string path)
    {
        if (IsBusy) return;
        StopPreview();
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
            ResetLoopState(opened!.Clip);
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

    [RelayCommand]
    private void DismissError() => ErrorMessage = "";

    partial void OnSessionChanged(SongSession? value) => NotifyCommands();

    partial void OnIsBusyChanged(bool value) => NotifyCommands();

    private void NotifyCommands()
    {
        foreach (var c in new IRelayCommand[]
                 {
                     DoubleTempoCommand, HalveTempoCommand, ToggleMeterCommand, NudgeCommand, ShiftHalfBeatCommand,
                     SetBpmCommand, ApplyBpmTextCommand, SetDownbeatAtCommand, ApplyTrapRangeCommand,
                     RedetectSelectionCommand, SaveLoopCommand, SaveChopsCommand,
                 })
            c.NotifyCanExecuteChanged();
    }

    /// <summary>Shows <paramref name="snapshot"/> (one read of a session's state): Snapshot, facts, header and tempo box.</summary>
    private void Show(SessionSnapshot? snapshot)
    {
        Snapshot = snapshot;
        Facts = snapshot is null ? null : SongFacts.From(snapshot, _gridEditedByUser);
        HeaderText = Facts?.HeaderText ?? "";
        BpmText = snapshot is null ? "" : snapshot.Grid.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>The song's waveform envelope (computed once per song).</summary>
    [ObservableProperty]
    private WaveformPeaks? _peaks;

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
