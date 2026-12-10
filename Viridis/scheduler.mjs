// viridis — message dispatch scheduler.
//
// Tasks are bound to account + session generation + conversation
// (chatType:target). Different conversations run in parallel up to
// `concurrency`; the same conversation runs strictly in order. A requestId is
// idempotent: enqueueing it again returns the same task and never executes a
// second native send. Events are deduplicated by their native identity
// (account + generation + chatType + peer + messageId + senderUid), never by
// text. Cancellation only removes queued tasks; an in-flight send is unknown
// and is never auto-retried. stop() refuses new work and cancels the queue.
export function createScheduler({ concurrency = 4, maxQueue = 200, onChange = () => {}, now = Date.now } = {}) {
  if (!Number.isSafeInteger(concurrency) || concurrency < 1 || concurrency > 32)
    throw new TypeError('concurrency must be 1..32');
  if (!Number.isSafeInteger(maxQueue) || maxQueue < 1 || maxQueue > 10000)
    throw new TypeError('maxQueue must be 1..10000');
  const tasks = new Map();       // task id -> task
  const requests = new Map();    // requestId -> task
  const queues = new Map();      // session key -> queued tasks
  const runningKeys = new Set(); // session keys with a task in flight
  const seenEvents = new Set();
  const seenOrder = [];
  let running = 0;
  let stopped = false;
  let sequence = 0;

  const publicTask = task => Object.freeze({
    id: task.id, account: task.account, generation: task.generation,
    chatType: task.chatType, target: task.target, requestId: task.requestId,
    state: task.state, attempts: task.attempts, createdAt: task.createdAt,
    startedAt: task.startedAt, finishedAt: task.finishedAt,
    retcode: task.retcode ?? null, message: task.message ?? null, duplicate: task.duplicate === true,
  });
  const emit = task => { try { onChange(publicTask(task)); } catch { /* observer must not break dispatch */ } };
  const sessionKey = task => `${task.account}:${task.generation}:${task.chatType}:${task.target}`;
  const classify = result => {
    const reply = result?.result;
    if (!reply) return { state: 'unknown', retcode: null, message: 'no host result' };
    if (reply.retcode === 0) return { state: 'succeeded', retcode: 0, message: reply.message ?? null };
    if (reply.retcode === 1500 || reply.retcode === 1501) return { state: 'unknown', retcode: reply.retcode, message: reply.message ?? null };
    return { state: 'failed', retcode: reply.retcode, message: reply.message ?? null };
  };

  function schedule() {
    while (!stopped && running < concurrency) {
      let picked = null;
      for (const [key, queue] of queues) {
        if (runningKeys.has(key)) continue;
        const task = queue.shift();
        if (!queue.length) queues.delete(key);
        picked = { key, task };
        break;
      }
      if (!picked) return;
      const { key, task } = picked;
      running++;
      runningKeys.add(key);
      task.state = 'running';
      task.startedAt = now();
      task.attempts++;
      emit(task);
      Promise.resolve().then(() => task.run(task)).then(result => {
        const verdict = classify(result);
        task.state = verdict.state;
        task.retcode = verdict.retcode;
        task.message = verdict.message;
        task.result = result;
        task.finishedAt = now();
        emit(task);
        task.resolve(result);
      }, error => {
        task.state = 'failed';
        task.message = error?.message ?? 'dispatch failed';
        task.finishedAt = now();
        emit(task);
        task.reject(error);
      }).finally(() => {
        task.run = null;
        running--;
        runningKeys.delete(key);
        schedule();
      });
    }
  }

  function enqueue({ account, generation, chatType, target, requestId, dedupeKey = requestId, fingerprint, origin, run }) {
    if (stopped) throw Object.assign(new Error('dispatcher stopped'), { code: 'STOPPED' });
    if (typeof account !== 'string' || !/^[1-9]\d{0,9}$/.test(account) ||
        typeof generation !== 'string' || !generation ||
        ![1, 2].includes(chatType) || typeof target !== 'string' || !target ||
        typeof requestId !== 'string' || !requestId || requestId.length > 128 ||
        typeof run !== 'function') throw new TypeError('Invalid dispatch task');
    if (requests.has(dedupeKey)) {
      const existing = requests.get(dedupeKey);
      if (existing.account !== account || existing.generation !== generation || existing.chatType !== chatType ||
          existing.target !== target || existing.fingerprint !== fingerprint)
        throw Object.assign(new Error('Request id was used for a different operation'), { code: 'ECHO_CONFLICT' });
      existing.duplicate = true;
      emit(existing);
      return { task: existing, duplicate: true };
    }
    const queuedCount = [...queues.values()].reduce((count, queue) => count + queue.length, 0);
    if (running + queuedCount >= maxQueue) throw Object.assign(new Error('dispatch queue full'), { code: 'QUEUE_FULL' });
    if (tasks.size >= 256) {
      for (const [id, previous] of tasks) {
        if (previous.finishedAt !== null) tasks.delete(id);
        if (tasks.size < 256) break;
      }
    }
    const task = {
      id: `task-${++sequence}`, account, generation, chatType, target, requestId, fingerprint, origin,
      state: 'queued', attempts: 0, createdAt: now(), startedAt: null, finishedAt: null,
      duplicate: false, run, result: null, retcode: null, message: null,
    };
    task.promise = new Promise((resolve, reject) => { task.resolve = resolve; task.reject = reject; });
    tasks.set(task.id, task);
    requests.set(dedupeKey, task);
    const key = sessionKey(task);
    const queue = queues.get(key) ?? [];
    queue.push(task);
    queues.set(key, queue);
    emit(task);
    schedule();
    return { task, duplicate: false };
  }

  function cancel(taskId) {
    const task = tasks.get(taskId);
    if (!task || task.state !== 'queued') return false;
    for (const [key, queue] of queues) {
      const index = queue.indexOf(task);
      if (index < 0) continue;
      queue.splice(index, 1);
      if (!queue.length) queues.delete(key);
      task.state = 'cancelled';
      task.finishedAt = now();
      task.run = null;
      emit(task);
      task.resolve({ generation: task.generation,
        result: { status: 'failed', retcode: 1502, data: null, message: 'cancelled' } });
      return true;
    }
    return false;
  }

  function revokeQueued(predicate, message = 'Target outside the current access policy', retcode = 1403) {
    let count = 0;
    for (const [key, queue] of [...queues]) {
      for (const task of [...queue]) {
        if (task.state !== 'queued' || !predicate(task)) continue;
        const index = queue.indexOf(task);
        if (index < 0) continue;
        queue.splice(index, 1);
        task.state = 'cancelled';
        task.finishedAt = now();
        task.run = null;
        emit(task);
        task.resolve({ generation: task.generation, result: { status: 'failed', retcode,
          data: null, message } });
        count++;
      }
      if (!queue.length) queues.delete(key);
    }
    return count;
  }

  function stop() {
    stopped = true;
    let drained;
    const done = new Promise(resolve => { drained = resolve; });
    for (const queue of [...queues.values()]) {
      for (const task of queue.splice(0)) {
        task.state = 'cancelled';
        task.finishedAt = now();
        task.run = null;
        emit(task);
        task.resolve({ generation: task.generation,
          result: { status: 'failed', retcode: 1502, data: null, message: 'cancelled' } });
      }
    }
    queues.clear();
    const check = () => { if (running === 0) drained(); else setTimeout(check, 20); };
    check();
    return done;
  }

  function ingestEvent({ account, generation, chatType, peer, messageId, senderUid }) {
    if (![1, 2].includes(chatType) || typeof peer !== 'string' || !peer ||
        typeof messageId !== 'string' || !messageId || typeof senderUid !== 'string') return false;
    const key = `${account}:${generation}:${chatType}:${peer}:${messageId}:${senderUid}`;
    if (seenEvents.has(key)) return false;
    seenEvents.add(key);
    seenOrder.push(key);
    while (seenOrder.length > 2000) seenEvents.delete(seenOrder.shift());
    return true;
  }

  return {
    enqueue, cancel, stop, revokeQueued, ingestEvent,
    get: id => { const task = tasks.get(id); return task ? publicTask(task) : null; },
    list: () => [...tasks.values()].map(publicTask),
    snapshot: () => ({ running, concurrency, queued: [...queues.values()].reduce((n, q) => n + q.length, 0),
      tasks: [...tasks.values()].map(publicTask) }),
    request: id => requests.get(id) ? publicTask(requests.get(id)) : null,
  };
}
