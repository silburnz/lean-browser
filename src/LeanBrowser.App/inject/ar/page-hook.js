/**
 * Auto Refresh — main-world hook. StandingInRed Studios.
 *
 * Runs in the page's own JavaScript world so it can read AngularJS scopes
 * and globals such as bookAppointmentUrl. The isolated content script talks
 * to it with a synchronous custom event on the clicked element.
 */
(function () {
  'use strict';
  if (window.__autoRefreshPageHook) return;
  window.__autoRefreshPageHook = true;

  var EVENT = 'ar-auto-refresh-probe';
  var ID_KEYS = ['Id', 'OrderId', 'orderId', 'id', 'OrderID', 'order_id', 'ID'];
  var WRAPPERS = ['order', 'Order', 'item', 'Item', 'row', 'Row', 'model', 'vm', 'entity', 'data', 'selectedOrder', 'currentOrder', 'orderItem'];
  var INTERNAL_ID_RE = /^\d{1,18}$/;
  var GUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  var DISPLAY_ORDER_RE = /^(CPM|ASC|CAMS|JOB|ORD|WO)[- ]?\d{4,}$/i;

  function isInternalOrderId(val) {
    if (val == null || val === '') return null;
    if (typeof val === 'number' && isFinite(val) && val > 0 && Math.floor(val) === val) return String(val);
    var s = String(val).trim();
    if (DISPLAY_ORDER_RE.test(s)) return null;
    if (INTERNAL_ID_RE.test(s)) return s;
    if (GUID_RE.test(s)) return s;
    return null;
  }

  function ownKeys(obj) {
    if (!obj || (typeof obj !== 'object' && typeof obj !== 'function')) return [];
    try {
      return Object.keys(obj).filter(function (k) {
        return k.charAt(0) !== '$' && k !== 'this' && k !== 'constructor';
      });
    } catch (_) {
      return [];
    }
  }

  function readIdFromObject(obj, depth) {
    if (!obj || typeof obj !== 'object' || depth > 2) return null;
    var i, id;
    for (i = 0; i < ID_KEYS.length; i++) {
      try {
        if (!Object.prototype.hasOwnProperty.call(obj, ID_KEYS[i])) continue;
        id = isInternalOrderId(obj[ID_KEYS[i]]);
        if (id) return { id: id, key: ID_KEYS[i] };
      } catch (_) {
        /* getter threw */
      }
    }
    if (depth >= 2) return null;
    for (i = 0; i < WRAPPERS.length; i++) {
      try {
        if (obj[WRAPPERS[i]] && typeof obj[WRAPPERS[i]] === 'object') {
          var found = readIdFromObject(obj[WRAPPERS[i]], depth + 1);
          if (found) return found;
        }
      } catch (_) {
        /* ignore */
      }
    }
    return null;
  }

  function collectIdLikes(obj, into, depth) {
    if (!obj || typeof obj !== 'object' || depth > 1) return;
    var keys = ownKeys(obj);
    for (var i = 0; i < keys.length; i++) {
      var key = keys[i];
      if (!/id$/i.test(key) && ID_KEYS.indexOf(key) === -1) continue;
      try {
        var id = isInternalOrderId(obj[key]);
        if (id && into.length < 8) into.push({ key: key, value: id });
      } catch (_) {
        /* ignore */
      }
    }
  }

  function walkScope(start) {
    var scope = start;
    var keys = [];
    var idLikes = [];
    var seen = 0;
    var found = null;
    while (scope && seen < 8) {
      var sk = ownKeys(scope);
      for (var i = 0; i < sk.length; i++) {
        if (keys.indexOf(sk[i]) === -1) keys.push(sk[i]);
      }
      collectIdLikes(scope, idLikes, 0);
      try {
        if (scope.order) collectIdLikes(scope.order, idLikes, 0);
      } catch (_) {
        /* ignore */
      }
      if (!found) found = readIdFromObject(scope, 0);
      try {
        scope = scope.$parent;
      } catch (_) {
        scope = null;
      }
      seen++;
    }
    return { id: found && found.id, sourceKey: found && found.key, keys: keys.slice(0, 40), idLikes: idLikes };
  }

  function angularScopeFor(el) {
    if (!el || !window.angular || !window.angular.element) return null;
    try {
      var wrapped = window.angular.element(el);
      if (!wrapped) return null;
      if (typeof wrapped.scope === 'function') {
        var s = wrapped.scope();
        if (s) return s;
      }
      if (typeof wrapped.isolateScope === 'function') {
        var iso = wrapped.isolateScope();
        if (iso) return iso;
      }
    } catch (_) {
      return null;
    }
    return null;
  }

  function literalIdFromNgClick(text) {
    var s = String(text || '');
    var m = s.match(/\((['"]?)(\d{1,18}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\1\)/i);
    if (m) return isInternalOrderId(m[2]);
    return null;
  }

  function stringOf(val) {
    if (val == null) return '';
    try {
      return String(val);
    } catch (_) {
      return '';
    }
  }

  document.addEventListener(
    EVENT,
    function (event) {
      var el = event.target;
      if (!el || !el.setAttribute) return;
      var ngClick = '';
      try {
        ngClick = (el.getAttribute && (el.getAttribute('ng-click') || el.getAttribute('data-ng-click'))) || '';
      } catch (_) {
        ngClick = '';
      }
      var walked = { id: null, sourceKey: null, keys: [], idLikes: [] };
      var scope = angularScopeFor(el);
      if (scope) walked = walkScope(scope);
      var fromNg = literalIdFromNgClick(ngClick);
      var result = {
        orderId: walked.id || fromNg || null,
        source: walked.id ? 'angular-scope' : fromNg ? 'ng-click' : null,
        sourceKey: walked.sourceKey || null,
        ngClick: ngClick,
        scopeKeys: walked.keys,
        idLikes: walked.idLikes,
        bookAppointmentUrl: stringOf(window.bookAppointmentUrl),
        bookingUrl: stringOf(window.bookingUrl),
        angularPresent: !!(window.angular && window.angular.element),
      };
      try {
        el.setAttribute('data-ar-probe-result', JSON.stringify(result));
      } catch (_) {
        /* ignore */
      }
    },
    true,
  );
})();
