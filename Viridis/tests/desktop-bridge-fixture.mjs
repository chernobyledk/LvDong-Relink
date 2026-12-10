// Synthetic Hazel for the desktop acceptance profile. No QQ process is opened.
import { readFileSync } from 'node:fs';
import { randomUUID } from 'node:crypto';
import { createManager } from '../manager.mjs';

const config = JSON.parse(readFileSync(process.argv[3], 'utf8'));
if (process.argv[2] !== '--start' || config.account !== '10001' || config.send !== 'qa-fixture')
  throw new Error('An isolated desktop acceptance configuration is required.');
const expected = { pid: 10001, bornMs: 1 };
const source = Symbol('synthetic Hazel');
const generation = 'desktop-qa-' + randomUUID();
const identity = { ...expected, selfId: config.account, generation, initialized: true,
  accountVerified: true, listenerRegistered: true, canReceive: true, canSend: true };
let sequence = 0, inboundEvents = 0;
const manager = createManager({
  account: config.account, port: config.port, token: config.desktopToken, bridgeToken: config.bridgeToken,
  scope: 'general', allowSend: true, expectedProcess: expected, heartbeatMs: 500, healthTimeoutMs: 5000,
  access: { enabled: true, groups: ['20001'], users: ['10002'] },
  report({ pid, bornMs, ...frame }) { console.log(JSON.stringify({ ...frame, ws: config.port })); },
  host: {
    async request(request) {
      const list = request.action === 'get_group_list' ? [{ group_id: 20001, group_name: '验收群' }] :
        request.action === 'get_friend_list' ? [{ user_id: 10002, nickname: '验收好友' }] : null;
      const data = list ?? { accepted: true, confirmed: request.action !== 'send_poke',
        ...(request.action === 'send_poke' ? {} : { message_id: '800000' + ++sequence }) };
      return { generation, result: { status: 'ok', retcode: 0, data } };
    },
    requestStop({ stopId }) {
      manager.frame(source, { ...identity, type: 'stopped', stopId, complete: true,
        listenerWithdrawn: true, workDrained: true, resourcesReturned: true });
    },
  },
});
await manager.listen();
manager.connected(source, expected);
manager.frame(source, { ...identity, type: 'text-ready' });
const clock = setInterval(() => {
  manager.frame(source, { ...identity, type: 'health' });
  manager.frame(source, { ...identity, type: 'event', event: {
    post_type: 'message', message_type: 'group', sub_type: 'normal', self_id: 10001,
    user_id: 10002, group_id: 20001, message_id: '900000' + ++sequence,
    message: [{ type: 'text', data: { text: ++inboundEvents % 13 === 0 ? '/help' : '桌面回环验收事件' } }],
  } });
}, 550);
process.stdin.resume();
process.stdin.once('end', async () => {
  clearInterval(clock);
  await manager.stop();
});
