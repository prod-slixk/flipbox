namespace Flipbox.Core.Tests;

/// <summary>Path of the reference song (never stored in the repo); null when unavailable.</summary>
public static class RefSong
{
    public static string? Path
    {
        get
        {
            var p = Environment.GetEnvironmentVariable("FLIPBOX_REF_SIR_ALONNE");
            return !string.IsNullOrWhiteSpace(p) && File.Exists(p) ? p : null;
        }
    }
}
