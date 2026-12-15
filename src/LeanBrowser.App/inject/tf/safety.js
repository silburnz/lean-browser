/**
 * Total Filters — hard safety gate for every click. StandingInRed Studios.
 *
 * Only filter controls may be clicked: the toolbar Filter button, and inside
 * the Filter modal the Field/Operation selects, Value(s) tags and dropdown,
 * row ×, Reset, OK and Cancel.
 *
 * Never click booking, allocation, release, save-order, or any order data.
 */
(function (root) {
  'use strict';

  var Parse = root.TFParse;
  if (!Parse && typeof require === 'function') {
    try { Parse = require('./parse.js'); } catch (e) { /* optional */ }
  }

  var DANGER = /\b(bookings?|booked|book\b|allocat(?:e|ed|ion|ing)|reassign|assign(?:ment|ed)?|release(?:d)?|save[ -]?order|save[ -]?job|submit[ -]?order|confirm[ -]?booking)\b/i;

  // Words that look dangerous in isolation but appear inside innocent filter values.
  // We still block when they are the *action* of a control (button/link).
  var FILTER_FIELD = /^(contract|work\s*streams?|order\s*status|status|team|filters?)$/i;
  var APPLY_WORDS = /^(apply|search|ok|okay|done|clear|reset|cancel|close|select all|clear all|deselect all|filters?|edit filters?|show filters?|hide filters?|filter options|not|exclude|include|is not)$/i;

  var MAX_BLOCKS = 40;
  var blocks = [];

  function tidy(s) {
    return String(s || '').replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').trim();
  }


  function isInFilterUi(el) {
    if (!el || !el.closest) return false;
    if (el.closest('[data-tf-filter-modal], [data-tf-filter-panel], [data-tf-safe], .tm-filter-panel')) return true;
    if (Parse && typeof Parse.isInsideFilterModal === 'function') return Parse.isInsideFilterModal(el);
    var modal = el.closest('.modal, [role="dialog"], .modal-dialog, .modal-content');
    if (!modal) return false;
    var root = modal;
    if (modal.classList && modal.classList.contains('modal-dialog') && modal.closest) root = modal.closest('.modal') || modal;
    if (root.classList && root.classList.contains('modal-content') && root.closest) root = root.closest('.modal') || root;
    var titleEl = root.querySelector && root.querySelector('.modal-title, .modal-header h4, .modal-header h3, [class*="modal-title"]');
    var title = tidy(titleEl && (titleEl.innerText || titleEl.textContent) || '');
    if (/^\s*filters?\s*$/i.test(title)) return true;
    var text = tidy((root.innerText || root.textContent || '')).slice(0, 2000);
    return /\bField\b/i.test(text) && /\bOperation\b/i.test(text) && /Value/i.test(text);
  }

  function descriptorFromElement(el) {
    if (!el || !el.tagName) {
      return el && typeof el === 'object' ? {
        tag: String(el.tag || el.tagName || '').toLowerCase(),
        role: String(el.role || ''),
        text: tidy(el.text || el.label || el.name || ''),
        name: tidy(el.name || el.label || el.text || ''),
        id: String(el.id || ''),
        className: String(el.className || el.classes || ''),
        aria: el.aria || {},
        type: String(el.type || ''),
        inFilterPanel: !!el.inFilterPanel,
        inTable: !!el.inTable,
      } : null;
    }
    var aria = {};
    ['label', 'labelledby', 'describedby', 'haspopup', 'expanded', 'pressed', 'checked', 'selected', 'role'].forEach(function (k) {
      var a = el.getAttribute && el.getAttribute('aria-' + k);
      if (a) aria[k] = a;
    });
    var role = (el.getAttribute && el.getAttribute('role')) || el.role || aria.role || '';
    var labelled = '';
    if (el.getAttribute && el.getAttribute('aria-labelledby') && el.ownerDocument) {
      labelled = tidy(el.getAttribute('aria-labelledby').split(/\s+/).map(function (id) {
        var n = el.ownerDocument.getElementById(id);
        return n ? n.textContent : '';
      }).join(' '));
    }
    var labelText = '';
    if (el.id && el.ownerDocument) {
      var lab = el.ownerDocument.querySelector('label[for="' + CSS.escape(el.id) + '"]');
      if (lab) labelText = tidy(lab.textContent);
    }
    if (!labelText && el.closest) {
      var wrap = el.closest('label');
      if (wrap) labelText = tidy(wrap.textContent);
    }
    var text = tidy(el.innerText || el.textContent || '');
    if (text.length > 80) text = text.slice(0, 80);
    return {
      tag: el.tagName.toLowerCase(),
      role: role,
      text: text,
      name: tidy(el.getAttribute && (el.getAttribute('aria-label') || el.getAttribute('title') || el.getAttribute('name')) || '') || labelled || labelText || text,
      id: el.id || '',
      className: String(el.className || ''),
      aria: aria,
      type: (el.getAttribute && el.getAttribute('type')) || el.type || '',
      inFilterPanel: isInFilterUi(el),
      inTable: !!(el.closest && el.closest('table') && !isInFilterUi(el) && !el.closest('[role="listbox"], [role="menu"], .dropdown-menu')),
    };
  }

  function blob(d) {
    if (!d) return '';
    return [d.tag, d.role, d.type, d.text, d.name, d.id, d.className, JSON.stringify(d.aria || {})].join(' ');
  }

  function isFilterOpenerName(name) {
    return /^(filters?|edit filters?|show filters?|filter options|toggle filters?)$/i.test(tidy(name));
  }

  function isApplyName(name) {
    return APPLY_WORDS.test(tidy(name));
  }

  function isFilterFieldName(name) {
    var n = tidy(name).replace(/[:…]+$/, '');
    return FILTER_FIELD.test(n) || /^(contract|work\s*streams?|order\s*status|team)\b/i.test(n);
  }

  function looksDangerousAction(d) {
    var name = tidy(d && (d.name || d.text) || '');
    // Short action labels (buttons/links) with danger words are blocked even
    // inside a filter panel — "Allocate" is never a filter control.
    if (DANGER.test(name)) return true;
    if (d && DANGER.test(String(d.id || ''))) return true;
    if (d && DANGER.test(String(d.className || ''))) return true;
    return false;
  }

  /**
   * Return { allow, reason }. Never throws.
   */
  function classify(elOrDesc, ctx) {
    ctx = ctx || {};
    var d = elOrDesc && elOrDesc.tagName ? descriptorFromElement(elOrDesc) : descriptorFromElement(elOrDesc);
    if (!d) return { allow: false, reason: 'no element', desc: d };

    if (looksDangerousAction(d)) {
      return { allow: false, reason: 'blocked: booking/allocation/release/save-order control', desc: d };
    }

    if (d.inTable && !ctx.allowTable) {
      return { allow: false, reason: 'blocked: inside an order table', desc: d };
    }

    var name = tidy(d.name || d.text);
    var role = String(d.role || '').toLowerCase();
    var tag = String(d.tag || '').toLowerCase();
    var type = String(d.type || '').toLowerCase();

    if (isApplyName(name) || isFilterOpenerName(name) || isFilterFieldName(name)) {
      return { allow: true, reason: 'filter command: ' + name, desc: d };
    }

    // Options / checkboxes / switches inside a filter panel or a listbox/menu.
    var optionRole = /^(option|menuitem|menuitemcheckbox|checkbox|switch|listbox|combobox|listitem)$/.test(role);
    var optionTag = (tag === 'option') || (tag === 'input' && /^(checkbox|radio)$/.test(type)) || tag === 'select';
    var inPanel = d.inFilterPanel || !!ctx.inFilterPanel;
    if ((optionRole || optionTag) && inPanel) {
      return { allow: true, reason: 'filter option', desc: d };
    }

    // A labelled control whose accessible name is a known field or an option value
    // we are trying to set (ctx.wantedNames).
    if (ctx.wantedNames && name) {
      var hit = ctx.wantedNames.some(function (w) {
        return tidy(w).toLowerCase() === name.toLowerCase() || name.toLowerCase().indexOf(tidy(w).toLowerCase()) >= 0;
      });
      if (hit && (inPanel || optionRole || optionTag || tag === 'button' || tag === 'label')) {
        return { allow: true, reason: 'wanted filter value', desc: d };
      }
    }

    if (inPanel && (tag === 'button' || tag === 'input' || tag === 'select' || tag === 'label' || tag === 'span' || tag === 'a' || tag === 'i' || optionRole)) {
      // Generic control inside the Filter modal (tags, row ×, caret, Reset, OK).
      // Still refuse if the name looks like an order action (caught above).
      return { allow: true, reason: 'control inside filter panel', desc: d };
    }

    return { allow: false, reason: 'not a recognised filter control', desc: d };
  }

  function allow(el, ctx) {
    return classify(el, ctx).allow;
  }

  function recordBlock(el, why) {
    var d = descriptorFromElement(el);
    var rec = { at: new Date().toISOString(), reason: why || (d && classify(d).reason), tag: d && d.tag, role: d && d.role, name: d && d.name ? String(d.name).slice(0, 80) : '', className: d && d.className };
    blocks.push(rec);
    if (blocks.length > MAX_BLOCKS) blocks = blocks.slice(-MAX_BLOCKS);
    return rec;
  }

  function takeBlocks() { return blocks.slice(); }
  function clearBlocks() { blocks = []; }

  /**
   * Click only if the safety gate allows it. Returns false if blocked.
   */
  function safeClick(el, ctx) {
    var v = classify(el, ctx);
    if (!v.allow) {
      recordBlock(el, v.reason);
      return false;
    }
    try {
      if (typeof el.scrollIntoView === 'function') el.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    } catch (e) { /* ignore */ }
    try {
      var view = (el.ownerDocument && el.ownerDocument.defaultView) || (typeof window !== 'undefined' ? window : undefined);
      var fire = function (type) {
        el.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true, view: view, buttons: 1 }));
      };
      fire('pointerdown'); fire('mousedown'); fire('pointerup'); fire('mouseup'); fire('click');
      if (typeof el.click === 'function' && !ctx.skipElClick) {
        // Some controls listen only to the element's click() path. safe because we already gated.
        // If the synthetic events already toggled, a second click would undo — so we only
        // call click() when the element did not handle the MouseEvent (ctx.forceClick).
        if (ctx.forceClick) el.click();
      }
    } catch (e) {
      recordBlock(el, 'click failed: ' + e.message);
      return false;
    }
    return true;
  }

  /**
   * Prefer a real click() after the safety check, for checkboxes that toggle
   * on the default action rather than a listener.
   */
  function safeActivate(el, ctx) {
    ctx = ctx || {};
    var v = classify(el, ctx);
    if (!v.allow) {
      recordBlock(el, v.reason);
      return false;
    }
    try {
      if (typeof el.scrollIntoView === 'function') el.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    } catch (e) { /* ignore */ }
    try {
      if (typeof el.click === 'function') el.click();
      else return safeClick(el, Object.assign({}, ctx, { forceClick: false }));
    } catch (e) {
      recordBlock(el, 'click failed: ' + e.message);
      return false;
    }
    return true;
  }

  var api = {
    DANGER: DANGER,
    classify: classify,
    allow: allow,
    safeClick: safeClick,
    safeActivate: safeActivate,
    descriptorFromElement: descriptorFromElement,
    recordBlock: recordBlock,
    takeBlocks: takeBlocks,
    clearBlocks: clearBlocks,
    looksDangerousAction: looksDangerousAction,
    isApplyName: isApplyName,
    isFilterFieldName: isFilterFieldName,
    isInFilterUi: isInFilterUi,
  };
  root.TFSafety = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
