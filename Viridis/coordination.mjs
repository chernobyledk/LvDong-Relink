// viridis — cross-instance coordination for multiple account processes.
//
// Each account runs in its own manager process. For a group message that is
// visible to several logged-in Ivy accounts, only one account may answer; the
// same applies to local commands. Claims are files created with O_EXCL under a
// shared per-user directory, so the decision is atomic across processes and
// survives manager restarts. Claim keys contain native conversation/message
// identity only; text and command arguments are never written.
import { createHash } from 'node:crypto';
import { closeSync, mkdirSync, openSync, readdirSync, statSync, unlinkSync, writeSync } from 'node:fs';
import { join, resolve } from 'node:path';

const KEY_LIMIT = 512;
const DEFAULT_TTL_MS = 10 * 60_000;

function safeKey(value) {
  return typeof value === 'string' && value.length > 0 && value.length <= KEY_LIMIT &&
    !/[\u0000-\u001f\u007f]/.test(value) ? value : null;
}

export function createClaimStore({ root, ttlMs = DEFAULT_TTL_MS } = {}) {
  if (typeof root !== 'string' || !root.trim()) throw new TypeError('Claim store needs a shared root');
  if (!Number.isSafeInteger(ttlMs) || ttlMs < 1000) throw new TypeError('Claim TTL must be a positive integer');
  const directory = resolve(root);
  mkdirSync(directory, { recursive: true });

  function fileFor(key) {
    return join(directory, createHash('sha256').update(key, 'utf8').digest('hex').slice(0, 48) + '.claim');
  }

  return {
    root: directory,
    // Returns true only once for a key during the TTL. A stale claim is
    // removed only after its file mtime is outside the TTL, so a clock jump in
    // one account cannot erase a live claim.
    claim(key) {
      const canonical = safeKey(key);
      if (!canonical) return false;
      const file = fileFor(canonical);
      for (let attempt = 0; attempt < 2; attempt++) {
        let handle;
        try {
          handle = openSync(file, 'wx');
          try {
            writeSync(handle, JSON.stringify({ at: Date.now(), keyHash: createHash('sha256')
              .update(canonical, 'utf8').digest('hex').slice(0, 16) }));
          } finally { closeSync(handle); }
          return true;
        } catch (error) {
          if (error?.code !== 'EEXIST') throw error;
          try {
            if (Date.now() - statSync(file).mtimeMs > ttlMs) {
              unlinkSync(file);
              continue;
            }
          } catch (statError) {
            if (statError?.code === 'ENOENT') continue;
          }
          return false;
        }
      }
      return false;
    },
    // Read-only diagnostics; contains no message text or command arguments.
    snapshot() {
      let names = [];
      try {
        names = readdirSync(directory).filter(name => name.endsWith('.claim'));
      } catch { }
      return { root: directory, claims: names.length, ttlMs };
    },
  };
}

export { DEFAULT_TTL_MS };
