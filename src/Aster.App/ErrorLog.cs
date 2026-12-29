namespace Aster.App;

/// <summary>Appends unexpected errors to %LOCALAPPDATA%\Aster\error.log for troubleshooting.</summary>
public static class ErrorLog
{
    public static string FilePath => Path.Combine(AppPaths.Root, "error.log");

    public static void Write(Exception exception)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.AppendAllText(FilePath, $"[{DateTimeOffset.Now:O}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never be the thing that fails.
        }
    }
}
