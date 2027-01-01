using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flipbox.App.Services;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.App.ViewModels;

/// <summary>The chop pads: the picked loop's chops, 16 at a time, to play and to leave out of a save.</summary>
public partial class MainViewModel
{
    /// <summary>The pads' keys, from the top left.</summary>
    public const string PadKeys = "1234QWERASDFZXCV";

    /// <summary>Bars in a pad's small waveform.</summary>
    private const int PadWaveBars = 14;

    /// <summary>How far a hit may move (e.g. by a stretch) and still count as the same one: half the least distance
    /// between two hits.</summary>
    private const double SameChopSec = 0.030;

    /// <summary>What is on the pads: the loop and how it is cut.</summary>
    private sealed record PadsJob(AudioClip Clip, LoopRequest Request, ChopMode Mode);

    /// <summary>The song bars picked. Chops are left out of these, so picking others starts afresh.</summary>
    private sealed record Section(BeatGrid Grid, int StartBar, int SongBars)
    {
        public double Seconds => Grid.BarSec * SongBars;
    }

    /// <summary>A loop's chops, with where each starts (0 to 1 through the loop) and its picture.</summary>
    private sealed record ChopSet(IReadOnlyList<AudioClip> Chops, IReadOnlyList<double> Starts, IReadOnlyList<double[]> Waves)
    {
        public static readonly ChopSet Empty = new(Array.Empty<AudioClip>(), Array.Empty<double>(), Array.Empty<double[]>());
        public int Count => Chops.Count;
    }

    private PadsJob? _padsJob;
    private bool _padsLoopRunning;
    private Section? _section;
    private ChopSet _chops = ChopSet.Empty;
    /// <summary>Where the chops left out start, 0 to 1 through the loop, for each way of cutting it. Kept by place and
    /// not by number: another tempo or pitch can add or lose a hit, which renumbers the ones after it.</summary>
    private readonly Dictionary<ChopMode, List<double>> _leftOut = new();
    /// <summary>The first pad's chop, counted from 0.</summary>
    private int _firstPad;
    private IPadPlayer? _padPlayer;
    private AudioClip? _playingChop;

    public IReadOnlyList<ChopPad> Pads { get; } = PadKeys.Select(key => new ChopPad(key)).ToList();

    /// <summary>How the loop is cut: at every beat, bar or hit.</summary>
    [ObservableProperty]
    private ChopMode _chopMode = ChopMode.Transient;

    /// <summary>Why the pads are empty; "" when they aren't.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPadNote))]
    private string _padNote = PickALoop;

    public bool HasPadNote => PadNote.Length > 0;

    private const string PickALoop = "Pick a loop to play its chops here.";

    /// <summary>The pads hold the loop as it is now. False while a change to it is still being made, when they show the
    /// chops from before the change and don't play.</summary>
    [ObservableProperty]
    private bool _arePadsReady;

    /// <summary>"1–16 of 52"; "" with no chops.</summary>
    [ObservableProperty]
    private string _padPageText = "";

    /// <summary>How many chops there are, after the name of the cut: " 52".</summary>
    [ObservableProperty]
    private string _chopCountText = "";

    /// <summary>"Save 50 chops".</summary>
    [ObservableProperty]
    private string _saveChopsText = "Save chops";

    /// <summary>More than one page of chops.</summary>
    public bool HasPadPages => _chops.Count > Pads.Count;

    [RelayCommand(CanExecute = nameof(HasNextPads))]
    private void NextPads() => TurnPage(1);

    [RelayCommand(CanExecute = nameof(HasPreviousPads))]
    private void PreviousPads() => TurnPage(-1);

    private bool HasNextPads() => _firstPad + Pads.Count < _chops.Count;
    private bool HasPreviousPads() => _firstPad > 0;

    private void TurnPage(int direction)
    {
        _firstPad += direction * Pads.Count;
        ShowPads();
    }

