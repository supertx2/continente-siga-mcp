using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContinenteSiga.McpServer.Client.Models;

namespace ContinenteSiga.McpServer.Auth;

public sealed record PkceStartResult(
    string StateId,
    string LoginUrl,
    string AuthorizeUrl,
    int ExpiresInSeconds);

public interface ISigaPkceLoginService
{
    PkceStartResult StartLogin();

    Task<SigaSessionStatus> CompleteLoginAsync(string stateId, string rawCodeInput, CancellationToken cancellationToken = default);

    Task<SigaSessionStatus> CompleteIframeLoginAsync(string authorizationCode, string codeVerifier, CancellationToken cancellationToken = default);

    Task<(string InstallationId, SigaTokenInfo Token)> ExchangeForUserSessionAsync(string stateId, string rawCodeInput, CancellationToken cancellationToken = default);

    Task<(string InstallationId, SigaTokenInfo Token)> ExchangeIframeForUserSessionAsync(string authorizationCode, string codeVerifier, CancellationToken cancellationToken = default);

    Task<SigaSessionStatus> ImportManualTokenAsync(string rawInput, CancellationToken cancellationToken = default);
}

public sealed class SigaPkceLoginService : ISigaPkceLoginService
{
    public const string ContinenteClientId = "moFVcYS3fnAkFDm7";
    private const int MaxPendingStates = 1000;
    private static readonly TimeSpan PendingStateTtl = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISigaSessionStore _sessionStore;
    private readonly ILogger<SigaPkceLoginService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, PendingPkceState> _pending = new(StringComparer.Ordinal);

