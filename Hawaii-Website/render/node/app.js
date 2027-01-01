import {
  FLAGS, RBXRenderer, Authentication, Outfit, BrickColors, generateOutfitThumbnail,
} from 'roavatar-renderer';

const statusEl = document.getElementById('status');
const setStatus = (s) => { if (statusEl) statusEl.textContent = s; window.__renderStatus = s; };

FLAGS.ONLINE_ASSETS = false;
FLAGS.USE_WORKERS = false;
FLAGS.ASSETS_PATH = location.origin + '/assets/rbxasset/';
FLAGS.RIG_PATH = location.origin + '/assets/';

// Route all cross-origin Roblox API / asset requests through the local Node proxy.
// This avoids CORS restrictions and keeps browser cookies out of the renderer.
FLAGS.FETCH_FUNC = async (input, init) => proxyFetch(
  typeof input === 'string' ? input : (input instanceof URL ? input.href : input.url), init);

const auth = new Authentication();

function proxyFetch(raw, init) {
  if (/^https?:\/\//i.test(raw) && !raw.startsWith(location.origin + '/')) {
    return (async () => {
      try {
        const req = new Request(raw, init);
        const headers = {};
        req.headers.forEach((v, k) => { headers[k] = v; });
        let body;
        if (req.method !== 'GET' && req.method !== 'HEAD') body = await req.arrayBuffer();
        const res = await fetch('/proxy?url=' + encodeURIComponent(raw), { method: req.method, headers, body });
        const buf = await res.arrayBuffer();
        const outHeaders = {};
        const ct = res.headers.get('content-type');
        if (ct) outHeaders['content-type'] = ct;
        return new Response(buf, { status: res.status, statusText: res.statusText, headers: outHeaders });
      } catch (e) {
        return new Response(String(e && e.message || e), { status: 502 });
      }
    })();
  }
  return fetch(raw, init);
}

const assetAvailability = new Map();
async function assetAvailable(id) {
  if (assetAvailability.get(id) === true) return true;
  try {
    const res = await proxyFetch(`https://assetdelivery.roblox.com/v2/assetId/${id}`, { headers: { 'user-agent': 'Mozilla/5.0' } });
    if (!res.ok) return false;
    const data = await res.json();
    const ok = !!(data && !data.errors && Array.isArray(data.locations) && data.locations.length > 0);
    if (ok) assetAvailability.set(id, true);
    return ok;
  } catch { return false; }
}

const ready = (async () => {
  setStatus('starting');
  const ok = await RBXRenderer.fullSetup(true, false, false);
  if (!ok) throw new Error('RBXRenderer.fullSetup failed: ' + (RBXRenderer.error && RBXRenderer.error.message || 'unknown'));
  RBXRenderer.setBackgroundTransparent(true);
  RBXRenderer.createLoadingIcon = false;
  setStatus('ready');
  window.__renderReady = true;
  return true;
})();

function hexColor(id, fallback) {
  const raw = BrickColors && BrickColors[id];
  if (typeof raw === 'string' && raw.length > 0) return raw.replace('#', '').toUpperCase();
  return fallback;
}

function normalizeHex(v, fallback) {
  if (typeof v !== 'string') return fallback;
  const h = v.replace('#', '').trim().toUpperCase();
  return /^[0-9A-F]{6}$/.test(h) ? h : fallback;
}

function toOutfit(description) {
  const d = description || {};
  const outfit = new Outfit();
  const json = {
    playerAvatarType: d.playerAvatarType || 'R15',
    scales: d.scales || d.scale || {},
    assets: [],
  };
  const bc = d.bodyColors || {};
  const b3 = d.bodyColor3s || {};
  const head = normalizeHex(b3.headColor3 || b3.headColor, hexColor(bc.headColorId, 'A3A2A5'));
  const torso = normalizeHex(b3.torsoColor3 || b3.torsoColor, hexColor(bc.torsoColorId, head));
  const rightArm = normalizeHex(b3.rightArmColor3 || b3.rightArmColor, hexColor(bc.rightArmColorId, head));
  const leftArm = normalizeHex(b3.leftArmColor3 || b3.leftArmColor, hexColor(bc.leftArmColorId, head));
  const rightLeg = normalizeHex(b3.rightLegColor3 || b3.rightLegColor, hexColor(bc.rightLegColorId, head));
  const leftLeg = normalizeHex(b3.leftLegColor3 || b3.leftLegColor, hexColor(bc.leftLegColorId, head));
  json.bodyColor3s = {
    headColor3: head, torsoColor3: torso, rightArmColor3: rightArm,
    leftArmColor3: leftArm, rightLegColor3: rightLeg, leftLegColor3: leftLeg,
  };
  for (const a of (d.assets || [])) {
    if (!a) continue;
    const id = Number(a.id);
    if (!Number.isFinite(id) || id <= 0) continue;
    const asset = { id, name: a.name || '' };
    if (a.assetType) {
      asset.assetType = {};
      if (a.assetType.id != null) asset.assetType.id = Number(a.assetType.id);
      if (a.assetType.name) asset.assetType.name = String(a.assetType.name);
    }
    if (a.currentVersionId != null) asset.currentVersionId = Number(a.currentVersionId);
    if (a.meta) asset.meta = a.meta;
    json.assets.push(asset);
  }
  outfit.fromJson(json);
  return outfit;
}

window.renderAvatar = async (payload) => {
  await ready;
  const { description, type, size } = payload || {};
  const outfit = toOutfit(description);
  if (outfit.assets?.length) {
    const checks = await Promise.all(outfit.assets.map(a => assetAvailable(a.id)));
    const missing = outfit.assets.filter((a, i) => !checks[i]).map(a => a.id);
    if (missing.length) console.warn('[render] skipping unavailable Roblox assets:', missing.join(','));
    outfit.assets = outfit.assets.filter((a, i) => checks[i]);
  }
  const isHeadshot = type === 'AvatarHeadshot' || type === 'AvatarBust' || type === 'headshot';
  const cameraType = isHeadshot ? 'avatarHeadshot' : 'avatarFullbody';
  const px = Math.max(48, Math.min(1024, Number(size) || 420));
  const result = await generateOutfitThumbnail(auth, outfit, [px, px], 'png', 1, false, false, undefined, cameraType);
  if (typeof result !== 'string') throw new Error('render produced no image');
  return result;
};

ready.catch((e) => { console.error(e); setStatus('error: ' + (e && e.message || e)); window.__renderError = String(e && e.stack || e); });
