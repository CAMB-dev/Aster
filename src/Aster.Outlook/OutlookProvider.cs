using Aster.Core;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace Aster.Outlook;

/// <summary>
/// Outlook.com accounts through Microsoft Graph. Sign-in uses the system browser; tokens are kept in a
/// DPAPI-encrypted cache, so each account signs in once and later calls are silent.
/// </summary>
public sealed class OutlookProvider : IMailProvider
{
    private readonly IPublicClientApplication _app;
    private readonly HttpClient _http;

    private OutlookProvider(IPublicClientApplication app, HttpClient http)
    {
        _app = app;
        _http = http;
    }

    public MailProviderKind Kind => MailProviderKind.Outlook;

    public static async Task<OutlookProvider> CreateAsync(OutlookOptions options, HttpClient? http = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ClientId);
        var app = PublicClientApplicationBuilder.Create(options.ClientId)
            .WithAuthority(options.Authority)
            .WithRedirectUri("http://localhost")
            .Build();

        Directory.CreateDirectory(options.CacheDirectory);
        var storage = new StorageCreationPropertiesBuilder("outlook_tokens.bin", options.CacheDirectory).Build();
        var cache = await MsalCacheHelper.CreateAsync(storage);
        cache.RegisterCache(app.UserTokenCache);

        return new OutlookProvider(app, http ?? new HttpClient());
    }

    public async Task<IReadOnlyList<MailAccount>> GetAccountsAsync(CancellationToken ct = default) =>
        (await _app.GetAccountsAsync()).Select(ToMailAccount)
            .OrderBy(a => a.Address, StringComparer.OrdinalIgnoreCase).ToList();

    public Task<MailAccount> SignInAsync(CancellationToken ct = default) =>
        InteractiveAsync(_app.AcquireTokenInteractive(OutlookOptions.Scopes).WithPrompt(Prompt.SelectAccount), ct);

    public async Task<MailAccount> ReauthenticateAsync(MailAccount account, CancellationToken ct = default)
    {
        var builder = _app.AcquireTokenInteractive(OutlookOptions.Scopes);
        var existing = await _app.GetAccountAsync(account.Id);
        builder = existing is not null ? builder.WithAccount(existing) : builder.WithLoginHint(account.Address);
        return await InteractiveAsync(builder, ct);
    }

    /// <summary>Signs in through the system browser, mapping MSAL errors to the app's own exceptions.</summary>
    private static async Task<MailAccount> InteractiveAsync(AcquireTokenInteractiveParameterBuilder builder, CancellationToken ct)
    {
        try
        {
            var result = await builder.WithUseEmbeddedWebView(false).ExecuteAsync(ct);
            return ToMailAccount(result.Account);
        }
        catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
        {
            throw new OperationCanceledException("Sign-in was cancelled.", ex, ct);
        }
        catch (MsalException ex)
        {
            throw new MailServiceException($"Sign-in failed: {ex.Message}", inner: ex);
        }
    }

    public async Task SignOutAsync(MailAccount account, CancellationToken ct = default)
    {
        if (await _app.GetAccountAsync(account.Id) is { } existing)
            await _app.RemoveAsync(existing);
    }

    public IMailbox OpenMailbox(MailAccount account) =>
        new OutlookMailbox(account, new GraphClient(_http, ct => GetTokenSilentlyAsync(account, ct)));

    private async Task<string> GetTokenSilentlyAsync(MailAccount account, CancellationToken ct)
    {
        var existing = await _app.GetAccountAsync(account.Id) ?? throw new SignInRequiredException(account);
        try
        {
            var result = await _app.AcquireTokenSilent(OutlookOptions.Scopes, existing).ExecuteAsync(ct);
            return result.AccessToken;
        }
        catch (MsalUiRequiredException ex)
        {
            throw new SignInRequiredException(account, ex);
        }
        catch (MsalServiceException ex) when (ex.ErrorCode is "invalid_grant")
        {
            throw new SignInRequiredException(account, ex);
        }
    }

    private static MailAccount ToMailAccount(IAccount account) => new(
        account.HomeAccountId.Identifier,
        MailProviderKind.Outlook,
        account.Username,
        account.Username);
}
