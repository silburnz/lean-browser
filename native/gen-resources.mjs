// Builds adblock-rust resources.json from uBlock Origin's scriptlets + redirect resources, plus Brave's own resources.
// Same approach as Brave's crx packager: function-style scriptlets (content = fn source), deps as fn/javascript,
// requiresTrust -> permission bit 1 (granted to the default list set).
// usage: node gen-resources.mjs <uBlock repo> <brave adblock-resources repo> <out.json>
import fs from 'fs'; import path from 'path'; import { pathToFileURL } from 'url';
const [ubo, brave, out] = process.argv.slice(2);
const b64 = s => Buffer.from(s).toString('base64');
const res = []; const seen = new Set();
const add = r => { if (seen.has(r.name)) return; seen.add(r.name); res.push(r); };

const { builtinScriptlets } = await import(pathToFileURL(path.join(ubo, 'src/js/resources/scriptlets.js')).href);
for (const s of builtinScriptlets) {
  const isFn = s.name.endsWith('.fn');
  const r = { name: s.name, aliases: s.aliases || [], kind: { mime: isFn ? 'fn/javascript' : 'application/javascript' }, content: b64(s.fn.toString()) };
  if (s.dependencies && s.dependencies.length) r.dependencies = s.dependencies;
  if (s.requiresTrust) r.permission = 1;
  add(r);
}
const nScriptlets = res.length;

const mimeOf = f => ({ '.gif': 'image/gif', '.png': 'image/png', '.js': 'application/javascript', '.txt': 'text/plain', '.html': 'text/html', '.mp3': 'audio/mp3', '.mp4': 'video/mp4', '.css': 'text/css', '.json': 'application/json', '.xml': 'text/xml', '.vtt': 'text/plain' })[path.extname(f)] || 'text/plain';
const { default: redirects } = await import(pathToFileURL(path.join(ubo, 'src/js/redirect-resources.js')).href);
const war = path.join(ubo, 'src/web_accessible_resources');
for (const [name, info] of redirects) {
  const file = path.join(war, name); if (!fs.existsSync(file)) continue;
  const aliases = info.alias ? (Array.isArray(info.alias) ? info.alias : [info.alias]) : [];
  add({ name, aliases, kind: { mime: mimeOf(name) }, content: fs.readFileSync(file).toString('base64') });
}
const nRedirects = res.length - nScriptlets;

const braveRes = JSON.parse(fs.readFileSync(path.join(brave, 'dist/resources.json'), 'utf8'));
for (const r of braveRes) add(r);
fs.writeFileSync(out, JSON.stringify(res));
console.log('scriptlets', nScriptlets, 'redirects', nRedirects, 'brave', res.length - nScriptlets - nRedirects, 'total', res.length);
