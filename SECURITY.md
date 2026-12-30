# Security Policy

Continente Siga MCP handles session JWTs and OAuth 2.1 tokens, so security and privacy reports are taken seriously.

## Reporting a Vulnerability

Please report vulnerabilities privately through [GitHub Security Advisories](https://github.com/supertx2/continente-siga-mcp/security/advisories/new) instead of opening a public issue.

Include the affected version, reproduction steps, and impact. **Never include real tokens, `session.json`, `oauth-state.json`, or Cartão Continente account details.**

## Supported Versions

Only the latest released version receives security fixes.

## Scope

- **In scope:** token or session leakage (in tool outputs, logs, or file permissions), OAuth 2.1 bypasses or open redirects, unauthorized shopping list modifications, or unsafe handling of upstream responses.
- **Out of scope:** the security of Continente / MC Sonae services themselves (report those directly to Continente).

## Design Principles

- **Zero stored passwords:** Account sign-in happens directly on `https://login.continente.pt` via OAuth2 PKCE (S256). This server never sees, receives, or stores your email/phone password or SMS MFA code.
- **Private storage:** Persisted session files (`session.json` and `oauth-state.json`) are created atomically with `0600` permissions inside a `0700` directory on Unix.
- **Strict scope guardrail:** Read/manage shopping lists, catalog prices, offers, and coupons only — no Continente Pay, self-scan checkout, or payment endpoints.
- **No silent downgrade:** Personal account sessions never silently fall back to anonymous sessions on expiry.
