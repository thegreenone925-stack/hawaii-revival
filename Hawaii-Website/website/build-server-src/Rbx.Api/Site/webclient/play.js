import * as THREE from '/webclient/play-assets/three.module.js';

const B = window.__PLAY__ || {};
const placeId = Number(B.placeId) || 1;
const $ = (id) => document.getElementById(id);

const win = {
  title: B.title || 'Experience',
  creator: B.creator || 'Rikorl',
};

document.title = `${win.title} · Playing on Rikorl`;
$('hudTitle').textContent = win.title;
$('hudCreator').textContent = `by ${win.creator}`;
$('loadingTitle').textContent = `Loading ${win.title}…`;
$('leaveLink').href = `/games/${placeId}`;
if ($('menuLeave')) $('menuLeave').href = `/games/${placeId}`;
$('winLeave').href = `/games/${placeId}`;
$('errorBack').href = `/games/${placeId}`;

// ---------------------------------------------------------------------------
// Renderer / scene
// ---------------------------------------------------------------------------
const canvas = $('game');
let renderer;
try {
  renderer = new THREE.WebGLRenderer({ canvas, antialias: true, powerPreference: 'high-performance' });
} catch (err) {
  $('loading').hidden = true;
  $('errorOverlay').hidden = false;
  throw err;
}
renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
renderer.setSize(window.innerWidth, window.innerHeight, false);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFShadowMap;
// Filmic tone mapping keeps sunlit surfaces and the sky from clipping harshly, closer to Roblox's HDR pipeline.
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.12;

// Lighting environments: each place gets its own sky, sun and fog mood (day / golden hour / night arena).
const LIGHT_PRESETS = {
  1: { top: 0x3f8fe8, horizon: 0xcfeaff, sun: 0xfff4e0, sunI: 2.2, hemiSky: 0xdcecff, hemiGround: 0x4a5a70, hemiI: 1.2, fill: 0x9fc8ff, fillI: 0.5, fogNear: 46, fogFar: 150 },
  2: { top: 0x2b3c86, horizon: 0xffb27c, sun: 0xffb066, sunI: 2.7, hemiSky: 0xffd9c2, hemiGround: 0x3a2c4a, hemiI: 1.05, fill: 0x8f7bff, fillI: 0.55, fogNear: 36, fogFar: 130 },
  3: { top: 0x081226, horizon: 0x25406e, sun: 0xa9c7ff, sunI: 1.6, hemiSky: 0x8fb4ff, hemiGround: 0x141b2e, hemiI: 1.0, fill: 0x4a7dff, fillI: 0.7, fogNear: 34, fogFar: 120 },
};
const LP = LIGHT_PRESETS[placeId] || LIGHT_PRESETS[1];

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(70, window.innerWidth / Math.max(1, window.innerHeight), 0.1, 340);
scene.background = new THREE.Color(LP.horizon);
scene.fog = new THREE.Fog(LP.horizon, LP.fogNear, LP.fogFar);

// Gradient sky dome with a sun glow (replaces the flat clear colour).
const sky = new THREE.Mesh(
  new THREE.SphereGeometry(260, 32, 16),
  new THREE.ShaderMaterial({
    side: THREE.BackSide, depthWrite: false, fog: false, toneMapped: false,
    uniforms: {
      top: { value: new THREE.Color(LP.top) }, bottom: { value: new THREE.Color(LP.horizon) },
      sunDir: { value: new THREE.Vector3(14, 26, 12).normalize() }, sunColor: { value: new THREE.Color(LP.sun) },
      sunPower: { value: placeId === 3 ? 0.5 : 1.0 },
    },
    vertexShader: 'varying vec3 vDir; void main(){ vDir = normalize(position); gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
    fragmentShader: 'varying vec3 vDir; uniform vec3 top; uniform vec3 bottom; uniform vec3 sunDir; uniform vec3 sunColor; uniform float sunPower; void main(){ float h = clamp(vDir.y * 1.12, 0.0, 1.0); vec3 col = mix(bottom, top, pow(h, 0.72)); float s = max(dot(normalize(vDir), normalize(sunDir)), 0.0); col += sunColor * sunPower * (pow(s, 140.0) * 0.95 + pow(s, 9.0) * 0.16); gl_FragColor = vec4(col, 1.0); }',
  })
);
sky.frustumCulled = false;
scene.add(sky);

// Image-based lighting: a tiny procedural sky scene baked with PMREM gives PBR materials reflections and ambient response.
{
  const pmrem = new THREE.PMREMGenerator(renderer);
  const envScene = new THREE.Scene();
  envScene.add(new THREE.Mesh(new THREE.SphereGeometry(12, 24, 12), new THREE.MeshBasicMaterial({ color: LP.top, side: THREE.BackSide })));
  const envHorizon = new THREE.Mesh(new THREE.CylinderGeometry(11.5, 11.5, 3.2, 24, 1, true), new THREE.MeshBasicMaterial({ color: LP.horizon, side: THREE.BackSide }));
  envScene.add(envHorizon);
  const envGround = new THREE.Mesh(new THREE.CircleGeometry(11.5, 24), new THREE.MeshBasicMaterial({ color: 0x5f7a52 }));
  envGround.rotation.x = -Math.PI / 2; envGround.position.y = -2.2; envScene.add(envGround);
  const envSun = new THREE.Mesh(new THREE.SphereGeometry(1.4, 12, 12), new THREE.MeshBasicMaterial({ color: LP.sun }));
  envSun.position.set(4.5, 6.5, 3.5); envScene.add(envSun);
  scene.environment = pmrem.fromScene(envScene, 0.035).texture;
  pmrem.dispose();
}

const hemi = new THREE.HemisphereLight(LP.hemiSky, LP.hemiGround, LP.hemiI);
scene.add(hemi);
scene.add(new THREE.AmbientLight(0xffffff, 0.1));
const sun = new THREE.DirectionalLight(LP.sun, LP.sunI);
sun.position.set(14, 26, 12);
sun.castShadow = true;
sun.shadow.mapSize.set(2048, 2048);
sun.shadow.camera.left = -30;
sun.shadow.camera.right = 30;
sun.shadow.camera.top = 30;
sun.shadow.camera.bottom = -30;
sun.shadow.camera.near = 1;
sun.shadow.camera.far = 90;
sun.shadow.bias = -0.0005;
sun.shadow.normalBias = 0.035;
sun.shadow.radius = 3;
scene.add(sun);
scene.add(sun.target);
// Cool rim/fill light from the opposite side so shaded faces keep their shape (Roblox-style key + fill).
const fillLight = new THREE.DirectionalLight(LP.fill, LP.fillI);
fillLight.position.set(-16, 10, -12);
scene.add(fillLight);

// ---------------------------------------------------------------------------
// World helpers
// ---------------------------------------------------------------------------
const platforms = [];
const coins = [];
const animDecor = [];
let spawn = { x: 0, y: 1, z: 0 };
let finishPlatform = null;
let winOnAllCoins = false;
let voidColor = 0xff5a36;

// Procedural grayscale wood grain (multiplies with the material colour, so any wood tone works).
let _woodTex = null;
function woodTexture() {
  if (_woodTex) return _woodTex;
  const c = document.createElement('canvas');
  c.width = 256; c.height = 256;
  const g = c.getContext('2d');
  g.fillStyle = '#ffffff'; g.fillRect(0, 0, 256, 256);
  let seed = 1337;
  const rnd = () => { seed = (seed * 16807) % 2147483647; return seed / 2147483647; };
  for (let i = 0; i < 70; i++) {
    const y = rnd() * 256, amp = 3 + rnd() * 7, dark = 0.05 + rnd() * 0.12;
    g.strokeStyle = `rgba(0,0,0,${dark.toFixed(3)})`;
    g.lineWidth = 0.6 + rnd() * 2.4;
    g.beginPath();
    for (let x = 0; x <= 256; x += 8) {
      const yy = y + Math.sin((x / 256) * Math.PI * 2 + i) * amp + Math.sin(x * 0.09 + i * 2.1) * 1.4;
      if (x === 0) g.moveTo(x, yy); else g.lineTo(x, yy);
    }
    g.stroke();
  }
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.anisotropy = renderer.capabilities.getMaxAnisotropy ? renderer.capabilities.getMaxAnisotropy() : 1;
  _woodTex = t;
  return t;
}

// Roblox-style material presets for MeshStandardMaterial (PBR, lit by scene.environment + sun + fill).
const MATERIAL_PRESETS = {
  plastic: { roughness: 0.86, metalness: 0.02 },
  smooth: { roughness: 0.3, metalness: 0.0 },
  metal: { roughness: 0.28, metalness: 0.92 },
  wood: { roughness: 0.8, metalness: 0.0 },
  neon: { roughness: 0.4, metalness: 0.0, emissiveBoost: 1 },
  glass: { roughness: 0.06, metalness: 0.0, transparent: true, opacity: 0.4 },
};

const matCache = new Map();
function matFor(hex, opts = {}) {
  const style = opts.style || 'plastic';
  const preset = MATERIAL_PRESETS[style] || MATERIAL_PRESETS.plastic;
  const key = `${hex}|${style}|${opts.roughness ?? ''}|${opts.metalness ?? ''}|${opts.emissive ?? ''}|${opts.opacity ?? ''}`;
  if (!matCache.has(key)) {
    const mat = new THREE.MeshStandardMaterial({
      color: hex,
      roughness: opts.roughness ?? preset.roughness,
      metalness: opts.metalness ?? preset.metalness,
      emissive: opts.emissive ?? (style === 'neon' ? hex : 0x000000),
      emissiveIntensity: opts.emissiveIntensity ?? (preset.emissiveBoost ? 0.85 : 0),
      transparent: preset.transparent || opts.transparent || false,
      opacity: opts.opacity ?? preset.opacity ?? 1,
    });
    if (style === 'wood') {
      const map = woodTexture().clone();
      map.repeat.set(opts.woodScale ?? 2, opts.woodScale ?? 2);
      map.needsUpdate = true;
      mat.map = map;
    }
    mat.envMapIntensity = style === 'metal' || style === 'glass' || style === 'smooth' ? 1.25 : 0.9;
    matCache.set(key, mat);
  }
  return matCache.get(key);
}

let _studsTex = null;
function studsTexture() {
  if (_studsTex) return _studsTex;
  const c = document.createElement('canvas');
  c.width = 64; c.height = 64;
  const g = c.getContext('2d');
  g.clearRect(0, 0, 64, 64);
  // Raised classic Roblox stud: shaded base ring, lit top rim.
  g.beginPath(); g.arc(32, 33, 17, 0, Math.PI * 2); g.fillStyle = 'rgba(0,0,0,0.20)'; g.fill();
  g.beginPath(); g.arc(32, 31, 16, 0, Math.PI * 2); g.fillStyle = 'rgba(255,255,255,0.20)'; g.fill();
  g.beginPath(); g.arc(32, 32, 12, 0, Math.PI * 2); g.fillStyle = 'rgba(255,255,255,0.13)'; g.fill();
  g.lineWidth = 2.5; g.strokeStyle = 'rgba(0,0,0,0.22)'; g.beginPath(); g.arc(32, 32, 16.5, 0, Math.PI * 2); g.stroke();
  const t = new THREE.CanvasTexture(c);
  t.colorSpace = THREE.SRGBColorSpace;
  t.anisotropy = renderer.capabilities.getMaxAnisotropy ? renderer.capabilities.getMaxAnisotropy() : 1;
  _studsTex = t;
  return t;
}

function platformMesh(w, h, d, color) {
  const base = new THREE.Color(color);
  const top = base.clone().offsetHSL(0, 0, 0.09);
  const side = base.clone().offsetHSL(0, 0, -0.05);
  const bottom = base.clone().offsetHSL(0, 0, -0.22);
  const mats = [side, side, top, bottom, side, side].map((c) => new THREE.MeshStandardMaterial({ color: c, roughness: 0.86, metalness: 0.02 }));
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mats);
  mesh.castShadow = true;
  mesh.receiveShadow = true;
  // Classic studded top surface: one stud per Roblox stud (0.4 world units), like a Roblox brick.
  if (w >= 0.8 && d >= 0.8 && h >= 0.3) {
    const tex = studsTexture().clone();
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
    // Exact 1-stud (0.4 unit) grid in both axes keeps studs perfectly round instead of stretched.
    tex.repeat.set(Math.max(1, w / 0.4), Math.max(1, d / 0.4));
    tex.needsUpdate = true;
    const overlay = new THREE.Mesh(
      new THREE.PlaneGeometry(w - 0.02, d - 0.02),
      new THREE.MeshBasicMaterial({ map: tex, transparent: true, opacity: 0.6, depthWrite: false })
    );
    overlay.rotation.x = -Math.PI / 2;
    overlay.position.y = h / 2 + 0.004;
    overlay.renderOrder = 1;
    mesh.add(overlay);
  }
  return mesh;
}

