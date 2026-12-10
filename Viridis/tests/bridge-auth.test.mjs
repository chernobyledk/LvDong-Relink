import assert from 'node:assert/strict';
import { once } from 'node:events';
import { request } from 'node:http';
import { test } from 'node:test';
import { isLocalToken, resolveDesktopToken, startBridgeServer } from '../bridge-server.mjs';

function upgrade(port, path, authorization, context = {}) {
  return new Promise((resolve, reject) => {
    const headers = {
      Connection: 'Upgrade',
      Upgrade: 'websocket',
      'Sec-WebSocket-Version': '13',
      'Sec-WebSocket-Key': Buffer.alloc(16, 1).toString('base64'),
      ...context,
    };
    if (authorization !== undefined) headers.Authorization = authorization;
    const req = request({ host: '127.0.0.1', port, path, headers });
    req.on('upgrade', (res, socket) => resolve({ status: res.statusCode, socket }));
    req.on('response', res => { res.resume(); resolve({ status: res.statusCode }); });
    req.on('error', reject);
    req.setTimeout(1500, () => req.destroy(new Error('Upgrade timed out')));
    req.end();
  });
}

test('local tokens are generated securely and invalid supplied credentials fail before listening', () => {
  const first = resolveDesktopToken();
  const second = resolveDesktopToken('');
  assert.match(first, /^[A-Za-z0-9_-]{43}$/);
  assert.notEqual(first, second);
  assert.equal(resolveDesktopToken(first), first);
  assert.equal(isLocalToken(''), false);
  assert.throws(() => resolveDesktopToken('short'), /Invalid desktop token/);
  assert.throws(() => startBridgeServer({ token: '' }), /valid desktop token/);
  assert.throws(() => startBridgeServer({ token: first, bridgeToken: '' }), /separate valid token/);
  assert.throws(() => startBridgeServer({ token: first, bridgeToken: first }), /separate valid token/);
  if (process.env.LVDONG_TEST_RETIRED_TOKEN) {
    assert.equal(isLocalToken(process.env.LVDONG_TEST_RETIRED_TOKEN), false);
    assert.throws(() => resolveDesktopToken(process.env.LVDONG_TEST_RETIRED_TOKEN), /Invalid desktop token/);
  }
});

test('HTTP and WS on localhost require the proper role credential, including after rotation', { timeout: 8000 }, async t => {
  const desktop = resolveDesktopToken();
  const bridge = resolveDesktopToken();
  const server = startBridgeServer({
    port: 0, token: desktop, bridgeToken: bridge,
    async dispatch(frame, role) { return { role, echo: frame.echo }; },
    bridgeGreeting: () => ({ post_type: 'meta_event' }),
  });
  const port = await server.listen();
  t.after(() => server.close());
  const base = 'http://127.0.0.1:' + port + '/get_status';
  const action = headers => fetch(base, {
    method: 'POST', headers, body: JSON.stringify({ echo: 'auth-test' }),
  });

  assert.equal((await action()).status, 401);
  assert.equal((await action({ Authorization: 'Bearer wrong-token' })).status, 401);
  assert.equal((await action({ Authorization: 'Bearer ' + desktop, Origin: 'null' })).status, 403);
  assert.equal((await action({ Authorization: 'Bearer ' + desktop, Origin: 'https://browser.example' })).status, 403);
  assert.deepEqual(await (await action({ Authorization: 'Bearer ' + desktop })).json(), {
    role: 'desktop', echo: 'auth-test',
  });
  assert.deepEqual(await (await action({ Authorization: 'Bearer ' + bridge })).json(), {
    role: 'bridge', echo: 'auth-test',
  });

  assert.equal((await upgrade(port, '/ws')).status, 401);
  assert.equal((await upgrade(port, '/ws?access_token=')).status, 401);
  assert.equal((await upgrade(port, '/ws?access_token=' + desktop)).status, 401);
  assert.equal((await upgrade(port, '/ws?access_token=' + bridge, 'Basic bad')).status, 401);
  assert.equal((await upgrade(port, '/ws?access_token=' + bridge, undefined, { Origin: 'https://browser.example' })).status, 403);
  assert.equal((await upgrade(port, '/ws', 'Bearer ' + desktop, { Host: 'unrelated.example:' + port })).status, 403);
  const controlSocket = await upgrade(port, '/ws', 'Bearer ' + desktop);
  assert.equal(controlSocket.status, 101);
  controlSocket.socket.destroy();
  const bridgeSocket = await upgrade(port, '/ws?access_token=' + bridge);
  assert.equal(bridgeSocket.status, 101);
  const closed = once(bridgeSocket.socket, 'close');
  bridgeSocket.socket.resume();
  const replacement = resolveDesktopToken();
  server.setBridgeToken(replacement);
  await closed;
  assert.equal((await action({ Authorization: 'Bearer ' + bridge })).status, 401);
  assert.equal((await upgrade(port, '/ws?access_token=' + bridge)).status, 401);
  const reconnected = await upgrade(port, '/ws?access_token=' + replacement);
  assert.equal(reconnected.status, 101);
  reconnected.socket.destroy();
  server.setBridgeToken(null);
  assert.equal((await upgrade(port, '/ws?access_token=' + replacement)).status, 401);
});