    public SigaPkceLoginService(
        IHttpClientFactory httpClientFactory,
        ISigaSessionStore sessionStore,
        ILogger<SigaPkceLoginService> logger,
        TimeProvider? timeProvider = null)
    {
        _httpClientFactory = httpClientFactory;
        _sessionStore = sessionStore;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public PkceStartResult StartLogin()
    {
        PruneExpired();
        if (_pending.Count >= MaxPendingStates)
        {
            throw new InvalidOperationException("Too many pending login attempts. Please try again shortly.");
        }

        var stateId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var codeVerifier = GenerateCodeVerifier();
        var codeChallenge = ComputeCodeChallengeS256(codeVerifier);
        var expiresAt = _timeProvider.GetUtcNow().Add(PendingStateTtl);

        _pending[stateId] = new PendingPkceState(codeVerifier, expiresAt);

        var loginUrl = $"https://login.continente.pt/user-register?clientId={ContinenteClientId}";
        var authorizeUrl =
            $"https://login.continente.pt/api/credentials/authorize?clientId={ContinenteClientId}" +
            $"&codeChallenge={Uri.EscapeDataString(codeChallenge)}&codeChallengeMethod=S256";

        return new PkceStartResult(stateId, loginUrl, authorizeUrl, (int)PendingStateTtl.TotalSeconds);
    }

    public async Task<SigaSessionStatus> CompleteLoginAsync(string stateId, string rawCodeInput, CancellationToken cancellationToken = default)
    {
        var result = await CompleteLoginCoreAsync(stateId, rawCodeInput, persistToDefaultStore: true, cancellationToken);
        return result.Status;
    }

    public async Task<SigaSessionStatus> CompleteIframeLoginAsync(
        string authorizationCode,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        var result = await ExchangeAuthorizationWithContinenteAsync(
            authorizationCode,
            codeVerifier,
            persistToDefaultStore: true,
            cancellationToken);
        return result.Status;
    }

    public async Task<(string InstallationId, SigaTokenInfo Token)> ExchangeForUserSessionAsync(
        string stateId,
        string rawCodeInput,
        CancellationToken cancellationToken = default)
    {
        var result = await CompleteLoginCoreAsync(stateId, rawCodeInput, persistToDefaultStore: false, cancellationToken);
        return (result.InstallationId, result.Token);
    }

    public async Task<(string InstallationId, SigaTokenInfo Token)> ExchangeIframeForUserSessionAsync(
        string authorizationCode,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        var result = await ExchangeAuthorizationWithContinenteAsync(
            authorizationCode,
            codeVerifier,
            persistToDefaultStore: false,
            cancellationToken);
        return (result.InstallationId, result.Token);
    }

    private async Task<(string InstallationId, SigaTokenInfo Token, SigaSessionStatus Status)> CompleteLoginCoreAsync(
        string stateId,
        string rawCodeInput,
        bool persistToDefaultStore,
        CancellationToken cancellationToken)
    {
        PruneExpired();

        if (string.IsNullOrWhiteSpace(stateId) || !_pending.TryGetValue(stateId.Trim(), out var pending))
        {
            throw new InvalidOperationException("Login session not found or expired. Please start sign-in again.");
        }

        if (pending.ExpiresAtUtc <= _timeProvider.GetUtcNow())
        {
            _pending.TryRemove(stateId.Trim(), out _);
            throw new InvalidOperationException("Login session expired. Please start sign-in again.");
        }

        var authorizationCode = ExtractAuthorizationCode(rawCodeInput);
        var result = await ExchangeAuthorizationWithContinenteAsync(
            authorizationCode,
            pending.CodeVerifier,
            persistToDefaultStore,
            cancellationToken);

        _pending.TryRemove(stateId.Trim(), out _);
        return result;
    }

    private async Task<(string InstallationId, SigaTokenInfo Token, SigaSessionStatus Status)> ExchangeAuthorizationWithContinenteAsync(
        string rawAuthorizationCode,
        string codeVerifier,
        bool persistToDefaultStore,
        CancellationToken cancellationToken)
    {
        var authorizationCode = ExtractAuthorizationCode(rawAuthorizationCode);
        if (string.IsNullOrWhiteSpace(authorizationCode))
        {
            throw new ArgumentException("Missing authorization_code.");
        }

        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            throw new ArgumentException("Missing code_verifier.");
        }

        // Isolated per-user OAuth sessions must never share the server owner's installation_id
        var installationId = persistToDefaultStore
            ? await _sessionStore.GetOrCreateInstallationIdAsync(cancellationToken)
            : await _sessionStore.RegisterEphemeralInstallationIdAsync(cancellationToken);

        var client = _httpClientFactory.CreateClient(SigaSessionStore.AuthHttpClientName);

        // Fetch a fresh PHPSESSID cookie from /xlog/settings just as the Continente Siga app does before activation
        string? phpSessionCookie = null;
        try
        {
            using var settingsResp = await client.GetAsync("/xlog/settings", cancellationToken);
            if (settingsResp.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var sc in setCookies)
                {
                    var cookiePair = sc.Split(';', 2)[0].Trim();
                    if (cookiePair.StartsWith("PHPSESSID=", StringComparison.OrdinalIgnoreCase))
                    {
                        phpSessionCookie = cookiePair;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Optional /xlog/settings pre-call skipped before Continente activation.");
        }

        var payload = new SigaActivateContinenteRequest
        {
            AuthorizationCode = authorizationCode,
            CodeVerifier = codeVerifier.Trim(),
            InstallationId = installationId
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/activate/login/continente")
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };
        request.Headers.TryAddWithoutValidation("X-CORRELATION-ID", Guid.NewGuid().ToString());
        if (!string.IsNullOrEmpty(phpSessionCookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", phpSessionCookie);
        }

        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var statusCode = (int)response.StatusCode;
            if (statusCode >= 500)
            {
                throw new HttpRequestException(
                    $"Continente Siga login service returned an upstream error ({statusCode}). Please try again.",
                    null,
                    response.StatusCode);
            }

            var errBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var snippet = errBody.Length > 200 ? errBody[..200] + "..." : errBody;
            throw new HttpRequestException(
                $"Continente Siga rejected the authorization code ({statusCode}): {snippet}",
                null,
                response.StatusCode);
        }

        var activated = await response.Content.ReadFromJsonAsync<SigaActivateContinenteResponse>(JsonOptions, cancellationToken);
        if (string.IsNullOrWhiteSpace(activated?.Token?.AccessToken))
        {
            throw new InvalidOperationException("Continente Siga activation succeeded but did not return an access_token.");
        }

        var status = persistToDefaultStore
            ? await _sessionStore.SavePersonalSessionAsync(installationId, activated.Token, cancellationToken)
            : new SigaSessionStatus(
                Mode: "personal_account",
                IsAuthenticated: true,
                IsPersonalAccount: true,
                IsExpired: false,
                IsExpiringSoon: false,
                ExpiresAtUtc: SigaSessionStore.TryReadJwtExpiryUtc(activated.Token.AccessToken),
                RemainingHours: null,
                HasInstallationId: true,
                SessionFilePath: null);

        return (installationId, activated.Token, status);
    }

    public async Task<SigaSessionStatus> ImportManualTokenAsync(string rawInput, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            throw new ArgumentException("Please paste a Bearer JWT or session JSON.");
        }

        var trimmed = rawInput.Trim();
        SigaTokenInfo? tokenInfo = null;
        string? installationId = null;

        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;

                if (root.TryGetProperty("installation_id", out var instProp) && instProp.ValueKind == JsonValueKind.String)
                {
                    installationId = instProp.GetString();
                }

                if (root.TryGetProperty("token", out var tokenProp) && tokenProp.ValueKind == JsonValueKind.Object)
                {
                    tokenInfo = tokenProp.Deserialize<SigaTokenInfo>(JsonOptions);
                }
                else if (root.TryGetProperty("access_token", out var accessProp) && accessProp.ValueKind == JsonValueKind.String)
                {
                    tokenInfo = root.Deserialize<SigaTokenInfo>(JsonOptions);
                }
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid JSON format: {ex.Message}");
            }
        }
        else
        {
            if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed["Bearer ".Length..].Trim();
            }

