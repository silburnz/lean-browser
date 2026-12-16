//! Lean Browser wrapper around Brave's adblock-rust. Plain Rust API (used by the CLI test harness) plus a C ABI
//! (cdecl, UTF-8, caller frees returned buffers with lb_free_*) for the 32-bit Windows DLL.
use adblock::lists::{FilterSet, ParseOptions};
use adblock::request::Request;
use adblock::resources::{PermissionMask, Resource};
use adblock::Engine;
use std::collections::HashSet;
use std::ffi::{c_char, CStr, CString};

pub struct LbEngine {
    pub engine: Engine,
    pub rules: usize,
}

/// Every list we load is treated like Brave's default list set: permission bit 1, so uBO's trusted-* scriptlets work.
pub fn build(lists: &str) -> LbEngine {
    let mut fs = FilterSet::new(false);
    let opts = ParseOptions { permissions: PermissionMask::from_bits(1), ..Default::default() };
    let rec = fs.add_filter_list(lists.to_string(), opts);
    let _ = rec;
    let rules = lists.lines().filter(|l| { let t = l.trim(); !t.is_empty() && !t.starts_with('!') && !t.starts_with('[') }).count();
    LbEngine { engine: Engine::new_with_filter_set(fs), rules }
}

pub fn use_resources_json(e: &mut LbEngine, json: &str) -> Result<usize, String> {
    let res: Vec<Resource> = serde_json::from_str(json).map_err(|x| x.to_string())?;
    let n = res.len();
    e.engine.use_resources(res);
    Ok(n)
}

pub fn check_json(e: &LbEngine, url: &str, source: &str, kind: &str) -> String {
    let req = match Request::new(url, source, kind, "GET") { Ok(r) => r, Err(_) => return "{\"block\":false}".into() };
    let r = e.engine.check_network_request(&req);
    serde_json::json!({
        "block": r.matched_block(),
        "important": r.important,
        "exception": r.exception.is_some(),
        "redirect": r.redirect,
        "rewritten": r.rewritten_url,
    }).to_string()
}

pub fn cosmetic_json(e: &LbEngine, url: &str) -> String {
    serde_json::to_string(&e.engine.url_cosmetic_resources(url)).unwrap_or_else(|_| "{}".into())
}

pub fn hidden_json(e: &LbEngine, classes: &str, ids: &str, exceptions: &str) -> String {
    let c: Vec<String> = serde_json::from_str(classes).unwrap_or_default();
    let i: Vec<String> = serde_json::from_str(ids).unwrap_or_default();
    let x: HashSet<String> = serde_json::from_str(exceptions).unwrap_or_default();
    serde_json::to_string(&e.engine.hidden_class_id_selectors(&c, &i, &x)).unwrap_or_else(|_| "[]".into())
}

trait MatchedBlock { fn matched_block(&self) -> bool; }
impl MatchedBlock for adblock::blocker::BlockerResult {
    fn matched_block(&self) -> bool { self.filter.is_some() && (self.important || self.exception.is_none()) }
}

// ---------------- C ABI ----------------
unsafe fn s<'a>(p: *const c_char) -> &'a str { if p.is_null() { "" } else { CStr::from_ptr(p).to_str().unwrap_or("") } }
fn out(v: String) -> *mut c_char { CString::new(v.replace('\0', "")).unwrap().into_raw() }

#[no_mangle] pub extern "C" fn lb_version() -> *mut c_char { out(format!("lbadblock {} (adblock-rust 0.13.7)", env!("CARGO_PKG_VERSION"))) }

/// Build an engine from list text (all lists concatenated, newline separated).
#[no_mangle] pub unsafe extern "C" fn lb_engine_new(lists: *const c_char) -> *mut LbEngine { Box::into_raw(Box::new(build(s(lists)))) }

/// Restore an engine from lb_engine_serialize output. Returns null if the data doesn't match this DLL's format.
#[no_mangle] pub unsafe extern "C" fn lb_engine_deserialize(data: *const u8, len: usize) -> *mut LbEngine {
    if data.is_null() { return std::ptr::null_mut(); }
    let bytes = std::slice::from_raw_parts(data, len);
    let mut engine = Engine::default();
    if engine.deserialize(bytes).is_err() { return std::ptr::null_mut(); }
    Box::into_raw(Box::new(LbEngine { engine, rules: 0 }))
}

#[no_mangle] pub unsafe extern "C" fn lb_engine_serialize(e: *const LbEngine, out_len: *mut usize) -> *mut u8 {
    let mut v = (*e).engine.serialize().into_boxed_slice();
    *out_len = v.len();
    let p = v.as_mut_ptr(); std::mem::forget(v); p
}
#[no_mangle] pub unsafe extern "C" fn lb_free_bytes(p: *mut u8, len: usize) { if !p.is_null() { drop(Box::from_raw(std::slice::from_raw_parts_mut(p, len))); } }

/// Load scriptlet/redirect resources (adblock-rust Resource JSON array). Returns count, or -1 on parse error.
#[no_mangle] pub unsafe extern "C" fn lb_engine_use_resources(e: *mut LbEngine, json: *const c_char) -> i32 {
    match use_resources_json(&mut *e, s(json)) { Ok(n) => n as i32, Err(_) => -1 }
}

/// request_type: "script", "image", "stylesheet", "xmlhttprequest", "sub_frame", "media", "font", "ping", "websocket", "other"...
/// Returns JSON {block, important, exception, redirect, rewritten}.
#[no_mangle] pub unsafe extern "C" fn lb_check(e: *const LbEngine, url: *const c_char, source: *const c_char, kind: *const c_char) -> *mut c_char {
    out(check_json(&*e, s(url), s(source), s(kind)))
}

/// Fast path: 0 allow, 1 block, 2 block with a redirect body, 3 allow but the URL was rewritten ($removeparam). For 2 and 3 call lb_check.
#[no_mangle] pub unsafe extern "C" fn lb_should_block(e: *const LbEngine, url: *const c_char, source: *const c_char, kind: *const c_char) -> i32 {
    let req = match Request::new(s(url), s(source), s(kind), "GET") { Ok(r) => r, Err(_) => return 0 };
    let r = (*e).engine.check_network_request(&req);
    if r.matched_block() { if r.redirect.is_some() { 2 } else { 1 } } else if r.rewritten_url.is_some() { 3 } else { 0 }
}

/// JSON UrlSpecificResources {hide_selectors, procedural_actions, exceptions, injected_script, generichide}.
#[no_mangle] pub unsafe extern "C" fn lb_cosmetic(e: *const LbEngine, url: *const c_char) -> *mut c_char { out(cosmetic_json(&*e, s(url))) }

/// classes/ids/exceptions are JSON string arrays. Returns JSON array of selectors to hide.
#[no_mangle] pub unsafe extern "C" fn lb_hidden_selectors(e: *const LbEngine, classes: *const c_char, ids: *const c_char, exceptions: *const c_char) -> *mut c_char {
    out(hidden_json(&*e, s(classes), s(ids), s(exceptions)))
}

#[no_mangle] pub unsafe extern "C" fn lb_free_string(p: *mut c_char) { if !p.is_null() { drop(CString::from_raw(p)); } }
#[no_mangle] pub unsafe extern "C" fn lb_engine_free(e: *mut LbEngine) { if !e.is_null() { drop(Box::from_raw(e)); } }
