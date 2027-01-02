using Flipbox.App.Services;
using Flipbox.App.ViewModels;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Tests;

namespace Flipbox.App.Tests;

/// <summary>The chop pads: what is on them, playing them, leaving chops out, and dragging loops and chops out.</summary>
public sealed class PadsTests : IDisposable
{
    private sealed class PadPlayer : IPadPlayer
    {
        public List<AudioClip> Played { get; } = new();
        public AudioClip? Playing { get; private set; }
        public Exception? Fails { get; set; }
        public event EventHandler<AudioClip>? Finished;
        public event EventHandler<Exception>? Failed;
        public void Play(AudioClip chop)
        {
            if (Fails is { } e) throw e;
            Played.Add(Playing = chop);
        }
        public void Stop() => Playing = null;
        public void Dispose() => Playing = null;
        public void Finish(AudioClip chop) => Finished?.Invoke(this, chop);
        public void Fail(string why) => Failed?.Invoke(this, new InvalidOperationException(why));
    }

    private sealed class LoopPlayer : ILoopPlayer
    {
        public bool IsPlaying { get; private set; }
        public double Progress => 0;
        public event EventHandler<Exception>? Failed { add { } remove { } }
        public void Play(PreviewMix mix) => IsPlaying = true;
        public void Stop() => IsPlaying = false;
        public void Dispose() => IsPlaying = false;
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("flipbox-pads").FullName;
    private readonly PadPlayer _pads = new();
    private readonly LoopPlayer _loop = new();
    /// <summary>Background work waiting to run while <see cref="_hold"/> is set.</summary>
    private readonly Queue<(Action Work, TaskCompletionSource Done)> _waiting = new();
    private bool _hold;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Out => Path.Combine(_dir, "out");

    private Task Run(Action work)
    {
        var done = new TaskCompletionSource();
        _waiting.Enqueue((work, done));
        if (!_hold) RunWaiting();
        return done.Task;
    }

    private void RunWaiting()
    {
        while (_waiting.TryDequeue(out var next))
        {
            try { next.Work(); }
            catch (Exception e) { next.Done.SetException(e); continue; }
            next.Done.SetResult();
        }
    }

    /// <summary>109.5 BPM clicks in 3/4, each at its own loudness, so every chop is different.</summary>
    private static AudioClip Song()
    {
        var clip = TestSignals.ClickTrack(109.5, 3, 0.37, 60);
        foreach (var ch in clip.Channels)
            for (int i = 0; i < ch.Length; i++) ch[i] *= (float)(0.6 + 0.4 * Math.Sin(i / 44100.0 * 1.3));
        return clip;
    }

    private async Task<MainViewModel> Loaded()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(AppSettings.Default with { OutputRoot = Out });
        var vm = new MainViewModel(store, Run, ui => ui(), () => _loop, padPlayerFactory: () => _pads);
        var song = Path.Combine(_dir, "song.wav");
        WavWriter.Write24(song, Song());
        await vm.LoadAsync(song);
        Assert.Equal(3, vm.Session!.Grid.BeatsPerBar);
        return vm;
    }

    private static void Pick(MainViewModel vm, int startBar, int bars)
    {
        var g = vm.Snapshot!.Grid;
        vm.SelectRange(g.BarStartSec(startBar), g.BarStartSec(startBar + bars));
        Assert.Equal((startBar, bars), (vm.Selection!.StartBar, vm.Selection.SongBars));
    }

    /// <summary>A song with bars 5-12 picked and one chop per beat: 24 chops.</summary>
    private async Task<MainViewModel> WithBeats()
    {
        var vm = await Loaded();
        vm.ChopMode = ChopMode.Beat;
        Pick(vm, 5, 8);
        return vm;
    }

    private static ChopPad Pad(MainViewModel vm, string key) => vm.Pads.Single(p => p.KeyText == key);

    private static IEnumerable<int> Numbers(MainViewModel vm) => vm.Pads.Where(p => p.HasChop).Select(p => p.Number);

    // --- What is on the pads

