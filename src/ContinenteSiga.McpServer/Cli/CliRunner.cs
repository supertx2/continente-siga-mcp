using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;

namespace ContinenteSiga.McpServer.Cli;

internal static class CliRunner
{
    public static bool TryHandleImmediateFlag(string[] args, out int exitCode)
    {
        if (args.Any(a => a is "--version" or "-v" or "version"))
        {
            Console.WriteLine($"{McpServerMetadata.ServerName} {McpServerMetadata.Version}");
            exitCode = 0;
            return true;
        }

        if (args.Any(a => a is "--help" or "-h" or "help"))
        {
            PrintHelp();
            exitCode = 0;
            return true;
        }

        exitCode = 0;
        return false;
    }

    public static async Task<int> RunHealthcheckAsync(CancellationToken ct = default)
    {
        var port = ResolveHealthcheckPort();
        var url = $"http://127.0.0.1:{port}/health";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var response = await client.GetAsync(url, ct);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch
        {
            return 1;
        }
    }

    public static async Task<int> RunStatusAsync(
        Action<IServiceCollection, IConfiguration, bool> configureServices,
        string[] args,
        bool readOnly,
        CancellationToken ct = default)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        configureServices(builder.Services, builder.Configuration, readOnly);

        using var host = builder.Build();
        var sessionStore = host.Services.GetRequiredService<ISigaSessionStore>();
        var opts = host.Services.GetRequiredService<IOptions<SigaOptions>>().Value;
        var status = await sessionStore.GetSessionStatusAsync(ct);

        var output = new
        {
            service = McpServerMetadata.ServerName,
            version = McpServerMetadata.Version,
            mode = status.Mode,
            is_authenticated = status.IsAuthenticated,
            is_personal_account = status.IsPersonalAccount,
            is_expired = status.IsExpired,
            is_expiring_soon = status.IsExpiringSoon,
            expires_at_utc = status.ExpiresAtUtc,
            remaining_hours = status.RemainingHours,
            default_store_id = opts.DefaultStoreId,
            read_only = opts.ReadOnly,
            session_file = opts.SessionFilePath
        };

