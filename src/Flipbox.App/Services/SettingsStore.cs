using System.IO;
using System.Text.Json;

namespace Flipbox.App.Services;

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON at <paramref name="path"/> (<see cref="FilePath"/>).</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Where the app keeps its settings: <c>%AppData%\Flipbox\settings.json</c>.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Flipbox", "settings.json");

    public string FilePath { get; } = path;

    /// <summary>The saved settings, or <see cref="AppSettings.Default"/> when the file is missing, unreadable,
    /// not valid JSON, or holds values that can't be used (no output folder, an invalid trap range).</summary>
    public AppSettings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
            return settings is { IsUsable: true } ? settings : AppSettings.Default;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return AppSettings.Default;
        }
    }

    /// <summary>Writes <paramref name="settings"/>, creating the folder if needed. The file is replaced whole, so a
    /// crash mid-write leaves the old settings. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> if it can't be written.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var dir = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        Directory.CreateDirectory(dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
