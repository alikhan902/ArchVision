using System;
using System.IO;
using ArchVision.Desktop;
using Xunit;

namespace ArchVision.UnitTests;

public sealed class AppSettingsTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("ArchVisionSettings");
    private string SettingsPath => Path.Combine(folder.FullName, "settings.json");

    [Theory]
    [InlineData(InterfaceLanguage.Russian, AppTheme.System)]
    [InlineData(InterfaceLanguage.Russian, AppTheme.Dark)]
    [InlineData(InterfaceLanguage.Russian, AppTheme.Light)]
    [InlineData(InterfaceLanguage.English, AppTheme.System)]
    [InlineData(InterfaceLanguage.English, AppTheme.Dark)]
    [InlineData(InterfaceLanguage.English, AppTheme.Light)]
    public void ReplacesAndRestoresPreferences(InterfaceLanguage language, AppTheme theme)
    {
        var settings = new AppSettings(language, theme);
        Assert.True(new AppSettings().TrySave(SettingsPath));
        Assert.True(settings.TrySave(SettingsPath));
        Assert.Equal(settings, AppSettings.Load(SettingsPath));
        Assert.Single(folder.GetFiles());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("""{"Language":"French","Theme":"Dark"}""")]
    [InlineData("""{"Language":"English","Theme":99}""")]
    public void MissingOrInvalidFileUsesDefaults(string? content)
    {
        if (content is not null)
            File.WriteAllText(SettingsPath, content);

        Assert.Equal(new AppSettings(InterfaceLanguage.Russian, AppTheme.System), AppSettings.Load(SettingsPath));
    }

    [Fact]
    public void FailedSavePreservesExistingFile()
    {
        File.WriteAllText(SettingsPath, "existing");
        Assert.False(new AppSettings().TrySave(Path.Combine(SettingsPath, "nested.json")));
        Assert.Equal("existing", File.ReadAllText(SettingsPath));
    }

    public void Dispose() => folder.Delete(recursive: true);
}
