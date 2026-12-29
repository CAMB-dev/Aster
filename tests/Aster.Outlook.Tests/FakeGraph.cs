using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Aster.Outlook.Tests;

/// <summary>Records requests and answers them from queued or routed responses.</summary>
internal sealed class FakeGraph : HttpMessageHandler
{
    public sealed record Call(HttpMethod Method, string Url, string? Body, string? Prefer, string? Auth)
    {
        public JsonNode? Json => Body is null ? null : JsonNode.Parse(Body);
    }

    private readonly List<(Func<HttpRequestMessage, bool> Match, Queue<HttpResponseMessage> Responses)> _routes = [];

    public List<Call> Calls { get; } = [];

    public FakeGraph On(HttpMethod method, string urlContains, params HttpResponseMessage[] responses)
    {
        _routes.Add((r => r.Method == method && Uri.UnescapeDataString(r.RequestUri!.ToString()).Contains(urlContains),
            new Queue<HttpResponseMessage>(responses)));
        return this;
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        request.Headers.TryGetValues("Prefer", out var prefer);
        Calls.Add(new Call(request.Method, Uri.UnescapeDataString(request.RequestUri!.ToString()), body,
            prefer?.FirstOrDefault(), request.Headers.Authorization?.ToString()));

        foreach (var (match, responses) in _routes)
            if (match(request) && responses.Count > 0)
                return responses.Count == 1 ? await CloneAsync(responses.Peek(), ct) : responses.Dequeue();
        return Json("""{"error":{"code":"NotFound","message":"No fake route"}}""", HttpStatusCode.NotFound);
    }

    // The last queued response repeats; clone so content can be read more than once.
    private static async Task<HttpResponseMessage> CloneAsync(HttpResponseMessage r, CancellationToken ct)
    {
        var copy = new HttpResponseMessage(r.StatusCode);
        if (r.Content is StringContent sc)
            copy.Content = new StringContent(await sc.ReadAsStringAsync(ct), Encoding.UTF8, "application/json");
        foreach (var h in r.Headers) copy.Headers.TryAddWithoutValidation(h.Key, h.Value);
        return copy;
    }
}
