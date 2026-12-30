# Client Setup Guide

Continente Siga MCP works both **locally (`stdio`)** via `npx` / `.mcpb` / `dnx` / Docker and **remotely (Streamable HTTP `/mcp` + OAuth 2.1)** for web and mobile AI clients.

---

## Remote / Web / Mobile Clients (Streamable HTTP + OAuth 2.1)

Self-host the server with Docker behind HTTPS ([docs/hosting.md](hosting.md)), then connect using your server URL `https://<your-domain>/mcp`:

- **Claude Web & Mobile (Custom Connector):** Settings → Connectors → Add custom connector → paste `https://<your-domain>/mcp` → click **Authenticate** and sign in with your Cartão Continente account.
- **ChatGPT (MCP Connector):** Settings → Connectors / MCP Servers → Add remote server → `https://<your-domain>/mcp` → authenticate via OAuth 2.1.
- **Antigravity / T3 Code:** Add remote Streamable HTTP server `https://<your-domain>/mcp` → click **Authenticate**.
- **Open WebUI:** Admin Settings → External Tools → MCP (Streamable HTTP) → `https://<your-domain>/mcp`.

Each user signs in directly on `https://login.continente.pt` and gets an isolated session.

---

## Local Desktop & IDE Clients (`stdio`)

All `npx` commands require Node.js 20+ (no .NET SDK required). On first launch, the thin wrapper downloads the matching native release binary, verifies its SHA-256 checksum, and caches it under `~/.continente-siga-mcp/bin/`.

### Connect your Cartão Continente account

Product search works immediately without signing in. To sync your phone shopping lists, frequent products, opportunities, and coupons, run:

```sh
npx -y continente-siga-mcp login
```

### Claude Desktop (`.mcpb` Extension)

1. Download [**continente-siga-mcp.mcpb**](https://github.com/supertx2/continente-siga-mcp/releases/latest/download/continente-siga-mcp.mcpb).
2. Double-click it (or **Settings → Extensions → Install Extension…**) and click **Install**.
3. Optionally configure `Default Store ID` or `Read-only mode` in extension settings — no password is ever entered in Claude Desktop.
4. Run `npx -y continente-siga-mcp login` in a terminal to connect your Cartão Continente account.

### Claude Code

```sh
claude mcp add --scope user continente-siga -- npx -y continente-siga-mcp
```

### VS Code

```sh
code --add-mcp '{"name":"continente-siga","type":"stdio","command":"npx","args":["-y","continente-siga-mcp"]}'
```

### Cursor / Antigravity / Generic `mcpServers` JSON

```json
{
  "mcpServers": {
    "continente-siga": {
      "command": "npx",
      "args": ["-y", "continente-siga-mcp"]
    }
  }
}
```

For read-only mode, add `"env": { "SIGA_READ_ONLY": "1" }` (or pass `"--read-only"` in `args`).

### Codex CLI

```sh
codex mcp add continente-siga -- npx -y continente-siga-mcp
```

### Gemini CLI

```sh
gemini mcp add -s user continente-siga npx -- -y continente-siga-mcp
```

### .NET 10 (`dnx`)

If you already have the .NET 10 SDK installed:

```json
{
  "mcpServers": {
    "continente-siga": {
      "command": "dnx",
      "args": ["ContinenteSiga.McpServer", "--yes", "--", "stdio"]
    }
  }
}
```

### Local Docker (`stdio`)

```json
{
  "mcpServers": {
    "continente-siga": {
      "command": "docker",
      "args": ["run", "-i", "--rm", "-v", "continente-siga:/app/data", "ghcr.io/supertx2/continente-siga-mcp:latest", "stdio"]
    }
  }
}
```
