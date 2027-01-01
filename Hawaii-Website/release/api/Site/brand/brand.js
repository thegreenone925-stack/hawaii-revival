

(function () {
  var NAME = /\bRoblox\b/g, CAPS = /\bROBLOX\b/g, ATTRIBUTES = ['title', 'alt', 'placeholder', 'aria-label'];
  var SKIP = { SCRIPT: 1, STYLE: 1, TEXTAREA: 1, INPUT: 1, NOSCRIPT: 1 };
  function noBrand(el) { for (; el; el = el.parentNode) { if (el.nodeType === 1 && el.hasAttribute && el.hasAttribute('data-no-brand')) return true; } return false; }
  function renamed(text) { return text.replace(/ryzon/gi, word => word === "RYZON" ? "RIKORL" : "Rikorl").replace(NAME, 'Rikorl').replace(CAPS, 'RIKORL'); }
  function text(node) { var next = renamed(node.nodeValue); if (next !== node.nodeValue) node.nodeValue = next; }
  function attributes(element) {
    ATTRIBUTES.forEach(function (name) {
      var value = element.getAttribute(name); if (value === null) return;
      var next = renamed(value); if (next !== value) element.setAttribute(name, next);
    });
  }
  function walk(node) {
    if (node.nodeType === 3) { if (node.parentNode && !SKIP[node.parentNode.nodeName] && !node.parentNode.isContentEditable && !noBrand(node.parentNode)) text(node); return; }
    if (node.nodeType !== 1) return;
    if (!noBrand(node)) attributes(node);
    if (SKIP[node.nodeName] || node.isContentEditable) return;
    for (var child = node.firstChild; child; child = child.nextSibling) walk(child);
  }
  function title() { var next = renamed(document.title); if (next !== document.title) document.title = next; }
  function start() {
    walk(document.body); title();
    new MutationObserver(function (changes) {
      changes.forEach(function (change) {
        if (change.type === 'characterData') walk(change.target);
        else if (change.type === 'attributes') attributes(change.target);
        else change.addedNodes.forEach(walk);
      });
    }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ATTRIBUTES });
    new MutationObserver(title).observe(document.head, { subtree: true, childList: true, characterData: true });
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();

(function () {
  const header = document.querySelector('#header .container-fluid');
  if (!header) return;
  function labelCurrency() {
    header.querySelectorAll('#navigation-robux-container a,#navigation-robux-mobile-container a').forEach(link => {
      if (link.textContent.trim() === 'Robux') link.textContent = 'Rikbux';
    });
  }
  labelCurrency();
  new MutationObserver(labelCurrency).observe(header, {childList:true,subtree:true});
})();

// Keep the editor thumbnail mounted while the local renderer turns the camera.
;(() => {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  let close;
  // A saved native 3D preference can mount the empty canvas before any click.
  // Let React switch it back once, then use the camera controls on its thumbnail.
  let recovering = false;
  function restorePreview() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee');
    if (!toggle || close) return;
    const thumb = document.querySelector('#UserAvatar .thumbnail-2d-container img');
    if (toggle.textContent.trim() === '2D' && !thumb && !recovering) {
      recovering = true;
      toggle.click();
    } else if (recovering && thumb && toggle.textContent.trim() === '3D') {
      recovering = false;
      toggle.click();
    }
  }
  new MutationObserver(restorePreview).observe(document.documentElement, {childList:true, subtree:true});
  queueMicrotask(restorePreview);
  window.addEventListener('click', event => {
    const toggle = event.target.closest?.('#UserAvatar .toggle-three-dee');
    if (!toggle || recovering || (!close && toggle.textContent.trim() === '2D')) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    if (close) return close();
    const frame = toggle.closest('#UserAvatar');
    const panel = document.createElement('div');
    panel.style.cssText = 'position:absolute;top:8px;left:50%;transform:translateX(-50%);display:flex;align-items:center;gap:8px;background:#fff;color:#202124;border-radius:10px;padding:4px 8px;z-index:20;box-shadow:0 1px 5px #0003';
    panel.innerHTML = '<button type="button" aria-label="Rotate left">&#8634;</button><span role="status">0°</span><button type="button" aria-label="Rotate right">&#8635;</button>';
    const [left,status,right] = panel.children;
    const label = toggle.querySelector('.text-truncate-end') || toggle;
    const original = label.textContent;
    label.textContent = '2D';
    frame.append(panel);
    let angle = 0, active = true, target, pending = false;
    const reset = () => {
      target?.style.removeProperty('content');
      angle = 0;
      status.textContent = '0°';
    };
    const observer = new MutationObserver(() => {
      if (!frame.isConnected || !toggle.isConnected) close?.();
      else if (target && (!target.isConnected || target.src !== targetSource)) { targetSource = target.src; reset(); target = undefined; }
    });
    let targetSource;
    observer.observe(frame, {subtree:true, childList:true, attributes:true, attributeFilter:['src']});
    close = () => {
      observer.disconnect();
      active = false;
      reset();
      panel.remove();
      label.textContent = original;
      close = null;
    };
    async function turn(delta) {
      if (pending) return;
      target = frame.querySelector('.thumbnail-2d-container img');
      if (!target) {status.textContent='Loading'; return;}
      targetSource = target.src;
      const next = (angle + delta + 360) % 360;
      if (!next) return reset();
      pending = left.disabled = right.disabled = true;
      status.textContent = '…';
      try {
        const response = await fetch('/_h/avatar/v1/preview-orbit?angle='+next,{cache:'no-store'});
        if (!response.ok) throw Error();
        const preview = new Image();
        preview.src = (await response.json()).url;
        await preview.decode();
        if (!active || !target?.isConnected || target.src !== targetSource) return;
        target.style.setProperty('content','url("'+preview.src+'")','important');
        angle = next;
        status.textContent = angle+'°';
      } catch {status.textContent='Retry';}
      finally {pending = left.disabled = right.disabled = false;}
    }
    left.onclick = () => turn(-30);
    right.onclick = () => turn(30);
  },true);
})();

// Refresh the editor when a creator upload finishes in a different tab.
if (/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) {
  let inventoryChanged = false;
  function refreshInventory() {
    if (!inventoryChanged || document.hidden || document.querySelector('[role="dialog"]') ||
        document.activeElement?.matches('input,textarea,[contenteditable=true]')) return;
    inventoryChanged = false;
    location.reload();
  }
  window.addEventListener('storage', e => {
    if (e.key !== 'rikorl.inventory.updated') return;
    inventoryChanged = true;
    refreshInventory();
  });
  document.addEventListener('visibilitychange', refreshInventory);
  window.addEventListener('focus', refreshInventory);
}

;(() => {
  if (!/^\/games\/\d+/.test(location.pathname)) return;
  const format = n => n >= 1e6 ? Math.floor(n/1e6)+'M+' : n >= 1e4 ? Math.floor(n/1e3)+'K+' : n.toLocaleString('en-US');
  function mountVotes() {
    const root = document.querySelector('#game-detail-page .users-vote');
    const data = root?.querySelector('.vote-data');
    const buttons = root?.querySelectorAll('button[data-place-id]');
    if (!data || buttons.length !== 2 || root.hasAttribute('data-rating')) return;
    root.dataset.rating = '';
    const note = document.createElement('span');
    note.className = 'vote-note';
    note.setAttribute('role','status');
    root.append(note);
    let busy = false, timer;
    function draw(up, down, mine) {
      data.dataset.up = up; data.dataset.down = down;
      const percent = up+down ? 100*up/(up+down) : 0;
      root.style.setProperty('--rating',percent+'%');
      root.classList.toggle('has-voted',mine != null);
      buttons.forEach((button,index) => {
        const count = index ? down : up;
        const label = index ? 'Dislike' : 'Like';
        const selected = mine === (index === 0);
        button.setAttribute('aria-label',label+' ('+count+')');
        button.setAttribute('aria-pressed',String(selected));
        button.title = label+' · '+count.toLocaleString();
        button.querySelector('.vote-count').textContent = format(count);
        button.querySelector('.icon-like,.icon-dislike').classList.toggle('selected',selected);
      });
    }
    draw(+data.dataset.up,+data.dataset.down,root.querySelector('.icon-like.selected') ? true : root.querySelector('.icon-dislike.selected') ? false : null);
    root.addEventListener('click', async event => {
      const button = event.target.closest('button[data-place-id]');
      if (!button) return;
      event.stopImmediatePropagation();
      event.preventDefault();
      if (busy) return;
      busy = true;
      clearTimeout(timer);
      note.textContent = '';
      try {
        const vote = button.getAttribute('aria-pressed') === 'true' ? 'null' : String(button === buttons[0]);
        const url = '/voting/vote?'+new URLSearchParams({assetId:button.dataset.placeId,vote});
        const send = token => fetch(url,{method:'POST',headers:{'x-csrf-token':token}});
        let res = await send(document.querySelector('meta[name="csrf-token"]')?.dataset.token || '');
        if (res.status === 403 && res.headers.has('x-csrf-token')) res = await send(res.headers.get('x-csrf-token'));
        if (!res.ok) throw Error();
        const result = await res.json();
        if (result.ModalType === 'PlayGame') note.textContent = 'Play this game before voting.';
        else if (result.Success && result.Model) draw(result.Model.UpVotes,result.Model.DownVotes,result.Model.UserVote);
        else throw Error();
      } catch { note.textContent = 'Could not save vote. Try again.'; }
      finally { busy = false; timer = setTimeout(()=>note.textContent='',3500); }
    },true);
  }
  new MutationObserver(mountVotes).observe(document.body,{subtree:true,childList:true});
  mountVotes();
})();

// Game detail controls
;(() => {
  const meta = document.querySelector('#game-detail-meta-data');
  if (!meta?.dataset.universeId) return;
  const play = '#game-details-play-button-container button, #game-details-play-button-container a, [data-testid="play-button"]';
  function disablePlay() {
    document.querySelectorAll(play).forEach(el => {
      el.disabled = true;
      el.removeAttribute('href');
      el.setAttribute('aria-disabled','true');
      el.setAttribute('aria-label','Play disabled');
      el.title = 'Play disabled';
      el.style.opacity = '.48';
      el.style.cursor = 'not-allowed';
    });
  }
  disablePlay();
  new MutationObserver(disablePlay).observe(document.body,{childList:true,subtree:true});
  const fav = document.querySelector('#toggle-game-favorite');
  if (!fav) return;
  const icon = fav.querySelector('#game-favorite-icon');
  const label = fav.querySelector('#game-favorite-icon-label');
  const url = '/_h/games/v1/games/'+meta.dataset.universeId+'/favorites';
  const note = document.createElement('span');
  note.setAttribute('role','status');
  fav.after(note);
  let busy = false;
  let saved;
  fav.setAttribute('role','button');
  fav.tabIndex = 0;
  function paint(value) {
    saved = value;
    fav.setAttribute('aria-pressed',String(value));
    fav.title = value ? 'Remove from Favorites' : 'Add to Favorites';
    fav.closest('.tooltip-container')?.setAttribute('data-original-title',fav.title);
    label.textContent = value ? 'Favorited' : 'Favorite';
    icon.classList.toggle('favorited',value);
    icon.classList.toggle('selected',value);
  }
  async function read(path) {
    const response = await fetch(path,{cache:'no-store'});
    if (!response.ok) throw Error();
    return response.json();
  }
  const ready = read(url).then(o=>paint(o.isFavorited)).catch(()=>{});
  async function toggle() {
    if (busy) return;
    busy = true;
    fav.setAttribute('aria-busy','true');
    note.textContent = '';
    try {
      await ready;
      if (saved === undefined) paint((await read(url)).isFavorited);
      const value = !saved;
      const send = token => fetch(url,{method:'POST',headers:{'Content-Type':'application/json','X-CSRF-Token':token},body:JSON.stringify({isFavorited:value})});
      let res = await send(document.querySelector('meta[name="csrf-token"]')?.dataset.token || '');
      if (res.status === 403 && res.headers.has('x-csrf-token')) res = await send(res.headers.get('x-csrf-token'));
      if (!res.ok) throw Error();
      paint(value);
      const count = await read(url+'/count').catch(()=>null);
      const field = document.querySelector('[data-testid="game-favorites-count"]');
      if (field && count) field.textContent = count.favoritesCount.toLocaleString();
    } catch { note.textContent = 'Unable to save. Try again.'; }
    finally { busy = false; fav.removeAttribute('aria-busy'); }
  }
  window.addEventListener('click',event=>{
    const favorite = fav.contains(event.target);
    if (!favorite && !event.target.closest(play)) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    if (favorite) toggle();
  },true);
  fav.addEventListener('keydown',event=>{
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      if (!event.repeat) toggle();
    }
  });
})();

