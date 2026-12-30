# Self-Hosting & Remote OAuth 2.1 Guide

Continente Siga MCP includes a full **Streamable HTTP (`/mcp`)** transport and **MCP OAuth 2.1** authorization server (RFC 9728, RFC 8414, RFC 7591, PKCE S256).

This lets you host one lightweight container (~256 MB RAM, zero browser) and connect **Claude Web/Mobile**, **ChatGPT**, **Antigravity**, or **Open WebUI** from anywhere — even sharing the server across family members with **isolated per-user Cartão Continente sessions**.

---

## 1. Recommended Setup: Multi-User OAuth 2.1 (`MCP_AUTH_MODE=oauth`)

1. Copy `.env.example` to `.env`:
   ```sh
   cp .env.example .env
   ```
2. Configure `.env`:
   ```dotenv
   MCP_AUTH_MODE=oauth
   MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com
   MCP_OAUTH_ALLOW_SERVER_SESSION=false
   SIGA_DEFAULT_STORE_ID=15
   ```
   *(In `oauth` mode, `/login` and `/login/api/*` are automatically disabled. Every user authenticates via OAuth 2.1 and receives an isolated ephemeral `installation_id` and session.)*
3. Start the container:
   ```sh
   docker compose up -d
   ```
   By default, `docker-compose.yml` binds only to `127.0.0.1:8080`. Put it behind TLS before exposing it to the internet.

---

## 2. Reverse Proxy Examples

> **Important:** Always set `MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com`. For security, the server intentionally ignores `X-Forwarded-Host` so untrusted headers cannot poison OAuth discovery URLs.

### Caddy

```caddyfile
siga-mcp.yourdomain.com {
    reverse_proxy 127.0.0.1:8080
}
```

### Cloudflare Tunnel

Point your tunnel public hostname `siga-mcp.yourdomain.com` to `http://127.0.0.1:8080` and set `MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com`.

### Nginx

```nginx
server {
    listen 443 ssl http2;
    server_name siga-mcp.yourdomain.com;

    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_buffering off;
    }
}
```

---

## 3. Single-User Mode with `/login` + `MCP_API_KEY`

If you want a private single-user server with static API-key access alongside OAuth 2.1:

```dotenv
MCP_AUTH_MODE=dual
MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com
MCP_API_KEY=<generate with: openssl rand -hex 32>
```

- Connect `/mcp` with `Authorization: Bearer <MCP_API_KEY>` or `X-API-Key: <MCP_API_KEY>` (or OAuth 2.1).
- Visit `https://siga-mcp.yourdomain.com/login` (unlocked with `MCP_API_KEY`) to refresh the server's `session.json` every ~13.3 days.

---

## 4. Security Notes for Hosted Instances

- `/oauth/authorize` shows the exact callback destination (`redirect_uri`) before sign-in, sends strict anti-clickjacking headers (`X-Frame-Options: DENY`, `CSP: frame-ancestors 'none'`), and requires registered `client_id` for non-loopback callbacks.
- `/oauth/*` and `/login/api/*` are rate-limited per IP.
- If you are hosting for other people, be transparent about the trust model: self-hosting or running locally with `npx` is always the gold standard for users who want to audit the code themselves.
