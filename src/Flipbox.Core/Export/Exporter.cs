using System.Text.RegularExpressions;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>Writes rendered loops and chops to disk as 24-bit WAV files.</summary>
public static class Exporter
{
    private static readonly Regex NumberedWav = new(@"^[0-9]{2,}\.wav$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string SaveLoop(string outputRoot, string song, string fileName, AudioClip audio)
    {
        RequireSingleSegment(fileName, nameof(fileName));
        var dir = Path.Combine(outputRoot, FileNamer.Sanitize(song));
        RequireInside(outputRoot, dir);
        var path = Path.Combine(dir, fileName);
        RequireInside(outputRoot, path);
        Directory.CreateDirectory(dir);
        WavWriter.Write24(path, audio);
        return path;
    }

    public static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName, IReadOnlyList<AudioClip> chops)
    {
        RequireSingleSegment(folderName, nameof(folderName));
        var dir = Path.Combine(outputRoot, FileNamer.Sanitize(song), folderName);
        RequireInside(outputRoot, dir);
        if (Directory.Exists(dir))
            foreach (var old in Directory.GetFiles(dir).Where(f => NumberedWav.IsMatch(Path.GetFileName(f))))
                File.Delete(old);
        Directory.CreateDirectory(dir);
        var paths = new List<string>(chops.Count);
        for (int i = 0; i < chops.Count; i++)
        {
            var path = Path.Combine(dir, FileNamer.ChopFileName(i + 1, chops.Count));
            WavWriter.Write24(path, chops[i]);
            paths.Add(path);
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
