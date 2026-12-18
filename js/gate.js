// Ownership gate: the data stays locked until the user supplies BOTH the Kingdom
// Hearts Missing Link APK and the correct game AES key. Everything is checked
// locally — nothing is uploaded, and the key itself is never stored in this code
// (only a one-way SHA-256 hash of it, used to validate what the user types).

import * as store from './store.js';

const ZIP_MAGIC = [0x50, 0x4b, 0x03, 0x04];            // "PK\x03\x04"
const MARKERS = ['cbtKHMissingLink', 'KHMissingLink'];  // package markers (UTF-8 in the apk)
const AES_KEY_HASH = '221a92274aa09b5b2e8bb06ce539391f0ede640871f6ba127d6c1e49f48e7df6';

function bytesIndexOf(hay, needle) {
  outer: for (let i = 0; i + needle.length <= hay.length; i++) {
    for (let j = 0; j < needle.length; j++) if (hay[i + j] !== needle[j]) continue outer;
    return i;
  }
  return -1;
}

async function hasZipMagic(file) {
  const head = new Uint8Array(await file.slice(0, 4).arrayBuffer());
  return ZIP_MAGIC.every((b, i) => head[i] === b);
}

async function hasMarker(file, onProgress) {
  const enc = new TextEncoder();
  const needles = MARKERS.map(m => enc.encode(m));
  const overlap = Math.max(...needles.map(n => n.length));
  const CHUNK = 8 * 1024 * 1024;
  let tail = new Uint8Array(0);
  for (let off = 0; off < file.size; off += CHUNK) {
    const part = new Uint8Array(await file.slice(off, Math.min(off + CHUNK, file.size)).arrayBuffer());
    const hay = new Uint8Array(tail.length + part.length);
    hay.set(tail, 0); hay.set(part, tail.length);
    for (const n of needles) if (bytesIndexOf(hay, n) >= 0) return true;
    tail = part.subarray(Math.max(0, part.length - overlap));
    if (onProgress) onProgress(Math.min(1, (off + CHUNK) / file.size));
  }
  return false;
}

export async function verifyApk(file, onProgress) {
  if (!file) return { ok: false, reason: 'No file selected.' };
  if (!/\.(apk|xapk)$/i.test(file.name)) return { ok: false, reason: 'Pick an .apk (or .xapk) file.' };
  if (!(await hasZipMagic(file))) return { ok: false, reason: 'That file is not a valid APK.' };
  if (!(await hasMarker(file, onProgress))) return { ok: false, reason: 'This APK is not Kingdom Hearts: Missing Link.' };
  return { ok: true };
}

export async function verifyAesKey(input) {
  const norm = String(input || '').trim().replace(/\s+/g, '').replace(/^0x/i, '').toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(norm)) return { ok: false, reason: 'The AES key must be 64 hex characters (AES-256).' };
  const buf = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(norm));
  const hex = [...new Uint8Array(buf)].map(b => b.toString(16).padStart(2, '0')).join('');
  return hex === AES_KEY_HASH ? { ok: true } : { ok: false, reason: 'Incorrect AES key.' };
}

// Only the fact that both checks passed is saved - never the key itself.
export function alreadyUnlocked() { return store.get('unlocked', false) === true; }
function remember() { store.set('unlocked', true); }

// Render the gate and resolve onUnlock() once the APK AND the AES key check out.
export function mountGate(onUnlock) {
  const gate = document.getElementById('gate');
  if (alreadyUnlocked()) { gate.classList.add('hidden'); onUnlock(); return; }

  const apkInput = document.getElementById('apkInput');
  const pickBtn = document.getElementById('pickApk');
  const keyStep = document.getElementById('keyStep');
  const aesInput = document.getElementById('aesInput');
  const unlockBtn = document.getElementById('unlockBtn');
  const status = document.getElementById('gateStatus');

  pickBtn.onclick = () => apkInput.click();

  apkInput.onchange = async () => {
    const file = apkInput.files && apkInput.files[0];
    if (!file) return;
    status.className = 'status'; status.textContent = 'Verifying ' + file.name + '…';
    pickBtn.disabled = true;
    const res = await verifyApk(file, p => { status.textContent = 'Verifying… ' + Math.round(p * 100) + '%'; });
    pickBtn.disabled = false;
    if (res.ok) {
      pickBtn.textContent = '✓ APK verified';
      keyStep.hidden = false;
      status.className = 'status ok'; status.textContent = 'APK verified. Now enter the game AES key.';
      aesInput.focus();
    } else {
      status.className = 'status err'; status.textContent = '✗ ' + res.reason;
      apkInput.value = '';
    }
  };

  async function tryKey() {
    status.className = 'status'; status.textContent = 'Checking key…';
    const res = await verifyAesKey(aesInput.value);
    if (res.ok) {
      status.className = 'status ok'; status.textContent = '✓ Unlocked.';
      remember();
      setTimeout(() => { gate.classList.add('hidden'); onUnlock(); }, 300);
    } else {
      status.className = 'status err'; status.textContent = '✗ ' + res.reason;
    }
  }
  unlockBtn.onclick = tryKey;
  aesInput.addEventListener('keydown', e => { if (e.key === 'Enter') tryKey(); });
}
