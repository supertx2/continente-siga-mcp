using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ContinenteSiga.McpServer.Tests;

public sealed class HttpServerSecurityTests : IDisposable
{
    private readonly string _tempDir;

    public HttpServerSecurityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"siga-http-tests-{Guid.NewGuid():N}");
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
    public async Task DefaultDualModeWithoutApiKey_DisablesLoginEndpointsAndServerSessionShortcut()
    {
        await using var factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Mcp:AuthMode"] = "dual",
            ["Mcp:ApiKey"] = "",
            ["Mcp:OAuthAllowServerSession"] = "true"
        });
        using var client = factory.CreateClient();

        // /health works and exposes version & flags
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using var healthDoc = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        Assert.Equal("ok", healthDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal(McpServerMetadata.Version, healthDoc.RootElement.GetProperty("version").GetString());

        // /login and /login/api/* MUST be blocked (403) when MCP_API_KEY is unset
        var loginPage = await client.GetAsync("/login");
        Assert.Equal(HttpStatusCode.Forbidden, loginPage.StatusCode);
        Assert.Equal("DENY", loginPage.Headers.GetValues("X-Frame-Options").Single());

        var loginStatus = await client.GetAsync("/login/api/status");
        Assert.Equal(HttpStatusCode.Forbidden, loginStatus.StatusCode);

        // /oauth/authorize/server-session MUST be refused (403) without MCP_API_KEY even if env flag is true
        var shortcutResp = await client.PostAsync(
            "/oauth/authorize/server-session",
            new StringContent("""{"transaction_id":"missing"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, shortcutResp.StatusCode);

        // /mcp requires OAuth 2.1 with RFC 9728 WWW-Authenticate header
        var mcpResp = await client.PostAsync("/mcp", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, mcpResp.StatusCode);
        Assert.Contains("resource_metadata=", mcpResp.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task DualModeWithApiKey_ProtectsLoginApiAndAcceptsValidKey()
    {
        await using var factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Mcp:AuthMode"] = "dual",
            ["Mcp:ApiKey"] = "super-secret-test-key"
        });
        using var client = factory.CreateClient();

        // /login HTML is served with strict security headers
        var page = await client.GetAsync("/login");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());

        // /login/api/status rejects missing/wrong key
        var noKey = await client.GetAsync("/login/api/status");
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);

        using var badReq = new HttpRequestMessage(HttpMethod.Get, "/login/api/status");
        badReq.Headers.Add("X-API-Key", "wrong-key");
        var badResp = await client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);

        // Valid X-API-Key succeeds
        using var okReq = new HttpRequestMessage(HttpMethod.Get, "/login/api/status");
        okReq.Headers.Add("X-API-Key", "super-secret-test-key");
        var okResp = await client.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
    }

    [Fact]
    public async Task OAuthDiscovery_IgnoresSpoofedForwardedHost_AndAdvertisesOnlyNoneAuthMethod()
    {
        await using var factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Mcp:AuthMode"] = "oauth"
        });
        using var client = factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/.well-known/oauth-authorization-server");
        req.Headers.Add("X-Forwarded-Host", "evil.attacker.example");
        var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("evil.attacker.example", body);

        using var doc = JsonDocument.Parse(body);
        var authMethods = doc.RootElement.GetProperty("token_endpoint_auth_methods_supported")
            .EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["none"], authMethods);

        // /oauth/token sets Cache-Control: no-store and Pragma: no-cache
        var tokenResp = await client.PostAsync(
            "/oauth/token",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "authorization_code" }));
        Assert.Equal(HttpStatusCode.BadRequest, tokenResp.StatusCode);
        Assert.Equal("no-store", tokenResp.Headers.CacheControl?.ToString());
        Assert.Contains("no-cache", tokenResp.Headers.Pragma.ToString());
    }

    [Fact]
    public async Task ReadOnlyMode_ExposedOnHealthEndpoint()
    {
        await using var factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Mcp:AuthMode"] = "none",
            ["Siga:ReadOnly"] = "true"
        });
        using var client = factory.CreateClient();

        var resp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("read_only").GetBoolean());
    }

    private WebApplicationFactory<Program> CreateFactory(Dictionary<string, string?> settings)
    {
        var sessionFile = Path.Combine(_tempDir, $"{Guid.NewGuid():N}-session.json");
        settings["Siga:SessionFilePath"] = sessionFile;

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            foreach (var (k, v) in settings)
            {
                builder.UseSetting(k, v);
            }
        });
    }
}
