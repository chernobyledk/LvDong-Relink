// OneBot-facing lifecycle for the native-host candidate. The host supplies
// process/session evidence and owns the underlying resources.
import { createHash, randomUUID } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createScheduler } from './scheduler.mjs';
import { MAX_MEDIA_BYTES } from './media.mjs';
import { actionReply as reply, isLocalToken, startBridgeServer } from './bridge-server.mjs';
import { createReverseOneBot, parseReverseEndpoint } from './reverse-onebot.mjs';
import { createDirectConnection, parseDirectConfig, probeDirect } from './direct-backends.mjs';
import { diagnosticTrail } from './diagnostics.mjs';
import { canInteract, groupId as isGroup, loadAccess, msgId, parseAccess, parseQuotaPref, qqId, saveAccess, unrestricted } from './access-policy.mjs';
import { createMediaLibrary } from './media-library.mjs';
import { createLibraryStore } from './library-store.mjs';
import { createCommandRouter } from './local-commands.mjs';
import { createClaimStore } from './coordination.mjs';
import { loadCommandPolicy, parseCommandPolicy, saveCommandPolicy, defaultCommandPolicy } from './command-policy.mjs';

const ownPath = fileURLToPath(import.meta.url);
// Known-good QQ builds are declared in compatibility.json (version and
// wrapper.node SHA-256). Users on another build get a detected-facts error
// instead of a silent attempt against an unverified client.
const versionFile = [join(dirname(ownPath), 'version.json'), resolve(dirname(ownPath), '..', 'version.json')].find(existsSync);
const appInfo = (() => { try { return JSON.parse(readFileSync(versionFile, 'utf8')); } catch { return { app_name: 'LvDong Relink', app_version: 'lvdong-relink-1.0', protocol_version: 'v11', feature_version: 10 }; } })();
const identityMatches = (left, right) => left?.pid === right?.pid && left?.bornMs === right?.bornMs;
const verified = frame => ['initialized', 'accountVerified', 'listenerRegistered', 'canReceive', 'canSend']
  .every(key => frame[key] === true);
const stopKeys = ['listenerWithdrawn', 'workDrained', 'resourcesReturned'];
const stopExit = Object.freeze({ success: 0, failed: 2, timeout: 3, unknown: 4 });

function classifyStop(receipt, outcome) {
  const evidence = Object.fromEntries(stopKeys.map(key => [key,
    typeof receipt?.[key] === 'boolean' ? receipt[key] : null]));
  if (receipt?.complete === true && Object.values(evidence).every(value => value === true)) outcome = 'success';
  else if (receipt?.complete === false && Object.values(evidence).includes(false)) outcome = 'failed';
  else if (receipt?.complete === false && receipt.cleanupState === 'timeout') outcome = 'timeout';
  return { outcome, exitCode: stopExit[outcome], evidence,
    ...(typeof receipt?.cleanupReason === 'string' ? { reason: receipt.cleanupReason } : {}) };
}

// One verified generation per manager instance. A lost source fences that
// instance. Restart creates a new instance and a new public connection.
const SEGMENT_LIMIT = 16;
const MAX_CARD_BYTES = 65536;
const MEDIA_CAPS = capabilities => capabilities?.media && typeof capabilities.media === 'object'
  ? capabilities.media : capabilities || {};
function capability(media, key, legacy) {
  return typeof media?.[key]?.send === 'boolean' ? media[key].send :
    media?.[key] === true || legacy === true;
}
function markdownValue(value) {
  return typeof value === 'string' && value.trim() && value.length <= MAX_CARD_BYTES &&
    !value.includes('\u0000') && value.isWellFormed() && Buffer.byteLength(value) <= MAX_CARD_BYTES
    ? value : null;
}
function jsonValue(value) {
  if (typeof value !== 'string' || !value.trim() || value.length > MAX_CARD_BYTES ||
      value.includes('\u0000') || Buffer.byteLength(value) > MAX_CARD_BYTES) return null;
  try { const parsed = JSON.parse(value);
    return parsed !== null && typeof parsed === 'object' ? value : null;
  } catch { return null; }
}
function xmlValue(value) {
  if (typeof value !== 'string' || !value.trim() || value.length > MAX_CARD_BYTES ||
      Buffer.byteLength(value) > MAX_CARD_BYTES || /[\u0000\u0001-\u0008\u000b\u000c\u000e-\u001f]/.test(value)) return null;
  const source = value.trim();
  if (!source.startsWith('<') || !source.endsWith('>') ||
      /<!doctype|<!entity|<\?xml-stylesheet|<script|javascript:/i.test(source)) return null;
  const tokens = /<!--[\s\S]*?-->|<\?[\s\S]*?\?>|<!\[CDATA\[[\s\S]*?\]\]>|<\/?([A-Za-z_][\w:.-]*)(?:\s[^<>]*?)?\/?>/g;
  const stack = [];
  let index = 0, rootSeen = false, rootClosed = false, match;
  while ((match = tokens.exec(source))) {
    if (source.slice(index, match.index).includes('<')) return null;
    index = match.index + match[0].length;
    if (match[0].startsWith('<!') || match[0].startsWith('<?')) continue;
    const name = match[1];
    if (!name) continue;
    const closing = match[0].startsWith('</'), selfClosing = match[0].endsWith('/>');
    if (closing) {
      if (stack.pop() !== name) return null;
      if (!stack.length) rootClosed = true;
    } else {
      if (rootClosed) return null;
      rootSeen = true;
      if (selfClosing) { if (!stack.length) rootClosed = true; } else stack.push(name);
    }
  }
  return index === source.length && rootSeen && !stack.length && rootClosed ? source : null;
}
// Validate and enrich outbound segments. Image metadata is computed locally
// from the selected file; the kernel re-checks size and stages the bytes.
async function prepareMessageSegments(message, capabilities, maxTextLength, library, role) {
  if (typeof message === 'string') message = [{ type: 'text', data: { text: message } }];
  if (!Array.isArray(message) || message.length < 1 || message.length > SEGMENT_LIMIT)
    throw Object.assign(new Error('Message must contain 1..16 segments'), { retcode: 1400 });
  const parts = [];
  let textChars = 0, textBytes = 0, mediaBytes = 0, cardBytes = 0, replies = 0, content = false;
  const media = MEDIA_CAPS(capabilities);
  for (const segment of message) {
    if (!segment || typeof segment !== 'object' || typeof segment.type !== 'string')
      throw Object.assign(new Error('Invalid message segment'), { retcode: 1400 });
    const data = segment.data && typeof segment.data === 'object' && !Array.isArray(segment.data) ? segment.data : {};
    if (segment.type === 'text') {
      if (!capability(media, 'text', capabilities?.text?.send) ||
          typeof data.text !== 'string' || !data.text.length || !data.text.trim() ||
          !data.text.isWellFormed())
        throw Object.assign(new Error('Text segment outside current capability'), { retcode: 1400 });
      textChars += data.text.length; textBytes += Buffer.byteLength(data.text);
      if (textChars > maxTextLength || textBytes > 65536)
        throw Object.assign(new Error('Text exceeds the configured limit'), { retcode: 1400 });
      parts.push({ type: 'text', data: { text: data.text } }); content = true;
    } else if (segment.type === 'reply') {
      if (!capability(media, 'reply', capabilities?.reply))
        throw Object.assign(new Error('Kernel does not advertise reply'), { retcode: 1502 });
      const id = data.message_id ?? data.id;
      if ((!msgId(id) && !Number.isSafeInteger(id)) || !msgId(String(id)) || replies++)
        throw Object.assign(new Error('A message may quote at most one valid message'), { retcode: 1400 });
      parts.push({ type: 'reply', data: { message_id: String(id) } });
    } else if (segment.type === 'face' || segment.type === 'dice' || segment.type === 'rps') {
      if (!capability(media, 'face', capabilities?.face))
        throw Object.assign(new Error('Kernel does not advertise face/emoji'), { retcode: 1502 });
      if (segment.type === 'face') {
        const id = Number(data.id);
        if (!Number.isSafeInteger(id) || id < 0 || id > 100000)
          throw Object.assign(new Error('Face id must be 0..100000'), { retcode: 1400 });
        parts.push({ type: 'face', data: { id } });
      } else parts.push({ type: segment.type, data: {} });
      content = true;
    } else if (segment.type === 'mface') {
      if (!capability(media, 'mface', capabilities?.mface))
        throw Object.assign(new Error('Kernel does not advertise market faces'), { retcode: 1502 });
      const emojiId = typeof data.emoji_id === 'string' ? data.emoji_id.trim() : '';
      const packageId = Number(data.emoji_package_id);
      if (!emojiId || emojiId.length > 128 || !Number.isSafeInteger(packageId) || packageId < 1 || packageId > 0x7fffffff)
        throw Object.assign(new Error('Market face id/package outside scope'), { retcode: 1400 });
      parts.push({ type: 'mface', data: { emoji_id: emojiId, emoji_package_id: packageId,
        key: typeof data.key === 'string' ? data.key.slice(0, 512) : '',
        summary: typeof data.summary === 'string' ? data.summary.slice(0, 64) : '' } });
      content = true;
    } else if (segment.type === 'markdown') {
      if (!capability(media, 'markdown', capabilities?.markdown))
        throw Object.assign(new Error('Kernel does not advertise Markdown'), { retcode: 1502 });
      const value = markdownValue(data.content ?? data.text);
      if (!value) throw Object.assign(new Error('Markdown content is empty, too large, or invalid'), { retcode: 1400 });
      cardBytes += Buffer.byteLength(value);
      if (cardBytes > MAX_CARD_BYTES) throw Object.assign(new Error('Cards exceed 64 KiB per message'), { retcode: 1400 });
      parts.push({ type: 'markdown', data: { content: value } }); content = true;
    } else if (segment.type === 'json') {
      if (!capability(media, 'json', capabilities?.json))
        throw Object.assign(new Error('Kernel does not advertise JSON cards'), { retcode: 1502 });
      const raw = typeof data.data === 'string' ? data.data :
        data.data && typeof data.data === 'object' ? JSON.stringify(data.data) : '';
      const value = jsonValue(raw);
      if (!value) throw Object.assign(new Error('JSON card must be a bounded JSON object/array'), { retcode: 1400 });
      cardBytes += Buffer.byteLength(value);
      if (cardBytes > MAX_CARD_BYTES) throw Object.assign(new Error('Cards exceed 64 KiB per message'), { retcode: 1400 });
      parts.push({ type: 'json', data: { data: value } }); content = true;
    } else if (segment.type === 'xml') {
      if (!capability(media, 'xml', capabilities?.xml))
        throw Object.assign(new Error('Kernel does not advertise XML cards'), { retcode: 1502 });
      const value = xmlValue(data.data ?? data.content);
      if (!value) throw Object.assign(new Error('XML card is not well-formed or contains unsafe constructs'), { retcode: 1400 });
      cardBytes += Buffer.byteLength(value);
      if (cardBytes > MAX_CARD_BYTES) throw Object.assign(new Error('Cards exceed 64 KiB per message'), { retcode: 1400 });
      parts.push({ type: 'xml', data: { data: value } }); content = true;
    } else if (segment.type === 'image') {
      if (!capability(media, 'image', capabilities?.image))
        throw Object.assign(new Error('Kernel does not advertise image send'), { retcode: 1502 });
      let mediaFile;
      try {
        mediaFile = await library.prepareSend(data, role === 'desktop');
      } catch (error) {
        throw Object.assign(new Error(error.message), { retcode: 1400 });
      }
      mediaBytes += mediaFile.size;
      if (mediaBytes > MAX_MEDIA_BYTES)
        throw Object.assign(new Error('Total image bytes per message exceed 16 MiB'), { retcode: 1400 });
      parts.push({ type: 'image', data: { media: mediaFile,
        summary: typeof data.summary === 'string' ? data.summary.slice(0, 64) : '',
        sub_type: segment.type === 'image' && Number(data.sub_type) === 1 ? 1 : 0 } });
      content = true;
    } else throw Object.assign(new Error('Unsupported message segment: ' + segment.type), { retcode: 1400 });
  }
  if (!content) throw Object.assign(new Error('Message cannot be reply-only or empty'), { retcode: 1400 });
  const text = parts.filter(part => part.type === 'text').map(part => part.data.text).join('\n');
  const first = parts.find(part => part.type !== 'reply');
  const kind = first?.type === 'markdown' ? '[Markdown]' : first?.type === 'json' ? '[JSON卡片]' :
    first?.type === 'xml' ? '[XML卡片]' : null;
  const summary = (text || kind || (parts.some(part => part.type === 'image') ? '[图片]' : '[表情]') +
    (first?.type === 'image' && first.data.media.name ? ' ' + first.data.media.name : '')).slice(0, 160);
  return { parts, summary };
}

