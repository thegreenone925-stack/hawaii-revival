

(function () {
  var NAME = /\bRoblox\b/g, CAPS = /\bROBLOX\b/g, ATTRIBUTES = ['title', 'alt', 'placeholder', 'aria-label'];
  var SKIP = { SCRIPT: 1, STYLE: 1, TEXTAREA: 1, INPUT: 1, NOSCRIPT: 1 };
  function noBrand(el) { for (; el; el = el.parentNode) { if (el.nodeType === 1 && el.hasAttribute && el.hasAttribute('data-no-brand')) return true; } return false; }
  function renamed(text) { return text.replace(NAME, 'Rikorl').replace(CAPS, 'RIKORL'); }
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
