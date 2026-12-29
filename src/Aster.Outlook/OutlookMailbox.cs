using Aster.Core;

namespace Aster.Outlook;

internal sealed class OutlookMailbox(MailAccount account, GraphClient graph) : IMailbox
{
    private const string SummaryFields =
        "id,parentFolderId,subject,from,receivedDateTime,bodyPreview,isRead,flag,hasAttachments";
    private const string FolderFields = "id,displayName,childFolderCount,unreadItemCount,totalItemCount";
    private const string PreferHtml = "outlook.body-content-type=\"html\"";

    private static readonly (string Name, WellKnownFolder Kind)[] WellKnownNames =
    [
        ("inbox", WellKnownFolder.Inbox), ("drafts", WellKnownFolder.Drafts),
        ("sentitems", WellKnownFolder.Sent), ("archive", WellKnownFolder.Archive),
        ("junkemail", WellKnownFolder.Junk), ("deleteditems", WellKnownFolder.Deleted),
    ];

    public MailAccount Account { get; } = account;

    public string InboxFolderId => "inbox";

    public async Task<IReadOnlyList<MailFolder>> GetFoldersAsync(CancellationToken ct = default)
    {
        var kindsTask = GetWellKnownIdsAsync(ct);
        var top = await GetAllAsync<GraphFolder>($"me/mailFolders?$top=100&$select={FolderFields}", ct);
        var kinds = await kindsTask;
        var folders = await Task.WhenAll(top.Select(f => ToFolderAsync(f, kinds, ct)));
        return folders
            .OrderBy(f => f.Kind == WellKnownFolder.None ? int.MaxValue : (int)f.Kind)
            .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task<Dictionary<string, WellKnownFolder>> GetWellKnownIdsAsync(CancellationToken ct)
    {
        var lookups = WellKnownNames.Select(async w =>
        {
            try
            {
                var folder = await graph.GetAsync<GraphFolder>($"me/mailFolders/{w.Name}?$select=id", ct);
                return (folder.Id, w.Kind);
            }
            catch (MailServiceException ex) when (ex.StatusCode == 404)
            {
                return (Id: (string?)null, w.Kind); // e.g. no Archive folder yet
            }
        });
        var found = await Task.WhenAll(lookups);
        return found.Where(f => f.Id is not null).ToDictionary(f => f.Id!, f => f.Kind);
    }

    private async Task<MailFolder> ToFolderAsync(GraphFolder folder, Dictionary<string, WellKnownFolder> kinds, CancellationToken ct)
    {
        IReadOnlyList<MailFolder> children = [];
        if (folder.ChildFolderCount > 0)
        {
            var raw = await GetAllAsync<GraphFolder>(
                $"me/mailFolders/{Uri.EscapeDataString(folder.Id)}/childFolders?$top=100&$select={FolderFields}", ct);
            children = (await Task.WhenAll(raw.Select(c => ToFolderAsync(c, kinds, ct))))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        return new MailFolder(
            folder.Id,
            folder.DisplayName ?? "(unnamed)",
            kinds.GetValueOrDefault(folder.Id, WellKnownFolder.None),
            folder.UnreadItemCount,
            folder.TotalItemCount,
            children);
    }

    public async Task<MailPage> GetMessagesAsync(string folderId, int pageSize, string? pageToken, CancellationToken ct = default)
    {
        var url = pageToken ??
            $"me/mailFolders/{Uri.EscapeDataString(folderId)}/messages?$top={pageSize}&$select={SummaryFields}&$orderby=receivedDateTime desc";
        return ToPage(await graph.GetAsync<GraphList<GraphMessage>>(url, ct));
    }

    public async Task<MailPage> SearchAsync(string query, int pageSize, string? pageToken, CancellationToken ct = default)
    {
        if (pageToken is null && string.IsNullOrWhiteSpace(query)) return MailPage.Empty;
        // $search takes a quoted KQL string; quotes inside it would end it early.
        var url = pageToken ??
            $"me/messages?$search={Uri.EscapeDataString("\"" + query.Replace("\"", " ").Trim() + "\"")}&$top={pageSize}&$select={SummaryFields}";
        var page = ToPage(await graph.GetAsync<GraphList<GraphMessage>>(url, ct));
        // Search results come back by relevance; show them newest first like every other list.
        return page with { Items = page.Items.OrderByDescending(m => m.Received).ToList() };
    }

    public async Task<MailDetail> GetMessageAsync(string messageId, CancellationToken ct = default)
    {
        var m = await graph.GetAsync<GraphMessage>(
            $"me/messages/{Uri.EscapeDataString(messageId)}?$select={SummaryFields},toRecipients,ccRecipients,body",
            ct, PreferHtml);
        return new MailDetail(
            ToSummary(m),
            ToAddresses(m.ToRecipients),
            ToAddresses(m.CcRecipients),
            new MailBody(m.Body?.Content ?? "", !string.Equals(m.Body?.ContentType, "text", StringComparison.OrdinalIgnoreCase)));
    }

    public Task SetReadAsync(string messageId, bool isRead, CancellationToken ct = default) =>
        graph.SendAsync(HttpMethod.Patch, MessagePath(messageId), new { isRead }, ct);

