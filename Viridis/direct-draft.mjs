import { generateDirect, parseDirectConfig } from './direct-backends.mjs';

try {
  const chunks = [];
  let size = 0;
  for await (const chunk of process.stdin) {
    size += chunk.length;
    if (size > 1024 * 1024) throw new Error('草稿请求过大。');
    chunks.push(chunk);
  }
  const { settings, text } = JSON.parse(Buffer.concat(chunks).toString('utf8'));
  const config = parseDirectConfig(settings);
  if (config.kind !== 'api') throw new Error('备用模式的草稿生成使用已保存的模型 API。');
  const answer = await generateDirect(config, text, [], AbortSignal.timeout(config.timeout * 1000));
  console.log(JSON.stringify({ ok: true, answer }));
} catch {
  console.log(JSON.stringify({ ok: false, error: '生成失败，请核对模型、配置和角色容量。' }));
  process.exitCode = 1;
}
