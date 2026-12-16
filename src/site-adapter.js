/* Adapter for the verified Unicom H5 persistence and visibility-exit flow. */
(function () {
  'use strict';
  if (window.top !== window || location.origin !== 'https://uphone.wo-adv.cn') return;

  var storageKey = 'baseInfo';
  var keepaliveKey = '__ucClient_keepalive_v1';
  var maxTokenLength = 32768;
  var nativeOrientation = null;
  var orientationFacade = null;
  var orientationOverrideInstalled = false;
  var lastOrientation = null;
  try {
    nativeOrientation = screen.orientation || null;
    if (nativeOrientation) {
      orientationFacade = {};
      Object.defineProperties(orientationFacade, {
        type: { enumerable: true, get: function () { return window.__ucClientOrientationDefault === 'landscape' ? 'landscape-primary' : 'portrait-primary'; } },
        angle: { enumerable: true, get: function () { return window.__ucClientOrientationDefault === 'landscape' ? 90 : 0; } }
      });
      ['lock', 'unlock', 'addEventListener', 'removeEventListener', 'dispatchEvent'].forEach(function (name) {
        if (typeof nativeOrientation[name] === 'function') orientationFacade[name] = nativeOrientation[name].bind(nativeOrientation);
      });
      Object.defineProperty(screen, 'orientation', { configurable: true, enumerable: true, get: function () { return orientationFacade; } });
      orientationOverrideInstalled = screen.orientation === orientationFacade;
      lastOrientation = orientationFacade.type;
      window.addEventListener('resize', function () {
        var current = orientationFacade.type;
        if (current !== lastOrientation) {
          lastOrientation = current;
          try { orientationFacade.dispatchEvent(new Event('change')); } catch (_) {}
        }
      });
    }
  } catch (_) { orientationOverrideInstalled = false; }
  var eventTargetPrototype = EventTarget.prototype;
  var addEventListener = eventTargetPrototype.addEventListener;
  var removeEventListener = eventTargetPrototype.removeEventListener;
  var visibilityWrappers = new WeakMap();
  var visibilityGuardInstalled = false;
  var visibilityPatchInstalled = false;
  var visibilityHandler = null;
  var hiddenExitTimer = null;
  var pendingHiddenTimeout = false;
  try {
    eventTargetPrototype.addEventListener = function (type, listener, options) {
      if (this === window && type === 'visibilitychange' && typeof listener === 'function') {
        var wrapped = visibilityWrappers.get(listener);
        var source = wrapped ? '' : Function.prototype.toString.call(listener);
        if (wrapped || (source.indexOf('document.hidden') !== -1 &&
            source.indexOf('backgroundTimer') !== -1 &&
            source.indexOf('showHighPopup') !== -1)) {
          visibilityGuardInstalled = true;
          if (!wrapped) {
            wrapped = function (event) {
              if (!document.hidden) {
                if (hiddenExitTimer !== null) window.clearTimeout(hiddenExitTimer);
                hiddenExitTimer = null;
                pendingHiddenTimeout = false;
              }
              var previousTimeout = window.setTimeout;
              window.setTimeout = function (callback, delay) {
                if (this === window && document.hidden && Number(delay) === 30000 &&
                    typeof callback === 'function' && Function.prototype.toString.call(callback).indexOf('se()') !== -1) {
                  pendingHiddenTimeout = true;
                  if (hiddenExitTimer !== null) window.clearTimeout(hiddenExitTimer);
                  if (localStorage.getItem(keepaliveKey) === '1') { hiddenExitTimer = null; return 0; }
                  hiddenExitTimer = previousTimeout.apply(this, arguments);
                  return hiddenExitTimer;
                }
                return previousTimeout.apply(this, arguments);
              };
              try { return listener.call(this, event); }
              finally { window.setTimeout = previousTimeout; }
            };
            // Keep the identity across removals, once dispatches, and capture variants.
            // Native registration still owns duplicate suppression and all options.
            visibilityWrappers.set(listener, wrapped);
          }
          visibilityHandler = wrapped;
          return addEventListener.call(this, type, wrapped, options);
        }
      }
      return addEventListener.call(this, type, listener, options);
    };
    eventTargetPrototype.removeEventListener = function (type, listener, options) {
      var wrapped = this === window && type === 'visibilitychange' && listener && visibilityWrappers.get(listener);
      return removeEventListener.call(this, type, wrapped || listener, options);
    };
    visibilityPatchInstalled = true;
  } catch (_) {
    visibilityGuardInstalled = false;
  }
  function result(ok, extra) {
    var value = { ok: !!ok };
    if (extra) Object.keys(extra).forEach(function (key) { value[key] = extra[key]; });
    return value;
  }
  function readStore() {
    var raw = localStorage.getItem(storageKey);
    if (!raw) return { envelope: { data: {} }, state: {} };
    var envelope = JSON.parse(raw);
    if (!envelope || typeof envelope !== 'object' || Array.isArray(envelope) ||
        !envelope.data || typeof envelope.data !== 'object' || Array.isArray(envelope.data)) {
      throw new Error('Stored baseInfo format is not recognized.');
    }
    return { envelope: envelope, state: envelope.data };
  }
  // Clipboard is opt-in and document-local. This lookup is specific to the audited
  // app.16ba2879... / route chunk 1655. Do not search component trees or globals.
  // Only fixed labels, types, booleans and bounded counts may reach the status dialog.
  function clipKind(v) { return v === null ? 'null' : typeof v === 'boolean' ? (v ? 'true' : 'false') : typeof v; }
  function clipCount(n) { return n === 0 ? '0' : n === 1 ? '1' : 'many'; }
  function clipboardTarget(capabilityOnly, diag) {
    var stage = 'path';
    function fail(detail) { if (diag) diag.code = stage + ':' + detail; return null; }
    try {
      if (!/^\/cloudphone\/?$/.test(location.pathname)) return fail('mismatch');
      stage = 'hash'; if (!/^#\/phone(?:\?|$)/.test(location.hash)) return fail('mismatch');
      stage = 'visibility'; if (document.visibilityState !== 'visible') return fail('not-visible');
      stage = 'focus'; if (!capabilityOnly && !document.hasFocus()) return fail('false');
      stage = 'build';
      // The official bundle name carries a per-release hash; require exactly one
      // app.<hash>.js under the official path instead of pinning one build.
      var appBundles = 0, scripts = document.querySelectorAll('script[src]');
      for (var si = 0; si < scripts.length; si++) {
        var src = scripts[si].getAttribute ? scripts[si].getAttribute('src') : scripts[si].src;
        if (typeof src === 'string' && /^\/cloudphone\/static\/js\/app\.[0-9a-f]{8,64}\.js$/.test(src)) appBundles++;
      }
      if (appBundles !== 1) return fail(appBundles === 0 ? 'script-missing' : 'script-many');
      stage = 'app.root'; var root = document.getElementById('app'); if (!root) return fail(clipKind(root));
      stage = 'app.vue'; var app = root.__vue_app__; if (!app) return fail(clipKind(app));
      stage = 'router.config'; var config = app.config; if (!config) return fail(clipKind(config));
      stage = 'router.globals'; var globals = config.globalProperties; if (!globals) return fail(clipKind(globals));
      stage = 'router.instance'; var router = globals.$router; if (!router) return fail(clipKind(router));
      stage = 'router.current'; var ref = router.currentRoute; if (!ref) return fail(clipKind(ref));
      stage = 'router.value'; var route = ref.value; if (!route) return fail(clipKind(route));
      stage = 'router.path'; if (route.path !== '/phone') return fail('mismatch-' + clipKind(route.path));
      stage = 'router.name'; if (route.name !== 'phone') return fail('mismatch-' + clipKind(route.name));
      stage = 'router.matched'; var records = route.matched;
      if (!Array.isArray(records)) return fail(clipKind(records));
      if (records.length !== 1) return fail(clipCount(records.length));
      stage = 'router.record'; var record = records[0]; if (!record) return fail(clipKind(record));
      if (record.path !== '/phone' || record.name !== 'phone') return fail('mismatch');
      stage = 'page.instances'; var instances = record.instances; if (!instances) return fail(clipKind(instances));
      stage = 'page.default'; var proxy = instances.default; if (!proxy) return fail(clipKind(proxy));
      stage = 'page.instance'; var page = proxy.$; if (!page) return fail(clipKind(page));
      stage = 'page.mounted'; if (!page.isMounted || page.isUnmounted) return fail('mounted=' + clipKind(page.isMounted) + ',unmounted=' + clipKind(page.isUnmounted));
      stage = 'page.type'; if (!page.type || page.type.name !== 'CloudPhone') return fail('mismatch-' + clipKind(page.type && page.type.name));
      stage = 'shell.container'; if (app._container !== root) return fail('mismatch');
      stage = 'shell.wrap'; var wraps = root.querySelectorAll('#video-wrap.video-wrap');
      if (wraps.length !== 1) return fail(clipCount(wraps.length));
      var wrap = wraps[0], shell = wrap.parentElement;
      if (!wrap.isConnected) return fail('detached');
      if (!shell || !shell.matches('.page')) return fail('parent');
      stage = 'performance.dom'; var panels = shell.querySelectorAll(':scope > .stats-performance');
      if (panels.length !== 1) return fail(clipCount(panels.length));
      var panel = panels[0]; if (!panel.isConnected || panel.parentElement !== shell) return fail('detached');
      // Fragment/hoisted vnode.el can be null. Search only child arrays of the
      // current CloudPhone render; never enter another component's render tree or slots.
      stage = 'performance.walk'; var subtree = page.subTree;
      if (!subtree || typeof subtree !== 'object') return fail(clipKind(subtree));
      var queue = [subtree], depths = [0], seen = new Set(queue), stats = null, mounted = null, named = false;
      for (var i = 0; i < queue.length; i++) {
        var node = queue[i], depth = depths[i];
        if (node.type && node.type.name === 'Performance') {
          named = true;
          var component = node.component, direct = node.el;
          var live = component && component.isMounted === true && !component.isUnmounted;
          var rendered = live && component.subTree && component.subTree.el;
          if (direct === panel || rendered === panel) {
            if (component && !live) return fail('unmounted');
            if ((direct != null && direct !== panel) || (rendered && rendered !== panel)) return fail('conflict');
            if (stats) return fail('ambiguous');
            stats = node; mounted = live ? component : null;
          }
        }
        var branches = [node.children, node.dynamicChildren];
        for (var b = 0; b < branches.length; b++) {
          var children = branches[b]; if (!Array.isArray(children)) continue;
          if (children.length > 100) return fail('limit');
          for (var j = 0; j < children.length; j++) {
            var child = children[j]; if (!child || typeof child !== 'object' || seen.has(child)) continue;
            if (seen.size >= 100 || depth >= 5) return fail('limit');
            seen.add(child); queue.push(child); depths.push(depth + 1);
          }
        }
      }
      if (!stats) return fail(named ? 'dom-mismatch' : 'not-found');
      stage = 'video.count'; var videos = document.querySelectorAll('#video-wrap.video-wrap > video#video.phone-video[data-v-video123]');
      if (videos.length !== 1) return fail(clipCount(videos.length));
      stage = 'video.parent'; if (videos[0].parentElement !== wrap) return fail('mismatch');
      stage = 'video.readyState'; var ready = videos[0].readyState;
      if (ready !== 2 && ready !== 3 && ready !== 4) return fail(ready === 0 ? '0' : ready === 1 ? '1' : clipKind(ready));
      stage = 'performance.props'; var props = stats.props;
      var player = props && props['cloud-phone'];
      // Normalized prop on this exact mounted Performance instance, only if the
      // raw VNode prop is absent. An explicit null/invalid ref stays unsupported.
      if (player === undefined || props == null) {
        if (mounted && mounted.subTree && mounted.subTree.el === panel && mounted.props) player = mounted.props.cloudPhone;
      }
      stage = 'player.ref'; if (player === null || typeof player !== 'object') return fail(clipKind(player));
      stage = 'player.open'; var open = player.open; if (open !== true) return fail(clipKind(open));
      stage = 'player.disconnected'; var disconnected = player.disconnected; if (disconnected !== false) return fail(clipKind(disconnected));
      if (diag) diag.code = 'ready';
      return { player: player, route: route, wrap: wrap, video: videos[0] };
    } catch (_) { return fail('throws'); } // Never include an exception message, URL or property value.
  }
  function clipboardCaps(target, diag) {
    var p = target && target.player;
    function method(key) { try { return clipKind(p[key]); } catch (_) { return 'throws'; } }
    if (!p) return { pasteText: false, takeClipboardText: false };
    var send = method('sendClipboardText'), on = method('on'), off = method('off');
    if (diag && (send !== 'function' || on !== 'function' || off !== 'function'))
      diag.code = 'methods:send=' + send + ',on=' + on + ',off=' + off;
    return { pasteText: send === 'function', takeClipboardText: on === 'function' && off === 'function' };
  }
  var clipboardSession = null, pointerHit = null, clipLimit = 32768;
  function clipPost(type) {
    try { window.chrome.webview.postMessage(type === 'uc-clipboard-ready' ? { type: type } : { type: type, ok: true }); } catch (_) {}
  }
  function clearClip(s) {
    if (s.timer != null) window.clearTimeout(s.timer);
    s.timer = null; s.echo = '';
  }
  // Short-lived equality hint only (not authentication). Do not retain the taken
  // or sent clipboard body alongside a new inbound value.
  function echoTag(text) {
    var a = 2166136261, b = 5381;
    for (var i = 0; i < text.length; i++) {
      var unit = text.charCodeAt(i);
      a = Math.imul(a ^ unit, 16777619); b = Math.imul(b, 33) ^ unit;
    }
    return text.length + ':' + a + ':' + b;
  }
  function rememberEcho(s, text) {
    clearClip(s); s.echo = echoTag(text);
    s.timer = window.setTimeout(function () { clearClip(s); }, 2000);
  }
  function stopClip() {
    var s = clipboardSession;
    pointerHit = null;
    if (!s) return;
    clipboardSession = null; clearClip(s); s.pending = '';
    s.handlers.forEach(function (pair) { try { s.player.off(pair[0], pair[1]); } catch (_) {} });
    s.handlers.length = 0;
  }
  function currentClip() {
    var s = clipboardSession;
    if (!s) return null;
    var t = clipboardTarget();
    if (t && t.player === s.player && t.route === s.route && t.video === s.video && t.wrap === s.wrap) return s;
    stopClip(); return null;
  }
  function openClipRoom(roomUrl) {
    if (typeof roomUrl !== 'string' || roomUrl.length > 2048) return result(false, { code: 'invalid_url' });
    var target;
    try { target = new URL(roomUrl); } catch (_) { return result(false, { code: 'invalid_url' }); }
    if (target.protocol !== 'https:' || target.hostname !== '88.5aos.com' || target.port ||
        target.pathname !== '/' || target.username || target.password || target.hash ||
        target.searchParams.toString().indexOf('room=') !== 0 || target.searchParams.toString().indexOf('&') !== -1 ||
        target.searchParams.get('room') === null || target.searchParams.get('room').length < 1 ||
        target.searchParams.get('room').length > 64 || target.searchParams.get('room').trim() !== target.searchParams.get('room')) return result(false, { code: 'invalid_url' });
    var t = clipboardTarget(false);
    if (!t || !t.player || typeof t.player.sendOpenBrowserMessage !== 'function') return result(false, { unsupported: true });
    try { t.player.sendOpenBrowserMessage(target.href); return result(true, { opened: true }); }
    catch (_) { return result(false, { code: 'send_failed' }); }
  }
  function validClip(text) {
    if (typeof text !== 'string' || !text.length || text.length > clipLimit || text.indexOf('\0') !== -1) return false;
    // The Windows text format is NUL-terminated UTF-16. Never silently truncate or replace data.
    for (var i = 0; i < text.length; i++) {
      var c = text.charCodeAt(i);
      if (c >= 0xd800 && c <= 0xdbff) {
        if (++i >= text.length || text.charCodeAt(i) < 0xdc00 || text.charCodeAt(i) > 0xdfff) return false;
      } else if (c >= 0xdc00 && c <= 0xdfff) return false;
    }
    return true;
  }
  function pasteText(text) {
    if (!validClip(text)) return result(false, { code: 'invalid_text' });
    var s = currentClip(), t = s || clipboardTarget();
    if (!clipboardCaps(t).pasteText) return result(false, { unsupported: true });
    if (s && (s.pending === text || s.echo === echoTag(text))) return result(true, { sent: false });
    if (s) rememberEcho(s, text); // before potentially synchronous SDK echo
    try { t.player.sendClipboardText(text); return result(true, { sent: true }); }
    catch (_) { if (s) clearClip(s); return result(false, { code: 'send_failed' }); }
  }
  function takeClipboardText() {
    var s = currentClip();
    if (!s || !s.pending) return { ok: false, text: '' };
    var text = s.pending; s.pending = ''; rememberEcho(s, text);
    return { ok: true, text: text };
  }
  function setClipboardActive(active) {
    if (active !== true) { stopClip(); return result(active === false, { active: false }); }
    var s = currentClip();
    if (!s) {
      var t = clipboardTarget(), caps = clipboardCaps(t);
      if (!caps.pasteText && !caps.takeClipboardText) return result(false, { active: false, unsupported: true });
      s = clipboardSession = t; s.handlers = []; s.pending = ''; s.echo = ''; s.timer = null; s.receive = false;
      function listen(name, fn) { s.handlers.push([name, fn]); s.player.on(name, fn); }
      if (caps.takeClipboardText) try {
        ['Disconnected', 'Close', 'Relink', 'Timeout', 'Error'].forEach(function (name) {
          listen(name, function () { if (clipboardSession === s) stopClip(); });
        });
        listen('ClipboardMessage', function (text) {
          if (clipboardSession !== s || currentClip() !== s) return;
          if (!validClip(text)) { s.pending = ''; return; }
          if (s.echo === echoTag(text) || s.pending === text) return;
          var notify = !s.pending;
          s.pending = text;
          if (notify) clipPost('uc-clipboard-ready');
        });
        s.receive = true;
      } catch (_) {
        // A failed event subscription must not disable an independent send method.
        stopClip();
        if (!caps.pasteText) return result(false, { active: false, unsupported: true });
        clipboardSession = { player: t.player, video: t.video, wrap: t.wrap, route: t.route, handlers: [], pending: '', echo: '', receive: false };
        return result(true, { active: true, pasteText: true, takeClipboardText: false });
      }
    }
    return result(true, { active: true, pasteText: clipboardCaps(s).pasteText, takeClipboardText: s.receive });
  }
  ['blur', 'pagehide', 'hashchange', 'popstate'].forEach(function (name) { window.addEventListener(name, stopClip); });
  document.addEventListener('visibilitychange', function () { if (document.visibilityState !== 'visible') stopClip(); });
  function editable(el) { return !!el && (el.isContentEditable || !!(el.closest && el.closest('input, textarea, select, [role="textbox"]'))); }
  // Video is not normally focusable. For a body-targeted paste require a previous
  // trusted click on this video AND a fresh hit-test (a popup may now cover it).
  document.addEventListener('pointerdown', function (e) {
    if (!e.isTrusted) return;
    pointerHit = null;
    if (!e.target.matches || !e.target.matches('video#video.phone-video[data-v-video123]')) return;
    var t = clipboardTarget();
    if (t && t.video === e.target) pointerHit = { video: t.video, route: t.route, x: e.clientX, y: e.clientY };
  }, true);
  document.addEventListener('paste', function (e) {
    if (!e.isTrusted || !e.cancelable || e.defaultPrevented || editable(e.target) || editable(document.activeElement)) return;
    var s = currentClip() || clipboardTarget();
    if (!clipboardCaps(s).pasteText) return;
    if (e.target !== s.video && e.target !== s.wrap && !((e.target === document.body || e.target === document.documentElement) &&
        pointerHit && pointerHit.video === s.video && pointerHit.route === s.route &&
        document.elementFromPoint(pointerHit.x, pointerHit.y) === s.video)) return;
    var text;
    try { text = e.clipboardData.getData('text/plain'); } catch (_) { return; }
    if (pasteText(text).ok) { e.preventDefault(); clipPost('uc-clipboard-paste'); }
  }, true);
  window.__ucClient = Object.freeze({
    openClipRoom: openClipRoom,
    setOrientation: function (landscape) {
      if (typeof landscape !== 'boolean' || !orientationFacade || !orientationOverrideInstalled) return result(false, { unsupported: true, message: 'Screen orientation cannot be synchronized.' });
      var next = landscape ? 'landscape' : 'portrait';
      if (window.__ucClientOrientationDefault === next) return result(true, { type: orientationFacade.type, angle: orientationFacade.angle });
      window.__ucClientOrientationDefault = next;
      lastOrientation = orientationFacade.type;
      try { orientationFacade.dispatchEvent(new Event('change')); }
      catch (_) { return result(false, { message: 'Screen orientation event could not be dispatched.' }); }
      return result(true, { type: orientationFacade.type, angle: orientationFacade.angle });
    },
    status: function () {
      var present = false;
      var keepaliveEnabled = false;
      var remoteResolution = false;
      var route = String(location.hash || '').replace(/^#/, '').split('?')[0];
      var onHome = route === '/home';
      var onPhone = route === '/phone';
      try { present = !!readStore().state.token; } catch (_) {}
      try { keepaliveEnabled = localStorage.getItem(keepaliveKey) === '1'; } catch (_) {}
      try { remoteResolution = onPhone && !!document.querySelector('.video-wrap') && !!document.querySelector('.float-btn'); } catch (_) {}
      var orientation = null;
      var viewport = null;
      var playerView = null;
      var playerControls = null;
      var navigationArea = null;
      var selectedResolution = null;
      try {
      var effectiveOrientation = screen.orientation;
      orientation = effectiveOrientation ? { type: effectiveOrientation.type, angle: effectiveOrientation.angle, overrideInstalled: orientationOverrideInstalled, sameAsFacade: effectiveOrientation === orientationFacade, nativeType: nativeOrientation ? nativeOrientation.type : null, nativeAngle: nativeOrientation ? nativeOrientation.angle : null, userAgent: navigator.userAgent, mobileUa: /Android|iPhone|iPad|iPod|Mobile/i.test(navigator.userAgent) } : null;
      viewport = { width: window.innerWidth, height: window.innerHeight, screenWidth: screen.width, screenHeight: screen.height, devicePixelRatio: window.devicePixelRatio };
        var video = document.querySelector('.video-wrap video');
        var videoRect = video && video.getBoundingClientRect();
        var player = document.querySelector('.video-wrap');
        var playerRect = player && player.getBoundingClientRect();
        var videoChain = [];
        for (var node = video, depth = 0; node && depth < 6; node = node.parentElement, depth++) {
          var rect = node.getBoundingClientRect();
          var style = getComputedStyle(node);
          videoChain.push({ tag: node.tagName, id: node.id || '', className: typeof node.className === 'string' ? node.className : '', rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height }, transform: style.transform, transformOrigin: style.transformOrigin, objectFit: style.objectFit });
        }
        var selectedOption = Array.prototype.filter.call(document.querySelectorAll('.switch-btn.switch-select'), function (el) {
          return ['自适应屏幕', '720x1280', '1080x1920'].indexOf(String(el.textContent || '').trim()) >= 0;
        });
        selectedResolution = selectedOption.length === 1 ? String(selectedOption[0].textContent || '').trim() : null;
      var docEl = document.documentElement;
      var navWrap = document.querySelector('.nav-wrap');
      var navRect = navWrap && navWrap.getBoundingClientRect();
      var navStyle = navWrap && getComputedStyle(navWrap);
      var webviewInsets = { innerHeight: window.innerHeight, clientHeight: docEl ? docEl.clientHeight : null, scrollHeight: docEl ? docEl.scrollHeight : null, bottomInset: docEl ? window.innerHeight - docEl.clientHeight : null };
      if (navRect) {
        navigationArea = { viewportHeight: window.innerHeight, documentClientHeight: docEl ? docEl.clientHeight : null, documentScrollHeight: docEl ? docEl.scrollHeight : null, documentBottomInset: webviewInsets.bottomInset, navWrap: { rect: { x: navRect.x, y: navRect.y, width: navRect.width, height: navRect.height, top: navRect.top, bottom: navRect.bottom }, position: navStyle.position, height: navStyle.height, bottom: navStyle.bottom, paddingBottom: navStyle.paddingBottom, marginBottom: navStyle.marginBottom, overflow: navStyle.overflow }, controls: Array.prototype.slice.call(navWrap.querySelectorAll('.nav-item')).map(function (el) { var r = el.getBoundingClientRect(); var s = getComputedStyle(el); return { rect: { x: r.x, y: r.y, width: r.width, height: r.height, bottom: r.bottom }, position: s.position, marginBottom: s.marginBottom }; }) };
      }
      var navCandidates = Array.prototype.slice.call(document.querySelectorAll('.float-btn, .float-btn *, [class*=nav], [class*=bottom]'));
      var nav = navCandidates.filter(function (el) { var text = String(el.innerText || el.getAttribute('aria-label') || ''); return /主页|返回|菜单|home|back/i.test(text) && el.getBoundingClientRect().height > 0; });
      if (!navigationArea && nav.length) {
          var navRects = nav.slice(0, 8).map(function (el) { var r = el.getBoundingClientRect(); var s = getComputedStyle(el); return { tag: el.tagName, className: typeof el.className === 'string' ? el.className : '', text: String(el.innerText || el.getAttribute('aria-label') || '').slice(0, 24), rect: { x: r.x, y: r.y, width: r.width, height: r.height, bottom: r.bottom }, marginBottom: s.marginBottom, paddingBottom: s.paddingBottom, position: s.position }; });
          navigationArea = { viewportHeight: window.innerHeight, scrollHeight: docEl ? docEl.scrollHeight : null, candidates: navRects, webviewInsets: webviewInsets };
      }
        var controls = document.querySelector('.float-btn');
        if (controls) {
          var controlRect = controls.getBoundingClientRect();
          var style = getComputedStyle(controls);
          playerControls = { rect: { x: controlRect.x, y: controlRect.y, width: controlRect.width, height: controlRect.height, bottom: controlRect.bottom }, display: style.display, visibility: style.visibility, position: style.position, overflow: style.overflow, childCount: controls.children.length };
        }
        playerView = videoRect ? { videoWidth: video.videoWidth, videoHeight: video.videoHeight, rect: { x: videoRect.x, y: videoRect.y, width: videoRect.width, height: videoRect.height, bottom: videoRect.bottom }, transform: getComputedStyle(video).transform, landscapeClass: !!(player && player.classList.contains('mobile-landscape')), chain: videoChain } : playerRect ? { playerRect: { x: playerRect.x, y: playerRect.y, width: playerRect.width, height: playerRect.height }, landscapeClass: player.classList.contains('mobile-landscape'), chain: videoChain } : null;
      } catch (_) {}
      var diagnostic = { code: 'ready' }, activeClip = currentClip();
      var clipTarget = activeClip || clipboardTarget(true, diagnostic);
      var clipCaps = clipboardCaps(clipTarget, diagnostic);
      if (activeClip && !activeClip.receive && clipCaps.takeClipboardText) {
        clipCaps.takeClipboardText = false; diagnostic.code = 'subscription:not-active';
      }
      return result(true, {
        adapter: 'h5-baseInfo-v1',
        clipboardDiagnostic: diagnostic.code,
          orientation: orientation,
          orientationOverride: orientationOverrideInstalled,
          orientationSupported: orientationOverrideInstalled,
          requestedLandscape: !!orientationFacade && orientationFacade.type.indexOf('landscape') === 0,
          viewport: viewport,
        playerView: playerView,
        playerControls: playerControls,
        navigationArea: navigationArea,
        tokenPresent: present,
        keepaliveEnabled: keepaliveEnabled,
        phoneConnected: onPhone ? true : null,
        remoteResolution: remoteResolution,
        selectedResolution: selectedResolution,
        capabilities: {
          tokenImport: true,
          tokenExport: true,
          keepalive: visibilityPatchInstalled && visibilityGuardInstalled,
          remoteResolution: onPhone && remoteResolution,
          pasteText: clipCaps.pasteText,
          takeClipboardText: clipCaps.takeClipboardText,
          openClipRoom: (function () { try { return !!clipTarget && !!clipTarget.player && typeof clipTarget.player.sendOpenBrowserMessage === 'function'; } catch (_) { return false; } })(),
          safeRefresh: false
        }
      });
    },
    setKeepalive: function (enabled) {
      if (!visibilityPatchInstalled) return result(false, { unsupported: true });
      try {
        localStorage.setItem(keepaliveKey, enabled ? '1' : '0');
        if (enabled && hiddenExitTimer !== null) {
          window.clearTimeout(hiddenExitTimer);
          hiddenExitTimer = null;
        }
        if (document.hidden && visibilityHandler && pendingHiddenTimeout) visibilityHandler.call(window, new Event('visibilitychange'));
        if (!enabled) pendingHiddenTimeout = false;
        return result(true, { enabled: !!enabled });
      } catch (_) { return result(false, { message: 'Keepalive preference could not be stored.' }); }
    },

    importToken: function (token) {
      if (typeof token !== 'string') return result(false, { message: 'Token must be text.' });
      token = token.trim();
      if (!token || token.length > maxTokenLength || /[\u0000-\u001f\u007f\s]/.test(token)) {
        return result(false, { code: 'invalid_token', message: 'Token is empty, too long, or contains whitespace/control characters.' });
      }
      var parts = token.split('.');
      if (parts.length !== 3 || parts.some(function (part) { return !part || !/^[A-Za-z0-9_-]+$/.test(part); }))
        return result(false, { code: 'invalid_token', message: 'Token must be a compact three-part JWT.' });
      try {
        var payload = parts[1].replace(/-/g, '+').replace(/_/g, '/');
        payload += new Array((4 - payload.length % 4) % 4 + 1).join('=');
        var claims = JSON.parse(decodeURIComponent(escape(atob(payload))));
        if (!claims || typeof claims !== 'object' || Array.isArray(claims)) throw new Error('invalid');
      } catch (_) { return result(false, { code: 'invalid_token', message: 'JWT payload is malformed.' }); }
      try {
        var current = readStore();
        current.state.token = token;
        current.envelope.data = current.state;
        localStorage.setItem(storageKey, JSON.stringify(current.envelope));
        return result(true, { stored: true, key: storageKey });
      } catch (_) {
        return result(false, { message: 'The H5 token store could not be updated.' });
      }
    },
    getToken: function () {
      try {
        var token = readStore().state.token;
        return typeof token === 'string' && token.length > 0 && token.length <= maxTokenLength
          ? result(true, { token: token, key: storageKey })
          : result(false, { message: 'No token is stored for this profile.' });
      } catch (_) { return result(false, { message: 'The H5 token store format is not recognized.' }); }
    },
    setResolution: function (height) {
      if (String(location.hash || '').indexOf('#/phone') !== 0) return result(false, { unsupported: true, message: 'Cloud phone page is not active.' });
      var root = document.querySelector('.video-wrap');
      var floatButton = document.querySelector('.float-btn');
      if (!root || !floatButton) return result(false, { unsupported: true, message: 'Official player controls are not available.' });
      var options = { 0: '自适应屏幕', 1280: '720x1280', 1920: '1080x1920' };
      var label = options[height];
      if (!label) return result(false, { message: 'Unsupported resolution preset.' });
      var labelFor = function (h) { return options[h]; };
      var isApplied = function () {
        var selected = Array.prototype.filter.call(document.querySelectorAll('.switch-btn.switch-select'), function (el) {
          return labelFor(Number(height)) === String(el.textContent || '').trim();
        });
        return selected.length === 1;
      };
      var openMenu = function () {
        if (!document.querySelector('.popup-layout')) return false;
        var tabs = Array.prototype.filter.call(document.querySelectorAll('.switch-btn'), function (el) {
          return ['云机设置', '云机列表'].indexOf(String(el.textContent || '').trim()) >= 0;
        });
        var settings = tabs.filter(function (el) { return String(el.textContent || '').trim() === '云机设置'; });
        var lists = tabs.filter(function (el) { return String(el.textContent || '').trim() === '云机列表'; });
        if (settings.length !== 1 || lists.length !== 1) return false;
        if (settings[0].classList && !settings[0].classList.contains('btn-selected')) settings[0].click();
        return true;
      };
      var openedByUs = !document.querySelector('.popup-layout');
      var nextFrame = function (callback) {
        if (typeof window.requestAnimationFrame === 'function') window.requestAnimationFrame(callback);
        else window.setTimeout(callback, 50);
      };
      var closeIfOpened = function () {
        if (openedByUs) {
          var overlays = document.querySelectorAll('.popup-layout');
          if (overlays.length === 1) overlays[0].click();
        }
      };
      return new Promise(function (resolve) {
        if (openedByUs) floatButton.click();
        nextFrame(function () {
          if (!openMenu()) { closeIfOpened(); resolve(result(false, { unsupported: true, message: 'Cannot uniquely locate the official phone settings.' })); return; }
          nextFrame(function () {
            var matches = Array.prototype.filter.call(document.querySelectorAll('.switch-btn'), function (el) {
              return String(el.textContent || '').trim() === label;
            });
            if (matches.length !== 1) { closeIfOpened(); resolve(result(false, { unsupported: true, message: 'Cannot uniquely locate the official resolution option.' })); return; }
            if (!isApplied()) matches[0].click();
            nextFrame(function () {
              var applied = isApplied();
              closeIfOpened();
              resolve(applied ? result(true, { selected: label, height: Number(height) }) : result(false, { message: 'The official page did not show the selected resolution.' }));
            });
          });
        });
      });
    },
    getResolution: function () {
      if (String(location.hash || '').indexOf('#/phone') !== 0 || !document.querySelector('.video-wrap')) return result(false, { unsupported: true });
      var candidates = Array.prototype.filter.call(document.querySelectorAll('.switch-btn.switch-select'), function (el) {
        return ['自适应屏幕', '720x1280', '1080x1920'].indexOf(String(el.textContent || '').trim()) >= 0;
      });
      return candidates.length === 1 ? result(true, { selected: String(candidates[0].textContent).trim() }) : result(false, { unsupported: true });
    },
    setClipboardActive: setClipboardActive,
    pasteText: pasteText,
    takeClipboardText: takeClipboardText
  });
})();