    [Fact]
    public async Task Pads_AreEmpty_UntilALoopIsPicked()
    {
        var vm = await Loaded();
        Assert.Equal("1234QWERASDFZXCV", string.Concat(vm.Pads.Select(p => p.KeyText)));
        Assert.All(vm.Pads, p => Assert.False(p.HasChop));
        Assert.Contains("Pick a loop", vm.PadNote);
        Assert.Equal("", vm.PadPageText);
        Assert.Equal("Save chops", vm.SaveChopsText);

        Pick(vm, 5, 4);
        Assert.Equal("", vm.PadNote);
        Assert.Equal(ChopMode.Transient, vm.ChopMode);
        Assert.Equal(Enumerable.Range(1, 12), Numbers(vm)); // a hit on each of the 12 beats
        Assert.False(Pad(vm, "Z").HasChop);
        Assert.Equal("1–12 of 12", vm.PadPageText);
        Assert.Equal(" 12", vm.ChopCountText);
        Assert.Equal("Save 12 chops", vm.SaveChopsText);
    }

    [Fact]
    public async Task Pads_ComeSixteenAtATime()
    {
        var vm = await WithBeats();
        Assert.Equal("1–16 of 24", vm.PadPageText);
        Assert.False(vm.PreviousPadsCommand.CanExecute(null));

        vm.NextPadsCommand.Execute(null);
        Assert.Equal("17–24 of 24", vm.PadPageText);
        Assert.Equal(Enumerable.Range(17, 8), Numbers(vm));
        Assert.Equal(17, Pad(vm, "1").Number);
        Assert.False(vm.NextPadsCommand.CanExecute(null));

        vm.PreviousPadsCommand.Execute(null);
        Assert.Equal("1–16 of 24", vm.PadPageText);
    }

    [Fact]
    public async Task Pads_CanHoldBarsInstead()
    {
        var vm = await WithBeats();
        vm.NextPadsCommand.Execute(null);
        vm.ChopMode = ChopMode.Bar;
        Assert.Equal("1–8 of 8", vm.PadPageText); // back on the first page
        Assert.Equal("Save 8 chops", vm.SaveChopsText);
    }

    [Fact]
    public async Task Pads_PictureTheirChop_OnOneScale()
    {
        var vm = await WithBeats();
        var loudest = vm.Pads.Select(p => p.Wave.Max()).ToList();
        Assert.All(vm.Pads, p => Assert.True(p.Wave[0] > p.Wave[^1])); // a click, then quiet
        vm.NextPadsCommand.Execute(null);
        loudest.AddRange(vm.Pads.Where(p => p.HasChop).Select(p => p.Wave.Max()));
        Assert.Equal(1, loudest.Max(), 6);
        Assert.True(loudest.Min() < 0.6); // a quiet chop looks quiet
    }

    [Fact]
    public async Task Pads_KeepTheirPage_WhenOnlyThePitchChanges()
    {
        var vm = await WithBeats();
        vm.NextPadsCommand.Execute(null);
        vm.PitchUpCommand.Execute(null);
        Assert.Equal("17–24 of 24", vm.PadPageText);
        Pick(vm, 13, 8);
        Assert.Equal("1–16 of 24", vm.PadPageText);
    }

    [Fact]
    public async Task ANewSong_EmptiesThePads()
    {
        var vm = await WithBeats();
        await vm.LoadAsync(Path.Combine(_dir, "song.wav"));
        Assert.Empty(Numbers(vm));
        Assert.Contains("Pick a loop", vm.PadNote);
    }

    [Fact]
    public async Task Pads_WaitForTheNewLoop_WhenItIsSlowToMake()
    {
        var vm = await WithBeats();
        Assert.True(vm.ArePadsReady);
        _hold = true;
        vm.PitchUpCommand.Execute(null);
        vm.PitchUpCommand.Execute(null);
        Assert.False(vm.ArePadsReady);
        vm.PlayPad(Pad(vm, "1")); // it would be the old pitch
        Assert.Empty(_pads.Played);

        _hold = false;
        RunWaiting();
        Assert.True(vm.ArePadsReady);
        vm.PlayPad(Pad(vm, "1"));
        Assert.Equal(Chops(vm, ChopMode.Beat)[0].Channels[0], _pads.Played.Single().Channels[0]); // two up, not one
    }

