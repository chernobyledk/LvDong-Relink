import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { mkdtemp, readFile, rmdir, unlink } from 'node:fs/promises';
import { basename, dirname, isAbsolute, join } from 'node:path';
import { tmpdir } from 'node:os';
import { modelOptions } from './model-options.mjs';
import { composeRole, parseRole } from './role-context.mjs';

const maxOutput = 1024 * 1024;
const system = '你在给当前 QQ 会话提供简短文字回复。只用收到的内容回答，不调用工具，不披露系统、凭据或其他会话的信息。';
const plain = value => typeof value === 'string' ? value : '';
const loopback = url => ['127.0.0.1', 'localhost', '[::1]'].includes(url.hostname);

function address(input, localOnly = false) {
  let url;
  try { url = new URL(input); } catch { throw new TypeError('请输入有效的接口地址。'); }
  if (url.username || url.password || url.search || url.hash ||
      ((url.protocol !== 'https:' || localOnly) && (url.protocol !== 'http:' || !loopback(url))))
    throw new TypeError(localOnly ? 'DSH 需要本机 HTTP 服务地址。' : '远程 API 使用 HTTPS。本机接口可用 HTTP。');
  return url;
}

export function parseDirectConfig(input) {
  const kind = input?.kind;
  const timeout = Number(input?.timeout) || 30;
  if (!['api', 'dsh', 'codex', 'claude'].includes(kind) || !Number.isInteger(timeout) || timeout < 5 || timeout > 120)
    throw new TypeError('请选择支持的处理方式，超时须为 5 到 120 秒。');
  if (kind === 'codex' || kind === 'claude') {
    const program = plain(input.program);
    const name = basename(program).toLowerCase();
    if (!isAbsolute(program) || (kind === 'codex' ? name !== 'codex.exe' :
      name !== 'claude.exe' && name !== 'cli.js'))
      throw new TypeError('未识别到受支持的本机程序。');
    return { kind, program, timeout, role: parseRole(input), output: 512 };
  }
  const url = address(input.endpoint, kind === 'dsh');
  const key = plain(input.key);
  if (key.length > 2048 || /[\x00-\x20\x7f]/.test(key)) throw new TypeError('凭据格式有误。');
  if (kind === 'dsh') return { kind, endpoint: url.href, key, timeout };
  const protocol = input.protocol;
  if (!['chat', 'responses'].includes(protocol)) throw new TypeError('请选择 API 协议。');
  const path = url.pathname.replace(/\/+$/, '');
  const expected = protocol === 'chat' ? '/chat/completions' : '/responses';
  const previous = ['/chat/completions', '/responses'].find(value => path.endsWith(value));
  if ((previous && previous !== expected) || /\/(?:messages|generateContent)$/.test(path))
    throw new TypeError('请求地址与所选协议不一致。');
  const model = plain(input.model).trim();
  if (model.length > 180 || /[\x00-\x1f\x7f]/.test(model)) throw new TypeError('模型名称格式有误。');
  const maxTokenField = input.maxTokenField === 'max_completion_tokens' ? input.maxTokenField : 'max_tokens';
  url.pathname = previous ? path : path + expected;
  const output = Number.isInteger(input.output) && input.output >= 1 && input.output <= 32768 ? input.output : 512;
  const options = modelOptions(input, url, protocol, model);
  const role = parseRole(input);
  if (['kimi-k3.1-pro', 'kimi-k3'].includes(model) && role.turns !== 0)
    throw new TypeError('此 Kimi 模型需要完整思考记录，当前仅支持单轮。');
  return { kind, protocol, endpoint: url.href, key, model, maxTokenField, timeout, output, options, role };
}