    /// <summary>Plays a pad's chop once, in place of the loop or chop playing. Left-out chops play too. An empty pad does nothing.</summary>
    public void PlayPad(ChopPad pad)
    {
        if (!pad.HasChop || !ArePadsReady || _disposed) return;
        StopPreview();
        var chop = _chops.Chops[pad.Number - 1];
        try
        {
            if (_padPlayer is null)
            {
                _padPlayer = _padPlayerFactory();
                _padPlayer.Finished += OnPadFinished;
                _padPlayer.Failed += OnPadPlayerFailed;
            }
            _padPlayer.Play(chop);
            _playingChop = chop;
        }
        catch (Exception e)
        {
            _playingChop = null;
            ErrorMessage = $"Couldn't play the chop: {e.Message}";
        }
        ShowPads();
    }

    /// <summary>Leaves a pad's chop out of the save, or puts it back.</summary>
    public void ToggleLeftOut(ChopPad pad)
    {
        if (!pad.HasChop || !ArePadsReady) return;
        if (!_leftOut.TryGetValue(ChopMode, out var places)) _leftOut[ChopMode] = places = new List<double>();
        int chop = pad.Number - 1;
        if (places.RemoveAll(place => ChopAt(_chops, place) == chop) == 0) places.Add(_chops.Starts[chop]);
        ShowPads();
    }

    private void StopPad()
    {
        _padPlayer?.Stop();
        if (_playingChop is null) return;
        _playingChop = null;
        ShowPads();
    }

    private void OnPadFinished(object? sender, AudioClip chop) => _runOnUi(() =>
    {
        if (_disposed || !ReferenceEquals(chop, _playingChop)) return; // another pad has taken over
        _playingChop = null;
        ShowPads();
    });

    private void OnPadPlayerFailed(object? sender, Exception e) => _runOnUi(() =>
    {
        if (_disposed) return;
        _playingChop = null;
        ErrorMessage = $"The chop stopped: {e.Message}";
        ShowPads();
    });

    private void ClosePads()
    {
        if (_padPlayer is not { } player) return;
        player.Finished -= OnPadFinished;
        player.Failed -= OnPadPlayerFailed;
        player.Dispose();
        _padPlayer = null;
    }

    partial void OnChopModeChanged(ChopMode value)
    {
        _firstPad = 0;
        RestartPads();
    }

    /// <summary>Puts the current loop's chops on the pads if they hold something else. They are made in the background;
    /// changes made meanwhile lead to one more round, for the latest state (as in the preview).</summary>
    private void RestartPads()
    {
        var section = Selection is { } sel ? new Section(sel.Grid, sel.StartBar, sel.SongBars) : null;
        if (section != _section)
        {
            _section = section;
            _leftOut.Clear();
            _firstPad = 0;
        }

        var job = Session is { } session && CurrentRequest() is { } request ? new PadsJob(session.Clip, request, ChopMode) : null;
        if (job is not null && job == _padsJob) return;
        _padsJob = job;
        StopPad();
        if (job is null)
        {
            EmptyPads(section is null ? PickALoop
                : _noFitText.Length > 0 ? _noFitText
                : "Choose a clean tempo, or turn on “Stretch to”, to play this loop's chops.");
            return;
        }
        ArePadsReady = false;
        _ = FillPadsAsync();
    }

    private async Task FillPadsAsync()
    {
        if (_padsLoopRunning) return; // the running one picks up the latest job when it finishes
        _padsLoopRunning = true;
        try
        {
            while (_padsJob is { } job)
            {
                ChopSet? made = null;
                Exception? error = null;
                var loop = LoopFor(job.Clip, job.Request);
                try { await _runInBackground(() => made = Chop(loop.Value, job.Request.Grid.BeatsPerBar, job.Mode)); }
                catch (Exception e) { error = e; }
                if (job != _padsJob) continue;
                if (error is not null)
                {
                    ForgetLoop(loop);
                    _padsJob = null; // so the same loop is tried again when it is next picked
                    EmptyPads($"Couldn't make this loop's chops: {RenderErrorText(error)}");
                    return;
                }
                _chops = made!;
                PadNote = "";
                ArePadsReady = true;
                ShowPads();
                return;
            }
        }
        finally { _padsLoopRunning = false; }
    }