function addPlatform(x, top, z, w, d, color, extra = {}) {
  const h = extra.h ?? 1;
  const mesh = platformMesh(w, h, d, color);
  mesh.position.set(x, top - h / 2, z);
  scene.add(mesh);
  const p = {
    x, z, top, bottom: top - h, w, d, h, mesh,
    baseX: x, baseZ: z, baseTop: top,
    move: extra.move || null,
    checkpoint: !!extra.checkpoint,
    finish: !!extra.finish,
    dx: 0, dy: 0, dz: 0,
  };
  platforms.push(p);
  return p;
}

const coinGeo = new THREE.CylinderGeometry(0.42, 0.42, 0.12, 28);
const coinInnerGeo = new THREE.CylinderGeometry(0.27, 0.27, 0.15, 28);
const coinMat = new THREE.MeshStandardMaterial({ color: 0xffd166, roughness: 0.32, metalness: 0.55, emissive: 0x6b4200, emissiveIntensity: 0.45 });
const coinInnerMat = new THREE.MeshStandardMaterial({ color: 0xffefb0, roughness: 0.4, metalness: 0.5, emissive: 0x6b4200, emissiveIntensity: 0.25 });

function addCoin(x, y, z) {
  const group = new THREE.Group();
  group.position.set(x, y, z);
  const rim = new THREE.Mesh(coinGeo, coinMat);
  rim.rotation.x = Math.PI / 2;
  rim.castShadow = true;
  const inner = new THREE.Mesh(coinInnerGeo, coinInnerMat);
  inner.rotation.x = Math.PI / 2;
  group.add(rim, inner);
  scene.add(group);
  const c = { group, x, y, z, phase: Math.random() * Math.PI * 2, taken: false, idx: coins.length };
  coins.push(c);
  return c;
}

function addBox(x, y, z, w, h, d, color, opts = {}) {
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), matFor(color, opts));
  mesh.position.set(x, y, z);
  mesh.castShadow = opts.castShadow !== false;
  mesh.receiveShadow = opts.receiveShadow !== false;
  scene.add(mesh);
  if (opts.rotate) mesh.rotation.y = opts.rotate;
  return mesh;
}

function addCylinder(x, y, z, rt, rb, h, color, opts = {}) {
  const mesh = new THREE.Mesh(new THREE.CylinderGeometry(rt, rb, h, opts.segments || 14), matFor(color, opts));
  mesh.position.set(x, y, z);
  mesh.castShadow = true;
  mesh.receiveShadow = true;
  scene.add(mesh);
  return mesh;
}

function addSphere(x, y, z, r, color, opts = {}) {
  const mesh = new THREE.Mesh(new THREE.SphereGeometry(r, 16, 12), matFor(color, opts));
  mesh.position.set(x, y, z);
  mesh.castShadow = opts.castShadow !== false;
  mesh.receiveShadow = false;
  scene.add(mesh);
  return mesh;
}

function addFinishDecor(p) {
  // Checkered flag + spinning golden ring to mark the goal.
  const poleX = p.x - p.w / 2 + 1.1;
  const poleZ = p.z + p.d / 2 - 1.1;
  addCylinder(poleX, p.top + 2.1, poleZ, 0.09, 0.09, 4.2, 0xf1f5ff, { roughness: 0.4, metalness: 0.3 });
  const flag = addBox(poleX + 0.75, p.top + 3.35, poleZ, 1.4, 0.85, 0.08, 0xff4757, { roughness: 0.6 });
  animDecor.push({ type: 'flag', mesh: flag, baseX: flag.position.x, baseZ: flag.position.z });
  const ring = new THREE.Mesh(new THREE.TorusGeometry(2.1, 0.14, 12, 48), matFor(0xffd166, { roughness: 0.3, metalness: 0.6, emissive: 0x7a5200, emissiveIntensity: 0.5 }));
  ring.position.set(p.x, p.top + 0.25, p.z);
  ring.rotation.x = Math.PI / 2;
  ring.castShadow = true;
  scene.add(ring);
  animDecor.push({ type: 'ring', mesh: ring });
  const beam = new THREE.Mesh(
    new THREE.CylinderGeometry(1.3, 1.9, 9, 24, 1, true),
    new THREE.MeshBasicMaterial({ color: 0xffe08a, transparent: true, opacity: 0.14, side: THREE.DoubleSide, depthWrite: false })
  );
  beam.position.set(p.x, p.top + 4.6, p.z);
  scene.add(beam);
}

function addClouds() {
  const cloudMat = new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: 0.82, fog: false });
  const spots = [
    [-18, 20, -24], [16, 23, -42], [-24, 18, -58], [22, 21, -8], [0, 26, -78],
    [-32, 24, -10], [30, 19, -70], [-10, 22, 18], [12, 25, 24], [-40, 21, 32],
  ];
  for (const [x, y, z] of spots) {
    const g = new THREE.Group();
    const parts = [[0, 0, 0, 3.2, 1.5, 2.0], [2.4, -0.2, 0.2, 2.1, 1.15, 1.5], [-2.3, -0.15, -0.2, 1.9, 1.05, 1.4], [0.6, 0.7, 0, 1.6, 1.0, 1.3]];
    for (const [px, py, pz, sx, sy, sz] of parts) {
      const m = new THREE.Mesh(new THREE.SphereGeometry(1, 12, 8), cloudMat);
      m.scale.set(sx, sy, sz);
      m.position.set(px, py, pz);
      g.add(m);
    }
    g.position.set(x, y, z);
    scene.add(g);
    animDecor.push({ type: 'cloud', mesh: g, speed: 0.12 + Math.random() * 0.12, startX: x });
  }
}

function addVoidPlane(color, y) {
  const plane = new THREE.Mesh(
    new THREE.PlaneGeometry(400, 400),
    new THREE.MeshBasicMaterial({ color, fog: true })
  );
  plane.rotation.x = -Math.PI / 2;
  plane.position.y = y;
  scene.add(plane);
  // a few lighter blobs to make the lava / water feel alive
  const blobMat = new THREE.MeshBasicMaterial({ color: new THREE.Color(color).offsetHSL(0, 0, 0.1), transparent: true, opacity: 0.45 });
  for (let i = 0; i < 12; i++) {
    const blob = new THREE.Mesh(new THREE.CircleGeometry(2 + Math.random() * 4, 18), blobMat);
    blob.rotation.x = -Math.PI / 2;
    blob.position.set((Math.random() - 0.5) * 95, y + 0.03, -10 - Math.random() * 80);
    scene.add(blob);
    animDecor.push({ type: 'blob', mesh: blob, x0: blob.position.x, z0: blob.position.z, phase: Math.random() * 6 });
  }
}

// ---------------------------------------------------------------------------
// Levels
// ---------------------------------------------------------------------------
function buildObby(theme, variant) {
  scene.background = new THREE.Color(theme.sky);
  scene.fog.color = new THREE.Color(theme.fog);
  voidColor = theme.voidColor;

  addPlatform(0, 1, 0, 10, 10, theme.start, { checkpoint: true, h: 1.1 });
  addCoin(0, 2.4, 1.5);
  addCoin(0, 2.4, -2.5);

  if (variant === 3) {
    addPlatform(0, 1.2, -8.5, 4.2, 4.2, theme.a);
    addPlatform(-2.7, 2.2, -14.5, 4, 4, theme.b);
    addPlatform(0, 3.2, -20.5, 4.4, 4.4, theme.c);
    addPlatform(0, 4.0, -26.5, 5, 3.2, theme.d, { move: { axis: 'x', range: 3.1, speed: 0.85, phase: 0.4 } });
    addPlatform(2.5, 5.0, -32.5, 4, 4, theme.a);
    addPlatform(0, 6.0, -38.5, 4.4, 4.4, theme.e, { checkpoint: true });
    addPlatform(0, 6.9, -44.5, 5, 3.2, theme.d, { move: { axis: 'x', range: 2.7, speed: 1.0, phase: 2.1 } });
    addPlatform(-2.1, 7.9, -50.5, 4, 4, theme.c);
    addPlatform(0.6, 8.7, -56.5, 3.8, 3.8, theme.b);
    const fin = addPlatform(0, 9.4, -63.5, 8.5, 8.5, theme.goal, { finish: true, h: 1.2 });
    finishPlatform = fin;
    addCoin(0, 2.6, -8.5);
    addCoin(-2.7, 3.6, -14.5);
    addCoin(0, 4.6, -20.5);
    addCoin(0, 5.4, -26.5);
    addCoin(2.5, 6.4, -32.5);
    addCoin(0, 7.4, -38.5);
    addCoin(0, 8.3, -44.5);
    addCoin(-2.1, 9.3, -50.5);
    addCoin(0, 11.2, -63.5);
    addFinishDecor(fin);
  } else {
    addPlatform(0, 1, -8, 4.4, 4.4, theme.a);
    addPlatform(2.6, 2.1, -14, 4, 4, theme.b);
    addPlatform(-1.2, 3.2, -20, 4, 4, theme.c);
    addPlatform(0, 4.1, -26, 5, 3.2, theme.d, { move: { axis: 'x', range: 2.8, speed: 0.75, phase: 0 } });
    addPlatform(-2.4, 5.2, -32, 4, 4, theme.a);
    addPlatform(1.6, 6.2, -38, 4.4, 4.4, theme.e, { checkpoint: true });
    addPlatform(0, 7.1, -44, 5, 3.2, theme.d, { move: { axis: 'x', range: 2.5, speed: 0.9, phase: 1.2 } });
    addPlatform(-1.8, 8.1, -50, 4, 4, theme.c);
    addPlatform(0.8, 8.8, -56, 3.8, 3.8, theme.b);
    const fin = addPlatform(0, 9.4, -63, 8.5, 8.5, theme.goal, { finish: true, h: 1.2 });
    finishPlatform = fin;
    addCoin(0, 2.4, -8);
    addCoin(2.6, 3.5, -14);
    addCoin(-1.2, 4.6, -20);
    addCoin(0, 5.5, -26);
    addCoin(-2.4, 6.6, -32);
    addCoin(1.6, 7.6, -38);
    addCoin(0, 8.5, -44);
    addCoin(-1.8, 9.5, -50);
    addCoin(0, 11.2, -63);
    addFinishDecor(fin);
  }

  addVoidPlane(theme.voidColor, -9.5);
  addClouds();

  // Decorative floating pillars in the distance
  for (let i = 0; i < 10; i++) {
    const side = i % 2 === 0 ? -1 : 1;
    const x = side * (12 + (i % 3) * 5);
    const z = -8 - i * 7;
    const h = 6 + (i % 4) * 3;
    addBox(x, h / 2 - 6, z, 3.2, h, 3.2, theme.side, { roughness: 0.95, castShadow: false });
  }
}

function buildHangout() {
  scene.background = new THREE.Color(0x7cc7ff);
  scene.fog.color = new THREE.Color(0xa6dcff);
  addPlatform(0, 1, 0, 28, 28, 0x67c35a, { checkpoint: true, h: 1.2 });
  // paved plaza tiles
  addPlatform(0, 1.03, -2, 12, 12, 0xf0d9ad, { h: 0.08 });
  addPlatform(0, 1.5, -9.5, 10, 6, 0xe17055, { h: 0.65 });
  // stepping blocks for a couple of rooftop coins
  addPlatform(-8, 1.9, -1, 3.2, 3.2, 0x4aa8ff, { h: 0.9 });
  addPlatform(8, 1.9, -1, 3.2, 3.2, 0x4aa8ff, { h: 0.9 });
  addPlatform(-5.5, 1.4, 8, 3, 3, 0xffd166, { h: 0.45 });
  addPlatform(5.5, 1.4, 8, 3, 3, 0xffd166, { h: 0.45 });

  addCoin(0, 2.3, 6);
  addCoin(-6, 2.3, 4.5);
  addCoin(6, 2.3, 4.5);
  addCoin(-8, 3.05, -1);
  addCoin(8, 3.05, -1);
  addCoin(0, 3.5, -9.5);
  addCoin(-5.2, 2.3, -11);
  addCoin(5.2, 2.3, -11);
  winOnAllCoins = true;

  addVoidPlane(0x2e86de, -6);
  addClouds();

  // Trees around the plaza
  const treeSpots = [[-11.5, -10.5], [11.5, -10.5], [-11.5, 10.5], [11.5, 10.5], [-12, 0], [12, 0], [0, 12]];
  for (const [x, z] of treeSpots) {
    addCylinder(x, 2.6, z, 0.42, 0.55, 3.2, 0x8b5a2b, { roughness: 0.95 });
    addSphere(x, 5.2, z, 1.9, 0x3f9d4a, { roughness: 0.9 });
    addSphere(x - 0.9, 4.5, z + 0.4, 1.25, 0x4cb85a, { roughness: 0.9 });
    addSphere(x + 0.9, 4.6, z - 0.3, 1.3, 0x338a40, { roughness: 0.9 });
    addSphere(x + 0.2, 6.2, z + 0.1, 1.1, 0x56c268, { roughness: 0.9 });
  }
  // Benches and lamp posts
  for (const x of [-6.5, 6.5]) {
    addBox(x, 1.35, 2.5, 3.2, 0.35, 0.9, 0x9c6b3c, { roughness: 0.9 });
    addBox(x, 1.9, 2.9, 3.2, 0.9, 0.22, 0x9c6b3c, { roughness: 0.9 });
    addBox(x - 1.3, 1.2, 2.5, 0.22, 0.7, 0.8, 0x5c4630);
    addBox(x + 1.3, 1.2, 2.5, 0.22, 0.7, 0.8, 0x5c4630);
  }
  for (const [x, z] of [[-3.8, 9.5], [3.8, 9.5], [-11, -4], [11, -4]]) {
    addCylinder(x, 2.9, z, 0.09, 0.12, 3.8, 0x2f3640, { roughness: 0.5, metalness: 0.4 });
    addSphere(x, 4.9, z, 0.34, 0xffe08a, { emissive: 0xffb347, emissiveIntensity: 0.9, roughness: 0.3 });
  }
  // Stage arch / photo backdrop
  addBox(-4.2, 3.2, -12.1, 0.55, 3.6, 0.55, 0xffd166);
  addBox(4.2, 3.2, -12.1, 0.55, 3.6, 0.55, 0xffd166);
  addBox(0, 5.05, -12.1, 9.0, 0.55, 0.6, 0xffd166);
  addBox(0, 4.3, -12.05, 7.4, 0.7, 0.16, 0xff6b81, { roughness: 0.6 });

  // Fountain-ish decoration in the plaza side
  addCylinder(-8.5, 1.5, 8.2, 1.4, 1.6, 0.8, 0xdfe6e9, { roughness: 0.6 });
  addCylinder(-8.5, 2.3, 8.2, 0.35, 0.5, 1.4, 0xc8d6e5, { roughness: 0.6 });
  addSphere(-8.5, 3.15, 8.2, 0.45, 0x74c0fc, { roughness: 0.25, metalness: 0.2 });
}

