# Configuration & CLI

## CLI Commands

```sh
continente-siga-mcp stdio [--read-only]       # Run MCP over stdio (default when invoked via npx)
continente-siga-mcp serve [--read-only]       # Run Streamable HTTP (/mcp) + OAuth 2.1 server
continente-siga-mcp login [--no-browser]      # Open local 127.0.0.1 sign-in page and save session.json
continente-siga-mcp status                    # Show session mode, expiry, store ID, and read-only flag
continente-siga-mcp --healthcheck             # Probe http://127.0.0.1:<port>/health (used by Docker)
continente-siga-mcp --version                 # Print version
continente-siga-mcp --help                    # Print usage
```

*(When using `npx -y continente-siga-mcp` with no command, it automatically runs `stdio`.)*

## Environment Variables

| Variable | Default | Description |
|---|---|---|
| `SIGA_DATA_DIR` | `~/.continente-siga-mcp` | Directory for `session.json` and `oauth-state.json` (Docker defaults to `/app/data`). |
| `SIGA_SESSION_FILE` | `<SIGA_DATA_DIR>/session.json` | Explicit path to the persisted Siga session JSON file. |
| `SIGA_DEFAULT_STORE_ID` | `15` | Default Continente store ID used for pricing lookups. |
| `SIGA_READ_ONLY` | `false` | Set to `1` or `true` (or pass `--read-only`) to omit shopping list write tools (`create_shopping_list`, `update_shopping_list`, `add_shopping_list_item`, `remove_shopping_list_item`). |
| `SIGA_ACCESS_TOKEN` | *(unset)* | Optional explicit Bearer JWT override (skips disk session). |
| `SIGA_INSTALLATION_ID` | *(unset)* | Optional explicit `installation_id` override for anonymous device renewal. |
| `SIGA_SAYT_API_KEY` | *(unset)* | Optional API key for `sayt.continentesiga.com` autocomplete (automatically falls back to `/api/search/v2` when unset). |
| `MCP_TRANSPORT` | `http` *(binary)* / `stdio` *(npx)* | Set to `stdio` to force stdio transport. |
| `MCP_AUTH_MODE` | `dual` | HTTP mode: `dual` (OAuth 2.1 + optional `MCP_API_KEY`), `oauth` (OAuth 2.1 only), `apikey` (API key only), or `none` (unauthenticated local dev only). |
| `MCP_PUBLIC_URL` | *(auto)* | Public HTTPS origin (e.g. `https://siga-mcp.yourdomain.com`) used in OAuth 2.1 discovery metadata behind a reverse proxy. |
| `MCP_API_KEY` | *(unset)* | Static API key enabling `/login` and `/login/api/*` and accepted on `/mcp` in `dual` and `apikey` modes (`Authorization: Bearer` or `X-API-Key`). |
| `MCP_OAUTH_ALLOW_SERVER_SESSION` | `false` | Private single-user shortcut allowing the server owner (with `MCP_API_KEY`) to approve OAuth with the server's active `session.json`. Ignored unless `MCP_API_KEY` is also set. |

## Stored Files & Permissions

By default, all files are stored under `~/.continente-siga-mcp`:

- `session.json` — stores the Continente Siga `installation_id` and temporary Bearer JWT (~13.3 days). **Never stores your email or password.** Written atomically with `0600` permissions inside a `0700` directory on Unix, and hot-reloaded automatically via SHA-256 content hash when updated.
- `oauth-state.json` — created only in HTTP OAuth 2.1 mode; stores dynamically registered MCP clients and active per-user OAuth token mappings (`0600` permissions).
- `bin/v<version>/` — cached SHA-256-verified native binary when running through the `npx` wrapper.

## Read-Only Mode

Enable read-only mode whenever you want an AI assistant to browse prices, frequent items, opportunities, coupons, and your current shopping lists **without** being able to create, rename, add, or remove items:

```sh
SIGA_READ_ONLY=1 npx -y continente-siga-mcp
# or
npx -y continente-siga-mcp --read-only
```
