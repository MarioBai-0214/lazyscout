using System.Globalization;
using System.Text;

namespace LazyScout.Core;

public static class WebScripts
{
    /// <summary>
    /// Mute guard injected at document start: initializes muted state, recursively scans document and
    /// open Shadow DOM roots, binds play/playing/loadedmetadata/volumechange listeners, and auto-lifts
    /// muted players with volume = 0 back to volume 1.0 when sound is enabled.
    /// </summary>
    public static string MuteScript { get; } = """
(function () {
  if (typeof window.__stealthMuted === 'undefined') {
    window.__stealthMuted = true;
  }
  var applying = 0;

  function isMedia(el) {
    try {
      if (!el || !el.tagName) return false;
      var tag = String(el.tagName).toUpperCase();
      return tag === 'VIDEO' || tag === 'AUDIO';
    } catch (e) { return false; }
  }

  function bindRoot(root) {
    if (!root || root.__stealthMuteRootBound) return;
    root.__stealthMuteRootBound = true;
    try {
      root.addEventListener('play', onMuteEvent, true);
      root.addEventListener('playing', onMuteEvent, true);
      root.addEventListener('loadedmetadata', onMuteEvent, true);
      root.addEventListener('volumechange', onMuteEvent, true);
    } catch (e) {}
    try {
      if (muteObserver && root !== document && root.nodeType === 11) {
        muteObserver.observe(root, { childList: true, subtree: true });
      }
    } catch (e) {}
  }

  function collectMedia(root, out, depth) {
    out = out || [];
    depth = depth || 0;
    if (!root || depth > 10) return out;
    bindRoot(root);
    try {
      var media = root.querySelectorAll ? root.querySelectorAll('video,audio') : [];
      for (var i = 0; i < media.length; i++) {
        var el = media[i];
        if (el && out.indexOf(el) === -1) {
          out.push(el);
          bindRoot(el);
        }
      }
      var all = root.querySelectorAll ? root.querySelectorAll('*') : [];
      for (var k = 0; k < all.length; k++) {
        var node = all[k];
        if (node && node.shadowRoot) {
          collectMedia(node.shadowRoot, out, depth + 1);
        }
      }
    } catch (e) {}
    return out;
  }

  function enforceOnElement(el, mutedFlag) {
    if (!isMedia(el)) return;
    if (mutedFlag) {
      if (!el.muted) {
        try { el.muted = true; } catch (e) {}
      }
    } else {
      if (!(el.volume > 0)) {
        try { el.volume = 1.0; } catch (e) {}
      }
      if (el.muted) {
        try { el.muted = false; } catch (e) {}
      }
    }
  }

  function onMuteEvent(event) {
    try {
      if (!event || event.__stealthMuteHandled) return;
      event.__stealthMuteHandled = true;
      var el = event.target;
      if (!isMedia(el)) return;
      if (applying > 0) return;
      var mutedFlag = window.__stealthMuted !== false;
      if (event.type === 'volumechange') {
        if (mutedFlag) {
          if (!el.muted) { try { el.muted = true; } catch (e) {} }
        } else if (el.muted) {
          try { el.muted = false; } catch (e) {}
          if (!(el.volume > 0)) { try { el.volume = 1.0; } catch (e) {} }
        }
        return;
      }
      window.__stealthApplyMute(mutedFlag);
    } catch (e) {}
  }

  window.__stealthCollectMedia = function (root) {
    return collectMedia(root || document, [], 0);
  };

  window.__stealthApplyMute = function (mutedFlag) {
    var flag = (mutedFlag === true || mutedFlag === 1 || mutedFlag === 'true' || mutedFlag === '1');
    window.__stealthMuted = flag;
    if (applying > 0) return flag;
    applying++;
    try {
      var list = collectMedia(document, [], 0);
      for (var i = 0; i < list.length; i++) {
        enforceOnElement(list[i], flag);
      }
    } finally {
      applying--;
    }
    return flag;
  };

  var muteObserver = null;
  var muteScanTimer = null;
  var pendingMuteNodes = [];
  function scanAddedNode(node, depth, mutedFlag) {
    if (!node || depth > 10) return;
    if (isMedia(node)) {
      bindRoot(node);
      enforceOnElement(node, mutedFlag);
    }
    try {
      if (node.shadowRoot) {
        bindRoot(node.shadowRoot);
        var shadowList = collectMedia(node.shadowRoot, [], depth + 1);
        for (var s = 0; s < shadowList.length; s++) enforceOnElement(shadowList[s], mutedFlag);
      }
    } catch (e) {}
    try {
      var children = node.children || [];
      for (var c = 0; c < children.length; c++) scanAddedNode(children[c], depth + 1, mutedFlag);
    } catch (e) {}
  }
  function queueMuteScan(nodes) {
    if (!nodes || !nodes.length) return;
    for (var i = 0; i < nodes.length; i++) {
      var n = nodes[i];
      if (n && pendingMuteNodes.indexOf(n) === -1) pendingMuteNodes.push(n);
    }
    if (muteScanTimer !== null) return;
    muteScanTimer = setTimeout(function () {
      muteScanTimer = null;
      var list = pendingMuteNodes;
      pendingMuteNodes = [];
      if (applying > 0) {
        queueMuteScan(list);
        return;
      }
      applying++;
      try {
        var flag = window.__stealthMuted !== false;
        for (var j = 0; j < list.length; j++) scanAddedNode(list[j], 0, flag);
      } finally {
        applying--;
      }
    }, 120);
  }
  function startMuteObserver() {
    if (muteObserver || typeof MutationObserver === 'undefined') return;
    try {
      muteObserver = new MutationObserver(function (records) {
        var added = [];
        for (var i = 0; i < records.length; i++) {
          var r = records[i];
          if (!r || r.type !== 'childList' || !r.addedNodes) continue;
          for (var k = 0; k < r.addedNodes.length; k++) {
            var node = r.addedNodes[k];
            if (node && node.nodeType === 1) added.push(node);
          }
        }
        if (added.length) queueMuteScan(added);
      });
      var root = document.documentElement || document;
      muteObserver.observe(root, { childList: true, subtree: true });
    } catch (e) { muteObserver = null; }
  }

  startMuteObserver();
  bindRoot(document);
  try {
    var initialMuted = window.__stealthMuted !== false;
    var initList = collectMedia(document, [], 0);
    for (var j = 0; j < initList.length; j++) {
      enforceOnElement(initList[j], initialMuted);
    }
  } catch (e) {}
})();
""";

