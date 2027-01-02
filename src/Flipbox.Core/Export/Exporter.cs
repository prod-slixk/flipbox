using System.Text.RegularExpressions;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>
/// Writes rendered loops and chops to disk as 24-bit WAV files, inside the output folder only. Saves are safe to
/// fail: everything is written in full to temporary files first (next to its target, inside the output folder), and
/// an earlier file or chop set is only replaced once the new one is complete. A chop set is replaced whole or not at all.
/// </summary>
public static class Exporter
{
    private static readonly Regex NumberedWav = new(@"^[0-9]{2,}\.wav$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Saves <paramref name="audio"/> as <c>&lt;outputRoot&gt;\&lt;song&gt;\&lt;fileName&gt;</c>, replacing
    /// an earlier file of that name only once the new one is fully written. A file that already holds exactly this audio is
    /// left alone: a DAW it was dragged into may have it open, and then it can't be replaced.</summary>
    public static string SaveLoop(string outputRoot, string song, string fileName, AudioClip audio) =>
        SaveLoop(outputRoot, song, fileName, audio, WavWriter.Write24);

    /// <summary><see cref="SaveLoop(string, string, string, AudioClip)"/> with the WAV encoder injected (tests make it
    /// fail midway).</summary>
    internal static string SaveLoop(string outputRoot, string song, string fileName, AudioClip audio,
        Action<Stream, AudioClip> encode)
    {
        RequireSingleSegment(fileName, nameof(fileName));
        var dir = Path.Combine(outputRoot, FileNamer.Sanitize(song));
        RequireInside(outputRoot, dir);
        var path = Path.Combine(dir, fileName);
        RequireInside(outputRoot, path);
        if (WavWriter.IsSaved(path, audio)) return path;
        var tmp = WavWriter.TempSibling(path);
        RequireInside(outputRoot, tmp);
        Directory.CreateDirectory(dir);
        WavWriter.WriteReplacing(path, tmp, s => encode(s, audio));
        return path;
    }

    /// <summary>
    /// Saves <paramref name="chops"/> as 01.wav, 02.wav … in <c>&lt;outputRoot&gt;\&lt;song&gt;\&lt;folderName&gt;</c>.
    /// The new set is written to a temporary folder beside it first; only when all of it is written does it take the
    /// place of the numbered files of an earlier set (other files are kept). If one of those can't be replaced, they all
    /// stay. Files that already hold exactly these chops are left alone: a DAW may have them open.
    /// </summary>
    public static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName, IReadOnlyList<AudioClip> chops) =>
        SaveChops(outputRoot, song, folderName, chops, WavWriter.Write24);

    /// <summary><see cref="SaveChops(string, string, string, IReadOnlyList{AudioClip})"/> with the WAV encoder
    /// and the file mover injected (tests make them fail midway).</summary>
    internal static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName,
        IReadOnlyList<AudioClip> chops, Action<Stream, AudioClip> encode, Action<string, string>? move = null)
    {
        RequireSingleSegment(folderName, nameof(folderName));
        var songDir = Path.Combine(outputRoot, FileNamer.Sanitize(song));
        RequireInside(outputRoot, songDir);
        var dir = Path.Combine(songDir, folderName);
        RequireInside(outputRoot, dir);
        var staging = Path.Combine(songDir, WavWriter.TempPrefix + Guid.NewGuid().ToString("N"));
        RequireInside(outputRoot, staging);
        var aside = Path.Combine(songDir, WavWriter.TempPrefix + Guid.NewGuid().ToString("N"));
        RequireInside(outputRoot, aside);

        var names = Enumerable.Range(1, chops.Count).Select(i => FileNamer.ChopFileName(i, chops.Count)).ToList();
        var paths = names.Select(n => Path.Combine(dir, n)).ToList();
        foreach (var p in paths) RequireInside(outputRoot, p);

        var changed = Enumerable.Range(0, chops.Count).Where(i => !WavWriter.IsSaved(paths[i], chops[i])).ToList();
        var current = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var old = changed.Select(i => names[i]).Where(n => File.Exists(Path.Combine(dir, n))).ToList();
        if (Directory.Exists(dir))
            old.AddRange(Directory.GetFiles(dir).Select(p => Path.GetFileName(p))
                .Where(n => NumberedWav.IsMatch(n) && !current.Contains(n)));
        if (changed.Count == 0 && old.Count == 0) return paths;
        foreach (var n in old)
            if (File.GetAttributes(Path.Combine(dir, n)).HasFlag(FileAttributes.ReadOnly)) // could be moved, but not removed
                throw new IOException($"{n} is read-only, so {Kept}");

        try
        {
            Directory.CreateDirectory(staging);
            foreach (int i in changed)
            {
                var staged = Path.Combine(staging, names[i]);
                RequireInside(outputRoot, staged);
                using var f = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                encode(f, chops[i]);
                f.Flush(flushToDisk: true);
            }

            // The new set is complete: it can take the earlier one's place.
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(aside);
            Swap(dir, old, aside, changed.Select(i => names[i]), staging, move ?? File.Move);
            DeleteTemp(aside);
        }
        finally { DeleteTemp(staging); }
        return paths;
    }

    private const string Kept = "your earlier chops were left as they were.";

    /// <summary>Moves the files <paramref name="old"/> out of <paramref name="dir"/> to <paramref name="aside"/> and
    /// <paramref name="fresh"/> in from <paramref name="staging"/>. If one can't be moved, moves everything back and
    /// throws. An old file that can't be moved back stays in <paramref name="aside"/>, and the message says so.</summary>
    private static void Swap(string dir, IEnumerable<string> old, string aside, IEnumerable<string> fresh, string staging,
        Action<string, string> move)
    {
        var moved = new Stack<(string From, string To)>();
        string name = "";
        void Move(string from, string to)
        {
            move(from, to);
            moved.Push((from, to));
        }
        try
        {
            foreach (var n in old) Move(Path.Combine(dir, name = n), Path.Combine(aside, n));
            foreach (var n in fresh) Move(Path.Combine(staging, name = n), Path.Combine(dir, n));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            while (moved.TryPop(out var m))
            {
                try { move(m.To, m.From); }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException) { } // seen below
            }
            if (Directory.EnumerateFiles(aside).Any())
                throw new IOException($"{name} couldn't be replaced, and not every earlier chop could be put back. "
                                      + $"The missing ones are in {aside}", e);
            DeleteTemp(aside);
            if (IsOpenElsewhere(e))
                throw new IOException($"{name} is open in another program, so {Kept} Close it there, then save again.", e);
            throw;
        }
    }

    /// <summary>Windows' sharing and lock violations.</summary>
    private static bool IsOpenElsewhere(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 32 or 33;

    private static void DeleteTemp(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void RequireSingleSegment(string name, string param)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || Path.IsPathRooted(name) || Path.GetFileName(name) != name)
            throw new ArgumentException($"Must be a single file or folder name: '{name}'", param);
    }

    private static void RequireInside(string outputRoot, string path)
    {
        var root = Path.GetFullPath(outputRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Path escapes the output folder: '{path}'");
    }
}
