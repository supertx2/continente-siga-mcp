using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContinenteSiga.McpServer.Auth;

internal static partial class OAuthAuthorizePageHtml
{
    public static string Render(
        OAuthAuthorizeTransaction txn,
        bool showServerSessionOption,
        bool serverSessionRequiresApiKey,
        SigaSessionStatus? serverSessionStatus,
        string? acceptLanguage = null)
    {
        var defaultLang = LanguageDetection.DetectLanguage(acceptLanguage);
        var hasActiveServerSession = showServerSessionOption && serverSessionStatus is { IsPersonalAccount: true, IsAuthenticated: true };
        var serverExpiryIso = serverSessionStatus?.ExpiresAtUtc?.ToString("O") ?? string.Empty;
        var callbackDisplay = FormatCallbackDisplay(txn.RedirectUri);

        var serverSessionBlock = hasActiveServerSession
            ? $$"""
            <section class="card">
              <h2 data-i18n="quickTitle">Quick Connect (Server Owner)</h2>
              <p id="serverSessionMeta" class="subtitle" style="margin-bottom:12px;"></p>
              {{(serverSessionRequiresApiKey
                  ? """<label for="ownerApiKey" data-i18n="ownerKeyLabel">MCP_API_KEY (required for server session shortcut):</label><input id="ownerApiKey" type="password" placeholder="MCP_API_KEY" style="margin-bottom:10px;" />"""
                  : "")}}
              <button id="useServerSessionBtn" class="btn secondary" type="button" data-i18n="quickBtn">Approve Using Active Server Session</button>
              <div id="serverMsg" class="msg"></div>
            </section>
            """
            : string.Empty;

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["__HTML_LANG__"] = defaultLang == "pt" ? "pt-PT" : "en",
            ["__DEFAULT_LANG__"] = defaultLang,
            ["__CLIENT_NAME__"] = WebUtility.HtmlEncode(txn.ClientName),
            ["__CLIENT_NAME_JS__"] = JsonSerializer.Serialize(txn.ClientName),
            ["__CALLBACK_DISPLAY__"] = WebUtility.HtmlEncode(callbackDisplay),
            ["__TXN_ID__"] = WebUtility.HtmlEncode(txn.TransactionId),
            ["__LOGIN_URL__"] = WebUtility.HtmlEncode(txn.LoginUrl),
            ["__SERVER_EXPIRY_ISO__"] = WebUtility.HtmlEncode(serverExpiryIso),
            ["__SERVER_SESSION_BLOCK__"] = serverSessionBlock
        };

