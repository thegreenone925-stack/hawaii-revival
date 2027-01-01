(() => {
  if (self.__ryzonShim) return;
  self.__ryzonShim = true;
  const origin = self.location.origin;
  // Live mode (?client=webclient): the official web client talks to real Roblox through /live/.
  // Local mode: it talks to the Rikorl API / RyzonRCC through /proxy/ and a WebSocket UDP relay.
  const live = /[?&]client=(webclient|real)\b/.test(self.location.search) || self.location.pathname.indexOf('/live/') === 0 || !!self.__RYZON_LIVE__;
  self.__ryzonLive = live;
  if (typeof document !== 'undefined' && !live) {
    const word = /\bRoblox\b(?![._][A-Za-z0-9])/g;
    const keep = /affiliated|Roblox Corporation|endorsed by/i;
    const swap = (s) => (s && !keep.test(s) ? s.replace(word, 'Rikorl').replace(/\bROBLOX\b/g, 'RIKORL') : s);
    const text = (n) => { const v = swap(n.nodeValue); if (v !== n.nodeValue) n.nodeValue = v; };
    const element = (el) => {
      for (const a of ['title', 'alt', 'aria-label', 'placeholder']) {
        const v = el.getAttribute && el.getAttribute(a);
        if (v) { const s = swap(v); if (s !== v) el.setAttribute(a, s); }
      }
    };
    const walk = (node) => {
      if (node.nodeType === 3) { if (!/^(SCRIPT|STYLE)$/.test(node.parentNode?.nodeName)) text(node); return; }
      if (node.nodeType !== 1 || /^(SCRIPT|STYLE)$/.test(node.nodeName)) return;
      element(node);
      for (const child of node.childNodes) walk(child);
    };
    const start = () => {
    new MutationObserver((changes) => {
      for (const c of changes) {
        if (c.type === 'characterData') walk(c.target);
        else if (c.type === 'attributes') element(c.target);
        else for (const n of c.addedNodes) walk(n);
      }
      const title = swap(document.title);
      if (title !== document.title) document.title = title;
    }).observe(document.documentElement, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['title', 'alt', 'aria-label', 'placeholder'] });
    walk(document.documentElement);
    };
    addEventListener('load', () => setTimeout(start, 1000), { once: true });
  }
  const hostRe = /(^|\.)(roblox\.com|rbxcdn\.com|rbxinfra\.com|robloxlabs\.com)$/;
  const toProxy = (u) => origin + (live ? '/live/' : '/proxy/') + u;
  const rewrite = (u) => {
    try {
      const x = new URL(u, self.location.href);
      if (x.origin !== origin && hostRe.test(x.hostname)) return toProxy(x.href);
    } catch (e) {}
    return u;
  };
  self.__ryzonRedirect = (reason, path) => {
    if (live) { console.warn('[Rikorl] live client navigation:', reason, path); if (/^\/games\/start/.test(path)) { self.location.replace(origin + path); return; } self.__ryzonLeft(); return; }
    console.error('[Rikorl] web client refused to start:', reason, path);
    if (/^\/login/.test(path) && !/[?&]wasmRedirect=1/.test(self.location.search)) { self.location.replace(path); return; }
    const box = document.createElement('div');
    box.style.cssText = 'position:fixed;left:0;right:0;top:0;z-index:2147483647;background:#1b1d22;color:#fff;font:14px sans-serif;padding:14px 18px';
    box.textContent = 'The web client could not start (' + reason + '). Use the Rikorl app to play: ' + self.location.origin + '/games/' + (new URLSearchParams(self.location.search).get('placeId') || '');
    (document.body || document.documentElement).appendChild(box);
  };
  self.__ryzonLeft = () => {
    const place = new URLSearchParams(self.location.search).get('placeId') || '';
    self.location.replace(/^\d+$/.test(place) ? '/games/' + place : '/home');
  };
  if (self.navigation && self.navigation.addEventListener) self.navigation.addEventListener('navigate', (e) => {
    try {
      const u = new URL(e.destination.url);
      if (u.origin !== self.location.origin && hostRe.test(u.hostname) && e.cancelable) {
        e.preventDefault();
        self.__ryzonRedirect('navigation to ' + u.hostname, u.pathname + u.search);
      }
    } catch (x) {}
  });
  const proxy = { url: toProxy, authHeaders: () => ({}) };
  self.__wasmDevSettings = Object.assign(self.__wasmDevSettings || {}, {
    apiProxy: proxy, cdnProxy: proxy, baseUrl: 'www.roblox.com', authCookie: 'ryzon-session',
    isCookieFromPool: () => false, allocateCookieFromPool: async () => null, setAuthCookie: () => {},
    getFlagOverrides: () => (self.__rbxLocalFlagOverrides || {}),
  });
  const nativeFetch = self.fetch && self.fetch.bind(self);
  if (nativeFetch) self.fetch = (input, init) => {
    if (typeof input === 'string' || input instanceof URL) return nativeFetch(rewrite(String(input)), init);
    if (input && input.url) { const u = rewrite(input.url); if (u !== input.url) return nativeFetch(new Request(u, input), init); }
    return nativeFetch(input, init);
  };
  if (self.XMLHttpRequest) {
    const open = XMLHttpRequest.prototype.open;
    XMLHttpRequest.prototype.open = function (m, u, ...rest) { return open.call(this, m, rewrite(String(u)), ...rest); };
  }
  if (self.navigator && navigator.sendBeacon) {
    const beacon = navigator.sendBeacon.bind(navigator);
    navigator.sendBeacon = (u, d) => beacon(rewrite(String(u)), d);
  }
  const NativeWS = self.WebSocket;
  self.__ryzonNativeWebSocket = NativeWS;
  if (NativeWS) {
    self.WebSocket = function (url, protocols) {
      const s = String(url);
      if (s === 'wss://localhost/local-relay') url = (self.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + self.location.host + '/local-relay';
      return protocols === undefined ? new NativeWS(url) : new NativeWS(url, protocols);
    };
    self.WebSocket.prototype = NativeWS.prototype;
    Object.assign(self.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  }
  if (NativeWS && self.ReadableStream && !live) {
    const enc = (kind, id, bytes) => {
      const b = new Uint8Array(5 + (bytes ? bytes.byteLength : 0));
      b[0] = kind; new DataView(b.buffer).setUint32(1, id >>> 0);
      if (bytes) b.set(bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes), 5);
      return b;
    };
    class RelayTransport {
      constructor(url) {
        const ws = new NativeWS((self.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + self.location.host + '/wt-relay?u=' + encodeURIComponent(String(url)));
        ws.binaryType = 'arraybuffer';
        this._ws = ws; this._next = 2; this._in = new Map(); this._done = false;
        let ready, fail, closed;
        this.ready = new Promise((a, b) => { ready = a; fail = b; });
        this.closed = new Promise((a) => { closed = a; });
        this.ready.catch(() => {});
        let dgIn, streamsIn;
        this.datagrams = {
          maxDatagramSize: 1200, incomingHighWaterMark: 64, outgoingHighWaterMark: 64,
          readable: new ReadableStream({ start: (c) => { dgIn = c; } }),
          writable: new WritableStream({ write: (chunk) => this._datagram(chunk) }),
        };
        this.datagrams.createWritable = () => new WritableStream({ write: (chunk) => this._datagram(chunk) });
        this.incomingUnidirectionalStreams = new ReadableStream({ start: (c) => { streamsIn = c; } });
        this.incomingBidirectionalStreams = new ReadableStream({});
        const finish = (info) => {
          if (this._done) return; this._done = true;
          for (const c of this._in.values()) { try { c.error(new Error('session closed')); } catch (e) {} }
          try { dgIn.close(); } catch (e) {} try { streamsIn.close(); } catch (e) {}
          fail(Object.assign(new Error('WebTransport connection failed'), { source: 'session' }));
          closed(info);
        };
        const port = (() => { try { return Number(new URL(String(url)).port) || 0; } catch (e) { return 0; } })();
        const announce = (p) => { try { const c = new BroadcastChannel('ryzon-game'); c.postMessage({ port: p }); c.close(); } catch (e) {} };
        let announced = false, fallback = 0;
        this._live = () => { if (announced || !port || this._done) return; announced = true; clearTimeout(fallback); announce(port); };
        ws.onopen = () => { ready(); fallback = setTimeout(this._live, 45000); };
        ws.onerror = () => finish({ closeCode: 0, reason: '' });
        ws.onclose = () => { finish({ closeCode: 0, reason: '' }); clearTimeout(fallback); if (announced) announce(0); };
        ws.onmessage = (e) => {
          const b = new Uint8Array(e.data); if (b.byteLength < 5) return;
          const kind = b[0], id = new DataView(b.buffer, b.byteOffset).getUint32(1), body = b.subarray(5);
          if (kind === 4) { try { dgIn.enqueue(body); } catch (x) {} }
          else if (kind === 5) { let c; streamsIn.enqueue(new ReadableStream({ start: (x) => { c = x; } })); this._in.set(id, c); }
          else if (kind === 2) { const c = this._in.get(id); if (c) c.enqueue(body); }
          else if (kind === 3 || kind === 7) { const c = this._in.get(id); this._in.delete(id); if (c) { try { kind === 3 ? c.close() : c.error(Object.assign(new Error('reset'), { streamErrorCode: 0 })); } catch (x) {} } }
          else if (kind === 6) { const code = body.byteLength >= 4 ? new DataView(body.buffer, body.byteOffset).getUint32(0) : 0; finish({ closeCode: code, reason: new TextDecoder().decode(body.subarray(4)) }); try { ws.close(); } catch (x) {} }
        };
      }
      _datagram(chunk) {
        if (this._live && chunk && chunk.byteLength > 3 && chunk[3] === 0x1b) { this._live(); this._live = null; }
        return this._send(4, 0, chunk);
      }
      _send(kind, id, bytes) {
        if (this._ws.readyState !== 1) return Promise.reject(new Error('session closed'));
        this._ws.send(enc(kind, id, bytes)); return Promise.resolve();
      }
      async createUnidirectionalStream() {
        await this.ready;
        const id = this._next; this._next += 4;
        await this._send(1, id);
        return new WritableStream({ write: (chunk) => this._send(2, id, chunk), close: () => this._send(3, id), abort: () => this._send(7, id) });
      }
      createBidirectionalStream() { return Promise.reject(new Error('not supported')); }
      close(info) {
        if (this._done) return;
        const reason = new TextEncoder().encode((info && info.reason) || ''), b = new Uint8Array(4 + reason.byteLength);
        new DataView(b.buffer).setUint32(0, (info && info.closeCode) >>> 0); b.set(reason, 4);
        this._send(6, 0, b).catch(() => {});
        try { this._ws.close(); } catch (e) {}
      }
    }
    self.WebTransport = RelayTransport;
  }
})();
