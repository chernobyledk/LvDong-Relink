import { createHash } from 'node:crypto';

const MAX_FRAME_BYTES = 24 * 1024 * 1024;
const MAX_REQUESTS = 32;

export function parseReverseEndpoint(params) {
  const port = params?.port;
  const token = params?.token ?? '';
  const instance = params?.instance ?? '';
  if (!Number.isSafeInteger(port) || port < 1024 || port > 65535 ||
      typeof token !== 'string' || !/^[\x21-\x7e]{1,256}$/.test(token) ||
      typeof instance !== 'string' || !/^[a-zA-Z0-9-]{1,80}$/.test(instance))
    throw new TypeError('Expected local OneBot port, instance and access token');
  return { port, token, instance };
}

function readRequest(text) {
  // aiocqhttp sends Python integers for get_msg. Preserve the original decimal
  // representation before converting the request to the common dispatcher.
  return JSON.parse(text, (key, value, context) => {
    if ((key === 'message_id' || key === 'id') && typeof value === 'number' &&
        !Number.isSafeInteger(value) && /^[1-9]\d{0,19}$/.test(context?.source ?? ''))
      return context.source;
    return value;
  });
}

export function createReverseOneBot({ account, dispatch, greeting, adaptEvent }) {
  let settings = null, socket = null, retry = null, opening = null;
  let active = false, attempts = 0, state = 'idle', reason = '';
  let pending = 0;

  const disconnectSocket = () => {
    clearTimeout(retry);
    clearTimeout(opening);
    retry = opening = null;
    const previous = socket;
    socket = null;
    if (previous) {
      try { previous.close(1000, 'LvDong Relink session closed'); } catch { }
    }
  };

  function send(link, body) {
    if (link !== socket || link.readyState !== WebSocket.OPEN) return;
    const frame = JSON.stringify(body);
    if (Buffer.byteLength(frame) > MAX_FRAME_BYTES || link.bufferedAmount > MAX_FRAME_BYTES) return;
    try { link.send(frame); } catch { }
  }

  function reconnect() {
    if (!settings || !active) return;
    state = 'reconnecting';
    retry = setTimeout(connect, Math.min(12_000, 500 * 2 ** Math.min(attempts++, 5)));
    retry.unref();
  }

  function connect() {
    retry = null;
    if (!settings || !active) return;
    state = 'connecting';
    reason = '';
    const { port, token, instance } = settings;
    const headers = { 'X-Self-ID': account, 'X-Client-Role': 'Universal' };
    headers.Authorization = 'Bearer ' + token;
    let link;
    try { link = new WebSocket('ws://127.0.0.1:' + port + '/ws', { headers }); }
    catch {
      reason = 'endpoint-or-authentication';
      reconnect();
      return;
    }
    socket = link;
    pending = 0;
    opening = setTimeout(() => {
      if (socket !== link || link.readyState === WebSocket.OPEN) return;
      reason = 'handshake-timeout';
      disconnectSocket();
      reconnect();
    }, 6000);
    opening.unref();
    link.addEventListener('open', () => {
      if (socket !== link) return;
      clearTimeout(opening);
      state = 'connected';
      reason = '';
      attempts = 0;
      const event = greeting();
      if (event) send(link, event);
    });
    link.addEventListener('error', () => {
      if (socket === link) reason = 'endpoint-or-authentication';
    });
    link.addEventListener('close', () => {
      if (socket !== link) return;
      clearTimeout(opening);
      socket = null;
      reason ||= 'connection-closed';
      reconnect();
    });
    link.addEventListener('message', async ({ data }) => {
      if (socket !== link || typeof data !== 'string' || Buffer.byteLength(data) > MAX_FRAME_BYTES) return;
      let request;
      try { request = readRequest(data); } catch { return; }
      if (!request || typeof request.action !== 'string') return;
      const rawEcho = request.echo;
      const validEcho = typeof rawEcho === 'string' && rawEcho.length <= 128 ||
        Number.isSafeInteger(rawEcho) ||
        rawEcho && typeof rawEcho === 'object' && Object.keys(rawEcho).length === 1 && Number.isSafeInteger(rawEcho.seq);
      if (!validEcho) return;
      if (pending >= MAX_REQUESTS) {
        send(link, { status: 'failed', retcode: 1409, data: null, wording: 'Too many pending actions', echo: rawEcho });
        return;
      }
      const echo = 'astrbot:' + createHash('sha256').update(JSON.stringify([instance, rawEcho])).digest('hex');
      pending++;
      try {
        const reply = await dispatch({ ...request, echo }, 'bridge',
          () => socket === link && link.readyState === WebSocket.OPEN);
        const data = request.action === 'get_msg' && reply.retcode === 0 ? adaptEvent(reply.data) : reply.data;
        send(link, { ...reply, data, echo: rawEcho });
      } catch {
        send(link, { status: 'failed', retcode: 1500, data: null, wording: 'Action failed', echo: rawEcho });
      } finally {
        if (socket === link) pending--;
      }
    });
  }

  return {
    configure(next) {
      if (settings && next && settings.port === next.port && settings.token === next.token && settings.instance === next.instance)
        return;
      disconnectSocket();
      settings = next;
      attempts = 0;
      state = settings ? 'waiting-host' : 'idle';
      reason = '';
      if (active && settings) connect();
    },
    ready() {
      active = true;
      if (settings && !socket && !retry) connect();
    },
    close() {
      active = false;
      disconnectSocket();
      state = settings ? 'waiting-host' : 'idle';
      reason = '';
    },
    publish(event) {
      if (socket?.readyState === WebSocket.OPEN) send(socket, adaptEvent(event));
    },
    status() { return { state, reason, port: settings?.port ?? null }; },
  };
}
