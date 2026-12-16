'use strict';

if (globalThis.__autoRefreshContentLoaded) {
  /* already injected in this frame after an on-demand inject */
} else {
globalThis.__autoRefreshContentLoaded = true;

let armTimer = null;
let tickTimer = null;
let lastTypeAt = 0;
let pickActive = false;
let apptLinkNewWindow = true;
let lastStatus = null;

const TYPING_GRACE_MS = 1500;
const FILTER_WATCH_MS = 2500;

function locate() {
  return globalThis.ARLocate;
}

function bookApi() {
  return globalThis.ARApptLink;
}

function snapApi() {
  return globalThis.ARFilterSnap;
}

function diagApi() {
  return globalThis.ARDiag;
}

function clearTimers() {
  if (armTimer != null) {
    clearTimeout(armTimer);
    armTimer = null;
  }
  if (tickTimer != null) {
    clearInterval(tickTimer);
    tickTimer = null;
  }
}

function send(type, extra) {
  try {
    return chrome.runtime.sendMessage(Object.assign({ type }, extra || {}));
  } catch (_) {
    return Promise.reject(_);
  }
}

function startTicks() {
  if (tickTimer != null) return;
  tickTimer = setInterval(() => {
    send('TICK').catch(() => {});
  }, 1000);
}

function arm(nextRefreshAt) {
  if (armTimer != null) {
    clearTimeout(armTimer);
    armTimer = null;
  }
  const delay = Math.max(0, Number(nextRefreshAt) - Date.now());
  armTimer = setTimeout(() => {
    armTimer = null;
    send('CONTENT_DUE').catch(() => {});
  }, delay);
  startTicks();
}

function recordTyping(event) {
  const loc = locate();
  if (!loc) return;
  const t = event.target;
  if (loc.isSearchInput(t)) lastTypeAt = Date.now();
}

document.addEventListener('keydown', recordTyping, true);
document.addEventListener('input', recordTyping, true);

function clickElement(el) {
  if (!el) return false;
  try {
    if (typeof el.click === 'function') {
      el.click();
      return true;
    }
    el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window }));
    return true;
  } catch (_) {
    return false;
  }
}

function resolveRefreshTarget(mode, pickedButton) {
  const loc = locate();
  if (!loc) return { el: null, reason: 'no-locator' };
  if (mode === 'click-search') {
    return { el: loc.findSearchButton(document), reason: 'not-found', name: 'Search' };
  }
  if (mode === 'click-refresh') {
    return { el: loc.findRefreshButton(document), reason: 'not-found', name: 'Refresh' };
  }
  if (mode === 'click-picked') {
    const el = loc.resolvePicked(document, pickedButton);
    return { el, reason: el ? 'ok' : 'not-found', name: loc.describePickedForUi(pickedButton) || 'picked button' };
  }
  return { el: null, reason: 'bad-mode', name: 'button' };
}

function watchFilters(before) {
  const snap = snapApi();
  if (!snap || !before) return;
  let done = false;
  let debounce = null;
  const finish = () => {
    if (done) return;
    done = true;
    if (debounce) clearTimeout(debounce);
    try { observer.disconnect(); } catch (_) { /* ignore */ }
    const after = snap.snapshot(document);
    if (snap.changed(before, after)) {
      send('FILTERS_CHANGED', { before, after }).catch(() => {});
    }
  };
  const observer = new MutationObserver(() => {
    if (debounce) clearTimeout(debounce);
    debounce = setTimeout(finish, 400);
  });
  const root = document.documentElement || document.body;
  if (root) {
    observer.observe(root, { childList: true, subtree: true, characterData: true });
  }
  setTimeout(finish, FILTER_WATCH_MS);
}

