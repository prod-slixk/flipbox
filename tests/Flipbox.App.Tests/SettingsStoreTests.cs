using Flipbox.App.Services;

namespace Flipbox.App.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void Defaults_AreDocumentsFlipbox_120To170_ClickOn()
    {
        var d = AppSettings.Default;
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Flipbox"), d.OutputRoot);
        Assert.Equal(120, d.TrapMin);
        Assert.Equal(170, d.TrapMax);
        Assert.True(d.ClickOn);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        Assert.Equal(AppSettings.Default, new SettingsStore(SettingsPath).Load());
    }

    [Fact]
    public void Settings_RoundTripAndDefaultsOnCorrupt()
    {
        var store = new SettingsStore(SettingsPath);
        var s = new AppSettings(@"D:\Beats\Loops", 130, 160, false);
        store.Save(s); // also creates the missing folder
        Assert.Equal(s, new SettingsStore(SettingsPath).Load());

        File.WriteAllText(SettingsPath, "{ not json at all");
        Assert.Equal(AppSettings.Default, store.Load());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"TrapMin": 170, "TrapMax": 120, "OutputRoot": "D:\\x", "ClickOn": true}""")]
    [InlineData("""{"TrapMin": 0, "TrapMax": 120, "OutputRoot": "D:\\x", "ClickOn": true}""")]
    [InlineData("""{"TrapMin": 120, "TrapMax": 170, "ClickOn": true}""")]
    public void Load_UnusableValues_ReturnsDefaults(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, json);
        Assert.Equal(AppSettings.Default, new SettingsStore(SettingsPath).Load());
    }
}
