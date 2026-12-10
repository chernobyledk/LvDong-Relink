// viridis — persistent, per-account/per-conversation local text libraries.
//
// Layout: <root>/<account>/<group-id|user-id>/scope.json + libraries.json +
// <sha256(library-name)>.txt. The library name is never used as a path. Each
// entry occupies one line. Writes are serialized per scope with a lock file
// and committed with temp+rename; updates never rewrite an existing line.
import { closeSync, mkdirSync, openSync, readFileSync, renameSync, rmSync, statSync, unlinkSync, writeFileSync } from 'node:fs';
import { createHash, randomInt, randomUUID } from 'node:crypto';
import { basename, dirname, join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const NAME = /^[\p{L}\p{N}_-]{1,64}$/u;
const MAX_ENTRIES = 10000;
const MAX_TOTAL_BYTES = 4 * 1024 * 1024;
const accountId = value => /^[1-9]\d{0,9}$/.test(String(value)) && Number(value) <= 0xffffffff;
const groupId = value => /^[1-9]\d{0,11}$/.test(String(value));
const userid = value => accountId(value);

function safeScope(chatType, target) {
  if (chatType === 2 && groupId(target)) return 'group-' + String(target);
  if (chatType === 1 && userid(target)) return 'user-' + String(target);
  throw new TypeError('Library scope must be a valid group or private account');
}
function cleanName(name) {
  if (typeof name !== 'string' || !NAME.test(name)) throw new TypeError('Library name must be 1-64 letters/numbers/_/-');
  return name;
}
function hashName(name) { return createHash('sha256').update(name, 'utf8').digest('hex').slice(0, 40); }

export function createLibraryStore({ root, account, maxTextLength = 4096 } = {}) {
  if (!accountId(account)) throw new TypeError('Library store needs a canonical account');
  const accountRoot = resolve(root, String(account));
  const locks = new Map();

  function scope(chatType, target) {
    const key = safeScope(chatType, target);
    const dir = join(accountRoot, key);
    mkdirSync(dir, { recursive: true });
    const scopeFile = join(dir, 'scope.json');
    try { readFileSync(scopeFile); }
    catch (error) {
      if (error?.code !== 'ENOENT') throw error;
      const temporary = scopeFile + '.' + randomUUID() + '.tmp';
      writeFileSync(temporary, JSON.stringify({ account: String(account), chatType, target: String(target) }), { flag: 'wx' });
      renameSync(temporary, scopeFile);
    }
    return { dir, key };
  }

  function manifest(dir) {
    const file = join(dir, 'libraries.json');
    try {
      const value = JSON.parse(readFileSync(file, 'utf8'));
      return value && value.libraries && typeof value.libraries === 'object' ? value : { version: 1, libraries: {} };
    } catch (error) { if (error?.code === 'ENOENT') return { version: 1, libraries: {} }; throw error; }
  }
  function writeJson(file, value) {
    const temporary = file + '.' + randomUUID() + '.tmp';
    writeFileSync(temporary, JSON.stringify(value, null, 2) + '\n', { flag: 'wx' });
    renameSync(temporary, file);
  }
  function readEntries(dir, file) {
    let text;
    try { text = readFileSync(join(dir, file), 'utf8'); }
    catch (error) { if (error?.code === 'ENOENT') return []; throw error; }
    return text.split('\n').filter(line => line.length > 0).map(line => line.replace(/\r$/, ''));
  }
  function validEntries(entries) {
    if (!Array.isArray(entries) || !entries.length) throw new TypeError('At least one non-empty line is required');
    if (entries.length > 1000) throw new TypeError('At most 1000 entries per add');
    return entries.map(value => {
      if (typeof value !== 'string') throw new TypeError('Entry must be text');
      const entry = value.trim();
      if (!entry || entry.length > maxTextLength || /[\u0000\r\n]/.test(entry))
        throw new TypeError('Entry must be one non-empty bounded line');
      return entry;
    });
  }

  async function withLock(dir, run) {
    const lockPath = join(dir, '.lock');
    for (let attempt = 0; attempt < 600; attempt++) {
      let handle;
      try { handle = openSync(lockPath, 'wx'); }
      catch (error) {
        if (error?.code !== 'EEXIST') throw error;
        try { if (Date.now() - statSync(lockPath).mtimeMs > 15000) unlinkSync(lockPath); } catch { }
        await delay(10);
        continue;
      }
      try { return await run(); }
      finally { closeSync(handle); try { unlinkSync(lockPath); } catch { } }
    }
    throw new Error('Library write lock timeout');
  }

  return {
    root: accountRoot,
    scopePath(chatType, target) { return scope(chatType, target).dir; },
    async add(chatType, target, name, values) {
      const library = cleanName(name);
      const entries = validEntries(values);
      const { dir } = scope(chatType, target);
      return withLock(dir, () => {
        const state = manifest(dir);
        const hash = hashName(library);
        const file = hash + '.txt';
        const existing = readEntries(dir, file);
        const merged = [...existing, ...entries];
        if (merged.length > MAX_ENTRIES) throw new Error('Library entry limit reached');
        const content = merged.join('\n') + '\n';
        if (Buffer.byteLength(content) > MAX_TOTAL_BYTES) throw new Error('Library size limit reached');
        const temporary = join(dir, file + '.' + randomUUID() + '.tmp');
        writeFileSync(temporary, content, { flag: 'wx', encoding: 'utf8' });
        renameSync(temporary, join(dir, file));
        const now = new Date().toISOString();
        state.libraries[library] = {
          file, count: merged.length,
          createdAt: state.libraries[library]?.createdAt ?? now, updatedAt: now,
        };
        state.version = 1;
        writeJson(join(dir, 'libraries.json'), state);
        return { name: library, added: entries.length, total: merged.length, scope: safeScope(chatType, target) };
      });
    },
    async all(chatType, target, name) {
      const library = cleanName(name);
      const { dir } = scope(chatType, target);
      const state = manifest(dir);
      const file = state.libraries[library]?.file ?? hashName(library) + '.txt';
      return readEntries(dir, file);
    },
    async random(chatType, target, name) {
      const entries = await this.all(chatType, target, name);
      if (!entries.length) return null;
      return entries[randomInt(entries.length)];
    },
  };
}

export { NAME as LIBRARY_NAME_PATTERN };
