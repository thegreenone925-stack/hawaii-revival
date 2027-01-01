(function () {
  function init() {
    var root = document.getElementById('drops-root');
    if (!root) {
      root = document.createElement('div');
      root.id = 'drops-root';
      (document.getElementById('content') || document.body).prepend(root);
    }
    root.style.cssText = 'max-width:960px;margin:24px auto;padding:0 16px;font-family:"Builder Sans",system-ui,sans-serif;color:#1f1f1f;';
    var style = document.createElement('style');
    style.textContent = `
      #drops-root h1{font-size:28px;font-weight:800;margin:0 0 8px}
      #drops-root .sub{color:#555;margin:0 0 20px;font-size:14px}
      #drops-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(220px,1fr));gap:16px}
      .drop-card{background:#fff;border:1px solid #e5e5e5;border-radius:12px;padding:12px;display:flex;flex-direction:column;gap:8px;box-shadow:0 1px 2px rgba(0,0,0,.04)}
      .drop-thumb{width:100%;aspect-ratio:1/1;background:#f2f2f2;border-radius:8px;overflow:hidden;display:flex;align-items:center;justify-content:center}
      .drop-thumb img{width:100%;height:100%;object-fit:contain}
      .drop-name{font-weight:700;font-size:15px;line-height:1.2}
      .drop-type{font-size:12px;color:#666}
      .drop-progress{font-size:13px;color:#333}
      .drop-expired{color:#c00;font-weight:700;font-size:13px}
      .drop-claimed{color:#1a7f37;font-weight:700;font-size:13px}
      .drop-btn{margin-top:auto;padding:8px 12px;border:none;border-radius:8px;background:#0074bd;color:#fff;font-weight:700;cursor:pointer;font-size:14px}
      .drop-btn:disabled{background:#bbb;cursor:not-allowed}
      .drop-msg{margin-top:8px;font-size:13px;min-height:16px}
      .drop-empty{color:#666;padding:24px;text-align:center}
    `;
    document.head.appendChild(style);

    var me = null;
    var csrf = '';
    function api(method, url, body) {
      var o = { method: method, credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': csrf } };
      if (body !== undefined) o.body = JSON.stringify(body);
      return fetch(url, o).then(function (r) {
        if (r.status === 403 && r.headers.get('x-csrf-token') && !o._retried) { csrf = r.headers.get('x-csrf-token'); o.headers['x-csrf-token'] = csrf; o._retried = 1; return fetch(url, o); }
        return r;
      }).then(function (r) { return r.text().then(function (t) { var j = t ? JSON.parse(t) : {}; if (!r.ok) throw j; return j; }); });
    }

    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"]/g, function (c) { return '&#' + c.charCodeAt(0) + ';'; }); }
    function fmt(n) { return (n || 0).toLocaleString('en-US'); }

    root.innerHTML = '<h1>Limited Drops</h1><p class="sub">Limited items dropped for the community. Claim before they expire.</p><div id="drops-grid">Loading...</div><div id="drops-msg" class="drop-msg"></div>';

    function thumbs(ids) {
      if (!ids.length) return Promise.resolve({});
      return api('GET', '/_h/thumbnails/v1/assets?size=150x150&format=Png&assetIds=' + ids.join(',')).then(function (r) {
        var m = {}; (r.data || []).forEach(function (t) { m[t.targetId] = t.imageUrl; }); return m;
      }).catch(function () { return {}; });
    }

    function load() {
      api('GET', '/_h/drops/v1/drops').then(function (rows) {
        var grid = document.getElementById('drops-grid');
        if (!rows || !rows.length) { grid.innerHTML = '<div class="drop-empty">No drops yet.</div>'; return; }
        var ids = rows.map(function (r) { return r.catalogItemId || r.ugcAssetId; });
        thumbs(ids).then(function (m) {
          grid.innerHTML = rows.map(function (r) {
            var expired = r.expired;
            var claimed = r.claimedByMe;
            var statusHtml = expired ? '<div class="drop-expired">EXPIRED</div>'
              : claimed ? '<div class="drop-claimed">Claimed</div>'
              : '<div class="drop-progress">' + fmt(r.claimedCount) + ' / ' + fmt(r.claimLimit) + ' claimed</div>';
            var btnDisabled = expired || claimed;
            var btnLabel = expired ? 'Expired' : claimed ? 'Claimed' : 'Claim';
            return '<div class="drop-card" data-id="' + r.id + '">' +
              '<div class="drop-thumb">' + (m[r.catalogItemId || r.ugcAssetId] ? '<img src="' + esc(m[r.catalogItemId || r.ugcAssetId]) + '" alt="">' : '') + '</div>' +
              '<div class="drop-name">' + esc(r.name) + '</div>' +
              '<div class="drop-type">' + esc(r.type) + '</div>' +
              statusHtml +
              '<button class="drop-btn" data-claim="' + r.id + '"' + (btnDisabled ? ' disabled' : '') + '>' + btnLabel + '</button>' +
              '</div>';
          }).join('');
          grid.querySelectorAll('[data-claim]').forEach(function (b) {
            b.onclick = function () {
              var id = b.getAttribute('data-claim');
              b.disabled = true;
              api('POST', '/_h/drops/v1/drops/' + id + '/claim').then(function (res) {
                var msg = document.getElementById('drops-msg');
                msg.textContent = res.message || 'Claimed.';
                load();
              }).catch(function (e) {
                var msg = document.getElementById('drops-msg');
                msg.textContent = (e && e.errors && e.errors[0] && e.errors[0].message) || 'An error occurred.';
                b.disabled = false;
              });
            };
          });
        });
      }).catch(function () {
        document.getElementById('drops-grid').innerHTML = '<div class="drop-empty">Something went wrong.</div>';
      });
    }

    load();
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();
