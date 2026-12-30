<p align="center">
  <img src="assets/icon.svg" width="72" height="72" alt="Continente Siga MCP icon">
</p>

<h1 align="center">Continente Siga MCP</h1>

<p align="center">
  <a href="https://github.com/supertx2/continente-siga-mcp/actions/workflows/ci.yml"><img src="https://github.com/supertx2/continente-siga-mcp/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://www.npmjs.com/package/continente-siga-mcp"><img src="https://img.shields.io/npm/v/continente-siga-mcp" alt="npm"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT"></a>
</p>

An open-source [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) server for the **Continente Siga** mobile app. Manage shopping lists that **sync live to your phone for in-store trips**, check real-time prices for your specific store, browse **Produtos frequentes**, **Minhas oportunidades**, and **Cartão Continente coupons** — with **no browser/Chromium**, **zero stored passwords**, and **native MCP OAuth 2.1** for both local and remote/mobile AI clients.

> **Unofficial.** This project is independent of Continente and MC Sonae. It is not affiliated with or endorsed by Continente, and may stop working if upstream APIs change.

---

## Highlights

- **Syncs directly to your phone's Continente Siga app:** Add or remove items in chat and walk into the store with your updated list on your phone.
- **Zero browser, pure JSON API:** Built on .NET 10 — no 150 MB Playwright/Chromium download, no fragile DOM scraping, ~100 ms responses, runs effortlessly on a Raspberry Pi or 256 MB container.
- **Zero stored passwords:** Sign-in goes straight to `https://login.continente.pt` via OAuth2 PKCE (S256). This server **never sees or stores your password or SMS code** — only a temporary ~13.3-day session JWT (saved with `0600` permissions).
- **Works on local AND remote/mobile AI clients:** Supports both **`stdio`** (`npx -y continente-siga-mcp`) and **Streamable HTTP (`/mcp`) + native MCP OAuth 2.1** (Claude Web/Mobile, ChatGPT, Antigravity, Open WebUI, n8n — with isolated per-user sessions!).
- **Strict safety guardrail:** Read/manage shopping lists, catalog prices, offers, and coupons only. Zero Continente Pay, self-scan checkout, or payment endpoints — plus optional **read-only mode** (`SIGA_READ_ONLY=1`).

## How does this compare to [`continente-mcp`](https://github.com/andredelgado/continente-mcp)?

They are **complementary** projects targeting different Continente platforms:

