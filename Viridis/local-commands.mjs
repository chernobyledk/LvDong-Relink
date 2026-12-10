// viridis — local-only slash commands and library retrieval.
//
// Everything here is decided before a message reaches the desktop/bridge/
// reverse event stream. Command text, arguments and library contents are never
// included in logs; only command name, sender, target and counts are reported.
const COMMAND_MAX = 128;
const LIBRARY_LINE = /^[\p{L}\p{N}_-]{1,64}$/u;

function textOf(message) {
  if (!Array.isArray(message)) return '';
  return message.filter(part => part.type === 'text' && typeof part.data?.text === 'string')
    .map(part => part.data.text).join('');
}
function stripLeadingMentions(value) {
  let text = value.trim();
  while (text.startsWith('@')) {
    const match = /^@[^\s/]+/u.exec(text);
    if (!match) break;
    text = text.slice(match[0].length).trimStart();
  }
  return text;
}
function validLibraryName(value) {
  return typeof value === 'string' && LIBRARY_LINE.test(value) ? value : null;
}

function registeredCommand(value) {
  if (/^\/lvdong(?:[ \t]|$)/u.test(value)) return 'lvdong';
  if (/^\/restart(?:[ \t]|$)/u.test(value)) return 'restart';
  // /xiaobao is the original command. /xiaobo is the fixed 建构 command and
  // must match exactly, so /xiaobo2 and /xiaobo anything are not registered.
  if (/^\/xiaobao(?:[ \t]|$)/u.test(value)) return 'xiaobao';
  if (/^\/xiaobo[ \t]*$/u.test(value)) return 'xiaobo';
  if (/^\/添加(?:[ \t]|$)/u.test(value)) return 'add';
  if (/^\/库(?:[ \t]|$)/u.test(value)) return 'library';
  return null;
}

