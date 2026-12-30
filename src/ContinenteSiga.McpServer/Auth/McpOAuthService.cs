using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Auth;

public sealed record OAuthClientRegistrationRequest(
    string? ClientName,
    List<string>? RedirectUris,
    List<string>? GrantTypes,
    List<string>? ResponseTypes,
    string? TokenEndpointAuthMethod);

public sealed record OAuthRegisteredClient(
    [property: JsonPropertyName("client_id")] string ClientId,
    [property: JsonPropertyName("client_name")] string ClientName,
    [property: JsonPropertyName("redirect_uris")] List<string> RedirectUris,
    [property: JsonPropertyName("grant_types")] List<string> GrantTypes,
    [property: JsonPropertyName("response_types")] List<string> ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string TokenEndpointAuthMethod,
    [property: JsonPropertyName("client_id_issued_at")] long ClientIdIssuedAt);

public sealed record OAuthAuthorizeTransaction(
    string TransactionId,
    string ClientId,
    string ClientName,
    string RedirectUri,
    string? State,
    string CodeChallenge,
    string Scope,
    string? Resource,
    string LoginUrl,
    DateTimeOffset ExpiresAtUtc);

public sealed record OAuthTokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] long ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("scope")] string Scope);

public sealed record OAuthValidationResult(bool IsValid, string? SigaAccessToken, string? Error);

public interface IMcpOAuthService
{
    OAuthRegisteredClient RegisterClient(OAuthClientRegistrationRequest request);

    OAuthAuthorizeTransaction BeginAuthorize(
        string clientId,
        string redirectUri,
        string responseType,
        string codeChallenge,
        string codeChallengeMethod,
        string? state,
        string? scope,
        string? resource,
        string? expectedResource = null);

    OAuthAuthorizeTransaction? GetTransaction(string transactionId);

    string ApproveTransactionWithSigaToken(string transactionId, string sigaAccessToken, DateTimeOffset? sigaExpiresAtUtc);

    OAuthTokenResponse ExchangeAuthorizationCode(
        string code,
        string redirectUri,
        string clientId,
        string codeVerifier);

    OAuthTokenResponse ExchangeRefreshToken(string refreshToken, string? clientId);

    OAuthValidationResult ValidateAccessToken(string accessToken);
}

public sealed partial class McpOAuthService : IMcpOAuthService
{
    private const int MaxClients = 500;
    private const int MaxTransactions = 1000;
    private const int MaxAuthCodes = 1000;
    private const int MaxClientNameLength = 100;

    private static readonly TimeSpan TransactionTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan AuthCodeTtl = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> BlockedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "javascript", "data", "vbscript", "file", "blob", "ftp", "ftps", "about", "intent", "tel", "mailto", "ws", "wss"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly ILogger<McpOAuthService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly string? _stateFilePath;
    private readonly object _persistLock = new();

    private readonly ConcurrentDictionary<string, OAuthRegisteredClient> _clients = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, OAuthAuthorizeTransaction> _transactions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingAuthorizationCode> _authCodes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PersistedOAuthSession> _accessTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PersistedOAuthSession> _refreshTokens = new(StringComparer.Ordinal);

    public McpOAuthService(
        ISigaPkceLoginService _,
        IOptions<SigaOptions> options,
        ILogger<McpOAuthService> logger,
        TimeProvider? timeProvider = null)
    {
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _stateFilePath = DeriveOAuthStatePath(options.Value.SessionFilePath);
        LoadPersistedState();
    }

