import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { deserialize, serialize } from 'node:v8';
import { pathToFileURL } from 'node:url';

const [patched, stock] = process.argv.slice(2).map(p => path.resolve(p));
const group = process.env.CACHE_TEST_GROUP ?? 'all';
const { FileEntryCache } = await import(pathToFileURL(`${patched}/dist/util/file-entry-cache.js`));
const root = fs.mkdtempSync(path.join(os.tmpdir(), 'cache-parity-'));
let cases = 0;
const put = (file, text) => {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, text);
};
const test = (name, fn) => {
  fn();
  console.log(`ok ${++cases} - ${name}`);
};

try {
  test('empty plugin caches create no directories or shard files', () => {
    for (let i = 0; i < 3; i++) new FileEntryCache(`plugin-${i}`, `${root}/empty-plugins`).reconcile();
    assert.equal(fs.existsSync(`${root}/empty-plugins`), false);
  });
  const source = `${root}/src/a.ts`;
  put(source, 'export const a = 1;\n');
  const cacheRoot = `${root}/cache`;
  const cold = new FileEntryCache('root', cacheRoot);
  cold.getFileDescriptor(source).meta.data = { value: 'original' };
  cold.reconcile();
  const shardDir = `${cacheRoot}/root.shards-v1`;
  const snapshot = () =>
    fs.readdirSync(shardDir).map(n => [n, fs.statSync(`${shardDir}/${n}`, { bigint: true }).mtimeNs]);

  test('directory enumeration errors fall back to an empty cache', () => {
    const original = fs.readdirSync;
    try {
      fs.readdirSync = () => {
        throw Object.assign(new Error('unreadable'), { code: 'EACCES' });
      };
      assert.equal(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).changed, true);
    } finally {
      fs.readdirSync = original;
    }
  });

  test('warm cache preserves data and writes no shard', () => {
    const before = snapshot();
    const warm = new FileEntryCache('root', cacheRoot);
    assert.equal(warm.getFileDescriptor(source).changed, false);
    assert.deepEqual(warm.getFileDescriptor(source).meta.data, { value: 'original' });
    warm.reconcile();
    assert.deepEqual(snapshot(), before);
  });

  test('one source edit writes one shard and persists the new facts', () => {
    const before = snapshot();
    put(source, 'export const a = 12345;\n');
    const changed = new FileEntryCache('root', cacheRoot);
    const fd = changed.getFileDescriptor(source);
    assert.equal(fd.changed, true);
    assert.equal(fd.meta.data, undefined);
    fd.meta.data = { value: 'changed' };
    changed.reconcile();
    assert.equal(snapshot().filter(([n, t], i) => t !== before[i][1]).length, 1);
    assert.deepEqual(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).meta.data, { value: 'changed' });
  });

  test('temporary files are never read as completed shards', () => {
    fs.writeFileSync(`${shardDir}/63.tmp`, serialize(new Map([[source, { size: 1, mtime: 1, data: 'stale' }]])));
    assert.deepEqual(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).meta.data, { value: 'changed' });
    fs.unlinkSync(`${shardDir}/63.tmp`);
  });

  test('deletion and recreation invalidate persisted data', () => {
    fs.unlinkSync(source);
    const removed = new FileEntryCache('root', cacheRoot);
    assert.equal(removed.getFileDescriptor(source).notFound, true);
    removed.reconcile();
    assert.equal(new FileEntryCache('root', cacheRoot).cache.has(source), false);
    put(source, 'export const a = 1;\n');
    assert.equal(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).changed, true);
  });

  test('missing, corrupt and non-Map shards are disposable', () => {
    const seed = () => {
      const cache = new FileEntryCache('root', cacheRoot);
      cache.getFileDescriptor(source).meta.data = { value: 'recovery-seed' };
      cache.reconcile();
      assert.equal(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).changed, false);
      return fs.readdirSync(shardDir).find(n => deserialize(fs.readFileSync(`${shardDir}/${n}`)).has(source));
    };
    for (const bytes of [Buffer.from('truncated'), serialize({ bad: 'shape' })]) {
      const shard = seed();
      assert.ok(shard);
      fs.writeFileSync(`${shardDir}/${shard}`, bytes);
      assert.equal(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).changed, true);
    }
    const shard = seed();
    fs.unlinkSync(`${shardDir}/${shard}`);
    assert.equal(new FileEntryCache('root', cacheRoot).getFileDescriptor(source).changed, true);
  });

  test('legacy monolithic caches are ignored and unwritable caches are optional', () => {
    fs.writeFileSync(`${cacheRoot}/legacy`, serialize(new Map([[source, { data: 'legacy' }]])));
    assert.equal(new FileEntryCache('legacy', cacheRoot).getFileDescriptor(source).changed, true);
    put(`${root}/blocked`, 'file');
    const blocked = new FileEntryCache('root', `${root}/blocked`);
    blocked.getFileDescriptor(source);
    blocked.reconcile();
  });

  const { CacheConsultant } = await import(pathToFileURL(`${patched}/dist/CacheConsultant.js`));
  test('repository and production parse facts keep distinct cache keys', () => {
    const opts = { isCache: true, cacheLocation: cacheRoot };
    const repo = new CacheConsultant('root', { ...opts, isProduction: false });
    const prod = new CacheConsultant('root', { ...opts, isProduction: true });
    assert.notEqual(repo.cache.filePath, prod.cache.filePath);
  });

  const project = `${root}/project`;
  const manifest = { name: 'cache-fixture', version: '1.0.0', private: true, type: 'module' };
  const config = { entry: ['src/index.ts', 'tests/**/*.test.ts'], project: ['src/**/*.ts', 'tests/**/*.ts'] };
  put(`${project}/package.json`, JSON.stringify(manifest));
  put(`${project}/knip.json`, JSON.stringify(config));
  put(
    `${project}/knip.production.json`,
    JSON.stringify({ entry: ['src/index.ts!'], project: ['src/**/*.ts!'], include: ['files'] }),
  );
  put(
    `${project}/tsconfig.json`,
    JSON.stringify({ compilerOptions: { module: 'ESNext', moduleResolution: 'Bundler' } }),
  );
  put(`${project}/src/index.ts`, 'import { used } from "./helper"; console.log(used);\n');
  const helper = `${project}/src/helper.ts`;
  put(helper, 'export const used = 1;\n');
  const run = (tool, mode, cached) => {
    const args = [`${tool}/bin/knip.js`, '--reporter', 'json'];
    if (mode === 'production') args.push('--production', '--config', 'knip.production.json');
    if (cached) args.push('--cache', '--cache-location', `${root}/${tool === patched ? 'patched' : 'stock'}-cache`);
    const result = spawnSync(process.execPath, args, {
      cwd: project,
      encoding: 'utf8',
      timeout: 15000,
      env: { ...process.env, NO_COLOR: '1', FORCE_COLOR: '0', CI: 'true' },
    });
    assert.ifError(result.error);
    assert.ok(result.status === 0 || result.status === 1, result.stderr);
    assert.doesNotThrow(() => JSON.parse(result.stdout), result.stderr);
    return { status: result.status, stdout: result.stdout, stderr: result.stderr };
  };
  const parity = (name, mode, expected) =>
    test(`${mode}: ${name}`, () => {
      const reference = run(stock, mode, false);
      for (const [tool, cached] of [
        [patched, false],
        [stock, true],
        [patched, true],
      ]) {
        assert.deepEqual(run(tool, mode, cached), reference);
      }
      if (expected) {
        assert.equal(reference.status, 1);
        assert.ok(reference.stdout.includes(expected), reference.stdout);
      } else {
        assert.equal(reference.status, 0, reference.stdout);
      }
    });
  if (group === 'all' || group === 'structural') {
    parity('imported-module baseline', 'repository');
    fs.unlinkSync(helper);
    test('repository: deleted imported module remains an unresolved finding', () => {
      const reference = run(stock, 'repository', false);
      assert.equal(reference.status, 1, reference.stdout);
      assert.ok(reference.stdout.includes('./helper'), reference.stdout);
      assert.deepEqual(run(patched, 'repository', false), reference);
      assert.deepEqual(run(patched, 'repository', true), reference);
    });
    put(helper, 'export const used = 1;\n');
    parity('imported module restored', 'repository');
  }
  if (group === 'all' || group === 'files')
    for (const mode of ['repository', 'production']) {
      parity('clean, cold cache', mode);
      parity('clean, warm cache', mode);
      put(`${project}/src/orphan.ts`, 'export const orphan = 1;\n');
      parity('unused file after warming', mode, 'orphan.ts');
      fs.unlinkSync(`${project}/src/orphan.ts`);
      parity('unused file removed', mode);
    }
  if (group === 'all' || group === 'exports') {
    put(helper, 'export const used = 1;\nexport const UNUSED_EXPORT = 2;\n');
    parity('unused export after warming', 'repository', 'UNUSED_EXPORT');
    put(helper, 'export const used = 1;\nexport const LAST_USER = 2;\n');
    put(`${project}/tests/user.test.ts`, 'import { LAST_USER } from "../src/helper"; console.log(LAST_USER);\n');
    parity('export has one user', 'repository');
    fs.unlinkSync(`${project}/tests/user.test.ts`);
    parity('last user deleted', 'repository', 'LAST_USER');
    put(helper, 'export const used = 1;\n');
    put(`${project}/package.json`, JSON.stringify({ ...manifest, dependencies: { 'unused-dependency': '1.0.0' } }));
    parity('unused dependency after manifest edit', 'repository', 'unused-dependency');
    put(`${project}/package.json`, JSON.stringify(manifest));
    parity('dependency removed', 'repository');
  }
  if (group === 'all' || group === 'configuration') {
    parity('configuration baseline', 'repository');
    put(`${project}/src/orphan.ts`, 'export const orphan = 1;\n');
    parity('orphan before configuration edit', 'repository', 'orphan.ts');
    put(`${project}/knip.json`, JSON.stringify({ ...config, entry: [...config.entry, 'src/orphan.ts'] }));
    parity('entry configuration edited', 'repository');
  }
  console.log(`${cases} cache and CLI parity checks passed`);
} finally {
  fs.rmSync(root, { recursive: true, force: true });
}
