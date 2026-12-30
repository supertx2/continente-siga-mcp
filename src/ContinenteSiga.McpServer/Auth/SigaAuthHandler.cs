using System.Net;
using System.Net.Http.Headers;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Auth;

/// <summary>
/// Attaches required Continente Siga app headers and Bearer JWT, and retries once after refreshing the session on 401.
/// </summary>
public sealed class SigaAuthHandler : DelegatingHandler
{
    private readonly ISigaSessionStore _sessionStore;
    private readonly ISigaRequestContext _requestContext;
    private readonly SigaOptions _options;
    private readonly ILogger<SigaAuthHandler> _logger;

    public SigaAuthHandler(
        ISigaSessionStore sessionStore,
        IOptions<SigaOptions> options,
        ILogger<SigaAuthHandler> logger,
        ISigaRequestContext? requestContext = null)
    {
        _sessionStore = sessionStore;
        _requestContext = requestContext ?? new SigaRequestContext();
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ApplyCommonHeaders(request);

        var scopedToken = _requestContext.AccessToken;
        var token = !string.IsNullOrWhiteSpace(scopedToken)
            ? scopedToken
            : await _sessionStore.GetAccessTokenAsync(forceRefresh: false, cancellationToken);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        // Per-user OAuth tokens must not silently fall back to the server's default session store.
        if (!string.IsNullOrWhiteSpace(scopedToken))
        {
            _logger.LogWarning("Continente Siga returned 401 for per-user OAuth session on {Method} {Path}.",
                request.Method, request.RequestUri?.AbsolutePath);
            return response;
        }

        _logger.LogWarning("Continente Siga returned 401 for {Method} {Path}; refreshing session and retrying once.",
            request.Method, request.RequestUri?.AbsolutePath);

        response.Dispose();

        var refreshedToken = await _sessionStore.GetAccessTokenAsync(forceRefresh: true, cancellationToken);
        using var retryRequest = await CloneRequestAsync(request, cancellationToken);
        ApplyCommonHeaders(retryRequest);
        retryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshedToken);

        return await base.SendAsync(retryRequest, cancellationToken);
    }

    private void ApplyCommonHeaders(HttpRequestMessage request)
    {
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        SetHeader(request, "X-APP-OS", _options.AppOs);
        SetHeader(request, "X-APP-VERSION", _options.AppVersion);
        SetHeader(request, "X-APP-ID", _options.AppId);
        SetHeader(request, "X-APP-LOCATION", _options.AppLocation);
    }

    private static void SetHeader(HttpRequestMessage request, string name, string value)
    {
        request.Headers.Remove(name);
        request.Headers.TryAddWithoutValidation(name, value);
    }

    private static async Task<HttpRequestMessage> CloneRequestAsync(HttpRequestMessage original, CancellationToken cancellationToken)
    {
        var clone = new HttpRequestMessage(original.Method, original.RequestUri)
        {
            Version = original.Version,
            VersionPolicy = original.VersionPolicy
        };

        foreach (var header in original.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (original.Content is not null)
        {
            var bytes = await original.Content.ReadAsByteArrayAsync(cancellationToken);
            var content = new ByteArrayContent(bytes);
            foreach (var header in original.Content.Headers)
            {
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            clone.Content = content;
        }

        return clone;
    }
}
