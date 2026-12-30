# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-30

### Added
- **13 MCP tools** for Continente Siga shopping lists (`list_shopping_lists`, `create_shopping_list`, `update_shopping_list`, `get_shopping_list_items`, `add_shopping_list_item`, `remove_shopping_list_item`), catalog search (`search_products`, `autocomplete_products`), personalized offers (`get_frequent_products`, `get_my_opportunities`, `get_coupons`, `get_reference_stores`), and `get_session_status` — all annotated with `Title`, `ReadOnly`, `Destructive`, `Idempotent`, and `OpenWorld`.
- **Dual transport:** Streamable HTTP (`/mcp`) with native **MCP OAuth 2.1** (RFC 9728 / RFC 8414 / RFC 7591 / PKCE S256, multi-user isolated sessions) plus local **`stdio`** transport.
- **Zero-password sign-in:** `continente-siga-mcp login` local loopback CLI flow and OAuth 2.1 `/oauth/authorize` page embedding `https://login.continente.pt` directly — passwords and SMS codes are never seen or stored.
- **Read-only mode** (`SIGA_READ_ONLY=1` / `--read-only`) omitting all 4 shopping list write tools.
- **Built-in MCP prompts & matching skills:** `shopping-list-planner` and `promo-hunter`.
- **Multi-channel distribution:** thin `npx -y continente-siga-mcp` wrapper with SHA-256 verification, multi-arch Docker image (`ghcr.io/supertx2/continente-siga-mcp`), `.mcpb` Claude Desktop extension, NuGet .NET tool (`dnx`), and MCP Registry `server.json`.
- **Security hardening:** private `0600`/`0700` session storage, content-hash hot-reload, strict OAuth 2.1 client/redirect/PKCE checks, rate limiting, security headers (`X-Frame-Options: DENY`, `CSP frame-ancestors 'none'`, `Cache-Control: no-store`), and isolated ephemeral `installation_id` per OAuth user.
