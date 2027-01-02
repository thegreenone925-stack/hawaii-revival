import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PORT = Number(process.env.PORT || process.env.RENDER_PORT || 5098);
const PUBLIC = path.join(__dirname, 'public');
const ASSETS = path.join(__dirname, 'assets');
const CACHE = process.env.RIKORL_RENDER_CACHE || path.join(__dirname, 'cache');
fs.mkdirSync(CACHE, { recursive: true });

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json',
  '.png': 'image/png', '.svg': 'image/svg+xml', '.rbxm': 'application/octet-stream', '.mesh': 'application/octet-stream',
  '.css': 'text/css; charset=utf-8', '.wasm': 'application/wasm',
};

function loadRobloxCookie() {
  const trim = (v) => {
    v = String(v || '').trim().replace(/^_\|WARNING:.*?\|_/s, '').trim();
    if (v.startsWith('.ROBLOSECURITY=')) v = v.slice(14).trim();
    return v;
  };
  for (const v of [process.env.ROBLOX_COOKIE, process.env.RBX_COOKIE]) {
    if (v && v.trim()) return trim(v);
  }
  const candidates = [
    process.env.RBX_COOKIE_FILE, process.env.RBX_ALT_COOKIE_FILE, process.env.ASSETS_COOKIE_FILE, process.env.ASSETS__COOKIEFILE,
    path.join(__dirname, '.secrets', 'alt.cookie'), path.join(__dirname, '..', '.secrets', 'alt.cookie'),
  ].filter(Boolean);
  for (const file of candidates) {
    try { if (fs.existsSync(file)) { const v = trim(fs.readFileSync(file, 'utf8')); if (v) return v; } } catch {}
  }
  return '';
}
const ROBLOX_COOKIE = loadRobloxCookie();

