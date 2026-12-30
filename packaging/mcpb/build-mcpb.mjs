#!/usr/bin/env node
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(__dirname, '..', '..');
const stageDir = join(repoRoot, 'build', 'mcpb-stage');
const outFile = join(repoRoot, 'build', 'continente-siga-mcp.mcpb');

const npmPkg = JSON.parse(readFileSync(join(repoRoot, 'packaging', 'npm', 'package.json'), 'utf8'));
const manifest = JSON.parse(readFileSync(join(__dirname, 'manifest.json'), 'utf8'));
manifest.version = npmPkg.version;

rmSync(stageDir, { recursive: true, force: true });
mkdirSync(join(stageDir, 'bin'), { recursive: true });
mkdirSync(join(stageDir, 'assets'), { recursive: true });

writeFileSync(join(stageDir, 'manifest.json'), `${JSON.stringify(manifest, null, 2)}\n`);
cpSync(join(repoRoot, 'packaging', 'npm', 'package.json'), join(stageDir, 'package.json'));
cpSync(join(repoRoot, 'packaging', 'npm', 'checksums.json'), join(stageDir, 'checksums.json'));
cpSync(join(repoRoot, 'packaging', 'npm', 'bin', 'continente-siga-mcp.mjs'), join(stageDir, 'bin', 'continente-siga-mcp.mjs'));
cpSync(join(repoRoot, 'assets', 'icon.png'), join(stageDir, 'assets', 'icon.png'));
cpSync(join(repoRoot, 'skills'), join(stageDir, 'skills'), { recursive: true });
cpSync(join(repoRoot, 'LICENSE'), join(stageDir, 'LICENSE'));
cpSync(join(repoRoot, 'README.md'), join(stageDir, 'README.md'));

const res = spawnSync('npx', ['-y', '@anthropic-ai/mcpb', 'pack', stageDir, outFile], { stdio: 'inherit' });
if (res.status !== 0) {
  process.exit(res.status ?? 1);
}
console.log(`Built ${outFile}`);
