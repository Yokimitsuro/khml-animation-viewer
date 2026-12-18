// App orchestration: extract models if needed -> load data -> build UI -> drive the Viewer.
import { Viewer } from './viewer.js';
import { loadData, clipInfo, CATEGORY_LABELS, CATEGORY_ORDER } from './data.js';
import { openSetup } from './setup.js';
import * as store from './store.js';

const $ = s => document.querySelector(s);
export let viewer;
let db = {}, manifest = [];

// user-renamed labels, persisted across launches
const labels = store.get('labels', {});
function saveLabels() { store.set('labels', labels); }
function isCustom(name) { return Object.prototype.hasOwnProperty.call(labels, name); }
function displayGesture(name) { return isCustom(name) ? labels[name] : clipInfo(db, name).gesture; }

start();

async function start() {
  try {
    ({ db, manifest } = await loadData());
  } catch {
    openSetup(start);   // nothing extracted yet
    return;
  }
  $('#app').classList.add('ready');
  $('#source').textContent = store.get('complete', true) ? `${manifest.length} models`
    : `Only the ${manifest.length} models inside the APK; the rest are in the game's downloaded data`;
  viewer = new Viewer($('#c'));
  viewer.resize();
  $('#gpu').textContent = 'GPU: ' + viewer.gpuName();

  buildCharSelect();
  wireControls();
  viewer.onProgress = f => { $('#scrim').textContent = 'Loading… ' + Math.round(f * 100) + '%'; };
  viewer.onReady = clips => {
    $('#scrim').style.display = 'none';
    renderList();
    if (clips.length) { selectClip(viewer.defaultClipIndex()); }
    else {
      $('#info .t').textContent = '—';
      $('#info .g').textContent = 'Static model';
      $('#info .d').textContent = 'No animations for this model';
    }
  };
  viewer.onTime = t01 => { $('#seek').value = Math.round(t01 * 1000); };

  loadCharacter(manifest[0].glb);
}

function buildCharSelect() {
  const sel = $('#char');
  CATEGORY_ORDER.forEach(cat => {
    const items = manifest.filter(m => m.cat === cat);
    if (!items.length) return;
    const g = document.createElement('optgroup');
    g.label = CATEGORY_LABELS[cat] || cat;
    items.forEach(m => { const o = document.createElement('option'); o.value = m.glb; o.textContent = `${m.name}  (${m.n ? m.n : 'static'})`; g.appendChild(o); });
    sel.appendChild(g);
  });
  // hand the keyboard back to WASD after picking (a focused <select> would swallow it)
  sel.onchange = () => { sel.blur(); loadCharacter(sel.value); };
}

function loadCharacter(glb) {
  $('#scrim').style.display = 'flex';
  $('#scrim').textContent = 'Loading mesh + animations…';
  $('#list').innerHTML = ''; $('#count').textContent = ''; $('#renameReset').hidden = true;
  viewer.loadCharacter(glb).catch(e => { $('#scrim').textContent = 'Failed to load glb'; console.error(e); });
}

function info(name) { return clipInfo(db, name); }

function renderList() {
  const q = $('#q').value.toLowerCase(), onlyNamed = $('#onlynamed').checked;
  const L = $('#list'); L.innerHTML = ''; let shown = 0;
  viewer.clips.forEach((c, i) => {
    const r = info(c.name);
    if (onlyNamed && r.source !== 'name' && !isCustom(c.name)) return;
    if (q && !(c.name.toLowerCase().includes(q) || (displayGesture(c.name) || '').toLowerCase().includes(q))) return;
    shown++;
    const custom = isCustom(c.name);
    const g = displayGesture(c.name);
    const inf = !custom && r.source && r.source.indexOf('inferred') >= 0;
    const div = document.createElement('div');
    div.className = 'row' + (viewer.current === i ? ' sel' : '');
    div.dataset.i = i;
    div.innerHTML = `<span class="nm"></span>
      <span class="meta"><span class="gesture ${inf || r.source === 'none' && !custom ? 'src-inf' : ''} ${custom ? 'custom-label' : ''}"></span>
      <span class="badge b-${r.type}">${r.type}</span></span>`;
    div.querySelector('.nm').textContent = c.name;
    div.querySelector('.gesture').textContent = (custom ? '✎ ' : '') + (g || '') + (inf ? ' ·?' : '');
    div.onclick = () => selectClip(i);
    L.appendChild(div);
  });
  $('#count').textContent = `${shown} / ${viewer.clips.length} animations`;
}

