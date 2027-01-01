(() => {
  const path = location.pathname;
  const profile = /^\/users\/(\d+)\/profile\/?$/.exec(path);
  if (profile) { profileBoostMark(profile[1]); return; }
  if (/^\/(plus|premium\/membership)\/?$/i.test(path)) {
    const legacy = document.getElementById('roblox-subscription-container');
    const host = document.getElementById('content') || legacy?.parentElement;
    if (host) {
      if (legacy) legacy.style.setProperty('display','none','important');
      const card=document.createElement('section');
      card.style.cssText='max-width:550px;margin:clamp(32px,8vh,96px) auto;padding:36px 24px;text-align:center;border:1px solid #8885;border-radius:18px;background:rgba(128,128,128,.055)';
      card.innerHTML='<h1>Rikorl Plus</h1>'
        +'<p style="margin:16px 0;font-size:18px">Free for all members</p>'
        +'<div style="margin:20px 0;padding:16px;border:1px solid #8885;border-radius:12px;text-align:left">'
        +'<h2 style="font-size:16px;margin:0 0 8px">Free Plus</h2>'
        +'<p style="margin:0 0 12px;font-size:14px;line-height:1.5">Free Users Get 150 when they subscribe then they get 50 every day, anyone can claim but cannot unclaim it so you claimed and then you will start earning the next day.</p>'
        +'<p role="status" aria-live="polite">Checking your membership…</p>'
        +'<button type="button" style="padding:12px 24px;background:#385aff;border:0;border-radius:10px;color:white;margin-top:12px;font-weight:600;cursor:pointer" disabled>Loading…</button>'
        +'</div>'
        +'<div style="margin:20px 0;padding:16px;border:1px solid #8885;border-radius:12px;text-align:left;opacity:.9">'
        +'<h2 style="font-size:16px;margin:0 0 8px">Boost Plus</h2>'
        +'<p style="margin:0 0 12px;font-size:14px;line-height:1.5">Boost the discord server to claim this! Boosters get 300 when they claim it and 100 per day.</p>'
        +'<a href="https://discord.gg/33sB326qU5" target="_blank" rel="noreferrer" style="display:inline-block;padding:12px 24px;background:#5865f2;border:0;border-radius:10px;color:white;font-weight:600;text-decoration:none">Boost on Discord</a>'
        +'</div>';
      host.prepend(card);
      const msg=card.querySelector('[role=status]'), btn=card.querySelector('button');
      const date=value=>new Date(value).toLocaleDateString(undefined,{year:'numeric',month:'long',day:'numeric'});
      let token=document.querySelector('meta[name="csrf-token"]')?.dataset.token||'';
      let canClaim=false;
      async function run(claim){
        btn.disabled=true;
        try {
          const post=()=>fetch('/v1/economy/plus/claim',{method:'POST',headers:{'content-type':'application/json','x-csrf-token':token},body:'{}'});
          let r=claim?await post():await fetch('/v1/economy/status',{cache:'no-store'});
          if(claim && r.status===403 && r.headers.get('x-csrf-token')){token=r.headers.get('x-csrf-token');r=await post();}
          if(r.status===409 && claim)return run(false);
          const data=await r.json();
          if(!r.ok)throw Error(data.errors?.[0]?.message||'Unable to load Plus.');
          canClaim=!claim && data.plusClaimable;
          msg.textContent=claim?data.amount.toLocaleString()+' Rikbux added. Membership active until '+date(data.expiresAt)+'.':
            canClaim?'Claim one month of '+(data.booster?'Boost Plus':'Plus')+' and '+data.plusAmount.toLocaleString()+' Rikbux. No payment required.':
            data.nextPlusClaim?'Your next claim is available on '+date(data.nextPlusClaim)+'.':'Claims are unavailable here.';
          btn.textContent=canClaim?'Claim Free Plus':claim||data.nextPlusClaim?'Claimed':'Unavailable';
          btn.disabled=!canClaim;
        }catch(e){canClaim=false;msg.textContent=e.message;btn.textContent='Retry';btn.disabled=false;}
      }
      btn.onclick=()=>run(canClaim);
      run(false);
      return;
    }
  }

  const economy = /^\/(upgrades\/robux|robux|plus|premium\/membership)\/?$/.test(path);
  const isPlus = path === '/plus' || path === '/premium/membership';
  const TILE = '[data-testid^="subscription-tile-"],[data-testid^="plus-bundle-card-"]';
  const auth = ['/', '/login', '/newlogin', '/createaccount', '/signup'].includes(path.toLowerCase());
  if (!economy && !auth) return;
  if (auth) {
    if (document.getElementById('rz-add-account') || window.top !== window) return;
    if (!sessionStorage.getItem('ryzon-affiliation-v4')) affiliationGate();
    return;
  }

  function affiliationGate() {
    const gate = document.createElement('div');
    gate.className = 'ryzon-gate';
    gate.innerHTML = '<div class="ryzon-gate-card" role="dialog" aria-modal="true" aria-labelledby="ryzon-gate-title">'
      + '<h2 id="ryzon-gate-title">A quick heads-up</h2>'
      + '<p>Rikorl is a fan-built project and has no affiliation with, endorsement from, or connection to Roblox Corporation.</p>'
      + '<p>Use a password you have not used anywhere else, and do not enter your Roblox password or private details such as your real name, address or school.</p>'
      + '<p>Roblox and related names and logos are trademarks of Roblox Corporation.</p>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-private checked><span>I will keep private details to myself and use a unique password</span></label>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-unofficial><span>I understand Rikorl is unofficial and unaffiliated with Roblox</span></label>'
      + '<button class="ryzon-gate-accept loading" type="button" aria-disabled="true">'
      + '<svg aria-hidden="true" width="24" height="24" viewBox="0 0 20 20" fill="none">'
      + '<circle cx="10" cy="10" r="8" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-dasharray="38 12"/>'
      + '</svg><span>Continue</span></button>'
      + '</div>';
    document.body.appendChild(gate);
    const first = gate.querySelector('[data-gate-private]');
    const second = gate.querySelector('[data-gate-unofficial]');
    const accept = gate.querySelector('.ryzon-gate-accept');
    let ready = false;
    const sync = () => {
      const open = first.checked && second.checked;
      if (ready && open) accept.removeAttribute('aria-disabled');
      else accept.setAttribute('aria-disabled', 'true');
    };
    first.addEventListener('change', sync);
    second.addEventListener('change', sync);
    setTimeout(() => { ready = true; accept.classList.remove('loading'); sync(); }, 3000);
    accept.addEventListener('click', () => {
      if (!ready || !(first.checked && second.checked)) return;
      sessionStorage.setItem('ryzon-affiliation-v4', '1');
      gate.remove();
    });
  }
  const ready = setInterval(() => {
    if (!window.React || !window.ReactDOM || !window.ReactStyleGuide?.SimpleModal) return;
    clearInterval(ready);
    const R = window.React, D = window.ReactDOM, Modal = window.ReactStyleGuide.SimpleModal;
    const el = R.createElement;
    function dialog(title, body, seconds = 0, action = 'OK', onAction) {
      const host = document.createElement('div'); document.body.append(host);
      const root = D.createRoot ? D.createRoot(host) : {render: node => D.render(node, host), unmount: () => D.unmountComponentAtNode(host)};
      function Content() {
        const [left, setLeft] = R.useState(seconds);
        R.useEffect(() => { if (!left) return; const t = setTimeout(() => setLeft(left - 1), 1000); return () => clearTimeout(t); }, [left]);
        const close = () => { if (left > 0) return; root.unmount(); host.remove(); onAction?.(); };
        return el(Modal, {show:true, title, body, actionButtonShow:true, actionButtonText:left ? `Please wait (${left})` : action,
          disableActionButton:left > 0, closeable:false, onAction:close, size:'sm'});
      }
      root.render(el(Content));
    }
    if (auth) return;
    let csrf = document.querySelector('meta[name="csrf-token"]')?.dataset.token || '';
    async function request(url, data) {
      const options = data === undefined ? {} : {method:'POST', headers:{'content-type':'application/json','x-csrf-token':csrf}, body:JSON.stringify(data)};
      let response = await fetch(url, options);
      if (response.status === 403 && response.headers.get('x-csrf-token') && data !== undefined) {
        csrf = response.headers.get('x-csrf-token'); options.headers['x-csrf-token'] = csrf; response = await fetch(url, options);
      }
      const body = await response.json().catch(() => null);
      if (!body) throw new Error('Unable to load your rewards. Please refresh and try again.');
      if (!response.ok) throw new Error(body.errors?.[0]?.message || 'Please try again.');
      return body;
    }
    let state;
    let claiming = false;
    async function claimPlus() {
      if (claiming) return;
      claiming = true;
      const result = await request('/v1/economy/plus/claim', {}).finally(() => { claiming = false; });
      dialog('Plus is active', `${result.amount.toLocaleString()} Rikbux added. Your free membership is active until ${new Date(result.expiresAt).toLocaleDateString()}.`);
    }
    async function load() {
      state = await request('/v1/economy/status').catch(() => null);
    }
    document.addEventListener('click', event => {
      if (window.RZ_TEST_SITE && event.target.closest(TILE + ',button,a') && /^(Subscribe|Claim Free Plus|Claim Plus|Claim|Active)$/.test((event.target.closest('button,a')?.textContent || '').trim())) {
        event.preventDefault(); event.stopPropagation(); return;
      }
      const hero = isPlus && event.target.closest('button,a');
      if (!hero || hero.closest(TILE) || !/^(Subscribe|Claim Free Plus|Claim Plus)$/.test(hero.textContent.trim())) return;
      event.preventDefault(); event.stopPropagation();
      claimPlus().catch(error => dialog('Plus membership', error.message));
    }, true);
    document.addEventListener('click', event => {
      const tile = event.target.closest(TILE);
      if (!tile || !event.target.closest('button,a')) return;
      event.preventDefault(); event.stopPropagation();
      if (tile.textContent.includes('Boost Plus') && !state?.booster) { dialog('Boost Plus', 'Boost the Rikorl Discord server, then use /refresh to verify your boost.'); return; }
      if (!isPlus) { location.assign('/plus'); return; }
      claimPlus().catch(error => dialog('Plus membership', error.message));
    }, true);
    load();
    const hidePrices = () => document.querySelectorAll(TILE.split(',').map(x => x + ' *').join(',')).forEach(n => {
      if (!n.children.length && !n.closest('button,a') && /^(Free|[$€£]\s?\d[\d.,]*(\s*\/\s*\w+)?)$/i.test(n.textContent.trim())) n.style.display = 'none';
    });
    const tidyPlus = () => {
      if (!isPlus) return;
      document.querySelectorAll('span,p,div').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length || n.children.length <= 1) {
          if (/^Starts at\b/.test(t) && n.closest('div')) n.style.display = 'none';
          if (/^By clicking "Subscribe"/.test(t)) n.style.display = 'none';
        }
      });
      document.querySelectorAll('[data-testid^="plus-bundle-card-"] span').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length && t === 'Plus 150') n.textContent = 'Rikorl Plus';
        if (!n.children.length && t === 'Plus 2000') n.textContent = 'Boost Plus';
      });
      document.querySelectorAll('h1 > span').forEach(n => {
        const t = n.textContent.trim();
        if (t === 'Our best deal.') n.textContent = 'Free to join.';
        if (t === 'Unlock 20% off.') n.textContent = 'Boost for 10% off.';
      });
      document.querySelectorAll('button,a').forEach(b => {
        const t = b.textContent.trim(), inTile = b.closest(TILE);
        if (inTile && /^\$0(\.00)?\s*\/\s*month$/i.test(t)) { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === t) || b; leaf.textContent = window.RZ_TEST_SITE ? 'Active' : (inTile.textContent.includes('Boost Plus') ? 'Claim' : 'Claim Free Plus'); }
        if (!inTile && t === 'Subscribe') { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === 'Subscribe') || b; leaf.textContent = window.RZ_TEST_SITE ? 'Active' : 'Claim Free Plus'; }
      });
    };
    hidePrices(); tidyPlus();
    new MutationObserver(() => { hidePrices(); tidyPlus(); }).observe(document.body, { childList: true, subtree: true });
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})).then(flags => {
      const mark = () => document.querySelectorAll(TILE).forEach(tile => {
        if (tile.querySelector('.rz-boost, .rz-plus-mark')) return;
        const title = [...tile.querySelectorAll('*')].find(n => !n.children.length && /^(Boost|Rikorl) Plus$/.test(n.textContent.trim()));
        if (!title) return;
        const icon = document.createElement('i'); icon.setAttribute('aria-hidden', 'true');
        if (title.textContent.trim() === 'Boost Plus') {
          if (!flags.boostIcon) return;
          icon.className = 'rz-boost'; icon.style.marginRight = '6px'; icon.style.fontSize = '1.15em';
        } else icon.className = 'icon icon-regular-roblox-plus rz-plus-mark';
        title.insertBefore(icon, title.firstChild);
      });
      mark(); new MutationObserver(mark).observe(document.body, { childList: true, subtree: true });
    });
  }, 100);
  setTimeout(() => clearInterval(ready), 60000);
})();

