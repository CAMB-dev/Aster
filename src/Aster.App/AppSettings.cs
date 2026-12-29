using System.Text.Json;

namespace Aster.App;

/// <summary>Where Aster keeps its files: %LOCALAPPDATA%\Aster.</summary>
public static class AppPaths
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aster");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string WebViewData => Path.Combine(Root, "WebView2");
}

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Application (client) ID of the user's own Microsoft Entra app registration.</summary>
    public string? OutlookClientId { get; set; }

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(AppPaths.SettingsFile)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(); // an unreadable file just sends the user back to setup
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Root);
        File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Json));
    }
}
