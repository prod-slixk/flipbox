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
        return $"{Sanitize(song)} - {LabelText(label)} {flBars} bars {CleanTempoCalculator.FormatBpm(bpm)}bpm {keyToken}"
               + $"{FromToken(startSec)} {Tag(stretched, pitch)}.wav";
    }

    /// <summary>"[clean]", "[stretched -3st]".</summary>
    private static string Tag(bool stretched, int pitch) => $"[{(stretched ? "stretched" : "clean")}{Shift(pitch)}]";

    /// <summary>" +3st", " -3st", or nothing at the song's own pitch.</summary>
    private static string Shift(int pitch) => pitch == 0 ? ""
        : string.Create(CultureInfo.InvariantCulture, $" {(pitch > 0 ? "+" : "-")}{Math.Abs(pitch)}st");

    /// <summary>"beat", "bar" or "hit".</summary>
    private static string ChopWord(ChopMode mode) => mode switch { ChopMode.Beat => "beat", ChopMode.Bar => "bar", _ => "hit" };

    /// <summary><c>&lt;song&gt; - &lt;label&gt; chops (beat|bar|hits) &lt;BPM&gt;bpm from &lt;m&gt;m&lt;ss&gt;s
    /// [clean|stretched]</c>; see <see cref="LoopFileName"/> for <paramref name="startSec"/>. A set at another tempo or
    /// pitch gets a folder of its own.</summary>
    public static string ChopFolderName(string song, LoopLabel label, ChopMode mode, double bpm, bool stretched, int pitch,
        double startSec) =>
        $"{Sanitize(song)} - {LabelText(label)} chops ({(mode == ChopMode.Transient ? "hits" : ChopWord(mode))}) "
        + $"{CleanTempoCalculator.FormatBpm(bpm)}bpm {FromToken(startSec)} {Tag(stretched, pitch)}";

    /// <summary>"56 hits · 184bpm +3st · from 0m44s": a saved chop set on its tile, which cuts off long text, so what
    /// tells two sets of a section apart comes first.</summary>
    public static string ChopTileTitle(ChopMode mode, int count, double bpm, int pitch, double startSec) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {ChopWord(mode)}{(count == 1 ? "" : "s")}")
        + $" · {CleanTempoCalculator.FormatBpm(bpm)}bpm{Shift(pitch)} · {FromToken(startSec)}";

    /// <summary>"from 1m17s": the section's start in the song, in minutes and whole seconds (rounded, as the
    /// suggestion list shows times), seconds always two digits.</summary>
    public static string FromToken(double startSec)
    {
        int s = (int)Math.Round(Math.Max(0, startSec));
        return string.Create(CultureInfo.InvariantCulture, $"from {s / 60}m{s % 60:00}s");
    }

    /// <summary>One chop saved by itself, beside the loops: <c>&lt;song&gt; - &lt;label&gt; hit &lt;n&gt; of &lt;count&gt;
    /// &lt;BPM&gt;bpm from &lt;m&gt;m&lt;ss&gt;s [clean|stretched].wav</c>. Everything that changes its sound is in the
    /// name, so the same chop at another tempo or pitch gets a file of its own.</summary>
    public static string SingleChopFileName(string song, LoopLabel label, ChopMode mode, int number, int count, double bpm,
        bool stretched, int pitch, double startSec) =>
        string.Create(CultureInfo.InvariantCulture, $"{Sanitize(song)} - {LabelText(label)} {ChopWord(mode)} {number} of {count} ")
        + $"{CleanTempoCalculator.FormatBpm(bpm)}bpm {FromToken(startSec)} {Tag(stretched, pitch)}.wav";

    public static string ChopFileName(int index, int count)
    {
        int width = Math.Max(2, count.ToString(CultureInfo.InvariantCulture).Length);
        return index.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0') + ".wav";
    }
}
