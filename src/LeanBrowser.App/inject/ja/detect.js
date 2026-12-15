/**
 * Shared detection helpers for Job Alert.
 * Loaded as a classic script in the content script, and also by Node unit tests.
 */
(function (root) {
  'use strict';

  function normalizeHeader(text) {
    return String(text || '')
      .replace(/\u00a0/g, ' ')
      .replace(/\s+/g, ' ')
      .trim()
      .toLowerCase();
  }

  // A clock time, not a date. Dates such as 11/09/2026 use slashes, not colons.
  // Matches 14:00, 9:30, 14:00:00, 2:00pm, 2:00 PM.
  const TIME_RE =
    /\b((?:[01]?\d|2[0-3]):[0-5]\d(?::[0-5]\d)?(?:\s*[AaPp][Mm])?)\b/;

  function extractTime(text) {
    const s = String(text || '').replace(/\u00a0/g, ' ');
    const m = s.match(TIME_RE);
    return m ? m[1].trim() : null;
  }

  function hasTime(text) {
    return extractTime(text) != null;
  }

  function matchesStatus(cellText, wanted) {
    const actual = normalizeHeader(cellText);
    const expect = normalizeHeader(wanted);
    if (!expect) return false;
    return actual === expect;
  }

  function extractJobNumber(orderText) {
    const text = String(orderText || '').replace(/\u00a0/g, ' ').trim();
    if (!text) return null;
    const beforeParen = text.split('(')[0].trim();
    const match = beforeParen.match(/[A-Za-z]{2,}\d+[A-Za-z0-9]*/);
    if (match) return match[0].toUpperCase();
    const token = beforeParen.split(/\s+/)[0];
    return token ? token.toUpperCase() : null;
  }

  const api = {
    normalizeHeader,
    TIME_RE,
    extractTime,
    hasTime,
    extractJobNumber,
    matchesStatus,
  };

  root.JobAlertDetect = api;
  if (typeof module !== 'undefined' && module.exports) {
    module.exports = api;
  }
})(typeof globalThis !== 'undefined' ? globalThis : this);
