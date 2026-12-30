# Contributing

Contributions, bug reports, and pull requests are welcome!

> **Scope note:** Continente Pay, self-scan checkout, and payment endpoints are intentionally out of scope and will not be accepted.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Optional: Node.js 20+ (to test the thin npm wrapper and `.mcpb` builder) and Docker (to test container builds).

## Local Checks

```bash
# Build & run the full test suite (unit, HTTP security, contract snapshot, skills sync)
dotnet test ContinenteSigaMcp.slnx

# Syntax-check packaging scripts
node --check packaging/npm/bin/continente-siga-mcp.mjs
node --check packaging/mcpb/build-mcpb.mjs

# Optional: verify Docker build
docker build -t continente-siga-mcp:dev .
```

## Project Layout

| Path | Responsibility |
|---|---|
| `src/ContinenteSiga.McpServer/Auth/` | Session storage (`0600`), Continente PKCE login, MCP OAuth 2.1 server, HTML auth pages |
| `src/ContinenteSiga.McpServer/Client/` | Typed REST JSON client and models for Continente Siga |
| `src/ContinenteSiga.McpServer/Cli/` | CLI subcommands (`stdio`, `serve`, `login`, `status`, `--healthcheck`) |
| `src/ContinenteSiga.McpServer/Tools/` | MCP tools split into read/search/personalized/session vs. write tools |
| `src/ContinenteSiga.McpServer/Prompts/` | MCP prompts synchronized with `skills/*/SKILL.md` |
| `packaging/npm/` | Zero-dependency `npx` wrapper verifying release binary SHA-256 checksums |
| `packaging/mcpb/` | Claude Desktop `.mcpb` extension manifest and builder |
| `tests/` | Offline unit tests, `WebApplicationFactory` security tests, and pinned `tests/contract/tools.json` |

## Guidelines

- **Keep the tool contract pinned:** `tests/contract/tools.json` locks every tool's name, title, annotations, parameters, and read-only split. If you intentionally change a tool signature, update `tests/contract/tools.json` and note the change in `CHANGELOG.md`.
- **Keep prompts and skills in sync:** `GuidanceSyncTests` fails if `Prompts/SigaPrompts.cs` drifts from `skills/*/SKILL.md`.
- **Never commit real credentials, tokens, or live captures.** All tests must remain 100% offline using synthetic fixtures.
- Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `docs:`, `chore:`) for PR titles.
