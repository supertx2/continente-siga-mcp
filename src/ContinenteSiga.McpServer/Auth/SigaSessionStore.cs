using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContinenteSiga.McpServer.Client.Models;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Auth;

public sealed record SigaSessionStatus(
    string Mode,
    bool IsAuthenticated,
    bool IsPersonalAccount,
    bool IsExpired,
    bool IsExpiringSoon,
    DateTimeOffset? ExpiresAtUtc,
    double? RemainingHours,
    bool HasInstallationId,
    string? SessionFilePath);

public interface ISigaSessionStore
{
    Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);

    Task<SigaSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken = default);

    Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default);

    Task<string> RegisterEphemeralInstallationIdAsync(CancellationToken cancellationToken = default);

    Task<SigaSessionStatus> SavePersonalSessionAsync(string installationId, SigaTokenInfo token, CancellationToken cancellationToken = default);
}

public sealed class SigaSessionStore : ISigaSessionStore, IDisposable
{
    public const string AuthHttpClientName = "SigaAuth";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SigaOptions _options;
    private readonly ILogger<SigaSessionStore> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private SigaSessionFile? _cachedSession;
    private string? _cachedSessionContentHash;

    public SigaSessionStore(
        IHttpClientFactory httpClientFactory,
        IOptions<SigaOptions> options,
        ILogger<SigaSessionStore> logger,
        TimeProvider? timeProvider = null)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        // Explicit token override (e.g. SIGA_ACCESS_TOKEN for personal account token injection)
        if (!string.IsNullOrWhiteSpace(_options.AccessToken))
        {
            return _options.AccessToken.Trim();
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var previousToken = _cachedSession?.Token?.AccessToken;
            await ReloadSessionIfFileChangedAsync(cancellationToken);

            var currentToken = _cachedSession?.Token?.AccessToken;
            if (!forceRefresh && !string.IsNullOrWhiteSpace(currentToken) && !IsTokenExpiredOrExpiringSoon(currentToken, _cachedSession?.Token?.ExpireIn))
            {
                return currentToken;
            }

            // If a refresh was requested (e.g. after 401 or expiry), reload from disk in case a fresh token was written
            var (reloaded, reloadedHash) = await LoadSessionFileAsync(cancellationToken);
            if (reloaded is not null)
            {
                _cachedSession = reloaded;
                _cachedSessionContentHash = reloadedHash;
                var reloadedToken = reloaded.Token?.AccessToken;
                if (!string.IsNullOrWhiteSpace(reloadedToken)
                    && !string.Equals(reloadedToken, previousToken, StringComparison.Ordinal)
                    && !IsTokenExpiredOrExpiringSoon(reloadedToken, reloaded.Token?.ExpireIn))
                {
                    _logger.LogInformation("Loaded updated Continente Siga session token from disk.");
                    return reloadedToken;
                }
            }

            // Never downgrade a personal Cartão Continente account session to an anonymous session
            if (IsPersonalAccountSession(_cachedSession))
            {
                throw new InvalidOperationException(
                    "Continente Siga personal account session token has expired or was rejected (401). " +
                    "Run 'npx -y continente-siga-mcp login', open /login, or re-authenticate in your MCP client. " +
                    "Refusing to fall back to anonymous login to protect your synced account session.");
            }

            // Ensure we have an installation_id (either from options, session file, or fresh /api/install)
            var installationId = !string.IsNullOrWhiteSpace(_options.InstallationId)
                ? _options.InstallationId.Trim()
                : _cachedSession?.InstallationId;

            if (string.IsNullOrWhiteSpace(installationId))
            {
                _logger.LogInformation("No Continente Siga installation_id found; registering a new anonymous device installation.");
                installationId = await RegisterInstallationAsync(cancellationToken);
            }

            _logger.LogInformation("Refreshing Continente Siga anonymous session token.");
            var loginResponse = await LoginAnonymousAsync(installationId, cancellationToken);
            if (string.IsNullOrWhiteSpace(loginResponse.Token?.AccessToken))
            {
                throw new InvalidOperationException("Continente Siga /api/login/anon succeeded but did not return an access_token.");
            }

            _cachedSession = new SigaSessionFile
            {
                InstallationId = installationId,
                PhpSessId = _cachedSession?.PhpSessId,
                AccountAuthenticated = false,
                Token = loginResponse.Token
            };

            _cachedSessionContentHash = await SaveSessionFileAsync(_cachedSession, cancellationToken);
            return loginResponse.Token.AccessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<SigaSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_options.AccessToken))
        {
            var envToken = _options.AccessToken.Trim();
            return BuildStatus("env_override", envToken, null, TryReadJwtIsAnonymous(envToken) != true, hasInstallId: !string.IsNullOrWhiteSpace(_options.InstallationId));
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            try
            {
                await ReloadSessionIfFileChangedAsync(cancellationToken);
            }
            catch (InvalidOperationException)
            {
                return new SigaSessionStatus(
                    Mode: "corrupted",
                    IsAuthenticated: false,
                    IsPersonalAccount: false,
                    IsExpired: true,
                    IsExpiringSoon: true,
                    ExpiresAtUtc: null,
                    RemainingHours: null,
                    HasInstallationId: false,
                    SessionFilePath: _options.SessionFilePath);
            }

            if (_cachedSession?.Token?.AccessToken is not { Length: > 0 } token)
            {
                return new SigaSessionStatus(
                    Mode: "unconfigured",
                    IsAuthenticated: false,
                    IsPersonalAccount: false,
                    IsExpired: true,
                    IsExpiringSoon: true,
                    ExpiresAtUtc: null,
                    RemainingHours: null,
                    HasInstallationId: !string.IsNullOrWhiteSpace(_cachedSession?.InstallationId) || !string.IsNullOrWhiteSpace(_options.InstallationId),
                    SessionFilePath: _options.SessionFilePath);
            }

            var isPersonal = IsPersonalAccountSession(_cachedSession);
            return BuildStatus(
                isPersonal ? "personal_account" : "anonymous",
                token,
                _cachedSession.Token.ExpireIn,
                isPersonal,
                hasInstallId: !string.IsNullOrWhiteSpace(_cachedSession.InstallationId));
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            try
            {
                await ReloadSessionIfFileChangedAsync(cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // Allow re-login to repair a corrupted session file
            }

            var installationId = !string.IsNullOrWhiteSpace(_options.InstallationId)
                ? _options.InstallationId.Trim()
                : _cachedSession?.InstallationId;

            if (!string.IsNullOrWhiteSpace(installationId))
            {
                return installationId;
            }

            _logger.LogInformation("Registering a new Continente Siga device installation_id for account login.");
            return await RegisterInstallationAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task<string> RegisterEphemeralInstallationIdAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Registering an isolated Continente Siga device installation_id for per-user OAuth login.");
        return RegisterInstallationAsync(cancellationToken);
    }

    public async Task<SigaSessionStatus> SavePersonalSessionAsync(
        string installationId,
        SigaTokenInfo token,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installationId);
        if (string.IsNullOrWhiteSpace(token.AccessToken))
        {
            throw new ArgumentException("Access token is required.", nameof(token));
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            _cachedSession = new SigaSessionFile
            {
                InstallationId = installationId.Trim(),
                PhpSessId = _cachedSession?.PhpSessId,
                AccountAuthenticated = true,
                Token = new SigaTokenInfo
                {
                    Scheme = string.IsNullOrWhiteSpace(token.Scheme) ? "Bearer" : token.Scheme.Trim(),
                    AccessToken = token.AccessToken.Trim(),
                    ExpireIn = token.ExpireIn ?? TryReadJwtExpiryUtc(token.AccessToken.Trim())?.ToUnixTimeSeconds(),
                    RefreshToken = token.RefreshToken
                }
            };

            _cachedSessionContentHash = await SaveSessionFileAsync(_cachedSession, cancellationToken);

            _logger.LogInformation("Saved updated personal Cartão Continente session.");
            return BuildStatus("personal_account", _cachedSession.Token.AccessToken!, _cachedSession.Token.ExpireIn, true, hasInstallId: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    private SigaSessionStatus BuildStatus(
        string mode,
        string accessToken,
        long? expireIn,
        bool isPersonal,
        bool hasInstallId)
    {
        var now = _timeProvider.GetUtcNow();
        var expiry = TryReadJwtExpiryUtc(accessToken)
                     ?? (expireIn is > 1_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(expireIn.Value) : null);

        var isExpired = expiry.HasValue && expiry.Value <= now;
        var isExpiringSoon = IsTokenExpiredOrExpiringSoon(accessToken, expireIn);
        var remainingHours = expiry.HasValue ? Math.Round((expiry.Value - now).TotalHours, 1) : (double?)null;

        return new SigaSessionStatus(
            Mode: mode,
            IsAuthenticated: !isExpired,
            IsPersonalAccount: isPersonal,
            IsExpired: isExpired,
            IsExpiringSoon: isExpiringSoon,
            ExpiresAtUtc: expiry,
            RemainingHours: remainingHours,
            HasInstallationId: hasInstallId,
            SessionFilePath: _options.SessionFilePath);
    }

    internal bool IsTokenExpiredOrExpiringSoon(string accessToken, long? expireIn)
    {
        var now = _timeProvider.GetUtcNow();
        var buffer = TimeSpan.FromMinutes(Math.Max(0, _options.TokenRefreshBufferMinutes));

        // 1. Prefer the JWT's own `exp` claim when present
        var jwtExp = TryReadJwtExpiryUtc(accessToken);
        if (jwtExp.HasValue)
        {
            return jwtExp.Value <= now.Add(buffer);
        }

        // 2. Fallback to `expire_in` when it looks like a Unix timestamp (> year 2001)
        if (expireIn is > 1_000_000_000)
        {
            var expiry = DateTimeOffset.FromUnixTimeSeconds(expireIn.Value);
            return expiry <= now.Add(buffer);
        }

        // Cannot determine expiry; assume valid unless caller forces refresh after a 401
        return false;
    }

    internal static DateTimeOffset? TryReadJwtExpiryUtc(string token)
    {
        using var doc = TryParseJwtPayload(token);
        if (doc is not null && doc.RootElement.TryGetProperty("exp", out var expProp) && expProp.TryGetInt64(out var expUnix))
        {
            return DateTimeOffset.FromUnixTimeSeconds(expUnix);
        }

        return null;
    }

    internal static bool IsPersonalAccountSession(SigaSessionFile? session)
    {
        if (session is null) return false;
        if (session.AccountAuthenticated == true) return true;

        var accessToken = session.Token?.AccessToken;
        if (string.IsNullOrWhiteSpace(accessToken)) return false;

        return TryReadJwtIsAnonymous(accessToken) == false;
    }

    internal static bool? TryReadJwtIsAnonymous(string token)
    {
        using var doc = TryParseJwtPayload(token);
        if (doc is null
            || !doc.RootElement.TryGetProperty("data", out var dataProp)
            || dataProp.ValueKind != JsonValueKind.Object
            || !dataProp.TryGetProperty("isAnonymous", out var anonProp))
        {
            return null;
        }

        return anonProp.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when anonProp.TryGetInt64(out var n) => n != 0,
            JsonValueKind.String => anonProp.GetString() is { } s &&
                                    (s.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                                     s.Equals("true", StringComparison.OrdinalIgnoreCase)),
            _ => null
        };
    }

    private static JsonDocument? TryParseJwtPayload(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            var mod = payload.Length % 4;
            if (mod == 2) payload += "==";
            else if (mod == 3) payload += "=";

            var bytes = Convert.FromBase64String(payload);
            return JsonDocument.Parse(bytes);
        }
        catch
        {
            return null;
        }
    }

    private async Task ReloadSessionIfFileChangedAsync(CancellationToken cancellationToken)
    {
        var path = _options.SessionFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            if (_cachedSessionContentHash is not null)
            {
                _cachedSession = null;
                _cachedSessionContentHash = null;
            }
            return;
        }

        var (loaded, hash) = await LoadSessionFileAsync(cancellationToken);
        if (_cachedSession is null || !string.Equals(hash, _cachedSessionContentHash, StringComparison.Ordinal))
        {
            _cachedSession = loaded;
            _cachedSessionContentHash = hash;
        }
    }

    private async Task<string> RegisterInstallationAsync(CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(AuthHttpClientName);
        var deviceId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

        var request = new SigaInstallRequest
        {
            Version = _options.AppVersion,
            Platform = "Android",
            DeviceId = deviceId
        };

        using var response = await client.PostAsJsonAsync("/api/install", request, JsonOptions, cancellationToken);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<SigaInstallResponse>(JsonOptions, cancellationToken);
        if (string.IsNullOrWhiteSpace(payload?.InstallationId))
        {
            throw new InvalidOperationException("Continente Siga /api/install did not return an installation_id.");
        }

        return payload.InstallationId;
    }

    private async Task<SigaAnonLoginResponse> LoginAnonymousAsync(string installationId, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(AuthHttpClientName);
        var request = new SigaAnonLoginRequest
        {
            InstallationId = installationId
        };

        using var response = await client.PostAsJsonAsync("/api/login/anon", request, JsonOptions, cancellationToken);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<SigaAnonLoginResponse>(JsonOptions, cancellationToken);
        return payload ?? throw new InvalidOperationException("Empty response from Continente Siga /api/login/anon.");
    }

    private async Task<(SigaSessionFile? Session, string? Hash)> LoadSessionFileAsync(CancellationToken cancellationToken)
    {
        var path = _options.SessionFilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return (null, null);
        }

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return (null, null);
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (_cachedSession is not null && string.Equals(hash, _cachedSessionContentHash, StringComparison.Ordinal))
        {
            return (_cachedSession, hash);
        }

        try
        {
            var session = JsonSerializer.Deserialize<SigaSessionFile>(bytes, JsonOptions);
            return (session, hash);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Session file at {Path} contains invalid JSON. Refusing to overwrite it with an anonymous session.", path);
            throw new InvalidOperationException(
                "Continente Siga session file contains invalid JSON. Fix or remove the file, or run 'npx -y continente-siga-mcp login' to sign in again.",
                ex);
        }
    }

    private async Task<string?> SaveSessionFileAsync(SigaSessionFile session, CancellationToken cancellationToken)
    {
        var path = _options.SessionFilePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var json = JsonSerializer.Serialize(session, JsonOptions);
        await PrivateFileHelper.WriteAllTextPrivateAsync(path, json, cancellationToken);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    public void Dispose()
    {
        _lock.Dispose();
    }
}
