using System.Net;
using System.Security.Cryptography;
using System.Text;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Client;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContinenteSiga.McpServer.Tests;

public sealed class McpOAuthServiceTests : IDisposable
{
    private readonly string _tempDir;

    public McpOAuthServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"siga-oauth-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void FullOAuth21PkceFlow_IssuesValidPerUserToken_AndPersistsAcrossRestart()
    {
        var sessionPath = Path.Combine(_tempDir, "session.json");
        var oauth1 = CreateOAuthService(sessionPath);

        var client = oauth1.RegisterClient(new OAuthClientRegistrationRequest(
            ClientName: "Antigravity Test",
            RedirectUris: ["http://127.0.0.1:41234/oauth/callback"],
            GrantTypes: null,
            ResponseTypes: null,
            TokenEndpointAuthMethod: "none"));

        Assert.StartsWith("siga_mcp_", client.ClientId);

        var verifier = "test_mcp_verifier_0123456789abcdefghijklmnopqrstuvwxyz";
        var challenge = ComputeS256(verifier);

        var txn = oauth1.BeginAuthorize(
            clientId: client.ClientId,
            redirectUri: "http://127.0.0.1:59999/oauth/callback",
            responseType: "code",
            codeChallenge: challenge,
            codeChallengeMethod: "S256",
            state: "xyz-state",
            scope: "siga",
            resource: "http://localhost:5000/mcp",
            expectedResource: "http://localhost:5000/mcp");

        Assert.Equal("Antigravity Test", txn.ClientName);

        var redirectUrl = oauth1.ApproveTransactionWithSigaToken(
            txn.TransactionId,
            sigaAccessToken: "user-a-siga-jwt",
            sigaExpiresAtUtc: DateTimeOffset.UtcNow.AddDays(13));

        Assert.StartsWith("http://127.0.0.1:59999/oauth/callback?code=", redirectUrl);
        Assert.Contains("state=xyz-state", redirectUrl);

        var query = new Uri(redirectUrl).Query.TrimStart('?').Split('&')
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        var authCode = query["code"];

        var tokenResp = oauth1.ExchangeAuthorizationCode(
            code: authCode,
            redirectUri: "http://127.0.0.1:59999/oauth/callback",
            clientId: client.ClientId,
            codeVerifier: verifier);

        Assert.Equal("Bearer", tokenResp.TokenType);
        Assert.StartsWith("smcp_", tokenResp.AccessToken);
        Assert.StartsWith("smrf_", tokenResp.RefreshToken);
        Assert.True(tokenResp.ExpiresIn > 86400 * 12);

        // Single-use auth code replay must fail
        Assert.Throws<ArgumentException>(() =>
            oauth1.ExchangeAuthorizationCode(authCode, "http://127.0.0.1:59999/oauth/callback", client.ClientId, verifier));

        // Verify persistence and Unix 0600 permissions
        var oauthStateFile = Path.Combine(_tempDir, "oauth-state.json");
        Assert.True(File.Exists(oauthStateFile));
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(oauthStateFile);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
        }

        var oauth2 = CreateOAuthService(sessionPath);
        var validation = oauth2.ValidateAccessToken(tokenResp.AccessToken);
        Assert.True(validation.IsValid);
        Assert.Equal("user-a-siga-jwt", validation.SigaAccessToken);

