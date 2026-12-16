/* Lean Browser password manager: detects login forms, reports a submitted login to the host (which offers to save it),
   and fills saved logins only when the user picks one. Never submits a form, never clicks any button. */
(function () {
  if (window.__lbPw) return;
  window.__lbPw = 1;
  var pendingUser = '';
  function post(m) { try { m.kind = 'pw'; if (window.CefSharp && CefSharp.PostMessage) CefSharp.PostMessage(JSON.stringify(m)); } catch (e) { } }
  function visible(el) { try { var r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && !el.disabled; } catch (e) { return false; } }
  function pwFields() { return Array.prototype.filter.call(document.querySelectorAll('input[type=password]'), visible); }
  function userFieldFor(pw) {
    var scope = pw.form || document;
    var inputs = Array.prototype.slice.call(scope.querySelectorAll('input'));
    var idx = inputs.indexOf(pw);
    var best = null;
    for (var i = 0; i < idx; i++) {
      var el = inputs[i], t = (el.type || 'text').toLowerCase();
      if ((t === 'text' || t === 'email' || t === 'tel' || t === 'username') && visible(el)) best = el;
    }
    if (!best) {
      var all = Array.prototype.slice.call(document.querySelectorAll('input[type=text], input[type=email], input[type=tel], input:not([type])'));
      for (var j = 0; j < all.length; j++) if (visible(all[j]) && /user|login|email|account|name/i.test((all[j].name || '') + (all[j].id || '') + (all[j].autocomplete || ''))) { best = all[j]; break; }
    }
    return best;
  }
  function setValue(el, v) {
    if (!el) return;
    try {
      var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
      setter.call(el, v);
    } catch (e) { el.value = v; }
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }
  var lastSig = '', lastAt = 0;
  function report(pw) {
    if (!pw || !pw.value) return;
    // one submit event plus the click on its button must only offer once
    var sig = location.hostname + '|' + pw.value;
    if (sig === lastSig && Date.now() - lastAt < 3000) return;
    lastSig = sig; lastAt = Date.now();
    var u = userFieldFor(pw);
    var name = u ? u.value : pendingUser;
    post({ op: 'submit', username: name || '', password: pw.value, host: location.hostname });
  }
  document.addEventListener('submit', function (e) {
    var f = e.target; if (!f || !f.querySelector) return;
    var pw = Array.prototype.filter.call(f.querySelectorAll('input[type=password]'), visible)[0];
    if (pw) report(pw);
  }, true);
  document.addEventListener('click', function (e) {
    var b = e.target && e.target.closest ? e.target.closest('button, input[type=submit], [role=button]') : null;
    if (!b) return;
    if (/\b(book|allocat|release|assign|save order)/i.test((b.textContent || '') + ' ' + (b.value || ''))) return; // Totalmobile booking controls never trigger anything
    var pws = pwFields(); if (!pws.length) return;
    var label = ((b.textContent || '') + ' ' + (b.value || '')).toLowerCase();
    if (b.type === 'submit' || /log ?in|sign ?in|log ?on|submit|continue|next|enter/.test(label)) report(pws[pws.length - 1]);
  }, true);
  document.addEventListener('keydown', function (e) {
    if (e.key !== 'Enter') return;
    var t = e.target; if (!t || t.tagName !== 'INPUT') return;
    var pws = pwFields(); if (!pws.length) return;
    if (t.type === 'password') report(t);
    else if (!t.form || !t.form.querySelector('input[type=password]')) { pendingUser = t.value; post({ op: 'user-step', username: t.value, host: location.hostname }); }
  }, true);

  // called by the host
  window.__lbPwState = function (s) {
    // s = { unlocked: bool, count: n, entries: [{id, username}] }
    var old = document.getElementById('__lb_pw_btn'); if (old) old.remove();
    var pws = pwFields(); if (!pws.length) return;
    var pw = pws[0];
    var b = document.createElement('button');
    b.id = '__lb_pw_btn'; b.type = 'button';
    b.textContent = s.unlocked ? (s.count > 0 ? '\uD83D\uDD11 ' + s.count : '\uD83D\uDD11') : '\uD83D\uDD12';
    b.title = s.unlocked ? 'Lean Browser saved logins' : 'Lean Browser saved logins (locked: use Sign in on the toolbar)';
    var r = pw.getBoundingClientRect();
    b.style.cssText = 'position:absolute;z-index:2147483646;font:12px Segoe UI,sans-serif;padding:1px 4px;border:1px solid #999;border-radius:3px;background:#fff;color:#222;cursor:pointer;' +
      'left:' + (window.scrollX + r.right - 34) + 'px;top:' + (window.scrollY + r.top + (r.height - 20) / 2) + 'px;';
    b.addEventListener('click', function (ev) { ev.preventDefault(); ev.stopPropagation(); post({ op: 'pick', host: location.hostname }); });
    document.body.appendChild(b);
  };
  window.__lbPwFill = function (username, password) {
    var pws = pwFields(); if (!pws.length) return false;
    var pw = pws[0];
    setValue(userFieldFor(pw), username);
    setValue(pw, password);
    post({ op: 'filled', host: location.hostname });
    return true;
  };
  function ready() { if (pwFields().length) post({ op: 'ready', host: location.hostname }); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', ready); else ready();
  setTimeout(ready, 1500); // login forms added later (single-page apps)
})();
