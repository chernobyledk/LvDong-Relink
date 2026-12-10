import { createServer } from 'node:http';
import { createHash, randomBytes, randomUUID, timingSafeEqual } from 'node:crypto';
import { TextDecoder } from 'node:util';
import { MAX_MEDIA_BYTES } from './media.mjs';

const MAX_JSON = 24 * 1024 * 1024;
const MAX_CLIENTS = 16;
const MAX_IN_FLIGHT = 32;
const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
const utf8 = new TextDecoder('utf-8', { fatal: true });
// Reject the retired example credential without including its value.
const retiredTokenHash = '84e0c0eafaa95a34c293f278ac52e45ce537bab5e752a00e6959a13ae103b65a';

export function isLocalToken(value) {
  return typeof value === 'string' && /^[A-Za-z0-9_-]{32,96}$/.test(value) &&
    createHash('sha256').update(value).digest('hex') !== retiredTokenHash;
}

export function resolveDesktopToken(value) {
  if (value == null || value === '') return randomBytes(32).toString('base64url');
  if (!isLocalToken(value)) throw new Error('Invalid desktop token; remove wsToken or replace it with a generated token');
  return value;
}

function equalToken(candidate, expected) {
  if (typeof candidate !== 'string' || typeof expected !== 'string') return false;
  const left = Buffer.from(candidate), right = Buffer.from(expected);
  return left.length === right.length && timingSafeEqual(left, right);
}

function sendJson(res, status, payload) {
  if (res.destroyed) return;
  res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' });
  res.end(JSON.stringify(payload));
}

export function actionReply(request, retcode, message, data = null) {
  const echo = request?.echo;
  return { status: retcode === 0 ? 'ok' : 'failed', retcode, data, message,
    ...(retcode ? { wording: message } : {}),
    ...(typeof echo === 'string' || typeof echo === 'number' ? { echo } : {}) };
}

async function readBody(req, max) {
  if (Number(req.headers['content-length']) > max) {
    req.resume();
    throw Object.assign(new Error('Request body too large'), { status: 413 });
  }
  const chunks = [];
  let size = 0;
  for await (const chunk of req.iterator({ destroyOnReturn: false })) {
    size += chunk.length;
    if (size > max) {
      req.resume();
      throw Object.assign(new Error('Request body too large'), { status: 413 });
    }
    chunks.push(chunk);
  }
  return Buffer.concat(chunks, size);
}

function wsFrame(opcode, bytes) {
  const header = Buffer.alloc(bytes.length < 126 ? 2 : bytes.length < 65536 ? 4 : 10);
  header[0] = 0x80 | opcode;
  if (header.length === 2) header[1] = bytes.length;
  else if (header.length === 4) { header[1] = 126; header.writeUInt16BE(bytes.length, 2); }
  else { header[1] = 127; header.writeBigUInt64BE(BigInt(bytes.length), 2); }
  return Buffer.concat([header, bytes]);
}