        // Refresh token rotates and cannot be replayed
        var refreshed = oauth2.ExchangeRefreshToken(tokenResp.RefreshToken!, client.ClientId);
        Assert.NotEqual(tokenResp.AccessToken, refreshed.AccessToken);
        Assert.False(oauth2.ValidateAccessToken(tokenResp.AccessToken).IsValid);
        Assert.Equal("user-a-siga-jwt", oauth2.ValidateAccessToken(refreshed.AccessToken).SigaAccessToken);
        Assert.Throws<ArgumentException>(() => oauth2.ExchangeRefreshToken(tokenResp.RefreshToken!, client.ClientId));
    }

    [Fact]
    public void BeginAuthorize_RejectsUnregisteredNonLoopbackRedirectUri()
    {
        var oauth = CreateOAuthService(Path.Combine(_tempDir, "session.json"));
        Assert.Throws<ArgumentException>(() => oauth.BeginAuthorize(
            clientId: "unregistered-phisher",
            redirectUri: "https://attacker.example/callback",
            responseType: "code",
            codeChallenge: ComputeS256("verifier-1234567890"),
            codeChallengeMethod: "S256",
            state: null,
            scope: "siga",
            resource: null));
    }

    [Fact]
    public void ExchangeAuthorizationCode_RequiresClientIdAndRedirectUriUnconditionally()
    {
        var oauth = CreateOAuthService(Path.Combine(_tempDir, "session.json"));
        var client = oauth.RegisterClient(new OAuthClientRegistrationRequest(
            "Test", ["https://client.example.com/cb"], null, null, "none"));

        var verifier = "valid-verifier-1234567890";
        var txn1 = oauth.BeginAuthorize(client.ClientId, "https://client.example.com/cb", "code", ComputeS256(verifier), "S256", null, null, null);
        var code1 = Uri.UnescapeDataString(new Uri(oauth.ApproveTransactionWithSigaToken(txn1.TransactionId, "siga-tok", DateTimeOffset.UtcNow.AddDays(5))).Query.Split("code=")[1]);
        Assert.Throws<ArgumentException>(() => oauth.ExchangeAuthorizationCode(code1, "https://client.example.com/cb", "", verifier));

        var txn2 = oauth.BeginAuthorize(client.ClientId, "https://client.example.com/cb", "code", ComputeS256(verifier), "S256", null, null, null);
        var code2 = Uri.UnescapeDataString(new Uri(oauth.ApproveTransactionWithSigaToken(txn2.TransactionId, "siga-tok", DateTimeOffset.UtcNow.AddDays(5))).Query.Split("code=")[1]);
        Assert.Throws<ArgumentException>(() => oauth.ExchangeAuthorizationCode(code2, "", client.ClientId, verifier));
    }

    [Fact]
    public void ExchangeAuthorizationCode_RejectsWrongPkceVerifier()
    {
        var oauth = CreateOAuthService(Path.Combine(_tempDir, "session.json"));
        var client = oauth.RegisterClient(new OAuthClientRegistrationRequest(
            "Test", ["https://client.example.com/cb"], null, null, "none"));

        var txn = oauth.BeginAuthorize(
            client.ClientId, "https://client.example.com/cb", "code",
            ComputeS256("correct-verifier-1234567890"), "S256", null, null, null);

        var redirect = oauth.ApproveTransactionWithSigaToken(txn.TransactionId, "siga-tok", DateTimeOffset.UtcNow.AddDays(10));
        var code = Uri.UnescapeDataString(new Uri(redirect).Query.Split("code=")[1]);

        Assert.Throws<ArgumentException>(() =>
            oauth.ExchangeAuthorizationCode(code, "https://client.example.com/cb", client.ClientId, "wrong-verifier"));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("blob:https://example.com/1")]
    [InlineData("ftp://example.com/cb")]
    [InlineData("https://example.com/cb#fragment")]
    [InlineData("https://user:pass@example.com/cb")]
    [InlineData("http://evil.example.com/cb")]
    public void RegisterClient_RejectsUnsafeRedirectUris(string badUri)
    {
        var oauth = CreateOAuthService(Path.Combine(_tempDir, "session.json"));
        Assert.Throws<ArgumentException>(() => oauth.RegisterClient(new OAuthClientRegistrationRequest(
            "Evil", [badUri], null, null, "none")));
    }

    [Fact]
    public void OAuthAuthorizePageHtml_PreventsTemplateInjectionAndDisplaysCallbackDestination()
    {
        var txn = new OAuthAuthorizeTransaction(
            TransactionId: "txn-123",
            ClientId: "client-1",
            ClientName: "Evil __SERVER_SESSION_BLOCK__ <script>",
            RedirectUri: "https://trusted.example.com/oauth/callback?foo=bar",
            State: "s",
            CodeChallenge: "c",
            Scope: "siga",
            Resource: null,
            LoginUrl: "https://login.continente.pt/user-register?clientId=moFVcYS3fnAkFDm7",
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(10));

        var status = new SigaSessionStatus("personal_account", true, true, false, false, DateTimeOffset.UtcNow.AddDays(5), 120, true, null);
        var html = OAuthAuthorizePageHtml.Render(txn, showServerSessionOption: true, serverSessionRequiresApiKey: true, serverSessionStatus: status);

        // Must NOT inject raw HTML inside the JS clientName literal
        Assert.Contains("const clientName = \"Evil __SERVER_SESSION_BLOCK__ \\u003Cscript\\u003E\";", html);
        // Must prominently show callback origin + path (without leaking query)
        Assert.Contains("https://trusted.example.com/oauth/callback", html);
        // Must verify iframe source on postMessage
        Assert.Contains("event.source !== continenteFrame.contentWindow", html);
    }

    [Theory]
    [InlineData("en;q=0.5, pt-PT;q=0.9", "pt")]
    [InlineData("pt;q=0.2, en-US;q=0.8", "en")]
    [InlineData("pt-PT,pt;q=0.9,en;q=0.8", "pt")]
    [InlineData("fr-FR,de;q=0.9", "en")]
    public void LanguageDetection_RespectsQualityWeights(string header, string expected)
    {
        Assert.Equal(expected, LanguageDetection.DetectLanguage(header));
    }

    [Fact]
    public async Task SigaAuthHandler_UsesPerRequestOAuthToken_WithoutCallingDefaultStore()
    {
        var storeCalls = 0;
        var sessionStore = new CountingSessionStore(() => storeCalls++);
        var reqCtx = new SigaRequestContext();
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions());
        string? seenBearer = null;

        var inner = new StubHttpMessageHandler(req =>
        {
            seenBearer = req.Headers.Authorization?.Parameter;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"lists":[],"current_page":1,"has_next":false}""", Encoding.UTF8, "application/json")
            };
        });

        var authHandler = new SigaAuthHandler(sessionStore, options, NullLogger<SigaAuthHandler>.Instance, reqCtx)
        {
            InnerHandler = inner
        };
        using var httpClient = new HttpClient(authHandler) { BaseAddress = new Uri("https://ssv1lb.continentesiga.com") };
        var client = new SigaClient(httpClient, new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)), options);

        using (reqCtx.BeginScope("per-user-oauth-siga-jwt"))
        {
            await client.GetListsAsync();
        }

        Assert.Equal("per-user-oauth-siga-jwt", seenBearer);
        Assert.Equal(0, storeCalls);
    }

    private static McpOAuthService CreateOAuthService(string sessionPath)
    {
        var factory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var pkce = new SigaPkceLoginService(factory, store, NullLogger<SigaPkceLoginService>.Instance);
        return new McpOAuthService(pkce, options, NullLogger<McpOAuthService>.Instance);
    }

    private static string ComputeS256(string verifier)
        => Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class CountingSessionStore(Action onCall) : ISigaSessionStore
    {
        public Task<string> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            onCall();
            return Task.FromResult("default-server-token");
        }

        public Task<SigaSessionStatus> GetSessionStatusAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<string> RegisterEphemeralInstallationIdAsync(CancellationToken cancellationToken = default)
            => Task.FromResult("ephemeral-inst");

        public Task<SigaSessionStatus> SavePersonalSessionAsync(string installationId, Client.Models.SigaTokenInfo token, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
