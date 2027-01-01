using Xunit;

namespace Kinoko.Core.Tests;

public class SettingsFileTests
{
    [Fact]
    public void SavedThemeIsRestored()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder["data"], "settings.json");
        Assert.False(new SettingsFile(path).Load().Dark);
        new SettingsFile(path).Save(new() { Dark = true });
        Assert.True(new SettingsFile(path).Load().Dark);
        new SettingsFile(path).Save(new() { Dark = false });
        Assert.False(new SettingsFile(path).Load().Dark);
        Assert.Equal([path], Directory.GetFiles(folder["data"]));
    }

    [Theory]
    [InlineData("{壊れた")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Dark\":\"はい\"}")]
    public void DamagedSettingsFallBackToDefaults(string text)
    {
        using var folder = new TemporaryFolder();
        File.WriteAllText(folder["settings.json"], text);
        var settings = new SettingsFile(folder["settings.json"]);
        Assert.False(settings.Load().Dark);
        settings.Save(new() { Dark = true });
        Assert.True(settings.Load().Dark);
    }

    [Fact]
    public void LockedSettingsFallBackToDefaults()
    {
        using var folder = new TemporaryFolder();
        var settings = new SettingsFile(folder["settings.json"]);
        settings.Save(new() { Dark = true });
        using (File.Open(folder["settings.json"], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(settings.Load().Dark);
        Assert.True(settings.Load().Dark);
    }

    [Fact]
    public void UnknownItemsFromNewerVersionAreIgnored()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllText(folder["settings.json"], "{\"Dark\":true,\"Future\":1}");
        Assert.True(new SettingsFile(folder["settings.json"]).Load().Dark);
    }

    [Fact]
    public void SpacingIsRestoredAndOldSettingsHaveNone()
    {
        using var folder = new TemporaryFolder();
        var settings = new SettingsFile(folder["settings.json"]);
        File.WriteAllText(folder["settings.json"], "{\"Dark\":true}");
        Assert.Equal(new AppSettings { Dark = true }, settings.Load());
        var changed = settings.Load() with { Line = 1.3, Gap = 0, Justify = false };
        settings.Save(changed);
        Assert.Equal(changed, settings.Load());
        Assert.True(settings.Load().Dark);
    }
}