        // Single-pass replacement prevents user-controlled placeholders from expanding other template tokens
        return PlaceholderRegex().Replace(Template, match =>
            replacements.TryGetValue(match.Value, out var value) ? value : match.Value);
    }

    private static string FormatCallbackDisplay(string redirectUri)
    {
        if (Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri))
        {
            return uri.IsDefaultPort
                ? $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath}"
                : $"{uri.Scheme}://{uri.Host}:{uri.Port}{uri.AbsolutePath}";
        }

        return redirectUri;
    }

    [GeneratedRegex("__[A-Z0-9_]+__", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    private const string Template = """
<!DOCTYPE html>
<html lang="__HTML_LANG__">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Authorize Continente Siga MCP</title>
  <style>
    :root {
      --bg: #0f1115;
      --card: #181c24;
      --border: #2a3140;
      --text: #eef2f7;
      --muted: #98a2b3;
      --accent: #e30613;
      --accent-hover: #c50510;
      --input: #11151d;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
      background: var(--bg);
      color: var(--text);
      line-height: 1.5;
      padding: 20px 16px 48px;
    }
    .container { max-width: 560px; margin: 0 auto; }
    header { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; margin-bottom: 18px; }
    .header-left { display: flex; align-items: center; gap: 14px; }
    .badge-logo {
      width: 44px; height: 44px; border-radius: 12px; background: var(--accent);
      display: grid; place-items: center; font-weight: 800; font-size: 20px; color: #fff;
      flex-shrink: 0;
    }
    .lang-toggle {
      display: inline-flex; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; flex-shrink: 0;
    }
    .lang-toggle button {
      background: transparent; color: var(--muted); border: 0; padding: 5px 9px;
      font: inherit; font-size: 0.78rem; font-weight: 600; cursor: pointer;
    }
    .lang-toggle button.active { background: #262e3d; color: var(--text); }
    h1 { margin: 0; font-size: 1.25rem; }
    .subtitle { margin: 2px 0 0; color: var(--muted); font-size: 0.9rem; }
    .callback-pill {
      margin: 0 0 12px;
      font-size: 0.8rem;
      color: var(--muted);
      background: rgba(255, 255, 255, 0.03);
      border: 1px solid var(--border);
      border-radius: 10px;
      padding: 8px 11px;
      word-break: break-all;
    }
    .callback-pill code { color: var(--text); font-family: ui-monospace, SFMono-Regular, Menlo, monospace; }
    .hint {
      margin: 0 0 12px;
      font-size: 0.83rem;
      color: var(--muted);
      background: rgba(255, 255, 255, 0.03);
      border: 1px solid var(--border);
      border-radius: 10px;
      padding: 8px 11px;
    }
    .card {
      background: var(--card); border: 1px solid var(--border); border-radius: 14px;
      padding: 18px; margin-bottom: 16px;
    }
    .card h2 { margin: 0 0 10px; font-size: 1.02rem; }
    .iframe-wrap {
      border-radius: 12px;
      overflow: hidden;
      border: 1px solid var(--border);
      background: #fff;
      min-height: 620px;
    }
    iframe {
      width: 100%;
      height: 640px;
      border: 0;
      display: block;
    }
    label { display: block; font-size: 0.88rem; color: var(--muted); margin-bottom: 6px; }
    input {
      width: 100%; background: var(--input); color: var(--text);
      border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px;
      font: inherit; font-size: 0.94rem;
    }
    input:focus { outline: none; border-color: var(--accent); }
    .btn {
      display: inline-flex; align-items: center; justify-content: center; gap: 8px;
      background: var(--accent); color: #fff; border: 0; border-radius: 10px;
      padding: 10px 16px; font: inherit; font-weight: 600; font-size: 0.92rem;
      cursor: pointer; text-decoration: none;
    }
    .btn:hover { background: var(--accent-hover); }
    .btn:disabled { opacity: 0.55; cursor: not-allowed; }
    .btn.secondary { background: #262e3d; color: var(--text); }
    .btn.secondary:hover { background: #313b4f; }
    .msg { margin-top: 12px; padding: 10px 12px; border-radius: 10px; font-size: 0.9rem; display: none; }
    .msg.ok { display: block; background: rgba(22, 163, 74, 0.14); border: 1px solid rgba(22, 163, 74, 0.4); color: #86efac; }
    .msg.err { display: block; background: rgba(239, 68, 68, 0.14); border: 1px solid rgba(239, 68, 68, 0.4); color: #fca5a5; }
  </style>
</head>
<body>
  <div class="container">
    <header>
      <div class="header-left">
        <div class="badge-logo">C</div>
        <div>
          <h1 id="pageHeading">Connect __CLIENT_NAME__ to Continente Siga</h1>
          <p class="subtitle" data-i18n="subtitle">Sign in below with your Cartão Continente email or phone number, password, and SMS code. You'll be redirected back automatically.</p>
        </div>
      </div>
      <div class="lang-toggle" role="group" aria-label="Language">
        <button id="langEn" type="button">EN</button>
        <button id="langPt" type="button">PT</button>
      </div>
    </header>

    <section class="card">
      <p class="callback-pill"><span data-i18n="callbackLabel">Callback destination:</span> <code>__CALLBACK_DISPLAY__</code></p>
      <p class="hint" data-i18n="securityHint">Loaded directly from login.continente.pt — this server never sees your password. If your password manager doesn't autofill inside embedded frames, paste your credentials directly.</p>
      <div id="oauthMsg" class="msg" style="margin-top:0; margin-bottom:12px;"></div>
      <div class="iframe-wrap">
        <iframe
          id="continenteFrame"
          title="Credenciais Continente"
          src="__LOGIN_URL__"
          allow="publickey-credentials-get *; publickey-credentials-create *">
        </iframe>
      </div>
    </section>

    __SERVER_SESSION_BLOCK__
  </div>

  <script>
    const txnId = "__TXN_ID__";
    const clientName = __CLIENT_NAME_JS__;
    const serverDefaultLang = "__DEFAULT_LANG__";
    const serverExpiryIso = "__SERVER_EXPIRY_ISO__";
    const oauthMsg = document.getElementById('oauthMsg');
    const continenteFrame = document.getElementById('continenteFrame');
    let completing = false;

    const I18N = {
      en: {
        docTitle: 'Authorize Continente Siga MCP',
        heading: (c) => `Connect ${c} to Continente Siga`,
        subtitle: "Sign in below with your Cartão Continente email or phone number, password, and SMS code. You'll be redirected back automatically.",
        callbackLabel: 'Callback destination:',
        securityHint: "Loaded directly from login.continente.pt — this server never sees your password. If your password manager doesn't autofill inside embedded frames, paste your credentials directly.",
        quickTitle: 'Quick Connect (Server Owner)',
        ownerKeyLabel: 'MCP_API_KEY (required for server session shortcut):',
        quickBtn: 'Approve Using Active Server Session',
        serverMeta: (d) => d ? `Active personal session on server (expires ${d}).` : 'Active personal session on server.',
        activating: 'Continente sign-in confirmed — activating your Siga session...',
        redirecting: 'Authorized! Redirecting back to your MCP client...',
        approved: 'Approved! Redirecting back to your MCP client...',
        failedPrefix: 'Failed to activate Continente Siga session: '
      },
      pt: {
        docTitle: 'Autorizar Continente Siga MCP',
        heading: (c) => `Ligar ${c} ao Continente Siga`,
        subtitle: 'Inicie sessão abaixo com o email ou telemóvel da sua conta Cartão Continente, palavra-passe e código SMS. Será redirecionado automaticamente.',
        callbackLabel: 'Destino de retorno (callback):',
        securityHint: 'Carregado diretamente de login.continente.pt — este servidor nunca vê a sua palavra-passe. Se o seu gestor de palavras-passe não preencher automaticamente, cole as credenciais diretamente.',
        quickTitle: 'Ligação Rápida (Administrador do Servidor)',
        ownerKeyLabel: 'MCP_API_KEY (necessária para usar a sessão do servidor):',
        quickBtn: 'Aprovar com Sessão Ativa do Servidor',
        serverMeta: (d) => d ? `Sessão pessoal ativa no servidor (expira em ${d}).` : 'Sessão pessoal ativa no servidor.',
        activating: 'Sessão no Continente confirmada — a ativar a sessão Siga...',
        redirecting: 'Autorizado! A redirecionar para o cliente MCP...',
        approved: 'Aprovado! A redirecionar para o cliente MCP...',
        failedPrefix: 'Falha ao ativar a sessão Continente Siga: '
      }
    };

    function detectInitialLang() {
      const saved = localStorage.getItem('siga_mcp_lang');
      if (saved === 'pt' || saved === 'en') return saved;
      const langs = (navigator.languages && navigator.languages.length ? navigator.languages : [navigator.language || ''])
        .map(l => (l || '').toLowerCase());
      if (langs.some(l => l.startsWith('pt'))) return 'pt';
      return serverDefaultLang === 'pt' ? 'pt' : 'en';
    }

    let currentLang = detectInitialLang();

    function applyLang(lang) {
      currentLang = lang === 'pt' ? 'pt' : 'en';
      const t = I18N[currentLang];
      document.documentElement.lang = currentLang === 'pt' ? 'pt-PT' : 'en';
      document.title = t.docTitle;
      document.getElementById('pageHeading').textContent = t.heading(clientName);
      document.querySelectorAll('[data-i18n]').forEach(el => {
        const key = el.getAttribute('data-i18n');
        if (typeof t[key] === 'string') el.textContent = t[key];
      });
      const metaEl = document.getElementById('serverSessionMeta');
      if (metaEl) {
        const formatted = serverExpiryIso ? new Date(serverExpiryIso).toLocaleString(currentLang === 'pt' ? 'pt-PT' : 'en-US') : '';
        metaEl.textContent = t.serverMeta(formatted);
      }
      document.getElementById('langEn').classList.toggle('active', currentLang === 'en');
      document.getElementById('langPt').classList.toggle('active', currentLang === 'pt');
    }

    document.getElementById('langEn').addEventListener('click', () => { localStorage.setItem('siga_mcp_lang', 'en'); applyLang('en'); });
    document.getElementById('langPt').addEventListener('click', () => { localStorage.setItem('siga_mcp_lang', 'pt'); applyLang('pt'); });
    applyLang(currentLang);

    function showMsg(el, text, ok) {
      el.textContent = text;
      el.className = 'msg ' + (ok ? 'ok' : 'err');
    }

    window.addEventListener('message', async (event) => {
      if (event.origin !== 'https://login.continente.pt') return;
      if (continenteFrame && event.source !== continenteFrame.contentWindow) return;
      const data = event.data;
      if (!data || typeof data !== 'object') return;

      if (data.type === 'success' && data.authorization_code && data.code_verifier) {
        if (completing) return;
        completing = true;
        const t = I18N[currentLang];
        showMsg(oauthMsg, t.activating, true);
        try {
          const resp = await fetch('/oauth/authorize/complete', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
              transaction_id: txnId,
              authorization_code: data.authorization_code,
              code_verifier: data.code_verifier
            })
          });
          const res = await resp.json().catch(() => ({}));
          if (!resp.ok || !res.redirect_url) {
            throw new Error(res.error || ('HTTP ' + resp.status));
          }
          showMsg(oauthMsg, t.redirecting, true);
          window.location.href = res.redirect_url;
        } catch (e) {
          completing = false;
          showMsg(oauthMsg, t.failedPrefix + e.message, false);
        }
      }
    });

    const useServerBtn = document.getElementById('useServerSessionBtn');
    if (useServerBtn) {
      const serverMsg = document.getElementById('serverMsg');
      const ownerApiKey = document.getElementById('ownerApiKey');
      useServerBtn.addEventListener('click', async () => {
        serverMsg.className = 'msg';
        useServerBtn.disabled = true;
        try {
          const headers = { 'Content-Type': 'application/json' };
          if (ownerApiKey && ownerApiKey.value.trim()) {
            headers['X-API-Key'] = ownerApiKey.value.trim();
          }
          const resp = await fetch('/oauth/authorize/server-session', {
            method: 'POST',
            headers,
            body: JSON.stringify({ transaction_id: txnId })
          });
          const data = await resp.json().catch(() => ({}));
          if (!resp.ok || !data.redirect_url) {
            throw new Error(data.error || ('HTTP ' + resp.status));
          }
          showMsg(serverMsg, I18N[currentLang].approved, true);
          window.location.href = data.redirect_url;
        } catch (e) {
          showMsg(serverMsg, e.message, false);
          useServerBtn.disabled = false;
        }
      });
    }
  </script>
</body>
</html>
""";
}

internal static class LanguageDetection
{
    public static string DetectLanguage(string? acceptLanguageHeader)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguageHeader)) return "en";

        string? bestLang = null;
        double bestQ = -1;

        foreach (var rawPart in acceptLanguageHeader.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var segments = rawPart.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (segments.Length == 0) continue;

            var tag = segments[0].ToLowerInvariant();
            string? mapped = tag.StartsWith("pt", StringComparison.Ordinal) ? "pt"
                : tag.StartsWith("en", StringComparison.Ordinal) ? "en"
                : null;
            if (mapped is null) continue;

            double q = 1.0;
            for (var i = 1; i < segments.Length; i++)
            {
                if (segments[i].StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(segments[i][2..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
                {
                    q = Math.Clamp(parsed, 0.0, 1.0);
                    break;
                }
            }

            if (q > 0 && q > bestQ)
            {
                bestQ = q;
                bestLang = mapped;
            }
        }

        return bestLang ?? "en";
    }
}
