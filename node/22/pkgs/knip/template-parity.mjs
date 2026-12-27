import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

const [project, patched, stock, template] = process.argv.slice(2);
const rows = [];
const originalVersion = JSON.parse(fs.readFileSync(path.join(stock, 'package.json'), 'utf8')).version;
const candidateVersion = JSON.parse(fs.readFileSync(path.join(patched, 'package.json'), 'utf8')).version;
console.log(JSON.stringify({ template, original_version: originalVersion, candidate_version: candidateVersion }));
const backups = new Map();
const put = (name, text) => {
  const file = path.join(project, name);
  if (!backups.has(file)) backups.set(file, fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : null);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, text);
};
const restore = () => {
  for (const [file, text] of backups) {
    if (text === null) fs.rmSync(file, { force: true });
    else fs.writeFileSync(file, text);
  }
  backups.clear();
};
const run = (tool, runtime, mode, cached) => {
  const args = [`${tool}/bin/${runtime === 'bun' ? 'knip-bun.js' : 'knip.js'}`, '--reporter', 'compact'];
  if (mode === 'production') {
    args.push('--config', 'knip.production.json');
    if (template !== 'bun-consumer' && template !== 'nextjs-frontend') args.push('--production');
  }
  if (cached) args.push('--cache', '--cache-location', path.join(project, '.cache', `syntax-proof-${mode}`));
  const result = spawnSync(runtime, args, {
    cwd: project,
    encoding: 'utf8',
    timeout: 30000,
    env: { ...process.env, CI: 'true', NO_COLOR: '1', FORCE_COLOR: '0' },
  });
  assert.ifError(result.error);
  assert.ok(result.status === 0 || result.status === 1, result.stderr);
  return { exit: result.status, stdout: result.stdout, stderr: result.stderr };
};
const parity = (name, mode, expected, absent) => {
  const reference = run(stock, 'node', mode, false);
  for (const [runtime, cached] of [
    ['node', false],
    ['bun', false],
    ['bun', true],
    ['bun', true],
  ]) {
    assert.deepEqual(run(patched, runtime, mode, cached), reference, `${template}: ${name}: ${runtime}: ${cached}`);
  }
  if (expected) {
    assert.equal(reference.exit, 1, reference.stdout);
    assert.ok(reference.stdout.includes(expected), reference.stdout);
  }
  if (absent) assert.ok(!reference.stdout.includes(absent), reference.stdout);
  const row = { template, name, mode, same: true, exit: reference.exit, expected };
  rows.push(row);
  console.log(JSON.stringify(row));
};
try {
  for (const mode of ['repository', 'production']) {
    fs.rmSync(path.join(project, '.cache', `syntax-proof-${mode}`), { recursive: true, force: true });
    parity('baseline-cold', mode);
    parity('baseline-warm', mode);
    put('src/cache-proof-orphan.ts', 'export const CACHE_PROOF_ORPHAN = 1;\n');
    parity('unused-file', mode, 'cache-proof-orphan.ts');
    restore();
    parity('file-removed', mode);
  }
  const entry = template === 'bun-cli' ? 'bin/bun-cli.ts' : 'src/index.ts';
  const relativeImport = template === 'bun-cli' ? '../src/cache-proof-used' : './cache-proof-used';
  put('src/cache-proof-used.ts', 'export const CACHE_PROOF_USED = 1;\nexport const CACHE_PROOF_UNUSED = 2;\n');
  put(
    entry,
    fs.readFileSync(path.join(project, entry), 'utf8') +
      `\nimport { CACHE_PROOF_USED } from '${relativeImport}'; console.log(CACHE_PROOF_USED);\n`,
  );
  parity('unused-export', 'repository', 'CACHE_PROOF_UNUSED');
  put(
    'tests/cache-proof.test.ts',
    "import { CACHE_PROOF_UNUSED } from '../src/cache-proof-used'; console.log(CACHE_PROOF_UNUSED);\n",
  );
  parity('last-user-present', 'repository', undefined, 'CACHE_PROOF_UNUSED');
  fs.unlinkSync(path.join(project, 'tests/cache-proof.test.ts'));
  parity('last-user-deleted', 'repository', 'CACHE_PROOF_UNUSED');
  restore();
  const manifest = JSON.parse(fs.readFileSync(path.join(project, 'package.json'), 'utf8'));
  put(
    'package.json',
    JSON.stringify({
      ...manifest,
      dependencies: { ...manifest.dependencies, 'cache-proof-unused-dependency': '1.0.0' },
    }),
  );
  const dependenciesOff =
    JSON.parse(fs.readFileSync(path.join(project, 'knip.json'), 'utf8')).rules?.dependencies === 'off';
  parity('unused-dependency', 'repository', dependenciesOff ? undefined : 'cache-proof-unused-dependency');
  const revision = spawnSync('git', ['rev-parse', 'HEAD'], { cwd: project, encoding: 'utf8' });
  assert.equal(revision.status, 0, revision.stderr);
  fs.writeFileSync(
    'template-parity.json',
    JSON.stringify(
      {
        tool_head: process.env.GITHUB_SHA,
        template_head: revision.stdout.trim(),
        template,
        original_version: originalVersion,
        candidate_version: candidateVersion,
        rows,
        dependency_reporting_disabled: dependenciesOff,
      },
      null,
      2,
    ) + '\n',
  );
} finally {
  restore();
}
