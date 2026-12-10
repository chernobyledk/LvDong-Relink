import { readFileSync } from 'node:fs';

const { rules, hosts } = JSON.parse(readFileSync(new URL('./model-effort.json', import.meta.url), 'utf8'));

export function modelOptions(input, url, protocol, model) {
  const effort = input.effort || 'auto';
  if (effort === 'auto') return {};
  const provider = input.provider;
  const host = url.hostname;
  const known = hosts[host] === provider || ['localhost', '127.0.0.1', '[::1]'].includes(host);
  const rule = known && rules.find(([owner, wire, models]) =>
    owner === provider && (wire === '*' || wire === protocol) && models.split(' ').includes(model));
  if (!rule) throw new TypeError('当前模型和服务地址没有可用的思考强度。');
  const [, , , parameter, on, off, levels] = rule;
  const switching = effort === 'off' || effort === 'on';
  const selected = switching ? effort === 'off' ? off : on : on;
  if ((switching && !selected) || (!switching && !levels.split(' ').includes(effort)))
    throw new TypeError('当前模型不支持选中的思考档位。');
  if (parameter === 'enable_thinking') return { enable_thinking: selected === 'true' };
  const mode = parameter === 'thinking' && selected ? { thinking: { type: selected } } : {};
  if (parameter === 'thinking' && switching) return mode;
  const level = switching ? selected : effort;
  return protocol === 'responses' ? { ...mode, reasoning: { effort: level } } : { ...mode, reasoning_effort: level };
}
