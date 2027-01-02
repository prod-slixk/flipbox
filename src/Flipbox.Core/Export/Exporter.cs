using System.Text.RegularExpressions;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>
/// Writes rendered loops and chops to disk as 24-bit WAV files, inside the output folder only. Saves are safe to
/// fail: everything is written in full to temporary files first (next to its target, inside the output folder), and
/// an earlier file or chop set is only replaced once the new one is complete.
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
    /// The new set is written to a temporary folder beside it first; only when all of it is written is it moved in,
    /// and then the numbered files of an earlier set that it did not replace are removed (other files are kept).
    /// </summary>
    public static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName, IReadOnlyList<AudioClip> chops) =>
        SaveChops(outputRoot, song, folderName, chops, WavWriter.Write24);

    /// <summary><see cref="SaveChops(string, string, string, IReadOnlyList{AudioClip})"/> with the WAV encoder
    /// injected (tests make it fail midway).</summary>
    internal static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName,
        IReadOnlyList<AudioClip> chops, Action<Stream, AudioClip> encode)
    {
        RequireSingleSegment(folderName, nameof(folderName));
        var songDir = Path.Combine(outputRoot, FileNamer.Sanitize(song));
        RequireInside(outputRoot, songDir);
        var dir = Path.Combine(songDir, folderName);
        RequireInside(outputRoot, dir);
        var staging = Path.Combine(songDir, WavWriter.TempPrefix + Guid.NewGuid().ToString("N"));
        RequireInside(outputRoot, staging);

        var names = Enumerable.Range(1, chops.Count).Select(i => FileNamer.ChopFileName(i, chops.Count)).ToList();
        var paths = names.Select(n => Path.Combine(dir, n)).ToList();
        foreach (var p in paths) RequireInside(outputRoot, p);
        try
        {
            Directory.CreateDirectory(staging);
            for (int i = 0; i < chops.Count; i++)
            {
                var staged = Path.Combine(staging, names[i]);
                RequireInside(outputRoot, staged);
                using var f = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                encode(f, chops[i]);
                f.Flush(flushToDisk: true);
            }

            // The new set is complete: move it in (each file replaces its namesake at once), then drop the rest of
            // an earlier set.
            Directory.CreateDirectory(dir);
            for (int i = 0; i < chops.Count; i++)
                File.Move(Path.Combine(staging, names[i]), paths[i], overwrite: true);
            var current = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            foreach (var old in Directory.GetFiles(dir))
            {
                var name = Path.GetFileName(old);
                if (NumberedWav.IsMatch(name) && !current.Contains(name)) File.Delete(old);
            }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return paths;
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