// The HTTP and WS entry points call the same dispatcher. Only the local
// desktop credential can manage policy or use a desktop-selected image path.
export function startBridgeServer({ port, token, bridgeToken, dispatch, download, upload, bridgeGreeting }) {
  if (!isLocalToken(token)) throw new Error('A valid desktop token is required');
  const validateBridgeToken = (value) => {
    if (value == null) return null;
    if (!isLocalToken(value) || equalToken(value, token)) throw new Error('Bridge requires a separate valid token');
    return value;
  };
  const clients = new Map();
  let currentBridgeToken = validateBridgeToken(bridgeToken);
  function nativeLoopbackRequest(req) {
    const bound = server.address();
    const host = req.headers.host?.toLowerCase();
    return bound !== null && req.headers.origin === undefined &&
      !['cross-site', 'same-site'].includes(req.headers['sec-fetch-site']) &&
      (host === '127.0.0.1:' + bound.port || host === 'localhost:' + bound.port);
  }
  const auth = (req, queryToken) => {
    const authorization = req.headers.authorization;
    const header = /^Bearer ([^\s]+)$/i.exec(authorization ?? '')?.[1];
    if (authorization !== undefined && !header) return null;
    if (equalToken(header, token)) return 'desktop';
    if (equalToken(header ?? queryToken, currentBridgeToken)) return 'bridge';
    return null;
  };
  const handleHttp = async (req, res) => {
    if (!nativeLoopbackRequest(req)) { sendJson(res, 403, { error: 'Native loopback client required' }); return; }
    const path = new URL(req.url, 'http://127.0.0.1').pathname;
    const role = auth(req);
    if (!role) { sendJson(res, 401, { error: 'Unauthorized' }); return; }

    const resource = /^\/relink\/media\/([a-zA-Z0-9_-]{32})$/.exec(path);
    if (req.method === 'GET' && resource) {
      const item = download(resource[1], role);
      if (!item) { sendJson(res, 404, { error: 'Media unavailable, expired, or no longer allowed' }); return; }
      res.writeHead(200, { 'content-type': item.mime, 'content-length': item.bytes.length,
        'cache-control': 'private, no-store', 'x-content-type-options': 'nosniff' });
      res.end(item.bytes);
      return;
    }
    if (req.method === 'POST' && path === '/relink/media') {
      const bytes = await readBody(req, MAX_MEDIA_BYTES);
      if (auth(req) !== role) { sendJson(res, 401, { error: 'Unauthorized' }); return; }
      const item = await upload(bytes, role);
      sendJson(res, 201, item);
      return;
    }
    const match = /^\/(?:onebot\/v11\/)?([a-zA-Z_.][a-zA-Z0-9_.]{0,63})\/?$/.exec(path);
    if (req.method !== 'POST' || !match) { sendJson(res, 404, { error: 'Unknown endpoint' }); return; }
    const body = await readBody(req, MAX_JSON);
    if (auth(req) !== role) { sendJson(res, 401, { error: 'Unauthorized' }); return; }
    const input = body.length ? JSON.parse(utf8.decode(body)) : {};
    if (!input || typeof input !== 'object' || Array.isArray(input)) throw new Error('Expected a JSON object');
    const { echo, ...params } = input;
    const request = { action: match[1], params, echo: req.headers['idempotency-key'] ?? echo ?? randomUUID() };
    sendJson(res, 200, await dispatch(request, role));
  };

  const server = createServer({ requestTimeout: 15000, headersTimeout: 10000 }, (req, res) => {
    handleHttp(req, res).catch(error => {
      if (error instanceof SyntaxError || error instanceof TypeError)
        sendJson(res, 400, { error: 'Invalid request' });
      else if (error.status === 403 || error.status === 413)
        sendJson(res, error.status, { error: error.status === 403 ? 'Forbidden' : 'Request body too large' });
      else sendJson(res, 500, { error: 'Request could not complete' });
    });
  });
  server.maxConnections = 40;
  server.on('upgrade', (req, socket, head) => {
    socket.on('error', () => socket.destroy());
    if (!nativeLoopbackRequest(req)) {
      socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n');
      return;
    }
    let url;
    try { url = new URL(req.url, 'http://127.0.0.1'); }
    catch { socket.destroy(); return; }
    const role = auth(req, url.searchParams.get('access_token'));
    if (!role) { socket.end('HTTP/1.1 401 Unauthorized\r\nConnection: close\r\n\r\n'); return; }
    if (!['/', '/ws', '/onebot/v11/ws'].includes(url.pathname) ||
        req.headers.upgrade?.toLowerCase() !== 'websocket' || req.headers['sec-websocket-version'] !== '13' ||
        !/^[A-Za-z0-9+/]{22}==$/.test(req.headers['sec-websocket-key'] ?? '') ||
        clients.size >= MAX_CLIENTS) {
      socket.end('HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n');
      return;
    }
    const greeting = role === 'bridge' ? bridgeGreeting() : null;
    if (role === 'bridge' && !greeting) {
      socket.end('HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\nRetry-After: 1\r\n\r\n');
      return;
    }
    const accept = createHash('sha1').update(req.headers['sec-websocket-key'] + WS_GUID).digest('base64');
    socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + accept + '\r\n\r\n');
    clients.set(socket, role);
    socket.on('close', () => clients.delete(socket));

    let fragments = null, total = 0, inFlight = 0;
    let pending = Buffer.allocUnsafe(4096), buffered = 0;
    const send = (opcode, bytes) => {
      if (socket.destroyed || socket.writableEnded) return;
      if (socket.writableLength + bytes.length > MAX_JSON * 2) { socket.destroy(); return; }
      socket.write(wsFrame(opcode, bytes));
    };
    socket.writeMessage = data => send(1, data);
    const read = chunk => {
      const needed = buffered + chunk.length;
      if (needed > MAX_JSON + 64 * 1024) { socket.destroy(); return; }
      if (needed > pending.length) {
        const larger = Buffer.allocUnsafe(Math.max(needed, pending.length * 2));
        pending.copy(larger, 0, 0, buffered);
        pending = larger;
      }
      chunk.copy(pending, buffered);
      buffered = needed;
      let offset = 0;
      while (buffered - offset >= 2) {
        const first = pending[offset], second = pending[offset + 1];
        const opcode = first & 15, fin = (first & 128) !== 0, control = opcode >= 8;
        if ((first & 112) || !(second & 128) || ![0, 1, 8, 9, 10].includes(opcode)) { socket.destroy(); return; }
        const lengthCode = second & 127;
        if (control && (!fin || lengthCode > 125)) { socket.destroy(); return; }
        const ext = lengthCode === 126 ? 2 : lengthCode === 127 ? 8 : 0;
        const mask = offset + 2 + ext, start = mask + 4;
        if (buffered < start) break;
        const length = ext === 8 ? Number(pending.readBigUInt64BE(offset + 2)) :
          ext === 2 ? pending.readUInt16BE(offset + 2) : lengthCode;
        if (length > MAX_JSON || (!control && total + length > MAX_JSON)) { socket.destroy(); return; }
        if (buffered - start < length) break;
        const bytes = Buffer.allocUnsafe(length);
        for (let i = 0; i < length; i++) bytes[i] = pending[start + i] ^ pending[mask + (i & 3)];
        offset = start + length;
        if (opcode === 8) { send(8, bytes); socket.end(); return; }
        if (opcode === 9) { send(10, bytes); continue; }
        if (opcode === 10) continue;
        if ((opcode === 0) !== (fragments !== null)) { socket.destroy(); return; }
        if (!fin) {
          fragments ??= [];
          fragments.push(bytes);
          total += length;
          continue;
        }
        const payload = fragments ? Buffer.concat([...fragments, bytes], total + length) : bytes;
        fragments = null; total = 0;
        let request;
        try { request = JSON.parse(utf8.decode(payload)); }
        catch { send(1, Buffer.from(JSON.stringify(actionReply({}, 1400, 'Invalid JSON action')))); continue; }
        if (inFlight >= MAX_IN_FLIGHT) {
          send(1, Buffer.from(JSON.stringify(actionReply(request, 1409, 'Too many pending actions'))));
          continue;
        }
        inFlight++;
        dispatch(request, role).then(response => send(1, Buffer.from(JSON.stringify(response))))
          .catch(() => send(1, Buffer.from(JSON.stringify(actionReply(request, 1500, 'Action failed')))))
          .finally(() => { inFlight--; });
      }
      if (offset) {
        pending.copy(pending, 0, offset, buffered);
        buffered -= offset;
        if (buffered === 0 && pending.length > 1024 * 1024) pending = Buffer.allocUnsafe(4096);
      }
    };
    socket.on('data', read);
    if (greeting) socket.writeMessage(Buffer.from(JSON.stringify(greeting)));
    if (head.length) read(head);
  });

  return {
    listen() { return new Promise((resolve, reject) => {
      server.once('error', reject);
      server.listen(port, '127.0.0.1', () => {
        server.removeListener('error', reject);
        resolve(server.address().port);
      });
    }); },
    broadcast(event, onlyDesktop = false) {
      const payload = Buffer.from(JSON.stringify(event));
      for (const [socket, role] of clients) if (!onlyDesktop || role === 'desktop') socket.writeMessage(payload);
    },
    countBridge() { return [...clients.values()].filter(role => role === 'bridge').length; },
    setBridgeToken(next) {
      next = validateBridgeToken(next);
      if (next === currentBridgeToken) return;
      currentBridgeToken = next;
      for (const [socket, role] of clients) if (role === 'bridge') socket.destroy();
    },
    closeClients() { for (const socket of clients.keys()) socket.destroy(); },
    close() {
      this.closeClients();
      server.closeAllConnections();
      return new Promise(resolve => server.close(resolve));
    },
  };
}
