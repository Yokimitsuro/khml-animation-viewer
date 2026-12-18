// Link to the desktop app that hosts this page.

const listeners = {};

// called by the app
window.__khmlReceive = message => listeners[message.event]?.(message);

export function on(event, listener) { listeners[event] = listener; }
export function send(cmd, data = {}) { window.ipc.postMessage(JSON.stringify({ cmd, ...data })); }
