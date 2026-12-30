#!/usr/bin/env node
import { createHash } from 'node:crypto';
import { chmodSync, existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { spawn, spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const pkgRoot = resolve(__dirname, '..');
const pkg = JSON.parse(readFileSync(join(pkgRoot, 'package.json'), 'utf8'));
const checksumsPath = join(pkgRoot, 'checksums.json');
const checksums = existsSync(checksumsPath)
  ? JSON.parse(readFileSync(checksumsPath, 'utf8'))
  : {};

const REPO = process.env.SIGA_RELEASE_REPO || 'supertx2/continente-siga-mcp';
const VERSION = pkg.version;
const KNOWN_COMMANDS = new Set(['stdio', 'serve', 'login', 'status', 'version', 'help']);

function resolveRid() {
  const { platform, arch } = process;
  if (platform === 'linux' && arch === 'x64') return { rid: 'linux-x64', ext: 'tar.gz', bin: 'continente-siga-mcp' };
  if (platform === 'linux' && arch === 'arm64') return { rid: 'linux-arm64', ext: 'tar.gz', bin: 'continente-siga-mcp' };
  if (platform === 'darwin' && arch === 'arm64') return { rid: 'osx-arm64', ext: 'tar.gz', bin: 'continente-siga-mcp' };
  if (platform === 'darwin' && arch === 'x64') return { rid: 'osx-x64', ext: 'tar.gz', bin: 'continente-siga-mcp' };
  if (platform === 'win32' && arch === 'x64') return { rid: 'win-x64', ext: 'zip', bin: 'continente-siga-mcp.exe' };
  if (platform === 'win32' && arch === 'arm64') return { rid: 'win-arm64', ext: 'zip', bin: 'continente-siga-mcp.exe' };
  throw new Error(`Unsupported platform/architecture: ${platform}/${arch}. Use Docker (ghcr.io/${REPO}) or build from source with .NET 10.`);
}

function getCacheDir() {
  const base = process.env.SIGA_DATA_DIR?.trim() || join(homedir(), '.continente-siga-mcp');
  return join(base, 'bin', `v${VERSION}`);
}

function sha256(buffer) {
  return createHash('sha256').update(buffer).digest('hex');
}

function extractArchive(archivePath, destDir, ext) {
  if (ext === 'tar.gz') {
    const res = spawnSync('tar', ['-xzf', archivePath, '-C', destDir], { stdio: 'inherit' });
    if (res.status !== 0) {
      throw new Error(`Failed to extract ${archivePath} using tar (exit ${res.status}).`);
    }
    return;
  }

  if (ext === 'zip') {
    if (process.platform === 'win32') {
      const res = spawnSync(
        'powershell',
        ['-NoProfile', '-NonInteractive', '-Command', `Expand-Archive -LiteralPath '${archivePath.replace(/'/g, "''")}' -DestinationPath '${destDir.replace(/'/g, "''")}' -Force`],
        { stdio: 'inherit' }
      );
      if (res.status !== 0) {
        throw new Error(`Failed to extract ${archivePath} using PowerShell Expand-Archive (exit ${res.status}).`);
      }
      return;
    }

    const res = spawnSync('unzip', ['-o', archivePath, '-d', destDir], { stdio: 'inherit' });
    if (res.status !== 0) {
      throw new Error(`Failed to extract ${archivePath} using unzip (exit ${res.status}).`);
    }
  }
}

async function ensureBinary() {
  if (process.env.SIGA_BINARY_PATH && existsSync(process.env.SIGA_BINARY_PATH)) {
    return process.env.SIGA_BINARY_PATH;
  }

  const { rid, ext, bin } = resolveRid();
  const cacheDir = getCacheDir();
  const binaryPath = join(cacheDir, bin);

  if (existsSync(binaryPath)) {
    return binaryPath;
  }

  const assetName = `continente-siga-mcp-v${VERSION}-${rid}.${ext}`;
  const expectedHash = checksums[assetName];
  const baseUrl = process.env.SIGA_RELEASE_BASE_URL || `https://github.com/${REPO}/releases/download/v${VERSION}`;
  const downloadUrl = `${baseUrl}/${assetName}`;

  process.stderr.write(`[continente-siga-mcp] Downloading ${assetName} (first run only)...\n`);

  const response = await fetch(downloadUrl, {
    redirect: 'follow',
    headers: { 'User-Agent': `continente-siga-mcp/${VERSION}` }
  });

  if (!response.ok) {
    throw new Error(`Failed to download ${downloadUrl}: HTTP ${response.status} ${response.statusText}`);
  }

  const buffer = Buffer.from(await response.arrayBuffer());
  const actualHash = sha256(buffer);

  if (expectedHash && actualHash !== expectedHash.toLowerCase()) {
    throw new Error(`SHA-256 verification failed for ${assetName}: expected ${expectedHash}, got ${actualHash}`);
  }

  if (!expectedHash && process.env.SIGA_ALLOW_UNVERIFIED_DOWNLOAD !== '1') {
    throw new Error(
      `No bundled SHA-256 checksum for ${assetName}. Refusing to execute an unverified binary (set SIGA_ALLOW_UNVERIFIED_DOWNLOAD=1 only for local dev testing).`
    );
  }

  mkdirSync(cacheDir, { recursive: true, mode: 0o700 });
  const stageDir = join(cacheDir, `.stage-${process.pid}-${Date.now()}`);
  mkdirSync(stageDir, { recursive: true, mode: 0o700 });

  const archivePath = join(stageDir, assetName);
  try {
    writeFileSync(archivePath, buffer);
    extractArchive(archivePath, stageDir, ext);

    const extractedBin = join(stageDir, bin);
    if (!existsSync(extractedBin)) {
      throw new Error(`Extracted archive did not contain expected binary '${bin}'.`);
    }

    if (process.platform !== 'win32') {
      chmodSync(extractedBin, 0o755);
    }

    renameSync(extractedBin, binaryPath);
  } finally {
    rmSync(stageDir, { recursive: true, force: true });
  }

  return binaryPath;
}

function buildForwardedArgs(rawArgs) {
  if (rawArgs.some((a) => a === '--help' || a === '-h' || a === '--version' || a === '-v' || a === '--healthcheck')) {
    return rawArgs;
  }

  const firstPositional = rawArgs.find((a) => !a.startsWith('-'));
  if (!firstPositional || !KNOWN_COMMANDS.has(firstPositional.toLowerCase())) {
    // Default to stdio transport when invoked via npx with no explicit subcommand
    return ['stdio', ...rawArgs];
  }

  return rawArgs;
}

try {
  const binaryPath = await ensureBinary();
  const forwardedArgs = buildForwardedArgs(process.argv.slice(2));

  const child = spawn(binaryPath, forwardedArgs, {
    stdio: 'inherit',
    env: process.env
  });

  const forwardSignal = (signal) => {
    if (!child.killed) {
      child.kill(signal);
    }
  };
  process.on('SIGINT', () => forwardSignal('SIGINT'));
  process.on('SIGTERM', () => forwardSignal('SIGTERM'));

  child.on('exit', (code, signal) => {
    if (signal) {
      process.kill(process.pid, signal);
    } else {
      process.exit(code ?? 0);
    }
  });

  child.on('error', (err) => {
    process.stderr.write(`[continente-siga-mcp] Failed to start binary: ${err.message}\n`);
    process.exit(1);
  });
} catch (err) {
  process.stderr.write(`[continente-siga-mcp] Error: ${err instanceof Error ? err.message : String(err)}\n`);
  process.exit(1);
}
