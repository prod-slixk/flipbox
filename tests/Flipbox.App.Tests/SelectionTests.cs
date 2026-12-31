using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

public sealed class SelectionTests : IDisposable
{
    private readonly List<string> _temp = new();
    private readonly FakePlayer _player = new();

    public void Dispose()
    {
        foreach (var p in _temp) File.Delete(p);
    }

    private string TempPath(string ext)
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ext);
        _temp.Add(p);
        return p;
    }

    private static Task Inline(Action work)
    {
        try { work(); return Task.CompletedTask; }
        catch (Exception e) { return Task.FromException(e); }
    }

    private MainViewModel NewVm() =>
        new(new SettingsStore(TempPath(".json")), Inline, ui => ui(), () => _player);

    private async Task<MainViewModel> LoadedClip(AudioClip clip)
    {
        var path = TempPath(".wav");
        WavWriter.Write24(path, clip);
        var vm = NewVm();
        await vm.LoadAsync(path);
        Assert.NotNull(vm.Session);
        return vm;
    }

    private Task<MainViewModel> Loaded(double bpm, int beatsPerBar, double firstDownbeatSec = 0.37) =>
        LoadedClip(TestSignals.ClickTrack(bpm, beatsPerBar, firstDownbeatSec, 60));

    /// <summary>20 s at 118 BPM 4/4, then 60 s at 109.5 BPM 3/4.</summary>
    private Task<MainViewModel> LoadedTwoTempo() => LoadedClip(TestSignals.Concat(
        TestSignals.ClickTrack(118, 4, 0.2, 20), TestSignals.ClickTrack(109.5, 3, 0.0, 60)));

    [Fact]
    public async Task SelectRange_SnapsToBars()
    {
        var vm = await Loaded(109.5, 3); // ClickTrack, clean 146 chosen by default
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5) + 0.2, g.BarStartSec(13) - 0.1);
        Assert.Equal(5, vm.Selection!.StartBar); Assert.Equal(8, vm.Selection.SongBars);
        Assert.Equal(LoopLabel.Custom, vm.Selection.Label);
        Assert.False(vm.Selection.LocalGrid);
        Assert.Equal(g, vm.Selection.Grid);
    }

    [Fact]
    public async Task SelectRange_RoundsUpForHalfTimeClean()
    {
        var vm = await Loaded(109.5, 3); vm.ChosenClean = vm.Session!.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1);
        var g = vm.Session.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(8)); // 3 bars
        Assert.Equal(4, vm.Selection!.SongBars);
    }

    [Fact]
    public async Task ChoosingAnotherCleanTempo_ReroundsTheSelection()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(8));
        Assert.Equal(3, vm.Selection!.SongBars);
        vm.ChosenClean = vm.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1);
        Assert.Equal(4, vm.Selection!.SongBars);
        vm.ChosenClean = vm.CleanTempos.Single(t => Math.Abs(t.Bpm - 146) < 0.1);
        Assert.Equal(3, vm.Selection!.SongBars); // back to what was selected, not stuck at the rounded length
    }

    [Fact]
    public async Task SelectRange_InUnsteadyIntro_UsesLocalGrid()
    {
        var vm = await LoadedTwoTempo();
        vm.SelectRange(4, 16); Assert.True(vm.Selection!.LocalGrid); Assert.InRange(vm.Selection.Grid.Bpm, 117.9, 118.1);
        // The local grid's clean tempos are offered for this selection.
        Assert.Equal(CleanTempoCalculator.Compute(vm.Selection.Grid, 120, 170), vm.CleanTempos);
    }

    [Fact]
    public async Task Redetect_OnSteadySelection_KeepsTheGlobalTempo()
    {
        var vm = await Loaded(109.5, 3); var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
        vm.RedetectSelectionCommand.Execute(null);
        Assert.True(vm.Selection!.LocalGrid); Assert.InRange(vm.Selection.Grid.Bpm, 109.45, 109.55);
        Assert.InRange(vm.Selection.Grid.BarStartSec(vm.Selection.StartBar), g.BarStartSec(5) - 0.05, g.BarStartSec(5) + 0.05);
        Assert.Equal(8, vm.Selection.SongBars);
    }

    [Fact]
    public async Task StretchTarget_PrefilledAndWarns()
    {
        // Detection varies by about 0.05 BPM, which moves the last digit of -10.5.
        var vm = await Loaded(95, 4); Assert.Equal(170, vm.StretchTarget); Assert.StartsWith("⚠ -10.", vm.StretchWarning);
        Assert.EndsWith("%", vm.StretchWarning);
    }

    [Fact]
    public async Task StretchTarget_WithinEightPercent_HasNoWarning()
    {
        var vm = await Loaded(95, 4);
        vm.StretchTargetText = "185";
        vm.ApplyStretchTargetCommand.Execute(null);
        Assert.Equal(185, vm.StretchTarget);
        Assert.Equal("", vm.StretchWarning);

        vm.StretchTargetText = "abc";
        vm.ApplyStretchTargetCommand.Execute(null);
        Assert.Equal(185, vm.StretchTarget);
        Assert.NotEqual("", vm.ErrorMessage);
    }

    [Fact]
    public async Task ChosenClean_DefaultsToThePrimary_ElseToTheStretchTargetsCleanTempo()
    {
        var vm = await Loaded(109.5, 3);
        Assert.True(vm.ChosenClean!.Primary);
        Assert.InRange(vm.ChosenClean.Bpm, 145.9, 146.1);
        Assert.False(vm.UseStretch);

        var vm95 = await Loaded(95, 4); // nothing in 120-170: 190 is the one 170 is stretched from
        Assert.InRange(vm95.ChosenClean!.Bpm, 189.8, 190.2);
        Assert.False(vm95.UseStretch);
    }

    [Fact]
    public async Task SelectRange_ClampsToTheSong_AndKeepsAtLeastOneBar()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid;
        vm.SelectRange(g.BarStartSec(7) + 0.1, g.BarStartSec(7) + 0.1);
        Assert.Equal((7, 1), (vm.Selection!.StartBar, vm.Selection.SongBars));

        vm.SelectRange(-5, 1000);
        Assert.Equal(1, vm.Selection!.StartBar);
        Assert.Equal(g.BarCount(vm.Session.Clip.DurationSec), vm.Selection.SongBars);
    }

    [Fact]
    public async Task SelectSuggestion_SelectsItsBarsAndLabel()
    {
        var vm = await Loaded(109.5, 3);
        var s = new LoopSuggestion(LoopLabel.FullLoud, 6, 8, 0.92, 5, false); // a click track suggests nothing
        vm.SelectSuggestion(s);
        Assert.Equal((s.StartBar, s.Bars, s.Label, false), (vm.Selection!.StartBar, vm.Selection.SongBars, vm.Selection.Label, vm.Selection.LocalGrid));
        Assert.Equal(vm.Snapshot!.Grid, vm.Selection.Grid);
        Assert.Equal(vm.Snapshot.Suggestions.Count, vm.SuggestionRows.Count);
    }

    [Fact]
    public async Task GridEdit_ResnapsTheSelectionByTime_NotByBarNumber()
    {
        var vm = await Loaded(109.5, 3, firstDownbeatSec: 0.1);
        var old = vm.Session!.Grid;
        Assert.InRange(old.FirstDownbeatSec, 0.05, old.BeatSec / 2 - 0.05); // so half a beat earlier folds a bar
        vm.SelectRange(old.BarStartSec(5), old.BarStartSec(13));
        double start = old.BarStartSec(5), end = old.BarStartSec(13);

        vm.ShiftHalfBeatCommand.Execute(-1);

        var sel = vm.Selection!;
        var now = vm.Session.Grid;
        Assert.Equal(now, sel.Grid);
        Assert.InRange(sel.Grid.BarStartSec(sel.StartBar), start - now.BarSec / 2, start + now.BarSec / 2);
        Assert.InRange(sel.Grid.BarStartSec(sel.StartBar + sel.SongBars), end - now.BarSec / 2, end + now.BarSec / 2);
        Assert.Equal(4, sel.StartBar); // bar 1 moved a whole bar later, so the same audio is now bar 4
        Assert.Equal(8, sel.SongBars);
    }

    [Fact]
    public async Task RenderCurrent_CleanLoop_IsWholeFlBarsAtTheCleanTempo()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
        var loop = vm.RenderCurrent()!;
        int sr = vm.Session.Clip.SampleRate;
        Assert.Equal(8, loop.FlBars);
        Assert.Equal((int)Math.Round(8 * 240.0 / vm.ChosenClean!.Bpm * sr), loop.Audio.Length);
        Assert.Equal(vm.ChosenClean.Bpm, loop.CleanBpm);
    }

    [Fact]
    public async Task RenderCurrent_LocalSelection_UsesTheSelectionsOwnGrid()
    {
        var vm = await LoadedTwoTempo();
        vm.SelectRange(4, 16);
        var loop = vm.RenderCurrent()!;
        Assert.Equal(vm.Selection!.Grid.BeatSec, loop.OutputBeatSec, 9); // clean: the local beat, unstretched
    }

    [Fact]
    public async Task RenderCurrent_WithoutASelection_IsNull()
    {
        var vm = await Loaded(109.5, 3);
        Assert.Null(vm.RenderCurrent());
    }

    [Fact]
    public async Task Preview_PlaysAtTheTargetTempo_AndStopsOnChanges()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));

        vm.PlayPreviewCommand.Execute(null);
        Assert.True(vm.IsPreviewOn);
        var play = Assert.Single(_player.Plays);
        Assert.Equal(vm.ChosenClean!.Bpm, play.ClickBpm);
        Assert.True(play.Click);
        Assert.Equal(8, play.Loop.FlBars);

        // A new selection stops the old loop at once, then previews the new one.
        int stops = _player.Stops;
        vm.SelectRange(g.BarStartSec(9), g.BarStartSec(13));
        Assert.True(_player.Stops > stops);
        Assert.Equal(2, _player.Plays.Count);
        Assert.Equal(4, _player.Plays[^1].Loop.FlBars);

        // Stretched preview clicks at the stretch target.
        vm.StretchTargetText = "150"; vm.ApplyStretchTargetCommand.Execute(null);
        vm.UseStretch = true;
        Assert.Equal(150, _player.Plays[^1].ClickBpm);

        vm.StopPreviewCommand.Execute(null);
        Assert.False(vm.IsPreviewOn);
        int plays = _player.Plays.Count;
        vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        Assert.Equal(plays, _player.Plays.Count); // nothing renders while the preview is off

        vm.PlayPreviewCommand.Execute(null);
        stops = _player.Stops;
        await vm.LoadAsync(TempPathWav(TestSignals.ClickTrack(95, 4, 0.37, 30)));
        Assert.True(_player.Stops > stops);
        Assert.False(vm.IsPreviewOn);
        Assert.Null(vm.Selection);

        vm.Dispose();
        Assert.True(_player.Disposed);
    }

    private string TempPathWav(AudioClip clip)
    {
        var p = TempPath(".wav");
        WavWriter.Write24(p, clip);
        return p;
    }

    [Fact]
    public void BuildMix_WithoutClick_IsTheLoopInterleaved()
    {
        var loop = SilentLoop(120, 2, 48000);
        loop.Audio.Channels[0][100] = 0.5f;
        loop.Audio.Channels[1][101] = -0.25f;
        var mix = PreviewPlayer.BuildMix(loop, 120, click: false);
        Assert.Equal(loop.Audio.Length * 2, mix.Length);
        Assert.Equal(0.5f, mix[200]);
        Assert.Equal(-0.25f, mix[203]);
        Assert.Equal(0f, mix[0]);
    }

    [Fact]
    public void BuildMix_Click_SitsOnEveryBeat_HigherOnDownbeats()
    {
        const int sr = 48000;
        var loop = SilentLoop(120, 2, sr); // 2 FL bars at 120: 8 beats of 0.5 s
        var mix = PreviewPlayer.BuildMix(loop, 120, click: true);
        for (int beat = 0; beat < 8; beat++)
        {
            int at = (int)Math.Round(beat * 0.5 * sr);
            int crossings = ZeroCrossings(mix, at, (int)(0.020 * sr));
            double expected = (beat % 4 == 0 ? 1500 : 1000) * 0.020 * 2;
            Assert.InRange(crossings, expected - 4, expected + 4);
            Assert.Equal(0f, mix[2 * (at + (int)(0.25 * sr))]); // silent between the beats
        }
    }

    private static int ZeroCrossings(float[] interleaved, int start, int frames)
    {
        int n = 0;
        for (int i = start + 1; i < start + frames; i++)
            if (Math.Sign(interleaved[2 * i]) != Math.Sign(interleaved[2 * (i - 1)]) && interleaved[2 * i] != 0) n++;
        return n;
    }

    private static RenderedLoop SilentLoop(double bpm, int flBars, int sr)
    {
        int n = (int)Math.Round(flBars * 240.0 / bpm * sr);
        var audio = new AudioClip(new[] { new float[n], new float[n] }, sr);
        return new RenderedLoop(audio, audio, 1, 0, 60 / bpm, flBars, bpm, flBars * 4);
    }

    [Fact]
    public async Task PreviewMix_IsBuiltBeforePlay_WithTheLoopsClick()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.PlayPreviewCommand.Execute(null);
        var mix = Assert.Single(_player.Mixes);
        Assert.Equal(PreviewPlayer.BuildMix(mix.Loop, mix.ClickBpm, mix.Click), mix.Interleaved);
        Assert.Equal(mix.Loop.Audio.SampleRate, mix.SampleRate);
    }

    [Fact]
    public async Task PlayerFailure_ShowsTheError_AndTurnsThePreviewOff()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.PlayPreviewCommand.Execute(null);
        Assert.True(vm.IsPreviewOn);
        int stops = _player.Stops;

        _player.Fail(new InvalidOperationException("The audio device was removed."));

        Assert.False(vm.IsPreviewOn);
        Assert.Contains("The audio device was removed.", vm.ErrorMessage);
        Assert.True(_player.Stops > stops);
        Assert.NotNull(vm.Selection); // only the preview stops

        vm.PlayPreviewCommand.Execute(null); // and it can be started again
        Assert.True(vm.IsPreviewOn);
        Assert.Equal(2, _player.Mixes.Count);
    }

    /// <summary>Regression: a clean tempo snapped down to a whole BPM (146.03 shown as 146) makes the cut a
    /// few ms longer than the song bars, so 8 FL bars from the last 8 bars ran past the end of the file and the
    /// render threw. The selection now rounds down to the most whole FL bars that fit.</summary>
    [Fact]
    public async Task SelectRange_AtTheSongsEnd_SnappedCutPastTheFile_RoundsDown()
    {
        var full = TestSignals.ClickTrack(109.52, 3, 0.37, 40);
        var probe = (await LoadedClip(full)).Session!.Grid;
        // The file ends 0.5 ms after the end of bar 20.
        var vm = await LoadedClip(full.Slice(0, (int)Math.Round((probe.BarStartSec(21) + 0.0005) * full.SampleRate)));
        var g = vm.Session!.Grid;
        double dur = vm.Session.Clip.DurationSec;
        Assert.Equal(146.0, vm.ChosenClean!.Bpm);
        Assert.True(vm.ChosenClean.ExactBpm > 146); // the cut at 146 is longer than the song bars
        int last = g.BarCount(dur);
        Assert.True(g.BarStartSec(last - 7) + 8 * 240 / 146.0 > dur); // 8 FL bars from bar last-7 don't fit

        vm.SelectRange(g.BarStartSec(last - 7), dur);

        var sel = vm.Selection!;
        Assert.Equal(last - 7, sel.StartBar);
        Assert.InRange(sel.SongBars, 1, 7);
        Assert.True(sel.StartSec + sel.SongBars * 240 / 146.0 <= dur);
        Assert.True(sel.StartSec + (sel.SongBars + 1) * 240 / 146.0 > dur); // the most that fit
        Assert.NotNull(vm.RenderCurrent());
        Assert.Equal("", vm.ErrorMessage);
    }

    /// <summary>Regression: when not even one whole FL bar fits before the end (the last song bar at the
    /// half-time clean tempo needs two), say so instead of the renderer's "extends past the end" exception.</summary>
    [Fact]
    public async Task SelectRange_AtTheSongsEnd_NothingFits_SaysSo()
    {
        var vm = await Loaded(109.5, 3);
        vm.ChosenClean = vm.Session!.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1);
        var g = vm.Session.Grid;
        int last = g.BarCount(vm.Session.Clip.DurationSec);

        vm.SelectRange(g.BarStartSec(last) + 0.1, g.BarStartSec(last) + 0.1);

        Assert.NotNull(vm.Selection);
        Assert.Contains("end of the song", vm.SelectionText);
        Assert.Null(vm.RenderCurrent());
        Assert.Contains("end of the song", vm.ErrorMessage);
        Assert.DoesNotContain("extends past", vm.ErrorMessage);

        vm.ErrorMessage = "";
        vm.PlayPreviewCommand.Execute(null);
        Assert.False(vm.IsPreviewOn);
        Assert.Contains("end of the song", vm.ErrorMessage);
        Assert.Empty(_player.Mixes);

        vm.ChosenClean = vm.CleanTempos.Single(t => Math.Abs(t.Bpm - 146) < 0.1); // one bar is one FL bar: fits
        Assert.DoesNotContain("end of the song", vm.SelectionText);
        Assert.NotNull(vm.RenderCurrent());
    }

    /// <summary>Regression: the seam tooltip and the selection line's FL bars followed the user's culture
    /// ("0,85" on a German Windows) while every other number in the app is invariant.</summary>
    [Fact]
    public async Task Numbers_AreInvariant_UnderAGermanCulture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var row = new SuggestionRow(new LoopSuggestion(LoopLabel.FullLoud, 5, 4, 0.8537, 4, false),
                "full/loud", "4 bars", "0:07–0:13", "★★★★☆", false);
            Assert.Equal("Seam score 0.85: how smoothly the end runs back into the start", row.SeamToolTip);

            var vm = await Loaded(109.5, 3);
            var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
            Assert.Contains("8 FL bars at 146 BPM", vm.SelectionText);
            Assert.DoesNotContain(",", vm.SelectionText);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public async Task Load_StopsThePreviewBeforeTheSlowWork()
    {
        var vm = await Loaded(109.5, 3);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(9));
        vm.PlayPreviewCommand.Execute(null);
        int stops = _player.Stops;
        (bool PreviewOn, int Stops)? whenBusy = null;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsBusy) && vm.IsBusy) whenBusy = (vm.IsPreviewOn, _player.Stops);
        };

        var bad = TempPath(".mp3");
        File.WriteAllText(bad, "not audio");
        await vm.LoadAsync(bad); // fails: the old song stays open, but its preview was stopped as the load began

        Assert.Equal(false, whenBusy?.PreviewOn);
        Assert.True(whenBusy?.Stops > stops);
        Assert.False(vm.IsPreviewOn);
        Assert.NotEqual("", vm.ErrorMessage);
        Assert.NotNull(vm.Selection);
    }

    [Fact]
    public async Task LoopProgress_FollowsThePlayer_OnlyWhilePreviewing()
    {
        var vm = await Loaded(109.5, 3);
        _player.Progress = 0.4;
        Assert.Equal(0, vm.LoopProgress);
        var g = vm.Session!.Grid; vm.SelectRange(g.BarStartSec(5), g.BarStartSec(13));
        vm.PlayPreviewCommand.Execute(null);
        Assert.Equal(0.4, vm.LoopProgress);
        vm.StopPreviewCommand.Execute(null);
        Assert.Equal(0, vm.LoopProgress);
    }

    private sealed class FakePlayer : ILoopPlayer
    {
        public double Progress { get; set; }
        public List<PreviewMix> Mixes { get; } = new();
        public List<(RenderedLoop Loop, double ClickBpm, bool Click)> Plays =>
            Mixes.Select(m => (m.Loop, m.ClickBpm, m.Click)).ToList();
        public int Stops { get; private set; }
        public bool Disposed { get; private set; }
        public event EventHandler<Exception>? Failed;
        public void Play(PreviewMix mix) => Mixes.Add(mix);
        public void Stop() => Stops++;
        public void Dispose() => Disposed = true;
        public void Fail(Exception e) => Failed?.Invoke(this, e);
    }
}
