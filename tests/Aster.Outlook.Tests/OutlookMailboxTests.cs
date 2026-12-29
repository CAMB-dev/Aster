using System.Net;
using Aster.Core;
using static Aster.Outlook.Tests.FakeGraph;

namespace Aster.Outlook.Tests;

public class OutlookMailboxTests
{
    private static readonly MailAccount Me = new("acct-1", MailProviderKind.Outlook, "me@outlook.com", "me@outlook.com");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (OutlookMailbox Mailbox, FakeGraph Graph, List<TimeSpan> Delays) Create()
    {
        var fake = new FakeGraph();
        var delays = new List<TimeSpan>();
        var client = new GraphClient(new HttpClient(fake), _ => Task.FromResult("token-123"))
        {
            Delay = (d, _) => { delays.Add(d); return Task.CompletedTask; },
        };
        return (new OutlookMailbox(Me, client), fake, delays);
    }

    private const string TwoMessages = """
        {
          "value": [
            { "id": "m1", "parentFolderId": "f-inbox", "subject": "Hello", "receivedDateTime": "2026-12-20T10:00:00Z",
              "from": { "emailAddress": { "name": "Ann", "address": "ann@example.com" } },
              "bodyPreview": "Hi there", "isRead": false, "flag": { "flagStatus": "flagged" }, "hasAttachments": true },
            { "id": "m2", "subject": "", "receivedDateTime": "2026-12-19T10:00:00Z", "isRead": true, "hasAttachments": false }
          ],
          "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages?$skip=25"
        }
        """;

