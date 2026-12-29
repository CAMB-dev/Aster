namespace Aster.Core;

/// <summary>
/// Merges several paged, newest-first message streams (one per account) into one newest-first stream.
/// An item is only returned once every other live stream has shown its next item, so order stays
/// correct across page boundaries. A stream that fails is dropped and reported in <see cref="Failures"/>;
/// the others keep going.
/// </summary>
public sealed class MergedMailFeed
{
    public delegate Task<MailPage> PageFetcher(string? pageToken, CancellationToken ct);

    private sealed class Source(MailAccount account, PageFetcher fetch)
    {
        public MailAccount Account { get; } = account;
        public PageFetcher Fetch { get; } = fetch;
        public Queue<MailSummary> Buffer { get; } = new();
        public string? NextToken { get; set; }
        public bool Started { get; set; }
        public bool Failed { get; set; }
        public bool Exhausted => Started && NextToken is null;
        public bool NeedsFill => !Failed && Buffer.Count == 0 && !Exhausted;
    }

    private readonly List<Source> _sources;
    private readonly List<(MailAccount Account, Exception Error)> _failures = [];

    public MergedMailFeed(IEnumerable<(MailAccount Account, PageFetcher Fetch)> sources) =>
        _sources = sources.Select(s => new Source(s.Account, s.Fetch)).ToList();

    public IReadOnlyList<(MailAccount Account, Exception Error)> Failures => _failures;

    public bool HasMore => _sources.Any(s => !s.Failed && (s.Buffer.Count > 0 || !s.Exhausted));

    public async Task<IReadOnlyList<MailSummary>> NextAsync(int count, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var result = new List<MailSummary>(count);
        while (result.Count < count)
        {
            await Task.WhenAll(_sources.Where(s => s.NeedsFill).Select(s => FillAsync(s, ct)));
            var newest = _sources
                .Where(s => !s.Failed && s.Buffer.Count > 0)
                .MaxBy(s => s.Buffer.Peek().Received);
            if (newest is null) break;
            result.Add(newest.Buffer.Dequeue());
        }
        return result;
    }

    private async Task FillAsync(Source source, CancellationToken ct)
    {
        try
        {
            // Keep fetching through empty pages until there is something to show or nothing is left.
            while (source.NeedsFill)
            {
                var page = await source.Fetch(source.NextToken, ct);
                source.Started = true;
                source.NextToken = page.NextPageToken;
                foreach (var item in page.Items) source.Buffer.Enqueue(item);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            source.Failed = true;
            lock (_failures) _failures.Add((source.Account, ex));
        }
    }
}