    public Task SetFlaggedAsync(string messageId, bool isFlagged, CancellationToken ct = default) =>
        graph.SendAsync(HttpMethod.Patch, MessagePath(messageId),
            new { flag = new { flagStatus = isFlagged ? "flagged" : "notFlagged" } }, ct);

    public async Task<string> MoveAsync(string messageId, string destinationFolderId, CancellationToken ct = default)
    {
        var moved = await graph.SendAsync<GraphMessage>(HttpMethod.Post, MessagePath(messageId) + "/move",
            new { destinationId = destinationFolderId }, ct);
        return moved.Id;
    }

    public Task DeleteAsync(string messageId, CancellationToken ct = default) =>
        MoveAsync(messageId, "deleteditems", ct);

    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default) =>
        graph.SendAsync(HttpMethod.Post, "me/sendMail", new
        {
            message = new
            {
                subject = mail.Subject,
                body = new { contentType = mail.IsHtml ? "HTML" : "Text", content = mail.Body },
                toRecipients = ToRecipients(mail.To),
                ccRecipients = ToRecipients(mail.Cc),
                bccRecipients = ToRecipients(mail.Bcc),
            },
            saveToSentItems = true,
        }, ct);

    public async Task RespondAsync(string messageId, ResponseKind kind, OutgoingMail mail, CancellationToken ct = default)
    {
        var action = kind switch
        {
            ResponseKind.Reply => "createReply",
            ResponseKind.ReplyAll => "createReplyAll",
            ResponseKind.Forward => "createForward",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        // Graph builds the draft with the right subject, recipients and quoted original; we add our text.
        var draft = await graph.SendAsync<GraphMessage>(HttpMethod.Post, $"{MessagePath(messageId)}/{action}", new { }, ct, PreferHtml);

        var newText = mail.IsHtml ? mail.Body : HtmlText.FromPlainText(mail.Body);
        var quoted = draft.Body?.Content;
        if (string.Equals(draft.Body?.ContentType, "text", StringComparison.OrdinalIgnoreCase) && quoted is not null)
            quoted = HtmlText.FromPlainText(quoted);

        try
        {
            await graph.SendAsync(HttpMethod.Patch, MessagePath(draft.Id), new
            {
                body = new { contentType = "HTML", content = HtmlText.PrependToBody(quoted, newText) },
                toRecipients = Merge(draft.ToRecipients, mail.To),
                ccRecipients = Merge(draft.CcRecipients, mail.Cc),
                bccRecipients = Merge(draft.BccRecipients, mail.Bcc),
            }, ct);
            await graph.SendAsync(HttpMethod.Post, MessagePath(draft.Id) + "/send", null, ct);
        }
        catch
        {
            // Don't leave a half-finished draft behind; each retry would otherwise add another.
            await TryDeleteDraftAsync(draft.Id);
            throw;
        }
    }

    private async Task TryDeleteDraftAsync(string draftId)
    {
        try
        {
            await graph.SendAsync(HttpMethod.Delete, MessagePath(draftId), null, CancellationToken.None);
        }
        catch (Exception ex) when (ex is MailServiceException or HttpRequestException)
        {
            // Best effort: the original error is the one worth reporting.
        }
    }

    private static string MessagePath(string messageId) => $"me/messages/{Uri.EscapeDataString(messageId)}";

    private async Task<List<T>> GetAllAsync<T>(string url, CancellationToken ct)
    {
        var all = new List<T>();
        for (string? next = url; next is not null;)
        {
            var page = await graph.GetAsync<GraphList<T>>(next, ct);
            all.AddRange(page.Value);
            next = page.NextLink;
        }
        return all;
    }

    private MailPage ToPage(GraphList<GraphMessage> list) =>
        new(list.Value.Select(ToSummary).ToList(), list.NextLink);

    private MailSummary ToSummary(GraphMessage m) => new(
        Account.Id,
        m.Id,
        m.ParentFolderId,
        string.IsNullOrWhiteSpace(m.Subject) ? "(no subject)" : m.Subject,
        ToAddress(m.From),
        m.ReceivedDateTime ?? DateTimeOffset.MinValue,
        m.BodyPreview ?? "",
        m.IsRead,
        string.Equals(m.Flag?.FlagStatus, "flagged", StringComparison.OrdinalIgnoreCase),
        m.HasAttachments);

    private static MailAddress? ToAddress(GraphRecipient? r) =>
        r?.EmailAddress?.Address is { } address ? new MailAddress(r.EmailAddress.Name ?? address, address) : null;

    private static List<MailAddress> ToAddresses(List<GraphRecipient>? rs) =>
        rs?.Select(ToAddress).OfType<MailAddress>().ToList() ?? [];

    private static object[] ToRecipients(IEnumerable<MailAddress> addresses) =>
        addresses.Select(a => (object)new { emailAddress = new { name = a.Name, address = a.Address } }).ToArray();

    private static object[] Merge(List<GraphRecipient>? existing, IEnumerable<MailAddress> added) =>
        ToRecipients(ToAddresses(existing).Concat(added)
            .DistinctBy(a => a.Address, StringComparer.OrdinalIgnoreCase));
}