    public OAuthRegisteredClient RegisterClient(OAuthClientRegistrationRequest request)
    {
        PruneExpired();

        var redirects = request.RedirectUris?
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(20)
            .ToList() ?? [];

        if (redirects.Count == 0)
        {
            throw new ArgumentException("At least one redirect_uri is required.");
        }

        foreach (var uri in redirects)
        {
            if (!IsAllowedRedirectUri(uri))
            {
                throw new ArgumentException($"Unsupported redirect_uri '{uri}'.");
            }
        }

        if (_clients.Count >= MaxClients)
        {
            // Evict the oldest registered client without active sessions to prevent unbounded growth
            var activeClientIds = _accessTokens.Values.Select(s => s.ClientId).ToHashSet(StringComparer.Ordinal);
            var oldest = _clients.Values
                .Where(c => !activeClientIds.Contains(c.ClientId))
                .OrderBy(c => c.ClientIdIssuedAt)
                .FirstOrDefault();

            if (oldest is not null)
            {
                _clients.TryRemove(oldest.ClientId, out _);
            }
            else
            {
                throw new InvalidOperationException("Maximum registered OAuth client capacity reached.");
            }
        }

        var client = new OAuthRegisteredClient(
            ClientId: $"siga_mcp_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}",
            ClientName: SanitizeClientName(request.ClientName),
            RedirectUris: redirects,
            GrantTypes: request.GrantTypes is { Count: > 0 } ? request.GrantTypes : ["authorization_code", "refresh_token"],
            ResponseTypes: request.ResponseTypes is { Count: > 0 } ? request.ResponseTypes : ["code"],
            TokenEndpointAuthMethod: "none",
            ClientIdIssuedAt: _timeProvider.GetUtcNow().ToUnixTimeSeconds());

        _clients[client.ClientId] = client;
        SavePersistedState();
        return client;
    }

    public OAuthAuthorizeTransaction BeginAuthorize(
        string clientId,
        string redirectUri,
        string responseType,
        string codeChallenge,
        string codeChallengeMethod,
        string? state,
        string? scope,
        string? resource,
        string? expectedResource = null)
    {
        PruneExpired();

        if (_transactions.Count >= MaxTransactions)
        {
            throw new InvalidOperationException("Too many pending authorization requests. Please try again shortly.");
        }

        if (!string.Equals(responseType, "code", StringComparison.Ordinal))
        {
            throw new ArgumentException("Only response_type=code is supported.");
        }

        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentException("client_id is required.");
        }

