import { randomBytes } from 'node:crypto';
import { mkdir, mkdtemp, open, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { basename, isAbsolute, join } from 'node:path';
import { inspectImageBytes, MAX_MEDIA_BYTES } from './media.mjs';

const MIME = { png: 'image/png', jpeg: 'image/jpeg', gif: 'image/gif', webp: 'image/webp' };
const MEDIA_ID = /^[A-Za-z0-9_-]{32}$/;
const BASE64_PREFIX = 'base64://';

function localFile(path) {
  return typeof path === 'string' && isAbsolute(path) && !/^(?:\\\\|\/\/)/.test(path);
}
async function readBounded(path) {
  if (!localFile(path)) throw new Error('Local image cache unavailable');
  const file = await open(path, 'r');
  try {
    const info = await file.stat();
    if (!info.isFile() || info.size < 1 || info.size > MAX_MEDIA_BYTES) throw new Error('Image size outside limit');
    const bytes = Buffer.alloc(info.size);
    let offset = 0;
    while (offset < bytes.length) {
      const { bytesRead } = await file.read(bytes, offset, bytes.length - offset, offset);
      if (bytesRead === 0) throw new Error('Image cache not complete');
      offset += bytesRead;
    }
    return bytes;
  } finally { await file.close(); }
}

function qqImageUrl(value) {
  try {
    const url = new URL(value);
    const host = url.hostname;
    if (url.protocol === 'https:' && !url.username && !url.password && !url.port &&
        (host === 'multimedia.nt.qq.com.cn' || host === 'gxh.vip.qq.com' || host.endsWith('.qpic.cn'))) return url.href;
  } catch { /* empty or relative URL from the kernel */ }
  return '';
}

export function createMediaLibrary({ isAllowed, now = Date.now, ttlMs = 10 * 60_000, maxBytes = 64 * 1024 * 1024 } = {}) {
  const items = new Map();
  let size = 0, dir = null;
  const remove = (id, item) => { items.delete(id); size -= item.bytes.length; };
  const expired = item => item.expires <= now();
  function prune() {
    for (const [id, item] of items) if (expired(item)) remove(id, item);
  }
  function add(bytes, owner) {
    const meta = inspectImageBytes(bytes);
    if (bytes.length > maxBytes) throw new Error('Media cache full');
    prune();
    const id = randomBytes(24).toString('base64url');
    const item = { ...meta, id, mime: MIME[meta.format], bytes, owner, expires: now() + ttlMs };
    while (size + bytes.length > maxBytes || items.size >= 512) remove(...items.entries().next().value);
    items.set(id, item);
    size += bytes.length;
    return item;
  }
  function usable(id, allowUpload = false) {
    if (typeof id !== 'string' || !MEDIA_ID.test(id)) return null;
    const item = items.get(id);
    if (!item) return null;
    if (expired(item)) { remove(id, item); return null; }
    if (!item.owner) return allowUpload ? item : null;
    return isAllowed(item.owner) ? item : null;
  }

  return {
    get: id => usable(id),
    upload(bytes) {
      const item = add(bytes, null);
      return { media_id: item.id, size: item.bytes.length, format: item.format, expires_at: item.expires };
    },
    async receive(data, owner) {
      const safe = {
        file_name: basename(String(data.file_name || 'image')).slice(0, 255),
        file_id: typeof data.file_id === 'string' ? data.file_id.slice(0, 255) : '',
        summary: typeof data.summary === 'string' ? data.summary.slice(0, 100) : '',
        sub_type: Number(data.sub_type) === 1 ? 1 : 0,
      };
      try {
        const bytes = await readBounded(data.file);
        if (!isAllowed(owner)) return { ...safe, file: '', availability: 'unavailable' };
        const item = add(bytes, owner);
        return { ...safe, file: item.id, media_id: item.id, availability: 'ready', expires_at: item.expires,
          format: item.format, sub_type: item.format === 'gif' ? 1 : safe.sub_type };
      } catch {
        const url = qqImageUrl(data.url);
        if (url) return { ...safe, file: '', url, availability: 'remote', reason: 'local-cache-unavailable' };
        return { ...safe, file: '', availability: 'unavailable', reason: 'image-bytes-unavailable' };
      }
    },
    async prepareSend(data, desktop) {
      const file = data.file ?? data.path ?? data.openqq_media?.path;
      if (typeof file === 'string' && file.startsWith(BASE64_PREFIX)) {
        const value = file.slice(BASE64_PREFIX.length);
        if (!value.length || value.length > 4 * Math.ceil(MAX_MEDIA_BYTES / 3) ||
            value.length % 4 || !/^[A-Za-z0-9+/]+={0,2}$/.test(value))
          throw new Error('Invalid or oversized base64 image');
        const item = add(Buffer.from(value, 'base64'), null);
        return { id: item.id, size: item.bytes.length };
      }
      const id = data.media_id ?? file;
      if (typeof id === 'string' && MEDIA_ID.test(id)) {
        const item = usable(id, true);
        if (!item) throw new Error('Media unavailable or expired. Upload again.');
        return { id, size: item.bytes.length };
      }
      if (!desktop || !localFile(file)) throw new Error('Use an uploaded media_id or base64:// image');
      const item = add(await readBounded(file), null);
      return { id: item.id, size: item.bytes.length, name: basename(file).slice(-180) };
    },
    async stage(parts) {
      if (!parts.some(part => part.type === 'image')) return { parts, cleanup: async () => {} };
      // Only validated image bytes are written here. Hazel receives its existing
      // local-file metadata contract, never external URLs or inline megabytes.
      dir ??= mkdtemp(join(tmpdir(), 'lvdong-relink-media-'));
      const root = await dir;
      const work = join(root, randomBytes(16).toString('hex'));
      await mkdir(work);
      const cleanup = () => rm(work, { recursive: true, force: true }).catch(() => {});
      try {
        const out = [];
        for (const part of parts) {
          if (part.type !== 'image') { out.push(part); continue; }
          const record = part.data.media;
          const item = usable(record.id, true);
          if (!item) throw new Error('Media expired or was revoked before dispatch');
          const name = 'image-' + out.length + '.' + item.format;
          const path = join(work, name);
          await writeFile(path, item.bytes, { flag: 'wx' });
          out.push({ type: 'image', data: { summary: part.data.summary,
            sub_type: item.format === 'gif' ? 1 : part.data.sub_type,
            openqq_media: { path, name, size: item.bytes.length, width: item.width, height: item.height, format: item.format } } });
        }
        return { parts: out, cleanup };
      } catch (err) { await cleanup(); throw err; }
    },
    validAttachments(parts) {
      return parts.every(part => part.type !== 'image' || usable(part.data.media.id, true));
    },
    revoke() {
      for (const [id, item] of items) if (item.owner && !isAllowed(item.owner)) remove(id, item);
    },
    async close() {
      items.clear(); size = 0;
      if (dir) await dir.then(root => rm(root, { recursive: true, force: true })).catch(() => {});
    },
  };
}