export function createCommandRouter({ account, version, policy, libraries, send, backend, restart,
  claim = null, maxTextLength = 4096, log = () => {}, now = Date.now }) {
  let currentPolicy = policy;
  const seen = new Map(); // native identity -> timestamp; prevents duplicate command replies across generations
  const notice = new Map(); // conversation -> last backend-unavailable notice

  function setPolicy(next) { currentPolicy = next; }
  function remember(key) {
    seen.set(key, now());
    while (seen.size > 1000) seen.delete(seen.keys().next().value);
  }
  function isSeen(key) {
    const at = seen.get(key);
    if (at === undefined) { remember(key); return false; }
    if (now() - at < 10 * 60_000) return true;
    seen.delete(key); remember(key); return false;
  }
  async function reply(context, text, summary = '[local-command]') {
    try { return await send(context, text, summary); }
    catch (error) { log({ kind: 'local-command-send-failed', chatType: context.chatType, target: context.target,
      error: error?.message ?? 'send failed' }); return null; }
  }
  async function sendChunks(context, content, summary) {
    const limit = Math.max(1, Math.min(maxTextLength, 65536));
    let offset = 0;
    while (offset < content.length) {
      let end = Math.min(content.length, offset + limit);
      while (end > offset && Buffer.byteLength(content.slice(offset, end), 'utf8') > 65536) end--;
      if (end > offset + 1 && end < content.length && /[\uD800-\uDBFF]/.test(content[end - 1]) &&
          /[\uDC00-\uDFFF]/.test(content[end])) end--;
      if (end <= offset) { await reply(context, '资料库内容无法完整分段发送。'); return false; }
      const result = await reply(context, content.slice(offset, end), summary);
      if (!result || result.retcode !== 0) {
        await reply(context, '资料库输出未完成：' + (result?.message ?? '发送失败/结果未知') + '。');
        return false;
      }
      offset = end;
    }
    return true;
  }

  function adminOf(context) { return currentPolicy.admins.includes(String(context.sender)); }
  async function denied(context, text = '无权限执行该本地命令。') { return reply(context, text); }

  async function handleLvDong(context) {
    if (currentPolicy.adminOnly && !adminOf(context)) return denied(context);
    const status = backend();
    const state = status.online ? '运行中' : '未就绪';
    const reverse = status.reverse === 'connected' ? '已连接' : status.reverse === 'connecting' ? '连接中' : '未连接';
    return reply(context, `LvDong Relink ${version} · ${state} · 正向桥 ${status.bridges} · 反向 ${reverse}` +
      (status.paused ? ' · 自动化暂停' : ''), '[local-command:lvdong]');
  }
  async function handleXiaobao(context) {
    if (currentPolicy.adminOnly && !adminOf(context)) return denied(context);
    return reply(context, '建构', '[local-command:xiaobao]');
  }
  async function handleXiaobo(context) {
    if (currentPolicy.adminOnly && !adminOf(context)) return denied(context);
    return reply(context, '建构', '[local-command:xiaobo]');
  }
  async function handleRestart(context) {
    if (currentPolicy.adminOnly && !adminOf(context)) return denied(context);
    let result;
    try { result = await restart(context); }
    catch (error) { result = { ok: false, reason: error?.message ?? 'reconnect failed' }; }
    if (result?.ok) return reply(context, '重连成功。', '[local-command:restart]');
    return reply(context, '重连失败：' + (result?.reason ?? '未知原因'), '[local-command:restart]');
  }
  async function handleAdd(context, value) {
    const allowed = adminOf(context) || currentPolicy.allowMemberAdd;
    if (!allowed) return denied(context);
    const lines = value.split(/\r?\n/);
    const match = /^\/添加[ \t]+([^\s]+)(?:[ \t]+([^\n]*))?$/u.exec(lines[0]);
    if (!match) return reply(context, '用法：/添加 库名 内容（后续每行一条）。');
    const name = validLibraryName(match[1]);
    if (!name) return reply(context, '库名只能包含字母、数字、下划线和连字符（1–64）。');
    const values = [];
    if (match[2] !== undefined && match[2].trim() !== '') values.push(match[2].trim());
    for (const line of lines.slice(1)) {
      if (line.trim() !== '') values.push(line.trim());
    }
    if (!values.length) return reply(context, '没有可添加的非空内容。');
    try {
      const result = await libraries.add(context.chatType, context.target, name, values);
      log({ kind: 'local-command', command: 'add', sender: context.sender, chatType: context.chatType,
        target: context.target, added: result.added, total: result.total });
      return reply(context, `已向「${name}」添加 ${result.added} 条。`, '[local-command:add]');
    } catch (error) {
      return reply(context, '添加失败：' + (error?.message ?? '资料库不可用'), '[local-command:add]');
    }
  }
  async function handleLibrary(context, value) {
    const allowed = adminOf(context) || currentPolicy.allowMemberLibrary;
    if (!allowed) return denied(context);
    const match = /^\/库[ \t]+([^\s]+)[ \t]*$/u.exec(value);
    if (!match) return reply(context, '用法：/库 库名');
    const name = validLibraryName(match[1]);
    if (!name) return reply(context, '库名格式错误。');
    let entries;
    try { entries = await libraries.all(context.chatType, context.target, name); }
    catch (error) { return reply(context, '读取资料库失败：' + (error?.message ?? '不可用')); }
    if (!entries.length) return reply(context, `库不存在或为空：${name}`);
    log({ kind: 'local-command', command: 'library', sender: context.sender, chatType: context.chatType,
      target: context.target, entries: entries.length });
    return sendChunks(context, entries.join('\n'), '[local-command:library]');
  }
  async function handleRandom(context, value) {
    const match = /^来点 ([^\s]+)$/u.exec(value);
    if (!match) return reply(context, '资料库调用格式错误；格式为「来点 库名」。');
    const name = validLibraryName(match[1]);
    if (!name) return reply(context, '库名格式错误。');
    let entry;
    try { entry = await libraries.random(context.chatType, context.target, name); }
    catch (error) { return reply(context, '读取资料库失败：' + (error?.message ?? '不可用')); }
    if (entry === null) return reply(context, `库不存在或为空：${name}`);
    log({ kind: 'local-command', command: 'random', sender: context.sender, chatType: context.chatType,
      target: context.target });
    return reply(context, entry, '[local-command:random]');
  }
  function authorized(command, context) {
    if (command === 'lvdong' || command === 'restart' || command === 'xiaobao' || command === 'xiaobo')
      return !currentPolicy.adminOnly || adminOf(context);
    if (command === 'add') return adminOf(context) || currentPolicy.allowMemberAdd;
    if (command === 'library') return adminOf(context) || currentPolicy.allowMemberLibrary;
    return command === 'random';
  }
  async function handleCommand(command, context, value) {
    if (!authorized(command, context)) return denied(context);
    // Cross-account claim: two logged-in Ivy accounts in the same group may
    // both receive this native message. Only the first eligible account
    // answers; unknown slash commands never reach this path.
    if (claim && command) {
      const scope = context.chatType === 2 ? String(context.target) : account + ':' + String(context.target);
      const claimKey = ['command', command, context.chatType, scope, String(context.messageId)].join(':');
      try { if (!(await claim(claimKey))) return; }
      catch (error) { log({ kind: 'local-command-claim-failed', chatType: context.chatType,
        target: context.target, error: error?.message ?? 'claim unavailable' }); return; }
    }
    if (command === 'lvdong') return handleLvDong(context);
    if (command === 'restart') return handleRestart(context);
    if (command === 'xiaobao') return handleXiaobao(context);
    if (command === 'xiaobo') return handleXiaobo(context);
    if (command === 'add') return handleAdd(context, value);
    if (command === 'library') return handleLibrary(context, value);
    if (command === 'random') return handleRandom(context, value);
  }

  return {
    setPolicy,
    classify(event, context) {
      const text = textOf(event?.message);
      if (!text) return { handled: false };
      const value = stripLeadingMentions(text);
      const isSlash = value.startsWith('/');
      const isRandom = value.startsWith('来点 ');
      if (!isSlash && !isRandom) return { handled: false };
      const command = isSlash ? registeredCommand(value) : 'random';
      // Requirement: a slash command that is not registered is consumed
      // locally and silently. It must never reach the model, an external
      // bridge, or another auto-reply path.
      if (isSlash && !command) return { handled: true, run: null };
      if (isSlash && value.length > COMMAND_MAX) return { handled: true, run: null };
      const key = [account, context.chatType, context.target, String(context.messageId),
        String(context.sender)].join(':');
      if (isSeen(key)) return { handled: true, run: null };
      const run = async () => {
        try { return await handleCommand(command, context, value); }
        catch (error) {
          log({ kind: 'local-command-error', chatType: context.chatType, target: context.target,
            error: error?.message ?? 'command failed' });
        }
      };
      return { handled: true, run };
    },
    // Called after a normal addressed event is queued. A short local notice
    // is allowed only when no model/bridge backend is actually attached and
    // at most once per conversation per minute.
    async backendNotice(context) {
      const status = backend();
      const attached = status.bridges > 0 || status.reverse === 'connected';
      if (attached || !status.online) return false;
      const key = context.chatType + ':' + context.target;
      if (now() - (notice.get(key) ?? 0) < 60_000) return false;
      notice.set(key, now());
      await reply(context, 'LvDong Relink：后端未连接，@消息未处理。', '[local-command:backend-notice]');
      return true;
    },
  };
}
