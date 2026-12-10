import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { resolveDesktopToken } from '../bridge-server.mjs';
import { createManager } from '../manager.mjs';
import { parseReverseEndpoint } from '../reverse-onebot.mjs';

test('reverse bridge configuration rejects missing or invalid credentials', () => {
  const values = { port: 3001, instance: 'local-fixture' };
  assert.throws(() => parseReverseEndpoint(values), /access token/);
  assert.throws(() => parseReverseEndpoint({ ...values, token: 'two words' }), /access token/);
  const token = resolveDesktopToken();
  assert.deepEqual(parseReverseEndpoint({ ...values, token }), { ...values, token });
});

test('command policy is isolated by role and account, and manager stops cleanly', { timeout: 8000 }, async t => {
  const directory = mkdtempSync(join(tmpdir(), 'lvdong-policy-test-'));
  const file = join(directory, 'command-policy.json');
  t.after(() => rmSync(directory, { force: true, recursive: true }));
  const identity = { pid: 10001, bornMs: 1 };
  const desktop = resolveDesktopToken();
  const bridge = resolveDesktopToken();
  const source = Symbol('test transport');
  const ready = { ...identity, selfId: '10001', generation: 'fixture-generation',
    initialized: true, listenerRegistered: true, accountVerified: true, canReceive: true, canSend: true };
  let stopped = false;
  const options = {
    account: '10001', scope: 'general', port: 0, token: desktop, bridgeToken: bridge,
    expectedProcess: identity, commandFile: file, report() {},
    host: {
      request() { assert.fail('Policy must not call the transport'); },
      requestStop({ stopId }) {
        manager.frame(source, { ...ready, type: 'stopped', stopId, complete: true,
          listenerWithdrawn: true, workDrained: true, resourcesReturned: true });
      },
    },
  };
  const manager = createManager(options);
  t.after(async () => { if (!stopped) await manager.stop(1000); });
  const port = await manager.listen();
  const address = 'http://127.0.0.1:' + port;
  const call = async (token, action, params = {}) => {
    const response = await fetch(address + '/' + action, {
      method: 'POST', headers: { Authorization: 'Bearer ' + token }, body: JSON.stringify(params),
    });
    assert.equal(response.status, 200);
    return response.json();
  };
  assert.equal((await call(bridge, 'set_command_policy', { admins: ['10002'] })).retcode, 1403);
  assert.equal((await call(bridge, 'get_command_policy')).retcode, 1403);
  assert.equal((await call(bridge, 'get_status')).retcode, 0);
  assert.equal((await call(desktop, 'set_command_policy', { self_id: '10001', account: '10002' })).retcode, 1403);
  assert.equal((await call(desktop, 'set_command_policy', { admins: ['not-an-account'] })).retcode, 1400);
  const initial = await call(desktop, 'get_command_policy');
  assert.equal(initial.data.adminOnly, true);
  const updated = await call(desktop, 'set_command_policy', { self_id: '10001', admins: ['10002'], adminOnly: true });
  assert.equal(updated.data.persisted, true);
  assert.deepEqual(JSON.parse(readFileSync(file, 'utf8')).admins, ['10002']);
  assert.throws(() => createManager({ ...options, account: '10002' }), /different QQ account/);
  assert.equal(manager.connected(source, identity), true);
  assert.equal(manager.frame(source, { ...ready, type: 'text-ready' }), true);
  assert.equal((await call(desktop, 'get_status', { relink_generation: 'stale' })).retcode, 1403);
  const result = await manager.stop(1000);
  stopped = true;
  assert.equal(result.outcome, 'success');
  await assert.rejects(fetch(address + '/get_status'));
});
