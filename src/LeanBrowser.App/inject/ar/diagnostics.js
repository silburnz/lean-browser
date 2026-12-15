/**
 * Auto Refresh — diagnostic helpers. StandingInRed Studios.
 *
 * Redacts order numbers, postcodes and other personal data so a "Copy
 * diagnostics" dump can be shared safely.
 */
(function (root) {
  'use strict';

  var ORDER_RE = /\b(CPM|ASC|CAMS|JOB|ORD|WO)[- ]?\d{4,}\b/gi;
  var POSTCODE_RE = /\b[A-Z]{1,2}\d[A-Z\d]?\s*\d[A-Z]{2}\b/gi;
  var LONG_NUM_RE = /\b\d{6,}\b/g;
  var EMAIL_RE = /\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b/gi;
  var PHONE_RE = /\b(?:\+44|0)\d[\d\s-]{8,}\b/g;

  var PII_KEY_RE = /address|postcode|phone|email|name|operative|customer|contact/i;

  function tidy(s) {
    return String(s || '')
      .replace(/\u00a0/g, ' ')
      .replace(/\s+/g, ' ')
      .trim();
  }

  function redact(s) {
    return tidy(s)
      .replace(ORDER_RE, '[order]')
      .replace(POSTCODE_RE, '[postcode]')
      .replace(EMAIL_RE, '[email]')
      .replace(PHONE_RE, '[phone]')
      .replace(LONG_NUM_RE, '[number]')
      .slice(0, 240);
  }

  function redactUrl(raw, base) {
    if (!raw) return '';
    try {
      var u = new URL(String(raw), base || 'https://example.invalid/');
      if (u.protocol !== 'http:' && u.protocol !== 'https:') {
        return '[' + u.protocol.replace(':', '') + ']';
      }
      var path = redact(u.pathname);
      return u.origin + path + (u.search ? '?[query]' : '') + (u.hash ? '#[hash]' : '');
    } catch (_) {
      return redact(String(raw));
    }
  }

  function classNames(el) {
    var c = el && el.className;
    if (!c) return '';
    if (typeof c === 'string') return redact(c);
    if (c.baseVal) return redact(c.baseVal);
    return redact(String(c));
  }

  function dataAttrs(el) {
    var out = {};
    if (!el || !el.attributes) return out;
    for (var i = 0; i < el.attributes.length; i++) {
      var a = el.attributes[i];
      if (!a || !a.name) continue;
      var name = a.name.toLowerCase();
      if (name === 'href' || name === 'src' || name === 'action' || name === 'formaction') {
        out[name] = redactUrl(a.value);
        continue;
      }
      if (name === 'onclick' || name === 'ondblclick') {
        out[name] = redact(a.value).slice(0, 160);
        continue;
      }
      if (name.indexOf('data-') === 0) {
        if (PII_KEY_RE.test(name)) out[name] = '[redacted]';
        else out[name] = redact(a.value);
      }
    }
    return out;
  }

  function snapshotElement(el, base) {
    if (!el || !el.tagName) return null;
    var href = '';
    try {
      if (el.href) href = String(el.href);
      else if (el.getAttribute) href = el.getAttribute('href') || '';
    } catch (_) {
      href = '';
    }
    return {
      tag: el.tagName.toLowerCase(),
      id: redact(el.id || ''),
      role: (el.getAttribute && el.getAttribute('role')) || '',
      type: (el.getAttribute && el.getAttribute('type')) || '',
      title: redact(el.getAttribute && el.getAttribute('title') || ''),
      ariaLabel: redact(el.getAttribute && el.getAttribute('aria-label') || ''),
      text: redact(el.innerText || el.textContent || '').slice(0, 80),
      className: classNames(el),
      href: redactUrl(href, base),
      onclick: redact(el.getAttribute && el.getAttribute('onclick') || '').slice(0, 160),
      data: dataAttrs(el),
    };
  }

  var api = {
    tidy: tidy,
    redact: redact,
    redactUrl: redactUrl,
    snapshotElement: snapshotElement,
    dataAttrs: dataAttrs,
  };

  root.ARDiag = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
