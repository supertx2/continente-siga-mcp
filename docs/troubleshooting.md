# Troubleshooting

## Personal session expired (~13.3 days)

**Symptom:** Tools return an error saying your personal Cartão Continente session expired, and the server refuses to fall back to anonymous mode.

**Why:** Because this server never stores your Continente password, Continente Siga's ~13.3-day Bearer JWT must be refreshed via interactive sign-in when it expires. The server deliberately refuses silent anonymous fallback so you don't accidentally edit an un-synced anonymous list.

**Fix:**
- **Local (`npx` / Claude Desktop / Cursor / VS Code):** Run `npx -y continente-siga-mcp login` in a terminal. The running MCP server hot-reloads `session.json` automatically — no restart needed.
- **Remote OAuth 2.1:** Click **Authenticate** again in your MCP client.
- **Single-user `/login`:** Open `https://<your-domain>/login`, unlock with `MCP_API_KEY`, and sign in again.

## `/login` returns `403 Forbidden`

By design, `/login` and `/login/api/*` are disabled whenever `MCP_AUTH_MODE=oauth` or `MCP_API_KEY` is unset in `dual`/`apikey` mode.
- For local use, run `npx -y continente-siga-mcp login`.
- For remote single-user `/login`, set a strong `MCP_API_KEY` in `.env` and restart.

## OAuth 2.1 fails behind a reverse proxy or Cloudflare Tunnel

Check `curl -s https://siga-mcp.yourdomain.com/.well-known/oauth-authorization-server`.
If `issuer` or `authorization_endpoint` shows `http://localhost:8080` instead of your public HTTPS domain, set:

```dotenv
MCP_PUBLIC_URL=https://siga-mcp.yourdomain.com
```

The server intentionally ignores `X-Forwarded-Host` to prevent OAuth metadata poisoning.

## Password manager doesn't autofill inside the Continente login frame

Browser password managers sometimes disable autofill inside cross-origin frames (`login.continente.pt`). Copy/paste your email or phone number and password directly into the frame, or use your browser's manual fill shortcut.

## `session.json` corrupted error

If `session.json` was manually edited and has invalid JSON, the server refuses to overwrite it automatically. Either fix the JSON syntax, remove `~/.continente-siga-mcp/session.json`, or run `npx -y continente-siga-mcp login` to replace it cleanly.

## Headless Linux machine (no browser for `login`)

Run:
```sh
npx -y continente-siga-mcp login --no-browser
```
Forward the printed `127.0.0.1:<port>` over SSH (`ssh -L <port>:127.0.0.1:<port> user@host`) and open the URL in your local browser.