function profileBoostMark(userId) {
  Promise.all([
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})),
    fetch('/v1/users/' + userId + '/boost-plus', { credentials: 'same-origin' }).then(r => r.ok ? r.json() : {}).catch(() => ({})),
  ]).then(([flags, who]) => {
    if (!flags.boostIcon || !who.isBoostPlus) return;
    const place = () => {
      if (document.querySelector('.rz-boost-badge')) return;
      const name = document.getElementById('profile-header-title-container-name');
      const row = name && name.nextElementSibling && name.nextElementSibling.classList.contains('inline-flex') ? name.nextElementSibling : null;
      if (!row) return;
      const icon = document.createElement('span');
      icon.setAttribute('aria-label', 'Boost Plus'); icon.title = 'Boost Plus';
      icon.className = 'grow-0 shrink-0 basis-auto icon size-[var(--icon-size-large)] rz-boost-badge';
      icon.style.cssText = 'background:url(/brand/boost-plus.png) center/81.25% no-repeat;-webkit-mask:none;mask:none';
      row.appendChild(icon);
    };
    place(); new MutationObserver(place).observe(document.body, { childList: true, subtree: true });
  });
}

(function () {
  if (!window.RZ_TEST_SITE) return;
  var st = document.createElement('style');
  st.textContent = '.passkey-manage-region,.passkey-upsell,[class*="passkey-upsell"]{display:none!important}';
  document.head.appendChild(st);
  function hide() {
    document.querySelectorAll('.account-info-inline-label').forEach(function (l) {
      if (/^Email:?$/.test(l.textContent.trim())) { var row = l.closest('.settings-text-field-container'); if (row) row.style.display = 'none'; }
    });
    document.querySelectorAll('.passkey-manage-region').forEach(function (r) {
      var section = r.closest('.setting-section');
      if (section && !section.querySelector('.account-info-inline-label, .settings-text-field-container')) section.style.display = 'none';
    });
    document.querySelectorAll('.security-2svsetting-label h4').forEach(function (h) {
      if (/^Email\b/.test(h.textContent.trim())) { var row = h.closest('.section-content') || h.closest('.security-2svsetting-label'); if (row) row.style.display = 'none'; }
    });
    document.querySelectorAll('a[href*="forgot-password"], a[href*="discord.gg"]').forEach(function (a) { a.style.display = 'none'; });
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { hide(); } catch (e) { } }, 50); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
})();

