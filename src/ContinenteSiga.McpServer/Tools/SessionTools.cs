using System.ComponentModel;
using System.Text.Json;
using ContinenteSiga.McpServer.Auth;
using ContinenteSiga.McpServer.Options;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace ContinenteSiga.McpServer.Tools;

[McpServerToolType]
public sealed class SessionTools
{
    private static readonly JsonSerializerOptions OutputJsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly ISigaSessionStore _sessionStore;
    private readonly ISigaRequestContext _requestContext;
    private readonly SigaOptions _options;

    public SessionTools(
        ISigaSessionStore sessionStore,
        ISigaRequestContext requestContext,
        IOptions<SigaOptions> options)
    {
        _sessionStore = sessionStore;
        _requestContext = requestContext;
        _options = options.Value;
    }

    [McpServerTool(
        Name = "get_session_status",
        Title = "Get session status",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Checks the current Continente Siga authentication status, expiry, default store ID, and read-only mode without making any shopping list changes or exposing secrets.")]
    public async Task<string> GetSessionStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_requestContext.AccessToken))
        {
            var token = _requestContext.AccessToken;
            var expiry = SigaSessionStore.TryReadJwtExpiryUtc(token);
            var now = DateTimeOffset.UtcNow;
            var isExpired = expiry.HasValue && expiry.Value <= now;
            var remainingHours = expiry.HasValue ? Math.Round((expiry.Value - now).TotalHours, 1) : (double?)null;

            return JsonSerializer.Serialize(new
            {
                mode = "oauth_user_session",
                is_authenticated = !isExpired,
                is_personal_account = SigaSessionStore.TryReadJwtIsAnonymous(token) != true,
                is_expired = isExpired,
                expires_at_utc = expiry,
                remaining_hours = remainingHours,
                default_store_id = _options.DefaultStoreId,
                read_only = _options.ReadOnly,
                sign_in_hint = isExpired
                    ? "Your OAuth session has expired. Click Authenticate in your MCP client to sign in again."
                    : null
            }, OutputJsonOptions);
        }

        var status = await _sessionStore.GetSessionStatusAsync(cancellationToken);
        string? hint = status switch
        {
            { IsPersonalAccount: true, IsExpired: true } =>
                "Personal Cartão Continente session has expired. Run 'npx -y continente-siga-mcp login', open /login, or re-authenticate in your MCP client.",
            { Mode: "unconfigured" } or { Mode: "anonymous" } =>
                "Anonymous/unconfigured session: catalog search works immediately. To sync phone shopping lists, frequent products, opportunities, and coupons, run 'npx -y continente-siga-mcp login' or authenticate via OAuth 2.1.",
            { Mode: "corrupted" } =>
                "Session file could not be parsed. Run 'npx -y continente-siga-mcp login' to sign in cleanly.",
            _ => null
        };

        return JsonSerializer.Serialize(new
        {
            mode = status.Mode,
            is_authenticated = status.IsAuthenticated,
            is_personal_account = status.IsPersonalAccount,
            is_expired = status.IsExpired,
            is_expiring_soon = status.IsExpiringSoon,
            expires_at_utc = status.ExpiresAtUtc,
            remaining_hours = status.RemainingHours,
            default_store_id = _options.DefaultStoreId,
            read_only = _options.ReadOnly,
            sign_in_hint = hint
        }, OutputJsonOptions);
    }
}