| | **Continente Siga MCP** (this project) | [`andredelgado/continente-mcp`](https://github.com/andredelgado/continente-mcp) |
|---|---|---|
| **Target** | **Continente Siga mobile app** (in-store shopping lists synced to your phone, store-specific pricing, *Produtos frequentes*, *Minhas oportunidades*, coupons) | **Continente.pt website** (online delivery cart, past online orders, product nutrition/allergen labels, EntregaZero) |
| **Engine** | Direct REST JSON API (.NET 10, zero browser) | Playwright / Chromium + HTML parsing (Node.js) |
| **Transports** | **`stdio` + Streamable HTTP (`/mcp`) with OAuth 2.1** (works on web/mobile/self-hosted + local) | Local `stdio` only |
| **Credentials** | **Zero passwords stored** (PKCE sign-in on `login.continente.pt`; re-auth every ~13.3 days) | Email + password stored locally for automatic Playwright re-login |

---

## Quick Install

### Option A — Local (`stdio` via `npx`, no .NET SDK required)

First launch downloads and SHA-256-verifies the native binary for your OS into `~/.continente-siga-mcp/bin/`. Product search works immediately without signing in.

| Client | How |
|---|---|
| **Claude Desktop** | Download [**continente-siga-mcp.mcpb**](https://github.com/supertx2/continente-siga-mcp/releases/latest/download/continente-siga-mcp.mcpb) and open it |
| **Claude Code** | `claude mcp add --scope user continente-siga -- npx -y continente-siga-mcp` |
| **VS Code** | [![Install in VS Code](https://img.shields.io/badge/VS_Code-Install_server-0098FF?logo=visualstudiocode&logoColor=white)](https://vscode.dev/redirect/mcp/install?name=continente-siga&config=%7B%22type%22%3A%22stdio%22%2C%22command%22%3A%22npx%22%2C%22args%22%3A%5B%22-y%22%2C%22continente-siga-mcp%22%5D%7D) |
| **Cursor** | [![Add to Cursor](https://cursor.com/deeplink/mcp-install-dark.svg)](https://cursor.com/en/install-mcp?name=continente-siga&config=eyJjb21tYW5kIjoibnB4IiwiYXJncyI6WyIteSIsImNvbnRpbmVudGUtc2lnYS1tY3AiXX0=) |
| **LM Studio** | [![Add to LM Studio](https://files.lmstudio.ai/deeplink/mcp-install-dark.svg)](https://lmstudio.ai/install-mcp?name=continente-siga&config=eyJjb21tYW5kIjoibnB4IiwiYXJncyI6WyIteSIsImNvbnRpbmVudGUtc2lnYS1tY3AiXX0%3D) |
| **Codex CLI** | `codex mcp add continente-siga -- npx -y continente-siga-mcp` |
| **Gemini CLI** | `gemini mcp add -s user continente-siga npx -- -y continente-siga-mcp` |
| **.NET 10 (`dnx`)** | `dnx ContinenteSiga.McpServer --yes -- stdio` |
| **Other clients & remote** | [Full client setup guide](docs/clients.md) · [Self-hosting HTTP + OAuth 2.1](docs/hosting.md) |

**Using a coding agent** (Claude Code, Codex, Cursor, Antigravity)? Paste this in chat:

```text
Install and configure Continente Siga MCP for this client. Add a local stdio server
named continente-siga that runs npx -y continente-siga-mcp. Keep my existing MCP
servers and settings. Do not ask for my Continente password. Once connected, call
get_session_status, and if I am not signed in with my personal account, tell me to
run npx -y continente-siga-mcp login in a terminal.
```

#### Connect your Cartão Continente account (local)

```sh
npx -y continente-siga-mcp login
```

This starts a temporary local page on `127.0.0.1`, opens Continente's official login form in your browser (email/phone + password + SMS code go straight to `login.continente.pt`), saves the ~13.3-day session JWT with `0600` permissions in `~/.continente-siga-mcp/session.json`, and exits automatically.

### Option B — Remote / Self-Hosted (Docker + Streamable HTTP + OAuth 2.1)

For **Claude Web/Mobile**, **ChatGPT**, **Antigravity**, **Open WebUI**, or a **shared family server** where each user clicks **Authenticate** with their own Cartão Continente account:

```sh
cp .env.example .env
# Set MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com (behind Caddy / Traefik / Cloudflare Tunnel)
docker compose up -d
```

Then add `https://siga-mcp.yourdomain.com/mcp` to your MCP client and click **Authenticate**. See [docs/hosting.md](docs/hosting.md) for reverse-proxy examples.

---

## What You Can Ask

> *"Procura leite meio-gordo e compara os preços por litro na minha loja de referência."*
>
> *"Adiciona arroz, ovos e azeite à minha lista de compras — usa os meus produtos frequentes."*
>
> *"Que promoções tenho nas Minhas Oportunidades e que cupões do Cartão Continente estão ativos esta semana?"*

Built-in MCP prompts & matching skills (`skills/`):
- **`shopping-list-planner`** — builds or updates your weekly in-store list using frequent items, offers, and store totals.
- **`promo-hunter`** — cross-references discounted frequent items, personalized opportunities, and active coupons.

---

## Privacy & Security Summary

- **Never stores passwords:** Only the temporary Continente Siga Bearer JWT (~13.3 days) is stored locally with `0600` permissions (`~/.continente-siga-mcp/session.json`). Re-signing in every ~2 weeks is an intentional security trade-off so your password never sits on disk.
- **No payment or checkout scope:** Only shopping lists, catalog search, frequent items, opportunities, coupons, and reference stores are implemented.
- **Read-only mode:** Set `SIGA_READ_ONLY=1` (or pass `--read-only`) to hide all four list-modification tools.
- **Safe defaults:** `/login` and `/login/api/*` are disabled unless `MCP_API_KEY` is explicitly configured (or `MCP_AUTH_MODE=none` for local dev).

---

## Documentation

- [Clients setup guide](docs/clients.md) — Claude Desktop/Web/Mobile, Claude Code, ChatGPT, Antigravity, Cursor, VS Code, Codex, Gemini CLI, Open WebUI
- [Tool & prompt reference](docs/tools.md) — all 13 tools, annotations, inputs, and 2 prompts
- [Configuration & CLI](docs/configuration.md) — CLI subcommands, environment variables, read-only mode, stored files
- [Self-hosting & OAuth 2.1](docs/hosting.md) — Docker, Caddy, Traefik, Cloudflare Tunnel, multi-user vs. single-user
- [Troubleshooting](docs/troubleshooting.md) — common errors and fixes
- [Stability policy](docs/stability.md) · [Contributing](CONTRIBUTING.md) · [Security policy](SECURITY.md) · [Changelog](CHANGELOG.md)

## License

[MIT](LICENSE)
