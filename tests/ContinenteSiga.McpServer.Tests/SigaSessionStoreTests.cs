using System.Net;
using System.Text;
using System.Text.Json;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Tests;

public sealed class SigaSessionStoreTests : IDisposable
{
    private readonly string _tempDir;

    public SigaSessionStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"siga-tests-{Guid.NewGuid():N}");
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
    public async Task GetAccessTokenAsync_ReturnsExplicitOverride_WithoutNetworkCalls()
    {
        var calls = 0;
        var factory = new StubHttpClientFactory(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions
        {
            AccessToken = "explicit-account-jwt",
            SessionFilePath = Path.Combine(_tempDir, "session.json")
        });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var token = await store.GetAccessTokenAsync();

        Assert.Equal("explicit-account-jwt", token);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GetAccessTokenAsync_UsesValidPersistedToken_WithoutRefreshing()
    {
        var validJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(5));
        var sessionPath = Path.Combine(_tempDir, "session.json");
        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(new
        {
            installation_id = "abc123",
            token = new
            {
                scheme = "Bearer",
                access_token = validJwt,
                expire_in = DateTimeOffset.UtcNow.AddDays(5).ToUnixTimeSeconds(),
                refresh_token = "ref123"
            }
        }));

        var calls = 0;
        var factory = new StubHttpClientFactory(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions
        {
            SessionFilePath = sessionPath
        });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var token = await store.GetAccessTokenAsync();

        Assert.Equal(validJwt, token);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GetAccessTokenAsync_RefreshesExpiredToken_AndPersistsToDisk()
    {
        var expiredJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddHours(-2));
        var freshJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(13));
        var sessionPath = Path.Combine(_tempDir, "session.json");

        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(new
        {
            installation_id = "inst-existing-123",
            token = new
            {
                scheme = "Bearer",
                access_token = expiredJwt,
                expire_in = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds(),
                refresh_token = "old-ref"
            }
        }));

        var requestedPaths = new List<string>();
        var factory = new StubHttpClientFactory(req =>
        {
            requestedPaths.Add(req.RequestUri!.AbsolutePath);
            var body = JsonSerializer.Serialize(new
            {
                token = new
                {
                    scheme = "Bearer",
                    access_token = freshJwt,
                    expire_in = DateTimeOffset.UtcNow.AddDays(13).ToUnixTimeSeconds(),
                    refresh_token = "new-ref"
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions
        {
            SessionFilePath = sessionPath
        });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var token = await store.GetAccessTokenAsync();

        Assert.Equal(freshJwt, token);
        Assert.Equal(["/api/login/anon"], requestedPaths);

        var persisted = await File.ReadAllTextAsync(sessionPath);
        Assert.Contains(freshJwt, persisted);
        Assert.Contains("inst-existing-123", persisted);
    }

    [Fact]
    public async Task GetAccessTokenAsync_BootstrapsInstallAndAnonLogin_WhenNoSessionExists()
    {
        var freshJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(13));
        var sessionPath = Path.Combine(_tempDir, "new-session.json");

        var requestedPaths = new List<string>();
        var factory = new StubHttpClientFactory(req =>
        {
            requestedPaths.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri!.AbsolutePath == "/api/install")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"installation_id":"bootstrapped-id","token":"temp"}""", Encoding.UTF8, "application/json")
                };
            }

            var body = JsonSerializer.Serialize(new
            {
                token = new
                {
                    scheme = "Bearer",
                    access_token = freshJwt,
                    expire_in = DateTimeOffset.UtcNow.AddDays(13).ToUnixTimeSeconds(),
                    refresh_token = "ref-new"
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions
        {
            SessionFilePath = sessionPath
        });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        var token = await store.GetAccessTokenAsync();

        Assert.Equal(freshJwt, token);
        Assert.Equal(["/api/install", "/api/login/anon"], requestedPaths);
        Assert.True(File.Exists(sessionPath));
    }

    [Fact]
    public async Task GetAccessTokenAsync_PersonalAccountExpired_ThrowsWithoutAnonymousFallback()
    {
        var expiredPersonalJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddHours(-1), isAnonymous: 0);
        var sessionPath = Path.Combine(_tempDir, "personal-session.json");

        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(new
        {
            installation_id = "inst-personal-123",
            account_authenticated = true,
            token = new
            {
                scheme = "Bearer",
                access_token = expiredPersonalJwt,
                expire_in = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(),
                refresh_token = "ref-personal"
            }
        }));

        var calls = 0;
        var factory = new StubHttpClientFactory(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions
        {
            SessionFilePath = sessionPath
        });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetAccessTokenAsync());
        Assert.Contains("personal account", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GetAccessTokenAsync_HotReloadsUpdatedSessionFileOnForceRefresh()
    {
        var oldPersonalJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(5), isAnonymous: 0);
        var newPersonalJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(13), isAnonymous: 0);
        var sessionPath = Path.Combine(_tempDir, "reload-session.json");

        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(new
        {
            installation_id = "inst-1",
            account_authenticated = true,
            token = new { scheme = "Bearer", access_token = oldPersonalJwt }
        }));

        var factory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        Assert.Equal(oldPersonalJwt, await store.GetAccessTokenAsync());

        // Simulate user updating session.json on disk with a fresh personal token
        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(new
        {
            installation_id = "inst-1",
            account_authenticated = true,
            token = new { scheme = "Bearer", access_token = newPersonalJwt }
        }));

        var reloaded = await store.GetAccessTokenAsync(forceRefresh: true);
        Assert.Equal(newPersonalJwt, reloaded);
    }

    [Fact]
    public async Task GetAccessTokenAsync_CorruptedSessionFile_RefusesAnonymousOverwrite()
    {
        var sessionPath = Path.Combine(_tempDir, "corrupted-session.json");
        await File.WriteAllTextAsync(sessionPath, "{ broken json");

        var calls = 0;
        var factory = new StubHttpClientFactory(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });
        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetAccessTokenAsync());
        Assert.Equal(0, calls);
        Assert.Equal("{ broken json", await File.ReadAllTextAsync(sessionPath));

        var status = await store.GetSessionStatusAsync();
        Assert.Equal("corrupted", status.Mode);
        Assert.False(status.IsAuthenticated);
    }

    [Fact]
    public async Task SavePersonalSessionAsync_WritesPrivateUnixPermissions()
    {
        var sessionPath = Path.Combine(_tempDir, "nested", "session.json");
        var personalJwt = CreateFakeJwt(DateTimeOffset.UtcNow.AddDays(12), isAnonymous: 0);
        var factory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var options = Microsoft.Extensions.Options.Options.Create(new SigaOptions { SessionFilePath = sessionPath });

        using var store = new SigaSessionStore(factory, options, NullLogger<SigaSessionStore>.Instance);
        await store.SavePersonalSessionAsync("inst-1", new Client.Models.SigaTokenInfo { AccessToken = personalJwt });

        Assert.True(File.Exists(sessionPath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(sessionPath));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(sessionPath)!));
        }
    }

    private static string CreateFakeJwt(DateTimeOffset expiry, int? isAnonymous = null)
    {
        var header = Base64Url("""{"alg":"HS512","typ":"JWT"}""");
        var payloadJson = isAnonymous.HasValue
            ? JsonSerializer.Serialize(new { exp = expiry.ToUnixTimeSeconds(), data = new { isAnonymous = isAnonymous.Value } })
            : JsonSerializer.Serialize(new { exp = expiry.ToUnixTimeSeconds() });
        var payload = Base64Url(payloadJson);
        return $"{header}.{payload}.signature";
    }

    private static string Base64Url(string text)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

internal sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> handlerFunc) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new StubHttpMessageHandler(handlerFunc))
    {
        BaseAddress = new Uri("https://ssv1lb.continentesiga.com")
    };
}

internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handlerFunc) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(handlerFunc(request));
}
