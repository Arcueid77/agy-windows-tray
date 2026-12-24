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

// Runs in the top-level hub page. Return only title, focus, aggregate counts
// and bounded state names. Never send task contents or conversation IDs.
export function observePage() {
  if (globalThis !== globalThis.top || !['localhost','127.0.0.1','[::1]'].includes(location.hostname) ||
      !(location.protocol === 'https:' || (location.protocol === 'http:' && location.port)) ||
      (!globalThis.electronNative && !globalThis.__agyNativeAdapter?.active)) return null;
  const focused = document.hasFocus();
  const title = document.title.slice(0, 511);
  let unread = Number(/^\((\d{1,6})\)/.exec(title)?.[1] || 0);
  let state = 'unknown', busy = false;
  try {
    const adapter = globalThis.__agyNativeAdapter;
    if (adapter?.active) {
      const active = /^\/c\/([\w~-]+)/.exec(location.pathname)?.[1] || '';
      const running = adapter.runningConversations?.();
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
  const changed = globalThis[key].route !== location.pathname;
  globalThis[key].route = location.pathname;
  return { title, focused, unread, state, busy, changed };
}

const observe = '(' + observePage.toString() + ')()';

export function attach(target, id, report, closed, Socket = WebSocket) {
  const socket = new Socket(target.webSocketDebuggerUrl);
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
      const value = message.result?.result?.value;
      if (!value || typeof value.title !== 'string') { report({ kind: 'gone', id }); return; }
      report({ kind: 'status', id, title: value.title.slice(0,511), focused: value.focused === true,
        state: ['idle','running','waiting','unread','error'].includes(value.state) ? value.state : 'unknown',
        changed: value.changed === true, busy: value.busy === true, unread: Number.isInteger(value.unread) ? Math.min(999999, Math.max(0,value.unread)) : 0 });
    }
  });
  socket.addEventListener('error', finish);
  socket.addEventListener('close', finish);
  return {
    id, finish, endpoint: target.webSocketDebuggerUrl,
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