            if (trimmed.Split('.').Length != 3)
            {
                throw new ArgumentException("Input does not look like a valid JWT (expected 3 dot-separated segments) or session JSON.");
            }

            tokenInfo = new SigaTokenInfo
            {
                Scheme = "Bearer",
                AccessToken = trimmed,
                ExpireIn = SigaSessionStore.TryReadJwtExpiryUtc(trimmed)?.ToUnixTimeSeconds()
            };
        }

        if (string.IsNullOrWhiteSpace(tokenInfo?.AccessToken))
        {
            throw new ArgumentException("Could not extract an access_token from the provided input.");
        }

        installationId ??= await _sessionStore.GetOrCreateInstallationIdAsync(cancellationToken);
        return await _sessionStore.SavePersonalSessionAsync(installationId, tokenInfo, cancellationToken);
    }

    public static string ExtractAuthorizationCode(string rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput)) return string.Empty;

        var trimmed = rawInput.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.TryGetProperty("authorizationCode", out var camel) && camel.ValueKind == JsonValueKind.String)
                {
                    return camel.GetString()?.Trim() ?? string.Empty;
                }
                if (doc.RootElement.TryGetProperty("authorization_code", out var snake) && snake.ValueKind == JsonValueKind.String)
                {
                    return snake.GetString()?.Trim() ?? string.Empty;
                }
            }
            catch (JsonException)
            {
                return string.Empty;
            }

            return string.Empty;
        }

        // Also handle pasting a URL containing ?code=... or ?authorizationCode=...
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Query))
        {
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && (kv[0].Equals("authorizationCode", StringComparison.OrdinalIgnoreCase)
                                       || kv[0].Equals("authorization_code", StringComparison.OrdinalIgnoreCase)
                                       || kv[0].Equals("code", StringComparison.OrdinalIgnoreCase)))
                {
                    return Uri.UnescapeDataString(kv[1]).Trim();
                }
            }
        }

        return trimmed.Trim('"');
    }

    internal static string GenerateCodeVerifier()
    {
        // 42 random bytes -> 56 Base64Url characters (matches Continente Siga app's 56-char PKCE verifier)
        var bytes = RandomNumberGenerator.GetBytes(42);
        return Base64UrlEncode(bytes);
    }

    internal static string ComputeCodeChallengeS256(string codeVerifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private void PruneExpired()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var (key, value) in _pending)
        {
            if (value.ExpiresAtUtc <= now)
            {
                _pending.TryRemove(key, out _);
            }
        }
    }

    private sealed record PendingPkceState(string CodeVerifier, DateTimeOffset ExpiresAtUtc);
}