        var trimmedClientId = clientId.Trim();
        var trimmedRedirect = redirectUri?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedRedirect) || !IsAllowedRedirectUri(trimmedRedirect))
        {
            throw new ArgumentException("A valid redirect_uri is required.");
        }

        if (string.IsNullOrWhiteSpace(codeChallenge) || !string.Equals(codeChallengeMethod, "S256", StringComparison.Ordinal))
        {
            throw new ArgumentException("PKCE code_challenge with code_challenge_method=S256 is required.");
        }

        if (!string.IsNullOrWhiteSpace(resource) && !string.IsNullOrWhiteSpace(expectedResource)
            && !MatchesExpectedResource(resource.Trim(), expectedResource.Trim()))
        {
            throw new ArgumentException("Requested resource does not match this MCP server.");
        }

        string clientName;
        if (_clients.TryGetValue(trimmedClientId, out var registered))
        {
            clientName = registered.ClientName;
            if (!MatchesRegisteredRedirectUri(registered.RedirectUris, trimmedRedirect))
            {
                throw new ArgumentException("redirect_uri does not match registered client redirect_uris.");
            }
        }
        else if (IsLoopbackRedirectUri(trimmedRedirect))
        {
            // Allow unregistered loopback clients for local dev workflows only;
            // remote HTTPS or custom schemes MUST register via /oauth/register first to prevent phishing redirects.
            clientName = SanitizeClientName(trimmedClientId);
        }
        else
        {
            throw new ArgumentException("Unknown client_id. Clients with non-loopback redirect_uri must register via /oauth/register first.");
        }

        var loginUrl = $"https://login.continente.pt/user-register?clientId={SigaPkceLoginService.ContinenteClientId}";
        var txnId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var txn = new OAuthAuthorizeTransaction(
            TransactionId: txnId,
            ClientId: trimmedClientId,
            ClientName: clientName,
            RedirectUri: trimmedRedirect,
            State: state,
            CodeChallenge: codeChallenge.Trim(),
            Scope: string.IsNullOrWhiteSpace(scope) ? "siga" : scope.Trim(),
            Resource: resource?.Trim(),
            LoginUrl: loginUrl,
            ExpiresAtUtc: _timeProvider.GetUtcNow().Add(TransactionTtl));

        _transactions[txnId] = txn;
        return txn;
    }

    public OAuthAuthorizeTransaction? GetTransaction(string transactionId)
    {
        PruneExpired();
        if (string.IsNullOrWhiteSpace(transactionId)) return null;
        return _transactions.TryGetValue(transactionId.Trim(), out var txn) && txn.ExpiresAtUtc > _timeProvider.GetUtcNow()
            ? txn
            : null;
    }

    public string ApproveTransactionWithSigaToken(string transactionId, string sigaAccessToken, DateTimeOffset? sigaExpiresAtUtc)
    {
        PruneExpired();

        if (_authCodes.Count >= MaxAuthCodes)
        {
            throw new InvalidOperationException("Too many pending authorization codes. Please try again shortly.");
        }

        if (string.IsNullOrWhiteSpace(transactionId) || !_transactions.TryRemove(transactionId.Trim(), out var txn))
        {
            throw new InvalidOperationException("OAuth authorization request not found or expired. Please restart authentication from your MCP client.");
        }

        if (txn.ExpiresAtUtc <= _timeProvider.GetUtcNow())
        {
            throw new InvalidOperationException("OAuth authorization request expired. Please restart authentication from your MCP client.");
        }

        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expiry = sigaExpiresAtUtc
                     ?? SigaSessionStore.TryReadJwtExpiryUtc(sigaAccessToken)
                     ?? _timeProvider.GetUtcNow().AddDays(13);

        _authCodes[code] = new PendingAuthorizationCode(
            Code: code,
            ClientId: txn.ClientId,
            RedirectUri: txn.RedirectUri,
            CodeChallenge: txn.CodeChallenge,
            Scope: txn.Scope,
            SigaAccessToken: sigaAccessToken.Trim(),
            SigaExpiresAtUtc: expiry,
            ExpiresAtUtc: _timeProvider.GetUtcNow().Add(AuthCodeTtl));

        var separator = txn.RedirectUri.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var redirect = $"{txn.RedirectUri}{separator}code={Uri.EscapeDataString(code)}";
        if (!string.IsNullOrEmpty(txn.State))
        {
            redirect += $"&state={Uri.EscapeDataString(txn.State)}";
        }

        return redirect;
    }

    public OAuthTokenResponse ExchangeAuthorizationCode(
        string code,
        string redirectUri,
        string clientId,
        string codeVerifier)
    {
        PruneExpired();

        if (string.IsNullOrWhiteSpace(code) || !_authCodes.TryRemove(code.Trim(), out var pending))
        {
            throw new ArgumentException("Invalid or expired authorization code.");
        }

        var now = _timeProvider.GetUtcNow();
        if (pending.ExpiresAtUtc <= now)
        {
            throw new ArgumentException("Authorization code has expired.");
        }

        if (string.IsNullOrWhiteSpace(clientId) || !string.Equals(pending.ClientId, clientId.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("client_id is required and must match the authorization request.");
        }

        if (string.IsNullOrWhiteSpace(redirectUri) || !string.Equals(pending.RedirectUri, redirectUri.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("redirect_uri is required and must match the authorization request.");
        }

        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            throw new ArgumentException("code_verifier is required.");
        }

        var computedChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier.Trim())));
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(computedChallenge),
                Encoding.ASCII.GetBytes(pending.CodeChallenge)))
        {
            throw new ArgumentException("PKCE code_verifier verification failed.");
        }

        return MintTokenPair(pending.ClientId, pending.Scope, pending.SigaAccessToken, pending.SigaExpiresAtUtc);
    }

    public OAuthTokenResponse ExchangeRefreshToken(string refreshToken, string? clientId)
    {
        PruneExpired();

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new ArgumentException("Invalid or expired refresh_token.");
        }

        // Atomic TryRemove prevents concurrent rotation races on the same refresh_token
        if (!_refreshTokens.TryRemove(refreshToken.Trim(), out var session))
        {
            throw new ArgumentException("Invalid or expired refresh_token.");
        }

        if (string.IsNullOrWhiteSpace(clientId) || !string.Equals(session.ClientId, clientId.Trim(), StringComparison.Ordinal))
        {
            // Restore if a wrong client guessed/mis-sent client_id? No — fail closed; client must re-auth if stolen.
            _accessTokens.TryRemove(session.AccessToken, out _);
            SavePersistedState();
            throw new ArgumentException("client_id is required and must match the refresh_token.");
        }

        var now = _timeProvider.GetUtcNow();
        if (session.ExpiresAtUtc <= now)
        {
            _accessTokens.TryRemove(session.AccessToken, out _);
            SavePersistedState();
            throw new ArgumentException("Underlying Continente Siga session has expired; please re-authenticate.");
        }

        // Rotate MCP access token while preserving the valid Continente Siga session
        _accessTokens.TryRemove(session.AccessToken, out _);
        return MintTokenPair(session.ClientId, session.Scope, session.SigaAccessToken, session.ExpiresAtUtc);
    }

    public OAuthValidationResult ValidateAccessToken(string accessToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new OAuthValidationResult(false, null, "Missing access token.");
        }

        if (!_accessTokens.TryGetValue(accessToken.Trim(), out var session))
        {
            return new OAuthValidationResult(false, null, "Unknown access token.");
        }

        if (session.ExpiresAtUtc <= _timeProvider.GetUtcNow())
        {
            _accessTokens.TryRemove(session.AccessToken, out _);
            _refreshTokens.TryRemove(session.RefreshToken, out _);
            SavePersistedState();
            return new OAuthValidationResult(false, null, "Session expired; please re-authenticate.");
        }

        return new OAuthValidationResult(true, session.SigaAccessToken, null);
    }

    private OAuthTokenResponse MintTokenPair(string clientId, string scope, string sigaAccessToken, DateTimeOffset expiresAtUtc)
    {
        var now = _timeProvider.GetUtcNow();
        var expiresIn = Math.Max(60, (long)(expiresAtUtc - now).TotalSeconds);

        var mcpAccessToken = $"smcp_{Base64UrlEncode(RandomNumberGenerator.GetBytes(32))}";
        var mcpRefreshToken = $"smrf_{Base64UrlEncode(RandomNumberGenerator.GetBytes(32))}";

        var session = new PersistedOAuthSession
        {
            AccessToken = mcpAccessToken,
            RefreshToken = mcpRefreshToken,
            ClientId = clientId,
            Scope = scope,
            SigaAccessToken = sigaAccessToken,
            ExpiresAtUtc = expiresAtUtc
        };

        _accessTokens[mcpAccessToken] = session;
        _refreshTokens[mcpRefreshToken] = session;
        SavePersistedState();

        return new OAuthTokenResponse(
            AccessToken: mcpAccessToken,
            TokenType: "Bearer",
            ExpiresIn: expiresIn,
            RefreshToken: mcpRefreshToken,
            Scope: scope);
    }

    private void PruneExpired()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var (k, v) in _transactions)
        {
            if (v.ExpiresAtUtc <= now) _transactions.TryRemove(k, out _);
        }

        foreach (var (k, v) in _authCodes)
        {
            if (v.ExpiresAtUtc <= now) _authCodes.TryRemove(k, out _);
        }
    }

    private void LoadPersistedState()
    {
        if (string.IsNullOrWhiteSpace(_stateFilePath) || !File.Exists(_stateFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_stateFilePath, Encoding.UTF8);
            var state = JsonSerializer.Deserialize<PersistedOAuthState>(json, JsonOptions);
            if (state is null) return;

            foreach (var c in state.Clients)
            {
                _clients[c.ClientId] = c;
            }

            var now = _timeProvider.GetUtcNow();
            foreach (var s in state.Sessions)
            {
                if (s.ExpiresAtUtc > now)
                {
                    _accessTokens[s.AccessToken] = s;
                    _refreshTokens[s.RefreshToken] = s;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load persisted OAuth state from {Path}; starting fresh.", _stateFilePath);
        }
    }

    private void SavePersistedState()
    {
        if (string.IsNullOrWhiteSpace(_stateFilePath))
        {
            return;
        }

        lock (_persistLock)
        {
            try
            {
                var now = _timeProvider.GetUtcNow();
                var payload = new PersistedOAuthState
                {
                    Clients = _clients.Values.ToList(),
                    Sessions = _accessTokens.Values.Where(s => s.ExpiresAtUtc > now).ToList()
                };

                var json = JsonSerializer.Serialize(payload, JsonOptions);
                PrivateFileHelper.WriteAllTextPrivate(_stateFilePath, json);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to persist OAuth state to {Path}.", _stateFilePath);
            }
        }
    }

    private static string? DeriveOAuthStatePath(string? sessionFilePath)
    {
        if (string.IsNullOrWhiteSpace(sessionFilePath)) return null;
        var full = Path.GetFullPath(sessionFilePath);
        var dir = Path.GetDirectoryName(full);
        return string.IsNullOrEmpty(dir) ? "oauth-state.json" : Path.Combine(dir, "oauth-state.json");
    }

    private static string SanitizeClientName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "MCP Client";
        var cleaned = new string(raw.Trim().Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (string.IsNullOrEmpty(cleaned)) return "MCP Client";
        return cleaned.Length > MaxClientNameLength ? cleaned[..MaxClientNameLength] : cleaned;
    }

    internal static bool IsAllowedRedirectUri(string uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText) || uriText.Length > 2048) return false;
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri)) return false;

        // OAuth 2.1 §2.3 forbids fragments in redirect URIs; also disallow embedded userinfo
        if (!string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo)) return false;

        var scheme = uri.Scheme.ToLowerInvariant();
        if (BlockedSchemes.Contains(scheme) || !ValidSchemeRegex().IsMatch(scheme)) return false;

        if (scheme == "http")
        {
            return uri.IsLoopback;
        }

        if (scheme == "https")
        {
            return !string.IsNullOrWhiteSpace(uri.Host);
        }

        // Valid RFC 3986 private-use native app scheme (e.g. vscode://, cursor://, antigravity://, claude://)
        return true;
    }

    private static bool IsLoopbackRedirectUri(string uriText)
        => Uri.TryCreate(uriText, UriKind.Absolute, out var uri)
           && string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
           && uri.IsLoopback
           && string.IsNullOrEmpty(uri.Fragment)
           && string.IsNullOrEmpty(uri.UserInfo);

    private static bool MatchesExpectedResource(string requested, string expected)
    {
        var reqNorm = requested.TrimEnd('/');
        var expNorm = expected.TrimEnd('/');
        if (string.Equals(reqNorm, expNorm, StringComparison.OrdinalIgnoreCase)) return true;

        // Also accept base origin when expected is {origin}/mcp
        if (expNorm.EndsWith("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            var origin = expNorm[..^"/mcp".Length];
            if (string.Equals(reqNorm, origin, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static bool MatchesRegisteredRedirectUri(List<string> registered, string candidate)
    {
        if (registered.Any(r => string.Equals(r, candidate, StringComparison.Ordinal))) return true;

        // Per RFC 8252 §7.3, loopback redirect URIs may vary port number
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var candUri) || !candUri.IsLoopback)
        {
            return false;
        }

        return registered.Any(r =>
            Uri.TryCreate(r, UriKind.Absolute, out var regUri)
            && regUri.IsLoopback
            && string.Equals(regUri.Scheme, candUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(regUri.Host, candUri.Host, StringComparison.OrdinalIgnoreCase)
            && string.Equals(regUri.AbsolutePath, candUri.AbsolutePath, StringComparison.Ordinal));
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^[a-z][a-z0-9+.-]{1,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidSchemeRegex();

    private sealed record PendingAuthorizationCode(
        string Code,
        string ClientId,
        string RedirectUri,
        string CodeChallenge,
        string Scope,
        string SigaAccessToken,
        DateTimeOffset SigaExpiresAtUtc,
        DateTimeOffset ExpiresAtUtc);

    private sealed class PersistedOAuthState
    {
        public List<OAuthRegisteredClient> Clients { get; set; } = [];
        public List<PersistedOAuthSession> Sessions { get; set; } = [];
    }

    private sealed class PersistedOAuthSession
    {
        public string AccessToken { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
        public string ClientId { get; set; } = string.Empty;
        public string Scope { get; set; } = "siga";
        public string SigaAccessToken { get; set; } = string.Empty;
        public DateTimeOffset ExpiresAtUtc { get; set; }
    }
}