    /// <summary>
    /// Magic cloth sketch layer: 3-stage SVG filter (luminance feColorMatrix -> 3x3 Laplacian
    /// feConvolveMatrix -1 -1 -1 -1 8 -1 -1 -1 -1 -> alpha feColorMatrix) plus feImage/feComposite
    /// spatial card mimicry using x="0%" y="0%" width="100%" height="100%".
    /// </summary>
    public static string GhostScript { get; } = """
(function () {
  var styleId = 'stealth-ghost-style';
  var svgId = 'stealth-ghost-svg';
  function ensureStyle() {
    if (document.getElementById(styleId)) return;
    var style = document.createElement('style');
    style.id = styleId;
    style.textContent =
      'html.stealth-ghost, html.stealth-ghost body { background: transparent !important; background-color: transparent !important; }' +
      'html.stealth-ghost * { background-color: transparent !important; background-image: none !important; box-shadow: none !important; text-shadow: none !important; }' +
      'html.stealth-ghost *, html.stealth-ghost *::before, html.stealth-ghost *::after { animation: none !important; transition: none !important; }' +
      'html.stealth-ghost body { filter: url(#stealth-ghost-filter) !important; -webkit-filter: url(#stealth-ghost-filter) !important; will-change: filter; }' +
      // 视频智能聚焦时：去掉 body 滤镜与 will-change，避免 CSS 规范把 body 变成 position:fixed 的包含块导致视频飞回页面顶部；同时隐藏 body 下一切非目标元素，只让线稿画布/目标视频铺满视口，与灰度隐身模式 100% 对齐
      'html.stealth-ghost.stealth-focus-video body { filter: none !important; -webkit-filter: none !important; will-change: auto !important; visibility: hidden !important; }' +
      'html.stealth-ghost.stealth-focus-video .stealth-ghost-video-canvas { visibility: visible !important; }' +
      'html.stealth-dim, html.stealth-dim body { background: transparent !important; background-color: transparent !important; }' +
      'html.stealth-dim { filter: grayscale(1) contrast(0.85) brightness(0.95) !important; -webkit-filter: grayscale(1) contrast(0.85) brightness(0.95) !important; }' +
      // 小说纯净模式：透明底、隐藏滚动条、隐藏广告/常见干扰块、去除底色阴影、柔和单色文字
      'html.stealth-novel, html.stealth-novel body { background: transparent !important; background-color: transparent !important; }' +
      'html.stealth-novel { scrollbar-width: none !important; -ms-overflow-style: none !important; }' +
      'html.stealth-novel::-webkit-scrollbar, html.stealth-novel body::-webkit-scrollbar, html.stealth-novel *::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }' +
      'html.stealth-novel aside, html.stealth-novel nav, html.stealth-novel footer, html.stealth-novel header, html.stealth-novel [class*="ad-"], html.stealth-novel [class*="banner"] { display: none !important; }' +
      'html.stealth-novel *, html.stealth-novel *::before, html.stealth-novel *::after { background-color: transparent !important; background-image: none !important; box-shadow: none !important; }' +
      'html.stealth-novel body, html.stealth-novel body * { color: var(--stealth-novel-ink, rgba(22,24,28,0.88)) !important; text-shadow: none !important; }' +
      // 内置本地小说阅读器（novel.html）保留自己的标题栏、进度条与皮肤配色
      'html.stealth-novel #dochead { display: flex !important; }' +
      'html.stealth-novel #progressline { background: var(--faint) !important; }' +
      'html.stealth-novel #progressfill { background: var(--soft) !important; }' +
      'html.stealth-novel #scroller, html.stealth-novel #scroller * { color: var(--ink) !important; }' +
      'html.stealth-novel #statusbar, html.stealth-novel #statusbar * { color: var(--soft) !important; }' +
      // 新闻隐身模式：透明/极淡底、隐藏滚动条、保留清晰文字，图片/视频压成灰度淡化
      'html.stealth-news, html.stealth-news body { background: transparent !important; background-color: transparent !important; }' +
      'html.stealth-news { scrollbar-width: none !important; -ms-overflow-style: none !important; }' +
      'html.stealth-news::-webkit-scrollbar, html.stealth-news body::-webkit-scrollbar, html.stealth-news *::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }' +
      'html.stealth-news body, html.stealth-news body * { color: var(--stealth-news-ink, rgba(22,24,28,0.92)) !important; text-shadow: none !important; }' +
      'html.stealth-news img, html.stealth-news picture, html.stealth-news video, html.stealth-news [role="img"] { filter: grayscale(1) opacity(0.35) contrast(0.85) !important; -webkit-filter: grayscale(1) opacity(0.35) contrast(0.85) !important; }' +
      // 线稿画布边缘羽化：四周 5px 渐隐遮罩，消融卷积在画布边界产生的 1px 细框线
      '.stealth-ghost-video-canvas { -webkit-mask-image: linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%) !important; -webkit-mask-composite: source-in !important; mask-image: linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%) !important; mask-composite: intersect !important; }';
    (document.head || document.documentElement).appendChild(style);
  }
  function ensureSvg(r, g, b, fieldUrl) {
    var cr = Number(r);
    if (!isFinite(cr)) cr = 0.07;
    var cg = (typeof g === 'number' && isFinite(g)) ? Number(g) : cr;
    var cb = (typeof b === 'number' && isFinite(b)) ? Number(b) : cr;
    if (!isFinite(cg)) cg = cr;
    if (!isFinite(cb)) cb = cr;
    var field = (typeof fieldUrl === 'string') ? fieldUrl : '';
    if (field && field.indexOf('data:image/') !== 0) field = '';
    var key = cr + ',' + cg + ',' + cb;
    var existing = document.getElementById(svgId);
    if (existing) {
      if (window.__stealthGhostRgb === key && (window.__stealthGhostFieldKey || '') === field) return;
      existing.remove();
    }
    window.__stealthGhostRgb = key;
    window.__stealthGhostFieldKey = field;
    var ns = 'http://www.w3.org/2000/svg';
    var svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('id', svgId);
    svg.setAttribute('width', '0');
    svg.setAttribute('height', '0');
    svg.setAttribute('aria-hidden', 'true');
    svg.style.position = 'absolute';
    var defs = document.createElementNS(ns, 'defs');
    var filter = document.createElementNS(ns, 'filter');
    filter.setAttribute('id', 'stealth-ghost-filter');
    if (field) {
      // 空间拟态场：滤镜区域必须精确 0%..100%，<feImage> 才能与画面 1:1 对齐
      filter.setAttribute('x', '0%');
      filter.setAttribute('y', '0%');
      filter.setAttribute('width', '100%');
      filter.setAttribute('height', '100%');
    } else {
      filter.setAttribute('x', '-5%');
      filter.setAttribute('y', '-5%');
      filter.setAttribute('width', '110%');
      filter.setAttribute('height', '110%');
    }
    filter.setAttribute('color-interpolation-filters', 'sRGB');
    var csR = cr.toFixed(3);
    var csG = cg.toFixed(3);
    var csB = cb.toFixed(3);
    if (field) {
      var safeField = field.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
      filter.innerHTML =
        '<feColorMatrix type="matrix" values="0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0 0 0 1 0" result="gray"/>' +
        '<feConvolveMatrix in="gray" order="3" kernelMatrix="-1 -1 -1 -1 8 -1 -1 -1 -1" divisor="1" bias="0" targetX="1" targetY="1" edgeMode="duplicate" preserveAlpha="true" result="edges"/>' +
        '<feColorMatrix in="edges" type="matrix" values="0 0 0 0 1  0 0 0 0 1  0 0 0 0 1  2.4 2.4 2.4 0 0" result="edgeMask"/>' +
        '<feImage href="' + safeField + '" x="0%" y="0%" width="100%" height="100%" preserveAspectRatio="none" result="mimicField"/>' +
        '<feComposite in="mimicField" in2="edgeMask" operator="in"/>';
    } else {
      filter.innerHTML =
        '<feColorMatrix type="matrix" values="0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0 0 0 1 0" result="gray"/>' +
        '<feConvolveMatrix in="gray" order="3" kernelMatrix="-1 -1 -1 -1 8 -1 -1 -1 -1" divisor="1" bias="0" targetX="1" targetY="1" edgeMode="duplicate" preserveAlpha="true" result="edges"/>' +
        '<feColorMatrix in="edges" type="matrix" values="0 0 0 0 ' + csR + '  0 0 0 0 ' + csG + '  0 0 0 0 ' + csB + '  2.4 2.4 2.4 0 0"/>';
    }
    defs.appendChild(filter);
    svg.appendChild(defs);
    document.documentElement.appendChild(svg);
  }
  // 视频单独处理：画布挂在 html 下、body 滤镜之外，避免每一帧把整页 SVG 滤镜重算一遍。
  var ghostVideoOn = false;
  var ghostVideoTimer = null;
  var ghostDrawQueued = false;
  var ghostRafId = 0;
  var ghostLineColor = 0.07;
  var ghostVideoCache = [];
  var ghostShadowVideos = [];
  var ghostRefreshTick = 0;
  var ghostLastShallowCount = -1;
  var ghostDirty = false;
  var ghostObserver = null;
  var ghostPollInterval = 600;
  function ghostCollect(scopeDoc, out, depth) {
    // 只扫本帧文档（含 open shadow root）：跨进程 iframe 的脚本会自己注入、各自处理。
    if (depth > 8) return;
    try {
      var vs = scopeDoc.querySelectorAll('video');
      for (var i = 0; i < vs.length; i++) {
        if (out.indexOf(vs[i]) === -1) out.push(vs[i]);
      }
      if (depth >= 8) return;
      var all = scopeDoc.querySelectorAll('*');
      for (var k = 0; k < all.length; k++) {
        if (all[k].shadowRoot) ghostCollect(all[k].shadowRoot, out, depth + 1);
      }
    } catch (e) {}
  }
  function ghostCollectShallow(out) {
    try {
      var vs = document.querySelectorAll('video');
      for (var i = 0; i < vs.length; i++) out.push(vs[i]);
    } catch (e) {}
  }
  function ghostRestoreVideo(v) {
    try {
      v.__ghostPending = false;
      if (v.__ghostSaved) {
        v.style.removeProperty('opacity');
        if (v.__ghostSaved.opacity) v.style.setProperty('opacity', v.__ghostSaved.opacity, v.__ghostSaved.priority);
        delete v.__ghostSaved;
      }
    } catch (e) {}
  }
  function ghostRemoveCanvas(c) {
    try {
      var owner = c.__ghostVideo;
      if (c.parentNode) c.parentNode.removeChild(c);
      if (owner) {
        if (owner.__ghostCanvas === c) {
          delete owner.__ghostCanvas;
          ghostRestoreVideo(owner);
        }
      }
    } catch (e) {}
  }
  function ghostStartObserver() {
    if (ghostObserver || typeof MutationObserver === 'undefined') return;
    try {
      ghostObserver = new MutationObserver(function () { ghostDirty = true; });
      var root = document.documentElement || document;
      if (root) ghostObserver.observe(root, { childList: true, subtree: true });
    } catch (e) { ghostObserver = null; }
  }
  function ghostStopObserver() {
    if (ghostObserver) {
      try { ghostObserver.disconnect(); } catch (e) {}
      ghostObserver = null;
    }
  }
  // 视频帧用 2D canvas 画出来（跨域流也能画，不会因 WebGL 纹理同源限制失败），
  // 再给画布单独套 SVG 滤镜；画布挂在 body 之外，所以每帧只过滤视频区域，不再重算整页。
  function ghostRender(c, v) {
    try {
      if (!v.videoWidth || v.readyState < 2) return false;
      var g = c.getContext('2d');
      if (!g) return false;
      g.clearRect(0, 0, c.width, c.height);
      // 四周超铺 1px 并配合外圈 5px 羽化遮罩，杜绝黑边和 1px 矩形框线
      g.drawImage(v, -1, -1, c.width + 2, c.height + 2);
      return true;
    } catch (e) { return false; }
  }
  function ghostScheduleDraw() {
    if (ghostDrawQueued || !ghostVideoOn) return;
    ghostDrawQueued = true;
    try {
      requestAnimationFrame(function () {
        ghostDrawQueued = false;
        if (ghostVideoOn) ghostDrawVideos();
      });
    } catch (e) { ghostDrawQueued = false; }
  }
  function ghostRefreshCache() {
    ghostRefreshTick++;
    var shallow = [];
    ghostCollectShallow(shallow);
    var els = shallow;
    var needDeep = ghostRefreshTick === 1 || (ghostRefreshTick % 5 === 0) || ghostDirty || shallow.length !== ghostLastShallowCount;
    if (needDeep) {
      ghostDirty = false;
      ghostLastShallowCount = shallow.length;
      var deep = [];
      ghostCollect(document, deep, 0);
      els = deep;
      ghostShadowVideos = [];
      for (var d = 0; d < deep.length; d++) {
        if (shallow.indexOf(deep[d]) === -1) ghostShadowVideos.push(deep[d]);
      }
    } else if (ghostShadowVideos.length) {
      els = shallow.slice();
      var keptShadow = [];
      for (var s = 0; s < ghostShadowVideos.length; s++) {
        var sv = ghostShadowVideos[s];
        if (sv && sv.isConnected) {
          keptShadow.push(sv);
          if (els.indexOf(sv) === -1) els.push(sv);
        }
      }
      ghostShadowVideos = keptShadow;
    }
    var list = [];
    var liveCanvases = [];
    for (var i = 0; i < els.length; i++) {
      var v = els[i];
      if (!v || !v.isConnected) continue;
      var r = v.getBoundingClientRect();
      list.push({ v: v, x: r.left, y: r.top, w: r.width, h: r.height });
      if (v.__ghostCanvas) liveCanvases.push(v.__ghostCanvas);
    }
    ghostVideoCache = list;
    // 清理孤儿画布：不在当前存活视频集合中，或所属 video 已脱离文档。
    try {
      var canvases = document.querySelectorAll('.stealth-ghost-video-canvas');
      for (var ci = 0; ci < canvases.length; ci++) {
        var canvas = canvases[ci];
        var owner = canvas.__ghostVideo;
        if (!owner || !owner.isConnected || liveCanvases.indexOf(canvas) === -1 || owner.__ghostCanvas !== canvas) {
          ghostRemoveCanvas(canvas);
        }
      }
    } catch (e) {}
  }
  function ghostDrawVideos() {
    if (!ghostVideoOn) return;
    var list = ghostVideoCache;
    for (var i = 0; i < list.length; i++) {
      var item = list[i], v = item.v;
      try {
        if (!v || !v.isConnected) continue;
        var c = v.__ghostCanvas;
        if (!c || !c.isConnected) {
          if (c && c.parentNode) c.parentNode.removeChild(c);
          c = document.createElement('canvas');
          c.className = 'stealth-ghost-video-canvas';
          c.style.position = 'fixed';
          c.style.pointerEvents = 'none';
          c.style.zIndex = '2147483646';
          c.style.filter = 'url(#stealth-ghost-filter)';
          c.style.webkitMaskImage = 'linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%)';
          c.style.webkitMaskComposite = 'source-in';
          c.style.maskImage = c.style.webkitMaskImage;
          c.style.maskComposite = 'intersect';
          c.style.display = 'none';
          c.__ghostVideo = v;
          document.documentElement.appendChild(c);
          v.__ghostCanvas = c;
        }
        if (c.__ghostVideo !== v) c.__ghostVideo = v;
        var focusVideoOn = document.documentElement.classList.contains('stealth-focus-video');
        var isFocusedVideo = focusVideoOn && v.getAttribute && v.getAttribute('data-stealth-focus-target') === 'video';
        // 视频聚焦激活时，只绘制被 Smart Focus 选中的主视频，隐藏页面其他广告/预览小视频画布，与灰度模式完全一致
        if (focusVideoOn && !isFocusedVideo) {
          c.style.display = 'none';
          ghostRestoreVideo(v);
          continue;
        }
        var drawX = item.x, drawY = item.y, drawW = item.w, drawH = item.h;
        if (isFocusedVideo) {
          var vw = window.innerWidth || document.documentElement.clientWidth || 0;
          var vh = window.innerHeight || document.documentElement.clientHeight || 0;
          if (vw >= 2 && vh >= 2) {
            if (v.videoWidth > 0 && v.videoHeight > 0) {
              var vr = v.videoWidth / v.videoHeight;
              var wr = vw / vh;
              if (wr > vr) {
                drawH = vh; drawW = vh * vr; drawX = (vw - drawW) / 2; drawY = 0;
              } else {
                drawW = vw; drawH = vw / vr; drawX = 0; drawY = (vh - drawH) / 2;
              }
            } else {
              drawX = 0; drawY = 0; drawW = vw; drawH = vh;
            }
          }
        }
        if (drawW < 2 || drawH < 2 || drawX > window.innerWidth || drawY > window.innerHeight || drawX + drawW < 0 || drawY + drawH < 0) {
          c.style.display = 'none';
          continue;
        }
        c.style.left = drawX + 'px';
        c.style.top = drawY + 'px';
        c.style.width = drawW + 'px';
        c.style.height = drawH + 'px';
        var dpr = Math.min(2, Math.max(1, window.devicePixelRatio || 1));
        var cw = Math.max(2, Math.min(1024, Math.round(drawW * dpr)));
        var ch = Math.max(2, Math.round(cw * (drawH / drawW)));
        if (c.width !== cw || c.height !== ch) { c.width = cw; c.height = ch; }
        if (!ghostRender(c, v)) {
          // WebGL 不可用或帧还没好：藏起画布，恢复原视频（仍会被 body 滤镜处理，只是慢一点）。
          c.style.display = 'none';
          ghostRestoreVideo(v);
          continue;
        }
        if (!v.__ghostSaved) {
          v.__ghostSaved = { opacity: v.style.getPropertyValue('opacity'), priority: v.style.getPropertyPriority('opacity') };
          // 用 0.002 而非 0：肉眼完全不可见，但避免 WebKit 将 video 判定为不可见而节流/锁死视频帧解码与回调
          v.style.setProperty('opacity', '0.002', 'important');
        }
        v.__ghostLastTime = v.currentTime;
        v.__ghostFrameDirty = false;
        c.style.display = 'block';
        if (v.requestVideoFrameCallback && !v.__ghostPending) {
          v.__ghostPending = true;
          try {
            v.requestVideoFrameCallback(function () {
              v.__ghostPending = false;
              v.__ghostFrameDirty = true;
              ghostScheduleDraw();
            });
          } catch (e) { v.__ghostPending = false; }
        }
      } catch (e) {}
    }
  }
  function ghostRafLoop() {
    ghostRafId = 0;
    if (!ghostVideoOn) return;
    var list = ghostVideoCache;
    for (var i = 0; i < list.length; i++) {
      var item = list[i], v = item.v;
      if (!v || !v.isConnected) continue;
      if (v.paused || v.ended || v.readyState < 2 || !v.videoWidth) continue;
      var c = v.__ghostCanvas;
      if (!c || c.style.display === 'none') continue;
      // 只要视频在播放且时间推进（或收到帧回调），立刻按屏幕刷新率重绘，彻底避免 600ms 轮询导致的锁帧/卡成 PPT
      if (v.__ghostFrameDirty || v.currentTime !== v.__ghostLastTime) {
        v.__ghostFrameDirty = false;
        v.__ghostLastTime = v.currentTime;
        ghostRender(c, v);
      }
    }
    ghostRafId = requestAnimationFrame(ghostRafLoop);
  }
  function ghostStartVideos() {
    if (ghostVideoOn) return;
    ghostVideoOn = true;
    ghostRefreshTick = 0;
    ghostLastShallowCount = -1;
    ghostDirty = true;
    ghostStartObserver();
    ghostRefreshCache();
    ghostDrawVideos();
    if (!ghostRafId) {
      try { ghostRafId = requestAnimationFrame(ghostRafLoop); } catch (e) { ghostRafId = 0; }
    }
    ghostVideoTimer = setInterval(function () {
      if (!ghostVideoOn) return;
      ghostRefreshCache();
      ghostDrawVideos();
    }, ghostPollInterval);
  }
  function ghostStopVideos() {
    ghostVideoOn = false;
    ghostDrawQueued = false;
    if (ghostRafId) { try { cancelAnimationFrame(ghostRafId); } catch (e) {} ghostRafId = 0; }
    if (ghostVideoTimer !== null) { clearInterval(ghostVideoTimer); ghostVideoTimer = null; }
    ghostStopObserver();
    ghostRefreshCache();
    var list = ghostVideoCache;
    ghostVideoCache = [];
    for (var i = 0; i < list.length; i++) {
      var v = list[i].v;
      try {
        ghostRestoreVideo(v);
        if (v.__ghostCanvas && v.__ghostCanvas.parentNode) v.__ghostCanvas.parentNode.removeChild(v.__ghostCanvas);
        delete v.__ghostCanvas;
      } catch (e) {}
    }
    // 额外彻底清理所有残留画布（含孤儿/已脱离文档的残留）
    try {
      document.querySelectorAll('.stealth-ghost-video-canvas').forEach(function (c) { ghostRemoveCanvas(c); });
    } catch (e) {}
    ghostShadowVideos = [];
  }
  window.__stealthGhostSync = function () {
    if (!ghostVideoOn) return;
    try {
      ghostRefreshCache();
      ghostDrawVideos();
    } catch (e) {}
  };
  try {
    window.addEventListener('resize', function () {
      if (ghostVideoOn) ghostScheduleDraw();
    });
  } catch (e) {}
  window.__stealthGhost = function (modeArg, rgbOrR, sceneArg, gArg, bArg, fieldUrlArg) {
    try {
      var mode = (modeArg === true) ? 1 : (modeArg === false || modeArg === null || modeArg === undefined) ? 0 : Number(modeArg);
      if (!isFinite(mode)) mode = mode ? 1 : 0;
      mode = Math.round(mode);
      if (mode < 0 || mode > 2) mode = mode ? 1 : 0;
      window.__stealthGhostMode = mode;
      var hasG = (typeof gArg === 'number' && isFinite(gArg));
      var hasB = (typeof bArg === 'number' && isFinite(bArg));
      var threeChannel = hasG && hasB && typeof rgbOrR === 'number' && isFinite(rgbOrR);
      var cr = 0.07, cg = 0.07, cb = 0.07;
      if (threeChannel) {
        cr = Number(rgbOrR);
        cg = Number(gArg);
        cb = Number(bArg);
      } else {
        var raw = (typeof rgbOrR === 'number' && isFinite(rgbOrR)) ? Number(rgbOrR) : 0.07;
        cr = raw; cg = raw; cb = raw;
      }
      var value = 0.2126 * cr + 0.7152 * cg + 0.0722 * cb;
      ghostLineColor = value;
      // 第 6 个参数（可选）：空间拟态场 data URL；旧 2/3/5 参调用为空串 → 单色模式
      var fieldUrl = (typeof fieldUrlArg === 'string') ? fieldUrlArg : '';
      if (fieldUrl && fieldUrl.indexOf('data:image/') !== 0) fieldUrl = '';
      window.__stealthGhostFieldUrl = fieldUrl;
      // 向下兼容：只传 2 个参数时 scene 默认为 1（短视频）
      var scene = 1;
      if (typeof sceneArg === 'number' && isFinite(sceneArg)) {
        scene = Math.round(sceneArg);
      } else if (typeof sceneArg === 'string' && sceneArg !== '' && isFinite(Number(sceneArg))) {
        scene = Math.round(Number(sceneArg));
      }
      if (scene < 1 || scene > 4) scene = 1;
      window.__stealthGhostScene = scene;
      ensureStyle();
      var root = document.documentElement;
      // 三通道 RGB（含拟态采色）在小说/新闻模式下直接用同色系柔和墨色；旧单参数灰度保持黑白柔和文字
      var novelInk, newsInk;
      if (threeChannel) {
        var inkR = Math.max(0, Math.min(255, Math.round(cr * 255)));
        var inkG = Math.max(0, Math.min(255, Math.round(cg * 255)));
        var inkB = Math.max(0, Math.min(255, Math.round(cb * 255)));
        var rgbInk = 'rgba(' + inkR + ',' + inkG + ',' + inkB + ',0.90)';
        novelInk = rgbInk;
        newsInk = rgbInk;
      } else {
        novelInk = value < 0.5 ? 'rgba(22,24,28,0.88)' : 'rgba(240,242,246,0.88)';
        newsInk = value < 0.5 ? 'rgba(22,24,28,0.92)' : 'rgba(240,242,246,0.92)';
      }
      try {
        root.style.setProperty('--stealth-novel-ink', novelInk);
        root.style.setProperty('--stealth-news-ink', newsInk);
      } catch (e) {}
      if (mode === 1) {
        ensureSvg(cr, cg, cb, fieldUrl);
        root.classList.remove('stealth-dim');
        root.classList.toggle('stealth-ghost', true);
        ghostStartVideos();
      } else if (mode === 2) {
        root.classList.remove('stealth-ghost');
        root.classList.toggle('stealth-dim', true);
        ghostStopVideos();
      } else {
        root.classList.remove('stealth-ghost');
        root.classList.remove('stealth-dim');
        ghostStopVideos();
      }
      var lineArt = root.classList.contains('stealth-ghost');
      root.classList.toggle('stealth-novel', scene === 3 && !lineArt);
      root.classList.toggle('stealth-news', scene === 4 && !lineArt);
      return root.classList.contains('stealth-ghost') || root.classList.contains('stealth-dim');
    } catch (e) {
      return 'error:' + e;
    }
  };
  try {
    var postReady = function () {
      try { window.webkit.messageHandlers.ghostFrame.postMessage('ready'); } catch (e) {}
    };
    postReady();
    document.addEventListener('DOMContentLoaded', postReady);
    window.addEventListener('load', postReady);
  } catch (e) {}
})();
""";

