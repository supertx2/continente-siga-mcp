using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using ContinenteSiga.McpServer;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Cli;
using ContinenteSiga.McpServer.Client;
using ContinenteSiga.McpServer.Options;
using ContinenteSiga.McpServer.Prompts;
using ContinenteSiga.McpServer.Tools;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

if (CliRunner.TryHandleImmediateFlag(args, out var immediateExit))
{
    Environment.ExitCode = immediateExit;
    return;
}

if (args.Any(a => string.Equals(a, "--healthcheck", StringComparison.OrdinalIgnoreCase)))
{
    Environment.ExitCode = await CliRunner.RunHealthcheckAsync();
    return;
}

var cliReadOnly = args.Contains("--read-only", StringComparer.OrdinalIgnoreCase)
                  || IsTruthy(Environment.GetEnvironmentVariable("SIGA_READ_ONLY"));

var firstPositional = args.FirstOrDefault(a => !a.StartsWith('-'));

if (string.Equals(firstPositional, "status", StringComparison.OrdinalIgnoreCase))
{
    Environment.ExitCode = await CliRunner.RunStatusAsync(ConfigureSigaServices, args, cliReadOnly);
    return;
}

if (string.Equals(firstPositional, "login", StringComparison.OrdinalIgnoreCase))
{
    Environment.ExitCode = await CliRunner.RunLocalLoginAsync(ConfigureSigaServices, args);
    return;
}

var useStdio = string.Equals(firstPositional, "stdio", StringComparison.OrdinalIgnoreCase)
               || args.Contains("--stdio", StringComparer.OrdinalIgnoreCase)
               || string.Equals(Environment.GetEnvironmentVariable("MCP_TRANSPORT"), "stdio", StringComparison.OrdinalIgnoreCase);

if (useStdio)
{
    var hostArgs = StripCustomCliArgs(args);
    var builder = Host.CreateApplicationBuilder(hostArgs);
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

    var effectiveReadOnly = ResolveReadOnly(cliReadOnly, builder.Configuration);
    ConfigureSigaServices(builder.Services, builder.Configuration, effectiveReadOnly);

    var mcpBuilder = builder.Services
        .AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = McpServerMetadata.ServerName, Version = McpServerMetadata.Version };
            options.ServerInstructions = McpServerMetadata.BuildServerInstructions(effectiveReadOnly);
        })
        .WithStdioServerTransport();

    RegisterMcpComponents(mcpBuilder, effectiveReadOnly);

    await builder.Build().RunAsync();
    return;
}

var webArgs = StripCustomCliArgs(args);
var webBuilder = WebApplication.CreateBuilder(webArgs);
var httpReadOnly = ResolveReadOnly(cliReadOnly, webBuilder.Configuration);
ConfigureSigaServices(webBuilder.Services, webBuilder.Configuration, httpReadOnly);

// Only trust X-Forwarded-For and X-Forwarded-Proto by default (never X-Forwarded-Host,
// which can poison OAuth discovery metadata; set MCP_PUBLIC_URL behind reverse proxies).
webBuilder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

webBuilder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy("oauth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    limiter.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

var httpMcpBuilder = webBuilder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = McpServerMetadata.ServerName, Version = McpServerMetadata.Version };
        options.ServerInstructions = McpServerMetadata.BuildServerInstructions(httpReadOnly);
    })
    .WithHttpTransport();

RegisterMcpComponents(httpMcpBuilder, httpReadOnly);

var app = webBuilder.Build();
app.UseForwardedHeaders();
app.UseRateLimiter();

var apiKey = Environment.GetEnvironmentVariable("MCP_API_KEY")
             ?? app.Configuration["Mcp:ApiKey"];
var hasApiKey = !string.IsNullOrWhiteSpace(apiKey);
var expectedApiKeyBytes = hasApiKey ? Encoding.UTF8.GetBytes(apiKey!) : null;

var authMode = (Environment.GetEnvironmentVariable("MCP_AUTH_MODE")
                ?? app.Configuration["Mcp:AuthMode"]
                ?? "dual").Trim().ToLowerInvariant();