export function createManager({
  account, peer, outboundNumber, inboundNumber, scopedSequence = false, budget = null,
  scope = 'peer', maxTextLength = 4096, groupTest = null, groupBudget = null,
  access = null, accessFile = null, userQuota = null, quotaBudget = null, initialQuotaPreference,
  commandPolicy = null, commandFile = null, libraryRoot = null, coordinationRoot = null,
  expectedProcess, port, token, bridgeToken = null, host, report = entry => console.log(JSON.stringify(entry)), allowSend = false,
  heartbeatMs = 15000, healthTimeoutMs = 30000, mediaOptions
}) {
  if (!/^[1-9]\d{0,9}$/.test(account) || !Number.isSafeInteger(expectedProcess?.pid) ||
      expectedProcess.pid <= 0 || !Number.isSafeInteger(expectedProcess.bornMs) || expectedProcess.bornMs <= 0 ||
      !Number.isFinite(heartbeatMs) || heartbeatMs <= 0 || !Number.isFinite(healthTimeoutMs) || healthTimeoutMs < heartbeatMs) {
    throw new TypeError('Expected account, process identity and valid health deadlines');
  }
  if (typeof scopedSequence !== 'boolean') throw new TypeError('Expected a boolean scopedSequence');
  if (!['peer', 'general'].includes(scope) ||
      !Number.isSafeInteger(maxTextLength) || maxTextLength < 1 || maxTextLength > 65536) {
    throw new TypeError('Expected a peer/general scope and a valid text length');
  }
  // The peer test mode is budgeted; the general mode is the production text
  // path and has no test quota. The legacy direct-caller path stays available
  // only to lifecycle tests (allowSend without budget/scope enforcement).
  const scopedSend = allowSend && scope === 'peer' && budget && typeof budget.reserve === 'function' &&
    /^[1-9]\d{0,9}$/.test(peer) && typeof outboundNumber === 'string' && typeof inboundNumber === 'string';
  const generalSend = allowSend && scope === 'general';
  // Exact marker in strict mode; <prefix><three digits> only when the test
  // configuration explicitly enables scoped sequences.
  const approved = (value, prefix) => typeof value === 'string' &&
    (!scopedSequence ? value === prefix
      : value.startsWith(prefix) && /^[0-9]{3}$/.test(value.slice(prefix.length)));
  if (groupTest && (scope !== 'general' || groupTest.account !== account || !groupBudget ||
      typeof groupBudget.reserve !== 'function')) {
    throw new TypeError('groupTest requires general scope, the same account and a group budget');
  }
  const general = scope === 'general';
  const defaultCapabilities = Object.freeze({ protocol: 2, mode: scope,
    text: { send: true, receive: true, maxLength: maxTextLength },
    privateText: true, groupText: general, groupList: general, friendList: general,
    reply: general, image: general, gif: general, face: general, mface: general,
    emoji: general, poke: general, reconnect: false,
    markdown: general, json: general, xml: general,
    media: { image: { send: general, receive: general, gif: general },
      face: { send: general, receive: general }, mface: { send: general, receive: general },
      reply: { send: general, receive: general }, poke: { send: general, receive: general },
      markdown: { send: general, receive: general }, json: { send: general, receive: general },
      xml: { send: general, receive: general } } });
  let accessPolicy = loadAccess(accessFile, account, access ? parseAccess(access) : unrestricted);
  let commandsPolicy = commandPolicy ? parseCommandPolicy(commandPolicy) : loadCommandPolicy(commandFile, account, defaultCommandPolicy);
  const libraries = createLibraryStore({ root: libraryRoot || resolve(dirname(accessFile ?? ownPath), 'libraries'),
    account, maxTextLength });
  const coordination = coordinationRoot ? createClaimStore({ root: coordinationRoot }) : null;
  const localReplies = new Set();
  let commandRouter = null;
  let policyRevision = 0;
  const allowedTarget = (chatType, target) => canInteract(accessPolicy, chatType, target);
  const images = createMediaLibrary({ ...mediaOptions,
    isAllowed: owner => current === owner.identity && online() && allowedTarget(owner.chatType, owner.target) });
  const received = new Map();
  const eventTails = new Map();
  let eventPending = 0;
  const telemetry = diagnosticTrail();
  if (userQuota && (!quotaBudget || !Number.isSafeInteger(userQuota.limit) || userQuota.limit < 1))
    throw new TypeError('userQuota requires a positive limit and a quota budget');
  if (groupTest && accessPolicy?.enabled === true &&
      !accessPolicy.groups.includes(groupTest.groupId))
    throw new TypeError('groupTest target is outside the per-account whitelist');

  async function reserveSendBudget(requestId, summary, sender, receiver, chatType) {
    if (groupTest) {
      if (chatType !== 2 || receiver !== groupTest.groupId)
        return { ok: false, reason: 'Target outside this round\'s authorization' };
      let reservation;
      try { reservation = await groupBudget.reserve({ id: requestId, text: summary, sender, receiver }); }
      catch (error) { evidence('budget-error', { op: 'group-reserve', error: error.message }); return { ok: false, reason: 'Send budget unavailable' }; }
      if (!reservation.ok) {
        evidence('budget-refused', { text: summary, reason: reservation.reason,
          used: reservation.used, limit: reservation.limit });
        return { ok: false, reason: reservation.reason };
      }
      evidence('group-budget-reserve', { text: summary, used: reservation.used, limit: reservation.limit });
    }
    if (userQuota) {
      let reservation;
      try { reservation = await quotaBudget.reserve({ id: requestId, text: summary, sender, receiver }); }
      catch (error) { evidence('quota-error', { op: 'reserve', error: error.message }); return { ok: false, reason: 'User quota unavailable' }; }
      if (!reservation.ok) {
        evidence('quota-refused', { text: summary, reason: reservation.reason,
          used: reservation.used, limit: reservation.limit });
        return { ok: false, reason: reservation.reason };
      }
      evidence('quota-reserve', { text: summary, used: reservation.used, limit: reservation.limit });
    }
    return { ok: true };
  }

  async function completeSendBudget(requestId, summary, sender, receiver, chatType, response) {
    if (groupTest) {
      try {
        const done = await groupBudget.complete({ id: requestId, status: response?.result?.status,
          retcode: response?.result?.retcode, messageId: response?.result?.data?.message_id });
        evidence('group-budget-complete', { text: summary, used: done.used, limit: done.limit,
          status: response?.result?.status, retcode: response?.result?.retcode,
          ...(done.messageId !== undefined ? { messageId: String(done.messageId) } : {}) });
      } catch (error) { evidence('budget-error', { op: 'group-complete', error: error.message }); }
    }
    if (userQuota) {
      try {
        const done = await quotaBudget.complete({ id: requestId, status: response?.result?.status,
          retcode: response?.result?.retcode, messageId: response?.result?.data?.message_id });
        evidence('quota-complete', { text: summary, used: done.used, limit: done.limit });
      } catch (error) { evidence('quota-error', { op: 'complete', error: error.message }); }
    }
  }

  function revokeQueuedForPolicy() {
    if (!scheduler) return 0;
    return scheduler.revokeQueued(task => !allowedTarget(task.chatType, task.target));
  }

  let automationPaused = false;
  let automationEpoch = 0;
  const roleActive = (role, epoch = automationEpoch) => role === 'desktop' ||
    (!automationPaused && epoch === automationEpoch);

  function boundContext(id, role = 'desktop') {
    const record = received.get(id);
    return record && record.identity === current && online() &&
      roleActive(role, record.bridgeEpoch) &&
      allowedTarget(record.chatType, record.target) ? record : null;
  }

  function retainMessage(event, identity, chatType, target, bridgeEpoch) {
    while (received.size >= 256) received.delete(received.keys().next().value);
    const context = randomUUID();
    event.relink_context = context;
    received.set(context, { event, identity, chatType, target, bridgeEpoch });
  }

  function belongsToConversation(id, chatType, target) {
    const observations = [...received.values()].filter(entry => entry.event.message_id === id);
    return !observations.length || observations.some(entry => entry.chatType === chatType && entry.target === target);
  }

  // All general sends, poke commands, and event-bound replies go through this
  // scheduler. Check again after every wait immediately before host.request.
  async function generalSendAction(request, write, role, chatType, target, linkActive, pokeUser = null, summaryOverride = null) {
    if (!roleActive(role)) { write(reply(request, 1502, 'Bridge automation is paused')); return; }
    if (!generalSend) { write(reply(request, 1502, 'Sending is disabled for this session')); return; }
    if (!allowedTarget(chatType, target)) { write(reply(request, 1403, 'Target is outside the account whitelist')); return; }
    if (groupTest && (pokeUser || chatType !== 2 || target !== groupTest.groupId)) {
      write(reply(request, pokeUser || chatType === 1 ? 1502 : 1400, 'Operation is outside the test authorization')); return;
    }
    const echo = request.echo;
    if ((typeof echo !== 'string' && !Number.isSafeInteger(echo)) || !String(echo).length || String(echo).length > 128) {
      write(reply(request, 1400, 'A valid echo is required')); return;
    }
    const identity = current;
    const epoch = automationEpoch;
    const action = pokeUser ? 'send_poke' : chatType === 2 ? 'send_group_msg' : 'send_private_msg';
    const contextId = request.params?.relink_context;
    const fromContext = contextId === undefined ? null : boundContext(contextId, role);
    if (contextId !== undefined && (!fromContext || fromContext.chatType !== chatType || fromContext.target !== target)) {
      write(reply(request, 1403, 'The reply context belongs to a different or unavailable conversation')); return;
    }
    const guard = () => online() && current === identity && linkActive() && roleActive(role, epoch) &&
      allowedTarget(chatType, target) && (!fromContext || boundContext(contextId, role) === fromContext);
    const failure = (retcode, message) => ({ generation: identity.generation, result: reply(request, retcode, message) });
    const budgetId = groupTest ? String(echo) :
      role + ':' + createHash('sha256').update(JSON.stringify(echo)).digest('hex');
    const fingerprint = createHash('sha256').update(JSON.stringify([action, pokeUser, contextId, request.params?.message])).digest('hex');
    let prepared = { parts: [], summary: '[poke]' };
    if (pokeUser) {
      if (!capability(MEDIA_CAPS(capabilities), 'poke', capabilities?.poke)) {
        write(reply(request, 1502, 'Kernel does not advertise poke')); return;
      }
    } else {
      if (!(chatType === 2 ? capabilities?.groupText : capabilities?.privateText)) {
        write(reply(request, 1502, 'Kernel does not advertise sending for this conversation')); return;
      }
      try { prepared = await prepareMessageSegments(request.params?.message, capabilities, maxTextLength, images, role); }
      catch (error) { write(reply(request, error.retcode ?? 1400, error.message)); return; }
      const quote = prepared.parts.find(part => part.type === 'reply')?.data.message_id;
      if (quote && !belongsToConversation(quote, chatType, target)) {
        write(reply(request, 1403, 'The quoted message was observed in a different conversation')); return;
      }
    }
    if (!guard()) { write(reply(request, 1403, 'Conversation is no longer allowed')); return; }
    const summary = summaryOverride || prepared.summary;
    const targetFields = chatType === 2 ? { group_id: target } : { user_id: target };
    let queued;
    try {
      queued = scheduler.enqueue({ account, generation: identity.generation, chatType, origin: role,
        target, requestId: String(echo), dedupeKey: budgetId, fingerprint, run: async () => {
          if (!guard()) return failure(1403, 'Conversation is no longer allowed');
          let staged;
          try { staged = await images.stage(prepared.parts); }
          catch (error) { return failure(1400, error.message); }
          try {
            if (!guard() || !images.validAttachments(prepared.parts)) return failure(1403, 'Conversation or attached media was revoked');
            const reserved = await reserveSendBudget(budgetId, summary, account, target, chatType);
            if (!reserved.ok) return failure(1409, reserved.reason);
            // The ledger or media staging can take time. No await is permitted
            // between this authorization check and invoking the host.
            if (!guard() || !images.validAttachments(prepared.parts)) {
              const result = failure(1403, 'Conversation or attached media was revoked before dispatch');
              await completeSendBudget(budgetId, summary, account, target, chatType, result);
              return result;
            }
            const params = pokeUser ? { ...targetFields, user_id: pokeUser } : { ...targetFields, message: staged.parts };
            const started = performance.now();
            let response;
            try { response = await host.request({ action, params, echo: budgetId }, identity); }
            catch { response = failure(1501, 'Kernel result unknown'); }
            const result = response?.result;
            telemetry.mark(response?.generation !== identity.generation || !result || result.retcode === 1500 || result.retcode === 1501
              ? 'unknown' : result.retcode !== 0 ? 'failed' : result.data?.confirmed === true ? 'confirmed'
                : result.data?.accepted === true ? 'accepted' : 'unknown', performance.now() - started);
            await completeSendBudget(budgetId, summary, account, target, chatType, response);
            return response;
          } finally { await staged.cleanup(); }
        } });
    } catch (error) {
      write(reply(request, error.code === 'STOPPED' ? 1502 : 1409, error.message)); return;
    }
    const response = await queued.task.promise;
    if (!online() || current !== identity || response?.generation !== identity.generation || !response?.result) {
      write(reply(request, 1501, 'Kernel result unknown after connection changed')); return;
    }
    write({ ...response.result, echo, relink: { account, generation: identity.generation,
      chat_type: chatType, target, request_id: String(echo), ...(pokeUser ? { user_id: pokeUser } : {}) } });
  }
  async function sendLocal(chatType, target, text, summary = '[local-command]') {
    if (typeof text !== 'string' || !text.length) return null;
    if (!generalSend) return { status: 'failed', retcode: 1502, message: 'Sending is disabled for this session' };
    const action = chatType === 2 ? 'send_group_msg' : 'send_private_msg';
    const params = chatType === 2 ? { group_id: target } : { user_id: target };
    params.message = [{ type: 'text', data: { text } }];
    const echo = 'local:' + randomUUID();
    let result = null;
    await generalSendAction({ action, echo, params }, value => { result = value; }, 'local',
      chatType, target, () => true, null, summary);
    if (result?.data?.message_id) {
      localReplies.add(String(result.data.message_id));
      while (localReplies.size > 256) localReplies.delete(localReplies.values().next().value);
    }
    if (result?.retcode !== 0) evidence('local-command-send-failed', { chatType, target, retcode: result?.retcode ?? null });
    return result;
  }

  let protocol = 2;
  let capabilities = defaultCapabilities;
  expectedProcess = { ...expectedProcess };
  let connection = null;
  let current = null;
  let lastEvidence = 0;
  let fenced = false;
  let stopAttempt = null;
  let stopPromise = null;
  let heartbeatTimer = null;
  let listening = false;
  let boundPort = 0;
  let scheduler = null;
  let eventSeq = 0;
  let restartBarrier = null;
  let restarting = false;
  let restartReadyResolve = null;
  let restartPromise = null;
  let restartOldProcess = null;
  let restartOldSource = null;
  const heldEvents = [];
  const restartSkip = new Map();
  const recentEvents = new Map();

  const evidence = (phase, details = {}) => report({
    backend: 'native-host', phase, pid: expectedProcess.pid, bornMs: expectedProcess.bornMs,
    generation: current?.generation ?? null,
    ...(current ? { accountVerified: true } : {}), ...details
  });

  function online() {
    if (current && !fenced && !stopAttempt && performance.now() - lastEvidence > healthTimeoutMs) {
      invalidate('host-health-expired');
    }
    return !!current && !fenced && !stopAttempt;
  }

  function publishHealth(ready) {
    if (!current) return;
    const event = {
      post_type: 'meta_event', meta_event_type: 'heartbeat', self_id: Number(account), time: Math.floor(Date.now() / 1000),
      status: { online: ready, good: ready }, interval: heartbeatMs,
    };
    ws.broadcast(event);
    reverse.publish(event);
  }

  function invalidate(reason) {
    if (fenced) return;
    fenced = true;
    telemetry.mark('unavailable');
    if (stopAttempt) return;
    scheduler?.stop().catch(() => { });
    publishHealth(false);
    ws.closeClients();
    reverse.close();
    direct.configure(null);
    received.clear();
    images.revoke();
    evidence('unavailable', { reason });
  }

  function queueEvent(event, identity, chatType, target) {
    // Cross-account group claim. Two Ivy accounts can see the same native
    // group message. The first manager process to claim this (conversation,
    // message id) pair owns it; the others drop it before the scheduler,
    // bridge, reverse OneBot or direct backend can react. Private
    // conversations are account-specific and are never cross-claimed.
    if (coordination && chatType === 2 && event?.post_type === 'message') {
      // A native @ to another account/user must not be claimed by a
      // non-addressed Ivy account. The addressed account has at_self=true and
      // owns the event; a plain group message has no mentions and is claimed
      // by the first account. This prevents the wrong account winning the race.
      const mentions = Array.isArray(event.mentions) && event.mentions.length > 0;
      if (event.at_self !== true && mentions) return;
      const id = String(event.message_id ?? '');
      if (!id || !coordination.claim('event:group:' + String(target) + ':' + id)) return;
    }
    const key = chatType + ':' + target;
    if (eventPending >= 512) { telemetry.mark('backlog'); evidence('event-backlog'); return; }
    eventPending++;
    const bridgeEpoch = automationPaused ? null : automationEpoch;
    const work = (eventTails.get(key) ?? Promise.resolve()).then(async () => {
      const permitted = () => current === identity && online() && allowedTarget(chatType, target);
      if (!permitted()) return;
      const output = { ...event, self_id: Number(account),
        time: Number.isSafeInteger(event.time) ? event.time : Math.floor(Date.now() / 1000),
        relink_generation: identity.generation };
      if (output.post_type === 'message') {
        output.message_id = String(event.message_id);
        output.sender = { ...event.sender, user_id: event.user_id };
        const raw = Array.isArray(event.message) ? event.message : [];
        const parts = [];
        for (const segment of raw) {
          const shape = segment?.data;
          if (!shape || typeof shape !== 'object') continue;
          if (segment.type === 'image') {
            parts.push({ type: 'image', data: await images.receive(shape, { identity, chatType, target, bridgeEpoch }) });
          } else if (segment.type === 'reply') {
            const id = String(shape.id ?? shape.message_id ?? '');
            if (msgId(id)) parts.push({ type: 'reply', data: { ...shape, id, message_id: id } });
          } else if (['text', 'face', 'mface', 'at', 'markdown', 'json', 'xml'].includes(segment.type)) {
            parts.push(segment);
          }
        }
        if (!parts.length) return;
        output.message = parts;
        if (event.at_self === true) output.at_self = true;
        if (Array.isArray(event.mentions)) output.mentions = event.mentions;
        output.addressed = event.at_self === true;
        output.raw_message = parts.map(part => part.type === 'text' ? part.data.text :
          part.type === 'markdown' ? String(part.data?.content ?? '[markdown]') :
          part.type === 'json' ? '[JSON卡片]' : part.type === 'xml' ? '[XML卡片]' : '[' + part.type + ']').join('');
      }
      if (!permitted()) return;
      const forward = roleActive('bridge', bridgeEpoch);
      if (output.post_type === 'message')
        retainMessage(output, identity, chatType, target, forward ? bridgeEpoch : null);
      ws.broadcast(output, !forward);
      if (forward) {
        if (directConfig || (forwardToken && ws.countBridge()) || reverse.status().state === 'connected')
          telemetry.mark(directConfig ? 'direct' : 'forward');
        if (directConfig) direct.publish(output, () => permitted() && roleActive('bridge', bridgeEpoch));
        else reverse.publish(output);
      }
    }).catch(() => { telemetry.mark('conversion-failed'); evidence('event-conversion-failed'); }).finally(() => {
      eventPending--;
      if (eventTails.get(key) === work) eventTails.delete(key);
    });
    eventTails.set(key, work);
  }

  async function dispatch(request, role, linkActive = () => true) {
    if (!request || typeof request.action !== 'string' ||
        (request.params != null && (typeof request.params !== 'object' || Array.isArray(request.params))))
      return reply(request, 1400, 'Invalid OneBot action');
    try {
      let result;
      await handleAction(request, value => { result = value; }, role, linkActive);
      return result ?? reply(request, 1501, 'Result unavailable after connection changed');
    } catch {
      evidence('bridge-action-failed', { action: request.action });
      return reply(request, 1500, 'Manager action could not complete');
    }
  }
  const visibleImage = (id, role) => {
    const item = online() ? images.get(id) : null;
    return item && roleActive(role, item.owner.bridgeEpoch) ? item : null;
  };
  const bridgeGreeting = () => online() ? {
    post_type: 'meta_event', meta_event_type: 'lifecycle', sub_type: 'connect',
    self_id: Number(account), time: Math.floor(Date.now() / 1000),
    relink_generation: current.generation,
  } : null;
  const reverse = createReverseOneBot({ account, dispatch, greeting: bridgeGreeting,
    adaptEvent(event) {
      if (!Array.isArray(event?.message)) return event;
      let bytes = 0;
      const message = event.message.map(segment => {
        if (segment.type !== 'image') return segment;
        const item = visibleImage(segment.data.media_id, 'bridge');
        if (!item || bytes + item.bytes.length > MAX_MEDIA_BYTES)
          return { type: 'image', data: { ...segment.data, file: segment.data.url ?? '', media_id: undefined } };
        bytes += item.bytes.length;
        return { type: 'image', data: { ...segment.data, file: 'base64://' + item.bytes.toString('base64'), media_id: undefined } };
      });
      return { ...event, message };
    },
  });
  let forwardToken = bridgeToken;
  let reverseEndpoint = null;
  let directConfig = null;
  const direct = createDirectConnection({
    report: (event, duration) => { telemetry.mark(event, duration); evidence(event); },
    deliver: (event, answer, requestId, live) => dispatch({
      action: 'relink_reply', echo: requestId,
      params: { self_id: account, relink_generation: event.relink_generation,
        context_id: event.relink_context, message: [{ type: 'text', data: { text: answer } }] }
    }, 'bridge', live),
  });
  const ws = startBridgeServer({ port, token, bridgeToken, dispatch, bridgeGreeting,
    download: visibleImage,
    upload: (bytes, role) => {
      if (!online() || !generalSend || !roleActive(role))
        throw Object.assign(new Error('Current session cannot send'), { status: 403 });
      return images.upload(bytes);
    },
  });

  async function handleAction(request, write, role, linkActive) {
    const params = request.params ?? {};
    const requestedAccounts = [params.self_id, params.account, request.self_id, request.account];
    const requestedGenerations = [params.relink_generation, request.relink_generation];
    if (requestedAccounts.some(value => value !== undefined && String(value) !== account) ||
        requestedGenerations.some(value => value !== undefined && value !== current?.generation)) {
      write(reply(request, 1403, 'Account or session generation does not match this connection')); return;
    }
    if (request.action === 'get_status') {
      const ready = online();
      write(reply(request, 0, '', { online: ready, good: ready }));
      return;
    }
    if (request.action === 'get_diagnostic_snapshot') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      const queue = scheduler.snapshot();
      // Do not call online() here: diagnostics must not fence or stop a session.
      const age = current ? Math.max(0, Math.round(performance.now() - lastEvidence)) : null;
      const ready = current !== null && !fenced && !stopAttempt && age <= healthTimeoutMs;
      const model = direct.status();
      write(reply(request, 0, '', { ...telemetry.snapshot(), ready: !!ready, healthAgeMs: age,
        heartbeatLimitMs: healthTimeoutMs, stopping: !!stopAttempt, fenced, eventPending,
        queue: { queued: queue.queued, running: queue.running },
        backend: directConfig?.kind ?? (reverseEndpoint ? 'reverse' : forwardToken ? 'forward' : 'none'),
        reverse: reverse.status().state, bridgeClients: ws.countBridge(), automationPaused,
        model: { pending: model.pending.length, succeeded: model.succeeded },
        access: { enabled: accessPolicy.enabled, groups: accessPolicy.groups.length, users: accessPolicy.users.length },
        commands: { adminOnly: commandsPolicy.adminOnly, admins: commandsPolicy.admins.length },
      }));
      return;
    }
    if (request.action === 'get_version_info') {
      write(reply(request, 0, '', { app_name: appInfo.app_name, app_version: appInfo.app_version,
        protocol_version: appInfo.protocol_version, feature_version: appInfo.feature_version }));
      return;
    }
    if (request.action === 'get_capabilities') {
      write(reply(request, 0, '', { protocol, featureVersion: Number(appInfo.feature_version ?? 10), capabilities, account, ready: online(),
        generation: current?.generation ?? null, bridge: { media: true, conversationReplies: true },
        sendEnabled: allowSend && (scopedSend || generalSend),
        groupSendEnabled: allowSend && generalSend && capabilities?.groupText === true }));
      return;
    }
    if (request.action === 'get_tasks') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      write(reply(request, 0, '', scheduler.snapshot()));
      return;
    }
    if (request.action === 'cancel_task') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      const taskId = typeof request.params?.task_id === 'string' ? request.params.task_id : '';
      const cancelled = taskId ? scheduler.cancel(taskId) : false;
      write(cancelled ? reply(request, 0, '', { task_id: taskId, cancelled: true })
        : reply(request, 1404, 'Task not queued'));
      return;
    }
    if (request.action === 'get_test_budget') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      const counts = ledger => {
        const value = ledger?.snapshot();
        return value ? { used: value.used, limit: value.limit } : null;
      };
      write(reply(request, 0, '', {
        group: counts(groupBudget), private: counts(budget), quota: counts(quotaBudget),
        groupTest: groupTest ? { group_id: groupTest.groupId, account: groupTest.account } : null,
      }));
      return;
    }
    if (request.action === 'get_access_policy') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      write(reply(request, 0, '', { ...accessPolicy, account, revision: policyRevision }));
      return;
    }
    if (request.action === 'get_command_policy') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      write(reply(request, 0, '', { ...commandsPolicy, account }));
      return;
    }
    if (request.action === 'set_command_policy') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      const input = request.params?.policy && typeof request.params.policy === 'object'
        ? request.params.policy : request.params;
      let next;
      try { next = parseCommandPolicy(input); }
      catch (error) { write(reply(request, 1400, error.message)); return; }
      if (commandFile) {
        try { saveCommandPolicy(commandFile, account, next); }
        catch (error) { write(reply(request, 1500, '保存命令策略失败：' + error.message)); return; }
      }
      commandsPolicy = next;
      commandRouter?.setPolicy(next);
      evidence('command-policy', { adminOnly: next.adminOnly, admins: next.admins.length,
        allowMemberAdd: next.allowMemberAdd, allowMemberLibrary: next.allowMemberLibrary });
      const response = { ...next, account, persisted: !!commandFile };
      ws.broadcast({ type: 'command_policy', account, policy: response }, true);
      write(reply(request, 0, '', response));
      return;
    }
    if (request.action === 'set_access_policy') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      let next, quota;
      try { next = parseAccess(params.policy ?? params); quota = parseQuotaPref(params.quota); }
      catch (error) { write(reply(request, 1400, error.message)); return; }
      if (accessFile) {
        try { saveAccess(accessFile, account, next, quota, params.view_mode, initialQuotaPreference); }
        catch { write(reply(request, 1500, 'Allowlist could not be saved; running policy is unchanged')); return; }
      }
      accessPolicy = next;
      policyRevision++;
      direct.cancel();
      const revoked = revokeQueuedForPolicy();
      images.revoke();
      for (const [context, record] of received) if (!allowedTarget(record.chatType, record.target)) received.delete(context);
      evidence('access-policy', { enabled: next.enabled, groups: next.groups.length, users: next.users.length, revoked });
      const response = { ...next, account, revision: policyRevision, revoked, persisted: !!accessFile };
      if (current) ws.broadcast({ type: 'access_policy', account, generation: current.generation, policy: response }, true);
      write(reply(request, 0, '', response));
      return;
    }
    if (request.action === 'probe_direct_backend') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      try { write(reply(request, 0, '', await probeDirect(parseDirectConfig(params.config)))); }
      catch (error) { write(reply(request, 1404, error.message?.replace(/https?:\/\/[^ ]+/g, '[endpoint]') ?? '后端检查失败。')); }
      return;
    }
    if (request.action === 'cancel_direct_request') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      write(reply(request, 0, '', { cancelled: direct.cancel(typeof params.request_id === 'string' ? params.request_id : '') }));
      return;
    }
    if (request.action === 'set_bridge_connection') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      let nextForward = null, nextReverse = null, nextDirect = null;
      try {
        if (params.mode === 'forward') {
          if (!isLocalToken(params.token) || params.token === token)
            throw new TypeError('Expected a dedicated forward bridge access token');
          nextForward = params.token;
        } else if (params.mode === 'reverse') {
          nextReverse = parseReverseEndpoint(params);
        } else if (params.mode === 'direct') {
          if (!online()) throw new TypeError('QQ 会话尚未就绪。');
          if (!generalSend) throw new TypeError('此会话为只读连接，直接处理尚未启用。');
          nextDirect = parseDirectConfig(params.config);
          if (nextDirect.kind === 'dsh') throw new TypeError('DSH 暂缺可核验的会话级工具隔离。');
          if (nextDirect.kind === 'api' && !nextDirect.model) throw new TypeError('请输入模型名称。');
        } else if (params.mode !== 'off') {
          throw new TypeError('Expected forward, reverse, direct or off');
        }
      } catch (error) { write(reply(request, 1400, error.message)); return; }
      if (nextForward !== forwardToken || JSON.stringify(nextReverse) !== JSON.stringify(reverseEndpoint) ||
          JSON.stringify(nextDirect) !== JSON.stringify(directConfig)) {
        automationEpoch++;
        scheduler.revokeQueued(task => task.origin === 'bridge', 'Bridge configuration changed', 1502);
        forwardToken = nextForward;
        reverseEndpoint = nextReverse;
        directConfig = nextDirect;
        ws.setBridgeToken(nextForward);
        reverse.configure(nextReverse);
        direct.configure(nextDirect);
      }
      write(reply(request, 0, '', { mode: params.mode, port: boundPort, reverse: reverse.status() }));
      return;
    }
    if (request.action === 'get_bridge_info') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      write(reply(request, 0, '', { enabled: !!(forwardToken || reverseEndpoint || directConfig), clients: ws.countBridge(), port: boundPort,
        reverse: reverse.status(), direct: direct.status(), ready: online(), account, generation: current?.generation ?? null, automation_paused: automationPaused }));
      return;
    }
    if (request.action === 'set_bridge_automation') {
      if (role !== 'desktop') { write(reply(request, 1403, 'Desktop credential required')); return; }
      if (!online()) { write(reply(request, 1502, 'Session unavailable')); return; }
      if (typeof params.paused !== 'boolean') { write(reply(request, 1400, 'Expected boolean paused')); return; }
      let revoked = 0;
      if (automationPaused !== params.paused) {
        automationPaused = params.paused;
        automationEpoch++;
        direct.cancel();
        if (automationPaused)
          revoked = scheduler.revokeQueued(task => task.origin === 'bridge' || task.origin === 'local',
            'Automation is paused', 1502);
        evidence('bridge-automation', { paused: automationPaused, revoked });
      }
      write(reply(request, 0, '', { paused: automationPaused, revoked }));
      return;
    }
    if (!['get_login_info', 'send_private_msg', 'send_group_msg', 'send_msg',
      'send_poke', 'group_poke', 'friend_poke', 'get_group_list', 'get_friend_list',
      'get_image', 'get_msg', 'relink_reply', '.handle_quick_operation'].includes(request.action)) {
      write(reply(request, 1404, 'Unsupported action'));
      return;
    }
    if (!online()) {
      write(reply(request, 1502, 'Session unavailable'));
      return;
    }
    if (request.action === 'get_login_info') {
      write(reply(request, 0, '', { user_id: Number(account), nickname: '' }));
      return;
    }
    if (request.action === 'get_image') {
      const item = visibleImage(params.file ?? params.media_id, role);
      write(item ? reply(request, 0, '', {
        file: item.id, base64: item.bytes.toString('base64'), mime: item.mime,
        width: item.width, height: item.height, expires_at: item.expires,
      }) : reply(request, 1404, 'Image unavailable, expired, or no longer allowed'));
      return;
    }
    if (request.action === 'get_msg') {
      const raw = params.message_id;
      const id = typeof raw === 'string' || Number.isSafeInteger(raw) ? String(raw) : '';
      const candidates = [...received.values()].filter(record => record.event.message_id === id &&
        (params.group_id === undefined || (record.chatType === 2 && record.target === String(params.group_id))) &&
        (params.user_id === undefined || (record.chatType === 1 && record.target === String(params.user_id))) &&
        boundContext(record.event.relink_context, role));
      write(candidates.length === 1 ? reply(request, 0, '', candidates[0].event) :
        reply(request, 1404, 'Message not available in the current conversation cache'));
      return;
    }
    if (request.action === 'get_group_list') {
      if (scope !== 'general' || capabilities?.groupList !== true) {
        write(reply(request, 1404, 'Group list not advertised'));
        return;
      }
      const identity = current;
      try {
        const response = await host.request(request, identity);
        if (online() && current === identity && response?.generation === identity.generation) {
          if (response.result && typeof response.result === 'object') {
            const data = response.result.data;
            write({ ...response.result, echo: request.echo,
              ...(role === 'bridge' && Array.isArray(data) ? { data: data.filter(row => allowedTarget(2, String(row?.group_id ?? ''))) } : {}) });
          } else write(reply(request, 1500, 'Host action outcome unknown'));
        }
      } catch {
        if (online() && current === identity) write(reply(request, 1500, 'Host action outcome unknown'));
      }
      return;
    }
    if (request.action === 'get_friend_list') {
      if (scope !== 'general' || capabilities?.friendList !== true) {
        write(reply(request, 1404, 'Friend list not advertised'));
        return;
      }
      const identity = current;
      try {
        const response = await host.request(request, identity);
        if (online() && current === identity && response?.generation === identity.generation) {
          if (response.result && typeof response.result === 'object') {
            const data = response.result.data;
            write({ ...response.result, echo: request.echo,
              ...(role === 'bridge' && Array.isArray(data) ? { data: data.filter(row => allowedTarget(1, String(row?.user_id ?? ''))) } : {}) });
          } else write(reply(request, 1500, 'Host action outcome unknown'));
        }
      } catch {
        if (online() && current === identity) write(reply(request, 1500, 'Host action outcome unknown'));
      }
      return;
    }
    if (!allowSend) {
      write(reply(request, 1502, scope === 'general' ? 'Sending disabled by configuration' : 'Zero-message run'));
      return;
    }
    if (generalSend) {
      if (request.action === 'relink_reply' || request.action === '.handle_quick_operation') {
        const quick = request.action === '.handle_quick_operation';
        const contextId = quick ? params.context?.relink_context : params.context_id;
        const context = boundContext(contextId, role);
        if (!context) { write(reply(request, 1403, 'The original conversation is no longer available')); return; }
        let message = quick ? params.operation?.reply : params.message;
        if (quick && Object.keys(params.operation ?? {}).some(key => !['reply', 'auto_escape', 'at_sender'].includes(key))) {
          write(reply(request, 1400, 'This quick operation only supports reply')); return;
        }
        if (typeof message === 'string') message = [{ type: 'text', data: { text: message } }];
        if (!Array.isArray(message)) { write(reply(request, 1400, 'A reply message is required')); return; }
        if (!quick && params.quote === true) message = [{ type: 'reply', data: { id: context.event.message_id } }, ...message];
        return generalSendAction({ ...request, params: { message, relink_context: contextId } },
          write, role, context.chatType, context.target, linkActive);
      }
      if (['send_poke', 'group_poke', 'friend_poke'].includes(request.action)) {
        const group = params.group_id !== undefined;
        const valid = qqId(params.user_id) && (!group || isGroup(params.group_id)) &&
          (request.action !== 'group_poke' || group) && (request.action !== 'friend_poke' || !group);
        if (!valid) { write(reply(request, 1400, 'Poke target outside scope')); return; }
        const target = String(group ? params.group_id : params.user_id);
        return generalSendAction(request, write, role, group ? 2 : 1, target, linkActive, String(params.user_id));
      }
      const type = request.action === 'send_msg' ? params.message_type ??
        (params.group_id !== undefined ? 'group' : 'private') : request.action === 'send_group_msg' ? 'group' : 'private';
      if ((type === 'group' && isGroup(params.group_id) && params.user_id === undefined) ||
          (type === 'private' && qqId(params.user_id) && params.group_id === undefined)) {
        return generalSendAction(request, write, role, type === 'group' ? 2 : 1,
          String(type === 'group' ? params.group_id : params.user_id), linkActive);
      }
      write(reply(request, 1400, 'Expected exactly one valid private or group target'));
      return;
    }
    if (request.action !== 'send_private_msg') { write(reply(request, 1502, 'Action unavailable in peer scope')); return; }
    const bridgeDispatchEpoch = automationEpoch;
    if (!roleActive(role)) { write(reply(request, 1502, 'Bridge automation is paused')); return; }
    const peerTarget = String(params.user_id ?? '');
    if (!allowedTarget(1, peerTarget)) { write(reply(request, 1403, 'Target is outside the account whitelist')); return; }
    const identity = current;
    let body = null;
    let completeUnknown = null;
    if (scopedSend) {
      const segments = request.params?.message;
      body = Array.isArray(segments) && segments.length === 1 && segments[0]?.type === 'text'
        ? String(segments[0].data?.text ?? '') : '';
      if (String(request.params?.user_id ?? '') !== peer || !approved(body, outboundNumber)) {
        write(reply(request, 1400, 'Text request outside scope'));
        return;
      }
      let reservation;
      try {
        reservation = await budget.reserve({ text: body, sender: account, receiver: peer });
      } catch (error) {
        evidence('budget-error', { op: 'reserve', error: error.message });
        write(reply(request, 1500, 'Send budget unavailable'));
        return;
      }
      if (!reservation.ok) {
        evidence('budget-refused', { text: body, reason: reservation.reason,
          used: reservation.used, limit: reservation.limit });
        write(reply(request, 1409, reservation.reason));
        return;
      }
      evidence('budget-reserve', { text: body, used: reservation.used, limit: reservation.limit });
      completeUnknown = async () => {
        try {
          const done = await budget.complete({ text: body, status: null, retcode: null });
          evidence('budget-complete', { text: body, used: done.used, limit: done.limit, result: 'unknown' });
        } catch (error) { evidence('budget-error', { op: 'complete', error: error.message }); }
      };
    }
    try {
      if (!online() || current !== identity || !linkActive() || !allowedTarget(1, peerTarget) || !roleActive(role, bridgeDispatchEpoch)) {
        if (completeUnknown) await completeUnknown();
        write(reply(request, 1403, 'Conversation is no longer allowed')); return;
      }
      const response = await host.request(request, identity);
      if (online() && current === identity && response?.generation === identity.generation) {
        if (response.result && typeof response.result === 'object') {
          if (scopedSend) {
            const messageId = response.result?.data?.message_id;
            try {
              const done = await budget.complete({ text: body, status: response.result.status,
                retcode: response.result.retcode, messageId });
              evidence('budget-complete', { text: body, used: done.used, limit: done.limit,
                status: response.result.status, retcode: response.result.retcode,
                ...(messageId !== undefined ? { messageId: String(messageId) } : {}) });
            } catch (error) { evidence('budget-error', { op: 'complete', error: error.message }); }
          }
          write({ ...response.result, echo: request.echo });
        } else {
          if (completeUnknown) await completeUnknown();
          write(reply(request, 1500, 'Host action outcome unknown'));
        }
      } else {
        if (completeUnknown) await completeUnknown();
      }
    } catch {
      if (completeUnknown) await completeUnknown();
      if (online() && current === identity) write(reply(request, 1500, 'Host action outcome unknown'));
    }
  }
  function makeScheduler() {
    return createScheduler({ concurrency: 4,
      onChange: task => {
        if (['queued', 'running', 'cancelled'].includes(task.state)) telemetry.mark(task.state);
        try { ws.broadcast({ type: 'task', account, task }, true); } catch { }
      } });
  }

  function skipKey(chatType, target, event) {
    const id = String(event?.message_id ?? '');
    if (!id) return null;
    return chatType + ':' + target + ':' + id + ':' + String(event?.sender_uid ?? event?.user_id ?? '');
  }
  function rememberSkip(chatType, target, event) {
    const key = skipKey(chatType, target, event);
    if (!key) return;
    restartSkip.set(key, Date.now() + 5 * 60_000);
    while (restartSkip.size > 1000) restartSkip.delete(restartSkip.keys().next().value);
  }
  function isSkipped(chatType, target, event) {
    const key = skipKey(chatType, target, event);
    if (!key) return false;
    const until = restartSkip.get(key);
    if (!until) return false;
    if (until <= Date.now()) { restartSkip.delete(key); return false; }
    return true;
  }
  function rememberRecent(chatType, target, event) {
    const key = skipKey(chatType, target, event);
    if (!key) return;
    recentEvents.set(key, { chatType, target, event, at: Date.now() });
    while (recentEvents.size > 1000) recentEvents.delete(recentEvents.keys().next().value);
  }
  function adoptRestartIdentity(identity) {
    if (!restarting || !Number.isSafeInteger(identity?.pid) || identity.pid <= 0 ||
        !Number.isSafeInteger(identity?.bornMs) || identity.bornMs <= 0) return false;
    expectedProcess = { ...expectedProcess, pid: identity.pid, bornMs: identity.bornMs };
    return true;
  }
  function dispatchLocal(event, chatType, target) {
    if (!commandRouter || !allowedTarget(chatType, target)) return false;
    const context = { chatType, target, sender: String(event.user_id ?? ''),
      messageId: String(event.message_id ?? ''), atSelf: event.at_self === true };
    const decision = commandRouter.classify(event, context);
    if (automationPaused) return decision.handled;
    if (decision.handled) {
      telemetry.mark('command');
      const identity = current, epoch = automationEpoch;
      if (decision.run) Promise.resolve().then(() => {
        if (current === identity && online() && roleActive('local', epoch) && allowedTarget(chatType, target))
          return decision.run();
      }).catch(() => {});
      return true;
    }
    if (context.atSelf) {
      const bridges = ws.countBridge(), reverseState = reverse.status().state;
      evidence('at-dispatched', { chatType, target, bridges, reverse: reverseState, direct: !!directConfig });
      if (!directConfig && bridges === 0 && reverseState !== 'connected')
        commandRouter.backendNotice(context).catch(() => {});
    }
    return false;
  }
  async function restartCurrent(context = null) {
    if (restartPromise) return restartPromise;
    restartPromise = (async () => {
      if (typeof host.restart !== 'function') return { ok: false, reason: '当前管理器不支持原地重连' };
      const barrier = ++eventSeq;
      restartBarrier = barrier;
      restarting = true;
      restartOldProcess = { pid: expectedProcess.pid, bornMs: expectedProcess.bornMs };
      restartOldSource = connection;
      automationEpoch++;
      direct.cancel();
      if (context) rememberSkip(context.chatType, context.target, { message_id: context.messageId });
      for (const record of received.values()) rememberSkip(record.chatType, record.target, record.event);
      for (const record of recentEvents.values()) rememberSkip(record.chatType, record.target, record.event);
      scheduler?.stop().catch(() => { });
      scheduler = makeScheduler();
      connection = null;
      current = null;
      fenced = false;
      stopAttempt = null;
      lastEvidence = 0;
      received.clear();
      images.revoke();
      const ready = new Promise(resolve => { restartReadyResolve = resolve; });
      const timer = setTimeout(() => { if (restartReadyResolve) { restartReadyResolve(false); restartReadyResolve = null; } }, 30000);
      try {
        const identity = await host.restart();
        if (identity) adoptRestartIdentity(identity);
        const ok = await ready;
        if (!ok || !current || !online()) throw new Error('新会话未就绪');
        restartBarrier = null;
        restarting = false;
        restartOldProcess = null;
        restartOldSource = null;
        const pending = heldEvents.splice(0);
        for (const item of pending) {
          rememberSkip(item.chatType, item.target, item.event);
          if (!dispatchLocal(item.event, item.chatType, item.target))
            queueEvent(item.event, current, item.chatType, item.target);
        }
        return { ok: true, generation: current?.generation ?? null };
      } catch (error) {
        restarting = false;
        restartBarrier = null;
        restartOldProcess = null;
        restartOldSource = null;
        heldEvents.length = 0;
        return { ok: false, reason: error?.message ?? '重连失败' };
      } finally {
        clearTimeout(timer);
        restartReadyResolve = null;
        restartPromise = null;
      }
    })();
    return restartPromise;
  }

  scheduler = makeScheduler();
  commandRouter = createCommandRouter({
    account, version: appInfo.app_version, policy: commandsPolicy, libraries,
    send: (context, text, summary) => sendLocal(context.chatType, context.target, text, summary),
    backend: () => ({ online: online(), bridges: ws.countBridge(), reverse: reverse.status().state, paused: automationPaused }),
    restart: context => restartCurrent(context),
    claim: coordination ? key => coordination.claim(key) : null,
    maxTextLength, log: entry => evidence(entry.kind ?? 'local-command', entry),
  });

  return {
    async listen() {
      boundPort = await ws.listen();
      listening = true;
      heartbeatTimer = setInterval(() => {
        if (online()) publishHealth(true);
      }, heartbeatMs);
      heartbeatTimer.unref();
      if (budget) {
        const snapshot = budget.snapshot();
        evidence('budget', { used: snapshot.used, limit: snapshot.limit, path: snapshot.path,
          texts: snapshot.texts });
      }
      evidence('waiting-host');
      return boundPort;
    },
    adoptRestartIdentity,
    connected(source, identity) {
      if (source == null || connection || fenced || stopAttempt || !identityMatches(identity, expectedProcess)) return false;
      connection = source;
      if (Number.isSafeInteger(identity.protocol)) protocol = identity.protocol;
      if (identity.capabilities && typeof identity.capabilities === 'object') capabilities = identity.capabilities;
      if (scope === 'general' && protocol < 2) {
        // An old/v1 kernel cannot carry general text; advertise that honestly
        // instead of letting the config imply a capability the kernel lacks.
        capabilities = { protocol, mode: 'peer', text: { send: false, receive: false, maxLength: 0 },
          privateText: false, groupText: false, reply: false, image: false, emoji: false, poke: false,
          reconnect: false };
        evidence('capability-mismatch', { required: 'general-text', kernelProtocol: protocol });
      }
      evidence('transport-connected', { protocol, mode: capabilities?.mode ?? scope });
      return true;
    },
    frame(source, frame) {
      if (!frame) return false;
      if (source !== connection && !(restarting && source === restartOldSource)) return false;
      if (frame.type === 'stopped') {
        if (!stopAttempt || !current || frame.stopId !== stopAttempt.id ||
            frame.generation !== current.generation || frame.selfId !== account || !identityMatches(frame, current)) return false;
        const result = classifyStop(frame, 'unknown');
        if (result.outcome === 'timeout') {
          if (stopAttempt.settled) return false;
          stopAttempt.progress = result;
          evidence('cleanup-pending', { cleanup: result });
          return true;
        }
        telemetry.mark(result.outcome === 'success' ? 'stopped' : 'stop-uncertain');
        return stopAttempt.finish(result);
      }
      if (fenced || stopAttempt ||
          (!identityMatches(frame, expectedProcess) && !(restarting && identityMatches(frame, restartOldProcess))) ||
          frame.selfId !== account || typeof frame.generation !== 'string' || !frame.generation) return false;
      if (current && frame.generation !== current.generation) return false;
      if (frame.type === 'text-ready' && !current && verified(frame)) {
        current = Object.freeze({ ...expectedProcess, account, generation: frame.generation });
        lastEvidence = performance.now();
        telemetry.mark('ready');
        evidence('ready', { initialized: true, listenerRegistered: true, canReceive: true, canSend: true });
        reverse.ready();
        if (restarting && restartReadyResolve) { const resolve = restartReadyResolve; restartReadyResolve = null; resolve(true); }
        return true;
      }
      if (restarting && frame.type === 'event' && frame.event?.post_type === 'message' &&
          String(frame.event.self_id) === account) {
        const event = frame.event;
        const chatType = event.message_type === 'group' ? 2 : 1;
        const target = chatType === 2 ? String(event.group_id ?? '') : String(event.user_id ?? '');
        const id = String(event.message_id ?? '');
        if (msgId(id) && allowedTarget(chatType, target)) {
          const seq = ++eventSeq;
          if (restartBarrier === null || seq > restartBarrier)
            heldEvents.push({ event, chatType, target, seq });
          else rememberSkip(chatType, target, event);
          return true;
        }
      }
      if (!current || !online()) return false;
      if (frame.type === 'text-failed' || (frame.type === 'health' && !verified(frame))) {
        invalidate('host-session-unavailable');
        return true;
      }
      if (frame.type === 'health') {
        lastEvidence = performance.now();
        return true;
      }
      {
        const event = frame.event;
        const privateEvent = frame.type === 'event' && event?.post_type === 'message' &&
          event.message_type === 'private' && event.sub_type === 'friend';
        const groupEvent = frame.type === 'event' && event?.post_type === 'message' &&
          event.message_type === 'group';
        const notice = frame.type === 'event' && event?.post_type === 'notice' &&
          event.notice_type === 'notify' && event.sub_type === 'poke';
        if ((privateEvent || groupEvent || notice) && String(event.self_id) === account) {
          telemetry.mark('receive');
          const chatType = groupEvent || (notice && event.group_id !== undefined) ? 2 : 1;
          const policyTarget = chatType === 2 ? String(event.group_id ?? '') : String(event.user_id ?? '');
          if (!allowedTarget(chatType, policyTarget)) {
            telemetry.mark('blocked');
            evidence('access-dropped', { chatType });
            return true;
          }
          const messageId = String(event.message_id ?? '');
          if (!msgId(messageId) || localReplies.has(messageId)) return true;
          if (isSkipped(chatType, policyTarget, event)) return true;
          ++eventSeq;
          rememberRecent(chatType, policyTarget, event);
          if (!scheduler.ingestEvent({ account, generation: frame.generation, chatType,
            peer: policyTarget, messageId, senderUid: String(event.sender_uid ?? event.user_id ?? '') })) return true;
          if (dispatchLocal(event, chatType, policyTarget)) return true;
          // The shared test budget is private-test-only; group events in the
          // general scope are production traffic and are not budgeted.
          if (budget && privateEvent) {
            const message = Array.isArray(event.message) ? event.message : [];
            const body = message.length === 1 && message[0]?.type === 'text'
              ? String(message[0].data?.text ?? '') : '';
            if (approved(body, inboundNumber)) {
              budget.recordReceive({ text: body, sender: String(event.user_id ?? peer),
                receiver: account, messageId: event.message_id })
                .then(done => evidence('budget-receive', { text: body, used: done.used, limit: done.limit,
                  messageId: event.message_id,
                  duplicateOfReservation: done.duplicateOfReservation === true }))
                .catch(error => evidence('budget-error', { op: 'receive', error: error.message }));
            }
          }
          queueEvent(event, current, chatType, policyTarget);
          return true;
        }
      }
      return false;
    },
    disconnected(source) {
      if (!connection || source !== connection) return false;
      connection = null;
      invalidate('host-disconnected');
      stopAttempt?.finish(classifyStop(null, 'unknown'));
      return true;
    },
    stop(timeoutMs = 4000) {
      if (stopPromise) return stopPromise;
      if (!Number.isFinite(timeoutMs) || timeoutMs <= 0) throw new RangeError('Expected positive stop timeout');
      scheduler?.stop().catch(() => { });
      const receipt = new Promise(resolveReceipt => {
        let settled = false;
        stopAttempt = {
          id: randomUUID(),
          get settled() { return settled; },
          progress: null,
          finish(result) {
            if (settled) return false;
            settled = true;
            resolveReceipt(result);
            return true;
          }
        };
      });
      stopPromise = (async () => {
        clearInterval(heartbeatTimer);
        evidence('stopping');
        const timer = setTimeout(() => stopAttempt.finish(stopAttempt.progress ?? classifyStop(null, 'timeout')), timeoutMs);
        try {
          if (!connection || !current) stopAttempt.finish(classifyStop(null, 'unknown'));
          else {
            Promise.resolve().then(() => host.requestStop({
              stopId: stopAttempt.id, ...current
            })).catch(() => stopAttempt.finish(classifyStop(null, 'unknown')));
          }
          const result = await receipt;
          evidence('stopped', { cleanup: result, processExit: null });
          return result;
        } finally {
          clearTimeout(timer);
          fenced = true;
          connection = null;
          reverse.close();
          direct.configure(null);
          if (listening) await ws.close();
          received.clear();
          await images.close();
        }
      })();
      return stopPromise;
    }
  };
}

if (process.argv[1] && resolve(process.argv[1]) === ownPath) {
  if (process.argv[2] === '--list-accounts' && process.argv.length === 3) {
    console.log(JSON.stringify({ backend: 'desktop-preview', phase: 'accounts', accounts: [] }));
  } else {
    console.error(JSON.stringify({ backend: 'desktop-preview', phase: 'unavailable',
      reason: 'The public desktop preview supports the separate synthetic fixture.' }));
    process.exitCode = 1;
  }
}