    /// <summary>
    /// Smart Focus: extracts the primary video or article losslessly, supports iframe targets via
    /// window.__stealthFocusSubframe, keeps the ancestor chain intact (stripping
    /// transform/filter/perspective/contain on kept ancestors), and syncs video sketch canvases
    /// through window.__stealthGhostSync().
    /// </summary>
    public static string FocusScript { get; } = """
(function () {
  if (window.__stealthFocus && window.__stealthFocus.__installed) return;
  var STYLE_ID = 'stealth-focus-style';
  var desiredOn = false;
  var desiredScene = 1;
  var active = false;
  var timer = null;
  var styleRoots = [];
  var marked = [];
  var videoTarget = null;
  var articleTarget = null;
  var boundVideo = null;
  var boundMetaHandler = null;
  var boundResizeHandler = null;
  var childFrameURL = '';
  var lastVideoRatio = -1;
  var lastArticleChars = -1;
  var articleTick = 0;
  var SCAN_INTERVAL = 900;

  var CSS_TEXT =
    'html.stealth-focus-video, html.stealth-focus-video body { background: transparent !important; background-color: transparent !important; }' +
    'html.stealth-focus-video body, html.stealth-focus-video [data-stealth-focus-keep] { visibility: hidden !important; transform: none !important; filter: none !important; -webkit-filter: none !important; perspective: none !important; contain: none !important; will-change: auto !important; overflow: visible !important; }' +
    'html.stealth-focus-video body *:not([data-stealth-focus-keep]):not([data-stealth-focus-target]):not([data-stealth-focus-target] *) { visibility: hidden !important; pointer-events: none !important; }' +
    'html.stealth-focus-video [data-stealth-focus-target="video"] { position: fixed !important; inset: 0 !important; width: 100vw !important; height: 100vh !important; max-width: 100vw !important; max-height: 100vh !important; margin: 0 !important; padding: 0 !important; border: 0 !important; outline: 0 !important; transform: none !important; z-index: 2147483640 !important; object-fit: contain !important; background: transparent !important; visibility: visible !important; }' +
    'html.stealth-focus-article, html.stealth-focus-article body { background: transparent !important; background-color: transparent !important; }' +
    'html.stealth-focus-article body *:not([data-stealth-focus-keep]):not([data-stealth-focus-target]):not([data-stealth-focus-target] *) { display: none !important; }' +
    'html.stealth-focus-article [data-stealth-focus-keep] { width: 100% !important; max-width: 100% !important; min-width: 0 !important; margin: 0 !important; padding: 0 !important; float: none !important; position: static !important; height: auto !important; max-height: none !important; overflow: visible !important; }' +
    'html.stealth-focus-article [data-stealth-focus-target="article"] { display: block !important; width: 100% !important; max-width: 100% !important; min-width: 0 !important; box-sizing: border-box !important; margin: 0 !important; padding: 28px 20px 32px !important; line-height: 1.75 !important; height: auto !important; max-height: none !important; overflow: visible !important; float: none !important; position: static !important; }';

  function ensureStyle(root) {
    try {
      var container = null;
      if (root === document) {
        container = document.head || document.documentElement;
      } else if (root && root.appendChild) {
        container = root;
      }
      if (!container || !container.querySelector) return;
      var existing = container.querySelector('#' + STYLE_ID);
      if (!existing) {
        var style = document.createElement('style');
        style.id = STYLE_ID;
        style.textContent = CSS_TEXT;
        container.appendChild(style);
      }
      if (styleRoots.indexOf(container) === -1) styleRoots.push(container);
    } catch (e) {}
  }

  function removeStyles() {
    for (var i = 0; i < styleRoots.length; i++) {
      try {
        var container = styleRoots[i];
        var style = container.querySelector ? container.querySelector('#' + STYLE_ID) : null;
        if (style && style.parentNode) style.parentNode.removeChild(style);
      } catch (e) {}
    }
    styleRoots = [];
  }

  function rootOf(el) {
    try {
      if (el && el.getRootNode) {
        var r = el.getRootNode();
        if (r && r !== document && r.nodeType === 11) return r;
      }
    } catch (e) {}
    return document;
  }

  function clearRootClasses() {
    try { document.documentElement.classList.remove('stealth-focus-video'); } catch (e) {}
    try { document.documentElement.classList.remove('stealth-focus-article'); } catch (e) {}
  }

  function clearMarks() {
    for (var i = 0; i < marked.length; i++) {
      try {
        var el = marked[i];
        if (!el) continue;
        el.removeAttribute('data-stealth-focus-keep');
        el.removeAttribute('data-stealth-focus-target');
      } catch (e) {}
    }
    marked = [];
    try {
      var leftovers = document.querySelectorAll('[data-stealth-focus-keep], [data-stealth-focus-target]');
      for (var j = 0; j < leftovers.length; j++) {
        leftovers[j].removeAttribute('data-stealth-focus-keep');
        leftovers[j].removeAttribute('data-stealth-focus-target');
      }
    } catch (e) {}
    videoTarget = null;
    articleTarget = null;
  }

  function markTarget(el, kind) {
    try {
      el.setAttribute('data-stealth-focus-target', kind);
      marked.push(el);
      var cur = el;
      var guard = 0;
      while (guard < 500) {
        guard++;
        var parent = cur.parentElement;
        if (!parent) {
          var root = cur.getRootNode ? cur.getRootNode() : null;
          if (root && root.host) parent = root.host;
          else break;
        }
        if (!parent) break;
        try {
          parent.setAttribute('data-stealth-focus-keep', '1');
          marked.push(parent);
        } catch (e) {}
        if (parent === document.body) break;
        if (parent === document.documentElement) break;
        cur = parent;
      }
    } catch (e) {}
  }

  function postMessageSafe(payload) {
    try {
      if (window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.smartFocus) {
        window.webkit.messageHandlers.smartFocus.postMessage(payload);
      }
    } catch (e) {}
  }

  function visibleArea(v) {
    try {
      if (!v || !v.getBoundingClientRect) return 0;
      var r = v.getBoundingClientRect();
      if (!r || r.width <= 1 || r.height <= 1) return 0;
      var vw = window.innerWidth || document.documentElement.clientWidth || 0;
      var vh = window.innerHeight || document.documentElement.clientHeight || 0;
      var x1 = Math.max(0, r.left);
      var y1 = Math.max(0, r.top);
      var x2 = Math.min(vw, r.right);
      var y2 = Math.min(vh, r.bottom);
      if (x2 <= x1 || y2 <= y1) return 0;
      return (x2 - x1) * (y2 - y1);
    } catch (e) { return 0; }
  }

  function videoScore(v) {
    if (!v) return -1;
    var score = 0;
    try {
      if (!v.paused && !v.ended) score += 100000;
      score += visibleArea(v);
      if (v.videoWidth > 0) score += 1000;
    } catch (e) {}
    return score;
  }

  function collectVideos(scope, out, depth) {
    if (!scope || depth > 8 || !scope.querySelectorAll) return;
    try {
      var vs = scope.querySelectorAll('video');
      for (var i = 0; i < vs.length; i++) {
        if (out.indexOf(vs[i]) === -1) out.push(vs[i]);
      }
      var all = scope.querySelectorAll('*');
      for (var k = 0; k < all.length; k++) {
        var el = all[k];
        if (el && el.shadowRoot) collectVideos(el.shadowRoot, out, depth + 1);
      }
    } catch (e) {}
  }

  function hostnameHas(host, suffix) {
    return host === suffix || (host.length > suffix.length && host.slice(-(suffix.length + 1)) === '.' + suffix);
  }

  function siteVideoSelectors() {
    var host = '';
    try { host = (window.location && window.location.hostname) ? window.location.hostname.toLowerCase() : ''; } catch (e) {}
    if (!host) return [];
    if (hostnameHas(host, 'douyin.com')) return ['[data-e2e="feed-active-video"] video', '.xgplayer video', 'xg-video-container video'];
    if (hostnameHas(host, 'bilibili.com')) return ['.bpx-player-video-wrap video', '#bilibili-player video', '.bilibili-player-video video'];
    if (hostnameHas(host, 'youtube.com') || hostnameHas(host, 'youtu.be')) return ['video.html5-main-video', '#movie_player video'];
    if (hostnameHas(host, 'xiaohongshu.com')) return ['.player-container video', 'xg-video-container video'];
    if (hostnameHas(host, 'weibo.com')) return ['.wbpv-tech video', '.wbpv-tech', 'video'];
    return [];
  }

  function collectBySelectors(selectors) {
    var out = [];
    for (var i = 0; i < selectors.length; i++) {
      var nodes;
      try { nodes = document.querySelectorAll(selectors[i]); } catch (e) { continue; }
      for (var j = 0; j < nodes.length; j++) {
        var node = nodes[j];
        if (!node) continue;
        if (node.tagName && node.tagName.toLowerCase() === 'video') {
          if (out.indexOf(node) === -1) out.push(node);
        } else if (node.querySelectorAll) {
          try {
            var inner = node.querySelectorAll('video');
            for (var k = 0; k < inner.length; k++) {
              if (out.indexOf(inner[k]) === -1) out.push(inner[k]);
            }
          } catch (e) {}
        }
      }
    }
    return out;
  }

  function pickBestVideo(candidates) {
    var best = null;
    var bestScore = -1;
    for (var i = 0; i < candidates.length; i++) {
      var v = candidates[i];
      if (!v || !v.isConnected) continue;
      // 仅在视频真正解码出有效画面后才启用全屏聚焦，避免还没点播放/还没登录时把播放按钮或提示挡住
      if (!(v.videoWidth >= 64 && v.videoHeight >= 64 && v.readyState >= 2)) continue;
      var score = videoScore(v);
      if (score > bestScore) {
        bestScore = score;
        best = v;
      }
    }
    if (best && bestScore > 0) return best;
    return null;
  }

  function findMainVideo() {
    var siteBest = pickBestVideo(collectBySelectors(siteVideoSelectors()));
    if (siteBest) return siteBest;
    var all = [];
    collectVideos(document, all, 0);
    return pickBestVideo(all);
  }

  function urlMatchesFrame(iframeSrc, subURL) {
    if (!iframeSrc || !subURL) return false;
    try {
      var a = new URL(iframeSrc, window.location.href);
      var b = new URL(subURL, window.location.href);
      if (a.href === b.href) return true;
      if (a.origin === b.origin && a.pathname === b.pathname && a.pathname.length > 1) return true;
    } catch (e) {}
    return iframeSrc === subURL || iframeSrc.indexOf(subURL) !== -1 || subURL.indexOf(iframeSrc) !== -1;
  }

  function findVideoIframe() {
    var iframes;
    try { iframes = document.querySelectorAll('iframe'); } catch (e) { return null; }
    var best = null;
    var bestScore = -1;
    for (var i = 0; i < iframes.length; i++) {
      var f = iframes[i];
      if (!f || !f.isConnected) continue;
      var src = '';
      try { src = f.src || f.getAttribute('src') || ''; } catch (e) {}
      // 1) 同源 iframe（如腾讯体育 live-player.htm）：直接探测内部是否已有播放/就绪的视频
      try {
        var doc = f.contentDocument;
        if (doc) {
          var inner = [];
          collectVideos(doc, inner, 0);
          var bestInner = pickBestVideo(inner);
          if (bestInner) {
            var sc = videoScore(bestInner) + 500000;
            if (sc > bestScore) { bestScore = sc; best = f; }
            continue;
          }
        }
      } catch (e) {}
      // 2) 跨域 iframe：通过 Swift 从子帧上报的 URL 精准匹配
      if (childFrameURL && src && urlMatchesFrame(src, childFrameURL)) {
        var r = null;
        try { r = f.getBoundingClientRect(); } catch (e) {}
        var area = (r && r.width > 0 && r.height > 0) ? (r.width * r.height) : 1;
        var sc2 = 300000 + area;
        if (sc2 > bestScore) { bestScore = sc2; best = f; }
      }
    }
    return best;
  }

  function unbindVideoListeners() {
    if (boundVideo) {
      try {
        if (boundMetaHandler) boundVideo.removeEventListener('loadedmetadata', boundMetaHandler);
        if (boundResizeHandler) boundVideo.removeEventListener('resize', boundResizeHandler);
      } catch (e) {}
    }
    boundVideo = null;
    boundMetaHandler = null;
    boundResizeHandler = null;
  }

  function reportVideo(v) {
    if (!v) return;
    try {
      var w = Number(v.videoWidth || 0);
      var h = Number(v.videoHeight || 0);
      if (!(w >= 64) || !(h >= 64)) return;
      var ratio = w / h;
      if (!isFinite(ratio) || ratio <= 0) return;
      if (lastVideoRatio > 0 && Math.abs(ratio - lastVideoRatio) < 0.03) return;
      lastVideoRatio = ratio;
      postMessageSafe({ kind: 'video', width: Math.round(w), height: Math.round(h), aspect: ratio });
    } catch (e) {}
  }

  function bindVideoEvents(v) {
    if (boundVideo === v) return;
    unbindVideoListeners();
    boundVideo = v;
    lastVideoRatio = -1;
    boundMetaHandler = function () { reportVideo(v); };
    boundResizeHandler = function () { reportVideo(v); };
    try {
      v.addEventListener('loadedmetadata', boundMetaHandler);
      v.addEventListener('resize', boundResizeHandler);
    } catch (e) {}
    reportVideo(v);
  }

  function plainTextOf(el) {
    try {
      return String(el.textContent || '').replace(/\s+/g, '');
    } catch (e) { return ''; }
  }

  function statsOf(el) {
    if (!el || !el.textContent) return null;
    try {
      if (el.closest && el.closest('nav, aside, footer, header, form')) return null;
    } catch (e) {}
    var text = plainTextOf(el);
    var textLen = text.length;
    if (textLen < 120) return null;
    var linkLen = 0;
    try {
      var links = el.querySelectorAll('a');
      for (var i = 0; i < links.length; i++) {
        linkLen += plainTextOf(links[i]).length;
      }
    } catch (e) {}
    if (linkLen > textLen) linkLen = textLen;
    var density = textLen > 0 ? linkLen / textLen : 1;
    if (density > 0.45) return null;
    var area = 0;
    try {
      var rect = el.getBoundingClientRect();
      area = Math.max(0, rect.width) * Math.max(0, rect.height);
    } catch (e) {}
    return { el: el, textLen: textLen, density: density, score: textLen * (1 - density), area: area };
  }

  var ARTICLE_SELECTORS = ['article', 'main', '[role="main"]', '#chaptercontent', '.read-content', '.chapter-content', '.rich_media_content', '.Post-RichText', '.article-content', '.entry-content', '.markdown-body', '#article-content'];

  function findPriorityArticle() {
    for (var i = 0; i < ARTICLE_SELECTORS.length; i++) {
      var nodes;
      try { nodes = document.querySelectorAll(ARTICLE_SELECTORS[i]); } catch (e) { continue; }
      var best = null;
      for (var j = 0; j < nodes.length; j++) {
        var st = statsOf(nodes[j]);
        if (!st) continue;
        if (!best || st.score > best.score) best = st;
      }
      if (best) return best;
    }
    return null;
  }

  function findReadabilityArticle() {
    var nodes;
    try { nodes = document.querySelectorAll('div, section, article, main'); } catch (e) { return null; }
    var list = [];
    for (var i = 0; i < nodes.length; i++) {
      var el = nodes[i];
      if (!el || el === document.body || el === document.documentElement) continue;
      var st = statsOf(el);
      if (st) list.push(st);
    }
    if (!list.length) return null;
    var best = null;
    for (var k = 0; k < list.length; k++) {
      var c = list[k];
      if (!best || c.score > best.score || (Math.abs(c.score - best.score) < 0.001 && c.area < best.area)) best = c;
    }
    if (!best) return null;
    var current = best;
    var guard = 0;
    while (guard < 12) {
      guard++;
      var next = null;
      for (var m = 0; m < list.length; m++) {
        var child = list[m];
        if (child === current) continue;
        if (!current.el.contains(child.el)) continue;
        if (child.textLen < current.textLen * 0.75) continue;
        if (child.area <= 0) continue;
        if (child.area >= current.area * 0.98) continue;
        if (!next || child.area < next.area || (child.area === next.area && child.score > next.score)) next = child;
      }
      if (!next) break;
      current = next;
    }
    return current;
  }

  function findMainArticle() {
    return findPriorityArticle() || findReadabilityArticle();
  }

  function applyArticleFocus(forceScan) {
    if (!document.documentElement) return false;
    var a = articleTarget;
    var connected = false;
    try { connected = !!(a && a.isConnected); } catch (e) { connected = false; }
    if (!connected || forceScan) {
      var found = findMainArticle();
      if (!found) {
        if (articleTarget && !connected) {
          clearMarks();
          clearRootClasses();
        }
        return false;
      }
      a = found.el;
    }
    if (!a) return false;
    if (a !== articleTarget) {
      unbindVideoListeners();
      lastVideoRatio = -1;
      clearMarks();
      clearRootClasses();
      markTarget(a, 'article');
      articleTarget = a;
      videoTarget = null;
      lastArticleChars = -1;
    } else if (!a.hasAttribute('data-stealth-focus-target')) {
      clearMarks();
      clearRootClasses();
      markTarget(a, 'article');
      articleTarget = a;
    }
    ensureStyle(document);
    var r = rootOf(a);
    if (r !== document) ensureStyle(r);
    try {
      document.documentElement.classList.remove('stealth-focus-video');
      document.documentElement.classList.add('stealth-focus-article');
    } catch (e) {}
    var textLen = plainTextOf(a).length;
    if (textLen !== lastArticleChars) {
      lastArticleChars = textLen;
      postMessageSafe({ kind: 'article', chars: textLen });
    }
    return true;
  }

  function applyActive() {
    if (!active) return false;
    if (!document.documentElement) return false;
    if (desiredScene === 1 || desiredScene === 2) {
      var v = findMainVideo();
      var isIframeTarget = false;
      if (!v) {
        v = findVideoIframe();
        isIframeTarget = !!v;
      }
      if (!v) {
        if (videoTarget) {
          unbindVideoListeners();
          clearMarks();
          clearRootClasses();
          lastVideoRatio = -1;
        }
        return false;
      }
      var changed = (v !== videoTarget);
      if (changed) {
        unbindVideoListeners();
        clearMarks();
        clearRootClasses();
        markTarget(v, 'video');
        videoTarget = v;
        articleTarget = null;
        if (!isIframeTarget) bindVideoEvents(v);
      } else if (!v.hasAttribute('data-stealth-focus-target')) {
        clearMarks();
        clearRootClasses();
        markTarget(v, 'video');
        videoTarget = v;
        if (!isIframeTarget) bindVideoEvents(v);
      }
      ensureStyle(document);
      var root = rootOf(v);
      if (root !== document) ensureStyle(root);
      try {
        document.documentElement.classList.remove('stealth-focus-article');
        document.documentElement.classList.add('stealth-focus-video');
      } catch (e) {}
      try { if (typeof window.__stealthGhostSync === 'function') window.__stealthGhostSync(); } catch (e) {}
      if (!isIframeTarget) reportVideo(v);
      return true;
    }
    if (desiredScene === 3 || desiredScene === 4) {
      articleTick++;
      var force = (articleTick % 5 === 1);
      return applyArticleFocus(force);
    }
    cleanup();
    return false;
  }

  function stopTimer() {
    if (timer !== null) {
      try { clearInterval(timer); } catch (e) {}
      timer = null;
    }
  }

  function startTimer() {
    if (timer !== null) return;
    timer = setInterval(tick, SCAN_INTERVAL);
  }

  function tick() {
    if (!active) {
      stopTimer();
      return;
    }
    try {
      if (document.visibilityState === 'hidden') return;
    } catch (e) {}
    applyActive();
  }

  function cleanup() {
    stopTimer();
    unbindVideoListeners();
    clearMarks();
    clearRootClasses();
    removeStyles();
    lastVideoRatio = -1;
    lastArticleChars = -1;
    articleTick = 0;
  }

  function isBuiltInNovel() {
    try {
      if (typeof window.__stealthNovelLoad === 'function') return true;
      var href = String((window.location && window.location.href) || '');
      if (/novel\.html(?:[?#]|$)/i.test(href)) return true;
    } catch (e) {}
    return false;
  }

  function syncDesired() {
    if (!active || !desiredOn) return;
    ensureStyle(document);
    applyActive();
    startTimer();
  }

  window.__stealthFocus = function (onArg, sceneArg) {
    try {
      var wantOn = false;
      if (onArg === true || onArg === 1 || onArg === '1' || onArg === 'true') wantOn = true;
      else if (typeof onArg === 'number' && onArg !== 0) wantOn = true;
      else if (onArg === false || onArg === 0 || onArg === '0' || onArg === 'false' || onArg === null || onArg === undefined) wantOn = false;
      else wantOn = !!onArg;
      var scene = 1;
      if (typeof sceneArg === 'number' && isFinite(sceneArg)) scene = Math.round(sceneArg);
      else if (typeof sceneArg === 'string' && sceneArg !== '' && isFinite(Number(sceneArg))) scene = Math.round(Number(sceneArg));
      if (scene < 1 || scene > 4) scene = 1;
      desiredScene = scene;
      if (!wantOn) {
        desiredOn = false;
        active = false;
        cleanup();
        return false;
      }
      if (isBuiltInNovel()) {
        desiredOn = false;
        active = false;
        cleanup();
        return false;
      }
      desiredOn = true;
      active = true;
      ensureStyle(document);
      applyActive();
      startTimer();
      return true;
    } catch (e) {
      return false;
    }
  };
  window.__stealthFocus.__installed = true;
  window.__stealthFocusSubframe = function (url) {
    try {
      childFrameURL = String(url || '');
      if (active && desiredOn) applyActive();
      return true;
    } catch (e) { return false; }
  };
  window.__stealthFocusState = function () {
    return { on: desiredOn, scene: desiredScene, active: active, childFrameURL: childFrameURL };
  };
  try {
    document.addEventListener('DOMContentLoaded', syncDesired);
    window.addEventListener('load', syncDesired);
  } catch (e) {}
})();
""";