function performClickRefresh(msg) {
  const loc = locate();
  const mode = msg && msg.mode;
  if (!mode || mode === 'reload') {
    return { ok: false, reason: 'reload-mode' };
  }
  if (loc && loc.userIsTypingInSearch(document, lastTypeAt, Date.now(), TYPING_GRACE_MS)) {
    return { ok: false, reason: 'typing', clicked: false };
  }
  const found = resolveRefreshTarget(mode, msg && msg.pickedButton);
  if (found.el && loc && loc.isUnsafeRefreshTarget(found.el)) {
    return { ok: false, reason: 'unsafe', clicked: false, name: found.name };
  }
  if (!found.el) {
    return { ok: false, reason: 'not-found', clicked: false, name: found.name };
  }
  const before = snapApi() ? snapApi().snapshot(document) : '';
  const clicked = clickElement(found.el);
  if (!clicked) {
    return { ok: false, reason: 'click-failed', clicked: false, name: found.name };
  }
  watchFilters(before);
  lastStatus = 'clicked';
  return {
    ok: true,
    clicked: true,
    name: found.name,
    filterSnapshot: before,
    looksLikeOrdersScreen: !!(loc && loc.looksLikeOrdersScreen(document)),
  };
}

function removePickUi() {
  document.documentElement.classList.remove('ar-pick-mode');
  const banner = document.querySelector('.ar-pick-banner');
  if (banner) banner.remove();
}

function startPickMode() {
  pickActive = true;
  document.documentElement.classList.add('ar-pick-mode');
  if (!document.querySelector('.ar-pick-banner')) {
    const banner = document.createElement('div');
    banner.className = 'ar-pick-banner';
    banner.setAttribute('role', 'status');
    banner.innerHTML = '<strong>Click the button</strong> Auto Refresh should use to update this list. Press Esc to cancel.';
    (document.body || document.documentElement).appendChild(banner);
  }
}

function cancelPickMode(reason) {
  if (!pickActive) return;
  pickActive = false;
  removePickUi();
  send('PICK_CANCELLED', { reason: reason || 'cancel' }).catch(() => {});
}

function finishPick(el) {
  const loc = locate();
  pickActive = false;
  removePickUi();
  if (!el || !loc) {
    send('PICK_CANCELLED', { reason: 'no-element' }).catch(() => {});
    return;
  }
  if (loc.isUnsafeRefreshTarget(el)) {
    send('PICK_CANCELLED', { reason: 'unsafe' }).catch(() => {});
    return;
  }
  const desc = loc.describeElement(el);
  send('PICK_DONE', { pickedButton: desc, label: loc.describePickedForUi(desc) }).catch(() => {});
}

function probeMainWorld(el) {
  if (!el || !el.dispatchEvent) return null;
  try {
    el.dispatchEvent(new CustomEvent('ar-auto-refresh-probe', { bubbles: true, cancelable: true }));
    const raw = el.getAttribute && el.getAttribute('data-ar-probe-result');
    if (el.removeAttribute) el.removeAttribute('data-ar-probe-result');
    if (!raw) return null;
    return JSON.parse(raw);
  } catch (_) {
    return null;
  }
}