(function () {
  function ensure() {
    var uls = document.querySelectorAll('.footer ul.footer-links, footer ul.footer-links');
    for (var u = 0; u < uls.length; u++) {
      var ul = uls[u], priv = null, have = {}, items = ul.children;
      for (var i = 0; i < items.length; i++) {
        var txt = items[i].textContent.trim();
        if (/^Your Privacy Choices/.test(txt)) { priv = items[i]; items[i].style.display = ''; }
        else if (txt === 'Discord' || txt === 'Redeem') { have[txt] = items[i]; items[i].style.display = ''; }
        else if (items[i].style.display !== 'none') items[i].style.display = 'none';
      }
      function add(label, href, ext) {
        if (have[label]) return;
        var li = document.createElement('li'); li.className = 'footer-link';
        var a = document.createElement('a'); a.className = 'text-footer-nav'; a.href = href; a.rel = 'noreferrer'; a.target = ext ? '_blank' : '_self'; a.textContent = label;
        li.appendChild(a); ul.insertBefore(li, priv || null);
      }
      if (window.RZ_TEST_SITE && have.Discord) have.Discord.style.display = 'none';
      if (!window.RZ_TEST_SITE) add('Discord', 'https://discord.gg/M2nr4J5VtQ', true);
      add('Redeem', '/redeem', false);
    }
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { ensure(); } catch (e) { } }, 50); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
})();

