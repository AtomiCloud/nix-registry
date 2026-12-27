import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

const tool = path.resolve(process.argv[2]);
const runtime = process.argv[3] ?? process.execPath;
const root = fs.mkdtempSync(path.join(os.tmpdir(), 'source-time-proof-'));
try {
  const source = path.join(root, 'source.ts');
  const outside = path.join(root, 'other.ts');
  fs.writeFileSync(source, 'export const value = 1;\n');
  fs.utimesSync(source, new Date(100000), new Date(100000));
  const original = fs.statSync(source).mtime.getTime();
  const run = (mode, input = 'source.ts\0') => {
    const r = spawnSync(runtime, [tool, mode, '.cache'], { cwd: root, input, encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    return JSON.parse(r.stdout);
  };
  assert.equal(run('record').recorded, 1);
  const manifest = path.join(root, '.cache/source-mtimes-v1.json');
  const valid = fs.readFileSync(manifest, 'utf8');
  const invalid = JSON.parse(valid);
  invalid['source.ts'].mtime = 9e15;
  fs.writeFileSync(manifest, JSON.stringify(invalid));
  assert.equal(run('restore').restored, 0);
  fs.writeFileSync(manifest, valid);
  fs.utimesSync(source, new Date(200000), new Date(200000));
  assert.equal(run('restore').restored, 1);
  assert.equal(fs.statSync(source).mtime.getTime(), original);
  const runtimeTime = () => {
    const r = spawnSync(runtime, ['-e', "console.log(require('node:fs').statSync('source.ts').mtime.getTime())"], {
      cwd: root,
      encoding: 'utf8',
    });
    assert.equal(r.status, 0, r.stderr);
    return Number(r.stdout);
  };
  for (const fraction of [0.123001, 0.123499, 0.123501, 0.123999]) {
    fs.utimesSync(source, 100, 100 + fraction);
    const nodeKey = fs.statSync(source).mtime.getTime();
    const runtimeKey = runtimeTime();
    run('record');
    fs.utimesSync(source, 200, 200);
    run('restore');
    assert.equal(fs.statSync(source).mtime.getTime(), nodeKey);
    assert.equal(runtimeTime(), runtimeKey);
  }
  fs.writeFileSync(source, 'export const value = 2;\n');
  fs.utimesSync(source, new Date(300000), new Date(300000));
  assert.equal(run('restore').restored, 0);
  assert.equal(fs.statSync(source).mtime.getTime(), 300000);
  fs.renameSync(source, outside);
  assert.equal(run('restore').restored, 0);
  fs.symlinkSync(outside, source);
  assert.equal(run('restore').restored, 0);
  fs.writeFileSync(path.join(root, '.cache/source-mtimes-v1.json'), '{broken');
  assert.equal(run('restore').restored, 0);
  console.log('source-time restore: identical bytes only, edits/deletes/symlinks/corruption remain cold');
} finally {
  fs.rmSync(root, { recursive: true, force: true });
}