    [Fact]
    public async Task Lists_messages_newest_first_with_bearer_token_and_maps_fields()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "mailFolders/inbox/messages", Json(TwoMessages));

        var page = await mailbox.GetMessagesAsync(mailbox.InboxFolderId, 25, null, Ct);

        var call = Assert.Single(graph.Calls);
        Assert.Contains("$orderby=receivedDateTime desc", call.Url);
        Assert.Contains("$top=25", call.Url);
        Assert.Equal("Bearer token-123", call.Auth);

        Assert.Equal(2, page.Items.Count);
        var first = page.Items[0];
        Assert.Equal(("acct-1", "m1", "Hello", "Ann <ann@example.com>"), (first.AccountId, first.Id, first.Subject, first.From!.ToString()));
        Assert.True(first.IsFlagged);
        Assert.True(first.HasAttachments);
        Assert.False(first.IsRead);
        Assert.Equal("(no subject)", page.Items[1].Subject);
        Assert.Null(page.Items[1].From);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages?$skip=25", page.NextPageToken);
    }

    [Fact]
    public async Task Next_page_token_is_followed_as_is()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "$skip=25", Json("""{ "value": [] }"""));

        var page = await mailbox.GetMessagesAsync("inbox", 25, "https://graph.microsoft.com/v1.0/me/mailFolders/inbox/messages?$skip=25", Ct);

        Assert.Empty(page.Items);
        Assert.Null(page.NextPageToken);
        Assert.Contains("$skip=25", Assert.Single(graph.Calls).Url);
    }

    [Fact]
    public async Task Never_sends_the_token_to_a_non_graph_url()
    {
        var (mailbox, graph, _) = Create();

        await Assert.ThrowsAsync<MailServiceException>(() =>
            mailbox.GetMessagesAsync("inbox", 25, "https://evil.example.com/steal", Ct));
        Assert.Empty(graph.Calls);
    }

    [Fact]
    public async Task Search_quotes_the_query_strips_inner_quotes_and_sorts_newest_first()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "me/messages?$search=", Json("""
            { "value": [
                { "id": "old", "receivedDateTime": "2026-01-01T00:00:00Z", "isRead": true, "hasAttachments": false },
                { "id": "new", "receivedDateTime": "2026-06-01T00:00:00Z", "isRead": true, "hasAttachments": false } ] }
            """));

        var page = await mailbox.SearchAsync("say \"hi\"", 25, null, Ct);

        Assert.Contains("$search=\"say  hi\"", Assert.Single(graph.Calls).Url);
        Assert.Equal(["new", "old"], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Blank_search_does_not_call_graph()
    {
        var (mailbox, graph, _) = Create();
        Assert.Empty((await mailbox.SearchAsync("  ", 25, null, Ct)).Items);
        Assert.Empty(graph.Calls);
    }

    [Fact]
    public async Task Get_message_asks_for_html_and_maps_recipients()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "me/messages/m1?", Json("""
            { "id": "m1", "subject": "Hi", "receivedDateTime": "2026-12-20T10:00:00Z", "isRead": true, "hasAttachments": false,
              "toRecipients": [ { "emailAddress": { "name": "Me", "address": "me@outlook.com" } } ],
              "ccRecipients": [ { "emailAddress": { "address": "bob@example.com" } } ],
              "body": { "contentType": "html", "content": "<p>Hi</p>" } }
            """));

        var detail = await mailbox.GetMessageAsync("m1", Ct);

        Assert.Equal("outlook.body-content-type=\"html\"", graph.Calls[0].Prefer);
        Assert.Equal("me@outlook.com", Assert.Single(detail.To).Address);
        Assert.Equal("bob@example.com", Assert.Single(detail.Cc).Address);
        Assert.Equal(new MailBody("<p>Hi</p>", true), detail.Body);
    }

    [Fact]
    public async Task Flag_read_move_and_delete_send_the_right_requests()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Patch, "me/messages/m1", Json("{}"))
             .On(HttpMethod.Post, "me/messages/m1/move", Json("""{ "id": "m1-moved", "isRead": true, "hasAttachments": false }"""));

        await mailbox.SetReadAsync("m1", true, Ct);
        await mailbox.SetFlaggedAsync("m1", false, Ct);
        var newId = await mailbox.MoveAsync("m1", "folder-9", Ct);
        await mailbox.DeleteAsync("m1", Ct);

        Assert.Equal("m1-moved", newId);
        Assert.True((bool)graph.Calls[0].Json!["isRead"]!);
        Assert.Equal("notFlagged", (string)graph.Calls[1].Json!["flag"]!["flagStatus"]!);
        Assert.Equal("folder-9", (string)graph.Calls[2].Json!["destinationId"]!);
        Assert.Equal("deleteditems", (string)graph.Calls[3].Json!["destinationId"]!);
    }

    [Fact]
    public async Task Send_posts_message_with_recipients_and_saves_to_sent()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Post, "me/sendMail", Status(HttpStatusCode.Accepted));

        await mailbox.SendAsync(new OutgoingMail([new("Ann", "ann@example.com")], [], [new("", "hidden@example.com")], "Subj", "Body"), Ct);

        var json = Assert.Single(graph.Calls).Json!;
        Assert.Equal("Subj", (string)json["message"]!["subject"]!);
        Assert.Equal("Text", (string)json["message"]!["body"]!["contentType"]!);
        Assert.Equal("ann@example.com", (string)json["message"]!["toRecipients"]![0]!["emailAddress"]!["address"]!);
        Assert.Equal("hidden@example.com", (string)json["message"]!["bccRecipients"]![0]!["emailAddress"]!["address"]!);
        Assert.True((bool)json["saveToSentItems"]!);
    }

    [Fact]
    public async Task Reply_creates_draft_puts_text_above_quote_merges_recipients_and_sends()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Post, "me/messages/m1/createReplyAll", Json("""
                { "id": "draft-1", "isRead": true, "hasAttachments": false,
                  "toRecipients": [ { "emailAddress": { "name": "Ann", "address": "ann@example.com" } } ],
                  "body": { "contentType": "html", "content": "<html><body class=\"x\"><blockquote>old</blockquote></body></html>" } }
                """))
             .On(HttpMethod.Patch, "me/messages/draft-1", Json("{}"))
             .On(HttpMethod.Post, "me/messages/draft-1/send", Status(HttpStatusCode.Accepted));

        await mailbox.RespondAsync("m1", ResponseKind.ReplyAll,
            new OutgoingMail([new("ANN", "ANN@example.com"), new("Cy", "cy@example.com")], [], [], "", "Thanks!\nSee <you>"), Ct);

        Assert.Equal(["createReplyAll", "draft-1", "draft-1/send"],
            graph.Calls.Select(c => c.Url.Split("me/messages/")[1].Replace("m1/", "")));
        var patch = graph.Calls[1].Json!;
        Assert.Equal(
            "<html><body class=\"x\"><div>Thanks!<br>See &lt;you&gt;</div><blockquote>old</blockquote></body></html>",
            (string)patch["body"]!["content"]!);
        Assert.Equal(["ann@example.com", "cy@example.com"],
            patch["toRecipients"]!.AsArray().Select(r => (string)r!["emailAddress"]!["address"]!));
    }

    [Fact]
    public async Task Retries_throttled_requests_honouring_retry_after()
    {
        var (mailbox, graph, delays) = Create();
        var throttled = Status(HttpStatusCode.TooManyRequests);
        throttled.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
        graph.On(HttpMethod.Patch, "me/messages/m1", throttled, Json("{}"));

        await mailbox.SetReadAsync("m1", true, Ct);

        Assert.Equal(2, graph.Calls.Count);
        Assert.Equal([TimeSpan.FromSeconds(3)], delays);
    }

    [Fact]
    public async Task Sending_is_not_retried_after_a_gateway_timeout_so_mail_is_never_sent_twice()
    {
        var (mailbox, graph, delays) = Create();
        graph.On(HttpMethod.Post, "me/sendMail", Status(HttpStatusCode.GatewayTimeout), Status(HttpStatusCode.Accepted));

        var ex = await Assert.ThrowsAsync<MailServiceException>(() =>
            mailbox.SendAsync(new OutgoingMail([new("", "ann@example.com")], [], [], "s", "b"), Ct));

        Assert.Equal(504, ex.StatusCode);
        Assert.Single(graph.Calls);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Throttled_sends_are_retried_because_graph_did_not_process_them()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Post, "me/sendMail", Status(HttpStatusCode.TooManyRequests), Status(HttpStatusCode.Accepted));

        await mailbox.SendAsync(new OutgoingMail([new("", "ann@example.com")], [], [], "s", "b"), Ct);

        Assert.Equal(2, graph.Calls.Count);
    }

    [Fact]
    public async Task Reads_are_retried_after_a_gateway_timeout()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "mailFolders/inbox/messages", Status(HttpStatusCode.GatewayTimeout), Json(TwoMessages));

        var page = await mailbox.GetMessagesAsync("inbox", 25, null, Ct);

        Assert.Equal(2, page.Items.Count);
        Assert.Equal(2, graph.Calls.Count);
    }

    [Theory]
    [InlineData("GET", HttpStatusCode.ServiceUnavailable, true)]
    [InlineData("PATCH", HttpStatusCode.GatewayTimeout, true)]
    [InlineData("POST", HttpStatusCode.TooManyRequests, true)]
    [InlineData("POST", HttpStatusCode.ServiceUnavailable, false)]
    [InlineData("POST", HttpStatusCode.GatewayTimeout, false)]
    [InlineData("DELETE", HttpStatusCode.GatewayTimeout, false)]
    [InlineData("GET", HttpStatusCode.InternalServerError, false)]
    public void Only_requests_that_are_safe_to_repeat_are_retried(string method, HttpStatusCode status, bool expected) =>
        Assert.Equal(expected, GraphClient.ShouldRetry(new HttpMethod(method), status));

    [Fact]
    public async Task A_reply_that_fails_to_send_deletes_its_draft()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Post, "me/messages/m1/createReply", Json("""
                { "id": "draft-1", "isRead": true, "hasAttachments": false, "body": { "contentType": "html", "content": "<p>old</p>" } }
                """))
             .On(HttpMethod.Patch, "me/messages/draft-1", Json("{}"))
             .On(HttpMethod.Post, "me/messages/draft-1/send",
                 Json("""{"error":{"code":"ErrorSendAsDenied","message":"Not allowed."}}""", HttpStatusCode.Forbidden))
             .On(HttpMethod.Delete, "me/messages/draft-1", Status(HttpStatusCode.NoContent));

        var ex = await Assert.ThrowsAsync<MailServiceException>(() =>
            mailbox.RespondAsync("m1", ResponseKind.Reply, new OutgoingMail([], [], [], "", "hi"), Ct));

        Assert.Equal("Not allowed.", ex.Message);
        var last = graph.Calls[^1];
        Assert.Equal(HttpMethod.Delete, last.Method);
        Assert.EndsWith("me/messages/draft-1", last.Url);
    }

    [Fact]
    public async Task A_failed_draft_cleanup_does_not_hide_the_original_error()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Post, "me/messages/m1/createForward", Json("""{ "id": "draft-1", "isRead": true, "hasAttachments": false }"""))
             .On(HttpMethod.Patch, "me/messages/draft-1",
                 Json("""{"error":{"code":"ErrorInvalidRecipients","message":"Bad recipient."}}""", HttpStatusCode.BadRequest));
        // No route for DELETE: the fake answers 404, which cleanup must swallow.

        var ex = await Assert.ThrowsAsync<MailServiceException>(() =>
            mailbox.RespondAsync("m1", ResponseKind.Forward, new OutgoingMail([new("", "x@example.com")], [], [], "", "fyi"), Ct));

        Assert.Equal("Bad recipient.", ex.Message);
    }

    [Fact]
    public async Task Graph_errors_become_mail_service_exceptions_with_the_message()
    {
        var (mailbox, graph, delays) = Create();
        graph.On(HttpMethod.Patch, "me/messages/m1",
            Json("""{"error":{"code":"ErrorItemNotFound","message":"The item was not found."}}""", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<MailServiceException>(() => mailbox.SetReadAsync("m1", true, Ct));

        Assert.Equal("The item was not found.", ex.Message);
        Assert.Equal(404, ex.StatusCode);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Folders_tag_well_known_kinds_load_children_and_sort_well_known_first()
    {
        var (mailbox, graph, _) = Create();
        graph.On(HttpMethod.Get, "me/mailFolders/inbox?", Json("""{ "id": "F-IN" }"""))
             .On(HttpMethod.Get, "me/mailFolders/sentitems?", Json("""{ "id": "F-SENT" }"""))
             .On(HttpMethod.Get, "me/mailFolders?$top", Json("""
                 { "value": [
                     { "id": "F-ZED", "displayName": "Zed", "childFolderCount": 1, "unreadItemCount": 0, "totalItemCount": 1 },
                     { "id": "F-SENT", "displayName": "Sent Items", "childFolderCount": 0, "unreadItemCount": 0, "totalItemCount": 9 },
                     { "id": "F-IN", "displayName": "Inbox", "childFolderCount": 0, "unreadItemCount": 3, "totalItemCount": 10 } ] }
                 """))
             .On(HttpMethod.Get, "me/mailFolders/F-ZED/childFolders", Json("""
                 { "value": [ { "id": "F-SUB", "displayName": "Sub", "childFolderCount": 0, "unreadItemCount": 1, "totalItemCount": 1 } ] }
                 """));
        // drafts/archive/junkemail/deleteditems fall through to the fake's 404: missing folders are fine.

        var folders = await mailbox.GetFoldersAsync(Ct);

        Assert.Equal(["Inbox", "Sent Items", "Zed"], folders.Select(f => f.Name));
        Assert.Equal(WellKnownFolder.Inbox, folders[0].Kind);
        Assert.Equal(3, folders[0].UnreadCount);
        Assert.Equal(WellKnownFolder.Sent, folders[1].Kind);
        Assert.Equal("Sub", Assert.Single(folders[2].Children).Name);
    }
}