(function () {
  if (window.RZ_TEST_SITE || !/^\/my\/account/i.test(location.pathname)) return;
  function rename() {
    document.querySelectorAll('.account-info-inline-label').forEach(function (l) { var v = l.textContent.trim(); if (/^Email:?$/.test(v)) l.textContent = l.textContent.replace('Email', 'Discord'); else if (/^Passkey:?$/.test(v)) l.textContent = l.textContent.replace('Passkey', 'Discord Login'); });
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { rename(); } catch (e) { } }, 100); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
  document.addEventListener('click', function (e) {
    var b = e.target && e.target.closest ? e.target.closest('button, a') : null;
    if (!b) return;
    for (var row = b.parentElement; row && row !== document.body; row = row.parentElement) {
      var labels = row.querySelectorAll('.account-info-inline-label');
      if (labels.length > 1) return;
      if (labels.length === 1) {
        if (!/^Discord:?$/.test(labels[0].textContent.trim())) return;
        e.preventDefault(); e.stopImmediatePropagation();
        location.href = '/auth/discord?return=' + encodeURIComponent('/my/account');
        return;
      }
    }
  }, true);
})();

(function () {
  if (window.RZ_TEST_SITE) return;
  function isEmailForm(modal) { return !!(modal && modal.querySelector('input.verification-upsell-modal-input[type=email]')); }
  if (!document.getElementById('rz-discord-upsell-css')) {
    var st = document.createElement('style'); st.id = 'rz-discord-upsell-css';
    st.textContent = 'input.verification-upsell-modal-input[type=email]{display:none!important}';
    document.head.appendChild(st);
  }
  document.addEventListener('click', function (e) {
    var b = e.target && e.target.closest ? e.target.closest('.verification-upsell-btn') : null;
    if (!b || !isEmailForm(b.closest('.modal-content'))) return;
    e.preventDefault(); e.stopImmediatePropagation();
    location.href = '/auth/discord?return=' + encodeURIComponent(location.pathname + location.search);
  }, true);
})();

(function () {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  if (!document.getElementById('ryz-builder-icons')) {
    const st = document.createElement('style'); st.id = 'ryz-builder-icons';
    st.textContent = "@font-face{font-family:'BuilderIcons';src:url('/avatar-studio/BuilderIcons-Regular.woff2') format('woff2');font-display:block}"
      + '.ryz-avatar-tools{position:absolute;display:flex;gap:8px;z-index:2}'
      + ".ryz-avatar-tools button{min-width:0;width:40px;padding:0;display:inline-flex;align-items:center;justify-content:center}"
      + ".ryz-avatar-tools i{font-family:'BuilderIcons';font-style:normal;font-size:22px;line-height:1;font-feature-settings:'liga';-webkit-font-smoothing:antialiased}";
    document.head.appendChild(st);
  }
  const TOOLS = [['three-sliders-horizontal', '/my/avatar/adjust', 'Accessory Adjustment'], ['person-photo-camera', '/my/avatar/profile-picture', 'Edit Profile Picture']];
  function place() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee');
    const holder = toggle && toggle.parentElement;
    if (!holder) return;
    if (holder.querySelector('.ryz-avatar-tools')) return align();
    const box = document.createElement('div'); box.className = 'ryz-avatar-tools';
    for (const [icon, href, label] of TOOLS) {
      const b = document.createElement('button'); b.type = 'button'; b.className = toggle.className.replace('toggle-three-dee', '').trim();
      b.title = label; b.setAttribute('aria-label', label);
      const i = document.createElement('i'); i.textContent = icon; b.appendChild(i);
      b.addEventListener('click', () => {
        const dark=document.body.classList.contains('dark-theme')||document.documentElement.classList.contains('dark-theme');
        const light=document.body.classList.contains('light-theme')||document.documentElement.classList.contains('light-theme');
        const theme=dark?'dark':light?'light':document.documentElement.dataset.theme;
        if(theme==='dark'||theme==='light'){try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}location.href=href+'?theme='+theme;}
        else location.href=href;
      });
      box.appendChild(b);
    }
    if (getComputedStyle(holder).position === 'static') holder.style.position = 'relative';
    holder.appendChild(box);
    align();
  }
  function align() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee'), box = document.querySelector('.ryz-avatar-tools'), frame = document.getElementById('UserAvatar');
    if (!toggle || !box || !frame) return;
    const h = box.parentElement.getBoundingClientRect(), t = toggle.getBoundingClientRect(), f = frame.getBoundingClientRect();
    box.style.top = (t.top - h.top) + 'px'; box.style.bottom = 'auto';
    box.style.left = Math.max(0, f.left - h.left + (f.right - t.right)) + 'px';
  }
  addEventListener('resize', align);
  new MutationObserver(place).observe(document.documentElement, { childList: true, subtree: true });
  place();
})();

