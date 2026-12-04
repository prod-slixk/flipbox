using System.IO;
using System.Text.Json.Serialization;

namespace Flipbox.App.Services;

/// <summary>What the app remembers between runs.</summary>
/// <param name="OutputRoot">Folder that exported loops go under (one subfolder per song).</param>
/// <param name="TrapMin">Lowest tempo, in BPM, of the trap range clean tempos are picked from.</param>
/// <param name="TrapMax">Highest tempo of that range.</param>
/// <param name="ClickOn">Whether loop preview plays a click on the beats.</param>
public sealed record AppSettings(string OutputRoot, double TrapMin, double TrapMax, bool ClickOn)
{
    public static AppSettings Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Flipbox"), 120, 170, true);

    /// <summary>True when the values can be used as they are: an output folder and a valid trap range.</summary>
    [JsonIgnore]
    public bool IsUsable =>
        !string.IsNullOrWhiteSpace(OutputRoot)
        && double.IsFinite(TrapMin) && double.IsFinite(TrapMax) && TrapMin > 0 && TrapMax >= TrapMin;
}
