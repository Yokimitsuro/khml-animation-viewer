// 3D animation viewer: owns the three.js scene, model loading, playback and export.
// UI (lists, buttons, info panel) lives in main.js and drives this via its methods.
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { GLTFExporter } from 'three/addons/exporters/GLTFExporter.js';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';

const MOVE_KEYS = new Set(['w', 'a', 's', 'd', 'arrowup', 'arrowdown', 'arrowleft', 'arrowright']);
const MAX_DRIFT = 0.4;   // how far "in place" lets the body stray (a character is 1.7 tall)

function download(blob, name) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = name; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}

// Bones that actually deform the mesh. Helpers such as a root left at the origin would
// drag the "where is the body" average away from what is visible.
function skinnedBones(mesh) {
  const { skinIndex, skinWeight } = mesh.geometry.attributes, used = new Set();
  const index = new THREE.Vector4(), weight = new THREE.Vector4();   // also reads interleaved data
  for (let v = 0; v < skinIndex.count; v++) {
    index.fromBufferAttribute(skinIndex, v);
    weight.fromBufferAttribute(skinWeight, v);
    for (const k of ['x', 'y', 'z', 'w']) if (weight[k] > 0) used.add(index[k]);
  }
  return [...used].map(i => mesh.skeleton.bones[i]).filter(Boolean);
}

function disposeTree(root) {
  root.traverse(o => {
    if (!o.isMesh) return;
    o.geometry.dispose();
    if (o.skeleton) o.skeleton.dispose();
    for (const m of [].concat(o.material)) {
      for (const v of Object.values(m)) if (v && v.isTexture) v.dispose();
      m.dispose();
    }
  });
}

export class Viewer {
  constructor(canvas) {
    this.canvas = canvas;
    this.clips = [];
    this.current = null;
    this.model = null;
    this.mixer = null;
    this.action = null;
    this.inPlace = true;
    this.loop = true;
    this.moveSpeed = 1;       // multiplier for WASD / arrow movement
    this.curGlbUrl = null;
    this._loadId = 0;         // only the newest load may touch the scene
    this._framed = false;     // the camera is framed once; after that it is the user's
    this._bones = [];
    this._rest = new THREE.Vector3();
    this._path = null;        // smoothed body path of the current clip (for "in place")
    this.keys = new Set();
    this._mv = { fwd: new THREE.Vector3(), right: new THREE.Vector3(), move: new THREE.Vector3() };
    // callbacks (set by the UI)
    this.onProgress = null;   // (frac01)
    this.onReady = null;      // (clips)
    this.onTime = null;       // (t01)
    this._initGL();
  }