(function(){
 function remember(){
  const h=document.documentElement,b=document.body;
  const dark=h.classList.contains('dark-theme')||b?.classList.contains('dark-theme');
  const light=h.classList.contains('light-theme')||b?.classList.contains('light-theme');
  const theme=dark?'dark':light?'light':h.dataset.theme;
  if(theme==='dark'||theme==='light')try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}
 }
 const observer=new MutationObserver(remember);
 observer.observe(document.documentElement,{attributes:true,attributeFilter:['class','data-theme']});
 if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});
 remember();document.addEventListener('DOMContentLoaded',()=>{if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});remember();});
})();

(function () {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  const url = id => id ? '/uploaded-assets/' + (8000000000000000n + BigInt(id)).toString() : null;
  let current = null;
  function paint() {
    const back = document.querySelector('#UserAvatar .avatar-back') || document.querySelector('.avatar-back');
    if (!back) return;
    const want = current ? 'url("' + current + '")' : '';
    if (back.dataset.ryzBackground === (current || '')) return;
    back.dataset.ryzBackground = current || '';
    if (want) {
      back.style.setProperty('background-image', want, 'important');
      back.style.setProperty('background-size', 'cover', 'important');
      back.style.setProperty('background-position', 'center', 'important');
      const pic = new Image(), mine = current;
      pic.onload = () => { if (current === mine && pic.naturalWidth > pic.naturalHeight) back.style.setProperty('background-size', '100% 100%', 'important'); };
      pic.src = current;
      back.style.setProperty('background-repeat', 'no-repeat', 'important');
    } else ['background-image', 'background-size', 'background-position', 'background-repeat'].forEach(p => back.style.removeProperty(p));
  }
  function set(id) { const next = url(id); if (next === current) return; current = next; const b = document.querySelector('.avatar-back'); if (b) delete b.dataset.ryzBackground; paint(); }
  function fromAvatar(o) {
    if (!o || typeof o !== 'object') return;
    if ('equippedBackgroundAssetId' in o) return set(o.equippedBackgroundAssetId);
    const c = o.avatarConfigurations; if (c && typeof c === 'object') set(c.background && c.background.backgroundAsset && c.background.backgroundAsset.id);
  }
  function fromRequest(body) {
    if (typeof body !== 'string' || body.indexOf('backgroundRequestModel') < 0) return;
    try { const o = JSON.parse(body); const m = (o.updateAvatarConfig || o.updateOutfitConfig || {}).backgroundRequestModel; if (m) set(m.id); } catch (e) { }
  }
  const isAvatar = u => /\/avatar\/v\d\/avatar(\?|$)/.test(u || '');
  const open = XMLHttpRequest.prototype.open, send = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (m, u) { this._ryzUrl = String(u); this._ryzMethod = String(m).toUpperCase(); return open.apply(this, arguments); };
  XMLHttpRequest.prototype.send = function (body) {
    if (isAvatar(this._ryzUrl)) {
      if (this._ryzMethod !== 'GET') fromRequest(body);
      else this.addEventListener('load', function () { if (this.status === 200) try { fromAvatar(JSON.parse(this.responseText)); } catch (e) { } });
    }
    return send.apply(this, arguments);
  };
  const f = window.fetch;
  if (f) window.fetch = function (input, init) {
    const u = typeof input === 'string' ? input : input && input.url, m = ((init && init.method) || (input && input.method) || 'GET').toUpperCase();
    if (isAvatar(u) && m !== 'GET') fromRequest(init && init.body);
    const r = f.apply(this, arguments);
    if (isAvatar(u) && m === 'GET') r.then(x => x.ok && x.clone().json().then(fromAvatar)).catch(() => { });
    return r;
  };
  (f || fetch)('/_h/avatar/v4/avatar', { credentials: 'include' }).then(r => r.ok ? r.json() : null).then(fromAvatar).catch(() => { });
  new MutationObserver(paint).observe(document.documentElement, { childList: true, subtree: true });
})();

(function () {
  const m = location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i);
  if (!m) return;
  const With = 'profile-avatar-background-with-image', Empty = 'profile-avatar-background-empty-state';
  let image = null;
  const sizes = {};
  function fit(e) {
    const url = (getComputedStyle(e).backgroundImage.match(/url\("?(.*?)"?\)/) || [])[1];
    if (!url) return;
    const n = sizes[url];
    if (!n) { if (n === undefined) { sizes[url] = 0; const i = new Image(); i.onload = () => { sizes[url] = i.naturalWidth / i.naturalHeight; fitAll(); }; i.src = url; } return; }
    const stretch = n > 1;
    if (stretch !== (e.dataset.ryzStretch === '1')) {
      e.dataset.ryzStretch = stretch ? '1' : '';
      if (stretch) { e.style.setProperty('background-size', '100% 100%', 'important'); e.style.setProperty('background-position', 'center', 'important'); }
      else { e.style.removeProperty('background-size'); e.style.removeProperty('background-position'); }
    }
  }
  const fitAll = () => document.querySelectorAll('.' + With).forEach(fit);
  addEventListener('resize', fitAll);
  function keep() {
    if (image) for (const e of document.querySelectorAll('.' + Empty)) {
      e.classList.remove(Empty); e.classList.add(With); e.dataset.ryzBackground = '1';
      e.style.setProperty('background-image', 'url("' + image + '")', 'important');
    }
    fitAll();
  }
  const csrf = () => (document.querySelector('meta[name="csrf-token"]') || {}).dataset?.token || '';
  function load(token) {
    return fetch('/_h/apis/profile-platform-api/v1/profiles/get', {
      method: 'POST', credentials: 'include', headers: { 'content-type': 'application/json', 'x-csrf-token': token || csrf() },
      body: JSON.stringify({ profileId: m[1], profileType: 'User', components: [{ component: 'ProfileBackground' }] }),
    }).then(r => r.status === 403 && r.headers.get('x-csrf-token') && !token ? load(r.headers.get('x-csrf-token')) : r.ok ? r.json() : null);
  }
  load().then(o => {
    const id = o && o.components && o.components.ProfileBackground && o.components.ProfileBackground.assetId;
    if (!id) return;
    image = '/uploaded-assets/' + (8000000000000000n + BigInt(id)).toString();
    keep();
  }).catch(() => { });
  new MutationObserver(keep).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
})();



