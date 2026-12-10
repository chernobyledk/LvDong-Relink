// viridis — persistent per-account permission policy for local commands.
import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { randomUUID } from 'node:crypto';

const qqId = value => /^[1-9]\d{0,9}$/.test(String(value)) && Number(value) <= 0xffffffff;
const uniqueIds = value => Array.isArray(value) ? [...new Set(value.map(String))] : [];

export function parseCommandPolicy(input) {
  if (!input || typeof input !== 'object') throw new TypeError('Command policy must be an object');
  const admins = uniqueIds(input.admins);
  if (admins.length > 100 || admins.some(value => !qqId(value)))
    throw new TypeError('Command policy admins must contain at most 100 valid QQ ids');
  return Object.freeze({
    admins: Object.freeze(admins),
    adminOnly: input.adminOnly === true,
    allowMemberAdd: input.allowMemberAdd === true,
    allowMemberLibrary: input.allowMemberLibrary === true,
  });
}

export const defaultCommandPolicy = parseCommandPolicy({
  admins: [], adminOnly: true, allowMemberAdd: false, allowMemberLibrary: false,
});

export function loadCommandPolicy(path, account, fallback = defaultCommandPolicy) {
  if (!path) return fallback;
  try {
    const record = JSON.parse(readFileSync(resolve(path), 'utf8').replace(/^﻿/, ''));
    if (record?.account !== String(account))
      throw new TypeError('Command policy belongs to a different QQ account');
    return parseCommandPolicy(record);
  } catch (error) {
    if (error?.code === 'ENOENT') return fallback;
    throw error;
  }
}

export function saveCommandPolicy(path, account, policy) {
  const clean = parseCommandPolicy(policy);
  const file = resolve(path);
  const temporary = file + '.' + randomUUID() + '.tmp';
  mkdirSync(dirname(file), { recursive: true });
  try {
    writeFileSync(temporary, JSON.stringify({ account: String(account), ...clean }), { flag: 'wx', encoding: 'utf8' });
    renameSync(temporary, file);
  } finally { rmSync(temporary, { force: true }); }
  return clean;
}