var publicUrlOverride = Environment.GetEnvironmentVariable("MCP_PUBLIC_URL")
                        ?? app.Configuration["Mcp:PublicUrl"];
var rawAllowServerSession = IsTruthy(
    Environment.GetEnvironmentVariable("MCP_OAUTH_ALLOW_SERVER_SESSION")
    ?? app.Configuration["Mcp:OAuthAllowServerSession"]);
var allowOAuthServerSession = rawAllowServerSession && hasApiKey;
var loginEndpointsEnabled = authMode == "none" || (authMode is "dual" or "apikey" && hasApiKey);

if (rawAllowServerSession && !hasApiKey)
{
    app.Logger.LogWarning(
        "MCP_OAUTH_ALLOW_SERVER_SESSION=true was ignored because MCP_API_KEY is not set. Set MCP_API_KEY to enable the server-owner quick-approve shortcut.");
}

app.Logger.LogInformation(
    "Continente Siga MCP v{Version} auth mode: {AuthMode} (MCP_API_KEY: {HasApiKey}, /login enabled: {LoginEnabled}, read-only: {ReadOnly}, OAuth server-session shortcut: {AllowShortcut}).",
    McpServerMetadata.Version, authMode, hasApiKey, loginEndpointsEnabled, httpReadOnly, allowOAuthServerSession);

if (authMode is "none" or "apikey" && !hasApiKey)
{
    app.Logger.LogWarning("MCP_API_KEY is not set in '{AuthMode}' mode; /mcp is unauthenticated.", authMode);
}

app.Use(async (context, next) =>
{
    // 1. Protect /login and /login/api/* — disabled unless MCP_AUTH_MODE=none or MCP_API_KEY is configured in dual/apikey mode
    if (context.Request.Path.StartsWithSegments("/login/api", StringComparison.OrdinalIgnoreCase))
    {
        if (!loginEndpointsEnabled)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "The /login API is disabled when MCP_API_KEY is unset or MCP_AUTH_MODE=oauth. Use OAuth 2.1, configure MCP_API_KEY, or run 'continente-siga-mcp login' locally."
            });
            return;
        }

        if (hasApiKey)
        {
            var provided = ExtractApiKey(context.Request);
            if (string.IsNullOrEmpty(provided) || !FixedTimeEquals(provided, expectedApiKeyBytes!))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "Unauthorized. Provide a valid Bearer token or X-API-Key header." });
                return;
            }
        }

        await next();
        return;
    }

    // 2. Authenticate /mcp requests (supports OAuth 2.1 per-user Bearer tokens AND/OR MCP_API_KEY)
    if (context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
    {
        if (authMode == "none")
        {
            await next();
            return;
        }

        var bearerToken = ExtractBearerToken(context.Request);
        var xApiKey = ExtractXApiKeyHeader(context.Request);

        // 2a. Try OAuth 2.1 access token first (when mode allows OAuth: dual or oauth)
        if (authMode is "dual" or "oauth" && !string.IsNullOrWhiteSpace(bearerToken))
        {
            var oauth = context.RequestServices.GetRequiredService<IMcpOAuthService>();
            var validation = oauth.ValidateAccessToken(bearerToken);
            if (validation.IsValid && !string.IsNullOrWhiteSpace(validation.SigaAccessToken))
            {
                var reqCtx = context.RequestServices.GetRequiredService<ISigaRequestContext>();
                using (reqCtx.BeginScope(validation.SigaAccessToken))
                {
                    await next();
                }
                return;
            }
        }

        // 2b. Try static MCP_API_KEY (when mode allows API key: dual or apikey)
        if (authMode is "dual" or "apikey")
        {
            if (hasApiKey)
            {
                var providedKey = !string.IsNullOrWhiteSpace(xApiKey) ? xApiKey : bearerToken;
                if (!string.IsNullOrEmpty(providedKey) && FixedTimeEquals(providedKey, expectedApiKeyBytes!))
                {
                    await next();
                    return;
                }
            }
            else if (authMode == "apikey")
            {
                // Explicit apikey mode with no key set = open local testing
                await next();
                return;
            }
        }

        // 2c. Reject with 401 + RFC 9728 WWW-Authenticate header when OAuth is enabled
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        if (authMode is "dual" or "oauth")
        {
            var baseUrl = ResolvePublicBaseUrl(context.Request, publicUrlOverride);
            var metadataUrl = $"{baseUrl}/.well-known/oauth-protected-resource";
            var errorPart = !string.IsNullOrWhiteSpace(bearerToken) ? "error=\"invalid_token\", " : string.Empty;
            context.Response.Headers.WWWAuthenticate = $"Bearer {errorPart}resource_metadata=\"{metadataUrl}\", scope=\"siga\"";
        }

        await context.Response.WriteAsJsonAsync(new
        {
            error = "Unauthorized. Authenticate via OAuth 2.1 or provide a valid MCP_API_KEY."
        });
        return;
    }

    await next();
});

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    service = McpServerMetadata.ServerName,
    version = McpServerMetadata.Version,
    transport = "streamable-http",
    auth_mode = authMode,
    read_only = httpReadOnly
}));