    public static string PlayPauseJs { get; } = """
(function () {
  if (typeof window.__stealthNovelToggleAutoScroll === 'function') {
    try {
      var r = window.__stealthNovelToggleAutoScroll();
      if (typeof r === 'boolean') return r ? 'on' : 'off';
      if (typeof r === 'string') return r === 'on' ? 'on' : 'off';
      if (typeof r === 'number') return r ? 'on' : 'off';
      var shadow = !window.__stealthNovelAutoScrollShadow;
      window.__stealthNovelAutoScrollShadow = shadow;
      return shadow ? 'on' : 'off';
    } catch (e) { return 'error'; }
  }
  var vs = document.querySelectorAll('video');
  var found = false;
  for (var i = 0; i < vs.length; i++) {
    var v = vs[i];
    try {
      if (v.paused || v.ended) {
        var pr = v.play();
        if (pr && typeof pr.catch === 'function') pr.catch(function () {});
      } else {
        v.pause();
      }
      found = true;
    } catch (e) {}
  }
  if (!found) {
    try {
      var target = document.activeElement || document.body || document.documentElement;
      var opts = { key: ' ', code: 'Space', keyCode: 32, which: 32, bubbles: true, cancelable: true };
      target.dispatchEvent(new KeyboardEvent('keydown', opts));
      target.dispatchEvent(new KeyboardEvent('keyup', opts));
    } catch (e) {}
  }
  return found;
})()
""";

