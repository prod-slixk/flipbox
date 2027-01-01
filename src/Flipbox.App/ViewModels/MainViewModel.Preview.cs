using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Services;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.App.ViewModels;

/// <summary>The looping preview: render jobs in the background, the player, and <see cref="RenderCurrent"/>.</summary>
public partial class MainViewModel
{
    private static readonly SoundTouchProcessor Processor = new();

    /// <summary>What the preview plays: the loop request (and its source) and the click settings.</summary>
    private sealed record PreviewJob(AudioClip Clip, LoopRequest Request, bool Click);

    private ILoopPlayer? _player;
    /// <summary>The job playing or being rendered; null while the preview is off.</summary>
    private PreviewJob? _previewJob;
    private bool _previewLoopRunning;
    private bool _disposed;
    /// <summary>Plays started so far, to tell a failure of the current play from one of a replaced play.</summary>
    private int _playCount;

    /// <summary>The preview is on: the selection loops, and every committed change re-renders it.</summary>
    [ObservableProperty]
    private bool _isPreviewOn;

    /// <summary>A preview render is running in the background.</summary>
    [ObservableProperty]
    private bool _isRendering;

    /// <summary>The loop can be heard: the preview is on and has finished rendering.</summary>
    public bool IsLoopPlaying => IsPreviewOn && !IsRendering;

    /// <summary>How far through the loop the preview is, 0 to 1; 0 while nothing plays. Changes all the time without
    /// notifying: read it once per frame.</summary>
    public double LoopProgress => IsLoopPlaying && _player is { } player ? player.Progress : 0;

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

    /// <summary>Turns the preview on: renders the selection in the background and loops it.</summary>
    [RelayCommand(CanExecute = nameof(CanPreview))]
    private void PlayPreview()
    {
        if (Selection is null || ShowNoFit()) return;
        StopPad();
        IsPreviewOn = true;
        _previewJob = null; // render afresh even if this loop was playing
        RestartPreview();
    }

    private bool CanPreview() => Selection is not null;

    /// <summary>Stops the preview if it is on, else starts it (if there is a selection to play).</summary>
    public void TogglePreview()
    {
        if (IsPreviewOn) StopPreview();
        else PlayPreview();
    }

    /// <summary>With a selection that can't be cut before the end of the song, says why in
    /// <see cref="ErrorMessage"/> and returns true.</summary>
    private bool ShowNoFit()
    {
        if (Selection is null || _noFitText.Length == 0) return false;
        ErrorMessage = _noFitText;
        return true;
    }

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
    /// Null with no selection; on a render error, or a selection that can't be cut before the end of the song, sets
    /// <see cref="ErrorMessage"/> and returns null.
    /// Runs on the calling thread (a stretched 8-bar render takes most of a second).
    /// </summary>
    public RenderedLoop? RenderCurrent()
    {
        if (ShowNoFit()) return null;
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
        ClosePads();
        if (_player is { } player)
        {
            player.Failed -= OnPlayerFailed;
            player.Dispose();
        }
        _player = null;
    }

    /// <summary>The loop to render; null with no selection, no clean tempo chosen, or a selection that can't be cut
    /// before the end of the song (<see cref="_noFitText"/>).</summary>
    private LoopRequest? CurrentRequest()
    {
        if (Selection is not { } sel || _noFitText.Length > 0) return null;
        if (UseStretch) return new LoopRequest(sel.Grid, sel.StartBar, sel.SongBars, StretchTarget, true, Pitch);
        return ChosenClean is { } clean
            ? new LoopRequest(sel.Grid, sel.StartBar, sel.SongBars, clean.Bpm, false, Pitch)
            : null;
    }

    private static RenderedLoop Render(AudioClip clip, LoopRequest request) => LoopRenderer.Render(clip, request, Processor);

    /// <summary>The loop last asked for. The preview, the pads and a save all need the same one, and a stretched loop takes
    /// most of a second, so whoever comes first makes it and the others wait for it.</summary>
    private (AudioClip Clip, LoopRequest Request, Lazy<RenderedLoop> Loop)? _latestLoop;

    /// <summary>Get its <c>Value</c> in the background. Call on the UI thread.</summary>
    private Lazy<RenderedLoop> LoopFor(AudioClip clip, LoopRequest request)
    {
        if (_latestLoop is { } latest && ReferenceEquals(latest.Clip, clip) && latest.Request == request) return latest.Loop;
        var loop = new Lazy<RenderedLoop>(() => Render(clip, request));
        _latestLoop = (clip, request, loop);
        return loop;
    }

    /// <summary>After a failure, so the next try starts over instead of failing the same way.</summary>
    private void ForgetLoop(Lazy<RenderedLoop> loop)
    {
        if (_latestLoop is { } latest && ReferenceEquals(latest.Loop, loop)) _latestLoop = null;
    }

    /// <summary>
    /// Why a render (or save) failed, for the error banner. SoundTouch.Net.dll is loaded only when a loop is first
    /// stretched or pitch-shifted, and if it is missing or broken the runtime's exception has an empty message (only
    /// its FileName says which assembly), so that case is named. Other exceptions give their message, or their type.
    /// </summary>
    public static string RenderErrorText(Exception e)
    {
        var file = e switch
        {
            FileNotFoundException f => f.FileName,
            FileLoadException l => l.FileName,
            BadImageFormatException b => b.FileName,
            _ => null,
        };
        if (file?.StartsWith("SoundTouch.Net", StringComparison.OrdinalIgnoreCase) == true)
            return "SoundTouch.Net.dll, which stretching and pitch shifting need, is missing or can't be loaded. "
                   + "It has to be next to Flipbox.exe.";
        return string.IsNullOrWhiteSpace(e.Message) ? e.GetType().Name : e.Message;
    }

    /// <summary>
    /// The player stopped on its own (e.g. the audio device was unplugged): show why and turn the preview off. The
    /// event may come from any thread, so the handling is posted to the UI thread; a failure of a play that has
    /// since been replaced is ignored.
    /// </summary>
    private void OnPlayerFailed(object? sender, Exception e)
    {
        int failedPlay = Volatile.Read(ref _playCount);
        _runOnUi(() =>
        {
            if (_disposed || failedPlay != _playCount || !IsPreviewOn) return;
            ErrorMessage = $"The preview stopped: {e.Message}";
            StopPreview();
        });
    }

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
                // The mix (interleave + click) touches every sample too, so it is built in the background as well:
                // only opening and starting the device happen on the UI thread.
                PreviewMix? mix = null;
                Exception? error = null;
                var loop = LoopFor(job.Clip, job.Request);
                try
                {
                    await _runInBackground(() => mix = PreviewMix.Build(loop.Value, job.Request.TargetBpm, job.Click));
                }
                catch (Exception e) { error = e; }
                if (job != _previewJob) continue; // changed while rendering: render the latest state
                if (error is not null)
                {
                    ForgetLoop(loop);
                    ErrorMessage = $"Couldn't preview this loop: {RenderErrorText(error)}";
                    StopPreview();
                    break;
                }
                try
                {
                    if (_disposed) break;
                    if (_player is null)
                    {
                        _player = _playerFactory();
                        _player.Failed += OnPlayerFailed;
                    }
                    _playCount++;
                    _player.Play(mix!);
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
}