// Rikorl navigation and notifications
(() => {
  if (window.rikorlNavigation || !document.querySelector('meta[name="user-data"],#header,#navigation-container')) return;
  window.rikorlNavigation = true;
  const style = document.createElement('style');
  style.textContent = `
    #rk-notes {position:fixed;z-index:2147483600;width:min(364px,calc(100vw - 20px));max-height:70vh;overflow:auto;border-radius:14px;background:#fff;color:#202124;box-shadow:0 6px 32px #0003;border:1px solid #8884;font:15px/1.45 system-ui}
    .dark-theme #rk-notes {background:#222328;color:#fff}
    #rk-notes header {display:flex;align-items:center;justify-content:space-between;padding:12px 16px;font-size:18px;font-weight:700}
    #rk-notes button {background:none;color:inherit;border:0;cursor:pointer;font-size:22px}
    #rk-notes a,#rk-notes p {display:block;padding:12px 16px;color:inherit;border-top:1px solid #8883;margin:0;white-space:normal}
    #rk-notes a:hover {background:#8882}
    #rk-notes small {display:block;opacity:.72;margin-top:3px}
    #rk-notes .fresh {border-left:4px solid #476aff;font-weight:600}
    #rk-admin-link {display:flex;align-items:center;gap:16px;min-height:42px;color:inherit;font-weight:600}
    #rk-admin-link svg {flex:none;margin-left:4px}
  `;
  document.head.append(style);
  function addAdmin() {
    if(document.getElementById('rk-admin-link')) return;
    const a = document.querySelector('#nav-group,#nav-groups,#nav-communities')?.closest('a') ||
      [...document.querySelectorAll('#navigation-container a,.left-col a,nav a,#left-navigation-container a,.rbx-left-col a')].find(a=>/^Communities$/i.test(a.textContent.trim()));
    if(!a) return;
    const row=a.closest('li') || a;
    const link=document.createElement('a');
    link.id='rk-admin-link'; link.href='/__admin/'; link.className=a.className;
    link.innerHTML='<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7"><path d="M12 2 4 5v6q0 7 8 11 8-4 8-11V5Z"/><path d="m8 11 3 3 5-6"/></svg><span>Admin Panel</span>';
    if(row===a) row.after(link);
    else {const li=document.createElement('li');li.className=row.className;li.append(link);row.after(li);}
  }
  fetch('/__admin/api/me',{cache:'no-store'}).then(async r=>{
    if(!r.ok || !(await r.json()).id) return;
    addAdmin();
    new MutationObserver(addAdmin).observe(document.body,{childList:true,subtree:true});
  }).catch(()=>{});
  function addDrops(){
    if(document.getElementById('rk-drops-link')) return;
    const a=[...document.querySelectorAll('#left-navigation-container a')].find(a=>/^Trade$/.test(a.textContent.trim()));
    if(!a) return;
    const row=a.closest('li') || a;
    const link=a.cloneNode(true);
    link.id='rk-drops-link'; link.href='/drops';
    const icon=link.querySelector('.icon');
    if(icon) icon.className=icon.className.replace(/icon-regular-hand-two-arrows-horizontal/,'icon-regular-gift-card');
    for(const s of link.querySelectorAll('span')) if(!s.children.length && /^Trade$/.test(s.textContent.trim())) s.textContent='Drops';
    if(row===a) row.after(link);
    else { const li=document.createElement('li'); li.append(link); row.after(li); }
  }
  addDrops();
  new MutationObserver(addDrops).observe(document.body,{childList:true,subtree:true});
  const api='/_h/notifications/v2/stream-notifications/';
  let panel, trigger;
  function close(){ panel?.remove();panel=null;trigger?.setAttribute('aria-expanded','false'); }
  async function read(id){
    const headers={'Content-Type':'application/json','x-csrf-token':document.querySelector('meta[name="csrf-token"]')?.dataset.token||''};
    const post=()=>fetch(api+id+'/read',{method:'POST',headers,body:'{}'});
    let r=await post();
    if(r.status===403 && r.headers.has('x-csrf-token')){
      headers['x-csrf-token']=r.headers.get('x-csrf-token');r=await post();
    }
    return r.ok;
  }
  async function show(bell){
    trigger=bell;bell.setAttribute('aria-expanded','true');
    const box=panel=document.createElement('section');
    box.id='rk-notes';box.setAttribute('aria-label','Notifications');
    box.style.top=Math.max(44,bell.getBoundingClientRect().bottom+6)+'px';
    box.style.right=Math.max(10,Math.min(innerWidth-374,innerWidth-bell.getBoundingClientRect().right))+'px';
    box.innerHTML='<header>Notifications<button type="button" aria-label="Close">×</button></header><p role="status">Loading notifications…</p>';
    document.body.append(box);box.querySelector('button').onclick=close;
    const status=box.querySelector('p');
    try{
      const r=await fetch(api+'get-recent?maxRows=100&startIndex=0',{cache:'no-store'});
      if(!r.ok) throw Error();
      const rows=await r.json();
      if(box!==panel)return;
      if(!Array.isArray(rows))throw Error();
      if(!rows.length){status.textContent='No notifications yet.';return;}
      status.remove();
      const pending=[];
      for(const n of rows.sort((a,b)=>Number(a.isRead)-Number(b.isRead))){
        const m=n.metadataCollection?.[0]||{};
        const name=m.SenderDisplayName||m.SenderUserName||m.AccepterDisplayName||m.AccepterUserName||'Someone';
        const link=document.createElement('a');
        if(n.notificationSourceType==='GroupJoinRequestAccepted'){
          link.textContent='Your request to join '+(m.GroupName||'a community')+' was accepted.';
          link.href='/communities/'+Number(m.GroupId);
        }else if(n.notificationSourceType==='FriendRequestAccepted'){
          link.textContent=name+' accepted your friend request.';
          link.href='/users/'+Number(m.AccepterUserId)+'/profile';
        }else{
          link.textContent=name+' sent you a friend request.';
          link.href='/users/friends#!/friend-requests';
        }
        const time=document.createElement('small');time.textContent=new Date(n.eventDate).toLocaleString();
        link.append(time);box.append(link);
        if(!n.isRead){link.className='fresh';pending.push(n.id);}
      }
      for(const id of pending){if(box!==panel || !await read(id))break;}
      const count=await fetch(api+'unread-count',{cache:'no-store'}).then(r=>r.json());
      if(count.unreadNotifications===0){
        const badge=document.querySelector('#nav-ns-icon .notification-red,.notification-stream-icon .notification-red,#nav-ns-icon [class*="badge"],#nav-ns-icon .notification-count');
        if(badge && /^\d+\+?$/.test(badge.textContent.trim())) badge.textContent='';
      }
    }catch{if(status.isConnected)status.textContent='Couldn’t load notifications. Close and reopen to retry.';}
  }
  window.addEventListener('click',e=>{
    if(panel?.contains(e.target))return;
    const bell=e.target.closest('#nav-ns-icon,#common-notification-bell,.notification-stream-icon');
    if(!bell){close();return;}
    e.preventDefault();e.stopImmediatePropagation();
    if(panel)close();else show(bell);
  },true);
  window.addEventListener('keydown',e=>{if(e.key==='Escape'&&panel){close();trigger?.focus();}});
})();