function buildWorld() {
  if (placeId === 2) {
    buildHangout();
  } else if (placeId === 3) {
    buildObby({
      sky: 0x3b2a6d, fog: 0x5a4090, voidColor: 0xd63031,
      start: 0x00b894, a: 0x6c5ce7, b: 0xfd79a8, c: 0x00cec9, d: 0xfdcb6e, e: 0xa29bfe, goal: 0xffeaa7, side: 0x4b3a86,
    }, 3);
  } else {
    buildObby({
      sky: 0x7ec8ff, fog: 0x9ed8ff, voidColor: 0xff5a36,
      start: 0x4caf50, a: 0x4aa8ff, b: 0xff9f43, c: 0xe056fd, d: 0xffd166, e: 0x5fe0a0, goal: 0xffd166, side: 0x54708f,
    }, 1);
  }
  spawn = { x: 0, y: 1.0, z: 0.0 };
}

buildWorld();

// ---------------------------------------------------------------------------
// Avatar
// ---------------------------------------------------------------------------
function drawFace(canvas, bg) {
  const g = canvas.getContext('2d');
  g.fillStyle = bg;
  g.fillRect(0, 0, 128, 128);
  g.fillStyle = '#1b1410';
  g.beginPath(); g.ellipse(43, 52, 7, 11, 0, 0, Math.PI * 2); g.fill();
  g.beginPath(); g.ellipse(85, 52, 7, 11, 0, 0, Math.PI * 2); g.fill();
  g.strokeStyle = '#1b1410'; g.lineWidth = 6; g.lineCap = 'round';
  g.beginPath(); g.moveTo(38, 80); g.quadraticCurveTo(64, 108, 90, 80); g.stroke();
}

function makeFaceTexture() {
  const c = document.createElement('canvas');
  c.width = 128; c.height = 128;
  drawFace(c, '#f5cd30');
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.userData = { canvas: c };
  return tex;
}

// Recolor the local R6 avatar to the account's Roblox body colours (head + arms share the skin material).
function recolorAvatar(headHex, torsoHex, legsHex) {
  avatar.mats.skin.color.setHex(headHex);
  avatar.mats.shirt.color.setHex(torsoHex);
  avatar.mats.pants.color.setHex(legsHex);
  const fc = avatar.mats.face.map && avatar.mats.face.map.userData && avatar.mats.face.map.userData.canvas;
  if (fc) {
    drawFace(fc, '#' + headHex.toString(16).padStart(6, '0'));
    avatar.mats.face.map.needsUpdate = true;
  }
}

function makeAvatar(opts = {}) {
  const group = new THREE.Group();
  const skin = new THREE.MeshStandardMaterial({ color: 0xf5cd30, roughness: 0.78 });
  const shirt = new THREE.MeshStandardMaterial({ color: opts.shirt ?? 0x0d69ac, roughness: 0.8 });
  const pants = new THREE.MeshStandardMaterial({ color: opts.pants ?? 0xa4bd47, roughness: 0.85 });
  const hair = new THREE.MeshStandardMaterial({ color: 0x4b2e1b, roughness: 0.9 });
  const face = new THREE.MeshStandardMaterial({ map: makeFaceTexture(), roughness: 0.78 });

  const box = (w, h, d, mat, x, y, z, parent) => {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), mat);
    m.position.set(x, y, z);
    m.castShadow = true;
    m.receiveShadow = true;
    parent.add(m);
    return m;
  };

  const torso = box(1.25, 1.25, 0.62, shirt, 0, 1.875, 0, group);
  // legs (pivot at hip so they can swing)
  const leftLeg = new THREE.Group(); leftLeg.position.set(-0.31, 1.25, 0); group.add(leftLeg);
  box(0.56, 1.25, 0.6, pants, 0, -0.625, 0, leftLeg);
  const rightLeg = new THREE.Group(); rightLeg.position.set(0.31, 1.25, 0); group.add(rightLeg);
  box(0.56, 1.25, 0.6, pants, 0, -0.625, 0, rightLeg);
  // R6 "noob" arms: bare yellow arms like classic Roblox characters
  const leftArm = new THREE.Group(); leftArm.position.set(-0.89, 2.42, 0); group.add(leftArm);
  box(0.48, 1.44, 0.56, skin, 0, -0.72, 0, leftArm);
  const rightArm = new THREE.Group(); rightArm.position.set(0.89, 2.42, 0); group.add(rightArm);
  box(0.48, 1.44, 0.56, skin, 0, -0.72, 0, rightArm);
  // head
  const headMats = [skin, skin, skin, skin, skin, face];
  const head = new THREE.Mesh(new THREE.BoxGeometry(0.82, 0.82, 0.82), headMats);
  head.position.set(0, 2.92, 0);
  head.castShadow = true; head.receiveShadow = true;
  group.add(head);
  // hair cap + back
  box(0.88, 0.22, 0.88, hair, 0, 3.33, 0, group);
  box(0.88, 0.5, 0.16, hair, 0, 3.02, 0.39, group);
  box(0.16, 0.42, 0.86, hair, -0.4, 3.04, 0.04, group);
  box(0.16, 0.42, 0.86, hair, 0.4, 3.04, 0.04, group);

  group.scale.setScalar(0.6);
  scene.add(group);
  return { group, torso, head, leftArm, rightArm, leftLeg, rightLeg, mats: { skin, shirt, pants, hair, face } };
}

// Floating name tag shown above other players' heads, like a Roblox overhead name.
function makeNameTag(name) {
  const c = document.createElement('canvas');
  c.width = 320; c.height = 80;
  const g = c.getContext('2d');
  g.font = '700 46px "Builder Sans", Arial, sans-serif';
  g.textAlign = 'center'; g.textBaseline = 'middle';
  const text = String(name || 'Player').slice(0, 20);
  const w = Math.min(308, Math.max(120, g.measureText(text).width + 44));
  g.fillStyle = 'rgba(10,15,28,0.76)';
  g.beginPath();
  if (g.roundRect) g.roundRect((320 - w) / 2, 10, w, 60, 16); else g.rect((320 - w) / 2, 10, w, 60);
  g.fill();
  g.fillStyle = '#ffffff';
  g.fillText(text, 160, 41);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: tex, transparent: true, depthWrite: false }));
  sprite.scale.set(3.0, 0.75, 1);
  sprite.position.set(0, 3.95, 0);
  return sprite;
}

// R15 rig: 15 body parts (LowerTorso, UpperTorso, Head, UpperArm/LowerArm/Hand x2, UpperLeg/LowerLeg/Foot x2)
// with Roblox R15 proportions and avatar scales (BodyHeightScale, BodyWidthScale, BodyDepthScale, HeadScale).
function makeR15Avatar(opts = {}) {
  const K = 0.6667; // Roblox studs -> avatar-group local units (group scale 0.6; 1 local unit = 1.5 studs)
  const S = { height: 1, width: 1, depth: 1, head: 1 };
  const group = new THREE.Group();
  const rig = new THREE.Group();
  group.add(rig);
  const skin = new THREE.MeshStandardMaterial({ color: 0xf5cd30, roughness: 0.78 });
  const shirt = new THREE.MeshStandardMaterial({ color: opts.shirt ?? 0x0d69ac, roughness: 0.8 });
  const pants = new THREE.MeshStandardMaterial({ color: opts.pants ?? 0xa4bd47, roughness: 0.85 });
  const hairMat = new THREE.MeshStandardMaterial({ color: 0x4b2e1b, roughness: 0.9 });
  const face = new THREE.MeshStandardMaterial({ map: makeFaceTexture(), roughness: 0.78 });
  const BASE = { torsoW: 1.6, torsoD: 1.0, limbW: 0.65, limbD: 0.8, low: 0.72, up: 1.28, arm: [0.78, 0.78, 0.5], leg: [0.78, 0.78, 0.5], head: 1.15 };
  const avatar = { group, rig, mats: { skin, shirt, pants, hair: hairMat, face }, scales: S };

  const addBox = (w, h, d, mat, x, y, z, parent) => {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w * K, h * K, d * K), mat);
    m.position.set(x * K, y * K, z * K);
    m.castShadow = true; m.receiveShadow = true;
    parent.add(m);
    return m;
  };

  avatar.rebuild = () => {
    while (rig.children.length) rig.remove(rig.children[0]);
    const W = S.width, Dp = S.depth, H = S.height, Hd = S.head;
    const leg = BASE.leg.map((v) => v * H), arm = BASE.arm.map((v) => v * H);
    const legW = BASE.limbW * W, legD = BASE.limbD * Dp, armW = BASE.limbW * W, armD = BASE.limbD * Dp;
    const tW = BASE.torsoW * W, tD = BASE.torsoD * Dp, lowH = BASE.low * H, upH = BASE.up * H;
    const headS = BASE.head * Hd;
    const legTotal = leg[0] + leg[1] + leg[2];
    const upperBase = legTotal + lowH;
    const shoulderY = upperBase + upH - 0.14 * H;
    const headBase = upperBase + upH;
    // Torso: LowerTorso + UpperTorso
    avatar.lowerTorso = addBox(tW, lowH, tD, shirt, 0, legTotal + lowH / 2, 0, rig);
    avatar.torso = addBox(tW * 0.97, upH, tD, shirt, 0, upperBase + upH / 2, 0, rig);
    // Head (face on -Z, the direction the character faces)
    const headGeo = new THREE.BoxGeometry(headS * K, headS * K, headS * K);
    const head = new THREE.Mesh(headGeo, [skin, skin, skin, skin, skin, face]);
    head.position.set(0, (headBase + headS / 2) * K, 0);
    head.castShadow = true; head.receiveShadow = true;
    rig.add(head);
    avatar.head = head;
    // Hair cap (hidden once a real avatar appearance with its own hair is applied)
    const hair = new THREE.Group();
    addBox(headS * 1.06, 0.22 * H, headS * 1.06, hairMat, 0, headBase + headS * 0.94, 0, hair);
    addBox(headS * 1.06, 0.46 * H, 0.14 * H, hairMat, 0, headBase + headS * 0.66, headS * 0.47, hair);
    addBox(0.14 * H, 0.4 * H, headS * 1.02, hairMat, -headS * 0.48, headBase + headS * 0.68, 0, hair);
    addBox(0.14 * H, 0.4 * H, headS * 1.02, hairMat, headS * 0.48, headBase + headS * 0.68, 0, hair);
    rig.add(hair);
    avatar.hairGroup = hair;
    hair.visible = opts.hair !== false;
    // Arms: shoulder -> elbow(lower arm + hand)
    const buildArm = (side) => {
      const shoulder = new THREE.Group();
      shoulder.position.set(side * (tW / 2 + armW / 2) * K, shoulderY * K, 0);
      addBox(armW, arm[0], armD, shirt, 0, -arm[0] / 2, 0, shoulder);
      const elbow = new THREE.Group();
      elbow.position.set(0, -arm[0] * K, 0);
      addBox(armW, arm[1], armD, shirt, 0, -arm[1] / 2, 0, elbow);
      addBox(armW * 0.94, arm[2], armD * 0.94, skin, 0, -arm[1] - arm[2] / 2, 0, elbow);
      shoulder.add(elbow);
      rig.add(shoulder);
      return { shoulder, elbow };
    };
    const la = buildArm(-1), ra = buildArm(1);
    avatar.leftArm = la.shoulder; avatar.leftForearm = la.elbow;
    avatar.rightArm = ra.shoulder; avatar.rightForearm = ra.elbow;
    // Legs: hip -> knee(lower leg + foot)
    const buildLeg = (side) => {
      const hip = new THREE.Group();
      hip.position.set(side * (tW / 2 - legW / 2) * K, legTotal * K, 0);
      addBox(legW, leg[0], legD, pants, 0, -leg[0] / 2, 0, hip);
      const knee = new THREE.Group();
      knee.position.set(0, -leg[0] * K, 0);
      addBox(legW, leg[1], legD, pants, 0, -leg[1] / 2, 0, knee);
      addBox(legW, leg[2], legD * 1.04, pants, 0, -leg[1] - leg[2] / 2, 0, knee);
      hip.add(knee);
      rig.add(hip);
      return { hip, knee };
    };
    const ll = buildLeg(-1), rl = buildLeg(1);
    avatar.leftLeg = ll.hip; avatar.leftShin = ll.knee;
    avatar.rightLeg = rl.hip; avatar.rightShin = rl.knee;
  };

  // Apply Roblox R15 avatar scales from avatar-fetch (clamped to Roblox's 0.7..1.3 range).
  avatar.applyScales = (sc) => {
    if (!sc) return;
    const cl = (v, fb) => (typeof v === 'number' && Number.isFinite(v) ? Math.min(1.3, Math.max(0.7, v)) : fb);
    S.height = cl(sc.height, 1); S.width = cl(sc.width, 1); S.depth = cl(sc.depth, 1); S.head = cl(sc.head, 1);
    avatar.rebuild();
    if (opts.hair === false && avatar.hairGroup) avatar.hairGroup.visible = false;
  };
  avatar.setHairVisible = (v) => { if (avatar.hairGroup) avatar.hairGroup.visible = v; };

  avatar.rebuild();
  group.scale.setScalar(0.6);
  scene.add(group);
  return avatar;
}