  _initGL() {
    const r = new THREE.WebGLRenderer({ canvas: this.canvas, antialias: true, powerPreference: 'high-performance' });
    r.setPixelRatio(Math.min(devicePixelRatio, 2));
    this.renderer = r;
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x070b14);
    this.camera = new THREE.PerspectiveCamera(42, 1, 0.01, 1000);
    this.camera.position.set(2.4, 1.6, 3.4);
    this.controls = new OrbitControls(this.camera, this.canvas);
    this.controls.target.set(0, 1, 0);
    this.controls.enableDamping = true;
    this.scene.add(new THREE.HemisphereLight(0xcfe3ff, 0x1a1e28, 2.3));
    const key = new THREE.DirectionalLight(0xfff0d8, 2.2); key.position.set(3, 6, 4); this.scene.add(key);
    const rim = new THREE.DirectionalLight(0x7fb8ff, 1.2); rim.position.set(-4, 3, -3); this.scene.add(rim);
    this.scene.add(new THREE.GridHelper(20, 20, 0x3a4a66, 0x18233a));
    this.pivot = new THREE.Group();   // holds the model; "in place" shifts this, never the model
    this.scene.add(this.pivot);
    this.clock = new THREE.Clock();
    addEventListener('resize', () => this.resize());   // fires on maximize / restore / drag-resize
    this.resize();
    // WASD / arrow keys to move the camera (ignored while typing in a field)
    addEventListener('keydown', e => {
      if (e.ctrlKey || e.altKey || e.metaKey) return;
      const t = document.activeElement;
      if (t && t.matches('input[type=text], input[type=search], textarea, select')) return;
      const k = e.key.toLowerCase();
      if (k === 'r') { this.resetView(); e.preventDefault(); return; }
      if (MOVE_KEYS.has(k)) { this.keys.add(k); e.preventDefault(); }
    });
    addEventListener('keyup', e => this.keys.delete(e.key.toLowerCase()));
    addEventListener('blur', () => this.keys.clear());
    r.setAnimationLoop(() => this._tick());
  }

  gpuName() {
    try {
      const gl = this.renderer.getContext();
      const dbg = gl.getExtension('WEBGL_debug_renderer_info');
      const g = dbg ? gl.getParameter(dbg.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER);
      return String(g).replace(/^ANGLE \(/, '').replace(/\s*\(0x.*$/, '').replace(/\s*Direct3D.*$/, '').slice(0, 46);
    } catch { return '—'; }
  }

  resize() {
    const w = this.canvas.clientWidth, h = this.canvas.clientHeight;
    if (w === 0 || h === 0) return;   // minimized / hidden: keep last size
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
  }

  resetView() {
    this.camera.position.set(1.8, 1.3, 2.7);
    this.controls.target.set(0, 0.9, 0);
    this.controls.update();
  }

  _moveCamera(dt) {
    if (!this.keys.size) return;
    const k = this.keys, m = this._mv;
    m.fwd.subVectors(this.controls.target, this.camera.position); m.fwd.y = 0;
    if (m.fwd.lengthSq() < 1e-6) return;
    m.fwd.normalize();
    m.right.crossVectors(m.fwd, this.camera.up).normalize();
    m.move.set(0, 0, 0);
    if (k.has('w') || k.has('arrowup')) m.move.add(m.fwd);
    if (k.has('s') || k.has('arrowdown')) m.move.sub(m.fwd);
    if (k.has('d') || k.has('arrowright')) m.move.add(m.right);
    if (k.has('a') || k.has('arrowleft')) m.move.sub(m.right);
    if (m.move.lengthSq() === 0) return;
    const dist = this.camera.position.distanceTo(this.controls.target);
    m.move.normalize().multiplyScalar(Math.max(1.2, dist * 0.9) * this.moveSpeed * dt);
    this.camera.position.add(m.move);
    this.controls.target.add(m.move);
  }

  // Resolves to the clip list, or null if a newer load replaced this one meanwhile.
  loadCharacter(glbUrl) {
    const id = ++this._loadId;
    this.curGlbUrl = glbUrl;
    this._clearModel();
    return new Promise((resolve, reject) => {
      new GLTFLoader().load(glbUrl, gltf => {
        if (id !== this._loadId) { disposeTree(gltf.scene); resolve(null); return; }
        this._addModel(gltf);
        if (this.onReady) this.onReady(this.clips);
        resolve(this.clips);
      }, xhr => {
        if (id === this._loadId && this.onProgress && xhr.total) this.onProgress(xhr.loaded / xhr.total);
      }, err => { if (id === this._loadId) reject(err); else resolve(null); });
    });
  }

  _clearModel() {
    if (this.mixer) this.mixer.stopAllAction();
    if (this.model) { this.pivot.remove(this.model); disposeTree(this.model); }
    this.model = this.mixer = this.action = this.current = this._path = null;
    this.clips = []; this._bones = [];
    this.pivot.position.set(0, 0, 0);
  }

  _addModel(gltf) {
    const model = this.model = gltf.scene;
    this.pivot.add(model);
    const bones = new Set();
    model.traverse(o => {
      if (o.isMesh) o.frustumCulled = false;   // animated meshes move outside their rest bounds
      if (o.isSkinnedMesh) skinnedBones(o).forEach(b => bones.add(b));
    });
    this._bones = [...bones];

    // normalise by the longest side, so long flat objects (Keyblades) fit as well as people
    const box = new THREE.Box3(), size = new THREE.Vector3(), mid = new THREE.Vector3();
    this.pivot.updateMatrixWorld(true);
    box.setFromObject(model).getSize(size);
    const longest = Math.max(size.x, size.y, size.z) || 1;
    model.scale.setScalar(1.7 / longest);
    this.pivot.updateMatrixWorld(true);
    box.setFromObject(model).getCenter(mid);
    // characters stand on the floor; flat objects float at eye level
    this._floats = size.y < longest * 0.5;
    const floorY = this._floats ? mid.y - 0.85 : box.min.y;
    model.position.sub(new THREE.Vector3(mid.x, floorY, mid.z));
    this.pivot.updateMatrixWorld(true);
    this._bodyCenter(this._rest);

    if (!this._framed) { this.resetView(); this._framed = true; }
    this.mixer = new THREE.AnimationMixer(model);
    this.clips = gltf.animations.slice().sort((a, b) => a.name.localeCompare(b.name));
  }

  // average position of all bones: a skeleton-independent "where is the body"
  _bodyCenter(out) {
    out.set(0, 0, 0);
    for (const b of this._bones) { const e = b.matrixWorld.elements; out.x += e[12]; out.y += e[13]; out.z += e[14]; }
    return this._bones.length ? out.divideScalar(this._bones.length) : out;
  }

  // Sample where the clip carries the body, then cancel a smoothed version of that path: the
  // body stays centred and loops seamlessly, while small sways inside the gesture survive.
  // Fast lunges outrun the smoothing, so the remaining drift is capped.
  _measurePath(clip) {
    this._path = null;
    this.pivot.position.set(0, 0, 0);
    if (!this._bones.length) return;
    const n = clip.duration > 0 ? Math.min(240, Math.ceil(clip.duration * 30) + 1) : 1;
    const step = n > 1 ? clip.duration / (n - 1) : 1, raw = [];
    for (let i = 0; i < n; i++) {
      this.action.time = i * step;
      this.mixer.update(0);
      this.pivot.updateMatrixWorld(true);
      raw.push(this._bodyCenter(new THREE.Vector3()));
    }
    const half = Math.max(1, Math.round(0.3 / step)), rest = this._rest;
    const meanY = raw.reduce((s, p) => s + p.y, 0) / n;
    // height is part of a character's gesture (jump, crouch) unless authored far off the floor
    const dy = Math.abs(meanY - rest.y) > 1 ? rest.y - meanY : 0;
    const pts = raw.map((p, i) => {
      const win = raw.slice(Math.max(0, i - half), i + half + 1);
      const mean = win.reduce((s, q) => s.add(q), new THREE.Vector3()).divideScalar(win.length);
      const sway = p.clone().sub(mean);
      if (!this._floats) sway.y = 0;
      sway.clampLength(0, MAX_DRIFT);
      const shift = rest.clone().sub(p).add(sway);
      if (!this._floats) shift.y = dy;
      return shift;
    });
    this._path = { step, pts };
  }

  _applyInPlace() {
    if (!this.inPlace || !this._path || !this.action) { this.pivot.position.set(0, 0, 0); return; }
    const { pts, step } = this._path;
    const f = Math.min(this.action.time / step, pts.length - 1), i = Math.floor(f);
    this.pivot.position.lerpVectors(pts[i], pts[Math.min(i + 1, pts.length - 1)], f - i);
  }

  defaultClipIndex() {
    let i = this.clips.findIndex(c => /_0010\b/.test(c.name));
    if (i >= 0) return i;
    i = this.clips.findIndex(c => !/^A_bt/i.test(c.name));   // avoid cutscene clips as default
    return i >= 0 ? i : 0;
  }

  selectClip(i) {
    this.current = i;
    const clip = this.clips[i];
    if (this.action) this.action.stop();
    this.action = this.mixer.clipAction(clip);
    this._applyLoop();
    this.action.reset().play();
    this._measurePath(clip);
    this.action.reset().play();
    this.action.paused = false;
    this.mixer.timeScale = this._speed ?? 1;
    return clip;
  }

  _applyLoop() {
    // single-pose clips have no length to repeat (three.js would compute a NaN time)
    const repeat = this.loop && this.action.getClip().duration > 0;
    this.action.loop = repeat ? THREE.LoopRepeat : THREE.LoopOnce;
    this.action.clampWhenFinished = !repeat;
  }

  togglePlay() { if (this.action) { this.action.paused = !this.action.paused; return !this.action.paused; } return false; }
  setLoop(on) {
    this.loop = on;
    if (this.action) { this._applyLoop(); this.action.reset().play(); this.action.paused = false; }
  }
  setSpeed(v) { this._speed = v; if (this.mixer) this.mixer.timeScale = v; }
  setInPlace(on) { this.inPlace = on; }
  seek(t01) {
    if (!this.action) return;
    this.action.paused = true;
    const clip = this.action.getClip();
    this.action.time = t01 * clip.duration;
    this.mixer.update(0);
  }

  exportCurrent() {
    if (!this.model || this.current == null) return;
    const clip = this.clips[this.current];
    const s = this.model.scale.clone(), p = this.model.position.clone();
    this.model.scale.set(1, 1, 1); this.model.position.set(0, 0, 0);
    new GLTFExporter().parse(this.model, res => {
      this.model.scale.copy(s); this.model.position.copy(p);
      download(new Blob([res], { type: 'model/gltf-binary' }), clip.name + '.glb');
    }, err => { this.model.scale.copy(s); this.model.position.copy(p); alert('Export failed'); console.error(err); },
      { binary: true, animations: [clip], onlyVisible: false });
  }
  async exportAll() {
    if (!this.curGlbUrl) return;
    const b = await (await fetch(this.curGlbUrl)).blob();
    download(b, this.curGlbUrl.split('/').pop());
  }

  _tick() {
    const dt = this.clock.getDelta();
    if (this.mixer) this.mixer.update(dt);
    this._applyInPlace();
    this._moveCamera(dt);
    if (this.action && this.onTime) {
      const clip = this.action.getClip();
      if (clip.duration > 0) this.onTime((this.action.time % clip.duration) / clip.duration);
    }
    this.controls.update();
    this.renderer.render(this.scene, this.camera);
  }
}
