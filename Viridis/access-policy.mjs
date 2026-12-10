import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';
import { randomUUID } from 'node:crypto';

const identifier = value => typeof value === 'string' || Number.isSafeInteger(value) ? String(value) : '';
export const groupId = value => /^[1-9]\d{0,11}$/.test(identifier(value));
export const qqId = value => /^[1-9]\d{0,9}$/.test(identifier(value)) && Number(value) <= 0xffffffff;
export const msgId = value => typeof value === 'string' && /^[1-9]\d{0,19}$/.test(value);

export function parseAccess(input) {
  if (!input || typeof input.enabled !== 'boolean' || !Array.isArray(input.groups) || !Array.isArray(input.users) ||
      input.groups.length > 500 || input.users.length > 500 ||
      !input.groups.every(groupId) || !input.users.every(qqId)) {
    throw new TypeError('Expected enabled and up to 500 valid group/account IDs per allowlist');
  }
  return Object.freeze({
    enabled: input.enabled,
    groups: Object.freeze([...new Set(input.groups.map(String))]),
    users: Object.freeze([...new Set(input.users.map(String))]),
  });
}

export const unrestricted = parseAccess({ enabled: false, groups: [], users: [] });
export function canInteract(policy, chatType, target) {
  if (chatType !== 1 && chatType !== 2) return false;
  if (!(chatType === 2 ? groupId(target) : qqId(target))) return false;
  return !policy.enabled || (chatType === 2 ? policy.groups : policy.users).includes(String(target));
}

export function parseQuotaPref(input, previous) {
  if (input === undefined) return previous;
  if (!input || typeof input.enabled !== 'boolean' || !Number.isSafeInteger(input.limit) ||
      input.limit < 1 || input.limit > 1000000) throw new TypeError('Quota limit must be 1 to 1000000');
  return input;
}

function readRecord(path, account) {
  let record;
  try { record = JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, '')); }
  catch (err) { if (err.code === 'ENOENT') return null; throw err; }
  if (record?.account !== account) throw new TypeError('Allowlist belongs to a different QQ account');
  const policy = parseAccess(record);
  const quota = parseQuotaPref({ enabled: record.quotaEnabled, limit: record.quotaLimit });
  return { ...policy, account, quotaEnabled: quota.enabled, quotaLimit: quota.limit };
}

export function loadAccess(path, account, fallback) {
  const record = path ? readRecord(path, account) : null;
  return record ? parseAccess(record) : fallback;
}

export function saveAccess(path, account, policy, quota, mode, initialQuota) {
  const previous = readRecord(path, account);
  const pref = parseQuotaPref(quota, previous ? {
    enabled: previous?.quotaEnabled ?? false, limit: previous?.quotaLimit ?? 100
  } : initialQuota ?? { enabled: false, limit: 100 });
  const view = ['all', 'groups', 'users', 'both'].includes(mode) ? mode : undefined;
  const temporary = path + '.' + randomUUID() + '.tmp';
  mkdirSync(dirname(path), { recursive: true });
  try {
    writeFileSync(temporary, JSON.stringify({ account, ...policy, mode: view, quotaEnabled: pref.enabled, quotaLimit: pref.limit }), { flag: 'wx' });
    renameSync(temporary, path);
  } finally { rmSync(temporary, { force: true }); }
}
