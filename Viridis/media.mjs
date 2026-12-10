// viridis — local image inspection for outbound QQ rich media.
// The QQ kernel stages the file into its own media directory; this module only
// validates the user-selected local file and supplies the dimensions/format
// that picElement requires. It never downloads or executes anything.
import { readFileSync, statSync } from 'node:fs';
import { basename, resolve } from 'node:path';

export const MAX_MEDIA_BYTES = 16 * 1024 * 1024;
const WINDOWS_ABSOLUTE = /^(?:[A-Za-z]:[\\/]|\\\\)/;

function png(buffer) {
  if (buffer.length < 24 || buffer.readUInt32BE(0) !== 0x89504e47 ||
      buffer.toString('latin1', 12, 16) !== 'IHDR') return null;
  const width = buffer.readUInt32BE(16), height = buffer.readUInt32BE(20);
  return width > 0 && height > 0 ? { width, height, format: 'png' } : null;
}

function gif(buffer) {
  const signature = buffer.toString('latin1', 0, 6);
  if (buffer.length < 10 || (signature !== 'GIF87a' && signature !== 'GIF89a')) return null;
  const width = buffer.readUInt16LE(6), height = buffer.readUInt16LE(8);
  return width > 0 && height > 0 ? { width, height, format: 'gif' } : null;
}

function jpeg(buffer) {
  if (buffer.length < 4 || buffer[0] !== 0xff || buffer[1] !== 0xd8) return null;
  let offset = 2;
  while (offset + 9 < buffer.length) {
    if (buffer[offset] !== 0xff) { offset++; continue; }
    const marker = buffer[offset + 1];
    offset += 2;
    if (marker === 0xd8 || marker === 0xd9) continue;
    if (offset + 2 > buffer.length) return null;
    const length = buffer.readUInt16BE(offset);
    if (length < 2 || offset + length > buffer.length) return null;
    if ([0xc0, 0xc1, 0xc2, 0xc3, 0xc5, 0xc6, 0xc7, 0xc9, 0xca, 0xcb, 0xcd, 0xce, 0xcf].includes(marker)) {
      if (length < 7) return null;
      const height = buffer.readUInt16BE(offset + 3);
      const width = buffer.readUInt16BE(offset + 5);
      return width > 0 && height > 0 ? { width, height, format: 'jpeg' } : null;
    }
    offset += length;
  }
  return null;
}

function webp(buffer) {
  if (buffer.length < 30 || buffer.toString('latin1', 0, 4) !== 'RIFF' ||
      buffer.toString('latin1', 8, 12) !== 'WEBP') return null;
  const chunk = buffer.toString('latin1', 12, 16);
  if (chunk === 'VP8X') {
    const width = 1 + buffer.readUIntLE(24, 3), height = 1 + buffer.readUIntLE(27, 3);
    return width > 0 && height > 0 ? { width, height, format: 'webp' } : null;
  }
  if (chunk === 'VP8 ' && buffer.length >= 30) {
    const width = buffer.readUInt16LE(26) & 0x3fff, height = buffer.readUInt16LE(28) & 0x3fff;
    return width > 0 && height > 0 ? { width, height, format: 'webp' } : null;
  }
  return null;
}

export function inspectMedia(input) {
  if (typeof input !== 'string' || input.length > 32767 || !WINDOWS_ABSOLUTE.test(input))
    throw Object.assign(new Error('Image path must be an absolute Windows path'), { code: 'MEDIA_PATH' });
  const file = resolve(input);
  let stat;
  try { stat = statSync(file); }
  catch { throw Object.assign(new Error('Image file not found'), { code: 'MEDIA_PATH' }); }
  if (!stat.isFile() || stat.size < 1 || stat.size > MAX_MEDIA_BYTES)
    throw Object.assign(new Error('Image must be a file between 1 byte and 16 MiB'), { code: 'MEDIA_SIZE' });
  let buffer;
  try { buffer = readFileSync(file); }
  catch { throw Object.assign(new Error('Image file cannot be read'), { code: 'MEDIA_READ' }); }
  const meta = inspectImageBytes(buffer);
  const name = basename(file);
  if (!name || name.length > 255 || /[\u0000-\u001f]/.test(name))
    throw Object.assign(new Error('Image file name is invalid'), { code: 'MEDIA_NAME' });
  return Object.freeze({ path: file, name, size: buffer.length, ...meta });
}

export function inspectImageBytes(buffer) {
  if (!Buffer.isBuffer(buffer) || !buffer.length || buffer.length > MAX_MEDIA_BYTES)
    throw Object.assign(new Error('Image must be 1 byte to 16 MiB'), { code: 'MEDIA_SIZE' });
  const meta = png(buffer) || gif(buffer) || jpeg(buffer) || webp(buffer);
  if (!meta) throw Object.assign(new Error('Supported image formats are PNG, JPEG, GIF and WebP'), { code: 'MEDIA_FORMAT' });
  if (meta.width > 20000 || meta.height > 20000 || meta.width * meta.height > 40_000_000)
    throw Object.assign(new Error('Image dimensions exceed the pixel limit'), { code: 'MEDIA_SIZE' });
  return meta;
}
