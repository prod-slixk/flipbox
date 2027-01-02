using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using Flipbox.Core.Analysis;
using Flipbox.Core.Audio;
using Flipbox.Core.Export;
using Flipbox.Core.Session;

namespace Flipbox.App.ViewModels;

/// <summary>Files saved this session, shown as one tile that drags them all out (a loop: one file; chops: the set).</summary>
public sealed record ExportTile(string Title, IReadOnlyList<string> Paths);

/// <summary>Saving: the loop and its chops as WAV files under <see cref="OutputRoot"/>, the tiles they are dragged
/// out from, and the output folder.</summary>
public partial class MainViewModel
{
    /// <summary>What the background save needs, read on the UI thread when the save starts.</summary>
    private sealed record ExportJob(AudioClip Clip, LoopRequest Request, string Song, LoopLabel Label, KeyResult Key,
        string OutputRoot)
    {
        /// <summary>Where the section starts in the song, on the selection's own grid (named in the file).</summary>
        public double StartSec => Request.Grid.BarStartSec(Request.StartBar);
    }

    /// <summary>Saved loops and chop sets, newest first. Saving the same file again replaces its tile.</summary>
    public ObservableCollection<ExportTile> Tiles { get; } = new();

    /// <summary>Tiles can be dragged out: not while a save runs, which may be replacing a tile's files (a chop set's
    /// new files are moved in one by one), so a drag could hand over a mix of the old and new set.</summary>
    public bool CanDragTiles => !IsBusy;

    /// <summary>The folder loops are saved under, one subfolder per song (remembered).</summary>
    public string OutputRoot => Settings.OutputRoot;