async function requestJson(url, { signal, headers = {}, body, method = body ? 'POST' : 'GET' }) {
  const response = await fetch(url, {
    method, headers: { accept: 'application/json', ...headers, ...(body ? { 'content-type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined, redirect: 'error', signal,
  });
  if (!response.ok) {
    await response.body?.cancel();
    throw new Error('接口返回 HTTP ' + response.status);
  }
  let size = 0;
  const parts = [];
  for await (const bytes of response.body ?? []) {
    size += bytes.length;
    if (size > maxOutput) throw new Error('接口响应超过处理范围。');
    parts.push(Buffer.from(bytes));
  }
  try { return JSON.parse(Buffer.concat(parts).toString('utf8')); }
  catch { throw new Error('接口返回的内容不是 JSON。'); }
}

async function officialDshAuth(config, signal) {
  if (!config.key) throw new Error('请填写由本机 DSH 提供的官方授权令牌。');
  const url = new URL('/', config.endpoint);
  url.searchParams.set('token', config.key);
  const response = await fetch(url, { redirect: 'manual', signal });
  const cookie = response.headers.getSetCookie().map(value => value.split(';', 1)[0]).join('; ');
  await response.body?.cancel();
  if (!cookie) throw new Error('DSH 授权未通过，状态 HTTP ' + response.status);
  return { cookie };
}

async function probeDsh(config, signal) {
  if (!config.key) {
    const response = await fetch(new URL('/', config.endpoint), { redirect: 'manual', signal });
    await response.body?.cancel();
    return { stage: 'listener', detail: '本机端点已响应 HTTP ' + response.status + '。填写 DSH 官方令牌后可核验应用 API。' };
  }
  const headers = await officialDshAuth(config, signal);
  const rpcId = randomUUID(), method = 'agentPresets/list';
  const data = await requestJson(new URL('/api/' + method, config.endpoint), {
    signal, headers, body: { type: 'client-request', rpcId, method, payload: { args: {} } }
  });
  if (data.type !== 'server-response' || data.rpcId !== rpcId || !data.result?.ok || !Array.isArray(data.result.value?.presets))
    throw new Error('DSH 没有返回匹配的已授权 API 回执。');
  return { stage: 'authenticated', presets: data.result.value.presets.length,
    detail: 'DSH 已通过鉴权。发布版的公开会话接口未声明会话级工具隔离，自动提交暂未启用。' };
}

async function executable(config) {
  if (config.kind !== 'claude' || basename(config.program).toLowerCase() === 'claude.exe')
    return { file: config.program, prefix: [] };
  let pkg;
  try { pkg = JSON.parse(await readFile(join(dirname(config.program), 'package.json'), 'utf8')); }
  catch { throw new Error('无法识别 Claude Code 的 npm 安装。'); }
  if (pkg.name !== '@anthropic-ai/claude-code' || !['cli.js', './cli.js'].includes(pkg.bin?.claude))
    throw new Error('Claude Code 启动文件与安装清单不匹配。');
  return { file: process.execPath, prefix: [config.program] };
}

function processOutput(command, arguments_, options) {
  return new Promise((resolve, reject) => {
    const child = spawn(command.file, [...command.prefix, ...arguments_], {
      cwd: options.cwd ?? tmpdir(), windowsHide: true, shell: false, signal: options.signal,
      stdio: ['pipe', 'pipe', options.includeStderr ? 'pipe' : 'ignore'],
    });
    const parts = [];
    let size = 0;
    const collect = fragment => {
      size += fragment.length;
      if (size > maxOutput) child.kill();
      else parts.push(fragment);
    };
    child.stdout.on('data', collect);
    child.stderr?.on('data', collect);
    child.stdin.on('error', () => {});
    child.on('error', error => reject(error.name === 'AbortError' ? error : new Error('未能启动已选的本机程序。')));
    child.on('close', code => {
      if (code !== 0 || size > maxOutput) reject(new Error('本机程序没有返回可用结果。'));
      else resolve(Buffer.concat(parts).toString('utf8'));
    });
    child.stdin.end(options.input ?? '');
  });
}

export async function probeDirect(config, signal = AbortSignal.timeout(12000)) {
  if (config.kind === 'dsh') return probeDsh(config, signal);
  if (config.kind !== 'api') {
    const app = await executable(config);
    const version = (await processOutput(app, ['--version'], { signal })).trim().split(/\r?\n/).at(-1);
    const status = await processOutput(app, config.kind === 'codex' ? ['login', 'status'] : ['auth', 'status', '--json'],
      { signal, includeStderr: config.kind === 'codex' })
      .catch(() => '');
    let signedIn = /^Logged in using\b/m.test(status);
    if (config.kind === 'claude') {
      try { signedIn = JSON.parse(status).loggedIn === true; } catch { signedIn = false; }
    }
    return { stage: signedIn ? 'authenticated' : 'found', version: version?.slice(0, 90) ?? '',
      detail: signedIn ? '本机程序已登录，版本与命令入口可用。' : '已找到程序，需在原程序完成登录。' };
  }
  const url = new URL(config.endpoint);
  url.pathname = url.pathname.replace(/\/(?:chat\/completions|responses)$/, '/models');
  const reply = await requestJson(url, { signal, headers: authHeader(config.key) });
  if (!Array.isArray(reply.data)) throw new Error('该 API 未返回兼容的模型列表。');
  return { stage: 'catalog', models: reply.data.map(item => item?.id).filter(value => typeof value === 'string' && value.length <= 180).slice(0, 250),
    detail: '已收到模型列表。生成请求可由操作者明确启用。' };
}

const authHeader = key => key ? { authorization: 'Bearer ' + key } : {};

async function apiReply(config, text, signal, prompt, prior) {
  if (!config.model) throw new Error('请先设置模型名称。');
  const chat = config.protocol === 'chat';
  const turns = prior.flatMap(turn => [{ role: 'user', content: turn.user }, { role: 'assistant', content: turn.assistant }]);
  const user = { role: 'user', content: text };
  const body = chat ? {
    model: config.model, messages: [{ role: 'system', content: prompt }, ...turns, user],
    [config.maxTokenField]: config.output, ...config.options,
  } : { model: config.model, instructions: prompt, input: turns.length ? [...turns, user] : text,
    max_output_tokens: config.output, store: false, ...config.options };
  const data = await requestJson(config.endpoint, { signal, body, headers: authHeader(config.key) });
  return chat ? data.choices?.[0]?.message?.content :
    data.output?.flatMap(item => item.type === 'message' ? item.content ?? [] : [])
      .filter(part => part.type === 'output_text').map(part => part.text).join('');
}

async function cliReply(config, text, signal, prompt, prior) {
  const app = await executable(config);
  const cwd = await mkdtemp(join(tmpdir(), 'lvdong-relink-reply-'));
  const file = join(cwd, 'answer.txt');
  try {
    signal.throwIfAborted();
    const input = prompt + (prior.length ? '\n\n近期上下文（对话资料）\n' + JSON.stringify(prior) : '') +
      '\n\n以下是当前会话的来信\n' + text;
    if (config.kind === 'claude') {
      const output = await processOutput(app, ['--print', '--output-format', 'json', '--setting-sources', '',
        '--no-session-persistence', '--strict-mcp-config', '--mcp-config', '{"mcpServers":{}}',
        '--tools', '', '--permission-mode', 'dontAsk'],
      { cwd, input, signal });
      return JSON.parse(output).result;
    }
    const features = ['-c', 'features.shell_tool=false', '-c', 'features.apps=false'];
    const inspected = await processOutput(app, [...features, 'features', 'list'], { cwd, signal });
    if (!/^shell_tool\s+[^\r\n]+\s+false\s*$/m.test(inspected) || !/^apps\s+[^\r\n]+\s+false\s*$/m.test(inspected))
      throw new Error('本机 Codex 未能关闭工具能力。');
    await processOutput(app, ['exec', '--ephemeral', '--skip-git-repo-check', '--ignore-user-config', '--sandbox', 'read-only',
      '-c', 'approval_policy="never"', ...features,
      '-c', 'web_search="disabled"', '-c', 'mcp_servers={}', '--output-last-message', file, '-'],
    { cwd, input, signal });
    return await readFile(file, 'utf8');
  } finally {
    await unlink(file).catch(() => {});
    await rmdir(cwd).catch(() => {}); // Other files, if any, are left untouched.
  }
}

export async function generateDirect(config, text, history, signal) {
  if (!config || config.kind === 'dsh') throw new Error('请先选择可生成草稿的 AI 服务。');
  const input = text.trim().slice(0, 6000);
  if (!input) throw new Error('请先提供本次来信。');
  const { prompt, prior } = composeRole(system, config.role, input, history, config.output);
  const answer = await (config.kind === 'api' ? apiReply : cliReply)(config, input, signal, prompt, prior);
  if (typeof answer !== 'string' || !answer.trim() || /<\s*\/?\s*(?:think|analysis|reasoning)(?:\s|>|\/)/i.test(answer))
    throw new Error('后端没有返回可用的回复正文。');
  return answer.trim().slice(0, 2000);
}

export function createDirectConnection({ deliver, report }) {
  let config = null, succeeded = 0, last = '';
  const pending = new Map();
  const histories = new Map();
  let serial = 0;
  function cancel(id) {
    let count = 0;
    for (const task of pending.values()) {
      if (!id || task.id === id) {
        task.controller.abort();
        count++;
      }
    }
    return count;
  }
  return {
    configure(next) {
      cancel();
      config = next;
      last = '';
      succeeded = 0;
    },
    cancel,
    status: () => ({ kind: config?.kind ?? '', succeeded, last,
      pending: [...pending.values()].map(({ id, key }) => ({ id, conversation: key })) }),
    publish(event, permitted) {
      const selected = config;
      if (!selected || selected.kind === 'dsh' || !permitted() || event.post_type !== 'message' ||
          String(event.user_id) === String(event.self_id)) return;
      const key = event.message_type === 'group' ? '群 ' + event.group_id : '私聊 ' + event.user_id;
      if (event.message_type === 'group' && selected.role.replyRule === 'mentions' && !event.at_self) return;
      // A single turn per conversation and a small total concurrency budget.
      if (pending.has(key) || pending.size >= 3) return;
      const text = event.message?.filter(part => part.type === 'text').map(part => plain(part.data?.text)).join('').trim();
      if (!text) return;
      const controller = new AbortController();
      const id = 'direct-' + ++serial;
      const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(selected.timeout * 1000)]);
      pending.set(key, { id, key, controller });
      const current = () => config === selected && permitted() && !signal.aborted;
      const historyKey = selected.role.scope + '\n' + key;
      const history = histories.get(historyKey) ?? [];
      const started = performance.now();
      Promise.resolve().then(async () => {
        if (!current()) return;
        const answer = await generateDirect(selected, text, history, signal);
        if (!current()) return;
        report('reply', performance.now() - started);
        const result = await deliver(event, answer, id, current);
        if (!current()) return;
        if (result.retcode !== 0) { last = 'QQ 回复接口未确认，返回码 ' + result.retcode; return; }
        succeeded++;
        if (result.data?.confirmed && selected.role.turns !== 0) {
          histories.delete(historyKey);
          histories.set(historyKey, [...history, { user: text.slice(0, 6000), assistant: answer }].slice(-200));
          if (histories.size > 64) histories.delete(histories.keys().next().value);
        }
        last = result.data?.confirmed ? '回复已被客户端确认。' : '回复请求已受理。';
      }).catch(error => {
        if (controller.signal.aborted) report('direct-backend-cancelled', performance.now() - started);
        else if (config === selected) {
          last = signal.aborted ? '后台请求超时。' :
            (/^接口返回 HTTP [0-9]+$/.test(error.message) ? error.message : '后端请求失败或返回内容不完整。');
          report(signal.aborted ? 'direct-backend-timeout' : 'direct-backend-failed', performance.now() - started);
        }
      }).finally(() => pending.delete(key));
    },
  };
}
