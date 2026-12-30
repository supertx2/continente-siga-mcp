namespace ContinenteSiga.McpServer.Options;

public sealed class SigaOptions
{
    public const string SectionName = "Siga";

    public string BaseUrl { get; set; } = "https://ssv1lb.continentesiga.com";

    public string SaytBaseUrl { get; set; } = "https://sayt.continentesiga.com";

    public string AppOs { get; set; } = "android";

    public string AppVersion { get; set; } = "2.58.122";

    public string AppId { get; set; } = "pt.continente.ContinenteSiga";

    public string AppLocation { get; set; } = "fora de loja";

    /// <summary>
    /// Default Continente store ID used for pricing and availability lookups (e.g. 15).
    /// </summary>
    public int DefaultStoreId { get; set; } = 15;

    /// <summary>
    /// Path to the persisted session JSON file (supports anonymous device sessions or a personal account token).
    /// Defaults to ~/.continente-siga-mcp/session.json.
    /// </summary>
    public string SessionFilePath { get; set; } = GetDefaultSessionFilePath();

    /// <summary>
    /// Optional explicit Bearer access token override (e.g., from SIGA_ACCESS_TOKEN).
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>
    /// Optional explicit installation_id override (e.g., from SIGA_INSTALLATION_ID).
    /// </summary>
    public string? InstallationId { get; set; }

    /// <summary>
    /// Optional Kong API key for sayt.continentesiga.com autocomplete (e.g., from SIGA_SAYT_API_KEY).
    /// When unset, autocomplete falls back to top product name matches from /api/search/v2.
    /// </summary>
    public string? SaytApiKey { get; set; }

    /// <summary>
    /// When true, write tools (create/update/add/remove shopping list items) are omitted from the MCP server.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>
    /// Refresh the anonymous session token when fewer than this many minutes remain before expiry.
    /// </summary>
    public int TokenRefreshBufferMinutes { get; set; } = 60;

    public static string GetDefaultDataDir()
    {
        var envDataDir = Environment.GetEnvironmentVariable("SIGA_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return envDataDir.Trim();
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetEnvironmentVariable("HOME")
                   ?? Environment.GetEnvironmentVariable("USERPROFILE")
                   ?? ".";
        }

        return Path.Combine(home, ".continente-siga-mcp");
    }

    public static string GetDefaultSessionFilePath()
        => Path.Combine(GetDefaultDataDir(), "session.json");
}
