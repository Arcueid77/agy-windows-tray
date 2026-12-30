import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import { existsSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const SCRUB_ENV_EXACT = new Set([
  'ELECTRON_RUN_AS_NODE',
  'NODE_OPTIONS',
  'NODE_USE_ENV_PROXY',
  'ANTIGRAVITY_LS_ADDRESS',
  'ANTIGRAVITY_CSRF_TOKEN',
  'ANTIGRAVITY_AGENTAPI_EXE',
  'AGY_POWERTOOLS_VERSION'
]);

const SCRUB_ENV_PREFIXES = [
  'ANTIGRAVITY_',
  'AGY_'
];

export function buildHelperEnv(baseEnv = process.env) {
  const env = { ...baseEnv };
  for (const key of Object.keys(env)) {
    const upper = key.toUpperCase();
    if (SCRUB_ENV_EXACT.has(upper) || SCRUB_ENV_PREFIXES.some(prefix => upper.startsWith(prefix))) {
      delete env[key];
    }
  }
  return env;
}

function resolvePortFile() {
  if (process.env.ANTIGRAVITY_CDP_PORT_FILE) return process.env.ANTIGRAVITY_CDP_PORT_FILE;
  if (process.env.AGY_BROWSER_ACTIVE_PORT_FILE) return process.env.AGY_BROWSER_ACTIVE_PORT_FILE;
  const appData = process.env.APPDATA || join(homedir(), 'AppData', 'Roaming');
  return join(appData, 'Antigravity', 'DevToolsActivePort');
}


export function isHubPage(target, port) {
  try {
    const url = new URL(target.url);
    const socket = new URL(target.webSocketDebuggerUrl);
    if (target.type !== 'page' || !/^[a-z0-9_-]{1,100}$/i.test(target.id) ||
        socket.protocol !== 'ws:' || socket.hostname !== '127.0.0.1' || socket.port !== String(port) ||
        socket.username || socket.password || socket.pathname !== '/devtools/page/' + target.id ||
        !['127.0.0.1','localhost','[::1]'].includes(url.hostname) || url.username || url.password ||
        !(url.protocol === 'https:' || (url.protocol === 'http:' && url.port))) return false;
    return /(?:^| - |\(\d+\) )Antigravity(?:\s*(?:\([^)]+\)|\[[^\]]+\]))?$/i.test(target.title) ||
      /^\/(?:c\/[\w~+-]+|powertools|customizations|automations)(?:\/|$)/.test(url.pathname);
  } catch { return false; }
}