        Console.WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        return status is { IsPersonalAccount: true, IsExpired: true } ? 1 : 0;
    }

    public static async Task<int> RunLocalLoginAsync(
        Action<IServiceCollection, IConfiguration, bool> configureServices,
        string[] args,
        CancellationToken ct = default)
    {
        var noBrowser = args.Contains("--no-browser", StringComparer.OrdinalIgnoreCase);
        var port = FindFreeLoopbackPort();
        var url = $"http://127.0.0.1:{port}/login";

        var webBuilder = WebApplication.CreateBuilder([]);
        webBuilder.Logging.ClearProviders();
        webBuilder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        configureServices(webBuilder.Services, webBuilder.Configuration, false);

        var app = webBuilder.Build();
        var loginCompleted = new TaskCompletionSource<SigaSessionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        app.MapGet("/", () => Results.Redirect("/login"));
        app.MapGet("/login", (HttpRequest req) =>
        {
            ApplyStrictPageHeaders(req.HttpContext.Response);
            return Results.Content(
                LoginPageHtml.Render(requiresApiKey: false, req.Headers.AcceptLanguage.ToString()),
                "text/html; charset=utf-8");
        });

        app.MapGet("/login/api/status", async (ISigaSessionStore store, CancellationToken token) =>
        {
            var status = await store.GetSessionStatusAsync(token);
            return Results.Ok(FormatStatus(status));
        });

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
        });

        app.MapPost("/login/api/pkce/complete", async (
            PkceCompleteHttpRequest body,
            ISigaPkceLoginService pkce,
            CancellationToken token) =>
        {
            try
            {
                var status = !string.IsNullOrWhiteSpace(body.CodeVerifier)
                    ? await pkce.CompleteIframeLoginAsync(body.AuthorizationCode ?? string.Empty, body.CodeVerifier, token)
                    : await pkce.CompleteLoginAsync(body.StateId ?? string.Empty, body.AuthorizationCode ?? string.Empty, token);
                loginCompleted.TrySetResult(status);
                return Results.Ok(FormatStatus(status));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/login/api/token", async (
            ManualTokenImportRequest body,
            ISigaPkceLoginService pkce,
            CancellationToken token) =>
        {
            try
            {
                var status = await pkce.ImportManualTokenAsync(body.Token ?? string.Empty, token);
                loginCompleted.TrySetResult(status);
                return Results.Ok(FormatStatus(status));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        await app.StartAsync(ct);

        var sessionPath = app.Services.GetRequiredService<IOptions<SigaOptions>>().Value.SessionFilePath;
        Console.WriteLine();
        Console.WriteLine($"Continente Siga MCP — Local Sign-In ({McpServerMetadata.Version})");
        Console.WriteLine("----------------------------------------------------------------");
        Console.WriteLine($"Sign-in URL : {url}");
        Console.WriteLine($"Session file: {sessionPath}");
        Console.WriteLine("Your password and SMS code go directly to login.continente.pt.");
        Console.WriteLine("Press Ctrl+C to cancel.");
        Console.WriteLine();

        if (!noBrowser)
        {
            TryOpenBrowser(url);
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            linkedCts.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            var completed = await loginCompleted.Task.WaitAsync(linkedCts.Token);
            // Give the browser a moment to receive the 200 OK JSON response before shutting down
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);

            Console.WriteLine("Sign-in successful! Personal Cartão Continente session saved.");
            if (completed.ExpiresAtUtc.HasValue)
            {
                var days = completed.RemainingHours.HasValue ? $" ({completed.RemainingHours.Value / 24.0:F1} days)" : string.Empty;
                Console.WriteLine($"Expires UTC : {completed.ExpiresAtUtc:O}{days}");
            }
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Sign-in cancelled.");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            await app.StopAsync(CancellationToken.None);
            await app.DisposeAsync();
        }
    }

    internal static void ApplyStrictPageHeaders(HttpResponse response)
    {
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Cache-Control"] = "no-store";
    }

    private static object FormatStatus(SigaSessionStatus s) => new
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

    private static int FindFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static int ResolveHealthcheckPort()
    {
        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(urls))
        {
            var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries)[0]
                .Replace("+", "127.0.0.1")
                .Replace("*", "127.0.0.1");
            if (Uri.TryCreate(first, UriKind.Absolute, out var uri) && uri.Port > 0)
            {
                return uri.Port;
            }
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var envPort) && envPort > 0)
        {
            return envPort;
        }

        return 8080;
    }

    private static void TryOpenBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url);
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start("xdg-open", url);
            }
        }
        catch
        {
            // Headless Linux or missing browser opener — URL is already printed to stdout
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            {McpServerMetadata.ServerName} {McpServerMetadata.Version}
            Unofficial MCP server for Continente Siga shopping lists, in-store prices,
            Produtos frequentes, Minhas oportunidades, and Cartão Continente coupons.

            Usage:
              continente-siga-mcp [command] [options]

            Commands:
              stdio             Run MCP server over stdio (also --stdio or MCP_TRANSPORT=stdio)
              serve             Run Streamable HTTP (/mcp) + OAuth 2.1 server (default when invoked directly)
              login             Open a local loopback sign-in page to connect your Cartão Continente account
              status            Print current session authentication status (never prints tokens)

            Options:
              --read-only       Omit write tools (also SIGA_READ_ONLY=1)
              --no-browser      Do not auto-open the browser during 'login'
              --healthcheck     Check http://127.0.0.1:<port>/health and exit 0/1
              -v, --version     Print version
              -h, --help        Show this help message

            Environment Variables:
              SIGA_DATA_DIR              Data directory (default: ~/.continente-siga-mcp)
              SIGA_SESSION_FILE          Explicit path to session.json
              SIGA_DEFAULT_STORE_ID      Default store ID for pricing (default: 15)
              SIGA_READ_ONLY             Set to 1 or true to disable shopping list write tools
              MCP_AUTH_MODE              dual (default) | oauth | apikey | none
              MCP_API_KEY                Static API key for /login and optional /mcp auth
              MCP_PUBLIC_URL             Public HTTPS origin behind a reverse proxy (for OAuth discovery)
              MCP_OAUTH_ALLOW_SERVER_SESSION  Set true only on private single-user servers (requires MCP_API_KEY)
            """);
    }
}
