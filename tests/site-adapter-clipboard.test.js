'use strict';
// Offline, no dependencies: node tests/site-adapter-clipboard.test.js
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { EventEmitter } = require('node:events');
const source = fs.readFileSync(path.join(__dirname, '../src/site-adapter.js'), 'utf8');
function fixture() {
  class Target {
    constructor() { this.events = new Map(); }
    addEventListener(k, f) { this.events.set(k, [...(this.events.get(k) || []), f]); }
    removeEventListener(k, f) { this.events.set(k, (this.events.get(k) || []).filter(g => f !== g)); }
    fire(k, e = {}) { for (const f of this.events.get(k) || []) f(e); }
  }
  const win = new Target(), doc = new Target(), player = new EventEmitter(), notices = [], sent = [];
  const loc = { origin: 'https://uphone.wo-adv.cn', pathname: '/cloudphone/', hash: '#/phone?id=fixture' };
  class SafeUrl { constructor(v) { const u = new URL(v); this.protocol=u.protocol; this.hostname=u.hostname; this.port=u.port; this.pathname=u.pathname; this.username=u.username; this.password=u.password; this.hash=u.hash; this.search=u.search; this.searchParams=u.searchParams; this.href=u.href; } }
  const el = name => ({ matches: s => s === name, isConnected: true });
  const shell = el('.page'), wrap = el('#video-wrap.video-wrap'), video = el('video#video.phone-video[data-v-video123]');
  const stats = { el: el('.stats-performance'), type: { name: 'Performance' }, props: { 'cloud-phone': player } };
  const page = { type: { name: 'CloudPhone' }, isMounted: true, subTree: { children: [{ el: shell, children: [null, null, { el: wrap }, stats] }] } };
  const route = { path: '/phone', name: 'phone', matched: [{ path: '/phone', name: 'phone', instances: { default: { $: page } } }] };
  const router = { currentRoute: { value: route } };
  const wraps = [wrap], panels = [stats.el];
  shell.querySelectorAll = s => s === ':scope > .stats-performance' ? panels : [];
  const root = { querySelectorAll: s => s === '#video-wrap.video-wrap' ? wraps : [] }; root.__vue_app__ = { _container: root, config: { globalProperties: { $router: router } } };
  video.parentElement = wrap; wrap.parentElement = stats.el.parentElement = shell; video.readyState = 3;
  const videos = [video], scripts = [{ getAttribute: () => '/cloudphone/static/js/app.16ba2879d65ceb72d3c9.js' }];
  Object.assign(doc, { visibilityState: 'visible', hasFocus: () => true, getElementById: k => k === 'app' && root,
    querySelector: () => null, body: el('body'), documentElement: el('html'),
    querySelectorAll: q => q === 'script[src]' ? scripts : q === '#video-wrap.video-wrap > video#video.phone-video[data-v-video123]' ? videos : [], elementFromPoint: () => video });
  Object.assign(player, { open: true, disconnected: false, opened: [], sendClipboardText(t) { sent.push(t); this.emit('ClipboardMessage', t); }, sendOpenBrowserMessage(url) { this.opened.push(url); } });
  let timer = 0; const timers = new Map();
  Object.assign(win, { top: win, chrome: { webview: { postMessage: m => notices.push(JSON.parse(JSON.stringify(m))) } },
    setTimeout: f => { timers.set(++timer, f); return timer; }, clearTimeout: id => timers.delete(id) });
  vm.runInNewContext(source, { window: win, document: doc, EventTarget: Target, screen: {}, location: loc, URL: SafeUrl });
  const api = win.__ucClient;
  function paste(target, text, trusted = true) {
    let read = false, handled = false;
    doc.fire('paste', { target, isTrusted: trusted, cancelable: true, preventDefault() { handled = true; },
      clipboardData: { getData(k) { assert.equal(k, 'text/plain'); read = true; return text; } } });
    return { read, handled };
  }
  return { win, doc, api, stats, player, shell, wrap, video, videos, scripts, sent, notices, paste, root, router, loc, timers, page, wraps, panels };
}
const f = fixture(), { api, player, doc, win } = f;
assert.equal(api.pasteText('manual').sent, true);
const validRoom='https://88.5aos.com/?room=ab123';
assert.equal(api.status().capabilities.openClipRoom,true);
assert.equal(api.openClipRoom(validRoom).ok,true); assert.deepEqual(player.opened,[validRoom]);
for(const u of ['https://evil.test/?room=ab123','https://88.5aos.com.evil.test/?room=ab123','http://88.5aos.com/?room=ab123','https://88.5aos.com/path?room=ab123','https://88.5aos.com/?room=ab123&next=https://evil.test','https://88.5aos.com/?room=%20']) assert.equal(api.openClipRoom(u).ok,false);
assert.equal(player.opened.length,1);
assert.equal(api.pasteText('\t \r\n').sent, true);
assert.equal(api.pasteText('📱').sent, true);
for (const invalid of ['', 'embedded\0nul', '\udc00', '\ud800']) assert.equal(api.pasteText(invalid).ok, false);
assert.equal(player.eventNames().length, 0);
assert.equal(f.paste(f.video, 'real').handled, true);
assert.equal(f.paste(f.video, 'synthetic', false).read, false);
assert.equal(f.paste(doc.body, 'outside').read, false);
doc.fire('pointerdown', { isTrusted: true, target: f.video, clientX: 5, clientY: 6 });
assert.equal(f.paste(doc.body, 'body targeted').handled, true);
doc.elementFromPoint = () => f.shell;
assert.equal(f.paste(doc.body, 'covered').read, false);
doc.activeElement = { isContentEditable: true }; assert.equal(f.paste(f.video, 'editor').read, false); doc.activeElement = null;
assert.ok(f.notices.every(m => JSON.stringify(m) === '{"type":"uc-clipboard-paste","ok":true}'));
assert.equal(api.setClipboardActive(true).takeClipboardText, true);
api.setClipboardActive(true); assert.equal(player.listenerCount('ClipboardMessage'), 1);
assert.equal(api.pasteText('immediate SDK echo').sent, true); assert.equal(api.takeClipboardText().ok, false);
player.emit('ClipboardMessage', 'old'); player.emit('ClipboardMessage', 'new');
assert.equal(f.notices.filter(m => m.type === 'uc-clipboard-ready').length, 1);
assert.deepEqual(f.notices.at(-1), { type: 'uc-clipboard-ready' });
assert.equal(api.pasteText('independent outbound').sent, true); assert.equal(api.takeClipboardText().text, 'new');
assert.equal(api.takeClipboardText().ok, false); assert.equal(api.pasteText('new').sent, false);
for (const cb of [...f.timers.values()]) cb(); assert.equal(api.pasteText('new').sent, true);
assert.equal(api.pasteText('x'.repeat(32769)).ok, false); player.emit('ClipboardMessage', 'x'.repeat(32768));
assert.equal(api.takeClipboardText().text.length, 32768); player.emit('ClipboardMessage', 'old');
player.emit('ClipboardMessage', 'x'.repeat(32769)); assert.equal(api.takeClipboardText().ok, false);
const delayed = player.listeners('ClipboardMessage')[0];
for (const clear of [() => win.fire('blur'), () => win.fire('hashchange'), () => win.fire('pagehide'),
  () => player.emit('Disconnected'), () => api.setClipboardActive(false), () => { doc.visibilityState = 'hidden'; doc.fire('visibilitychange'); doc.visibilityState = 'visible'; }]) {
  api.setClipboardActive(true); player.emit('ClipboardMessage', 'before'); clear(); delayed('late');
  assert.equal(player.eventNames().length, 0); assert.equal(api.takeClipboardText().ok, false);
}
api.setClipboardActive(true); player.emit('ClipboardMessage', 'old player'); f.stats.props['cloud-phone'] = {};
assert.equal(api.takeClipboardText().ok, false); assert.equal(player.eventNames().length, 0);
f.stats.props['cloud-phone'] = player; player.open = false; assert.equal(api.pasteText('offline').ok, false);
player.open = true; player.disconnected = true; assert.equal(api.setClipboardActive(true).ok, false);
player.disconnected = false; doc.hasFocus = () => false; assert.equal(api.pasteText('background').ok, false);
assert.equal(api.status().capabilities.pasteText, true); doc.hasFocus = () => true;
f.videos.push(f.video); assert.equal(api.setClipboardActive(true).ok, false); f.videos.pop();
f.stats.type.name = 'Other'; assert.equal(api.setClipboardActive(true).ok, false); f.stats.type.name = 'Performance';
f.loc.hash = '#/sharePhone'; assert.equal(api.pasteText('wrong route').ok, false); f.loc.hash = '#/phone';
f.router.currentRoute.value.matched.push({}); assert.equal(api.setClipboardActive(true).ok, false);
const g = fixture(); g.player.off = undefined; assert.equal(g.api.setClipboardActive(true).takeClipboardText, false);
assert.equal(g.api.pasteText('send only').ok, true); assert.equal(g.player.eventNames().length, 0);
const h = fixture(); h.player.sendClipboardText = undefined; assert.equal(h.api.setClipboardActive(true).pasteText, false);
h.player.emit('ClipboardMessage', 'receive only'); assert.equal(h.api.takeClipboardText().text, 'receive only');
const j = fixture(); j.player.sendClipboardText = () => { throw Error(); }; assert.equal(j.paste(j.video, 'failed').handled, false);
j.scripts.length = 0; assert.equal(j.api.setClipboardActive(true).ok, false);
// Codes are also safe for the native dialog's strict 200-char allowlist. Never echo fixture secrets.
const diagCases = [
  [x => { x.loc.pathname = '/private-information'; }, 'path:mismatch'],
  [x => { x.loc.hash = '#/private-information'; }, 'hash:mismatch'],
  [x => { x.scripts.length = 0; }, 'build:script-missing'],
  [x => { x.scripts.push({ getAttribute: () => '/cloudphone/static/js/app.deadbeefdeadbeef.js' }); }, 'build:script-many'],
  [x => { x.scripts[0] = { getAttribute: () => '/cloudphone/static/js/app.js' }; }, 'build:script-missing'],
  [x => { x.scripts[0] = { getAttribute: () => 'https://evil.test/cloudphone/static/js/app.aaaa1111.js' }; }, 'build:script-missing'],
  [x => { x.root.__vue_app__ = null; }, 'app.vue:null'],
  [x => { x.router.currentRoute.value = undefined; }, 'router.value:undefined'],
  [x => { x.router.currentRoute.value.matched.length = 0; }, 'router.matched:0'],
  [x => { x.router.currentRoute.value.matched[0].instances.default = null; }, 'page.default:null'],
  [x => { x.wrap.parentElement = null; }, 'shell.wrap:parent'],
  [x => { x.stats.type.name = 'private-information'; }, 'performance.walk:not-found'],
  [x => { x.stats.el = null; }, 'performance.walk:dom-mismatch'],
  [x => { x.wraps.push(x.wrap); }, 'shell.wrap:many'],
  [x => { x.panels.push(x.stats.el); }, 'performance.dom:many'],
  [x => { x.panels[0].parentElement = x.root; }, 'performance.dom:detached'],
  [x => { x.page.subTree.dynamicChildren = [{ ...x.stats }]; }, 'performance.walk:ambiguous'],
  [x => { x.stats.component = { isMounted: true, subTree: { el: x.shell } }; }, 'performance.walk:conflict'],
  [x => { x.stats.component = { isMounted: true, isUnmounted: true }; }, 'performance.walk:unmounted'],
  [x => { x.page.subTree.dynamicChildren = Array.from({ length: 99 }, () => ({})); }, 'performance.walk:limit'],
  [x => { let n = x.page.subTree; for (let k = 0; k < 6; k++) { const c = {}; n.dynamicChildren = [c]; n = c; } }, 'performance.walk:limit'],
  [x => { x.videos.length = 0; }, 'video.count:0'], [x => { x.videos.push(x.video); }, 'video.count:many'],
  [x => { x.video.readyState = 1; }, 'video.readyState:1'], [x => { x.video.readyState = null; }, 'video.readyState:null'],
  [x => { x.stats.props['cloud-phone'] = null; }, 'player.ref:null'],
  [x => { x.player.open = 'private-information'; }, 'player.open:string'],
  [x => { Object.defineProperty(x.player, 'open', { get() { throw Error('private-information'); } }); }, 'player.open:throws'],
  [x => { x.player.disconnected = true; }, 'player.disconnected:true'],
  [x => { x.player.on = null; x.player.off = undefined; }, 'methods:send=function,on=null,off=undefined'],
  [x => { Object.defineProperty(x.player, 'off', { get() { throw Error('private-information'); } }); }, 'methods:send=function,on=function,off=throws'],
  [x => { x.player.sendClipboardText = 1; }, 'methods:send=number,on=function,off=function'], [() => {}, 'ready']
];
for (const [change, code] of diagCases) {
  const x = fixture(); change(x); const st = x.api.status();
  assert.equal(st.clipboardDiagnostic, code); assert.match(code, /^[a-zA-Z0-9_.:;=,-]{1,200}$/);
  assert.equal(x.player.eventNames().length, 0); assert.equal(x.sent.length, 0);
  if (!code.startsWith('methods:') && code !== 'ready') {
    assert.equal(st.capabilities.pasteText, false); assert.equal(st.capabilities.takeClipboardText, false);
  }
}
// A hoisted wrap VNode without an el, a relocated dynamic-only Performance VNode,
// duplicate graph edges/cycles, and unrelated props/component getters we must never read.
for (const normalized of [false, true]) {
  const x = fixture(); const foreign = { type: { name: 'Other' }, get props() { throw Error(); }, get component() { throw Error(); } };
  const stale = { type: { name: 'Performance' }, el: x.shell, get props() { throw Error(); } };
  x.page.subTree = { el: null, children: [{ el: null, children: [foreign, stale] }] };
  x.page.subTree.dynamicChildren = [x.stats, x.page.subTree, foreign, x.stats];
  x.stats.component = { isMounted: true, subTree: { el: x.panels[0] }, props: { cloudPhone: x.player } };
  if (normalized) { x.stats.el = null; x.stats.props = null; }
  assert.equal(x.api.status().clipboardDiagnostic, 'ready');
  assert.equal(x.api.pasteText('hoisted').sent, true);
  assert.equal(x.api.setClipboardActive(true).takeClipboardText, true);
  x.player.emit('ClipboardMessage', 'before drift'); x.panels[0] = { isConnected: true, parentElement: x.shell };
  assert.equal(x.api.takeClipboardText().ok, false); assert.equal(x.player.listenerCount('ClipboardMessage'), 0);
}
console.log('PASS: clipboard routing, bounded Vue/DOM identity, independent capabilities, trusted paste, echo, lifecycle, one-shot receive and safe diagnostics');