    private const string NovelPageForwardJs = """
(function () {
  if (typeof window.__stealthNovelPage === 'function') {
    window.__stealthNovelPage(1);
    return true;
  }
  window.scrollBy({ top: Math.round(window.innerHeight * 0.82), behavior: 'smooth' });
  return true;
})()
""";

    private const string NovelPageBackwardJs = """
(function () {
  if (typeof window.__stealthNovelPage === 'function') {
    window.__stealthNovelPage(-1);
    return true;
  }
  window.scrollBy({ top: Math.round(window.innerHeight * -0.82), behavior: 'smooth' });
  return true;
})()
""";

    public static string MutedSyncJs(bool muted)
    {
        string flag = muted ? "true" : "false";
        return $$"""
(function () {
  window.__stealthMuted = {{flag}};
  if (typeof window.__stealthApplyMute === 'function') {
    window.__stealthApplyMute({{flag}});
    return true;
  }
  var list = document.querySelectorAll('video,audio');
  for (var i = 0; i < list.length; i++) {
    try { list[i].muted = {{flag}}; } catch (e) {}
  }
  return false;
})()
""";
    }

    public static string GhostApplyJs(int mode, double r, double g, double b, int scene, string fieldDataUrl = "")
    {
        string rs = FormatChannel(r);
        string gs = FormatChannel(g);
        string bs = FormatChannel(b);
        string field = JsonLiteral(fieldDataUrl ?? "");
        return $$"""
(function(){ if (!window.__stealthGhost) return false; window.__stealthGhost({{mode}}, {{rs}}, {{scene}}, {{gs}}, {{bs}}, {{field}}); return true; })()
""";
    }

