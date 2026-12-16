// Checks that a script placed by HtmlInjector (page's own CSP nonce) actually runs on live YouTube under YouTube's real
// CSP headers, before the page's player data: fetches the real watch page, rewrites it with the app's C# HtmlInjector
// (LeanBrowser.Tests --inject-html), and serves that with the original response headers.
import { createRequire } from 'module';
import { execFileSync } from 'child_process';
import fs from 'fs';
const { chromium } = createRequire('/workspace/job-alert/tests/')('playwright-core');
const testsDll = new URL('../src/LeanBrowser.Tests/bin/Release/net10.0/LeanBrowser.Tests.dll', import.meta.url).pathname;
const url = 'https://www.youtube.com/watch?v=dQw4w9WgXcQ';
const browser = await chromium.launch({ executablePath: '/usr/bin/google-chrome' });
const ctx = await browser.newContext({ locale: 'en-GB' });
await ctx.addCookies([{ name: 'SOCS', value: 'CAI', domain: '.youtube.com', path: '/' }]);
const page = await ctx.newPage();
let csp = '';
await page.route(url, async route => {
  const resp = await route.fetch();
  const headers = resp.headers(); csp = headers['content-security-policy'] || '';
  fs.writeFileSync('/tmp/lb-yt.html', await resp.body());
  console.log(execFileSync('dotnet', [testsDll, '--inject-html', '/tmp/lb-yt.html', '/tmp/lb-yt-out.html']).toString().trim());
  await route.fulfill({ status: resp.status(), headers, body: fs.readFileSync('/tmp/lb-yt-out.html') });
});
const errors = []; page.on('console', m => { if (/Content Security Policy/i.test(m.text())) errors.push(m.text().slice(0, 160)); });
await page.goto(url, { waitUntil: 'domcontentloaded', timeout: 60000 });
const ran = await page.evaluate(() => window.__LB_MARK__ === 1);
console.log('CSP header present: ' + (csp ? 'yes (' + csp.slice(0, 80) + '...)' : 'no'));
console.log((ran ? 'ok   ' : 'FAIL ') + 'injected script ran under the page CSP' + (errors.length ? '; CSP errors: ' + errors.join(' | ') : ''));
await browser.close();
process.exit(ran ? 0 : 1);
