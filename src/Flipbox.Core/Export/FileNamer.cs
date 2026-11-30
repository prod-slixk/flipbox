using System.Globalization;
using Flipbox.Core.Analysis;

namespace Flipbox.Core.Export;

/// <summary>Builds the file and folder names for exported loops and chops.</summary>
public static class FileNamer
{
    private const int MaxSongLength = 80;

    public static string Sanitize(string songName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(songName.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray()).Trim();
        if (s.Length > MaxSongLength) s = s[..MaxSongLength];
        // Windows strips trailing spaces and dots from names, which breaks paths.
        s = s.TrimEnd(' ', '.');
        return s.Length == 0 ? "untitled" : s;
    }

    public static string LabelText(LoopLabel l) => l switch
    {
        LoopLabel.DarkCalm => "dark-calm",
        LoopLabel.FullLoud => "full-loud",
        LoopLabel.Sparse => "sparse",
        _ => "custom",
    };

    public static string LoopFileName(string song, LoopLabel label, int flBars, double bpm, KeyResult? key, bool stretched, int pitch)
    {
        var keyToken = key is { Clear: true } k ? k.ShortName + " " : "";
        var tag = stretched ? "stretched" : "clean";
        if (pitch != 0) tag += $" {(pitch > 0 ? "+" : "-")}{Math.Abs(pitch).ToString(CultureInfo.InvariantCulture)}st";
        return $"{Sanitize(song)} - {LabelText(label)} {flBars} bars {CleanTempoCalculator.FormatBpm(bpm)}bpm {keyToken}[{tag}].wav";
    }

    public static string ChopFolderName(string song, LoopLabel label, ChopMode mode) =>
        $"{Sanitize(song)} - {LabelText(label)} chops ({mode.ToString().ToLowerInvariant()})";

    public static string ChopFileName(int index, int count)
    {
        int width = Math.Max(2, count.ToString(CultureInfo.InvariantCulture).Length);
        return index.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + ".wav";
    }
}