// Custom R6-rig look matching the user's pictured avatar: black shaggy hair, curved black horns with
// glowing blue tips, blue torso with collar + chest tag, grey arm + dark-sleeved arm, grey legs with blue
// waist band and light soles. Classic blocky R6 proportions (torso 2x2x1, limbs 1x2x1 studs, head 1.25x1.2x1.2).
function makePictureAvatar() {
  const K = 0.6667; // studs -> avatar-group local units (group scale 0.6)
  const group = new THREE.Group();
  const M = (c, o = {}) => new THREE.MeshStandardMaterial({ color: c, roughness: o.r ?? 0.8, metalness: o.m ?? 0.02, emissive: o.e ?? 0x000000, emissiveIntensity: o.ei ?? 0 });
  const mats = { skin: M(0xd6d6d6), shirt: M(0x1668a8), pants: M(0x8e8e8e), hair: M(0x15161a, { r: 0.68 }), horn: M(0x1b1d24, { r: 0.42, m: 0.3 }), tip: M(0x39c6ff, { e: 0x2aa8ff, ei: 1.5 }), trim: M(0x2f8fd0), tag: M(0xe8e8e8), dark: M(0x1d1f25), sole: M(0xd8d8d8) };
  const add = (w, h, d, mat, x, y, z, parent, rx = 0, rz = 0) => {
    const m = new THREE.Mesh(new THREE.BoxGeometry(w * K, h * K, d * K), mat);
    m.position.set(x * K, y * K, z * K);
    m.rotation.x = rx; m.rotation.z = rz;
    m.castShadow = true; m.receiveShadow = true;
    parent.add(m); return m;
  };
  const torso = add(2, 2, 1, mats.shirt, 0, 3, 0, group);
  add(2.02, 0.16, 1.02, mats.trim, 0, 3.9, 0, group);        // collar stripe
  add(0.26, 0.22, 0.03, mats.tag, 0.42, 3.25, -0.52, group); // small white chest tag (front = -Z)
  const head = add(1.25, 1.2, 1.2, mats.skin, 0, 4.6, 0, group);
  // black shaggy hair: cap + fringe strands over the face + side locks + back
  add(1.36, 0.34, 1.34, mats.hair, 0, 5.14, 0, group);
  // messy spiky tufts on top / sides of the hair
  for (const [x, z, w, h, rz] of [[-0.42, 0.2, 0.34, 0.42, 0.5], [-0.08, -0.1, 0.36, 0.5, -0.25], [0.26, 0.1, 0.34, 0.46, 0.35], [0.48, -0.25, 0.3, 0.4, 0.8], [-0.3, -0.42, 0.32, 0.36, -0.5]]) add(w, h, 0.34, mats.hair, x, 5.32, z, group, 0, rz);
  add(1.3, 0.3, 0.16, mats.hair, 0, 4.72, -0.63, group);
  for (const [x, w] of [[-0.52, 0.22], [-0.2, 0.26], [0.12, 0.24], [0.45, 0.22]]) add(w, 0.52, 0.16, mats.hair, x, 4.8, -0.64, group);
  add(0.2, 0.98, 1.2, mats.hair, -0.62, 4.5, 0.02, group);
  add(0.2, 0.98, 1.2, mats.hair, 0.62, 4.5, 0.02, group);
  add(1.3, 0.88, 0.2, mats.hair, 0, 4.42, 0.56, group);
  // smooth curved horns: overlapping spheres along a quadratic bezier (thick black base growing out of
  // the hair, curving up/inward, tapering into a glowing blue tip) — reads as one solid horn.
  const hornGeo = new THREE.SphereGeometry(1, 14, 10);
  const addHorn = (side) => {
    const P0 = [side * 0.42, 0.0, 0], P1 = [side * 1.55, 0.15, 0], P2 = [side * 0.92, 1.95, 0];
    const N = 26;
    for (let i = 0; i <= N; i++) {
      const t = i / N, a = (1 - t) * (1 - t), b = 2 * (1 - t) * t, c = t * t;
      const x = a * P0[0] + b * P1[0] + c * P2[0];
      const y = a * P0[1] + b * P1[1] + c * P2[1];
      const r = 0.33 * (1 - t * 0.8) * (i === 0 ? 1.05 : 1);
      const mat = t >= 0.72 ? mats.tip : mats.horn;
      const m = new THREE.Mesh(hornGeo, mat);
      m.position.set(x * K, 5.18 * K + y * K, 0);
      m.scale.set(r * K, r * K, r * K);
      m.castShadow = true;
      group.add(m);
    }
  };
  addHorn(-1); addHorn(1);
  // arms (pivot at shoulders, y = 3.85): viewer-left (+x) has dark sleeve over grey; the other is grey
  const mkArm = (side) => {
    const a = new THREE.Group();
    a.position.set(side * 1.5 * K, 3.85 * K, 0);
    group.add(a);
    if (side > 0) { add(1, 1.0, 1, mats.dark, 0, -0.5, 0, a); add(1, 1.0, 1, mats.skin, 0, -1.5, 0, a); }
    else add(1, 2.0, 1, mats.skin, 0, -1.0, 0, a);
    return a;
  };
  const rightArm = mkArm(-1), leftArm = mkArm(1);
  // legs (pivot at hips, y = 2.0): blue waist band at top, grey leg, light sole
  const mkLeg = (side) => {
    const l = new THREE.Group();
    l.position.set(side * 0.53 * K, 2.0 * K, 0);
    group.add(l);
    add(0.98, 0.34, 1, mats.trim, 0, -0.18, 0, l);     // brighter blue waistband below the shirt
    add(0.98, 1.46, 1, mats.pants, 0, -1.08, 0, l);
    add(0.99, 0.18, 1.01, mats.sole, 0, -1.91, 0, l);
    return l;
  };
  const rightLeg = mkLeg(-1), leftLeg = mkLeg(1);
  group.scale.setScalar(0.6);
  scene.add(group);
  return { group, torso, head, leftArm, rightArm, leftLeg, rightLeg, mats };
}

const avatar = makePictureAvatar();

// Soft contact shadow blob (ambient-occlusion style grounding under characters).
let _blobTex = null;
function makeBlobShadow() {
  if (!_blobTex) {
    const c = document.createElement('canvas');
    c.width = 128; c.height = 128;
    const g = c.getContext('2d');
    const grad = g.createRadialGradient(64, 64, 6, 64, 64, 62);
    grad.addColorStop(0, 'rgba(0,0,0,0.62)');
    grad.addColorStop(0.55, 'rgba(0,0,0,0.34)');
    grad.addColorStop(1, 'rgba(0,0,0,0)');
    g.fillStyle = grad; g.fillRect(0, 0, 128, 128);
    _blobTex = new THREE.CanvasTexture(c);
  }
  const m = new THREE.Mesh(
    new THREE.PlaneGeometry(1.9, 1.9),
    new THREE.MeshBasicMaterial({ map: _blobTex, transparent: true, opacity: 0.5, depthWrite: false })
  );
  m.rotation.x = -Math.PI / 2;
  m.position.y = 0.02;
  m.renderOrder = 2;
  return m;
}
const localBlob = makeBlobShadow();
scene.add(localBlob);
let playerGroundY = spawn.y;

// ---------------------------------------------------------------------------
// Player physics
// ---------------------------------------------------------------------------
// World scale: 1 world unit = 2.5 Roblox studs, so the 2-unit tall avatar is
// 5 studs tall (classic R6 height) and the constants below match Roblox defaults.
const PLAYER_H = 2.0;          // 5 studs
const HALF = 0.42;             // HumanoidRootPart half-width (~1 stud)
const WALK_SPEED = 16 / 2.5;   // 16 studs/s
const JUMP_SPEED = 50 / 2.5;   // 50 studs/s jump power
const GRAVITY = -196.2 / 2.5;  // 196.2 studs/s^2 gravity
const GROUND_ACCEL = 30;
const AIR_ACCEL = 15;
const DEFAULT_DIST = 5.2;      // ~13 studs behind the character
const CAM_TARGET_Y = 1.55;

const player = {
  pos: new THREE.Vector3(spawn.x, spawn.y, spawn.z),
  vel: new THREE.Vector3(),
  onGround: false,
  current: null,
  yaw: 0,
  spawn: { ...spawn },
  walkPhase: 0,
  bob: 0,
};

let yaw = 0;
let pitch = 0.28;
// Smoothed camera angles (input writes yaw/pitch; the camera eases towards them each frame).
let viewYaw = 0;
let viewPitch = 0.28;
let dist = DEFAULT_DIST;
let targetDist = DEFAULT_DIST;
let shiftLock = false;
let jumpHeldSinceGround = false;
const camTarget = new THREE.Vector3(spawn.x, spawn.y + CAM_TARGET_Y, spawn.z);

const keys = {};
const keyMap = {
  KeyW: 'forward', ArrowUp: 'forward',
  KeyS: 'back', ArrowDown: 'back',
  KeyA: 'left', ArrowLeft: 'left',
  KeyD: 'right', ArrowRight: 'right',
};
const stickVec = { x: 0, y: 0 };
let jumpQueued = false;

// ---------------------------------------------------------------------------
// Game state / UI
// ---------------------------------------------------------------------------
let coinsCollected = 0;
let falls = 0;
let elapsed = 0;
let startTime = performance.now();
let won = false;
let finalTime = 0;
let toastTimer = null;

function toast(message) {
  const t = $('toast');
  t.textContent = message;
  t.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.classList.remove('show'), 2300);
}

function formatTime(sec) {
  const safe = Math.max(0, sec);
  const m = Math.floor(safe / 60);
  const s = Math.floor(safe % 60);
  const d = Math.floor((safe % 1) * 10);
  return `${m}:${String(s).padStart(2, '0')}.${d}`;
}

function updateHud() {
  $('hudCoins').textContent = `${coinsCollected}/${coins.length}`;
  $('hudTime').textContent = formatTime(won ? finalTime : elapsed);
  const boardCoins = $('myBoardCoins');
  if (boardCoins) boardCoins.textContent = `${coinsCollected}/${coins.length}`;
}

// Tiny WebAudio synth for jump / coin / checkpoint cues.
let audioCtx = null;
function initAudio() {
  if (audioCtx) return;
  try { audioCtx = new (window.AudioContext || window.webkitAudioContext)(); } catch (e) { audioCtx = null; }
}
function tone(freq, dur, type, vol, delay = 0) {
  if (!audioCtx || audioCtx.state === 'suspended') { try { audioCtx && audioCtx.resume(); } catch (e) {} }
  if (!audioCtx) return;
  try {
    const t0 = audioCtx.currentTime + delay;
    const o = audioCtx.createOscillator();
    const g = audioCtx.createGain();
    o.type = type || 'sine';
    o.frequency.setValueAtTime(freq, t0);
    g.gain.setValueAtTime(vol || 0.04, t0);
    g.gain.exponentialRampToValueAtTime(0.0001, t0 + dur);
    o.connect(g); g.connect(audioCtx.destination);
    o.start(t0); o.stop(t0 + dur + 0.02);
  } catch (e) {}
}
function sfx(name) {
  if (!audioCtx) return;
  if (name === 'jump') tone(320, 0.13, 'square', 0.03);
  else if (name === 'coin') { tone(880, 0.08, 'sine', 0.055); tone(1320, 0.13, 'sine', 0.045, 0.06); }
  else if (name === 'checkpoint') { tone(523, 0.12, 'triangle', 0.045); tone(784, 0.18, 'triangle', 0.045, 0.1); }
  else if (name === 'fall') tone(130, 0.25, 'sawtooth', 0.035);
  else if (name === 'win') [523, 659, 784, 1046].forEach((f, i) => tone(f, 0.26, 'triangle', 0.05, i * 0.12));
}