    /// <summary>Saves under <paramref name="folder"/> from now on and remembers it.</summary>
    public void SetOutputRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder == Settings.OutputRoot) return;
        Settings = Settings with { OutputRoot = folder };
        OnPropertyChanged(nameof(OutputRoot));
        SaveSettings();
    }

    /// <summary>Shows <see cref="OutputRoot"/> in File Explorer, making it first if nothing was saved yet.</summary>
    [RelayCommand]
    private void OpenOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(OutputRoot); // fails if it is a file, so only a folder is ever opened
            _openFolder(OutputRoot);
        }
        catch (Exception e)
        {
            ErrorMessage = $"Couldn't open {OutputRoot}: {e.Message}";
        }
    }

    /// <summary>
    /// Renders the selection as previewed (<see cref="RenderCurrent"/>'s request) in the background and saves it as
    /// <c>&lt;song&gt; - &lt;label&gt; &lt;N&gt; bars &lt;BPM&gt;bpm &lt;Key&gt; from &lt;m&gt;m&lt;ss&gt;s
    /// [clean|stretched].wav</c>: N whole FL bars at the clean tempo the loop is cut at, the BPM it plays at (the
    /// stretch target or the clean tempo), the selection's key moved by <see cref="Pitch"/> (left out when unclear),
    /// and where the section starts in the song (so a different section never replaces this file).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveLoop() => SaveLoopAsync();

    private async Task<ExportTile?> SaveLoopAsync()
    {
        var tile = await ExportAsync("Saving the loop", "Couldn't save the loop", (job, loop) =>
        {
            var name = FileNamer.LoopFileName(job.Song, job.Label, loop.FlBars, job.Request.TargetBpm, job.Key,
                job.Request.Stretch, job.Request.PitchSemitones, job.StartSec);
            var path = Exporter.SaveLoop(job.OutputRoot, job.Song, name, loop.Audio);
            return new ExportTile(TileTitle(job.Song, Path.GetFileNameWithoutExtension(name)), new[] { path });
        });
        if (tile is not null) AddTile(tile);
        return tile;
    }

    /// <summary>Renders the selection as <see cref="SaveLoopCommand"/> does and saves its chops (01.wav, 02.wav …), except
    /// the ones left out, in <c>&lt;song&gt; - &lt;label&gt; chops (beat|bar|hits) &lt;BPM&gt;bpm from &lt;m&gt;m&lt;ss&gt;s
    /// [clean|stretched]</c>, replacing an earlier set of the same section, tempo and pitch there.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveChops))]
    private async Task SaveChops(ChopMode mode)
    {
        var tile = await ExportAsync("Saving the chops", "Couldn't save the chops", (job, loop) =>
        {
            var set = Chop(loop, job.Request.Grid.BeatsPerBar, mode);
            var leftOut = LeftOut(set, mode);
            var kept = set.Chops.Where((_, i) => !leftOut.Contains(i)).ToList();
            if (kept.Count == 0) throw new InvalidOperationException("Every chop is left out."); // and keep an earlier set
            var (bpm, pitch) = (job.Request.TargetBpm, job.Request.PitchSemitones);
            var folder = FileNamer.ChopFolderName(job.Song, job.Label, mode, bpm, job.Request.Stretch, pitch, job.StartSec);
            var paths = Exporter.SaveChops(job.OutputRoot, job.Song, folder, kept);
            return new ExportTile(FileNamer.ChopTileTitle(mode, paths.Count, bpm, pitch, job.StartSec), paths);
        });
        if (tile is not null) AddTile(tile);
    }

    private bool CanSave() => Selection is not null && !IsBusy;

    private bool CanSaveChops(ChopMode mode) =>
        CanSave() && !(mode == ChopMode && _chops.Count > 0 && LeftOut(_chops, mode).Count == _chops.Count);

    /// <summary>
    /// The files to hand to a DAW (or any other program) for what is being dragged, or null if it can't be dragged now.
    /// A loop of the list (<see cref="SuggestionRow"/>) is picked and saved first, and a pad's chop
    /// (<see cref="ChopPad"/>) is saved by itself, both with the tempo and pitch set. A saved tile hands over its files.
    /// </summary>
    public async Task<IReadOnlyList<string>?> FilesToDragAsync(object item)
    {
        if (IsBusy) return null;
        switch (item)
        {
            case SuggestionRow row:
                SelectSuggestion(row.Suggestion);
                return (await SaveLoopAsync())?.Paths;
            case ChopPad { HasChop: true } pad when ArePadsReady:
                var (chop, number, count, mode) = (_chops.Chops[pad.Number - 1], pad.Number, _chops.Count, ChopMode);
                return await ExportAsync("Saving the chop", "Couldn't save the chop", (job, _) =>
                {
                    var name = FileNamer.SingleChopFileName(job.Song, job.Label, mode, number, count, job.Request.TargetBpm,
                        job.Request.Stretch, job.Request.PitchSemitones, job.StartSec);
                    return new[] { Exporter.SaveLoop(job.OutputRoot, job.Song, name, chop) };
                });
            case ExportTile tile:
                var paths = tile.Paths.Where(File.Exists).ToArray();
                if (paths.Length > 0) return paths;
                ErrorMessage = "These files were moved or deleted. Save them again to drag them out.";
                return null;
            default:
                return null;
        }
    }

    /// <summary>Reads the job on the UI thread, then renders and saves in the background while <see cref="IsBusy"/> and
    /// returns what <paramref name="save"/> made. On failure shows why in <see cref="ErrorMessage"/> and returns null.</summary>
    private async Task<T?> ExportAsync<T>(string progress, string failure, Func<ExportJob, RenderedLoop, T> save) where T : class
    {
        if (IsBusy || Session is not { } session || Snapshot is not { } snapshot || Selection is not { } sel) return null;
        if (ShowNoFit()) return null;
        if (CurrentRequest() is not { } request)
        {
            ErrorMessage = "Choose a clean tempo, or turn on “Stretch to”, to save this loop.";
            return null;
        }
        var job = new ExportJob(session.Clip, request, session.SongName, sel.Label,
            KeyOf(snapshot, sel).Transposed(request.PitchSemitones), Settings.OutputRoot);

        ErrorMessage = "";
        IsBusy = true;
        ProgressText = progress;
        var loop = LoopFor(job.Clip, job.Request);
        try
        {
            T? saved = null;
            await _runInBackground(() => saved = save(job, loop.Value));
            return saved;
        }
        catch (Exception e)
        {
            ForgetLoop(loop);
            ErrorMessage = $"{failure}: {RenderErrorText(e)}";
            return null;
        }
        finally
        {
            IsBusy = false;
            ProgressText = "";
        }
    }

    /// <summary>Key of the selection's bars. A selection on its own grid is mapped to the song grid's bars by time.</summary>
    private static KeyResult KeyOf(SessionSnapshot snapshot, Selection sel)
    {
        if (sel.Grid == snapshot.Grid) return snapshot.KeyFor(sel.StartBar, sel.SongBars);
        var g = snapshot.Grid;
        int start = NearestBar(g, sel.StartSec), end = Math.Max(start + 1, NearestBar(g, sel.EndSec));
        return snapshot.KeyFor(start, end - start);
    }

    /// <summary>Puts <paramref name="tile"/> first, dropping an older tile of the same file (or chop folder, whose
    /// first file is always 01.wav).</summary>
    private void AddTile(ExportTile tile)
    {
        if (tile.Paths.Count > 0)
            foreach (var old in Tiles.Where(t => t.Paths.Count > 0
                         && string.Equals(t.Paths[0], tile.Paths[0], StringComparison.OrdinalIgnoreCase)).ToList())
                Tiles.Remove(old);
        Tiles.Insert(0, tile);
    }

    /// <summary>The file or folder name without the song in front, to keep tiles short (their tooltip shows where
    /// the files are).</summary>
    private static string TileTitle(string song, string name)
    {
        var prefix = FileNamer.Sanitize(song) + " - ";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }
}