(() => {
  const id=location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i)?.[1];
  if(!id)return;
  const css=document.createElement('style');
  css.textContent='.profile-avatar-left.rk-flat > :not(.rk-portrait){visibility:hidden!important}.rk-portrait{position:absolute;inset:0;width:100%;height:100%;object-fit:contain;pointer-events:none}';
  document.head.append(css);
  let version=0;
  function clear(){
    version++;
    document.querySelectorAll('.profile-avatar-left.rk-flat').forEach(el=>{el.classList.remove('rk-flat');el.querySelector('.rk-portrait')?.remove();});
  }
  async function flat(){
    const key=++version;
    for(let n=0;n<4 && version===key;n++){
      try{
        const r=await fetch('/_h/thumbnails/v1/users/avatar?userIds='+id+'&size=352x352&format=Png',{cache:'no-store'});
        const url=(await r.json()).data?.[0]?.imageUrl;
        if(!url)throw Error();
        const pic=new Image();pic.className='rk-portrait';pic.alt='Profile avatar';pic.src=url;
        await pic.decode();
        if(key!==version)return;
        const box=document.querySelector('.profile-avatar-left');
        if(!box)throw Error();
        box.querySelector('.rk-portrait')?.remove();
        box.append(pic);box.classList.add('rk-flat');return;
      }catch{await new Promise(done=>setTimeout(done,500*(n+1)));}
    }
  }
  window.addEventListener('click',event=>{
    const button=event.target.closest('.avatar-toggle-button');
    if(!button)return;
    clear();
    if(button.textContent.trim().toUpperCase()==='2D')flat();
  },true);
})();


