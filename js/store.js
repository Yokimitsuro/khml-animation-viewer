// Persistent settings (unlock state, renamed labels, movement speed).
// Desktop app: the host injects the saved state and writes changes to a file, because
// the page's port - and therefore its localStorage - is different on every launch.
// Plain browser (serve.py): falls back to localStorage.
const KEY = 'khml_state';
const native = window.__KHML_STATE__ !== undefined && !!window.ipc;

function read() {
  try {
    // sessionStorage survives a page reload, where the injected state would be stale
    const saved = (native ? sessionStorage : localStorage).getItem(KEY);
    if (saved) return JSON.parse(saved);
  } catch {}
  return native ? { ...window.__KHML_STATE__ } : {};
}

const state = read();

export function get(key, fallback) { return key in state ? state[key] : fallback; }

export function set(key, value) {
  state[key] = value;
  const json = JSON.stringify(state);
  try { (native ? sessionStorage : localStorage).setItem(KEY, json); } catch {}
  if (native) window.ipc.postMessage(json);
}
