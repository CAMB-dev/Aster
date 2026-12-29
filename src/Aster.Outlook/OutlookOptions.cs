namespace Aster.Outlook;

/// <param name="ClientId">Application (client) ID of the Microsoft Entra app registration.</param>
/// <param name="CacheDirectory">Folder for the encrypted token cache.</param>
public sealed record OutlookOptions(string ClientId, string CacheDirectory)
{
    /// <summary>Personal Microsoft accounts (outlook.com, hotmail.com, live.com).</summary>
    public string Authority { get; init; } = "https://login.microsoftonline.com/consumers";

    public static IReadOnlyList<string> Scopes { get; } = ["User.Read", "Mail.ReadWrite", "Mail.Send"];
}