function handleApptLinkClick(event) {
  if (pickActive) return;
  if (!apptLinkNewWindow) return;
  if (!event.isTrusted) return;
  const api = bookApi();
  if (!api) return;
  const el = api.findApptLinkFromEvent(event.target, document);
  if (!el) return;

  const diag = diagApi() ? diagApi().snapshotElement(el, location.href) : null;
  const classified = api.classify(el, location.href);
  const probe = probeMainWorld(el);
  const row = api.rowOf(el);
  const fromRow = api.extractOrderIdFromRow(row);
  const fromData = api.extractOrderIdFromData(el, row);
  const ngClick = (probe && probe.ngClick) || api.ngClickOf(el) || '';
  const orderId = (probe && probe.orderId) || fromRow.id || fromData.id || null;
  const template = (probe && (probe.bookAppointmentUrl || probe.bookingUrl)) || '';
  const returnUrl = api.currentReturnUrl(location);

  let url = classified.url || null;
  let kind = classified.kind;
  let source = classified.source;

  if (!url && orderId) {
    url = api.buildBookAppointmentUrl(orderId, {
      template,
      bookAppointmentUrl: template,
      returnUrl,
      base: location.href,
    });
    kind = 'order-id';
    source = (probe && probe.orderId && probe.source) || fromRow.source || fromData.source || 'order-id';
  }

  if (!url) {
    const linkHrefs = (fromRow.links || []).map((href) => (diagApi() ? diagApi().redactUrl(href, location.href) : href));
    send('APPT_LINK_DIAG', {
      result: 'no-id',
      intercepted: false,
      ngClick: diagApi() ? diagApi().redact(ngClick) : ngClick,
      rowLinks: linkHrefs,
      scopeKeys: (probe && probe.scopeKeys) || [],
      idLikes: (probe && probe.idLikes) || [],
      angularPresent: !!(probe && probe.angularPresent),
      diagnostic: diag,
    }).catch(() => {});
    return;
  }

  event.preventDefault();
  event.stopPropagation();
  if (event.stopImmediatePropagation) event.stopImmediatePropagation();

  send('OPEN_WINDOW', {
    url,
    kind,
    source,
    fallback: false,
    orderId: diagApi() ? diagApi().redact(String(orderId || '')) : String(orderId || ''),
    diagnostic: Object.assign({}, diag || {}, {
      ngClick: diagApi() ? diagApi().redact(ngClick) : ngClick,
    }),
  }).catch(() => {});
}

document.addEventListener(
  'click',
  (event) => {
    if (pickActive) {
      event.preventDefault();
      event.stopPropagation();
      if (event.stopImmediatePropagation) event.stopImmediatePropagation();
      const loc = locate();
      const target = loc ? loc.closestClickable(event.target) || event.target : event.target;
      finishPick(target);
      return;
    }
    handleApptLinkClick(event);
  },
  true,
);

document.addEventListener('keydown', (event) => {
  if (pickActive && event.key === 'Escape') {
    event.preventDefault();
    cancelPickMode('escape');
  }
}, true);

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (!msg || !msg.type) return;
  if (msg.type === 'ARM' && msg.nextRefreshAt) {
    arm(msg.nextRefreshAt);
    if (msg.apptLinkNewWindow != null) apptLinkNewWindow = !!msg.apptLinkNewWindow;
  } else if (msg.type === 'DISARM') {
    clearTimers();
  } else if (msg.type === 'CLICK_REFRESH') {
    sendResponse(performClickRefresh(msg));
    return true;
  } else if (msg.type === 'START_PICK') {
    startPickMode();
    sendResponse({ ok: true });
    return true;
  } else if (msg.type === 'CANCEL_PICK') {
    cancelPickMode('cancelled');
    sendResponse({ ok: true });
    return true;
  } else if (msg.type === 'SET_APPT_LINK') {
    apptLinkNewWindow = msg.enabled !== false;
    sendResponse({ ok: true });
    return true;
  } else if (msg.type === 'PROBE') {
    const loc = locate();
    sendResponse({
      ok: true,
      looksLikeOrdersScreen: !!(loc && loc.looksLikeOrdersScreen(document)),
      hasSearch: !!(loc && loc.findSearchButton(document)),
      hasRefresh: !!(loc && loc.findRefreshButton(document)),
    });
    return true;
  }
});

chrome.storage.onChanged.addListener((changes, area) => {
  if (area !== 'local') return;
  if (changes.apptLinkNewWindow) {
    apptLinkNewWindow = changes.apptLinkNewWindow.newValue !== false;
  }
});

send('CONTENT_READY')
  .then((res) => {
    if (res && res.armed && res.nextRefreshAt) arm(res.nextRefreshAt);
    if (res && res.apptLinkNewWindow != null) apptLinkNewWindow = !!res.apptLinkNewWindow;
  })
  .catch(() => {});

try {
  chrome.storage.local.get('apptLinkNewWindow').then((data) => {
    if (Object.prototype.hasOwnProperty.call(data, 'apptLinkNewWindow')) {
      apptLinkNewWindow = data.apptLinkNewWindow !== false;
    }
  }).catch(() => {});
} catch (_) {
  /* storage may be unavailable */
}
}