    private void EmptyPads(string why)
    {
        _chops = ChopSet.Empty;
        ArePadsReady = false;
        PadNote = why;
        ShowPads();
    }

    private static ChopSet Chop(RenderedLoop loop, int beatsPerBar, ChopMode mode)
    {
        var chops = ChopRenderer.Render(loop, beatsPerBar, mode);
        // The chops follow each other without gaps, so each starts where the ones before it end.
        var starts = new double[chops.Count];
        long at = 0;
        for (int i = 0; i < chops.Count; at += chops[i++].Length) starts[i] = (double)at / loop.Raw.Length;
        var waves = chops.Select(chop => Loudness(chop, PadWaveBars)).ToArray();
        double loudest = waves.SelectMany(w => w).DefaultIfEmpty(0).Max();
        if (loudest > 0)
            foreach (var wave in waves) // the square root, or the tail of a hit and every quiet chop would be dots
                for (int b = 0; b < wave.Length; b++) wave[b] = Math.Sqrt(wave[b] / loudest);
        return new ChopSet(chops, starts, waves);
    }

    /// <summary>The RMS of each of <paramref name="bars"/> equal parts of <paramref name="clip"/>.</summary>
    private static double[] Loudness(AudioClip clip, int bars)
    {
        var levels = new double[bars];
        for (int b = 0; b < bars; b++)
        {
            int from = (int)((long)b * clip.Length / bars), to = Math.Max(from + 1, (int)((b + 1L) * clip.Length / bars));
            to = Math.Min(to, clip.Length);
            double sum = 0;
            foreach (var ch in clip.Channels)
                for (int i = from; i < to; i++) sum += (double)ch[i] * ch[i];
            levels[b] = to > from ? Math.Sqrt(sum / ((to - from) * clip.ChannelCount)) : 0;
        }
        return levels;
    }

    /// <summary>The chop that starts at <paramref name="place"/>, give or take <see cref="SameChopSec"/>; -1 if none does.</summary>
    private int ChopAt(ChopSet set, double place)
    {
        double near = SameChopSec / Math.Max(SameChopSec, _section?.Seconds ?? 0);
        int best = -1;
        for (int i = 0; i < set.Count; i++)
        {
            double off = Math.Abs(set.Starts[i] - place);
            if (off <= near) (best, near) = (i, off);
        }
        return best;
    }

    /// <summary>The chops of <paramref name="set"/> left out, counted from 0.</summary>
    private HashSet<int> LeftOut(ChopSet set, ChopMode mode) =>
        _leftOut.TryGetValue(mode, out var places) ? places.Select(p => ChopAt(set, p)).Where(i => i >= 0).ToHashSet() : new();

    /// <summary>Brings the pads, and every text about them, up to date with the chops, the page and what is left out.</summary>
    private void ShowPads()
    {
        int count = _chops.Count;
        if (_firstPad >= count) _firstPad = Math.Max(0, (count - 1) / Pads.Count * Pads.Count);
        var leftOut = LeftOut(_chops, ChopMode);
        for (int p = 0; p < Pads.Count; p++)
        {
            int i = _firstPad + p;
            bool has = i < count;
            var pad = Pads[p];
            pad.Number = has ? i + 1 : 0;
            pad.Wave = has ? _chops.Waves[i] : Array.Empty<double>();
            pad.IsLeftOut = has && leftOut.Contains(i);
            pad.IsPlaying = has && ReferenceEquals(_chops.Chops[i], _playingChop);
        }
        PadPageText = count == 0 ? "" : $"{_firstPad + 1}–{Math.Min(count, _firstPad + Pads.Count)} of {count}";
        ChopCountText = count == 0 ? "" : $" {count}";
        int kept = count - leftOut.Count;
        SaveChopsText = count == 0 ? "Save chops" : kept == 1 ? "Save 1 chop" : $"Save {kept} chops";
        OnPropertyChanged(nameof(HasPadPages));
        NextPadsCommand.NotifyCanExecuteChanged();
        PreviousPadsCommand.NotifyCanExecuteChanged();
        SaveChopsCommand.NotifyCanExecuteChanged();
    }
}
