// First-run screen: APK + AES key -> models. The key stays in memory only; the app hands it
// to the extractor, which proves it right or wrong by opening the game files with it.
import { on, send } from './host.js';
import * as store from './store.js';

const $ = id => document.getElementById(id);
const fileName = path => path.split(/[\\/]/).pop();

let apk = store.get('apk', '');
let game = store.get('game', '');
let running = false, closable = false;

/** Opens the screen. `onReady` runs once models are available. */
export function openSetup(onReady, { canClose = false } = {}) {
  closable = canClose;
  $('setup').classList.remove('hidden');
  $('setupClose').hidden = running || !closable;
  showStatus('');
  refresh();

  $('pickApk').onclick = () => send('pickApk');
  $('pickGame').onclick = () => send('pickGame');
  $('clearGame').onclick = () => { game = ''; refresh(); };
  $('setupClose').onclick = close;
  $('aesInput').oninput = refresh;
  $('aesInput').onkeydown = e => { if (e.key === 'Enter' && !$('extract').disabled) extract(); };
  $('extract').onclick = extract;
  $('cancel').onclick = () => send('cancel');

  on('apk', m => { if (m.path) { apk = m.path; showStatus(''); refresh(); $('aesInput').focus(); } });
  on('game', m => { if (m.path) { game = m.path; showStatus(''); refresh(); } });
  on('extract', ({ data }) => {
    if (data.step) showProgress(data);
    if (data.error) { setRunning(false); showStatus(data.error, 'err'); }
    if (data.finished) {
      setRunning(false);
      $('aesInput').value = '';
      store.set('complete', data.complete);
      close();
      onReady();
    }
  });
}

function close() { $('setup').classList.add('hidden'); }

function refresh() {
  $('pickApk').textContent = apk ? `✓ ${fileName(apk)}` : '1 · Select APK…';
  $('pickApk').title = apk;
  $('keyStep').hidden = !apk;
  $('gamePath').textContent = game || 'found automatically next to the APK';
  $('clearGame').hidden = !game;
  $('extract').disabled = !apk || !$('aesInput').value.trim();
}

function extract() {
  store.set('apk', apk);
  store.set('game', game);
  setRunning(true);
  showProgress({ step: 'Starting', done: 0, total: 0 });
  send('extract', { apk, game, key: $('aesInput').value });
}

function setRunning(on) {
  running = on;
  $('setupForm').hidden = running;
  $('setupProgress').hidden = !running;
  $('setupClose').hidden = running || !closable;
}

function showProgress({ step, done, total }) {
  $('progressText').textContent = total ? `${step}  ${done} / ${total}` : `${step}…`;
  if (total) $('progressBar').value = done / total; else $('progressBar').removeAttribute('value');
}

function showStatus(text, kind = '') {
  $('setupStatus').className = `status ${kind}`;
  $('setupStatus').textContent = text;
}