// Runs in the top-level hub page. Only bounded status, title, aggregate counts,
// six RGB colors and cached percentages leave the page. Never send task contents or account IDs.
export function observePage() {
  if (globalThis !== globalThis.top || !['localhost','127.0.0.1','[::1]'].includes(location.hostname) ||
      !(location.protocol === 'https:' || (location.protocol === 'http:' && location.port)) ||
      (!globalThis.electronNative && !globalThis.__agyNativeAdapter?.active)) return null;
  const focused = document.hasFocus();
  const title = document.title.slice(0, 511);
  let unread = Number(/^\((\d{1,6})\)/.exec(title)?.[1] || 0);
  const active = /^\/c\/([\w~+-]+)/.exec(location.pathname)?.[1] || '';
  let state = 'unknown', busy = false, running;
  try {
    const adapter = globalThis.__agyNativeAdapter;
    if (adapter?.active) {
      running = adapter.runningConversations?.();
      if (Array.isArray(running)) {
        const current = running.find(r => r.isCurrent || r.id === active);
        const relevant = current || (!active && (running.find(r => r.status === 'waiting') || running[0]));
        busy = Boolean(relevant);
        state = relevant?.status === 'waiting' ? 'waiting' : busy ? 'running' : 'idle';
        const exec = active && !current ? adapter.executionState?.(active) : null;
        if (exec?.live?.lastCase === 'errorMessage' || exec?.live?.genError) state = 'error';
      }
      const count = adapter.unreadCount?.(active, focused);
      if (Number.isSafeInteger(count)) unread = Math.max(unread, Math.min(count, 999999));
    }
  } catch { /* An adapter being reloaded must not disable the window controls. */ }
  const quota = {};
  try {
    // The normal quota service may issue a request. Only inspect the already
    // fulfilled local cache, and keep the lowest remaining pool for each period.
    const adapter = globalThis.__agyNativeAdapter;
    const entry = adapter?.active && adapter.store?.()?.getState?.()?.modelQuotaApi?.queries?.all;
    const now = Date.now(), stamp = entry?.fulfilledTimeStamp;
    if (entry?.status === 'fulfilled' && !entry.error && !entry.readFailed && !entry.data?.readFailed &&
        Number.isSafeInteger(stamp) && stamp > 0 && stamp <= now && now - stamp < 300_000 &&
        Array.isArray(entry.data?.groups)) {
      for (const group of entry.data.groups.slice(0, 64)) {
        if (!Array.isArray(group?.buckets)) continue;
        for (const b of group.buckets.slice(0, 64)) {
          if (!b || b.disabled) continue;
          const fraction = b.remaining?.case === 'remainingFraction' ? b.remaining.value : b.remainingFraction;
          if (!Number.isFinite(fraction) || fraction < 0 || fraction > 1) continue;
          const reset = b.resetTimeMs ?? (b.resetTime?.seconds != null ? Number(b.resetTime.seconds) * 1000 :
            typeof b.resetTime === 'string' ? Date.parse(b.resetTime) : null);
          if (reset != null && (!Number.isFinite(reset) || reset <= now)) continue;
          const id = typeof b.bucketId === 'string' ? b.bucketId : '';
          const period = b.window === 'weekly' || /weekly/i.test(id) ? 'weekly' :
            b.window === '5h' || /5h/i.test(id) ? 'fiveHour' : null;
          if (!period) continue;
          quota[period] = Math.min(quota[period] ?? 100, Math.round(fraction * 100));
          quota.quotaAt = stamp;
        }
      }
    }
  } catch { /* Missing or changing cache schemas never affect tray actions. */ }
  let theme;
  try {
    // Read the client's resolved theme tokens. Do not forward CSS or resources.
    const style = getComputedStyle(document.body);
    const colors = ['background','foreground','primary','success','warning','error']
      .map(key => style.getPropertyValue('--' + key).trim());
    if (colors.every(value => /^#[0-9a-f]{6}$/i.test(value)))
      theme = colors.map(value => value.slice(1)).join('');
  } catch { /* Older clients may not expose a theme. */ }
  if (unread && (state === 'unknown' || state === 'idle')) state = 'unread';
  const key = '__agyWindowsTrayV2';
  if (!globalThis[key]) {
    const guard = { until: 0, pending: 0, serial: 0 };
    const fail = () => {
      guard.until = 0;
      const notice = document.createElement('div');
      notice.textContent = /^zh/i.test(navigator.language) ? '未确认窗口已隐藏，请检查托盘助手。' :
        'Hide was not confirmed. Check the tray helper.';
      notice.setAttribute('role', 'status');
      notice.setAttribute('data-agy-ext-root','windows-tray');
      notice.style.cssText = 'position:fixed;bottom:24px;right:24px;z-index:2147483600;padding:12px 16px;border-radius:8px;background:#24272d;color:white;pointer-events:none';
      document.body?.append(notice);
      setTimeout(() => notice.remove(), 3500);
    };
    guard.ack = (seq, ok) => {
      if (guard.pending !== seq) return;
      guard.pending = 0;
      clearTimeout(guard.timer);
      if (!ok) fail();
    };
    guard.arm = enabled => { guard.until = enabled ? Date.now() + 5200 : 0; };
    const click = event => {
      if (!event.isTrusted || Date.now() >= guard.until || globalThis.electronNative?.customWindowControls !== true ||
          typeof globalThis.__agyTrayHideV2 !== 'function' ||
          !event.target?.closest?.('[data-testid="window-control-close"]')) return;
      if (!guard.pending) {
        const seq = ++guard.serial;
        try { globalThis.__agyTrayHideV2(String(seq)); } catch { guard.until = 0; return; }
        guard.pending = seq;
        guard.timer = setTimeout(() => guard.ack(seq, false), 3100);
      }
      event.preventDefault();
      event.stopImmediatePropagation();
    };
    guard.dispose = () => {
      document.removeEventListener('click', click, true);
      guard.until = 0;
      clearTimeout(guard.timer);
      delete globalThis[key];
    };
    document.addEventListener('click', click, true);
    globalThis[key] = guard;
  }
  // Keep the real keys in this renderer. A row handle belongs to one page and
  // survives reordering, but never a removed row, a stale sample or a reload.
  const guard = globalThis[key];
  const changed = guard.route !== location.pathname;
  guard.route = location.pathname;
  const sessions = [];
  let canNavigate = false;
  const now = Date.now();
  const previous = guard.owner === globalThis.__agyNativeAdapter ? guard.observed : null;
  guard.owner = globalThis.__agyNativeAdapter;
  const observed = guard.observed = new Map();
  guard.openSession = null;
  try {
    const adapter = globalThis.__agyNativeAdapter;
    const directory = adapter?.active && adapter.conversationDirectory?.()?.byId;
    if (directory && typeof directory === 'object' && !Array.isArray(directory)) {
      const items = Object.values(directory).filter(item => item && !item.archived &&
        typeof item.id === 'string' && item.id && directory[item.id] === item);
      const byRecency = (a,b) => (b.updatedAtMs || 0) - (a.updatedAtMs || 0);
      const hasActivity = Array.isArray(running);
      const live = new Map((hasActivity ? running : [])
        .filter(r => r && ['waiting','running','stopping'].includes(r.status)).map(r => [r.id,r.status]));
      let unseen = new Set();
      try {
        const list = adapter.unreadConversations?.(active, focused);
        if (Array.isArray(list)) {
          unseen = new Set(list.filter(Boolean).map(r => r.id));
          unread = Math.max(unread, Math.min(999999, unseen.size));
        }
      } catch { /* Keep the window count. */ }
      const rank = { error: 5, waiting: 4, unread: 3, running: 2, finished: 1, idle: 0, recent: 0 };
      const candidates = [];
      // Limit per-conversation execution probes even with a large history.
      for (const item of items.sort(byRecency)) {
        const id = item.id;
        const old = previous?.get(id);
        const status = live.get(id);
        if (candidates.length >= 12 && !status && !unseen.has(id) && id !== active && !old) continue;
        let state = status === 'waiting' ? 'waiting' : unseen.has(id) ? 'unread' :
          status ? 'running' : hasActivity ? 'idle' : 'recent';
        if (!status && candidates.length < 24) {
          try {
            const exec = adapter.executionState?.(id)?.live;
            if (exec?.lastCase === 'errorMessage' || exec?.genError) state = 'error';
          } catch { /* Execution state is optional. */ }
        }
        const fresh = old && now >= old.at && now - old.at < 9000;
        if (fresh && state === 'idle' && (old.running ||
            (old.state === 'finished' && now - old.since < 300_000))) state = 'finished';
        const since = fresh && state === old.state ? old.since : now;
        candidates.push({ item, state, since, running: Boolean(status), op: fresh ? old.op : 0 });
      }
      // Keep important tasks even if older, then preserve recent ordering on
      // the wire. Only the panel changes the presentation order.
      const top = candidates.sort((a,b) => rank[b.state] - rank[a.state]).slice(0,12);
      guard.nextOp ??= 1 + Math.floor(Math.random() * 1_000_000_000);
      for (const row of top.sort((a,b) => byRecency(a.item,b.item))) {
        const { item, state, since } = row;
        const op = row.op || ++guard.nextOp;
        const title = typeof item.title === 'string' ? item.title.trim() : '';
        const label = !title || title === item.id ? '' :
          title.replace(/[\s\x00-\x1f\x7f]+/g,' ').slice(0,72).replace(/[\uD800-\uDBFF]$/,'');
        observed.set(item.id, { op, state, since, at: now, running: row.running });
        sessions.push({ op, title: label, state, current: item.id === active,
          seconds: Math.min(31_536_000, Math.floor((now - since) / 1000)) });
      }
      canNavigate = sessions.length > 0 && typeof adapter.router?.()?.navigate === 'function';
      if (canNavigate) guard.openSession = op => {
        try {
          if (globalThis[key] !== guard || guard.observed !== observed || guard.route !== location.pathname ||
              adapter !== globalThis.__agyNativeAdapter ||
              !adapter.active || Date.now() < now || Date.now() - now >= 9000) return;
          for (const [id, row] of observed) {
            if (row.op !== op) continue;
            const item = adapter.conversationDirectory()?.byId?.[id];
            if (item?.id !== id || item.archived) return;
            const route = { to:'/c/$cascadeId', params:{cascadeId:id} };
            if (item.projectId) route.search = { project:item.projectId };
            Promise.resolve(adapter.router()?.navigate?.(route)).catch(() => {});
            return;
          }
        } catch { /* The native window was already woken. Never navigate by URL. */ }
      };
    }
  } catch { /* Missing directory or router: keep window actions usable. */ }
  return { title, focused, unread, state, busy, changed, ...quota, ...(theme ? {theme} : {}),
    ...(sessions.length ? {sessions,canNavigate} : {}) };
}

const observe = '(' + observePage.toString() + ')()';

export function attach(target, id, report, closed, Socket = WebSocket) {
  const socket = new Socket(target.webSocketDebuggerUrl);
  let operations = new Set(), sampledAt = 0;
  let serial = 0, sample = 0, stale = 0, finished = false, context = null;
  const send = (method, params) => {
    if (socket.readyState !== Socket.OPEN) return 0;
    const number = ++serial;
    socket.send(JSON.stringify({ id: number, method, params }));
    return number;
  };
  const evaluate = expression => send('Runtime.evaluate', { expression, returnByValue: true, silent: true });
  const finish = () => {
    if (finished) return;
    finished = true;
    clearInterval(timer);
    try { evaluate('globalThis.__agyWindowsTrayV2?.dispose()'); } catch {}
    try { send('Runtime.removeBinding', { name: '__agyTrayHideV2' }); } catch {}
    try { socket.close(); } catch {}
    report({ kind: 'gone', id });
    closed();
  };
  const read = () => {
    if (finished) return;
    if (socket.readyState !== Socket.OPEN || sample) {
      if (++stale >= 3) finish();
      return;
    }
    sample = evaluate(observe);
  };
  const timer = setInterval(read, 2000);
  socket.addEventListener('open', () => {
    if (finished) return;
    send('Runtime.enable');
    send('Runtime.addBinding', { name: '__agyTrayHideV2' });
    read();
  });
  socket.addEventListener('message', event => {
    if (finished) return;
    let message;
    try { message = JSON.parse(String(event.data)); } catch { return; }
    const params = message.params;
    if (message.method === 'Runtime.executionContextsCleared' ||
        (message.method === 'Runtime.executionContextDestroyed' && params?.executionContextId === context)) {
      context = null;
      operations.clear();
      sample = 0;
      report({ kind: 'gone', id });
    }
    if (message.method === 'Runtime.executionContextCreated' && params?.context?.auxData?.isDefault &&
        params.context.origin === new URL(target.url).origin && context == null) context = params.context.id;
    if (message.method === 'Runtime.bindingCalled' && params?.name === '__agyTrayHideV2' &&
        context != null && context === params.executionContextId && /^[1-9]\d{0,8}$/.test(params.payload)) {
      report({ kind: 'close', id, seq: Number(params.payload) });
    }
    if (sample && message.id === sample) {
      sample = stale = 0;
      operations.clear();
      const value = message.result?.result?.value;
      if (!value || typeof value.title !== 'string') { report({ kind: 'gone', id }); return; }
      const quota = {};
      if (Number.isSafeInteger(value.quotaAt) && value.quotaAt > 0 &&
          value.quotaAt <= Date.now() && Date.now() - value.quotaAt < 300_000) {
        for (const key of ['fiveHour', 'weekly']) {
          if (!Number.isInteger(value[key]) || value[key] < 0 || value[key] > 100) continue;
          quota[key] = value[key];
          quota.quotaAt = value.quotaAt;
        }
      }
      const status = { kind: 'status', id, title: value.title.slice(0,511), focused: value.focused === true,
        ...(typeof value.theme === 'string' && /^[0-9a-f]{36}$/i.test(value.theme) ? {theme:value.theme} : {}),
        ...quota,
        state: ['idle','running','waiting','unread','error'].includes(value.state) ? value.state : 'unknown',
        changed: value.changed === true, busy: value.busy === true, unread: Number.isInteger(value.unread) ? Math.min(999999, Math.max(0,value.unread)) : 0 };
      if (Array.isArray(value.sessions)) {
        const sessions = [], seen = new Set();
        for (const row of value.sessions.slice(0,12)) {
          if (!Number.isInteger(row?.op) || row.op < 1 || row.op > 2147483647 || seen.has(row.op) ||
              typeof row.title !== 'string' || row.title.length > 72 ||
              !['idle','running','waiting','error','unread','finished','recent'].includes(row.state) ||
              !Number.isInteger(row.seconds) || row.seconds < 0 || row.seconds > 31_536_000) continue;
          const item = { op:row.op, title:row.title.replace(/[\s\x00-\x1f\x7f]+/g,' ').trim(),
            state:row.state, seconds:row.seconds, current:row.current === true };
          if (JSON.stringify({...status, sessions:[...sessions,item],canNavigate:false}).length > 4096) break;
          seen.add(item.op);
          sessions.push(item);
        }
        if (sessions.length) {
          status.sessions = sessions;
          status.canNavigate = value.canNavigate === true && context != null;
          sampledAt = Date.now();
          if (status.canNavigate) operations = seen;
        }
      }
      report(status);
    }
  });
  socket.addEventListener('error', finish);
  socket.addEventListener('close', finish);
  return {
    id, finish, endpoint: target.webSocketDebuggerUrl,
    select(op) {
      if (finished || context == null || !operations.has(op) || Date.now() < sampledAt || Date.now() - sampledAt >= 9000) return;
      send('Runtime.evaluate', {contextId:context, silent:true, returnByValue:true,
        expression:'globalThis.__agyWindowsTrayV2?.openSession?.(' + op + ')'});
    },
    arm(enabled) { evaluate('globalThis.__agyWindowsTrayV2?.arm(' + Boolean(enabled && context != null) + ')'); },
    ack(seq, ok) {
      if (Number.isSafeInteger(seq)) evaluate('globalThis.__agyWindowsTrayV2?.ack(' + seq + ',' + Boolean(ok) + ')');
    }
  };
}

export function start(exePath, args = [], portFile = resolvePortFile()) {
  const child = spawn(exePath, ['--sidecar', ...args], {
    cwd: dirname(exePath), env: buildHelperEnv(), stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true
  });
  const clients = new Map();
  let nextId = 0, generation = 0, timer, enabled = false, stopping = false, delay = 1000;
  const report = item => {
    if (!stopping && child.stdin.writable && child.stdin.writableLength < 65536)
      child.stdin.write(JSON.stringify(item) + '\n');
  };
  const reset = () => {
    generation++;
    clearTimeout(timer);
    for (const client of [...clients.values()]) client.finish();
    clients.clear();
  };
  const discover = async epoch => {
    if (epoch !== generation || stopping || !enabled) return;
    try {
      const port = Number(readFileSync(portFile, 'utf8').split(/\r?\n/,1)[0]);
      if (!Number.isInteger(port) || port < 1 || port > 65535) return;
      const response = await fetch('http://127.0.0.1:' + port + '/json/list',
        { signal: AbortSignal.timeout(1500), redirect: 'error' });
      if (!response.ok) return;
      const list = await response.json();
      if (!Array.isArray(list) || epoch !== generation || stopping || !enabled) return;
      const active = new Map(list.filter(t => isHubPage(t,port)).slice(0,64).map(t => [t.id,t]));
      for (const [key, client] of clients) {
        if (active.get(key)?.webSocketDebuggerUrl !== client.endpoint) client.finish();
      }
      for (const [key, target] of active) {
        if (clients.has(key)) continue;
        const client = attach(target, ++nextId, report, () => clients.delete(key));
        clients.set(key,client);
      }
    } catch { /* Client startup, sleep, navigation and CDP disconnects are recoverable. */ }
    finally {
      if (!stopping && enabled && epoch === generation) {
        delay = clients.size ? 6000 : Math.min(delay * 2, 8000);
        timer = setTimeout(() => { void discover(epoch); }, delay);
      }
    }
  };
  child.stdin.on('error', () => reset());
  const lines = createInterface({ input: child.stdout });
  lines.on('line', line => {
    if (stopping) return;
    const [action, dest, seq, done] = line.trim().split(' ');
    if (action === 'disarm') { for (const page of clients.values()) page.arm(false); return; }
    if (action === 'off') { enabled = false; reset(); return; }
    if (action === 'on' || action === 'reconnect') {
      if (action === 'on' && enabled) return;
      reset();
      enabled = true;
      delay = 1000;
      void discover(generation);
      return;
    }
    const client = [...clients.values()].find(c => c.id === Number(dest));
    if (action === 'select' && /^[1-9]\d{0,9}$/.test(seq)) client?.select(Number(seq));
    if (action === 'arm') client?.arm(seq === '1');
    if (action === 'ack') client?.ack(Number(seq), done === '1');
  });
  function stop() {
    if (stopping) return;
    stopping = true;
    reset();
    if (child.stdin.writable) child.stdin.end('{"kind":"stop"}\n');
  }
  const finished = new Promise(resolve => {
    child.once('close', code => {
      reset();
      lines.close();
      resolve(stopping ? 0 : (code ?? 1));
    });
    child.once('error', () => { reset(); resolve(1); });
  });
  return { stop, finished };
}

async function main() {
  if (process.platform !== 'win32') return 0;
  const exePath = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'AgyWindowsTray.exe');
  if (!existsSync(exePath)) return 0;
  let current;
  const shutdown = () => current?.stop();
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
  let code;
  do {
    current = start(exePath);
    code = await current.finished;
  } while (code === 75);
  return code;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  process.exitCode = await main();
