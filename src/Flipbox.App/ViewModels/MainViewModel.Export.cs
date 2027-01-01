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
    private Task SaveLoop() => ExportAsync("Saving the loop", "Couldn't save the loop", (job, loop) =>
    {
        var name = FileNamer.LoopFileName(job.Song, job.Label, loop.FlBars, job.Request.TargetBpm, job.Key,
            job.Request.Stretch, job.Request.PitchSemitones, job.StartSec);
        var path = Exporter.SaveLoop(job.OutputRoot, job.Song, name, loop.Audio);
        return new ExportTile(TileTitle(job.Song, Path.GetFileNameWithoutExtension(name)), new[] { path });
    });

    /// <summary>Renders the selection as <see cref="SaveLoopCommand"/> does and saves its chops (01.wav, 02.wav …)
    /// in <c>&lt;song&gt; - &lt;label&gt; chops (&lt;mode&gt;) from &lt;m&gt;m&lt;ss&gt;s</c>, replacing an earlier set
    /// of the same section there.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveChops(ChopMode mode) => ExportAsync("Saving the chops", "Couldn't save the chops", (job, loop) =>
    {
        var chops = ChopRenderer.Render(loop, job.Request.Grid.BeatsPerBar, mode);
        var folder = FileNamer.ChopFolderName(job.Song, job.Label, mode, job.StartSec);
        var paths = Exporter.SaveChops(job.OutputRoot, job.Song, folder, chops);
        return new ExportTile($"{TileTitle(job.Song, folder)} · {paths.Count} files", paths);
    });

    private bool CanSave() => Selection is not null && !IsBusy;

    /// <summary>Reads the job on the UI thread, then renders and saves in the background while <see cref="IsBusy"/>;
    /// on success puts the tile first, on failure shows why in <see cref="ErrorMessage"/>.</summary>
    private async Task ExportAsync(string progress, string failure, Func<ExportJob, RenderedLoop, ExportTile> save)
    {
        if (IsBusy || Session is not { } session || Snapshot is not { } snapshot || Selection is not { } sel) return;
        if (ShowNoFit()) return;
        if (CurrentRequest() is not { } request)
        {
            ErrorMessage = "Choose a clean tempo, or turn on “Stretch to”, to save this loop.";
            return;
        }
        var job = new ExportJob(session.Clip, request, session.SongName, sel.Label,
            KeyOf(snapshot, sel).Transposed(request.PitchSemitones), Settings.OutputRoot);

        ErrorMessage = "";
        IsBusy = true;
        ProgressText = progress;
        try
        {
            ExportTile? tile = null;
            await _runInBackground(() => tile = save(job, Render(job.Clip, job.Request)));
            AddTile(tile!);
        }
        catch (Exception e)
        {
            ErrorMessage = $"{failure}: {RenderErrorText(e)}";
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