    public static string FocusApplyJs(bool enabled, int scene)
    {
        string flag = enabled ? "true" : "false";
        return $$"""
(function(){ if (typeof window.__stealthFocus !== 'function') return false; window.__stealthFocus({{flag}}, {{scene}}); return true; })()
""";
    }

    public static string NovelStyleJs(bool isDark, bool logStyle)
    {
        string dark = isDark ? "true" : "false";
        string log = logStyle ? "true" : "false";
        return $"window.__stealthNovelStyle && window.__stealthNovelStyle({dark}, {log})";
    }

    public static string NovelInjectJs(string title, string text)
    {
        string titleLiteral = JsonLiteral(title);
        string textLiteral = JsonLiteral(text);
        return $$"""
(function () {
  if (typeof window.__stealthNovelLoad !== 'function') return false;
  window.__stealthNovelLoad({{titleLiteral}}, {{textLiteral}}, 0.000000, false, false);
  return true;
})()
""";
    }

    public static string SetLangJs(string lang)
    {
        var sb = new StringBuilder();
        foreach (char c in lang ?? "")
        {
            if (c == '\t' || c == '\r' || c == '\n')
            {
                sb.Append(c == '\t' ? "\\t" : c == '\r' ? "\\r" : "\\n");
                continue;
            }
            if (c == '\u2028')
            {
                sb.Append("\\u2028");
                continue;
            }
            if (c == '\u2029')
            {
                sb.Append("\\u2029");
                continue;
            }
            if (c == '\\' || c == '\'')
            {
                sb.Append('\\');
            }
            sb.Append(c);
        }
        return $"window.__stealthSetLang && window.__stealthSetLang('{sb}')";
    }

