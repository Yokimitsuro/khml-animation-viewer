// Settings kept between launches (renamed labels, movement speed, where the APK is).
// The app injects the saved ones and writes changes to a file: the page's port, and with it
// its localStorage, is different on every launch.
import { send } from './host.js';

const RELOAD_KEY = 'khml_state';   // the injected settings are stale after a page reload

function read() {
  try {
    const current = sessionStorage.getItem(RELOAD_KEY);
    if (current) return JSON.parse(current);
  } catch {}
  return { ...window.__KHML_STATE__ };
}

const state = read();

export function get(key, fallback) { return key in state ? state[key] : fallback; }

export function set(key, value) {
  state[key] = value;
  try { sessionStorage.setItem(RELOAD_KEY, JSON.stringify(state)); } catch {}
  send('state', { state });
}
