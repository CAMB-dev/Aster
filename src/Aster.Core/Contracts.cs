namespace Aster.Core;

/// <summary>One mail service (Outlook, Gmail, ...): signs accounts in and opens their mailboxes.</summary>
public interface IMailProvider
{
    MailProviderKind Kind { get; }

    /// <summary>Accounts that were signed in before and can be used without prompting.</summary>
    Task<IReadOnlyList<MailAccount>> GetAccountsAsync(CancellationToken ct = default);

    /// <summary>Runs the interactive sign-in and returns the new (or re-authorised) account.</summary>
    Task<MailAccount> SignInAsync(CancellationToken ct = default);

    /// <summary>Re-runs interactive sign-in for an account whose saved sign-in expired.</summary>
    Task<MailAccount> ReauthenticateAsync(MailAccount account, CancellationToken ct = default);

    /// <summary>Forgets the account and its saved tokens on this PC.</summary>
    Task SignOutAsync(MailAccount account, CancellationToken ct = default);

    IMailbox OpenMailbox(MailAccount account);
}

/// <summary>Mail operations for one account. Message ids are only meaningful within this mailbox.</summary>
public interface IMailbox
{
    MailAccount Account { get; }

    /// <summary>Folder id the provider accepts for the inbox without looking it up.</summary>
    string InboxFolderId { get; }

    Task<IReadOnlyList<MailFolder>> GetFoldersAsync(CancellationToken ct = default);
    Task<MailPage> GetMessagesAsync(string folderId, int pageSize, string? pageToken, CancellationToken ct = default);
    Task<MailPage> SearchAsync(string query, int pageSize, string? pageToken, CancellationToken ct = default);
    Task<MailDetail> GetMessageAsync(string messageId, CancellationToken ct = default);

    Task SetReadAsync(string messageId, bool isRead, CancellationToken ct = default);
    Task SetFlaggedAsync(string messageId, bool isFlagged, CancellationToken ct = default);

    /// <summary>Moves a message and returns its id in the destination folder (providers may change it).</summary>
    Task<string> MoveAsync(string messageId, string destinationFolderId, CancellationToken ct = default);

    /// <summary>Moves a message to the deleted items folder (not a permanent delete).</summary>
    Task DeleteAsync(string messageId, CancellationToken ct = default);

    Task SendAsync(OutgoingMail mail, CancellationToken ct = default);

    /// <summary>Replies to or forwards a message, quoting the original. <paramref name="mail"/>'s body is the
    /// new text written above the quote; its recipients are added to the ones the reply already has
    /// (a forward starts with none).</summary>
    Task RespondAsync(string messageId, ResponseKind kind, OutgoingMail mail, CancellationToken ct = default);
}

/// <summary>The account's saved sign-in can no longer be used silently; the user must sign in again.</summary>
public sealed class SignInRequiredException(MailAccount account, Exception? inner = null)
    : Exception($"{account.Address} needs to sign in again.", inner)
{
    public MailAccount Account { get; } = account;
}

/// <summary>The provider's service returned an error.</summary>
public sealed class MailServiceException(string message, int? statusCode = null, Exception? inner = null)
    : Exception(message, inner)
{
    public int? StatusCode { get; } = statusCode;
}
