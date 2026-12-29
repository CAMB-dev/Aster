using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aster.Core;

namespace Aster.Outlook;

/// <summary>Minimal Microsoft Graph REST client: adds the bearer token, retries throttling, maps errors.</summary>
internal sealed class GraphClient(HttpClient http, Func<CancellationToken, Task<string>> getToken)
{
    public const string BaseUrl = "https://graph.microsoft.com/v1.0/";
    private const int MaxRetries = 2;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(10);

    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Test hook so retries don't really wait.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public async Task<T> GetAsync<T>(string pathOrUrl, CancellationToken ct, string? preferHeader = null)
    {
        using var response = await SendAsync(HttpMethod.Get, pathOrUrl, null, preferHeader, ct);
        return await ReadAsync<T>(response, ct);
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct, string? preferHeader = null)
    {
        using var response = await SendAsync(method, path, body, preferHeader, ct);
        return await ReadAsync<T>(response, ct);
    }

    public async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var response = await SendAsync(method, path, body, null, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathOrUrl, object? body, string? preferHeader, CancellationToken ct)
    {
        var uri = ResolveUri(pathOrUrl);
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await getToken(ct));
            if (preferHeader is not null) request.Headers.TryAddWithoutValidation("Prefer", preferHeader);
            if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);

            var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return response;

            if (attempt < MaxRetries && ShouldRetry(method, response.StatusCode))
            {
                var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                response.Dispose();
                await Delay(delay > MaxRetryDelay ? MaxRetryDelay : delay, ct);
                continue;
            }

            using (response) throw await ToExceptionAsync(response, ct);
        }
    }

    /// <summary>Relative paths go to Graph; absolute URLs (paging links) must also point at Graph,
    /// so the access token is never sent anywhere else.</summary>
    internal static Uri ResolveUri(string pathOrUrl)
    {
        if (Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var absolute) && absolute.Scheme != "file")
        {
            if (!absolute.AbsoluteUri.StartsWith(BaseUrl, StringComparison.OrdinalIgnoreCase))
                throw new MailServiceException($"Refusing to call a non-Graph URL: {absolute.Host}");
            return absolute;
        }
        return new Uri(new Uri(BaseUrl), pathOrUrl.TrimStart('/'));
    }

    /// <summary>
    /// 429 means Graph throttled the request without doing it, so any request can be retried.
    /// 503/504 may arrive after Graph already did the work: retrying a POST could send a mail twice,
    /// so those are only retried for requests that are safe to repeat.
    /// </summary>
    internal static bool ShouldRetry(HttpMethod method, HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests => true,
        HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
            method == HttpMethod.Get || method == HttpMethod.Patch,
        _ => false,
    };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(Json, ct)
        ?? throw new MailServiceException("Microsoft Graph returned an empty response.");

    private static async Task<MailServiceException> ToExceptionAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string? detail = null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync<GraphError>(Json, ct);
            detail = error?.Error?.Message;
        }
        // The error body isn't always Graph's JSON shape (proxies, gateways); fall back to the status line.
        catch (JsonException) { }
        catch (NotSupportedException) { }

        var status = (int)response.StatusCode;
        return new MailServiceException(
            string.IsNullOrWhiteSpace(detail) ? $"Outlook request failed ({status} {response.ReasonPhrase})." : detail,
            status);
    }
}
