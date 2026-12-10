import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createCommandRouter } from '../local-commands.mjs';

test('brand command and unknown command silence in the public edition', async () => {
  const sent = [];
  const router = createCommandRouter({
    account: '10001',
    version: 'lvdong-relink-1.0',
    policy: { adminOnly: false, admins: [], allowMemberAdd: false, allowMemberLibrary: false },
    send: async (context, text) => { sent.push(text); return { retcode: 0 }; },
    backend: () => ({ online: true, bridges: 0, reverse: 'idle' }),
  });
  const event = text => ({ message: [{ type: 'text', data: { text } }] });
  const context = { chatType: 1, target: '10002', sender: '10002', atSelf: false };
  const current = router.classify(event('/lvdong'), { ...context, messageId: '8201' });
  assert.equal(current.handled, true);
  await current.run();
  assert.equal(sent.length, 1);
  assert.match(sent[0], /^LvDong Relink lvdong-relink-1\.0 /);
  const former = router.classify(event('/ivy'), { ...context, messageId: '8202' });
  if (former.run) await former.run();
  assert.equal(sent.length, 1);
});
