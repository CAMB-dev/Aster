namespace Aster.Core;

public enum MailProviderKind { Outlook, Gmail }

/// <summary>A signed-in mail account. <see cref="Id"/> is stable across app restarts.</summary>
public sealed record MailAccount(string Id, MailProviderKind Provider, string Address, string DisplayName);

public enum WellKnownFolder { None, Inbox, Drafts, Sent, Archive, Junk, Deleted }

public sealed record MailFolder(
    string Id,
    string Name,
    WellKnownFolder Kind,
    int UnreadCount,
    int TotalCount,
    IReadOnlyList<MailFolder> Children);

public sealed record MailAddress(string Name, string Address)
{
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Name) || Name == Address ? Address : $"{Name} <{Address}>";
}

public sealed record MailSummary(
    string AccountId,
    string Id,
    string? FolderId,
    string Subject,
    MailAddress? From,
    DateTimeOffset Received,
    string Preview,
    bool IsRead,
    bool IsFlagged,
    bool HasAttachments);

public sealed record MailBody(string Content, bool IsHtml);

public sealed record MailDetail(
    MailSummary Summary,
    IReadOnlyList<MailAddress> To,
    IReadOnlyList<MailAddress> Cc,
    MailBody Body);

/// <summary>One page of messages. <see cref="NextPageToken"/> is null on the last page.</summary>
public sealed record MailPage(IReadOnlyList<MailSummary> Items, string? NextPageToken)
{
    public static MailPage Empty { get; } = new([], null);
}

public sealed record OutgoingMail(
    IReadOnlyList<MailAddress> To,
    IReadOnlyList<MailAddress> Cc,
    IReadOnlyList<MailAddress> Bcc,
    string Subject,
    string Body,
    bool IsHtml = false);

public enum ResponseKind { Reply, ReplyAll, Forward }
