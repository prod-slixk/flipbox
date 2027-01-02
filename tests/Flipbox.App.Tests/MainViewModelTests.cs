using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly List<string> _temp = new();

    public void Dispose()
    {
        foreach (var p in _temp) File.Delete(p);
    }

    private string TempPath(string ext = ".json")
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ext);
        _temp.Add(p);
        return p;
    }

    private string TempWav(AudioClip clip)
    {
        var p = TempPath(".wav");
        WavWriter.Write24(p, clip);
        return p;
    }

    /// <summary>Background runner that does the work at once, so a command has finished when Execute returns.</summary>
    private static Task Inline(Action work)
    {
        try { work(); return Task.CompletedTask; }
        catch (Exception e) { return Task.FromException(e); }
    }

    private MainViewModel NewVm(string? settingsPath = null) =>
        new(new SettingsStore(settingsPath ?? TempPath()), Inline, ui => ui());

    private async Task<MainViewModel> Loaded(double bpm, int beatsPerBar)
    {
        var vm = NewVm();
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(bpm, beatsPerBar, 0.37, 60)));
        Assert.NotNull(vm.Session);
        return vm;
    }

    [Fact]
    public async Task Load_SetsHeader()
    {
        // The default runner: Open really runs on the thread pool.
        var vm = new MainViewModel(new SettingsStore(TempPath()));
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(95, 3, 0.37, 60)));
        Assert.StartsWith("95 BPM · 3/4 · ", vm.HeaderText);
        Assert.False(vm.IsBusy);
        Assert.Equal("", vm.ErrorMessage);
    }

    [Fact]
    public async Task Load_SetsTheFactsLine()
    {
        var vm = await Loaded(95, 3);
        Assert.Equal("95", vm.Facts!.Bpm);
        Assert.Equal("3/4", vm.Facts.Meter);
    }

    [Fact]
    public async Task Load_FractionalTempo_ShowsOneDecimal()
    {
        var vm = NewVm();
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(109.5, 3, 0.028, 40)));
        Assert.StartsWith("109.5 BPM · 3/4 · ", vm.HeaderText);
        Assert.Equal(vm.Session!.Grid.Bpm, double.Parse(vm.BpmText, System.Globalization.CultureInfo.InvariantCulture), 2);
    }

    [Fact]
    public async Task Load_NoTempoAndNoKey_HeaderSaysUnclearAndCheckTheGrid()
    {
        var vm = NewVm();
        await vm.LoadAsync(TempWav(TestSignals.Silence(10)));
        Assert.Equal("120 BPM · 4/4 · key unclear · check the grid", vm.HeaderText);
    }

    [Fact]
    public async Task Load_ShowsProgressWhileBusy_AndSongInfo()
    {
        var vm = NewVm();
        var seen = new List<(string Text, bool Busy)>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ProgressText)) seen.Add((vm.ProgressText, vm.IsBusy));
        };
        var path = TempWav(TestSignals.ClickTrack(120, 4, 0.37, 65));
        await vm.LoadAsync(path);

        Assert.Contains(("Decoding audio", true), seen);
        Assert.Contains(("Finding loops and key", true), seen);
        Assert.False(vm.IsBusy);
        Assert.Equal($"{Path.GetFileName(path)} · 1:05", vm.SongInfo);
        Assert.Same(vm.Session!.Snapshot, vm.Snapshot);
    }

    [Fact]
    public async Task Load_BadFile_SetsErrorMessage()
    {
        var path = TempPath(".mp3");
        File.WriteAllText(path, "this is not audio");
        var vm = NewVm();
        await vm.LoadAsync(path);
        Assert.NotEqual("", vm.ErrorMessage);
        Assert.True(vm.HasError);
        Assert.Null(vm.Session);
        Assert.Equal("", vm.HeaderText);
        Assert.False(vm.IsBusy);
        Assert.False(vm.DoubleTempoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Load_UsesTheSavedTrapRange()
    {
        var settingsPath = TempPath();
        new SettingsStore(settingsPath).Save(AppSettings.Default with { TrapMin = 60, TrapMax = 100 });
        var vm = NewVm(settingsPath);
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(95, 4, 0.37, 20)));
        Assert.Equal((60.0, 100.0), (vm.Snapshot!.TrapMin, vm.Snapshot.TrapMax));
        Assert.Equal(("60", "100"), (vm.TrapMinText, vm.TrapMaxText));
    }

    [Fact]
    public async Task EditCommands_ChangeTheGrid()
    {
        var vm = await Loaded(95, 4);
        vm.DoubleTempoCommand.Execute(null); Assert.Equal(190, vm.Session!.Grid.Bpm, 1);
        vm.ToggleMeterCommand.Execute(null); Assert.Equal(3, vm.Session.Grid.BeatsPerBar);
        vm.SetTrapRange(130, 160); Assert.Equal(130, vm.Settings.TrapMin);
        double d = vm.Session.Grid.FirstDownbeatSec; vm.NudgeCommand.Execute(10.0); Assert.Equal(d + 0.010, vm.Session.Grid.FirstDownbeatSec, 6);
    }

    [Fact]
    public async Task HalveTempo_SetBpm_ToggleBack_SetDownbeatAt()
    {
        var vm = await Loaded(95, 4);
        vm.HalveTempoCommand.Execute(null); Assert.Equal(47.5, vm.Session!.Grid.Bpm, 1);
        vm.SetBpmCommand.Execute(140.0); Assert.Equal(140, vm.Session.Grid.Bpm);
        Assert.Equal("140", vm.BpmText);
        Assert.StartsWith("140 BPM · 4/4", vm.HeaderText);
        vm.ToggleMeterCommand.Execute(null); vm.ToggleMeterCommand.Execute(null);
        Assert.Equal(4, vm.Session.Grid.BeatsPerBar);

        var g = vm.Session.Grid; // 140 BPM 4/4: 1.714 s bars
        vm.SetDownbeatAtCommand.Execute(10.5);
        Assert.Equal(10.5 - Math.Floor(10.5 / g.BarSec) * g.BarSec, vm.Session.Grid.FirstDownbeatSec, 9);
        Assert.Equal((140.0, 4), (vm.Session.Grid.Bpm, vm.Session.Grid.BeatsPerBar));
    }

    /// <summary>Regression: the bar lines came back two beats off, and the picked loop moved with them.</summary>
    [Fact]
    public async Task DoublingAndHalvingTheTempo_BringsTheBarLinesAndTheLoopBack()
    {
        var vm = await Loaded(95, 4);
        vm.SetDownbeatAtCommand.Execute(0.37 + 2 * vm.Session!.Grid.BeatSec); // late in the first bar
        var grid = vm.Session.Grid;
        vm.SelectRange(grid.BarStartSec(5), grid.BarStartSec(9));
        double start = vm.Selection!.StartSec;

        vm.DoubleTempoCommand.Execute(null);
        vm.HalveTempoCommand.Execute(null);

        Assert.Equal(grid, vm.Session.Grid);
        Assert.Equal(start, vm.Selection!.StartSec, 9);
        Assert.Equal(4, vm.Selection.SongBars);
    }

    /// <summary>The beat clicked is bar 1's, whatever the tempo or meter is set to afterwards.</summary>
    [Fact]
    public async Task ADownbeatThatWasSet_StaysOne_WhenTheTempoOrMeterChanges()
    {
        var vm = await Loaded(95, 4);
        const double clicked = 31.3;
        void IsOnABarLine()
        {
            var g = vm.Session!.Grid;
            Assert.Equal(clicked, g.BarStartSec((int)Math.Round((clicked - g.FirstDownbeatSec) / g.BarSec) + 1), 6);
        }

        vm.DoubleTempoCommand.Execute(null);
        vm.SetDownbeatAtCommand.Execute(clicked);
        IsOnABarLine();
        vm.HalveTempoCommand.Execute(null);
        IsOnABarLine();
        vm.SetBpmCommand.Execute(97.0);
        IsOnABarLine();
        vm.ToggleMeterCommand.Execute(null);
        IsOnABarLine();
    }

    [Fact]
    public async Task ApplyBpmText_ParsesDotOrComma_AndRejectsNonsense()
    {
        var vm = await Loaded(95, 4);
        vm.BpmText = "109,5";
        vm.ApplyBpmTextCommand.Execute(null);
        Assert.Equal(109.5, vm.Session!.Grid.Bpm);
        Assert.Equal("", vm.ErrorMessage);

        foreach (var bad in new[] { "abc", "0", "-90", "5000", "" })
        {
            vm.BpmText = bad;
            vm.ApplyBpmTextCommand.Execute(null);
            Assert.Equal(109.5, vm.Session.Grid.Bpm);
            Assert.NotEqual("", vm.ErrorMessage);
            vm.DismissErrorCommand.Execute(null);
            Assert.Equal("", vm.ErrorMessage);
        }
    }

    [Fact]
    public async Task ShiftHalfBeat_MovesTheDownbeatHalfABeat_FoldedIntoTheFirstBar()
    {
        var vm = await Loaded(120, 4); // ~0.5 s beats, ~2 s bars, downbeat ~0.37 s
        var g = vm.Session!.Grid;
        double d = g.FirstDownbeatSec, half = g.BeatSec / 2;
        Assert.InRange(d, half + 0.01, g.BarSec - 3 * half); // so the steps below fold only where intended
        vm.ShiftHalfBeatCommand.Execute(1); Assert.Equal(d + half, vm.Session.Grid.FirstDownbeatSec, 9);
        vm.ShiftHalfBeatCommand.Execute(-1); Assert.Equal(d, vm.Session.Grid.FirstDownbeatSec, 9);
        vm.ShiftHalfBeatCommand.Execute(-1); Assert.Equal(d - half, vm.Session.Grid.FirstDownbeatSec, 9);
        vm.ShiftHalfBeatCommand.Execute(-1); // past 0 s: folds a whole bar later
        Assert.Equal(d - 2 * half + g.BarSec, vm.Session.Grid.FirstDownbeatSec, 9);
        Assert.Equal((g.Bpm, g.BeatsPerBar), (vm.Session.Grid.Bpm, vm.Session.Grid.BeatsPerBar));
    }

    [Fact]
    public async Task GridChanged_IsRaisedAfterEachEdit_WithOldAndNewGrid()
    {
        var vm = await Loaded(95, 4);
        var events = new List<GridChangedEventArgs>();
        vm.GridChanged += (_, e) => events.Add(e);
        var before = vm.Session!.Grid;

        vm.DoubleTempoCommand.Execute(null);

        var e = Assert.Single(events);
        Assert.Equal(before, e.OldGrid);
        Assert.Equal(vm.Session.Grid, e.NewGrid);
        Assert.Same(vm.Snapshot, e.Snapshot);
    }

    [Fact]
    public async Task Load_PublishesSnapshotAndHeaderBeforeSession()
    {
        var vm = await Loaded(95, 4); // a first song, so stale state would be visible
        var order = new List<string>();
        string? headerWhenSessionChanged = null;
        vm.PropertyChanged += (_, e) =>
        {
            order.Add(e.PropertyName!);
            if (e.PropertyName == nameof(MainViewModel.Session))
            {
                headerWhenSessionChanged = vm.HeaderText;
                Assert.Same(vm.Session!.Snapshot, vm.Snapshot);
            }
        };

        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(109.5, 3, 0.028, 40)));

        Assert.True(order.IndexOf(nameof(MainViewModel.Snapshot)) < order.IndexOf(nameof(MainViewModel.Session)));
        Assert.True(order.IndexOf(nameof(MainViewModel.HeaderText)) < order.IndexOf(nameof(MainViewModel.Session)));
        Assert.StartsWith("109.5 BPM · 3/4", headerWhenSessionChanged);
    }

    [Fact]
    public async Task Edit_RaisesGridChangedBeforeSnapshotChanges()
    {
        var vm = await Loaded(95, 4);
        var oldSnapshot = vm.Snapshot;
        var order = new List<string>();
        vm.GridChanged += (_, e) =>
        {
            order.Add("GridChanged");
            Assert.Same(oldSnapshot, vm.Snapshot); // the re-snap hook runs while the old state is still shown
            Assert.Equal(e.NewGrid, e.Snapshot.Grid);
        };
        vm.PropertyChanged += (_, e) => order.Add(e.PropertyName!);

        vm.DoubleTempoCommand.Execute(null);

        int hook = order.IndexOf("GridChanged");
        Assert.True(hook >= 0);
        Assert.True(hook < order.IndexOf(nameof(MainViewModel.Snapshot)));
        Assert.True(hook < order.IndexOf(nameof(MainViewModel.HeaderText)));
    }

    [Fact]
    public async Task AfterAUserEdit_HeaderDropsCheckTheGrid_UntilTheNextLoad()
    {
        var vm = NewVm();
        var silent = TempWav(TestSignals.Silence(10)); // undetectable: Low confidence
        await vm.LoadAsync(silent);
        Assert.EndsWith(" · check the grid", vm.HeaderText);

        vm.NudgeCommand.Execute(1.0);
        Assert.Equal("120 BPM · 4/4 · key unclear", vm.HeaderText);
        vm.DoubleTempoCommand.Execute(null);
        Assert.Equal("240 BPM · 4/4 · key unclear", vm.HeaderText);

        await vm.LoadAsync(silent); // a fresh detection is unconfirmed again
        Assert.EndsWith(" · check the grid", vm.HeaderText);
    }

    [Fact]
    public async Task SetTrapRange_WhileBusy_IsRefusedWithAMessage()
    {
        var runner = new HoldableRunner();
        var settingsPath = TempPath();
        var vm = new MainViewModel(new SettingsStore(settingsPath), runner.Run, ui => ui());
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(95, 4, 0.37, 20)));
        var tempos = vm.Snapshot!.CleanTempos;

        runner.Hold = true;
        vm.DoubleTempoCommand.Execute(null);
        vm.SetTrapRange(130, 160);

        Assert.NotEqual("", vm.ErrorMessage);
        Assert.Equal(120, vm.Settings.TrapMin);
        Assert.False(File.Exists(settingsPath));
        Assert.Same(tempos, vm.Session!.Snapshot.CleanTempos);
        Assert.False(vm.ApplyTrapRangeCommand.CanExecute(null));

        var running = vm.DoubleTempoCommand.ExecutionTask!;
        runner.Release();
        await running;
        vm.SetTrapRange(130, 160);
        Assert.Equal(130, vm.Settings.TrapMin);
    }

    [Fact]
    public async Task SetTrapRange_SavesAndUpdatesCleanTempos_RejectsInvalid()
    {
        var settingsPath = TempPath();
        var vm = NewVm(settingsPath);
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(95, 4, 0.37, 20)));

        vm.SetTrapRange(130, 160);
        Assert.Equal((130.0, 160.0), (new SettingsStore(settingsPath).Load().TrapMin, new SettingsStore(settingsPath).Load().TrapMax));
        Assert.Equal(CleanTempoCalculator.Compute(vm.Session!.Grid, 130, 160), vm.Snapshot!.CleanTempos);

        vm.SetTrapRange(160, 130);
        Assert.NotEqual("", vm.ErrorMessage);
        Assert.Equal(130, vm.Settings.TrapMin);
        Assert.Equal(130, new SettingsStore(settingsPath).Load().TrapMin);

        vm.TrapMinText = "125"; vm.TrapMaxText = "175";
        vm.ApplyTrapRangeCommand.Execute(null);
        Assert.Equal((125.0, 175.0), (vm.Settings.TrapMin, vm.Settings.TrapMax));
    }

    [Fact]
    public void SetTrapRange_WithNoSongLoaded_StillSaves()
    {
        var settingsPath = TempPath();
        var vm = NewVm(settingsPath);
        vm.SetTrapRange(100, 150);
        Assert.Equal(100, new SettingsStore(settingsPath).Load().TrapMin);
    }

    /// <summary>Runs work at once until <see cref="Hold"/> is set, then queues it until <see cref="Release"/>.</summary>
    private sealed class HoldableRunner
    {
        private readonly List<(Action Work, TaskCompletionSource Done)> _queue = new();
        public bool Hold { get; set; }

        public Task Run(Action work)
        {
            if (!Hold) return Inline(work);
            var done = new TaskCompletionSource();
            _queue.Add((work, done));
            return done.Task;
        }

        public void Release()
        {
            Hold = false;
            foreach (var (work, done) in _queue)
            {
                try { work(); done.SetResult(); }
                catch (Exception e) { done.SetException(e); }
            }
            _queue.Clear();
        }
    }

    [Fact]
    public async Task WhileAGridEditRuns_EditsAndLoadingAreBlocked()
    {
        var runner = new HoldableRunner();
        var vm = new MainViewModel(new SettingsStore(TempPath()), runner.Run, ui => ui());
        await vm.LoadAsync(TempWav(TestSignals.ClickTrack(95, 4, 0.37, 30)));
        var before = vm.Session!.Grid;

        runner.Hold = true;
        vm.DoubleTempoCommand.Execute(null);
        Assert.True(vm.IsBusy);
        Assert.Equal(before, vm.Session.Grid);
        Assert.False(vm.DoubleTempoCommand.CanExecute(null));
        Assert.False(vm.NudgeCommand.CanExecute(10.0));
        Assert.False(vm.ShiftHalfBeatCommand.CanExecute(1));
        Assert.False(vm.ApplyBpmTextCommand.CanExecute(null));
        Assert.False(vm.CanLoad);

        // An edit that arrives anyway (e.g. invoked in code) is ignored rather than racing the running one.
        await vm.NudgeCommand.ExecuteAsync(10.0);

        var running = vm.DoubleTempoCommand.ExecutionTask!;
        runner.Release();
        await running;

        Assert.False(vm.IsBusy);
        Assert.Equal(before.Bpm * 2, vm.Session.Grid.Bpm, 9);
        Assert.Equal(before.FirstDownbeatSec, vm.Session.Grid.FirstDownbeatSec, 9);
        Assert.True(vm.DoubleTempoCommand.CanExecute(null));
        Assert.True(vm.CanLoad);
    }
}