    public static string StepMediaJs(bool forward, int scene)
    {
        switch (scene)
        {
            case 1:
                return BuildArrowKeyJs(forward);
            case 2:
                return BuildSeekVideosJs(forward ? 10.0 : -10.0);
            case 3:
                return forward ? NovelPageForwardJs : NovelPageBackwardJs;
            case 4:
                return ScrollJs(forward ? 0.72 : -0.72);
            default:
                return BuildArrowKeyJs(forward);
        }
    }

    public static string ScrollJs(double fraction)
    {
        string value = double.IsNaN(fraction) || double.IsInfinity(fraction)
            ? "0.00"
            : fraction.ToString("0.00", CultureInfo.InvariantCulture);
        return $"window.scrollBy({{ top: Math.round(window.innerHeight * {value}), behavior: 'smooth' }})";
    }

    public static string BuildLocalVideoHtml(string videoUrl, string title)
    {
        string safeUrl = HtmlEscape(videoUrl ?? "");
        string safeTitle = HtmlEscape(title ?? "");
        return $$"""
<!doctype html>
<html lang="zh">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="dark">
<title>{{safeTitle}}</title>
<style>
  html, body {
    margin: 0;
    padding: 0;
    width: 100%;
    height: 100%;
    background: transparent;
    background-color: rgba(10, 12, 16, 0);
    color: #f5f6f8;
    overflow: hidden;
  }
  video {
    position: fixed;
    inset: 0;
    display: block;
    width: 100vw;
    height: 100vh;
    max-width: 100vw;
    max-height: 100vh;
    margin: 0;
    padding: 0;
    border: 0;
    outline: none;
    object-fit: contain;
    background: transparent;
  }
</style>
</head>
<body>
<video id="local-video" src="{{safeUrl}}" title="{{safeTitle}}" autoplay loop playsinline controls preload="auto"></video>
</body>
</html>
""";
    }