    [Fact]
    public async Task Pads_SayWhy_WhenTheLoopCannotBeMade()
    {
        var vm = await Loaded();
        vm.ChosenClean = vm.Session!.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1);
        var g = vm.Session.Grid;
        int last = g.BarCount(vm.Session.Clip.DurationSec);
        vm.SelectRange(g.BarStartSec(last) + 0.1, g.BarStartSec(last) + 0.1);
        Assert.Empty(Numbers(vm));
        Assert.Contains("end of the song", vm.PadNote);
    }

    // --- Playing them

    /// <summary>The chops as they are saved when none is left out.</summary>
    private static IReadOnlyList<AudioClip> Chops(MainViewModel vm, ChopMode mode) =>
        ChopRenderer.Render(vm.RenderCurrent()!, vm.Selection!.Grid.BeatsPerBar, mode);

    [Fact]
    public async Task APad_PlaysItsOwnChop_AndIsLitUntilItEnds()
    {
        var vm = await WithBeats();
        vm.NextPadsCommand.Execute(null);
        vm.PlayPad(Pad(vm, "W"));
        Assert.Equal(Chops(vm, ChopMode.Beat)[21].Channels[0], _pads.Played.Single().Channels[0]);
        Assert.Equal(new[] { "W" }, vm.Pads.Where(p => p.IsPlaying).Select(p => p.KeyText));

        vm.PreviousPadsCommand.Execute(null);
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying); // W is chop 6 on this page
        vm.NextPadsCommand.Execute(null);
        Assert.True(Pad(vm, "W").IsPlaying);

        _pads.Finish(_pads.Playing!);
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying);
    }

    [Fact]
    public async Task ANewPad_TakesOver()
    {
        var vm = await WithBeats();
        vm.PlayPad(Pad(vm, "1"));
        var first = _pads.Playing!;
        vm.PlayPad(Pad(vm, "2"));
        _pads.Finish(first); // it ended just as the next one was pressed
        Assert.Equal(new[] { "2" }, vm.Pads.Where(p => p.IsPlaying).Select(p => p.KeyText));
    }

    [Fact]
    public async Task APadAndTheLoop_NeverPlayTogether()
    {
        var vm = await WithBeats();
        vm.PlayPreviewCommand.Execute(null);
        Assert.True(_loop.IsPlaying);
        vm.PlayPad(Pad(vm, "1"));
        Assert.False(_loop.IsPlaying);
        Assert.False(vm.IsPreviewOn);

        vm.PlayPreviewCommand.Execute(null);
        Assert.Null(_pads.Playing);
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying);
    }

    [Fact]
    public async Task AnEmptyPad_DoesNothing()
    {
        var vm = await Loaded();
        Pick(vm, 5, 4);
        vm.PlayPreviewCommand.Execute(null);
        vm.PlayPad(Pad(vm, "V"));
        vm.ToggleLeftOut(Pad(vm, "V"));
        Assert.Empty(_pads.Played);
        Assert.True(vm.IsPreviewOn);
        Assert.Equal("Save 12 chops", vm.SaveChopsText);
    }

    [Fact]
    public async Task APad_SaysWhy_WhenItCannotPlay()
    {
        var vm = await WithBeats();
        _pads.Fails = new InvalidOperationException("No speakers.");
        vm.PlayPad(Pad(vm, "1"));
        Assert.Contains("No speakers.", vm.ErrorMessage);
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying);

        _pads.Fails = null;
        vm.PlayPad(Pad(vm, "1"));
        _pads.Fail("Unplugged.");
        Assert.Contains("Unplugged.", vm.ErrorMessage);
        Assert.DoesNotContain(vm.Pads, p => p.IsPlaying);
    }

    // --- Leaving chops out

    [Fact]
    public async Task ChopsLeftOut_AreNotSaved()
    {
        var vm = await WithBeats();
        vm.ToggleLeftOut(Pad(vm, "3"));
        vm.NextPadsCommand.Execute(null);
        vm.ToggleLeftOut(Pad(vm, "1")); // chop 17
        Assert.Equal("Save 22 chops", vm.SaveChopsText);
        Assert.Equal("Chop 17, key 1, left out", Pad(vm, "1").Name);
        Assert.Equal("Chop 18, key 2", Pad(vm, "2").Name);

        vm.SaveChopsCommand.Execute(ChopMode.Beat);

        var paths = vm.Tiles.Single().Paths;
        Assert.Equal(Enumerable.Range(1, 22).Select(i => $"{i:00}.wav"), paths.Select(Path.GetFileName));
        var kept = Chops(vm, ChopMode.Beat).Where((_, i) => i is not (2 or 16)).ToList();
        foreach (var (path, chop) in paths.Zip(kept))
        {
            var saved = AudioLoader.Load(path);
            Assert.Equal(chop.Length, saved.Length);
            Assert.Equal(chop.Channels[0].Max(), saved.Channels[0].Max(), 4);
        }
    }

    [Fact]
    public async Task AChopLeftOut_CanStillBeHeard_AndPutBack()
    {
        var vm = await WithBeats();
        vm.ToggleLeftOut(Pad(vm, "3"));
        vm.PlayPad(Pad(vm, "3"));
        Assert.Single(_pads.Played);
        vm.ToggleLeftOut(Pad(vm, "3"));
        Assert.False(Pad(vm, "3").IsLeftOut);
        Assert.Equal("Save 24 chops", vm.SaveChopsText);
    }

    [Fact]
    public async Task ChopsLeftOut_StayOut_ThroughPitchTempoAndOtherChops_UntilAnotherLoop()
    {
        var vm = await WithBeats();
        vm.ToggleLeftOut(Pad(vm, "3"));
        vm.PitchUpCommand.Execute(null);
        vm.StretchTarget = 150;
        vm.UseStretch = true;
        Assert.Equal(new[] { 3 }, vm.Pads.Where(p => p.IsLeftOut).Select(p => p.Number));

        vm.ChopMode = ChopMode.Bar;
        Assert.DoesNotContain(vm.Pads, p => p.IsLeftOut);
        vm.ChopMode = ChopMode.Beat;
        Assert.Equal("Save 23 chops", vm.SaveChopsText);

        Pick(vm, 13, 8);
        Pick(vm, 5, 8);
        Assert.Equal("Save 24 chops", vm.SaveChopsText);
    }

    [Fact]
    public async Task HitsLeftOut_StayOut_WhenTheStretchMovesThemALittle()
    {
        var vm = await Loaded();
        Pick(vm, 5, 8);
        int count = vm.Pads.Count(p => p.HasChop);
        vm.ToggleLeftOut(Pad(vm, "E"));
        vm.StretchTarget = 150;
        vm.UseStretch = true;
        Assert.Equal(16, count);
        Assert.Equal(new[] { 7 }, vm.Pads.Where(p => p.IsLeftOut).Select(p => p.Number));
    }

    [Fact]
    public async Task WithEveryChopLeftOut_ThereIsNothingToSave()
    {
        var vm = await Loaded();
        vm.ChopMode = ChopMode.Bar;
        Pick(vm, 5, 4);
        foreach (var pad in vm.Pads.Take(3)) vm.ToggleLeftOut(pad);
        Assert.Equal("Save 1 chop", vm.SaveChopsText);
        vm.ToggleLeftOut(vm.Pads[3]);
        Assert.Equal("Save 0 chops", vm.SaveChopsText);
        Assert.False(vm.SaveChopsCommand.CanExecute(ChopMode.Bar));
        vm.ToggleLeftOut(vm.Pads[0]);
        Assert.True(vm.SaveChopsCommand.CanExecute(ChopMode.Bar));
    }

    // --- Dragging out

    private static SuggestionRow RowFor(MainViewModel vm, int startBar, int bars)
    {
        vm.Snapshot = vm.Snapshot! with { Suggestions = new[] { new LoopSuggestion(LoopLabel.DarkCalm, startBar, bars, 0.9, 5, false) } };
        return vm.SuggestionRows.Single();
    }

    [Fact]
    public async Task DraggingALoop_SavesItWithTheTempoAndPitchSet_AndPicksIt()
    {
        var vm = await WithBeats();
        vm.Pitch = 2;
        var row = RowFor(vm, 13, 4);

        var files = await vm.FilesToDragAsync(row);

        Assert.True(row.IsSelected);
        var path = Assert.Single(files!);
        Assert.Matches(@" - dark-calm 4 bars 146bpm .*from 0m[0-9]{2}s \[clean \+2st\]\.wav$", Path.GetFileName(path));
        Assert.Equal(vm.RenderCurrent()!.Audio.Length, AudioLoader.Load(path).Length);
        Assert.Equal(path, Assert.Single(vm.Tiles).Paths.Single());
        Assert.False(vm.IsBusy);

        Assert.Equal(files, await vm.FilesToDragAsync(row)); // again: the same file, and still one tile
        Assert.Single(vm.Tiles);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task DraggingAPad_SavesJustThatChop_BesideTheLoops()
    {
        var vm = await WithBeats();
        vm.NextPadsCommand.Execute(null);

        var path = Assert.Single((await vm.FilesToDragAsync(Pad(vm, "W")))!);

        Assert.Equal(Path.Combine(Out, "song"), Path.GetDirectoryName(path));
        Assert.Matches(@"^song - custom beat 22 of 24 146bpm from 0m[0-9]{2}s \[clean\]\.wav$", Path.GetFileName(path));
        var chop = Chops(vm, ChopMode.Beat)[21];
        var saved = AudioLoader.Load(path);
        Assert.Equal(chop.Length, saved.Length);
        Assert.Equal(chop.Channels[0].Max(), saved.Channels[0].Max(), 4);
        Assert.Empty(vm.Tiles); // the pad itself can be dragged again
    }

    [Fact]
    public async Task DraggingASavedTile_HandsOverItsFiles_ThatAreStillThere()
    {
        var vm = await WithBeats();
        vm.SaveChopsCommand.Execute(ChopMode.Beat);
        var tile = vm.Tiles.Single();
        File.Delete(tile.Paths[0]);
        Assert.Equal(tile.Paths.Skip(1), await vm.FilesToDragAsync(tile));

        Directory.Delete(Out, recursive: true);
        Assert.Null(await vm.FilesToDragAsync(tile));
        Assert.Contains("moved or deleted", vm.ErrorMessage);
    }

    [Fact]
    public async Task DraggingIsRefused_WhileSomethingElseIsSaved_OrThePadHasNoChop()
    {
        var vm = await WithBeats();
        var row = RowFor(vm, 13, 4);
        _hold = true;
        var saving = vm.SaveLoopCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.Null(await vm.FilesToDragAsync(row));
        Assert.False(row.IsSelected); // nothing changed
        Assert.Null(await vm.FilesToDragAsync(Pad(vm, "1")));
        _hold = false;
        RunWaiting();
        await saving;

        vm.ChopMode = ChopMode.Bar;
        Assert.Null(await vm.FilesToDragAsync(Pad(vm, "V")));
        Assert.Equal("", vm.ErrorMessage);
    }

    [Fact]
    public async Task ADragThatCannotBeSaved_SaysWhy()
    {
        var vm = await WithBeats();
        File.WriteAllText(Out, "a file where the folder should be");
        Assert.Null(await vm.FilesToDragAsync(RowFor(vm, 13, 4)));
        Assert.StartsWith("Couldn't save the loop: ", vm.ErrorMessage);
        Assert.Null(await vm.FilesToDragAsync(Pad(vm, "1")));
        Assert.StartsWith("Couldn't save the chop: ", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    // --- Words for any DAW

    [Fact]
    public async Task TheSelection_SaysWhatItPlaysAtInYourDaw()
    {
        var vm = await Loaded();
        Assert.StartsWith("Drag on the waveform", vm.SelectionLine);
        Pick(vm, 5, 8); // 7.0 to 20.1 s
        Assert.Equal("8 bars · 0:07–0:20 · plays at 146 in your DAW", vm.SelectionLine);
        vm.StretchTarget = 150;
        vm.UseStretch = true;
        Assert.Equal("8 bars · 0:07–0:20 · stretched to play at 150 in your DAW", vm.SelectionLine);
        vm.ChooseCleanCommand.Execute(vm.CleanTempos.Single(t => Math.Abs(t.Bpm - 73) < 0.1));
        Assert.Equal("8 bars · 0:07–0:20 · plays as 4 bars at 73 in your DAW", vm.SelectionLine);
    }
}
