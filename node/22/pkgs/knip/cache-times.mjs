#!/usr/bin/env bun
import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';

const [mode, location] = process.argv.slice(2);
if (!['record', 'restore'].includes(mode) || !location) {
  console.error('Usage: git ls-files -z | knip-cache-times record|restore CACHE_DIRECTORY');
  process.exit(2);
}
const root = fs.realpathSync(process.cwd());
const file = path.resolve(location, 'source-mtimes-v1.json');
const names = fs.readFileSync(0, 'utf8').split('\0').filter(Boolean);
const digest = name => createHash('sha256').update(fs.readFileSync(name)).digest('hex');
let previous = {};
if (mode === 'restore') {
  try {
    previous = JSON.parse(fs.readFileSync(file, 'utf8'));
  } catch {
    /* Empty or invalid cache: parse normally. */
  }
}
const records = Object.create(null);
let restored = 0;
for (const name of names) {
  const absolute = path.resolve(root, name);
  if (!absolute.startsWith(root + path.sep)) continue;
  let stat;
  try {
    if (fs.realpathSync(absolute) !== absolute) continue;
    stat = fs.lstatSync(absolute);
  } catch {
    continue;
  }
  if (!stat.isFile()) continue;
  try {
    if (mode === 'record') {
      records[name] = { size: stat.size, mtime: stat.mtimeMs, digest: digest(absolute) };
    } else {
      const record = previous?.[name];
      const timestamp = new Date(record?.mtime);
      if (
        record &&
        Number.isFinite(record.mtime) &&
        Number.isFinite(timestamp.getTime()) &&
        record.size === stat.size &&
        record.digest === digest(absolute)
      ) {
        fs.utimesSync(absolute, stat.atime, record.mtime / 1000);
        restored++;
      }
    }
  } catch {
    // Optional metadata cannot prevent the ordinary checker from running.
  }
}
if (mode === 'record') {
  const temporary = `${file}.${process.pid}.tmp`;
  try {
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(temporary, JSON.stringify(records));
    fs.renameSync(temporary, file);
  } catch {
    // An unwritable cache simply leaves the next checkout cold.
  } finally {
    try {
      fs.rmSync(temporary, { force: true });
    } catch {
      /* Cache cleanup is optional. */
    }
  }
}
console.log(JSON.stringify({ mode, recorded: Object.keys(records).length, restored }));