// Rikorl live avatar preview
;(() => {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname) || window.rikorlLiveAvatar) return;
  window.rikorlLiveAvatar = true;
  const original = window.fetch.bind(window);
  let revision=0, timer, latest='', busy=false, queued=false;
  const frame=()=>document.getElementById('UserAvatar');
  const status=document.createElement('span');
  status.setAttribute('role','status');
  status.style.cssText='position:absolute;top:8px;left:8px;z-index:19;background:#fff;color:#24262b;border-radius:8px;padding:4px 8px;font-size:12px;pointer-events:none';
  function paint(){
    const f=frame();
    if(!f)return;
    if(status.textContent && status.parentNode!==f)f.append(status);
    const img=f.querySelector('.thumbnail-2d-container img');
    if(img && latest && img.getAttribute('src')!==latest) {
      img.removeAttribute('srcset');
      img.src=latest;
    }
  }
  function message(text){
    status.textContent=text;
    if(!text)status.remove();
    paint();
  }
  async function refresh(){
    if(busy){queued=true;return}
    busy=true;
    const rev=revision;
    try{
      const res=await original('/_h/avatar/v1/preview-orbit?angle=0',{cache:'no-store'});
      if(!res.ok)throw Error();
      const {url}=await res.json();
      if(!url)throw Error();
      const image=new Image();
      image.src=url;
      await image.decode();
      if(rev!==revision)return;
      latest=url;
      frame()?.querySelector('.thumbnail-2d-container img')?.style.removeProperty('content');
      message('');
    }catch{
      if(rev===revision)message('Preview unavailable. Try Redraw.');
    }finally{
      busy=false;
      if(queued){queued=false;clearTimeout(timer);timer=setTimeout(refresh,50)}
    }
  }
  function saved(){
    revision++;
    message('Updating…');
    clearTimeout(timer);
    timer=setTimeout(refresh,100);
  }
  function change(url,method){
    if(!/^(PATCH|POST|PUT|DELETE)$/i.test(method))return false;
    const u=new URL(url,location.href);
    return u.origin===location.origin && /^\/_h\/avatar\/v\d+\/(avatar(\/|$)|outfits\/\d+\/wear)/.test(u.pathname);
  }
  window.fetch=async function(input,init){
    const watched=change(input?.url||input,init?.method||input?.method);
    const res=await original(input,init);
    if(watched && res.ok)saved();
    return res;
  };
  const open=XMLHttpRequest.prototype.open;
  XMLHttpRequest.prototype.open=function(method,url,...args){
    const result=open.call(this,method,url,...args);
    if(change(url,method))this.addEventListener('loadend',function(){
      if(this.status>=200 && this.status<300)saved();
    },{once:true});
    return result;
  };
  new MutationObserver(paint).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:['src']});
})();