;(() => {
  const universe=document.querySelector('#game-detail-meta-data')?.dataset.universeId;
  const store=document.querySelector('#store');
  if(!store||!/^\d+$/.test(universe)||document.querySelector('#rk-pass-list'))return;
  const style=document.createElement('style');
  style.textContent='#store #rbx-game-passes{display:none!important}#rk-pass-list{padding:16px 0}#rk-pass-list article{display:flex;align-items:center;gap:16px;padding:16px 0;border-bottom:1px solid #8884}#rk-pass-list article div{flex:1;overflow-wrap:anywhere}#rk-pass-list button{background:#335fff;color:white;border:none;border-radius:8px;padding:10px 16px;font-weight:600;cursor:pointer}#rk-pass-list button:disabled{opacity:.6;cursor:default}';
  document.head.append(style);
  const box=document.createElement('section');box.id='rk-pass-list';store.prepend(box);
  let loading=false;
  async function load(){
    if(loading)return;loading=true;
    box.innerHTML='<h3>Passes</h3><p role="status">Loading passes…</p>';
    const status=box.querySelector('p');
    try{
      const resp=await fetch('/_h/apis/game-passes/v1/universes/'+universe+'/game-passes',{cache:'no-store'});
      if(!resp.ok)throw Error();
      const {gamePasses}=await resp.json();
      status.textContent=gamePasses.length?'':'No passes are currently on sale.';
      for(const pass of gamePasses){
        const row=document.createElement('article');
        row.innerHTML='<div><strong></strong><p></p></div><button type="button"></button>';
        row.querySelector('strong').textContent=pass.name;
        row.querySelector('p').textContent=pass.displayDescription;
        const btn=row.querySelector('button');
        const price=pass.price.toLocaleString()+' Rikbux';
        btn.textContent=pass.isOwned?'Owned':pass.price?'Buy · '+price:'Get free';
        btn.disabled=pass.isOwned;
        btn.onclick=async()=>{
          if(!confirm('Buy “'+pass.name+'” for '+price+'?'))return;
          btn.disabled=true;
          try{
            let token=document.querySelector('meta[name="csrf-token"]')?.dataset.token||'';
            const purchase=()=>fetch('/v1/purchases/products/'+pass.productId,{method:'POST',headers:{'Content-Type':'application/json','x-csrf-token':token},body:JSON.stringify({expectedPrice:pass.price})});
            let r=await purchase();
            if(r.status===403&&r.headers.has('x-csrf-token')){token=r.headers.get('x-csrf-token');r=await purchase();}
            const order=await r.json();
            if(!r.ok||!order.purchased)throw Error(order.errors?.[0]?.message||'Could not complete purchase.');
            btn.textContent='Owned';status.textContent=pass.name+' added to your inventory.';
          }catch(err){status.textContent=err.message;btn.disabled=false;}
        };
        box.append(row);
        if(String(pass.creatorPassId)===new URLSearchParams(location.search).get("pass")){
          row.style.cssText="border:2px solid #5477ff;border-radius:12px;padding:16px";
          box.insertBefore(row,status.nextSibling);
        }
      }
    }catch{status.textContent='Could not load passes. Open Store again to retry.';}
    finally{loading=false;}
  }
  document.querySelector('#tab-store')?.addEventListener('click',load);
  if(new URLSearchParams(location.search).has('pass')){
    const openPass=()=>{if(!store.classList.contains('active'))document.querySelector('#tab-store a')?.click()};
    if(document.readyState==='complete')openPass();else window.addEventListener('load',openPass,{once:true});
  }
  load();
})();


;(() => {
  const id=location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i)?.[1];
  if(!id)return;
  const stats=document.createElement('div');
  stats.id='rikorl-collectible-values';
  stats.style.cssText='display:flex;flex-wrap:wrap;align-items:center;gap:4px 16px;font-size:14px;line-height:20px;margin:4px 0;max-width:100%';
  const attach=()=>{
    const row=document.getElementById('profile-header-title-container-name')?.parentElement;
    if(row && stats.previousElementSibling!==row)row.after(stats);
  };
  async function update(){
    try{
      const r=await fetch('/v1/users/'+id+'/collectible-value',{cache:'no-store'});
      if(!r.ok){stats.hidden=true;stats.replaceChildren();return;}
      const data=await r.json();
      const metric=(label,value,tip)=>{
        const span=document.createElement('span'),num=document.createElement('strong');
        span.title=tip;num.textContent=typeof value==='number'?value.toLocaleString('en-US'):value;
        span.append(label+' ',num);return span;
      };
      stats.hidden=false;
      stats.replaceChildren(metric('RAP',data.count&&!data.priced?'No sales yet':data.rap,
        'Recent average resale prices for '+data.priced+' of '+data.count+' collectible copies.'),
        metric('Trade value',data.tradeValue,'Uses original prices for items without a resale average.'));
      attach();
    }catch{stats.replaceChildren();}
  }
  new MutationObserver(()=>{if(stats.childElementCount&&!stats.isConnected)attach()}).observe(document.body,{childList:true,subtree:true});
  window.addEventListener('pageshow',e=>{if(e.persisted)update()});
  document.addEventListener('visibilitychange',()=>{if(!document.hidden)update()});
  update();
})();

;(() => {
  const m=location.pathname.match(/^\/users\/(\d+)\/profile\/?$/i);
  if(!m)return;
  if(!document.getElementById('rk-discord-bio-css')){
    const style=document.createElement('style');style.id='rk-discord-bio-css';
    style.textContent='.rk-discord-bio{display:flex;align-items:center;gap:6px;margin-top:6px;font-size:14px;line-height:20px;color:var(--color-content-default,#fff)}.rk-discord-bio-icon{width:16px;height:16px;flex:none;background:#5865f2;-webkit-mask:url(/brand/discord.svg) center/contain no-repeat;mask:url(/brand/discord.svg) center/contain no-repeat}';
    document.head.appendChild(style);
  }
  let username=null;
  function place(){
    if(!username||document.getElementById('rk-discord-bio'))return;
    const bio=document.querySelector('pre.description-content, #profile-about-text');
    const more=document.querySelector('button.more-btn');
    const holder=(bio&&bio.closest('div'))||(more&&more.closest('div'));
    if(!holder)return;
    const row=document.createElement('div');row.id='rk-discord-bio';row.className='rk-discord-bio';row.title='Discord';
    const icon=document.createElement('span');icon.className='rk-discord-bio-icon';icon.setAttribute('aria-hidden','true');
    const name=document.createElement('span');name.className='rk-discord-bio-name';name.textContent=username;
    row.append(icon,name);holder.insertAdjacentElement('afterend',row);
  }
  fetch('/_h/apis/profile-platform-api/v1/profiles/get',{method:'POST',headers:{'content-type':'application/json'},credentials:'same-origin',body:JSON.stringify({profileId:m[1],profileType:'User',components:[{component:'About'}]})})
    .then(r=>r.ok?r.json():null)
    .then(data=>{
      const u=data&&data.components&&data.components.About&&data.components.About.discordUsername;
      if(typeof u!=='string'||!u.trim())return;
      username=u.trim();place();
      new MutationObserver(place).observe(document.body,{childList:true,subtree:true});
    }).catch(()=>{});
})();