// --- MCP OAuth 2.1 Discovery (RFC 9728 & RFC 8414) ---

IResult ProtectedResourceMetadata(HttpRequest req)
{
    var baseUrl = ResolvePublicBaseUrl(req, publicUrlOverride);
    return Results.Ok(new
    {
        resource = $"{baseUrl}/mcp",
        authorization_servers = new[] { baseUrl },
        scopes_supported = new[] { "siga" },
        bearer_methods_supported = new[] { "header" }
    });
}

app.MapGet("/.well-known/oauth-protected-resource", ProtectedResourceMetadata);
app.MapGet("/.well-known/oauth-protected-resource/mcp", ProtectedResourceMetadata);

IResult AuthorizationServerMetadata(HttpRequest req)
{
    var baseUrl = ResolvePublicBaseUrl(req, publicUrlOverride);
    return Results.Ok(new
    {
        issuer = baseUrl,
        authorization_endpoint = $"{baseUrl}/oauth/authorize",
        token_endpoint = $"{baseUrl}/oauth/token",
        registration_endpoint = $"{baseUrl}/oauth/register",
        response_types_supported = new[] { "code" },
        grant_types_supported = new[] { "authorization_code", "refresh_token" },
        code_challenge_methods_supported = new[] { "S256" },
        token_endpoint_auth_methods_supported = new[] { "none" },
        scopes_supported = new[] { "siga" }
    });
}

app.MapGet("/.well-known/oauth-authorization-server", AuthorizationServerMetadata);
app.MapGet("/.well-known/openid-configuration", AuthorizationServerMetadata);

// --- MCP OAuth 2.1 Dynamic Client Registration (RFC 7591) ---

