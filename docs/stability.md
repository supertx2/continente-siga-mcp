# Stability Policy

Continente Siga MCP follows [Semantic Versioning](https://semver.org/) for its MCP tool and prompt contract.

## Pinned Contract

[`tests/contract/tools.json`](../tests/contract/tools.json) pins:
- Every tool's `name`, `title`, MCP annotations (`readOnly`, `destructive`, `idempotent`, `openWorld`), read-only split (`writeTool`), and parameter names.
- Every prompt's `name` and parameter names.

CI fails automatically if a tool or prompt contract changes without updating `tests/contract/tools.json` intentionally.

## Breaking vs. Non-Breaking Changes

**Breaking (major version bump):**
- Removing or renaming a tool, prompt, or parameter.
- Changing a tool's `readOnly` / `writeTool` boundary in a way that enables writes in read-only mode.
- Removing existing JSON output fields from tool responses.

**Non-breaking (minor or patch version):**
- Adding new tools, prompts, optional parameters, or new JSON output fields.
- Adapting to upstream Continente Siga API changes or minimum `X-APP-VERSION` bumps.
- Improving `ServerInstructions`, tool descriptions, documentation, or security hardening.

## Upstream API Monitoring

A scheduled GitHub Actions workflow ([`.github/workflows/api-check.yml`](../.github/workflows/api-check.yml)) runs every Monday against public signed-out endpoints (`/api/install`, `/api/login/anon`, `/api/search/v2`) and automatically opens an `api-check` issue if Continente Siga changes its API contract.
