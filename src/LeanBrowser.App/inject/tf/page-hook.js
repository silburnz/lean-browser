/**
 * Total Filters — MAIN-world hook for AngularJS. StandingInRed Studios.
 * Isolated content scripts cannot see the page's angular/jQuery. This file is
 * injected into the page so we can read vm.selection, call vm.toggleSelection,
 * set ng-model on <select>s, and $apply.
 */
(function () {
  'use strict';
  if (window.__tfPageHook) return;
  window.__tfPageHook = true;

  function tidy(s) {
    return String(s || '').replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim();
  }
  function looseKey(s) {
    return tidy(s).toLowerCase().replace(/[\u2010-\u2015\u2212]/g, '-').replace(/[^a-z0-9]+/g, ' ').replace(/\s+/g, ' ').trim();
  }
  function looseEqual(a, b) {
    var ka = looseKey(a), kb = looseKey(b);
    return !!ka && ka === kb;
  }

  function itemText(item) {
    if (item == null) return '';
    if (typeof item === 'string' || typeof item === 'number') return String(item);
    var keys = ['name', 'label', 'text', 'title', 'displayName', 'display', 'value', 'Description', 'Name', 'Text', 'Label', 'Value', 'caption'];
    for (var i = 0; i < keys.length; i++) {
      if (item[keys[i]] != null && String(item[keys[i]]).trim()) return String(item[keys[i]]);
    }
    try { if (typeof item.toString === 'function' && item.toString !== Object.prototype.toString) return String(item.toString()); } catch (e) {}
    return '';
  }

  function hasToggle(obj) {
    return obj && typeof obj.toggleSelection === 'function';
  }

  function selectionOf(obj) {
    if (!obj) return null;
    var names = ['selection', 'selected', 'selectedItems', 'selectedValues', 'values', 'model', 'ngModel'];
    for (var i = 0; i < names.length; i++) {
      if (Array.isArray(obj[names[i]])) return { owner: obj, key: names[i], list: obj[names[i]] };
    }
    return null;
  }

  function optionsOf(obj) {
    if (!obj) return [];
    var names = ['options', 'items', 'available', 'availableOptions', 'availableItems', 'choices', 'list', 'data', 'source', 'allItems', 'filteredItems', 'valuesList'];
    for (var i = 0; i < names.length; i++) {
      if (Array.isArray(obj[names[i]]) && obj[names[i]] !== (selectionOf(obj) && selectionOf(obj).list)) {
        return obj[names[i]];
      }
    }
    return [];
  }

  function consider(obj, scope, bag) {
    if (!obj || bag.vm) return;
    if (hasToggle(obj) && (selectionOf(obj) || optionsOf(obj).length || obj.selection)) {
      bag.vm = obj;
      bag.scope = scope;
    }
  }

  function findVm(el) {
    if (!window.angular || !el) return null;
    var bag = { vm: null, scope: null };
    var node = el;
    var hops = 0;
    while (node && hops < 20) {
      try {
        var a = window.angular.element(node);
        var scope = a.scope && a.scope();
        var s = scope;
        var depth = 0;
        while (s && depth < 12) {
          consider(s.vm, s, bag);
          consider(s, s, bag);
          if (s.$parent && s.$parent.vm) consider(s.$parent.vm, s.$parent, bag);
          s = s.$parent;
          depth++;
        }
        try {
          var ctrl = a.controller && a.controller();
          consider(ctrl, scope, bag);
          if (ctrl && ctrl.vm) consider(ctrl.vm, scope, bag);
        } catch (e2) { /* no controller */ }
        if (bag.vm) return bag;
      } catch (e) { /* ignore */ }
      node = node.parentElement;
      hops++;
    }
    return bag.vm ? bag : null;
  }

  function applyScope(scope) {
    if (!scope || typeof scope.$apply !== 'function') return;
    try {
      if (!scope.$$phase) scope.$apply();
    } catch (e) { /* already applying or no digest */ }
  }

  function notify(el) {
    var notes = [];
    try {
      if (window.jQuery) {
        window.jQuery(el).trigger('input').trigger('change');
        notes.push('jquery');
      }
    } catch (e) { notes.push('jquery-fail'); }
    try {
      if (window.angular) {
        var ng = window.angular.element(el);
        try { ng.triggerHandler('input'); } catch (e1) {}
        try { ng.triggerHandler('change'); } catch (e2) {}
        var scope = ng.scope && ng.scope();
        applyScope(scope);
        notes.push('angular');
      }
    } catch (e) { notes.push('angular-fail'); }
    return { ok: true, notes: notes };
  }

  function setSelect(el, wanted) {
    if (!el || el.tagName !== 'SELECT') return { ok: false, reason: 'not a select' };
    var match = null;
    for (var i = 0; i < (el.options || []).length; i++) {
      var opt = el.options[i];
      var label = tidy(opt.text || opt.label || opt.textContent || opt.value || '');
      if (looseEqual(label, wanted) || looseEqual(opt.value, wanted)) { match = opt; break; }
    }
    if (!match) return { ok: false, reason: 'no option for ' + wanted };
    el.value = match.value;
    try { match.selected = true; } catch (e) {}
    var used = [];
    try {
      if (window.angular) {
        var ng = window.angular.element(el);
        var ngModel = null;
        try { ngModel = ng.controller && ng.controller('ngModel'); } catch (e1) {}
        var scope = ng.scope && ng.scope();
        if (ngModel && typeof ngModel.$setViewValue === 'function') {
          ngModel.$setViewValue(match.value);
          if (typeof ngModel.$render === 'function') ngModel.$render();
          used.push('ngModel');
        }
        try { ng.triggerHandler('input'); } catch (e2) {}
        try { ng.triggerHandler('change'); } catch (e3) {}
        applyScope(scope);
        used.push('angular');
      }
    } catch (e) { used.push('angular-fail'); }
    try { el.dispatchEvent(new Event('input', { bubbles: true })); } catch (e4) {}
    try { el.dispatchEvent(new Event('change', { bubbles: true })); } catch (e5) {}
    try { if (window.jQuery) window.jQuery(el).trigger('input').trigger('change'); } catch (e6) {}
    return { ok: true, value: match.value, used: used };
  }

  function setSelection(el, wantedTexts) {
    wantedTexts = wantedTexts || [];
    var found = findVm(el);
    if (!found || !found.vm) return { ok: false, reason: 'no vm.toggleSelection' };
    var vm = found.vm;
    var scope = found.scope;
    var selInfo = selectionOf(vm);
    var available = optionsOf(vm).slice();
    // If options are empty, also scan selection for identity of already-selected items.
    var added = 0, removed = 0, missing = [];

    function currentlySelected() {
      var info = selectionOf(vm);
      return (info && info.list) ? info.list.slice() : [];
    }
    function isWanted(item) {
      return wantedTexts.some(function (w) { return looseEqual(itemText(item), w); });
    }
    function isSelected(item) {
      return currentlySelected().some(function (s) { return looseEqual(itemText(s), itemText(item)) || s === item; });
    }

    currentlySelected().forEach(function (item) {
      if (!isWanted(item)) {
        try { vm.toggleSelection(item); removed++; } catch (e) { missing.push('remove-fail ' + itemText(item)); }
      }
    });
    wantedTexts.forEach(function (w) {
      if (currentlySelected().some(function (s) { return looseEqual(itemText(s), w); })) return;
      var match = available.find(function (item) { return looseEqual(itemText(item), w); });
      if (!match) {
        // Sometimes the option list holds strings.
        match = available.find(function (item) { return looseEqual(String(item), w); }) || null;
      }
      if (!match) { missing.push(w); return; }
      try { vm.toggleSelection(match); added++; } catch (e) { missing.push('add-fail ' + w); }
    });
    applyScope(scope);
    var finalSel = currentlySelected().map(itemText);
    var ok = missing.length === 0 && wantedTexts.every(function (w) {
      return finalSel.some(function (s) { return looseEqual(s, w); });
    }) && finalSel.every(function (s) {
      return wantedTexts.some(function (w) { return looseEqual(s, w); });
    });
    return { ok: ok, added: added, removed: removed, missing: missing, selection: finalSel, via: 'toggleSelection' };
  }

  function writeResult(el, result) {
    try { el.setAttribute('data-tf-hook-result', JSON.stringify(result)); } catch (e) {}
  }

  document.addEventListener('tf-page-command', function (e) {
    var detail = e.detail || {};
    var el = e.target;
    if (!el) return;
    var result = { ok: false, reason: 'unknown cmd' };
    try {
      if (detail.cmd === 'setSelection') result = setSelection(el, detail.values || []);
      else if (detail.cmd === 'setSelect') result = setSelect(el, detail.value);
      else if (detail.cmd === 'notify') result = notify(el);
      else if (detail.cmd === 'ping') result = { ok: true, angular: !!window.angular, jquery: !!(window.jQuery || window.$) };
    } catch (err) {
      result = { ok: false, reason: String(err && err.message || err) };
    }
    writeResult(el, result);
  }, true);

  document.addEventListener('tf-page-notify', function (e) {
    if (e.target) notify(e.target);
  }, true);
})();
