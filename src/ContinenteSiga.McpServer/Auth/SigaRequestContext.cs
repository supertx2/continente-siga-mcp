namespace ContinenteSiga.McpServer.Auth;

/// <summary>
/// Holds an optional per-request Continente Siga Bearer token (set when an MCP client authenticates via OAuth 2.1).
/// When unset, <see cref="SigaAuthHandler"/> falls back to the server's default <see cref="ISigaSessionStore"/>.
/// </summary>
public interface ISigaRequestContext
{
    string? AccessToken { get; }

    IDisposable BeginScope(string accessToken);
}

public sealed class SigaRequestContext : ISigaRequestContext
{
    private static readonly AsyncLocal<string?> CurrentToken = new();

    public string? AccessToken => CurrentToken.Value;

    public IDisposable BeginScope(string accessToken)
    {
        var previous = CurrentToken.Value;
        CurrentToken.Value = accessToken;
        return new ScopeReset(previous);
    }

    private sealed class ScopeReset(string? previous) : IDisposable
    {
        public void Dispose() => CurrentToken.Value = previous;
    }
}
