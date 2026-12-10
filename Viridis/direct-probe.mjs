import { parseDirectConfig, probeDirect } from './direct-backends.mjs';

try {
  const pieces = [];
  let size = 0;
  for await (const piece of process.stdin) {
    size += piece.length;
    if (size > 16 * 1024) throw new Error('配置超出检查范围。');
    pieces.push(piece);
  }
  const config = parseDirectConfig(JSON.parse(Buffer.concat(pieces, size).toString('utf8')));
  console.log(JSON.stringify({ ok: true, data: await probeDirect(config) }));
} catch (error) {
  const safe = error.message?.replace(/https?:\/\/[^ ]+/g, '[endpoint]');
  console.log(JSON.stringify({ ok: false, error: safe ?? '连接检查失败。' }));
  process.exitCode = 1;
}