function selectClip(i) {
  const clip = viewer.selectClip(i);
  setPlayBtn(true);
  const r = info(clip.name);
  const custom = isCustom(clip.name);
  const g = displayGesture(clip.name);
  $('#info .t').textContent = clip.name;
  $('#info .g').textContent = g || '';
  const inf = !custom && r.source && r.source.indexOf('inferred') >= 0;
  $('#info .d').textContent = `${r.type} · ${clip.duration.toFixed(2)}s · ${Math.round(clip.duration * 30)} frames (30fps)`
    + (custom ? '  ·  renamed' : inf ? '  ·  gesture inferred from ID — confirm it here'
      : r.source === 'name' ? '  ·  named in the game files' : r.source === 'cutscene' ? '  ·  cutscene' : '  ·  no name in the game files');
  $('#renameReset').hidden = !custom;
  [...$('#list').children].forEach(el => el.classList.toggle('sel', +el.dataset.i === i));
  const sel = $('#list').querySelector('.sel'); if (sel) sel.scrollIntoView({ block: 'nearest' });
}

function setPlayBtn(playing) {
  const b = $('#play'); b.classList.toggle('on', playing); b.textContent = playing ? '⏸ Pause' : '▶ Play';
}

function wireControls() {
  // a reload starts clean with the new models; it only happens if an extraction succeeds
  $('#changeSource').onclick = () => openSetup(() => location.reload(), { canClose: true });
  $('#play').onclick = () => setPlayBtn(viewer.togglePlay());
  $('#loop').onclick = () => { const on = !$('#loop').classList.contains('on'); $('#loop').classList.toggle('on', on); viewer.setLoop(on); setPlayBtn(true); };
  $('#inplace').onclick = () => { const on = !$('#inplace').classList.contains('on'); $('#inplace').classList.toggle('on', on); viewer.setInPlace(on); };
  $('#spd').oninput = e => { const v = e.target.value / 100; $('#spdv').textContent = v.toFixed(1) + '×'; viewer.setSpeed(v); };
  const setMove = v => { viewer.moveSpeed = v; $('#movev').textContent = v.toFixed(1) + '×'; };
  $('#move').value = store.get('moveSpeed', 1) * 10;
  setMove($('#move').value / 10);
  $('#move').oninput = e => setMove(e.target.value / 10);
  $('#move').onchange = e => store.set('moveSpeed', e.target.value / 10);
  $('#help').open = store.get('helpOpen', true);
  $('#help').ontoggle = e => store.set('helpOpen', e.target.open);
  // sliders keep focus after a drag; release it so the arrow keys move the camera again
  document.querySelectorAll('input[type=range]').forEach(r => r.addEventListener('change', () => r.blur()));
  $('#seek').oninput = e => { viewer.seek(e.target.value / 1000); setPlayBtn(false); };
  $('#q').oninput = renderList;
  $('#onlynamed').onchange = renderList;
  $('#expone').onclick = () => viewer.exportCurrent();
  $('#expall').onclick = () => viewer.exportAll();
  const ri = $('#renameInput');
  $('#rename').onclick = () => {
    if (viewer.current == null) return;
    ri.hidden = false; ri.value = displayGesture(viewer.clips[viewer.current].name);
    ri.focus(); ri.select();
  };
  ri.onkeydown = e => {
    if (e.key === 'Enter') { commitRename(ri.value); ri.hidden = true; }
    else if (e.key === 'Escape') { ri.hidden = true; }
  };
  ri.onblur = () => { ri.hidden = true; };
  $('#renameReset').onclick = () => {
    if (viewer.current == null) return;
    delete labels[viewer.clips[viewer.current].name]; saveLabels();
    renderList(); selectClip(viewer.current);
  };
}

function commitRename(val) {
  if (viewer.current == null) return;
  const name = viewer.clips[viewer.current].name;
  const t = (val || '').trim();
  if (t) labels[name] = t; else delete labels[name];
  saveLabels();
  renderList(); selectClip(viewer.current);
}
