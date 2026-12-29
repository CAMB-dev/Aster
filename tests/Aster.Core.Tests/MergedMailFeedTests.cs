using Aster.Core;

namespace Aster.Core.Tests;

public class MergedMailFeedTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static MailAccount Account(string id) => new(id, MailProviderKind.Outlook, $"{id}@example.com", id);

    private static MailSummary Mail(string account, string id, int minutes) =>
        new(account, id, null, id, null, T0.AddMinutes(minutes), "", false, false, false);

    /// <summary>A paged source over fixed pages; counts fetches.</summary>
    private sealed class PagedSource(params MailSummary[][] pages)
    {
        public int Fetches { get; private set; }

        public Task<MailPage> Fetch(string? token, CancellationToken ct)
        {
            Fetches++;
            var index = token is null ? 0 : int.Parse(token);
            var next = index + 1 < pages.Length ? (index + 1).ToString() : null;
            return Task.FromResult(new MailPage(pages[index], next));
        }
    }

    private static List<string> Ids(IEnumerable<MailSummary> items) => items.Select(i => i.Id).ToList();

    [Fact]
    public async Task Interleaves_accounts_newest_first_across_page_boundaries()
    {
        var a = new PagedSource([Mail("a", "a5", 50), Mail("a", "a4", 40)], [Mail("a", "a1", 10)]);
        var b = new PagedSource([Mail("b", "b3", 30)], [Mail("b", "b2", 20)], [Mail("b", "b0", 0)]);
        var feed = new MergedMailFeed([(Account("a"), a.Fetch), (Account("b"), b.Fetch)]);

        var all = new List<MailSummary>();
        while (feed.HasMore) all.AddRange(await feed.NextAsync(2, TestContext.Current.CancellationToken));

        Assert.Equal(["a5", "a4", "b3", "b2", "a1", "b0"], Ids(all));
    }

    [Fact]
    public async Task Returns_requested_count_and_only_fetches_what_it_needs()
    {
        var a = new PagedSource([Mail("a", "a3", 30), Mail("a", "a2", 20)], [Mail("a", "a1", 10)]);
        var feed = new MergedMailFeed([(Account("a"), a.Fetch)]);

        var first = await feed.NextAsync(2, TestContext.Current.CancellationToken);

        Assert.Equal(["a3", "a2"], Ids(first));
        Assert.Equal(1, a.Fetches);
        Assert.True(feed.HasMore);
    }

    [Fact]
    public async Task Skips_empty_pages()
    {
        var a = new PagedSource([], [], [Mail("a", "a1", 10)]);
        var feed = new MergedMailFeed([(Account("a"), a.Fetch)]);

        var items = await feed.NextAsync(5, TestContext.Current.CancellationToken);

        Assert.Equal(["a1"], Ids(items));
        Assert.False(feed.HasMore);
    }

    [Fact]
    public async Task A_failing_account_is_reported_and_the_rest_still_load()
    {
        var good = new PagedSource([Mail("good", "g1", 10)]);
        var feed = new MergedMailFeed([
            (Account("bad"), (_, _) => Task.FromException<MailPage>(new MailServiceException("boom"))),
            (Account("good"), good.Fetch),
        ]);

        var items = await feed.NextAsync(5, TestContext.Current.CancellationToken);

        Assert.Equal(["g1"], Ids(items));
        var failure = Assert.Single(feed.Failures);
        Assert.Equal("bad", failure.Account.Id);
        Assert.False(feed.HasMore);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed_as_a_failure()
    {
        var feed = new MergedMailFeed([
            (Account("a"), (_, ct) => Task.FromCanceled<MailPage>(new CancellationToken(true))),
        ]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => feed.NextAsync(1, TestContext.Current.CancellationToken));
        Assert.Empty(feed.Failures);
    }

    [Fact]
    public async Task No_accounts_means_nothing_to_load()
    {
        var feed = new MergedMailFeed([]);

        Assert.False(feed.HasMore);
        Assert.Empty(await feed.NextAsync(5, TestContext.Current.CancellationToken));
    }
}
