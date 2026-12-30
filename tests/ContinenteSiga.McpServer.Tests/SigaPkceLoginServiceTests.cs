using System.Net;
using System.Text;
using System.Text.Json;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContinenteSiga.McpServer.Tests;

public sealed class SigaPkceLoginServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SigaPkceLoginServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"siga-pkce-tests-{Guid.NewGuid():N}");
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
    public void StartLogin_GeneratesValidPkceS256Urls()
    {
        var sessionPath = Path.Combine(_tempDir, "session.json");
        var factory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var pkce = new SigaPkceLoginService(factory, store, NullLogger<SigaPkceLoginService>.Instance);

        var result = pkce.StartLogin();

        Assert.Equal(32, result.StateId.Length);
        Assert.Contains("https://login.continente.pt/user-register?clientId=moFVcYS3fnAkFDm7", result.LoginUrl);
        Assert.Contains("https://login.continente.pt/api/credentials/authorize?clientId=moFVcYS3fnAkFDm7", result.AuthorizeUrl);
        Assert.Contains("codeChallengeMethod=S256", result.AuthorizeUrl);
        Assert.True(result.ExpiresInSeconds > 0);
    }

    [Theory]
    [InlineData("""{"authorizationCode":"abcDEF123_-456"}""", "abcDEF123_-456")]
    [InlineData("""{"authorization_code":"snake_code_99"}""", "snake_code_99")]
    [InlineData("rawCodeValue789", "rawCodeValue789")]
    [InlineData("https://siga.continente.pt/callback?authorizationCode=urlCode42&foo=1", "urlCode42")]
    public void ExtractAuthorizationCode_HandlesJsonRawAndUrlInputs(string input, string expected)
    {
        Assert.Equal(expected, SigaPkceLoginService.ExtractAuthorizationCode(input));
    }

    [Fact]
    public async Task CompleteLoginAsync_ExchangesAuthorizationCodeAndPersistsPersonalSession()
    {
        var sessionPath = Path.Combine(_tempDir, "session.json");
        var personalJwt = CreateFakePersonalJwt(DateTimeOffset.UtcNow.AddDays(13));
        string? capturedAuthCode = null;
        string? capturedVerifier = null;
        string? capturedInstallId = null;
        string? capturedCookie = null;

        var factory = new StubHttpClientFactory(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/install")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"installation_id":"inst-from-install-99","token":{"scheme":"Bearer","access_token":"temp"}}""",
                        Encoding.UTF8,
                        "application/json")
                };
            }

            if (path == "/xlog/settings")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                };
                resp.Headers.TryAddWithoutValidation("Set-Cookie", "PHPSESSID=test-php-sess; path=/; HttpOnly");
                return resp;
            }

            if (path == "/api/activate/login/continente")
            {
                if (req.Headers.TryGetValues("Cookie", out var cookies))
                {
                    capturedCookie = string.Join("; ", cookies);
                }

                var reqJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(reqJson);
                capturedAuthCode = doc.RootElement.GetProperty("authorization_code").GetString();
                capturedVerifier = doc.RootElement.GetProperty("code_verifier").GetString();
                capturedInstallId = doc.RootElement.GetProperty("installation_id").GetString();

                var body = JsonSerializer.Serialize(new
                {
                    token = new
                    {
                        scheme = "Bearer",
                        access_token = personalJwt,
                        expire_in = DateTimeOffset.UtcNow.AddDays(13).ToUnixTimeSeconds(),
                        refresh_token = "ref-personal-23chars"
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var pkce = new SigaPkceLoginService(factory, store, NullLogger<SigaPkceLoginService>.Instance);

        var started = pkce.StartLogin();
        var status = await pkce.CompleteLoginAsync(started.StateId, """{"authorizationCode":"auth-code-from-browser"}""");

        Assert.Equal("auth-code-from-browser", capturedAuthCode);
        Assert.Equal(56, capturedVerifier?.Length);
        Assert.Equal("inst-from-install-99", capturedInstallId);
        Assert.Equal("PHPSESSID=test-php-sess", capturedCookie);

        Assert.Equal("personal_account", status.Mode);
        Assert.True(status.IsPersonalAccount);
        Assert.True(status.IsAuthenticated);
        Assert.False(status.IsExpired);
        Assert.Equal(personalJwt, await store.GetAccessTokenAsync());

        // Single-use PKCE state should not be reusable
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => pkce.CompleteLoginAsync(started.StateId, "auth-code-from-browser"));
    }

    [Fact]
    public async Task ExchangeIframeForUserSessionAsync_SendsVerifierFromIframePostMessage()
    {
        var sessionPath = Path.Combine(_tempDir, "iframe-session.json");
        var personalJwt = CreateFakePersonalJwt(DateTimeOffset.UtcNow.AddDays(13));
        string? seenCode = null;
        string? seenVerifier = null;

        var factory = new StubHttpClientFactory(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/install")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"installation_id":"inst-iframe-1"}""", Encoding.UTF8, "application/json")
                };
            }

            if (req.RequestUri!.AbsolutePath == "/api/activate/login/continente")
            {
                using var doc = JsonDocument.Parse(req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                seenCode = doc.RootElement.GetProperty("authorization_code").GetString();
                seenVerifier = doc.RootElement.GetProperty("code_verifier").GetString();

                var body = JsonSerializer.Serialize(new
                {
                    token = new { scheme = "Bearer", access_token = personalJwt, expire_in = DateTimeOffset.UtcNow.AddDays(13).ToUnixTimeSeconds() }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var pkce = new SigaPkceLoginService(factory, store, NullLogger<SigaPkceLoginService>.Instance);

        var (installId, token) = await pkce.ExchangeIframeForUserSessionAsync("iframe-auth-code", "iframe-code-verifier-56chars");

        Assert.Equal("inst-iframe-1", installId);
        Assert.Equal("iframe-auth-code", seenCode);
        Assert.Equal("iframe-code-verifier-56chars", seenVerifier);
        Assert.Equal(personalJwt, token.AccessToken);
        // Should not overwrite default session.json when exchanging for an isolated OAuth user
        Assert.False(File.Exists(sessionPath));
    }

    [Fact]
    public async Task ImportManualTokenAsync_SavesJwtAndUpdatesSessionStatus()
    {
        var sessionPath = Path.Combine(_tempDir, "manual.json");
        var personalJwt = CreateFakePersonalJwt(DateTimeOffset.UtcNow.AddDays(12));
        var factory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"installation_id":"inst-manual-1"}""", Encoding.UTF8, "application/json")
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var pkce = new SigaPkceLoginService(factory, store, NullLogger<SigaPkceLoginService>.Instance);

        var status = await pkce.ImportManualTokenAsync($"Bearer {personalJwt}");

        Assert.True(status.IsPersonalAccount);
        Assert.True(status.IsAuthenticated);
        Assert.Equal(personalJwt, await store.GetAccessTokenAsync());
    }

    private static string CreateFakePersonalJwt(DateTimeOffset expiry)
    {
        var header = Base64Url("""{"alg":"HS512","typ":"JWT"}""");
        var payload = Base64Url(JsonSerializer.Serialize(new
        {
            exp = expiry.ToUnixTimeSeconds(),
            data = new { isAnonymous = 0 }
        }));
        return $"{header}.{payload}.sig";
    }

    private static string Base64Url(string text)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