app.MapPost("/oauth/register", (OAuthRegisterHttpRequest body, IMcpOAuthService oauth) =>
{
    try
    {
        var registered = oauth.RegisterClient(new OAuthClientRegistrationRequest(
            body.ClientName,
            body.RedirectUris,
            body.GrantTypes,
            body.ResponseTypes,
            body.TokenEndpointAuthMethod));
        return Results.Created($"/oauth/clients/{registered.ClientId}", registered);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_client_metadata", error_description = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Json(new { error = "server_error", error_description = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireRateLimiting("oauth");

// --- MCP OAuth 2.1 Authorization UI & Completion ---

app.MapGet("/oauth/authorize", async (HttpRequest req, IMcpOAuthService oauth, ISigaSessionStore sessionStore, CancellationToken ct) =>
{
    CliRunner.ApplyStrictPageHeaders(req.HttpContext.Response);
    try
    {
        var expectedResource = $"{ResolvePublicBaseUrl(req, publicUrlOverride)}/mcp";
        var txn = oauth.BeginAuthorize(
            clientId: req.Query["client_id"].ToString(),
            redirectUri: req.Query["redirect_uri"].ToString(),
            responseType: req.Query["response_type"].ToString(),
            codeChallenge: req.Query["code_challenge"].ToString(),
            codeChallengeMethod: req.Query["code_challenge_method"].ToString(),
            state: req.Query.TryGetValue("state", out var st) ? st.ToString() : null,
            scope: req.Query.TryGetValue("scope", out var sc) ? sc.ToString() : null,
            resource: req.Query.TryGetValue("resource", out var res) ? res.ToString() : null,
            expectedResource: expectedResource);

        var serverStatus = allowOAuthServerSession
            ? await sessionStore.GetSessionStatusAsync(ct)
            : null;

        var html = OAuthAuthorizePageHtml.Render(
            txn,
            showServerSessionOption: allowOAuthServerSession,
            serverSessionRequiresApiKey: true,
            serverSessionStatus: serverStatus,
            acceptLanguage: req.Headers.AcceptLanguage.ToString());

        return Results.Content(html, "text/html; charset=utf-8");
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_request", error_description = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Json(new { error = "temporarily_unavailable", error_description = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireRateLimiting("oauth");

app.MapPost("/oauth/authorize/complete", async (
    OAuthAuthorizeCompleteHttpRequest body,
    IMcpOAuthService oauth,
    ISigaPkceLoginService sigaPkce,
    CancellationToken ct) =>
{
    var txn = oauth.GetTransaction(body.TransactionId ?? string.Empty);
    if (txn is null)
    {
        return Results.BadRequest(new { error = "OAuth authorization session not found or expired. Please restart authentication from your MCP client." });
    }

    if (string.IsNullOrWhiteSpace(body.CodeVerifier))
    {
        return Results.BadRequest(new { error = "Missing code_verifier from Continente sign-in." });
    }

    try
    {
        var (_, token) = await sigaPkce.ExchangeIframeForUserSessionAsync(
            body.AuthorizationCode ?? string.Empty,
            body.CodeVerifier,
            ct);

        var expiresAt = SigaSessionStore.TryReadJwtExpiryUtc(token.AccessToken!)
                        ?? (token.ExpireIn is > 1_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(token.ExpireIn.Value) : (DateTimeOffset?)null);
        var redirectUrl = oauth.ApproveTransactionWithSigaToken(txn.TransactionId, token.AccessToken!, expiresAt);
        return Results.Ok(new { redirect_url = redirectUrl });
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireRateLimiting("oauth");

app.MapPost("/oauth/authorize/server-session", async (
    HttpRequest req,
    OAuthServerSessionApproveRequest body,
    IMcpOAuthService oauth,
    ISigaSessionStore sessionStore,
    CancellationToken ct) =>
{
    if (!allowOAuthServerSession || !hasApiKey)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    var provided = ExtractApiKey(req);
    if (string.IsNullOrEmpty(provided) || !FixedTimeEquals(provided, expectedApiKeyBytes!))
    {
        return Results.Json(new { error = "Invalid MCP_API_KEY." }, statusCode: StatusCodes.Status401Unauthorized);
    }

    var txn = oauth.GetTransaction(body.TransactionId ?? string.Empty);
    if (txn is null)
    {
        return Results.BadRequest(new { error = "OAuth authorization session not found or expired." });
    }

    var status = await sessionStore.GetSessionStatusAsync(ct);
    if (!status.IsPersonalAccount || !status.IsAuthenticated)
    {
        return Results.BadRequest(new { error = "No active personal Cartão Continente session is available on the server." });
    }

    var token = await sessionStore.GetAccessTokenAsync(forceRefresh: false, ct);
    var redirectUrl = oauth.ApproveTransactionWithSigaToken(txn.TransactionId, token, status.ExpiresAtUtc);
    return Results.Ok(new { redirect_url = redirectUrl });
}).RequireRateLimiting("oauth");

// --- MCP OAuth 2.1 Token Endpoint ---

app.MapPost("/oauth/token", async (HttpRequest req, IMcpOAuthService oauth, CancellationToken ct) =>
{
    req.HttpContext.Response.Headers["Cache-Control"] = "no-store";
    req.HttpContext.Response.Headers["Pragma"] = "no-cache";

    var form = await ReadOAuthTokenParametersAsync(req, ct);
    var grantType = form.GetValueOrDefault("grant_type") ?? string.Empty;
    var clientId = form.GetValueOrDefault("client_id") ?? ExtractBasicAuthClientId(req) ?? string.Empty;

    try
    {
        if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
        {
            var tokenResponse = oauth.ExchangeAuthorizationCode(
                code: form.GetValueOrDefault("code") ?? string.Empty,
                redirectUri: form.GetValueOrDefault("redirect_uri") ?? string.Empty,
                clientId: clientId,
                codeVerifier: form.GetValueOrDefault("code_verifier") ?? string.Empty);
            return Results.Ok(tokenResponse);
        }

        if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
        {
            var tokenResponse = oauth.ExchangeRefreshToken(
                refreshToken: form.GetValueOrDefault("refresh_token") ?? string.Empty,
                clientId: clientId);
            return Results.Ok(tokenResponse);
        }

        return Results.BadRequest(new { error = "unsupported_grant_type", error_description = $"Unsupported grant_type '{grantType}'." });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = "invalid_grant", error_description = ex.Message });
    }
}).RequireRateLimiting("oauth");

// --- Single-User /login Web Page & API (enabled only when MCP_API_KEY is set or MCP_AUTH_MODE=none) ---

app.MapGet("/login", (HttpRequest req) =>
{
    CliRunner.ApplyStrictPageHeaders(req.HttpContext.Response);
    if (!loginEndpointsEnabled)
    {
        return Results.Json(new
        {
            error = "/login is disabled when MCP_API_KEY is unset or MCP_AUTH_MODE=oauth. Authenticate via OAuth 2.1, set MCP_API_KEY, or run 'continente-siga-mcp login' locally."
        }, statusCode: StatusCodes.Status403Forbidden);
    }

    return Results.Content(
        LoginPageHtml.Render(hasApiKey, req.Headers.AcceptLanguage.ToString()),
        "text/html; charset=utf-8");
}).RequireRateLimiting("login");

app.MapGet("/login/api/status", async (ISigaSessionStore sessionStore, CancellationToken ct) =>
{
    var status = await sessionStore.GetSessionStatusAsync(ct);
    return Results.Ok(FormatSessionStatus(status));
}).RequireRateLimiting("login");

app.MapPost("/login/api/pkce/start", (ISigaPkceLoginService pkce) =>
{
    var started = pkce.StartLogin();
    return Results.Ok(new
    {
        state_id = started.StateId,
        login_url = started.LoginUrl,
        authorize_url = started.AuthorizeUrl,
        expires_in_seconds = started.ExpiresInSeconds
    });
}).RequireRateLimiting("login");

app.MapPost("/login/api/pkce/complete", async (
    PkceCompleteHttpRequest body,
    ISigaPkceLoginService pkce,
    CancellationToken ct) =>
{
    try
    {
        var status = !string.IsNullOrWhiteSpace(body.CodeVerifier)
            ? await pkce.CompleteIframeLoginAsync(body.AuthorizationCode ?? string.Empty, body.CodeVerifier, ct)
            : await pkce.CompleteLoginAsync(body.StateId ?? string.Empty, body.AuthorizationCode ?? string.Empty, ct);
        return Results.Ok(FormatSessionStatus(status));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireRateLimiting("login");

app.MapPost("/login/api/token", async (
    ManualTokenImportRequest body,
    ISigaPkceLoginService pkce,
    CancellationToken ct) =>
{
    try
    {
        var status = await pkce.ImportManualTokenAsync(body.Token ?? string.Empty, ct);
        return Results.Ok(FormatSessionStatus(status));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireRateLimiting("login");

app.MapMcp("/mcp");

await app.RunAsync();

static void RegisterMcpComponents(IMcpServerBuilder mcpBuilder, bool readOnly)
{
    mcpBuilder
        .WithTools<ProductSearchTools>()
        .WithTools<PersonalizedTools>()
        .WithTools<ShoppingListReadTools>()
        .WithTools<SessionTools>()
        .WithPrompts<SigaPrompts>();

    if (!readOnly)
    {
        mcpBuilder.WithTools<ShoppingListWriteTools>();
    }
}

static void ConfigureSigaServices(IServiceCollection services, IConfiguration configuration, bool readOnly)
{
    services.AddSingleton(TimeProvider.System);

    services.Configure<SigaOptions>(configuration.GetSection(SigaOptions.SectionName));
    services.PostConfigure<SigaOptions>(options =>
    {
        if (Environment.GetEnvironmentVariable("SIGA_DATA_DIR") is { Length: > 0 } dataDir
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SIGA_SESSION_FILE"))
            && string.IsNullOrWhiteSpace(configuration["Siga:SessionFilePath"]))
        {
            options.SessionFilePath = Path.Combine(dataDir.Trim(), "session.json");
        }

        if (Environment.GetEnvironmentVariable("SIGA_SESSION_FILE") is { Length: > 0 } sessionFile)
            options.SessionFilePath = sessionFile;

        if (Environment.GetEnvironmentVariable("SIGA_ACCESS_TOKEN") is { Length: > 0 } accessToken)
            options.AccessToken = accessToken;

        if (Environment.GetEnvironmentVariable("SIGA_INSTALLATION_ID") is { Length: > 0 } installId)
            options.InstallationId = installId;

        if (int.TryParse(Environment.GetEnvironmentVariable("SIGA_DEFAULT_STORE_ID"), out var storeId) && storeId > 0)
            options.DefaultStoreId = storeId;

        if (Environment.GetEnvironmentVariable("SIGA_SAYT_API_KEY") is { Length: > 0 } saytApiKey)
            options.SaytApiKey = saytApiKey;

        if (readOnly)
            options.ReadOnly = true;
    });

    services.AddSingleton<ISigaRequestContext, SigaRequestContext>();
    services.AddSingleton<ISigaSessionStore, SigaSessionStore>();
    services.AddSingleton<ISigaPkceLoginService, SigaPkceLoginService>();
    services.AddSingleton<IMcpOAuthService, McpOAuthService>();
    services.AddTransient<SigaAuthHandler>();

    // Unauthenticated client for /api/install and /api/login/anon
    services.AddHttpClient(SigaSessionStore.AuthHttpClientName, (sp, client) =>
    {
        var opts = sp.GetRequiredService<IOptions<SigaOptions>>().Value;
        client.BaseAddress = new Uri(opts.BaseUrl);
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-OS", opts.AppOs);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-VERSION", opts.AppVersion);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-ID", opts.AppId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-LOCATION", opts.AppLocation);
    });

    // Autocomplete client (sayt.continentesiga.com)
    services.AddHttpClient(SigaClient.SaytHttpClientName, (sp, client) =>
    {
        var opts = sp.GetRequiredService<IOptions<SigaOptions>>().Value;
        client.BaseAddress = new Uri(opts.SaytBaseUrl);
        client.Timeout = TimeSpan.FromSeconds(15);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-OS", opts.AppOs);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-VERSION", opts.AppVersion);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-ID", opts.AppId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-APP-LOCATION", opts.AppLocation);
        if (!string.IsNullOrWhiteSpace(opts.SaytApiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("apiKey", opts.SaytApiKey.Trim());
        }
    });

    // Authenticated Continente Siga API client
    services.AddHttpClient<ISigaClient, SigaClient>((sp, client) =>
    {
        var opts = sp.GetRequiredService<IOptions<SigaOptions>>().Value;
        client.BaseAddress = new Uri(opts.BaseUrl);
        client.Timeout = TimeSpan.FromSeconds(30);
    }).AddHttpMessageHandler<SigaAuthHandler>();
}

static bool ResolveReadOnly(bool cliReadOnly, IConfiguration configuration)
    => cliReadOnly || IsTruthy(configuration["Siga:ReadOnly"]);

static bool IsTruthy(string? value)
    => string.Equals(value?.Trim(), "1", StringComparison.OrdinalIgnoreCase)
       || string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

static string[] StripCustomCliArgs(string[] rawArgs)
{
    var filtered = new List<string>(rawArgs.Length);
    foreach (var arg in rawArgs)
    {
        if (arg.Equals("stdio", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("serve", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("--stdio", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("--read-only", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("--no-browser", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }
        filtered.Add(arg);
    }
    return [.. filtered];
}

static string? ExtractXApiKeyHeader(HttpRequest request)
{
    return request.Headers.TryGetValue("X-API-Key", out var headerKey) && !string.IsNullOrWhiteSpace(headerKey)
        ? headerKey.ToString().Trim()
        : null;
}

static string? ExtractBearerToken(HttpRequest request)
{
    if (request.Headers.Authorization.Count > 0 &&
        AuthenticationHeaderValue.TryParse(request.Headers.Authorization[0], out var auth) &&
        string.Equals(auth.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
    {
        return auth.Parameter?.Trim();
    }

    return null;
}

static string? ExtractBasicAuthClientId(HttpRequest request)
{
    if (request.Headers.Authorization.Count > 0 &&
        AuthenticationHeaderValue.TryParse(request.Headers.Authorization[0], out var auth) &&
        string.Equals(auth.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(auth.Parameter))
    {
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(auth.Parameter));
            var colon = decoded.IndexOf(':');
            return colon >= 0 ? Uri.UnescapeDataString(decoded[..colon]) : decoded;
        }
        catch
        {
            return null;
        }
    }

    return null;
}

static string? ExtractApiKey(HttpRequest request)
    => ExtractXApiKeyHeader(request) ?? ExtractBearerToken(request);

static string ResolvePublicBaseUrl(HttpRequest request, string? publicUrlOverride)
{
    if (!string.IsNullOrWhiteSpace(publicUrlOverride))
    {
        return publicUrlOverride.Trim().TrimEnd('/');
    }

    return $"{request.Scheme}://{request.Host}".TrimEnd('/');
}

static async Task<Dictionary<string, string>> ReadOAuthTokenParametersAsync(HttpRequest request, CancellationToken ct)
{
    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    if (request.HasFormContentType)
    {
        var form = await request.ReadFormAsync(ct);
        foreach (var kv in form)
        {
            dict[kv.Key] = kv.Value.ToString();
        }
        return dict;
    }

    try
    {
        using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    dict[prop.Name] = prop.Value.GetString() ?? string.Empty;
                }
            }
        }
    }
    catch
    {
        // Ignore malformed body; caller validates required parameters
    }

    return dict;
}

static bool FixedTimeEquals(string provided, byte[] expectedBytes)
{
    var providedBytes = Encoding.UTF8.GetBytes(provided);
    return providedBytes.Length == expectedBytes.Length
           && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
}

static object FormatSessionStatus(SigaSessionStatus s) => new
{
    mode = s.Mode,
    is_authenticated = s.IsAuthenticated,
    is_personal_account = s.IsPersonalAccount,
    is_expired = s.IsExpired,
    is_expiring_soon = s.IsExpiringSoon,
    expires_at_utc = s.ExpiresAtUtc,
    remaining_hours = s.RemainingHours,
    has_installation_id = s.HasInstallationId
};

public sealed class PkceCompleteHttpRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("state_id")]
    public string? StateId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("authorization_code")]
    public string? AuthorizationCode { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("code_verifier")]
    public string? CodeVerifier { get; set; }
}

public sealed class ManualTokenImportRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("token")]
    public string? Token { get; set; }
}

public sealed class OAuthRegisterHttpRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("client_name")]
    public string? ClientName { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("redirect_uris")]
    public List<string>? RedirectUris { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("grant_types")]
    public List<string>? GrantTypes { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("response_types")]
    public List<string>? ResponseTypes { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("token_endpoint_auth_method")]
    public string? TokenEndpointAuthMethod { get; set; }
}

public sealed class OAuthAuthorizeCompleteHttpRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("transaction_id")]
    public string? TransactionId { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("authorization_code")]
    public string? AuthorizationCode { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("code_verifier")]
    public string? CodeVerifier { get; set; }
}

public sealed class OAuthServerSessionApproveRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("transaction_id")]
    public string? TransactionId { get; set; }
}

public partial class Program;