function respawn(fell) {
  if (fell) {
    falls++;
    sfx('fall');
    toast('You fell! Back to the last checkpoint.');
  }
  player.pos.set(player.spawn.x, player.spawn.y + 0.06, player.spawn.z);
  player.vel.set(0, 0, 0);
  player.onGround = false;
  player.current = null;
  jumpHeldSinceGround = false;
  camTarget.set(player.pos.x, player.pos.y + CAM_TARGET_Y, player.pos.z);
  updateHud();
}

function resetRun() {
  $('winOverlay').hidden = true;
  won = false;
  coinsCollected = 0;
  falls = 0;
  elapsed = 0;
  startTime = performance.now();
  for (const c of coins) { c.taken = false; c.group.visible = true; }
  net.send({ t: 'reset' });
  player.spawn = { ...spawn };
  respawn(false);
  updateHud();
}

function triggerWin() {
  if (won) return;
  won = true;
  finalTime = elapsed;
  $('winKicker').textContent = winOnAllCoins ? 'All coins collected' : (placeId === 3 ? 'Arena cleared' : 'Finish reached');
  $('winTitle').textContent = winOnAllCoins ? 'Plaza Complete!' : (placeId === 3 ? 'Arena Cleared!' : 'Course Complete!');
  $('winSub').textContent = winOnAllCoins
    ? 'You found every coin hidden around the hangout.'
    : 'Awesome run! Try to beat your time or grab every coin along the way.';
  $('winTime').textContent = formatTime(finalTime);
  $('winCoins').textContent = `${coinsCollected}/${coins.length}`;
  $('winFalls').textContent = String(falls);
  $('winOverlay').hidden = false;
  sfx('win');
}

// ---------------------------------------------------------------------------
// Rikorl game server connection (multiplayer room per place)
// ---------------------------------------------------------------------------
const net = {
  ws: null, id: null, connected: false, players: new Map(), sendTimer: 0,
  send(msg) {
    try { if (this.ws && this.ws.readyState === 1) this.ws.send(JSON.stringify(msg)); } catch (e) {}
  },
};
const remoteColors = [
  [0xff5a36, 0x2b2f3a], [0x8a3ffc, 0x1f2937], [0x00b37e, 0x374151], [0xf59e0b, 0x1f2937],
  [0xec4899, 0x312e81], [0x06b6d4, 0x3f3f46], [0x84cc16, 0x4b5563], [0xe11d48, 0x1e293b],
];

function addRemotePlayer(p) {
  if (!p || !p.id || p.id === net.id || net.players.has(p.id)) return;
  const [shirt, pants] = remoteColors[net.players.size % remoteColors.length];
  const av = makeR15Avatar({ shirt, pants });
  av.group.add(makeNameTag(p.name || 'Player'));
  av.group.add(makeBlobShadow());
  av.group.position.set(p.x || 0, p.y || 0, p.z || 0);
  av.group.rotation.y = p.yaw || 0;
  net.players.set(p.id, {
    id: p.id, name: p.name || 'Player', avatar: av,
    x: p.x || 0, y: p.y || 0, z: p.z || 0, yaw: p.yaw || 0,
    tx: p.x || 0, ty: p.y || 0, tz: p.z || 0, tyaw: p.yaw || 0,
    anim: p.anim || 'idle', phase: Math.random() * 6, bob: 0,
  });
  updatePeople();
}

function removeRemotePlayer(id) {
  const r = net.players.get(id);
  if (!r) return;
  scene.remove(r.avatar.group);
  r.avatar.group.traverse((o) => {
    if (o.isSprite) { if (o.material.map) o.material.map.dispose(); o.material.dispose(); }
  });
  net.players.delete(id);
  updatePeople();
}

function updatePeople() {
  const count = net.players.size + 1;
  const chip = $('serverChip');
  if (chip) chip.classList.toggle('offline', !net.connected);
  const cnt = $('peopleCount');
  if (cnt) cnt.textContent = String(count);
  const me = B.displayName || B.userName || 'You';
  const list = $('peopleList');
  if (list) {
    list.innerHTML = '';
    const addRow = (name, coinsText, sub, mine) => {
      const row = document.createElement('div');
      row.className = 'rbx-board-row' + (mine ? ' me' : '');
      const n = document.createElement('span');
      n.textContent = name;
      if (sub) { const s = document.createElement('span'); s.className = 'sub'; s.textContent = sub; n.appendChild(s); }
      const c = document.createElement('span');
      if (mine) c.id = 'myBoardCoins';
      c.textContent = coinsText;
      row.append(n, c);
      list.appendChild(row);
    };
    addRow(me, `${coinsCollected}/${coins.length}`, 'you', true);
    for (const r of net.players.values()) addRow(r.name, '–', '', false);
  }
  const menuList = $('menuPeopleList');
  if (menuList) {
    menuList.innerHTML = '';
    const addMenuRow = (name, muted) => {
      const row = document.createElement('div');
      row.className = 'rbx-menu-row';
      const av = document.createElement('span'); av.className = 'avatar';
      const nm = document.createElement('span'); nm.className = 'grow'; nm.textContent = name;
      const st = document.createElement('span'); st.className = 'muted'; st.textContent = muted;
      row.append(av, nm, st);
      menuList.appendChild(row);
    };
    addMenuRow(me, 'You · in this server');
    for (const r of net.players.values()) addMenuRow(r.name, 'In this server');
    if (!net.connected) addMenuRow('Reconnecting to the Rikorl server…', 'Offline');
  }
}

function updateRemotes(dt, time) {
  for (const r of net.players.values()) {
    const k = dt <= 0 ? 1 : 1 - Math.exp(-dt * 12);
    r.x += (r.tx - r.x) * k;
    r.y += (r.ty - r.y) * k;
    r.z += (r.tz - r.z) * k;
    const dy = Math.atan2(Math.sin(r.tyaw - r.yaw), Math.cos(r.tyaw - r.yaw));
    r.yaw += dy * (1 - Math.exp(-dt * 14));
    const target = { lLeg: 0, rLeg: 0, lArm: 0, rArm: 0 };
    let bob = 0;
    if (r.anim === 'jump') {
      target.lArm = -2.78; target.rArm = -2.78; target.lLeg = 0.32; target.rLeg = -0.26;
    } else if (r.anim === 'walk') {
      r.phase += dt * 9;
      const sw = Math.sin(r.phase) * 0.78;
      target.lLeg = sw; target.rLeg = -sw; target.lArm = -sw * 0.92; target.rArm = sw * 0.92;
      bob = Math.abs(Math.sin(r.phase)) * 0.055;
    } else {
      target.lArm = Math.sin(time * 1.7 + r.phase) * 0.035;
      target.rArm = -target.lArm;
    }
    const ease = Math.min(1, dt * 16);
    const a = r.avatar;
    a.leftLeg.rotation.x += (target.lLeg - a.leftLeg.rotation.x) * ease;
    a.rightLeg.rotation.x += (target.rLeg - a.rightLeg.rotation.x) * ease;
    a.leftArm.rotation.x += (target.lArm - a.leftArm.rotation.x) * ease;
    a.rightArm.rotation.x += (target.rArm - a.rightArm.rotation.x) * ease;
    r.bob += (bob - r.bob) * ease;
    a.group.position.set(r.x, r.y + r.bob, r.z);
    a.group.rotation.y = r.yaw;
  }
}

// Roblox-style chat window: Enter / T / / focuses the input, Esc returns to the game.
const chatEl = $('chat');
const chatForm = $('chatForm');
const chatInput = $('chatInput');
const chatLog = $('chatLog');
const chatUnread = $('chatUnread');
let unread = 0;
function setUnread(n) {
  unread = Math.max(0, n);
  if (chatUnread) { chatUnread.hidden = unread === 0; chatUnread.textContent = String(unread); }
}
function addChatLine(kind, a, b) {
  if (!chatLog) return;
  const row = document.createElement('div');
  row.className = 'chat-line ' + kind;
  if (kind === 'chat') {
    const who = document.createElement('b');
    who.textContent = a + ': ';
    row.appendChild(who);
    row.appendChild(document.createTextNode(b));
  } else {
    row.textContent = a;
  }
  chatLog.appendChild(row);
  while (chatLog.children.length > 7) chatLog.removeChild(chatLog.firstChild);
  setTimeout(() => { row.classList.add('fade'); setTimeout(() => row.remove(), 900); }, 18000);
  if (kind === 'chat' && chatEl && chatEl.classList.contains('collapsed') && document.activeElement !== chatInput) setUnread(unread + 1);
}
function expandChat() {
  if (chatEl) chatEl.classList.remove('collapsed');
  setUnread(0);
}
function openChat() {
  expandChat();
  if (document.pointerLockElement === canvas) document.exitPointerLock();
  closeMenu();
  chatInput.focus();
}
function closeChat() {
  chatInput.blur();
  canvas.focus();
}
if (chatEl) {
  $('chatHead').addEventListener('click', () => { chatEl.classList.toggle('collapsed'); setUnread(0); });
  chatForm.addEventListener('submit', (e) => {
    e.preventDefault();
    const m = chatInput.value.trim();
    if (m) net.send({ t: 'chat', m });
    chatInput.value = '';
    chatInput.focus();
  });
  chatInput.addEventListener('keydown', (e) => {
    if (e.code === 'Escape') { e.preventDefault(); closeChat(); }
    e.stopPropagation();
  });
  chatForm.addEventListener('pointerdown', (e) => e.stopPropagation());
  chatLog.addEventListener('click', () => openChat());
}

// Roblox-style in-experience menu (logo / hamburger buttons or Esc).
const rbxMenu = $('rbxMenu');
function openMenu() {
  if (!rbxMenu) return;
  rbxMenu.hidden = false;
  if (document.pointerLockElement === canvas) document.exitPointerLock();
}
function closeMenu() { if (rbxMenu) rbxMenu.hidden = true; }
function toggleMenu() { if (rbxMenu) { if (rbxMenu.hidden) openMenu(); else closeMenu(); } }
if (rbxMenu) {
  $('rbxLogo').addEventListener('click', openMenu);
  $('rbxMenuBtn').addEventListener('click', openMenu);
  $('menuResume').addEventListener('click', closeMenu);
  $('menuRespawn').addEventListener('click', () => { respawn(false); closeMenu(); });
  rbxMenu.addEventListener('pointerdown', (e) => { if (e.target === rbxMenu) closeMenu(); });
  for (const tab of rbxMenu.querySelectorAll('.rbx-tab')) {
    tab.addEventListener('click', () => {
      for (const t of rbxMenu.querySelectorAll('.rbx-tab')) t.classList.toggle('active', t === tab);
      for (const pane of rbxMenu.querySelectorAll('[data-pane]')) pane.hidden = pane.getAttribute('data-pane') !== tab.getAttribute('data-tab');
    });
  }
}
const rbxChatBtn = $('rbxChatBtn');
if (rbxChatBtn) rbxChatBtn.addEventListener('click', () => {
  if (!chatEl) return;
  chatEl.classList.toggle('collapsed');
  setUnread(0);
  if (!chatEl.classList.contains('collapsed')) chatInput.focus();
});
const peoplePanel = $('peoplePanel');
const rbxPeopleBtn = $('rbxPeopleBtn');
if (rbxPeopleBtn) rbxPeopleBtn.addEventListener('click', () => { if (peoplePanel) peoplePanel.hidden = !peoplePanel.hidden; });
const rbxPeopleClose = $('rbxPeopleClose');
if (rbxPeopleClose) rbxPeopleClose.addEventListener('click', () => { if (peoplePanel) peoplePanel.hidden = true; });