function findEdge() {
  const candidates = [
    process.env.RENDER_BROWSER,
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  return null;
}

function storeBytes(bytes, type) {
  const hash = crypto.createHash('md5').update(bytes).digest('hex');
  fs.writeFileSync(path.join(CACHE, hash + '.bin'), bytes);
  fs.writeFileSync(path.join(CACHE, hash + '.type'), type || 'application/octet-stream');
  return hash;
}

function loadCached(hash) {
  if (!/^[0-9a-f]{32}$/.test(hash)) return null;
  const file = path.join(CACHE, hash + '.bin');
  if (!fs.existsSync(file)) return null;
  const typeFile = path.join(CACHE, hash + '.type');
  const type = fs.existsSync(typeFile) ? fs.readFileSync(typeFile, 'utf8') : 'application/octet-stream';
  return { bytes: fs.readFileSync(file), type };
}

// Roblox limits the old assetdelivery /v2/asset?id= route to about one request
// per hour without a login cookie. The renderer used that route for every mesh
// and clothing texture, so renders failed and the website showed a drawn
// avatar instead. Serve those lookups from the redirect route and reuse the
// signed CDN links until they are close to expiry.
const assetDeliveryCache = new Map();
const assetDeliveryPending = new Map();
const ASSET_LOOKUP_TTL = 10 * 60 * 1000;

function assetIdFromDeliveryUrl(target) {
  try {
    const u = new URL(target);
    if (u.hostname.toLowerCase() !== 'assetdelivery.roblox.com') return '';
    const m = u.pathname.match(/^\/v[12]\/asset(?:Id)?(?:\/(\d+))?\/?$/i);
    if (!m) return '';
    const id = m[1] || u.searchParams.get('id') || '';
    return /^\d+$/.test(id) ? id : '';
  } catch { return ''; }
}

function assetLocationTtl(location) {
  const m = String(location).match(/(?:~exp=|Expires=)(\d+)/i);
  if (!m) return ASSET_LOOKUP_TTL;
  const left = Number(m[1]) * 1000 - Date.now() - 5 * 60 * 1000;
  return Math.max(60 * 1000, Math.min(12 * 60 * 60 * 1000, left));
}

async function lookupAssetLocations(id, cookie) {
  const hit = assetDeliveryCache.get(id);
  if (hit && hit.until > Date.now()) return hit;
  if (assetDeliveryPending.has(id)) return assetDeliveryPending.get(id);
  const work = (async () => {
    const headers = { 'user-agent': 'Mozilla/5.0', accept: 'application/json' };
    if (cookie) headers.cookie = `.ROBLOSECURITY=${cookie}`;
    // The legacy redirect route allows 3000 requests per minute, while the
    // assetId JSON route allows only 20. Prefer the redirect and answer with
    // the JSON shape the renderer expects from the v2 route.
    let location = '';
    try {
      const redirect = await fetch(`https://assetdelivery.roblox.com/v1/asset?id=${id}`, { headers, redirect: 'manual' });
      if (redirect.status >= 300 && redirect.status < 400) location = redirect.headers.get('location') || '';
      await redirect.arrayBuffer().catch(() => {});
    } catch {}
    if (/^https:\/\//i.test(location)) {
      const body = Buffer.from(JSON.stringify({ locations: [{ assetFormat: 'source', location }] }));
      const result = { status: 200, body, type: 'application/json; charset=utf-8', until: Date.now() + assetLocationTtl(location) };
      if (assetDeliveryCache.size > 4000) assetDeliveryCache.clear();
      assetDeliveryCache.set(id, result);
      return result;
    }
    // Fall back to the current JSON route when the redirect is unavailable.
    let upstream;
    for (let attempt = 0; attempt < 2; attempt++) {
      upstream = await fetch(`https://assetdelivery.roblox.com/v2/assetId/${id}`, { headers, redirect: 'follow' });
      const reset = Number(upstream.headers.get('x-ratelimit-reset')) || 0;
      if (upstream.status === 429 && attempt === 0 && reset > 0 && reset <= 4) {
        await upstream.arrayBuffer();
        await new Promise(r => setTimeout(r, reset * 1000 + 250));
        continue;
      }
      break;
    }
    const body = Buffer.from(await upstream.arrayBuffer());
    const type = upstream.headers.get('content-type') || 'application/json; charset=utf-8';
    let usable = upstream.ok;
    if (usable) {
      try { const j = JSON.parse(body.toString('utf8')); usable = Array.isArray(j.locations) && j.locations.length > 0; } catch { usable = false; }
    }
    const result = { status: upstream.status, body, type, until: usable ? Date.now() + ASSET_LOOKUP_TTL : 0 };
    if (usable) {
      if (assetDeliveryCache.size > 4000) assetDeliveryCache.clear();
      assetDeliveryCache.set(id, result);
    }
    return result;
  })().finally(() => assetDeliveryPending.delete(id));
  assetDeliveryPending.set(id, work);
  return work;
}

async function proxyRequest(req, res, target) {
  try {
    if (!/^https:\/\/([a-z0-9-]+\.)*(roblox\.com|rbxcdn\.com|rbxinfra\.com|robloxlabs\.com)(\/|$)/i.test(target) && !/^https:\/\/assetdelivery\.good3d\.xyz(\/|$)/i.test(target)) {
      res.writeHead(400); res.end('blocked upstream'); return;
    }
    const chunks = [];
    for await (const c of req) chunks.push(c);
    const method = req.method || 'GET';
    const assetId = assetIdFromDeliveryUrl(target);
    if (assetId) {
      const found = await lookupAssetLocations(assetId, loadRobloxCookie());
      if (method === 'HEAD') { res.writeHead(found.status, { 'content-type': found.type }); res.end(); return; }
      res.writeHead(found.status, { 'content-type': found.type, 'cache-control': 'no-store' });
      res.end(found.body); return;
    }
    const headers = {};
    for (const h of ['accept', 'content-type', 'user-agent', 'roblox-assetformat', 'roblox-place-id', 'x-csrf-token']) {
      if (req.headers[h]) headers[h] = req.headers[h];
    }
    if (!headers['user-agent']) headers['user-agent'] = 'Mozilla/5.0';
    const cookie = loadRobloxCookie();
    if (cookie && /(^|\.)(roblox\.com|rbxcdn\.com)$/i.test(new URL(target).hostname)) {
      headers['cookie'] = `.ROBLOSECURITY=${cookie}`;
    }
    const upstream = await fetch(target, {
      method, headers,
      body: method === 'GET' || method === 'HEAD' ? undefined : Buffer.concat(chunks),
      redirect: 'follow',
    });
    const buf = Buffer.from(await upstream.arrayBuffer());
    const outHeaders = {};
    const ct = upstream.headers.get('content-type'); if (ct) outHeaders['content-type'] = ct;
    if (method === 'HEAD') { res.writeHead(upstream.status, outHeaders); res.end(); return; }
    res.writeHead(upstream.status, outHeaders);
    res.end(buf);
  } catch (e) {
    res.writeHead(502); res.end(String(e && e.message || e));
  }
}

let browser = null;
let page = null;
let starting = null;
let queue = Promise.resolve();
const RENDER_TIMEOUT_MS = Number(process.env.RENDER_TIMEOUT_MS || 45000);

async function resetBrowser() {
  const b = browser;
  browser = null;
  page = null;
  starting = null;
  try { await Promise.race([b?.close(), new Promise((r) => setTimeout(r, 5000))]); } catch {}
  try { b?.process()?.kill?.('SIGKILL'); } catch {}
}

async function startBrowser() {
  if (page) return page;
  if (starting) return starting;
  starting = (async () => {
    const edge = findEdge();
    if (!edge) throw new Error('No Edge/Chrome browser found for avatar rendering');
    const b = await chromium.launch({
      executablePath: edge,
      headless: true,
      args: [
        '--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader',
        '--ignore-gpu-blocklist', '--enable-webgl', '--disable-gpu-sandbox',
        '--no-sandbox', '--disable-dev-shm-usage',
        '--autoplay-policy=no-user-gesture-required',
      ],
    });
    browser = b;
    const context = await b.newContext({ deviceScaleFactor: 1 });
    const p = await context.newPage();
    p.on('console', (m) => { if (m.type() === 'error') console.error('[browser]', m.text()); });
    p.on('pageerror', (e) => console.error('[browser-pageerror]', e.message));
    await p.goto(`http://127.0.0.1:${PORT}/`, { waitUntil: 'load' });
    await p.waitForFunction(() => window.__renderReady === true || window.__renderError, null, { timeout: 60000 });
    const err = await p.evaluate(() => window.__renderError || null);
    if (err) throw new Error('Renderer init failed: ' + err);
    page = p;
    starting = null;
    console.log('[render] browser ready');
    return p;
  })().catch(async (e) => {
    await resetBrowser();
    throw e;
  });
  return starting;
}

const previewHints = new Map();
async function renderAvatar(payload) {
  const task = queue.then(async () => {
    let timer;
    const work = (async () => {
    const p = await startBrowser();
    const assets = payload.description.assets || [];
    const signature = JSON.stringify([payload.description.playerAvatarType,assets.map(a=>[a.id,a.assetType?.id])]);
    const hint = previewHints.get(signature);
    let dataUrl;
    async function attempt(keep) {
      const description = {...payload.description, assets: keep};
      const missing = assets.filter(a=>!keep.includes(a));
      try {
        dataUrl = await p.evaluate(pl => window.renderAvatar(pl), {...payload, description, missing});
        return true;
      } catch (err) {
        if (!String(err).includes('render produced no image')) throw err;
        return false;
      }
    }
    let keep = assets;
    if (hint && Date.now()<hint.until) keep=assets.filter(a=>!hint.ids.has(a.id));
    if (!await attempt(keep)) {
      // A failed mesh must not discard other accessories of the same type.
      keep = [];
      async function salvage(group) {
        if (!group.length) return;
        const selected=new Set([...keep,...group]);
        const candidate=assets.filter(a=>selected.has(a));
        if(await attempt(candidate)){keep=candidate;return;}
        if(group.length===1)return;
        const half=Math.ceil(group.length/2);
        await salvage(group.slice(0,half));
        await salvage(group.slice(half));
      }
      const split=Math.ceil(assets.length/2);
      if(assets.length>1){
        await salvage(assets.slice(0,split));
        await salvage(assets.slice(split));
      }
      if(!dataUrl && !await attempt([])) throw Error('render produced no image');
      if(previewHints.size>=256)previewHints.delete(previewHints.keys().next().value);
      previewHints.set(signature,{ids:new Set(assets.filter(a=>!keep.includes(a)).map(a=>a.id)),until:Date.now()+60000});
    }

    if (typeof dataUrl !== 'string' || !dataUrl.startsWith('data:')) throw new Error('Invalid render result');
    const comma = dataUrl.indexOf(',');
    const meta = dataUrl.slice(5, comma);
    const type = meta.split(';')[0] || 'image/png';
    const bytes = Buffer.from(dataUrl.slice(comma + 1), 'base64');
    return storeBytes(bytes, type);
    })();
    try {
      return await Promise.race([
        work,
        new Promise((_, reject) => {
          timer = setTimeout(() => reject(Object.assign(new Error('render timed out'), { code: 'RENDER_TIMEOUT' })), RENDER_TIMEOUT_MS);
        }),
      ]);
    } catch (e) {
      if (e && e.code === 'RENDER_TIMEOUT') {
        console.error('[render] timeout - restarting browser');
        await resetBrowser();
      }
      throw e;
    } finally {
      clearTimeout(timer);
    }
  });
  queue = task.catch(() => {});
  return task;
}

async function robloxAssetThumbnail(assetId) {
  const metaRes = await fetch(`https://thumbnails.roblox.com/v1/assets?assetIds=${encodeURIComponent(assetId)}&size=420x420&format=Png&isCircular=false`, {
    headers: { 'user-agent': 'Mozilla/5.0' },
  });
  if (!metaRes.ok) throw new Error('thumbnail metadata ' + metaRes.status);
  const meta = await metaRes.json();
  const url = meta?.data?.[0]?.imageUrl;
  if (!url) throw new Error('no thumbnail url');
  const imgRes = await fetch(url, { headers: { 'user-agent': 'Mozilla/5.0' } });
  if (!imgRes.ok) throw new Error('thumbnail image ' + imgRes.status);
  const bytes = Buffer.from(await imgRes.arrayBuffer());
  const ct = (imgRes.headers.get('content-type') || 'image/png').toLowerCase();
  return storeBytes(bytes, ct.includes('png') ? 'image/png' : ct);
}

function readBody(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    req.on('data', (c) => chunks.push(c));
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}

function sendJson(res, status, obj) {
  const body = Buffer.from(JSON.stringify(obj));
  res.writeHead(status, { 'content-type': 'application/json', 'content-length': body.length });
  res.end(body);
}

function serveStatic(res, root, rel) {
  const full = path.resolve(root, rel);
  if (!full.startsWith(path.resolve(root) + path.sep) && full !== path.resolve(root)) { res.writeHead(403); res.end(); return; }
  if (!fs.existsSync(full) || !fs.statSync(full).isFile()) { res.writeHead(404); res.end('not found'); return; }
  const ext = path.extname(full).toLowerCase();
  const type = MIME[ext] || 'application/octet-stream';
  res.writeHead(200, { 'content-type': type, 'cache-control': 'no-cache' });
  fs.createReadStream(full).pipe(res);
}

const server = http.createServer(async (req, res) => {
  try {
    const u = new URL(req.url, `http://127.0.0.1:${PORT}`);
    const p = u.pathname;
    if (req.method === 'GET' && p === '/health') return sendJson(res, 200, { ok: true, clothingTexture: true, renderer: 'roavatar' });
    if (req.method === 'GET' && p === '/') return serveStatic(res, PUBLIC, 'index.html');
    if (req.method === 'GET' && p === '/app.js') return serveStatic(res, PUBLIC, 'app.js');
    if (req.method === 'GET' && p === '/draco_decoder.js') return serveStatic(res, PUBLIC, 'draco_decoder.js');
    if (req.method === 'GET' && p.startsWith('/assets/')) return serveStatic(res, ASSETS, p.slice('/assets/'.length));
    if (req.method === 'GET' && p.startsWith('/files/')) {
      const f = loadCached(p.slice('/files/'.length));
      if (!f) { res.writeHead(404); res.end('not found'); return; }
      res.writeHead(200, { 'content-type': f.type, 'cache-control': 'public, max-age=31536000, immutable' });
      res.end(f.bytes); return;
    }
    // Reserve a separate range for locally uploaded clothing and its textures.
    if (req.method === 'GET' && p === '/proxy') {
      const target = new URL(u.searchParams.get('url') || '/', 'http://localhost');
      const id = Number(target.searchParams.get('id') || target.pathname.split('/').pop());
      const base = 8000000000000000;
      if (target.hostname === 'assetdelivery.roblox.com' && Number.isSafeInteger(id) && id > base) {
        const file = process.env.RIKORL_ASSETS ? path.join(process.env.RIKORL_ASSETS, String(id - base)) : path.join(__dirname, '../cache/local', String(id - base) + '.bin');
        if (!fs.existsSync(file)) { res.writeHead(404); return res.end(); }
        if (target.pathname.startsWith('/v2/'))
          return sendJson(res, 200, {locations:[{location:'http://127.0.0.1:' + PORT + '/proxy?url=' + encodeURIComponent('https://assetdelivery.roblox.com/v1/asset?id=' + id)}]});
        const bytes = fs.readFileSync(file);
        if (bytes[0] === 137 && bytes.toString('ascii',1,4) === 'PNG') {
          res.writeHead(200, {'content-type':'image/png'}); return res.end(bytes);
        }
        if (bytes[0]===255 && bytes[1]===216 && bytes[2]===255) {
          res.writeHead(200, {'content-type':'image/jpeg'}); return res.end(bytes);
        }
        const xml = bytes.toString('utf8');
        if (!/^<roblox[^>]*><Item class="(ShirtGraphic|Shirt|Pants)"/.test(xml)) {
          res.writeHead(404); return res.end();
        }
        res.writeHead(200, {'content-type':'application/octet-stream'});
        return res.end(xml.replace(/rbxassetid:\/\/(\d+)/g, (_, n) => 'rbxassetid://' + (base + Number(n))));
      }
    }
    if (req.method === 'GET' && p === '/proxy') {
      const target = u.searchParams.get('url');
      if (!target) { res.writeHead(400); res.end('missing url'); return; }
      return proxyRequest(req, res, target);
    }
    if (req.method === 'POST' && (p === '/v1/avatar-2d' || p === '/v1/avatar-3d' || p === '/v1/animated-3d')) {
      const rawBody = (await readBody(req)).toString('utf8') || '{}';
      const authKey = crypto.createHash('md5').update(loadRobloxCookie()).digest('hex').slice(0, 8);
      const cacheKey = crypto.createHash('md5').update('catalog15|' + p + '|' + authKey + '|' + rawBody).digest('hex');
      const keyFile = path.join(CACHE, 'req-' + cacheKey + '.hash');
      if (fs.existsSync(keyFile) && Date.now()-fs.statSync(keyFile).mtimeMs < 3600000) {
        const cached = loadCached(fs.readFileSync(keyFile, 'utf8').trim());
        if (cached) return sendJson(res, 200, { hash: fs.readFileSync(keyFile, 'utf8').trim() });
      }
      const body = JSON.parse(rawBody);
      const description = body.description || {};
      let type = body.type || 'Avatar';
      if (p === '/v1/avatar-3d' || p === '/v1/animated-3d') type = 'Avatar';
      if (type === 'AvatarHeadshot' || type === 'AvatarBust') type = 'AvatarHeadshot';
      else if (type !== 'Avatar') type = 'Avatar';
      const size = Number(String(body.size || '420').split('x')[0]) || 420;
      const started = Date.now();
      const orbit=Number(body.orbit)||0;

      const hash=await renderAvatar({description,type,size,orbit});
      console.log(`[render] avatar ${type} ${size} -> ${hash} in ${Date.now() - started}ms`);
      fs.writeFileSync(keyFile, hash);
      return sendJson(res, 200, { hash });
    }
    if (req.method === 'POST' && (p === '/v1/asset-2d' || p === '/v1/asset-3d')) {
      const body = JSON.parse((await readBody(req)).toString('utf8') || '{}');
      const assetId = String(body.assetId || '').replace(/^rbxassetid:\/\//, '');
      if (!/^\d+$/.test(assetId)) { res.writeHead(404); res.end('not found'); return; }
      try {
        if (body.textureBase64 && [11,12].includes(Number(body.assetTypeId))) {
          const localId=8000000000000000+Number(assetId);
          if(!Number.isSafeInteger(localId))return sendJson(res,400,{error:'Invalid clothing ID'});
          const size=Math.min(1024,Math.max(48,Number(body.size)||420));
          const description={playerAvatarType:'R6',assets:[{id:localId,assetType:{id:Number(body.assetTypeId)}}]};
          const keyFile=path.join(CACHE,'shirt-'+crypto.createHash('sha256').update(JSON.stringify([description,size,body.textureBase64])).digest('hex')+'.hash');
          if(fs.existsSync(keyFile)){
            const hash=fs.readFileSync(keyFile,'utf8').trim();
            if(loadCached(hash))return sendJson(res,200,{hash});
          }
          const hash=await renderAvatar({description,type:'Avatar',size,orbit:0});
          fs.writeFileSync(keyFile,hash);
          return sendJson(res,200,{hash});
        }
        const hash = await robloxAssetThumbnail(assetId);
        return sendJson(res, 200, { hash });
      } catch (e) {
        res.writeHead(404); res.end(String(e && e.message || e)); return;
      }
    }
    if (req.method === 'POST' && p === '/v1/image') {
      const body = JSON.parse((await readBody(req)).toString('utf8') || '{}');
      try {
        const hash = await robloxAssetThumbnail(String(body.assetId || ''));
        return sendJson(res, 200, { hash });
      } catch (e) { res.writeHead(404); res.end(String(e && e.message || e)); return; }
    }
    res.writeHead(404); res.end('not found');
  } catch (e) {
    console.error('[render] error', e);
    if (!res.headersSent) sendJson(res, 500, { error: String(e && e.message || e) });
    else res.end();
  }
});

server.listen(PORT, '127.0.0.1', () => {
  console.log(`[render] listening on http://127.0.0.1:${PORT}`);
  console.log(`[render] Roblox auth cookie: ${ROBLOX_COOKIE ? 'configured' : 'not configured (newer UGC assets need one)'}`);
  startBrowser().catch((e) => console.error('[render] browser init failed:', e.message));
});

for (const sig of ['SIGINT', 'SIGTERM']) {
  process.on(sig, async () => { try { await browser?.close(); } catch {} process.exit(0); });
}
