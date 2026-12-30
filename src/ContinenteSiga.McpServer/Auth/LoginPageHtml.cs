namespace ContinenteSiga.McpServer.Auth;

internal static class LoginPageHtml
{
    public static string Render(bool requiresApiKey, string? acceptLanguage = null)
    {
        var defaultLang = LanguageDetection.DetectLanguage(acceptLanguage);
        return Template
            .Replace("__HTML_LANG__", defaultLang == "pt" ? "pt-PT" : "en", StringComparison.Ordinal)
            .Replace("__DEFAULT_LANG__", defaultLang, StringComparison.Ordinal)
            .Replace("__API_KEY_CARD_CLASS__", requiresApiKey ? "" : "hidden", StringComparison.Ordinal)
            .Replace("__MAIN_CONTENT_CLASS__", requiresApiKey ? "hidden" : "", StringComparison.Ordinal)
            .Replace("__REQUIRES_API_KEY__", requiresApiKey ? "true" : "false", StringComparison.Ordinal)
            .Replace("__LOGIN_URL__", $"https://login.continente.pt/user-register?clientId={SigaPkceLoginService.ContinenteClientId}", StringComparison.Ordinal);
    }

    private const string Template = """
<!DOCTYPE html>
<html lang="__HTML_LANG__">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Continente Siga MCP — Account Sign-In</title>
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
    header { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; margin-bottom: 20px; }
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
    h1 { margin: 0; font-size: 1.28rem; }
    .subtitle { margin: 2px 0 0; color: var(--muted); font-size: 0.9rem; }
    .hint {
      margin: 10px 0 0;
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
    .status-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
    .pill {
      display: inline-flex; align-items: center; gap: 6px; padding: 4px 10px;
      border-radius: 999px; font-size: 0.82rem; font-weight: 600;
    }
    .pill.ok { background: rgba(22, 163, 74, 0.16); color: #4ade80; }
    .pill.warn { background: rgba(217, 119, 6, 0.16); color: #fbbf24; }
    .pill.err { background: rgba(239, 68, 68, 0.16); color: #f87171; }
    .meta { color: var(--muted); font-size: 0.88rem; margin-top: 8px; }
    .iframe-wrap {
      border-radius: 12px;
      overflow: hidden;
      border: 1px solid var(--border);
      background: #fff;
      margin-top: 12px;
    }
    iframe {
      width: 100%;
      height: 640px;
      border: 0;
      display: block;
    }
    label { display: block; font-size: 0.88rem; color: var(--muted); margin-bottom: 6px; }
    input, textarea {
      width: 100%; background: var(--input); color: var(--text);
      border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px;
      font: inherit; font-size: 0.94rem;
    }
    textarea { min-height: 82px; resize: vertical; font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: 0.84rem; }
    input:focus, textarea:focus { outline: none; border-color: var(--accent); }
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
    .row { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; }
    .msg { margin-top: 12px; padding: 10px 12px; border-radius: 10px; font-size: 0.9rem; display: none; }
    .msg.ok { display: block; background: rgba(22, 163, 74, 0.14); border: 1px solid rgba(22, 163, 74, 0.4); color: #86efac; }
    .msg.err { display: block; background: rgba(239, 68, 68, 0.14); border: 1px solid rgba(239, 68, 68, 0.4); color: #fca5a5; }
    details summary { cursor: pointer; color: var(--muted); font-size: 0.9rem; }
    .hidden { display: none !important; }
    code { background: rgba(255,255,255,0.07); padding: 2px 6px; border-radius: 6px; font-size: 0.85em; }
  </style>
</head>
<body>
  <div class="container">
    <header>
      <div class="header-left">
        <div class="badge-logo">C</div>
        <div>
          <h1 data-i18n="heading">Continente Siga MCP — Account Sign-In</h1>
          <p class="subtitle" data-i18n="subtitle">Refresh the server's personal Cartão Continente session (valid ~13.3 days).</p>
        </div>
      </div>
      <div class="lang-toggle" role="group" aria-label="Language">
        <button id="langEn" type="button">EN</button>
        <button id="langPt" type="button">PT</button>
      </div>
    </header>

    <section id="apiKeyCard" class="card __API_KEY_CARD_CLASS__">
      <h2 data-i18n="accessTitle">Server Access</h2>
      <p class="subtitle" style="margin-bottom:12px;" data-i18n="accessDesc">Enter your MCP_API_KEY to view status and sign in.</p>
      <div class="row">
        <input id="apiKeyInput" type="password" placeholder="MCP_API_KEY" style="flex:1; min-width:220px;" />
        <button id="unlockBtn" class="btn" type="button" data-i18n="unlockBtn">Unlock</button>
      </div>
      <div id="unlockMsg" class="msg"></div>
    </section>

    <div id="mainContent" class="__MAIN_CONTENT_CLASS__">
      <section class="card">
        <div class="status-row">
          <h2 style="margin:0;" data-i18n="statusTitle">Current Session Status</h2>
          <span id="statusPill" class="pill warn">Checking...</span>
        </div>
        <div id="statusMeta" class="meta">Loading session details...</div>
      </section>

      <section class="card">
        <div class="status-row">
          <h2 style="margin:0;" data-i18n="signInTitle">Sign In with Cartão Continente</h2>
          <button id="showLoginBtn" class="btn" type="button" data-i18n="openFormBtn">Open Sign-In Form</button>
        </div>
        <p class="hint" data-i18n="securityHint">Loaded directly from login.continente.pt — this server never sees your password. If your password manager doesn't autofill inside embedded frames, paste your credentials directly.</p>
        <div id="pkceMsg" class="msg"></div>
        <div id="iframeWrap" class="iframe-wrap hidden">
          <iframe
            id="continenteFrame"
            title="Credenciais Continente"
            allow="publickey-credentials-get *; publickey-credentials-create *">
          </iframe>
        </div>
      </section>

      <section class="card">
        <details>
          <summary data-i18n="advancedSummary">Advanced: Import Bearer JWT or session.json manually</summary>
          <div style="margin-top:12px;">
            <label for="manualInput" data-i18n="manualLabel">Paste a Bearer JWT or full session.json:</label>
            <textarea id="manualInput" placeholder='eyJ... or {"installation_id":"...","token":{"access_token":"..."}}'></textarea>
            <div class="row" style="margin-top:10px;">
              <button id="importBtn" class="btn secondary" type="button" data-i18n="saveTokenBtn">Save Token</button>
            </div>
            <div id="manualMsg" class="msg"></div>
          </div>
        </details>
      </section>
    </div>
  </div>

  <script>
    const requiresApiKey = __REQUIRES_API_KEY__;
    const serverDefaultLang = "__DEFAULT_LANG__";
    const loginUrl = "__LOGIN_URL__";
    let apiKey = sessionStorage.getItem('siga_mcp_api_key') || '';
    let completing = false;
    let lastStatus = null;
    let formOpened = false;

    const I18N = {
      en: {
        docTitle: 'Continente Siga MCP — Account Sign-In',
        heading: 'Continente Siga MCP — Account Sign-In',
        subtitle: "Refresh the server's personal Cartão Continente session (valid ~13.3 days).",
        accessTitle: 'Server Access',
        accessDesc: 'Enter your MCP_API_KEY to view status and sign in.',
        unlockBtn: 'Unlock',
        enterApiKey: 'Please enter your MCP_API_KEY.',
        invalidApiKey: 'Invalid API key.',
        statusTitle: 'Current Session Status',
        checking: 'Checking...',
        loadingMeta: 'Loading session details...',
        pillActive: 'Personal Account Active',
        pillExpiring: 'Personal Account (Expiring Soon)',
        pillExpired: 'Personal Account Expired',
        pillAnon: 'Anonymous Session',
        pillNone: 'Not Signed In',
        modeLabel: 'Mode: ',
        expiresLabel: 'Expires: ',
        daysRemaining: (d) => `${d} days remaining`,
        envOverrideNote: 'Note: SIGA_ACCESS_TOKEN env var is currently overriding session.json.',
        signInTitle: 'Sign In with Cartão Continente',
        openFormBtn: 'Open Sign-In Form',
        reloadFormBtn: 'Reload Sign-In Form',
        securityHint: "Loaded directly from login.continente.pt — this server never sees your password. If your password manager doesn't autofill inside embedded frames, paste your credentials directly.",
        savingSession: 'Continente sign-in confirmed — saving your personal Siga session...',
        signedInOk: 'Signed in! Your personal Cartão Continente session is saved and active immediately.',
        failedPrefix: 'Failed to activate Continente Siga session: ',
        advancedSummary: 'Advanced: Import Bearer JWT or session.json manually',
        manualLabel: 'Paste a Bearer JWT or full session.json:',
        saveTokenBtn: 'Save Token',
        pasteTokenErr: 'Please paste a JWT or session JSON.',
        tokenSavedOk: 'Session token saved and active immediately.'
      },
      pt: {
        docTitle: 'Continente Siga MCP — Iniciar Sessão',
        heading: 'Continente Siga MCP — Iniciar Sessão',
        subtitle: 'Renove a sessão pessoal do Cartão Continente neste servidor (válida ~13,3 dias).',
        accessTitle: 'Acesso ao Servidor',
        accessDesc: 'Introduza a sua MCP_API_KEY para ver o estado e iniciar sessão.',
        unlockBtn: 'Desbloquear',
        enterApiKey: 'Por favor, introduza a sua MCP_API_KEY.',
        invalidApiKey: 'Chave API inválida.',
        statusTitle: 'Estado Atual da Sessão',
        checking: 'A verificar...',
        loadingMeta: 'A carregar detalhes da sessão...',
        pillActive: 'Conta Pessoal Ativa',
        pillExpiring: 'Conta Pessoal (A Expirar em Breve)',
        pillExpired: 'Conta Pessoal Expirada',
        pillAnon: 'Sessão Anónima',
        pillNone: 'Sem Sessão Iniciada',
        modeLabel: 'Modo: ',
        expiresLabel: 'Expira em: ',
        daysRemaining: (d) => `${d} dias restantes`,
        envOverrideNote: 'Nota: a variável SIGA_ACCESS_TOKEN está a sobrepor-se ao ficheiro session.json.',
        signInTitle: 'Iniciar Sessão com Cartão Continente',
        openFormBtn: 'Abrir Formulário',
        reloadFormBtn: 'Recarregar Formulário',
        securityHint: 'Carregado diretamente de login.continente.pt — este servidor nunca vê a sua palavra-passe. Se o seu gestor de palavras-passe não preencher automaticamente, cole as credenciais diretamente.',
        savingSession: 'Sessão no Continente confirmada — a guardar a sessão Siga...',
        signedInOk: 'Sessão iniciada! A sua sessão pessoal Cartão Continente foi guardada e está ativa.',
        failedPrefix: 'Falha ao ativar a sessão Continente Siga: ',
        advancedSummary: 'Avançado: Importar Bearer JWT ou session.json manualmente',
        manualLabel: 'Cole um Bearer JWT ou o session.json completo:',
        saveTokenBtn: 'Guardar Token',
        pasteTokenErr: 'Por favor, cole um JWT ou JSON de sessão.',
        tokenSavedOk: 'Token de sessão guardado e ativo imediatamente.'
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

    const apiKeyCard = document.getElementById('apiKeyCard');
    const mainContent = document.getElementById('mainContent');
    const apiKeyInput = document.getElementById('apiKeyInput');
    const unlockBtn = document.getElementById('unlockBtn');
    const unlockMsg = document.getElementById('unlockMsg');
    const statusPill = document.getElementById('statusPill');
    const statusMeta = document.getElementById('statusMeta');
    const showLoginBtn = document.getElementById('showLoginBtn');
    const iframeWrap = document.getElementById('iframeWrap');
    const continenteFrame = document.getElementById('continenteFrame');
    const pkceMsg = document.getElementById('pkceMsg');
    const manualInput = document.getElementById('manualInput');
    const importBtn = document.getElementById('importBtn');
    const manualMsg = document.getElementById('manualMsg');

    function applyLang(lang) {
      currentLang = lang === 'pt' ? 'pt' : 'en';
      const t = I18N[currentLang];
      document.documentElement.lang = currentLang === 'pt' ? 'pt-PT' : 'en';
      document.title = t.docTitle;
      document.querySelectorAll('[data-i18n]').forEach(el => {
        const key = el.getAttribute('data-i18n');
        if (typeof t[key] === 'string') el.textContent = t[key];
      });
      showLoginBtn.textContent = formOpened ? t.reloadFormBtn : t.openFormBtn;
      if (lastStatus) {
        renderStatus(lastStatus);
      } else {
        statusPill.textContent = t.checking;
        statusMeta.textContent = t.loadingMeta;
      }
      document.getElementById('langEn').classList.toggle('active', currentLang === 'en');
      document.getElementById('langPt').classList.toggle('active', currentLang === 'pt');
    }

    document.getElementById('langEn').addEventListener('click', () => { localStorage.setItem('siga_mcp_lang', 'en'); applyLang('en'); });
    document.getElementById('langPt').addEventListener('click', () => { localStorage.setItem('siga_mcp_lang', 'pt'); applyLang('pt'); });

    function showMsg(el, text, ok) {
      el.textContent = text;
      el.className = 'msg ' + (ok ? 'ok' : 'err');
    }

    function clearMsg(el) {
      el.className = 'msg';
      el.textContent = '';
    }

    async function apiFetch(path, options = {}) {
      const headers = Object.assign({ 'Content-Type': 'application/json' }, options.headers || {});
      if (apiKey) headers['X-API-Key'] = apiKey;
      const resp = await fetch(path, Object.assign({}, options, { headers }));
      const data = await resp.json().catch(() => ({}));
      if (!resp.ok) {
        const msg = data.error || data.detail || ('HTTP ' + resp.status);
        const err = new Error(msg);
        err.status = resp.status;
        throw err;
      }
      return data;
    }

    function renderStatus(s) {
      lastStatus = s;
      const t = I18N[currentLang];
      if (s.is_personal_account && s.is_authenticated) {
        statusPill.textContent = s.is_expiring_soon ? t.pillExpiring : t.pillActive;
        statusPill.className = 'pill ' + (s.is_expiring_soon ? 'warn' : 'ok');
      } else if (s.is_personal_account && s.is_expired) {
        statusPill.textContent = t.pillExpired;
        statusPill.className = 'pill err';
      } else if (s.mode === 'anonymous' && s.is_authenticated) {
        statusPill.textContent = t.pillAnon;
        statusPill.className = 'pill warn';
      } else {
        statusPill.textContent = t.pillNone;
        statusPill.className = 'pill err';
      }

      const parts = [t.modeLabel + s.mode];
      if (s.expires_at_utc) {
        const dt = new Date(s.expires_at_utc);
        const locale = currentLang === 'pt' ? 'pt-PT' : 'en-US';
        const days = s.remaining_hours != null ? t.daysRemaining((s.remaining_hours / 24).toFixed(1)) : '';
        parts.push(t.expiresLabel + dt.toLocaleString(locale) + (days ? ' (' + days + ')' : ''));
      }
      if (s.mode === 'env_override') {
        parts.push(t.envOverrideNote);
      }
      statusMeta.textContent = parts.join(' • ');
    }

    async function loadStatus() {
      const s = await apiFetch('/login/api/status');
      renderStatus(s);
      if (requiresApiKey) {
        apiKeyCard.classList.add('hidden');
        mainContent.classList.remove('hidden');
      }
    }

    applyLang(currentLang);

    unlockBtn.addEventListener('click', async () => {
      clearMsg(unlockMsg);
      apiKey = apiKeyInput.value.trim();
      if (!apiKey) {
        showMsg(unlockMsg, I18N[currentLang].enterApiKey, false);
        return;
      }
      try {
        await loadStatus();
        sessionStorage.setItem('siga_mcp_api_key', apiKey);
      } catch (e) {
        apiKey = '';
        sessionStorage.removeItem('siga_mcp_api_key');
        showMsg(unlockMsg, e.message || I18N[currentLang].invalidApiKey, false);
      }
    });

    apiKeyInput.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') unlockBtn.click();
    });

    showLoginBtn.addEventListener('click', () => {
      clearMsg(pkceMsg);
      completing = false;
      formOpened = true;
      continenteFrame.src = loginUrl;
      iframeWrap.classList.remove('hidden');
      showLoginBtn.textContent = I18N[currentLang].reloadFormBtn;
    });

    window.addEventListener('message', async (event) => {
      if (event.origin !== 'https://login.continente.pt') return;
      if (continenteFrame && event.source !== continenteFrame.contentWindow) return;
      const data = event.data;
      if (!data || typeof data !== 'object') return;

      if (data.type === 'success' && data.authorization_code && data.code_verifier) {
        if (completing) return;
        completing = true;
        const t = I18N[currentLang];
        showMsg(pkceMsg, t.savingSession, true);
        try {
          const status = await apiFetch('/login/api/pkce/complete', {
            method: 'POST',
            body: JSON.stringify({
              authorization_code: data.authorization_code,
              code_verifier: data.code_verifier
            })
          });
          renderStatus(status);
          iframeWrap.classList.add('hidden');
          continenteFrame.src = 'about:blank';
          showMsg(pkceMsg, t.signedInOk, true);
        } catch (e) {
          completing = false;
          showMsg(pkceMsg, t.failedPrefix + e.message, false);
        }
      }
    });

    importBtn.addEventListener('click', async () => {
      clearMsg(manualMsg);
      const raw = manualInput.value.trim();
      if (!raw) {
        showMsg(manualMsg, I18N[currentLang].pasteTokenErr, false);
        return;
      }
      importBtn.disabled = true;
      try {
        const status = await apiFetch('/login/api/token', {
          method: 'POST',
          body: JSON.stringify({ token: raw })
        });
        renderStatus(status);
        manualInput.value = '';
        showMsg(manualMsg, I18N[currentLang].tokenSavedOk, true);
      } catch (e) {
        showMsg(manualMsg, e.message, false);
      } finally {
        importBtn.disabled = false;
      }
    });

    if (!requiresApiKey || apiKey) {
      loadStatus().catch(() => {
        if (requiresApiKey) {
          apiKey = '';
          sessionStorage.removeItem('siga_mcp_api_key');
          apiKeyCard.classList.remove('hidden');
          mainContent.classList.add('hidden');
        }
      });
    }
  </script>
</body>
</html>
""";
}