function connectServer() {
  const proto = location.protocol === 'https:' ? 'wss' : 'ws';
  let ws;
  try { ws = new WebSocket(`${proto}://${location.host}/gameserver?placeId=${placeId}`); } catch (e) { net.connected = false; updatePeople(); return; }
  net.ws = ws;
  ws.onopen = () => {
    net.connected = true;
    net.send({ t: 'hello', name: B.displayName || B.userName || 'Player', x: player.pos.x, y: player.pos.y, z: player.pos.z, yaw: player.yaw, anim: 'idle' });
    addChatLine('system', 'Connected to the Rikorl game server');
    updatePeople();
  };
  ws.onmessage = (ev) => {
    let msg;
    try { msg = JSON.parse(ev.data); } catch (e) { return; }
    switch (msg.t) {
      case 'welcome':
        net.id = msg.id;
        for (const p of msg.players || []) addRemotePlayer(p);
        updatePeople();
        break;
      case 'join':
        addRemotePlayer(msg.p);
        if (msg.p && msg.p.id !== net.id) addChatLine('system', `${msg.p.name} joined the game`);
        break;
      case 'leave': {
        const r = net.players.get(msg.id);
        if (r) addChatLine('system', `${r.name} left the game`);
        removeRemotePlayer(msg.id);
        break;
      }
      case 'pos': {
        const r = net.players.get(msg.id);
        if (r) { r.tx = msg.x; r.ty = msg.y; r.tz = msg.z; r.tyaw = msg.yaw; r.anim = msg.anim || 'idle'; }
        break;
      }
      case 'chat':
        addChatLine('chat', msg.name || 'Player', msg.m || '');
        break;
      case 'coin': {
        const c = coins[msg.i];
        if (c && !c.taken) { c.taken = true; c.group.visible = false; }
        break;
      }
      case 'reset':
        for (const c of coins) { c.taken = false; c.group.visible = true; }
        coinsCollected = 0;
        updateHud();
        break;
    }
  };
  ws.onclose = () => {
    net.connected = false;
    for (const id of [...net.players.keys()]) removeRemotePlayer(id);
    net.id = null;
    updatePeople();
    setTimeout(connectServer, 2500);
  };
  ws.onerror = () => {};
}
connectServer();
updatePeople();

// ---------------------------------------------------------------------------
// Roblox asset rendering pipeline (Phase 1): GameAssetController -> RBXMX XML -> legacy v1.00 mesh -> PNG -> Three.js
// ---------------------------------------------------------------------------
const assetCache = { textures: new Map(), meshes: new Map() };
const ROBLOX_STUD_TO_WORLD = 0.4; // 1 Roblox stud = 0.4 world units (matches the 2.5 stud/unit physics scale)

async function fetchRobloxAsset(id) {
  const res = await fetch(`/webclient/asset/${id}`, { credentials: 'same-origin', cache: 'force-cache' });
  if (!res.ok) throw new Error(`asset ${id}: HTTP ${res.status}`);
  const type = res.headers.get('content-type') || 'application/octet-stream';
  return { type, buffer: await res.arrayBuffer() };
}

// Parse Roblox XML model (.rbxmx): Accessory -> Part + SpecialMesh (MeshId / TextureId / Scale / Offset).
function parseRbxmxAccessory(xmlText) {
  const doc = new DOMParser().parseFromString(xmlText, 'application/xml');
  if (!doc.querySelector('roblox')) throw new Error('not a valid rbxmx XML model');
  const items = [...doc.querySelectorAll('Item')];
  const acc = items.find((el) => ['Accessory', 'Part'].includes(el.getAttribute('class')));
  if (!acc) throw new Error('no Accessory or Part instance in model');
  const props = (item) => (item ? item.querySelector(':scope > Properties') : null);
  const vec = (item, tag, name) => {
    const el = props(item) && props(item).querySelector(`${tag}[name="${name}"]`);
    if (!el) return null;
    const vals = ['X', 'Y', 'Z'].map((k) => parseFloat((el.querySelector(k) || {}).textContent));
    return vals.every(Number.isFinite) ? vals : null;
  };
  const str = (item, name) => { const el = props(item) && props(item).querySelector(`string[name="${name}"]`); return el ? el.textContent : null; };
  const contentId = (item, name) => {
    const el = props(item) && props(item).querySelector(`Content[name="${name}"] url`);
    const m = el && /(?:[?&]id=|\/\/)(\d+)/.exec(el.textContent || '');
    return m ? Number(m[1]) : null;
  };
  const meshItem = items.find((el) => el.getAttribute('class') === 'SpecialMesh') || null;
  const partItem = items.find((el) => el.getAttribute('class') === 'Part') || null;
  const attachEl = props(acc) && props(acc).querySelector('CoordinateFrame[name="AttachmentPoint"]');
  const attach = attachEl ? ['X', 'Y', 'Z'].map((k) => parseFloat((attachEl.querySelector(k) || {}).textContent)) : null;
  return {
    className: acc.getAttribute('class'),
    name: str(acc, 'Name') || 'Accessory',
    partSize: partItem ? vec(partItem, 'Vector3', 'size') : null,
    attachment: attach && attach.every(Number.isFinite) ? attach : null,
    hasMesh: !!meshItem,
    meshId: meshItem ? contentId(meshItem, 'MeshId') : null,
    textureId: meshItem ? contentId(meshItem, 'TextureId') : null,
    scale: (meshItem && vec(meshItem, 'Vector3', 'Scale')) || [1, 1, 1],
    offset: (meshItem && vec(meshItem, 'Vector3', 'Offset')) || [0, 0, 0],
  };
}

// Decode a legacy Roblox "version 1.00" mesh (text): header, face count, then per face 3 vertices of [position][normal][uv].
function parseLegacyMeshV1(text, studToWorld = ROBLOX_STUD_TO_WORLD) {
  const lines = text.split(/\r?\n/);
  if (!/^version\s+1\.0/.test((lines[0] || '').trim())) throw new Error('not a version 1.00 mesh');
  const faceCount = parseInt(lines[1], 10);
  if (!Number.isFinite(faceCount) || faceCount <= 0 || faceCount > 200000) throw new Error('invalid face count');
  const offset = text.indexOf('\n', text.indexOf('\n') + 1);
  const groups = (text.slice(offset + 1).match(/\[[^\[\]]+\]/g) || []);
  if (groups.length < faceCount * 9) throw new Error(`mesh truncated (${groups.length}/${faceCount * 9} blocks)`);
  const positions = [], normals = [], uvs = [];
  let rejected = 0;
  const nums = (g) => g.slice(1, -1).split(',').map(Number);
  for (let f = 0; f < faceCount; f++) {
    const b = f * 9;
    const faceP = [], faceN = [], faceU = [];
    let ok = true;
    for (let v = 0; v < 3; v++) {
      const p = nums(groups[b + v * 3]), n = nums(groups[b + v * 3 + 1]), u = nums(groups[b + v * 3 + 2]);
      if (p.length < 3 || n.length < 3 || u.length < 2 || !p.slice(0, 3).concat(n.slice(0, 3), u.slice(0, 2)).every(Number.isFinite)) { ok = false; break; }
      faceP.push(p[0] * studToWorld, p[1] * studToWorld, p[2] * studToWorld);
      faceN.push(n[0], n[1], n[2]);
      faceU.push(u[0], 1 - u[1]);
    }
    if (!ok) { rejected++; continue; }
    positions.push(...faceP); normals.push(...faceN); uvs.push(...faceU);
  }
  if (positions.length === 0) throw new Error('mesh has no valid faces');
  const geometry = new THREE.BufferGeometry();
  geometry.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
  geometry.setAttribute('normal', new THREE.Float32BufferAttribute(normals, 3));
  geometry.setAttribute('uv', new THREE.Float32BufferAttribute(uvs, 2));
  geometry.computeBoundingBox();
  const size = new THREE.Vector3(); geometry.boundingBox.getSize(size);
  if (![size.x, size.y, size.z].every(Number.isFinite) || Math.max(size.x, size.y, size.z) <= 0 || Math.max(size.x, size.y, size.z) > 400)
    throw new Error('mesh bounds failed validation');
  geometry.computeBoundingSphere();
  geometry.userData = { faces: positions.length / 9, rejectedFaces: rejected, size: size.toArray().map((v) => +v.toFixed(3)) };
  return geometry;
}

function loadRobloxTexture(id) {
  if (assetCache.textures.has(id)) return assetCache.textures.get(id);
  const promise = (async () => {
    const { type, buffer } = await fetchRobloxAsset(id);
    const blob = new Blob([buffer], { type: type.startsWith('image/') ? type : 'image/png' });
    const url = URL.createObjectURL(blob);
    try {
      const tex = await new THREE.TextureLoader().loadAsync(url);
      tex.colorSpace = THREE.SRGBColorSpace;
      tex.wrapS = tex.wrapT = THREE.ClampToEdgeWrapping;
      tex.anisotropy = renderer.capabilities.getMaxAnisotropy ? renderer.capabilities.getMaxAnisotropy() : 1;
      tex.needsUpdate = true;
      return tex;
    } finally { URL.revokeObjectURL(url); }
  })();
  assetCache.textures.set(id, promise);
  promise.catch(() => assetCache.textures.delete(id));
  return promise;
}

function loadLegacyMesh(id) {
  if (assetCache.meshes.has(id)) return assetCache.meshes.get(id);
  const promise = (async () => {
    const { buffer } = await fetchRobloxAsset(id);
    return parseLegacyMeshV1(new TextDecoder('latin1').decode(buffer), ROBLOX_STUD_TO_WORLD);
  })();
  assetCache.meshes.set(id, promise);
  promise.catch(() => assetCache.meshes.delete(id));
  return promise;
}

async function loadRobloxAccessory(assetId) {
  const { buffer } = await fetchRobloxAsset(assetId);
  const model = parseRbxmxAccessory(new TextDecoder().decode(buffer));
  if (!model.meshId) throw new Error('model has no SpecialMesh MeshId');
  const [geometry, texture] = await Promise.all([
    loadLegacyMesh(model.meshId),
    model.textureId ? loadRobloxTexture(model.textureId) : Promise.resolve(null),
  ]);
  const mesh = new THREE.Mesh(geometry, new THREE.MeshStandardMaterial({
    map: texture, color: texture ? 0xffffff : 0xb8c4d6, roughness: 0.62, metalness: 0.04, side: THREE.DoubleSide,
  }));
  mesh.castShadow = true; mesh.receiveShadow = true;
  const s = model.scale, o = model.offset;
  mesh.scale.set(s[0], s[1], s[2]);
  mesh.position.set(o[0] * ROBLOX_STUD_TO_WORLD, o[1] * ROBLOX_STUD_TO_WORLD, o[2] * ROBLOX_STUD_TO_WORLD);
  const group = new THREE.Group();
  group.add(mesh);
  return { group, mesh, model, geometry, texture };
}

function makeBoardLabel(text, px = 44, width = 900, height = 96) {
  const c = document.createElement('canvas'); c.width = width; c.height = height;
  const g = c.getContext('2d');
  g.font = `700 ${px}px "Builder Sans", Arial, sans-serif`; g.textAlign = 'center'; g.textBaseline = 'middle';
  g.fillStyle = 'rgba(8,12,22,0.84)';
  g.beginPath(); if (g.roundRect) g.roundRect(4, 6, width - 8, height - 12, 18); else g.rect(4, 6, width - 8, height - 12);
  g.fill();
  g.fillStyle = '#eaf4ff'; g.fillText(text, width / 2, height / 2 + 2);
  const tex = new THREE.CanvasTexture(c); tex.colorSpace = THREE.SRGBColorSpace;
  const sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: tex, transparent: true, depthWrite: false }));
  sp.scale.set((width / height) * 0.4, 0.4, 1);
  return sp;
}

const DEMO_ASSET_ID = 417457461; // Roblox "R" Baseball Cap (rbxmx XML -> mesh 417373422 v1.00 + texture 417371021 PNG)
async function initRobloxAssetDemo() {
  const state = { status: 'loading', assetId: DEMO_ASSET_ID };
  window.__rbxAssetDemo = state;
  const board = new THREE.Group();
  board.position.set(spawn.x + 2.7, spawn.y, spawn.z - 4.2);
  const backing = new THREE.Mesh(new THREE.BoxGeometry(3.5, 2.2, 0.12), new THREE.MeshStandardMaterial({ color: 0x1c2433, roughness: 0.55, metalness: 0.3 }));
  backing.position.set(0, 1.5, 0); backing.castShadow = true; backing.receiveShadow = true; board.add(backing);
  const pedestal = new THREE.Mesh(new THREE.CylinderGeometry(0.62, 0.72, 0.5, 28), new THREE.MeshStandardMaterial({ color: 0x0d69ac, roughness: 0.5, metalness: 0.1 }));
  pedestal.position.set(-0.82, 0.25, 0.62); pedestal.castShadow = true; pedestal.receiveShadow = true; board.add(pedestal);
  const texPanelMat = new THREE.MeshBasicMaterial({ color: 0x0a0f18 });
  const texPanel = new THREE.Mesh(new THREE.PlaneGeometry(1.2, 1.2), texPanelMat);
  texPanel.position.set(0.95, 1.55, 0.065); board.add(texPanel);
  const loading = makeBoardLabel('Loading Roblox asset 417457461 …', 40, 900, 96);
  loading.position.set(0, 2.95, 0.1); board.add(loading);
  scene.add(board);
  try {
    const acc = await loadRobloxAccessory(DEMO_ASSET_ID);
    acc.group.position.set(-0.82, 0.58, 0.62);
    acc.group.scale.setScalar(1.35);
    board.add(acc.group);
    animDecor.push({ type: 'spin', mesh: acc.group });
    if (acc.texture) { texPanelMat.map = acc.texture; texPanelMat.color.set(0xffffff); texPanelMat.needsUpdate = true; }
    else texPanel.visible = false;
    loading.material.map.dispose(); loading.material.dispose(); board.remove(loading);
    const title = makeBoardLabel('ROBLOX 417457461 — LIVE MESH + PNG', 40, 900, 96);
    title.position.set(0, 2.95, 0.1); board.add(title);
    const leaves = acc.geometry.userData.faces;
    const info = makeBoardLabel(`Mesh ${acc.model.meshId} · ${leaves} tris · Tex ${acc.model.textureId || '-'}${acc.texture ? ` ${acc.texture.image.width}×${acc.texture.image.height}` : ''}`, 34, 900, 88);
    info.position.set(0, 0.12, 0.1); board.add(info);
    Object.assign(state, {
      status: 'loaded', name: acc.model.name, meshId: acc.model.meshId, textureId: acc.model.textureId,
      vertices: acc.geometry.attributes.position.count, faces: leaves, rejectedFaces: acc.geometry.userData.rejectedFaces,
      bounds: acc.geometry.userData.size, textureSize: acc.texture ? [acc.texture.image.width, acc.texture.image.height] : null,
      scale: acc.model.scale, attachment: acc.model.attachment, partSize: acc.model.partSize,
    });
  } catch (err) {
    loading.material.map.dispose(); loading.material.dispose(); board.remove(loading);
    const fail = makeBoardLabel('Roblox asset demo failed: ' + String(err && err.message || err).slice(0, 60), 34, 900, 88);
    fail.position.set(0, 2.95, 0.1); board.add(fail);
    Object.assign(state, { status: 'error', error: String(err && err.message || err) });
    console.warn('[assets] accessory demo failed:', err);
  }
}
initRobloxAssetDemo();

