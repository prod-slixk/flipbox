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

    /// <summary><c>&lt;song&gt; - &lt;label&gt; &lt;N&gt; bars &lt;BPM&gt;bpm &lt;Key&gt; from &lt;m&gt;m&lt;ss&gt;s
    /// [clean|stretched].wav</c>. <paramref name="startSec"/> is where the section starts in the song, so two different
    /// sections with the same label, length, tempo and key get different names (and saving the same section again
    /// replaces its own file).</summary>
    public static string LoopFileName(string song, LoopLabel label, int flBars, double bpm, KeyResult? key, bool stretched,
        int pitch, double startSec)
    {
        var keyToken = key is { Clear: true } k ? k.ShortName + " " : "";
        var tag = stretched ? "stretched" : "clean";
        if (pitch != 0) tag += $" {(pitch > 0 ? "+" : "-")}{Math.Abs(pitch).ToString(CultureInfo.InvariantCulture)}st";
        return $"{Sanitize(song)} - {LabelText(label)} {flBars} bars {CleanTempoCalculator.FormatBpm(bpm)}bpm {keyToken}"
               + $"{FromToken(startSec)} [{tag}].wav";
    }

    /// <summary><c>&lt;song&gt; - &lt;label&gt; chops (&lt;mode&gt;) from &lt;m&gt;m&lt;ss&gt;s</c>; see
    /// <see cref="LoopFileName"/> for <paramref name="startSec"/>.</summary>
    public static string ChopFolderName(string song, LoopLabel label, ChopMode mode, double startSec) =>
        $"{Sanitize(song)} - {LabelText(label)} chops ({mode.ToString().ToLowerInvariant()}) {FromToken(startSec)}";

    /// <summary>"from 1m17s": the section's start in the song, in minutes and whole seconds (rounded, as the
    /// suggestion list shows times), seconds always two digits.</summary>
    public static string FromToken(double startSec)
    {
        int s = (int)Math.Round(Math.Max(0, startSec));
        return string.Create(CultureInfo.InvariantCulture, $"from {s / 60}m{s % 60:00}s");
    }

    public static string ChopFileName(int index, int count)
    {
        int width = Math.Max(2, count.ToString(CultureInfo.InvariantCulture).Length);
        return index.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + ".wav";
    }
}