    public static string JsonLiteral(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\u2028': sb.Append("\\u2028"); break;
                case '\u2029': sb.Append("\\u2029"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string FormatChannel(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "0.000";
        return value.ToString("0.000", CultureInfo.InvariantCulture);
    }

    private static string BuildArrowKeyJs(bool forward)
    {
        string key = forward ? "ArrowDown" : "ArrowUp";
        int code = forward ? 40 : 38;
        return $$"""
(function () {
  var key = '{{key}}';
  var code = {{code}};
  function fire(target) {
    if (!target) return;
    try {
      var opts = { key: key, code: key, keyCode: code, which: code, bubbles: true, cancelable: true };
      target.dispatchEvent(new KeyboardEvent('keydown', opts));
      target.dispatchEvent(new KeyboardEvent('keyup', opts));
    } catch (e) {}
  }
  var target = document.activeElement || document.body || document.documentElement;
  if (target && target.tagName && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) {
    target = document.body || document.documentElement;
  }
  fire(target);
  return true;
})()
""";
    }

    private static string BuildSeekVideosJs(double seconds)
    {
        string delta = seconds.ToString("0.0", CultureInfo.InvariantCulture);
        return $$"""
(function () {
  var delta = {{delta}};
  var vs = document.querySelectorAll('video');
  var count = 0;
  for (var i = 0; i < vs.length; i++) {
    var v = vs[i];
    try {
      if (!v || !isFinite(v.currentTime)) continue;
      var maxTime = (isFinite(v.duration) && v.duration > 0) ? v.duration - 0.1 : 1e9;
      v.currentTime = Math.max(0, Math.min(maxTime, v.currentTime + delta));
      count++;
    } catch (e) {}
  }
  return count;
})()
""";
    }

    private static string HtmlEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&#39;"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
