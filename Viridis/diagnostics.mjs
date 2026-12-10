// Fixed-vocabulary observations. This channel never receives business payloads.
const vocabulary = new Set([
  'ready', 'unavailable', 'receive', 'blocked', 'queued', 'running', 'cancelled',
  'command', 'forward', 'direct', 'reply', 'accepted', 'confirmed', 'failed', 'unknown',
  'online', 'backlog', 'conversion-failed', 'direct-backend-failed', 'direct-backend-cancelled',
  'direct-backend-timeout', 'stopped', 'stop-uncertain',
]);

export function diagnosticTrail(now = Date.now) {
  const counters = Object.create(null);
  const recent = [];
  const start = now();
  return {
    mark(code, duration) {
      if (!vocabulary.has(code)) return;
      const event = { code, at: now() };
      if (Number.isFinite(duration) && duration >= 0) event.duration = Math.round(duration);
      counters[code] = (counters[code] ?? 0) + 1;
      recent.push(event);
      if (recent.length > 96) recent.shift();
    },
    snapshot() {
      return { schema: 1, takenAt: now(), uptimeMs: now() - start, totals: { ...counters },
        recent: recent.map(entry => ({ ...entry })) };
    },
  };
}
