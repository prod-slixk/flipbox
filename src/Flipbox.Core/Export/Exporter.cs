using System.Text.RegularExpressions;
using Flipbox.Core.Audio;

namespace Flipbox.Core.Export;

/// <summary>Writes rendered loops and chops to disk as 24-bit WAV files.</summary>
public static class Exporter
{
    private static readonly Regex NumberedWav = new(@"^\d{2,}\.wav$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string SaveLoop(string outputRoot, string song, string fileName, AudioClip audio)
    {
        var dir = Path.Combine(outputRoot, FileNamer.Sanitize(song));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        WavWriter.Write24(path, audio);
        return path;
    }

    public static IReadOnlyList<string> SaveChops(string outputRoot, string song, string folderName, IReadOnlyList<AudioClip> chops)
    {
        var dir = Path.Combine(outputRoot, FileNamer.Sanitize(song), folderName);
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
}
