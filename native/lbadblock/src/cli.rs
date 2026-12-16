//! Test harness: same wrapper code as the DLL, driven by JSON lines on stdin (used by the Linux Chromium verification).
//! usage: lbadblock-cli <lists.txt> <resources.json> [engine.dat]
//! stdin lines: {"op":"check","url":..,"source":..,"type":..} | {"op":"cosmetic","url":..} | {"op":"hidden","classes":[..],"ids":[..],"exceptions":[..]}
use std::io::{BufRead, Write};
fn main() {
    let a: Vec<String> = std::env::args().collect();
    let t = std::time::Instant::now();
    let lists = std::fs::read_to_string(&a[1]).expect("lists");
    let mut e = lbadblock::build(&lists);
    let built = t.elapsed();
    let n = lbadblock::use_resources_json(&mut e, &std::fs::read_to_string(&a[2]).expect("resources")).expect("resources json");
    if a.len() > 3 {
        let ser = e.engine.serialize();
        std::fs::write(&a[3], &ser).unwrap();
        let t2 = std::time::Instant::now();
        let mut e2 = adblock::Engine::default();
        e2.deserialize(&ser).expect("roundtrip");
        eprintln!("serialized {} bytes, deserialize {:?}", ser.len(), t2.elapsed());
    }
    eprintln!("READY rules~{} resources {} build {:?}", e.rules, n, built);
    let stdin = std::io::stdin(); let mut o = std::io::stdout().lock();
    for line in stdin.lock().lines() {
        let line = match line { Ok(l) => l, Err(_) => break };
        let v: serde_json::Value = match serde_json::from_str(&line) { Ok(v) => v, Err(_) => { writeln!(o, "{{}}").ok(); continue; } };
        let g = |k: &str| v[k].as_str().unwrap_or("").to_string();
        let r = match v["op"].as_str().unwrap_or("") {
            "check" => lbadblock::check_json(&e, &g("url"), &g("source"), &g("type")),
            "cosmetic" => lbadblock::cosmetic_json(&e, &g("url")),
            "hidden" => lbadblock::hidden_json(&e, &v["classes"].to_string(), &v["ids"].to_string(), &v["exceptions"].to_string()),
            _ => "{}".into(),
        };
        writeln!(o, "{}", r).ok(); o.flush().ok();
    }
}
