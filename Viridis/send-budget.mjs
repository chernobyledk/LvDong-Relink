// Persistent, process-shared budget for the real-message test round.
//
// The user's cap is 20 unique test messages for the whole round: both
// directions, all test processes and all restarts. The ledger therefore lives
// on disk (shared by the subject and peer managers) and every send reserves
// its unique text BEFORE host.request; an unknown send result keeps the
// reservation. Receiving the same text only updates the existing entry, so a
// message seen on both ends still counts once.
import { closeSync, mkdirSync, openSync, readFileSync, renameSync, rmSync, statSync, unlinkSync, writeFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { dirname, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

export const MAX_LIMIT = 20;

export function openBudget({ path, limit, maxLimit = MAX_LIMIT }) {
  const ledgerPath = resolve(path);
  const lockPath = ledgerPath + '.lock';
  const configured = Number(limit);
  const ceiling = Number(maxLimit);
  if (!Number.isSafeInteger(ceiling) || ceiling < 1 || ceiling > 1000000)
    throw new Error('Send budget maxLimit must be an integer in 1..1000000');
  if (!Number.isSafeInteger(configured) || configured < 1 || configured > ceiling) {
    throw new Error(`Send budget limit must be an integer in 1..${ceiling}`);
  }
  mkdirSync(dirname(ledgerPath), { recursive: true });

  const readLedger = () => {
    try {
      const data = JSON.parse(readFileSync(ledgerPath, 'utf8'));
      if (!Array.isArray(data?.entries) || data.entries.some(entry => typeof entry?.text !== 'string'))
        throw new Error('Invalid send ledger');
      return { limit: configured, entries: data.entries };
    } catch (error) {
      if (error.code === 'ENOENT') return { limit: configured, entries: [] };
      throw error;
    }
  };
  const writeLedger = ledger => {
    const temporary = ledgerPath + '.' + randomUUID() + '.tmp';
    try {
      writeFileSync(temporary, JSON.stringify({
        limit: configured, updatedAt: new Date().toISOString(), entries: ledger.entries,
      }, null, 2) + '\n', { flag: 'wx', encoding: 'utf8' });
      renameSync(temporary, ledgerPath);
    } finally { rmSync(temporary, { force: true }); }
  };

  async function withLock(run) {
    for (let attempt = 0; attempt < 500; attempt++) {
      let handle = null;
      try {
        handle = openSync(lockPath, 'wx');
      } catch (error) {
        if (error?.code !== 'EEXIST') throw error;
        try {
          if (Date.now() - statSync(lockPath).mtimeMs > 15000) unlinkSync(lockPath);
        } catch { /* another process may have released it */ }
        await delay(10);
        continue;
      }
      try {
        return await run();
      } finally {
        closeSync(handle);
        try { unlinkSync(lockPath); } catch { /* already gone */ }
      }
    }
    throw new Error('send budget lock timeout');
  }

  const snapshot = () => {
    const ledger = readLedger();
    return { used: ledger.entries.length, limit: configured, path: ledgerPath,
      texts: ledger.entries.map(entry => entry.text) };
  };

  return {
    path: ledgerPath,
    limit: configured,
    snapshot,
    // Reserve before a real send. The key is the request id when supplied
    // (same text under a new request is a new message); otherwise the text
    // (the legacy private test's duplicate guard). Exhaustion is refused
    // without touching QQ.
    reserve({ id, text, sender, receiver }) {
      return withLock(() => {
        const ledger = readLedger();
        const key = typeof id === 'string' && id ? id : text;
        if (ledger.entries.some(entry => (entry.id ?? entry.text) === key)) {
          return { ok: false, reason: id ? 'Duplicate test request' : 'Duplicate test message',
            used: ledger.entries.length, limit: configured };
        }
        if (ledger.entries.length >= configured) {
          return { ok: false, reason: 'Test message budget exhausted', used: ledger.entries.length, limit: configured };
        }
        ledger.entries.push({ ...(id ? { id } : {}), text, sender: String(sender), receiver: String(receiver),
          reservedAt: new Date().toISOString(), result: 'reserved' });
        writeLedger(ledger);
        return { ok: true, used: ledger.entries.length, limit: configured };
      });
    },
    // Record the interface result. Any completed attempt keeps its reservation
    // (unknown results must not be retried automatically).
    complete({ id, text, status, retcode, messageId }) {
      return withLock(() => {
        const ledger = readLedger();
        const key = typeof id === 'string' && id ? id : text;
        const entry = ledger.entries.find(value => (value.id ?? value.text) === key);
        if (!entry) return { ok: false, reason: 'unknown reservation', used: ledger.entries.length, limit: configured };
        entry.result = 'completed';
        entry.sendResult = { status: status ?? null, retcode: retcode ?? null,
          ...(messageId !== undefined ? { messageId: String(messageId) } : {}) };
        entry.completedAt = new Date().toISOString();
        writeLedger(ledger);
        return { ok: true, used: ledger.entries.length, limit: configured };
      });
    },
    // A received test message counts once. If our own peer manager reserved the
    // same text, this only adds the receiving-side evidence.
    recordReceive({ id, text, sender, receiver, messageId }) {
      return withLock(() => {
        const ledger = readLedger();
        const key = typeof id === 'string' && id ? id : text;
        const existing = ledger.entries.find(value => (value.id ?? value.text) === key);
        if (existing) {
          existing.receivedAt = new Date().toISOString();
          existing.receivedMessageId = messageId !== undefined ? String(messageId) : null;
          existing.receiveResult = 'received';
          writeLedger(ledger);
          return { ok: true, used: ledger.entries.length, limit: configured, duplicateOfReservation: true };
        }
        const overLimit = ledger.entries.length >= configured;
        ledger.entries.push({ ...(id ? { id } : {}), text, sender: String(sender), receiver: String(receiver),
          receivedAt: new Date().toISOString(), receivedMessageId: messageId !== undefined ? String(messageId) : null,
          result: 'received-only', ...(overLimit ? { overLimit: true } : {}) });
        writeLedger(ledger);
        return { ok: !overLimit, used: ledger.entries.length, limit: configured,
          ...(overLimit ? { reason: 'Test message budget exhausted; received entry recorded over limit' } : {}) };
      });
    },
  };
}
