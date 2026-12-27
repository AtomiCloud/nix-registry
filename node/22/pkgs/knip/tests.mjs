import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createRequire } from 'node:module';
import { deserialize, serialize } from 'node:v8';
import { pathToFileURL } from 'node:url';

const [patched, stock] = process.argv.slice(2).map(p => path.resolve(p));
const group = process.env.CACHE_TEST_GROUP ?? 'all';
const { setSyntaxCacheLocation, parseWithSyntaxCache } = await import(
  pathToFileURL(`${patched}/dist/util/syntax-cache.js`)
);
const require = createRequire(`${patched}/package.json`);
const { parseSync } = await import(pathToFileURL(require.resolve('oxc-parser')));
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
  const syntaxRoot = `${root}/syntax`;
  setSyntaxCacheLocation(syntaxRoot);
  let parses = 0;
  const options = { sourceType: 'unambiguous', experimentalRawTransfer: false };
  const parse = text =>
    parseWithSyntaxCache('source.ts', text, options, () => {
      parses++;
      return parseSync('source.ts', text, options);
    });
  const cacheFiles = directory =>
    fs
      .readdirSync(directory, { recursive: true })
      .filter(name => name.endsWith('.bin'))
      .map(name => path.join(directory, name));
  test('identical parser inputs reuse raw syntax without retaining mutable objects', () => {
    const first = parse('const value = 1;');
    first.program.body.push({ type: 'ChangedAfterParse' });
    const second = parse('const value = 1;');
    assert.equal(parses, 1);
    assert.equal(second.program.body.length, 1);
    assert.notEqual(first, second);
  });
  test('changed bytes choose a different entry, independently of file times', () => {
    assert.equal(parse('const value = 2;').program.body[0].declarations[0].init.value, 2);
    assert.equal(parses, 2);
    assert.equal(cacheFiles(syntaxRoot).length, 2);
  });
  test('persisted records contain only parser syntax and their key', () => {
    for (const file of cacheFiles(syntaxRoot)) {
      const record = deserialize(fs.readFileSync(file));
      assert.deepEqual(Object.keys(record).sort(), ['checksum', 'key', 'payload']);
      assert.deepEqual(Object.keys(deserialize(record.payload)).sort(), ['comments', 'errors', 'module', 'program']);
    }
  });
  test('matching-key partial parser envelopes and damaged payloads are misses', () => {
    for (const file of cacheFiles(syntaxRoot)) {
      const record = deserialize(fs.readFileSync(file));
      record.payload = serialize({
        program: { type: 'Program', sourceType: 'module', start: 0, end: 16, body: [] },
        module: { hasModuleSyntax: true, staticImports: [] },
        comments: [],
        errors: [],
      });
      record.checksum = createHash('sha256').update(record.key).update('\0').update(record.payload).digest('hex');
      fs.writeFileSync(file, serialize(record));
    }
    parse('const value = 1;');
    assert.equal(parses, 3);
    const replacement = parseSync('source.ts', 'const value = 99;', options);
    for (const file of cacheFiles(syntaxRoot)) {
      const record = deserialize(fs.readFileSync(file));
      record.payload = serialize({
        program: replacement.program,
        module: replacement.module,
        comments: replacement.comments,
        errors: replacement.errors,
      });
      fs.writeFileSync(file, serialize(record));
    }
    parse('const value = 1;');
    assert.equal(parses, 4);
  });
  test('corrupt syntax records fall back to the parser', () => {
    for (const file of cacheFiles(syntaxRoot)) fs.writeFileSync(file, serialize({ bad: 'shape' }));
    parse('const value = 1;');
    assert.equal(parses, 5);
  });
  test('unwritable syntax cache remains optional', () => {
    put(`${root}/blocked`, 'file');
    setSyntaxCacheLocation(`${root}/blocked`);
    parse('const value = 3;');
    assert.equal(parses, 6);
    setSyntaxCacheLocation(undefined);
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
    test('real CLI persistence contains only raw parser records', () => {
      const directory = `${root}/patched-cache`;
      assert.ok(fs.readdirSync(directory).every(name => name.startsWith('syntax-v2-')));
      const files = cacheFiles(directory);
      assert.ok(files.length > 0);
      for (const file of files) {
        const record = deserialize(fs.readFileSync(file));
        assert.deepEqual(Object.keys(record).sort(), ['checksum', 'key', 'payload']);
        const syntax = deserialize(record.payload);
        assert.deepEqual(Object.keys(syntax).sort(), ['comments', 'errors', 'module', 'program']);
        assert.equal(syntax.program.type, 'Program');
        assert.ok(Array.isArray(syntax.program.body));
      }
    });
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
