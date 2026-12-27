using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArchVision.Desktop;

public enum InterfaceLanguage { Russian, English }
public enum AppTheme { System, Dark, Light }

public sealed record AppSettings(InterfaceLanguage Language = InterfaceLanguage.Russian, AppTheme Theme = AppTheme.System)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        WriteIndented = true
    };

    private static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "ArchVision", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path ?? DefaultPath), Options);
            if (settings is not null && Enum.IsDefined(settings.Language) && Enum.IsDefined(settings.Theme))
                return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing, unreadable or damaged file must not prevent startup.
        }
        return new();
    }

    public bool TrySave(string? path = null)
    {
        path ??= DefaultPath;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