// Load the signed-in Rikorl account's real Roblox avatar look (/_h/avatar/.../avatar-fetch):
// recolors the R6 character from bodyColor3s and attaches every accessory asset the verified
// pipeline can render (rbxmx XML accessory + legacy v1.00 mesh + PNG texture).
const RYZON_AVATAR_ACCESSORIES = new Set(['Hat', 'HairAccessory', 'FaceAccessory', 'NeckAccessory', 'ShoulderAccessory', 'FrontAccessory', 'BackAccessory', 'WaistAccessory']);
async function applyRyzonAvatar() {
  if (!B.userId) return;
  const state = { userId: B.userId, status: 'loading', accessories: [] };
  window.__rbxAvatar = state;
  try {
    const res = await fetch(`/_h/avatar/v2/avatar/avatar-fetch?userId=${B.userId}`, { credentials: 'same-origin' });
    if (!res.ok) throw new Error('avatar-fetch HTTP ' + res.status);
    const data = await res.json();
    const c = data.bodyColor3s || {};
    // avatar-fetch returns body colours as 6-digit hex strings ("F8F8F8"); accept numbers too.
    const hex = (v, fb) => {
      if (typeof v === 'number' && Number.isFinite(v)) return v;
      if (typeof v === 'string' && /^#?[0-9a-fA-F]{6}$/.test(v)) return parseInt(v.replace('#', ''), 16);
      return fb;
    };
    const headHex = hex(c.headColor3, 0xf5cd30);
    recolorAvatar(headHex, hex(c.torsoColor3, 0x0d69ac), hex(c.leftLegColor3 ?? c.rightLegColor3, 0xa4bd47));
    // R15 body scales from avatar-fetch (height, width 0.7, depth, head) + hide the procedural hair
    // because the account's real hair is an accessory asset.
    if (data.scales && typeof avatar.applyScales === 'function') avatar.applyScales(data.scales);
    if (typeof avatar.setHairVisible === 'function') avatar.setHairVisible(false);
    state.scales = data.scales || null;
    // "Headless Head" (a DynamicHead item) makes the character's head and face invisible in Roblox.
    const headless = (data.assets || []).some((a) => a.assetType && a.assetType.name === 'DynamicHead' && /headless/i.test(a.name || ''));
    if (headless) {
      if (avatar.head) avatar.head.visible = false;
      if (avatar.hairGroup) avatar.hairGroup.visible = false;
    }
    state.headless = headless;
    state.avatarType = data.resolvedAvatarType || data.playerAvatarType || 'R6';
    state.bodyColors = c;
    const worn = (data.assets || []).filter((a) => a.assetType && RYZON_AVATAR_ACCESSORIES.has(a.assetType.name));
    for (const item of worn) {
      const entry = { id: item.id, name: item.name, type: item.assetType.name };
      state.accessories.push(entry);
      try {
        const acc = await loadRobloxAccessory(item.id);
        const k = 0.4 / 0.6;                 // Roblox studs -> avatar-group local units
        acc.group.scale.setScalar(1 / 0.6);  // keep real-world stud scale under the 0.6-scaled avatar group
        const att = acc.model.attachment || [0, 0, 0];
        const baseY = item.assetType.name === 'FaceAccessory' ? 2.9 : 3.42; // head centre / hat attachment at head top
        acc.group.position.set(att[0] * k, baseY + att[1] * k, att[2] * k);
        avatar.group.add(acc.group);
        Object.assign(entry, { status: 'rendered', meshId: acc.model.meshId, faces: acc.geometry.userData.faces, textured: !!acc.texture });
      } catch (err) {
        entry.status = 'skipped';
        entry.reason = String(err && err.message || err);
      }
    }
    state.status = 'loaded';
  } catch (err) {
    state.status = 'error';
    state.error = String(err && err.message || err);
  }
}
// Local player uses the custom pictured-avatar rig above; avatar-fetch accessories are not applied over it.
// (applyRyzonAvatar is kept for remote/account-data use but not invoked here.)

// ---------------------------------------------------------------------------
// Input (Roblox-style controls)
// ---------------------------------------------------------------------------
let dragging = false;
let dragPointer = null;
let lastX = 0, lastY = 0;

let shiftLockBusy = false;
function toggleShiftLock() {
  if (document.pointerLockElement === canvas) { document.exitPointerLock(); return; }
  if (typeof canvas.requestPointerLock !== 'function') {
    toast('Shift Lock is not supported in this browser.');
    return;
  }
  // Pointer Lock needs focus + user activation and rejects right after Esc or while a request is pending.
  if (shiftLockBusy) return;
  shiftLockBusy = true;
  setTimeout(() => { shiftLockBusy = false; }, 900);
  const onFail = (err) => {
    shiftLockBusy = false;
    const name = err && err.name;
    if (name === 'NotSupportedError' || name === 'SecurityError') toast('Shift Lock is blocked by the browser (needs a focused page and mouse lock permission).');
    else toast('Click the game window, then press Shift again to lock the mouse.');
  };
  try {
    const req = canvas.requestPointerLock();
    if (req && typeof req.catch === 'function') req.catch(onFail);
  } catch (err) {
    onFail(err);
  }
}
document.addEventListener('pointerlockerror', () => {
  shiftLockBusy = false;
  toast('Click the game window, then press Shift again to lock the mouse.');
});

document.addEventListener('pointerlockchange', () => {
  const locked = document.pointerLockElement === canvas;
  if (locked) {
    shiftLock = true;
    toast('Shift Lock ON — move the mouse to look around');
  } else if (shiftLock) {
    shiftLock = false;
    toast('Shift Lock OFF');
  }
});

window.addEventListener('keydown', (e) => {
  if (e.target && (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA')) return;
  if (e.code === 'Escape') { toggleMenu(); return; }
  if (e.code === 'Enter' || e.code === 'KeyT' || e.code === 'Slash') { e.preventDefault(); openChat(); return; }
  if (e.code === 'Space' || e.code.startsWith('Arrow')) e.preventDefault();
  initAudio();
  if (e.repeat) {
    if (e.code === 'Space') keys.jump = true;
    return;
  }
  if (e.code === 'KeyR') {
    if ($('winOverlay').hidden) respawn(false);
    return;
  }
  if (e.code === 'ShiftLeft' || e.code === 'ShiftRight') {
    toggleShiftLock();
    return;
  }
  if (e.code === 'Space') {
    jumpQueued = true;
    keys.jump = true;
    return;
  }
  const action = keyMap[e.code];
  if (action) keys[action] = true;
}, { passive: false });

window.addEventListener('keyup', (e) => {
  if (e.code === 'Space') keys.jump = false;
  const action = keyMap[e.code];
  if (action) keys[action] = false;
});

window.addEventListener('blur', () => {
  for (const k of Object.keys(keys)) keys[k] = false;
  dragging = false;
  dragPointer = null;
  stickVec.x = 0; stickVec.y = 0;
  canvas.classList.remove('dragging');
});

// Roblox camera: hold the right mouse button and drag (or drag with a finger on touch).
canvas.addEventListener('pointerdown', (e) => {
  const isMouse = e.pointerType === 'mouse';
  if (isMouse && e.button !== 2) return;
  e.preventDefault();
  initAudio();
  dragging = true;
  dragPointer = e.pointerId;
  lastX = e.clientX; lastY = e.clientY;
  canvas.classList.add('dragging');
  try { canvas.setPointerCapture(e.pointerId); } catch (err) {}
});
canvas.addEventListener('pointermove', (e) => {
  if (!dragging || e.pointerId !== dragPointer) return;
  yaw -= (e.clientX - lastX) * 0.0048;
  pitch = Math.max(-0.35, Math.min(1.3, pitch + (e.clientY - lastY) * 0.0032));
  lastX = e.clientX; lastY = e.clientY;
});
const endDrag = (e) => {
  if (dragPointer !== null && e && e.pointerId !== undefined && e.pointerId !== dragPointer) return;
  dragging = false;
  dragPointer = null;
  canvas.classList.remove('dragging');
};
canvas.addEventListener('pointerup', endDrag);
canvas.addEventListener('pointercancel', endDrag);
canvas.addEventListener('lostpointercapture', endDrag);
canvas.addEventListener('wheel', (e) => {
  e.preventDefault();
  targetDist = Math.max(0.22, Math.min(16, targetDist + e.deltaY * 0.0035));
}, { passive: false });
canvas.addEventListener('contextmenu', (e) => e.preventDefault());

// Shift-lock: mouse movement rotates the camera while the cursor is locked.
document.addEventListener('mousemove', (e) => {
  if (document.pointerLockElement !== canvas) return;
  yaw -= e.movementX * 0.0032;
  pitch = Math.max(-0.35, Math.min(1.3, pitch + e.movementY * 0.0028));
});

// Mobile thumbstick (bottom-left) + jump button (bottom-right), like Roblox mobile.
const stickEl = $('stick');
const knobEl = $('stickKnob');
let stickPointer = null;
let stickCx = 0, stickCy = 0;
function updateStick(cx, cy) {
  const max = 42;
  let dx = cx - stickCx, dy = cy - stickCy;
  const len = Math.hypot(dx, dy);
  if (len > max) { dx = dx / len * max; dy = dy / len * max; }
  knobEl.style.transform = `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px)`;
  stickVec.x = dx / max;
  stickVec.y = dy / max;
}
stickEl.addEventListener('pointerdown', (e) => {
  e.preventDefault();
  initAudio();
  const r = stickEl.getBoundingClientRect();
  stickCx = r.left + r.width / 2; stickCy = r.top + r.height / 2;
  stickPointer = e.pointerId;
  try { stickEl.setPointerCapture(e.pointerId); } catch (err) {}
  updateStick(e.clientX, e.clientY);
});
stickEl.addEventListener('pointermove', (e) => {
  if (e.pointerId !== stickPointer) return;
  e.preventDefault();
  updateStick(e.clientX, e.clientY);
});
const endStick = (e) => {
  if (stickPointer === null || (e && e.pointerId !== undefined && e.pointerId !== stickPointer)) return;
  stickPointer = null;
  stickVec.x = 0; stickVec.y = 0;
  knobEl.style.transform = 'translate(0px, 0px)';
};
stickEl.addEventListener('pointerup', endStick);
stickEl.addEventListener('pointercancel', endStick);
stickEl.addEventListener('lostpointercapture', endStick);

const jumpBtn = $('jumpBtn');
const jumpDown = (e) => { e.preventDefault(); initAudio(); jumpQueued = true; keys.jump = true; };
const jumpUp = (e) => { e.preventDefault(); keys.jump = false; };
jumpBtn.addEventListener('pointerdown', jumpDown);
jumpBtn.addEventListener('pointerup', jumpUp);
jumpBtn.addEventListener('pointercancel', jumpUp);
jumpBtn.addEventListener('pointerleave', jumpUp);
jumpBtn.addEventListener('contextmenu', (e) => e.preventDefault());

$('replayBtn').addEventListener('click', () => { initAudio(); resetRun(); });
$('continueBtn').addEventListener('click', () => { $('winOverlay').hidden = true; });
$('winOverlay').addEventListener('click', (e) => { if (e.target === $('winOverlay')) $('winOverlay').hidden = true; });

window.addEventListener('resize', () => {
  camera.aspect = window.innerWidth / Math.max(1, window.innerHeight);
  camera.updateProjectionMatrix();
  renderer.setSize(window.innerWidth, window.innerHeight, false);
});

// ---------------------------------------------------------------------------
// Simulation
// ---------------------------------------------------------------------------
function updatePlatforms(t) {
  for (const p of platforms) {
    if (!p.move) continue;
    const m = p.move;
    const offset = Math.sin(t * m.speed + (m.phase || 0)) * m.range;
    p.dx = 0; p.dy = 0; p.dz = 0;
    if (m.axis === 'x') {
      const nx = p.baseX + offset;
      p.dx = nx - p.x; p.x = nx; p.mesh.position.x = nx;
    } else if (m.axis === 'z') {
      const nz = p.baseZ + offset;
      p.dz = nz - p.z; p.z = nz; p.mesh.position.z = nz;
    } else if (m.axis === 'y') {
      const nt = p.baseTop + offset;
      p.dy = nt - p.top; p.top = nt; p.bottom = nt - p.h;
      p.mesh.position.y = nt - p.h / 2;
    }
  }
  if (player.onGround && player.current) {
    const p = player.current;
    player.pos.x += p.dx;
    player.pos.y += p.dy;
    player.pos.z += p.dz;
  }
}

function landOn(p) {
  if (p.checkpoint) {
    const moved = Math.abs(player.spawn.x - p.x) > 0.05 || Math.abs(player.spawn.z - p.z) > 0.05 || Math.abs(player.spawn.y - p.top) > 0.05;
    if (moved) {
      player.spawn = { x: p.x, y: p.top, z: p.z };
      toast('Checkpoint reached!');
      sfx('checkpoint');
    }
  }
  if (p.finish) triggerWin();
}

function updatePlayer(dt) {
  const forward = new THREE.Vector3(-Math.sin(yaw), 0, -Math.cos(yaw));
  const right = new THREE.Vector3(Math.cos(yaw), 0, -Math.sin(yaw));
  let ix = (keys.right ? 1 : 0) - (keys.left ? 1 : 0) + stickVec.x;
  let iz = (keys.forward ? 1 : 0) - (keys.back ? 1 : 0) - stickVec.y;
  const mag = Math.hypot(ix, iz);
  if (mag > 1) { ix /= mag; iz /= mag; }
  const dir = new THREE.Vector3().addScaledVector(forward, iz).addScaledVector(right, ix);

  // Roblox Humanoid defaults: 16 studs/s walk speed, full air control.
  const accel = 1 - Math.exp(-dt * (player.onGround ? GROUND_ACCEL : AIR_ACCEL));
  player.vel.x += (dir.x * WALK_SPEED - player.vel.x) * accel;
  player.vel.z += (dir.z * WALK_SPEED - player.vel.z) * accel;

  // Roblox auto-jumps while Space is held down.
  if (player.onGround && (jumpQueued || keys.jump)) {
    player.vel.y = JUMP_SPEED;
    player.onGround = false;
    player.current = null;
    jumpHeldSinceGround = true;
    sfx('jump');
  }
  jumpQueued = false;

  // Face movement direction (Shift Lock always faces the camera direction).
  if (shiftLock || document.pointerLockElement === canvas) {
    const diff = Math.atan2(Math.sin(yaw - player.yaw), Math.cos(yaw - player.yaw));
    player.yaw += diff * Math.min(1, dt * 18);
  } else if (dir.lengthSq() > 0.001) {
    const targetYaw = Math.atan2(-dir.x, -dir.z);
    const diff = Math.atan2(Math.sin(targetYaw - player.yaw), Math.cos(targetYaw - player.yaw));
    player.yaw += diff * Math.min(1, dt * 16);
  }

  // Horizontal movement with simple AABB blocking against platforms.
  const verticalBlock = (p) => player.pos.y < p.top - 0.22 && player.pos.y + PLAYER_H > p.bottom + 0.05;
  let nx = player.pos.x + player.vel.x * dt;
  for (const p of platforms) {
    if (!verticalBlock(p)) continue;
    if (Math.abs(nx - p.x) < p.w / 2 + HALF && Math.abs(player.pos.z - p.z) < p.d / 2 + HALF) {
      nx = player.pos.x;
      player.vel.x = 0;
    }
  }
  let nz = player.pos.z + player.vel.z * dt;
  for (const p of platforms) {
    if (!verticalBlock(p)) continue;
    if (Math.abs(nx - p.x) < p.w / 2 + HALF && Math.abs(nz - p.z) < p.d / 2 + HALF) {
      nz = player.pos.z;
      player.vel.z = 0;
    }
  }
  player.pos.x = nx;
  player.pos.z = nz;

  // Vertical movement + landing.
  const prevFeet = player.pos.y;
  player.vel.y = Math.max(-50, player.vel.y + GRAVITY * dt);
  const newFeet = prevFeet + player.vel.y * dt;
  let landed = null;
  if (player.vel.y <= 0) {
    for (const p of platforms) {
      if (Math.abs(player.pos.x - p.x) >= p.w / 2 + HALF) continue;
      if (Math.abs(player.pos.z - p.z) >= p.d / 2 + HALF) continue;
      if (p.top <= prevFeet + 0.28 && p.top >= newFeet - 0.05) {
        if (!landed || p.top > landed.top) landed = p;
      }
    }
  }
  if (landed) {
    player.pos.y = landed.top;
    player.vel.y = 0;
    player.onGround = true;
    if (player.current !== landed) landOn(landed);
    player.current = landed;
  } else {
    player.pos.y = newFeet;
    player.onGround = false;
    player.current = null;
  }

  if (player.pos.y < -11) respawn(true);

  // Coin pickup
  const cx = player.pos.x, cy = player.pos.y + 1.05, cz = player.pos.z;
  for (const c of coins) {
    if (c.taken) continue;
    const dx = c.x - cx, dy = c.y - cy, dz = c.z - cz;
    if (dx * dx + dy * dy + dz * dz < 1.65 * 1.65) {
      c.taken = true;
      c.group.visible = false;
      coinsCollected++;
      sfx('coin');
      net.send({ t: 'coin', i: c.idx });
      if (winOnAllCoins && coinsCollected === coins.length) triggerWin();
    }
  }
}

function animateAvatar(dt, time = 0) {
  const horizontal = Math.hypot(player.vel.x, player.vel.z);
  const target = { lLeg: 0, rLeg: 0, lArm: 0, rArm: 0 };
  let bob = 0;
  if (!player.onGround) {
    // Classic R6 jump pose: arms raised, legs slightly split.
    target.lArm = -2.78; target.rArm = -2.78;
    target.lLeg = 0.32; target.rLeg = -0.26;
  } else if (horizontal > 0.35) {
    player.walkPhase += dt * (3.2 + horizontal * 1.25);
    const swing = Math.sin(player.walkPhase) * 0.78;
    target.lLeg = swing; target.rLeg = -swing;
    target.lArm = -swing * 0.92; target.rArm = swing * 0.92;
    bob = Math.abs(Math.sin(player.walkPhase)) * 0.055;
  } else {
    // Idle breathing sway.
    target.lArm = Math.sin(time * 1.7) * 0.035;
    target.rArm = -Math.sin(time * 1.7) * 0.035;
  }
  player.bob += (bob - player.bob) * Math.min(1, dt * 14);
  const ease = Math.min(1, dt * 16);
  avatar.leftLeg.rotation.x += (target.lLeg - avatar.leftLeg.rotation.x) * ease;
  avatar.rightLeg.rotation.x += (target.rLeg - avatar.rightLeg.rotation.x) * ease;
  avatar.leftArm.rotation.x += (target.lArm - avatar.leftArm.rotation.x) * ease;
  avatar.rightArm.rotation.x += (target.rArm - avatar.rightArm.rotation.x) * ease;
  // R15 secondary joints: elbows and knees bend with the walk cycle and the jump pose.
  if (avatar.leftForearm) {
    let lf = -0.12, rf = -0.12, ls = 0, rs = 0;
    if (!player.onGround) { lf = -0.45; rf = -0.45; ls = 0.7; rs = 0.45; }
    else if (horizontal > 0.35) {
      const s = Math.sin(player.walkPhase);
      lf = -0.28 + Math.max(0, -s) * 0.55; rf = -0.28 + Math.max(0, s) * 0.55;
      ls = Math.max(0, -s) * 0.75; rs = Math.max(0, s) * 0.75;
    }
    avatar.leftForearm.rotation.x += (lf - avatar.leftForearm.rotation.x) * ease;
    avatar.rightForearm.rotation.x += (rf - avatar.rightForearm.rotation.x) * ease;
    avatar.leftShin.rotation.x += (ls - avatar.leftShin.rotation.x) * ease;
    avatar.rightShin.rotation.x += (rs - avatar.rightShin.rotation.x) * ease;
  }
  avatar.group.position.set(player.pos.x, player.pos.y + player.bob, player.pos.z);
  avatar.group.rotation.y = player.yaw;
  // Roblox hides the character when zoomed fully into first person.
  avatar.group.visible = dist > 0.85;
}

function updateWorldAnimations(t, dt) {
  for (const c of coins) {
    if (c.taken) continue;
    c.group.rotation.y += dt * 2.6;
    c.group.position.y = c.y + Math.sin(t * 3 + c.phase) * 0.12;
  }
  for (const d of animDecor) {
    if (d.type === 'ring') d.mesh.rotation.z += dt * 0.8;
    else if (d.type === 'flag') d.mesh.rotation.y = Math.sin(t * 2.2) * 0.18;
    else if (d.type === 'cloud') d.mesh.position.x = d.startX + Math.sin(t * d.speed) * 4;
    else if (d.type === 'blob') { d.mesh.position.x = d.x0 + Math.sin(t * 0.35 + d.phase) * 3; d.mesh.position.z = d.z0 + Math.cos(t * 0.28 + d.phase) * 2; }
    else if (d.type === 'spin') d.mesh.rotation.y = t * 0.9;
  }
}

function updateCamera(dt) {
  dist += (targetDist - dist) * (dt <= 0 ? 1 : 1 - Math.exp(-dt * 18));
  // Smooth mouse look and rotation: input updates yaw/pitch instantly, the rendered camera glides to them.
  const look = dt <= 0 ? 1 : 1 - Math.exp(-dt * 26);
  viewYaw += Math.atan2(Math.sin(yaw - viewYaw), Math.cos(yaw - viewYaw)) * look;
  viewPitch += (pitch - viewPitch) * look;
  const eyeY = dist < 1.1 ? 1.78 : CAM_TARGET_Y;
  const target = new THREE.Vector3(player.pos.x, player.pos.y + eyeY, player.pos.z);
  camTarget.lerp(target, dt <= 0 ? 1 : 1 - Math.exp(-dt * 22));
  const cp = Math.cos(viewPitch), sp = Math.sin(viewPitch);
  // Roblox-style orbit camera: 12.5 studs behind the character by default,
  // zooming all the way in switches to first person.
  const heightLift = dist > 0.85 ? 0.18 : 0;
  camera.position.set(
    camTarget.x + Math.sin(viewYaw) * cp * dist,
    camTarget.y + sp * dist + heightLift,
    camTarget.z + Math.cos(viewYaw) * cp * dist
  );
  camera.lookAt(camTarget);
  sky.position.copy(camera.position);
  sun.position.set(player.pos.x + 14, player.pos.y + 26, player.pos.z + 12);
  sun.target.position.set(player.pos.x, player.pos.y, player.pos.z);
  sun.target.updateMatrixWorld();
}

// ---------------------------------------------------------------------------
// Main loop
// ---------------------------------------------------------------------------
respawn(false);
updateHud();
let last = performance.now();
let worldTime = 0;

function frame(now) {
  requestAnimationFrame(frame);
  const dt = Math.min(Math.max((now - last) / 1000, 0.0001), 0.05);
  last = now;
  worldTime += dt;

  const frozen = !$('winOverlay').hidden;
  updatePlatforms(worldTime);
  if (!frozen) {
    updatePlayer(dt);
    elapsed = (now - startTime) / 1000;
  } else {
    jumpQueued = false;
  }
  animateAvatar(dt, worldTime);
  // Contact shadow under the player, kept on the ground while jumping and softened with height.
  if (player.onGround) playerGroundY = player.pos.y;
  const air = Math.max(0, player.pos.y - playerGroundY);
  localBlob.position.set(player.pos.x, playerGroundY + 0.02, player.pos.z);
  const blobScale = 1 + Math.min(air * 0.22, 0.9);
  localBlob.scale.set(blobScale, blobScale, 1);
  localBlob.material.opacity = 0.5 * Math.max(0.22, 1 - air * 0.22);
  localBlob.visible = dist > 0.85;
  updateRemotes(dt, worldTime);
  updateWorldAnimations(worldTime, frozen ? 0 : dt);
  updateCamera(dt);
  updateHud();
  // Send our position to the Rikorl game server (~12 times per second).
  if (net.connected) {
    net.sendTimer += dt;
    if (net.sendTimer >= 0.085) {
      net.sendTimer = 0;
      const anim = !player.onGround ? 'jump' : (Math.hypot(player.vel.x, player.vel.z) > 0.5 ? 'walk' : 'idle');
      net.send({ t: 'pos', x: player.pos.x, y: player.pos.y, z: player.pos.z, yaw: player.yaw, anim });
    }
  }
  renderer.render(scene, camera);
}

// Render the first frame before removing the loading overlay.
updateCamera(0);
renderer.render(scene, camera);
$('loading').hidden = true;
canvas.focus();
requestAnimationFrame(frame);
