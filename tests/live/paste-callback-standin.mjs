// Plays the person in the paste route (connect-by-paste.mjs) against the Linear stand-in, so the route is checked without the real Linear.
// It waits for the authorize URL a live check prints into its log, opens it as a browser would (the stand-in's page), follows its Install link
// to the callback address a person's browser would fail to load, and writes that address into the callback file. Run beside a check started
// with PASTE=1, its output going to a log file:
//   PASTE=1 PORT=5886 node tests/live/connection-packages.mjs > $TMPDIR/packages.log 2>&1 &
//   node tests/live/paste-callback-standin.mjs $TMPDIR/packages.log http://127.0.0.1:5886
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { AUTHORIZE_MARKER, callbackFile } from './connect-by-paste.mjs'

const [log, base] = process.argv.slice(2)
if (!log || !base) { console.error('usage: node tests/live/paste-callback-standin.mjs <the check\'s log> <its base, http://127.0.0.1:PORT>'); process.exit(2) }
const end = Date.now() + 10 * 60000
let authorize = null
while (!authorize) {
  const text = existsSync(log) ? readFileSync(log, 'utf8') : ''
  const after = text.indexOf(AUTHORIZE_MARKER)
  authorize = after < 0 ? null : text.slice(after).split('\n').map(l => l.trim()).find(l => /^https?:\/\//.test(l)) ?? null
  if (!authorize) {
    if (Date.now() > end) { console.error('timed out waiting for the authorize URL in ' + log); process.exit(1) }
    await new Promise(r => setTimeout(r, 1000))
  }
}
const page = await fetch(authorize)
const href = /id="install" href="([^"]*)"/.exec(await page.text())?.[1]
if (!page.ok || !href) { console.error(`the stand-in's authorize page has no Install link (${page.status})`); process.exit(1) }
const callback = href.replace(/&quot;/g, '"').replace(/&amp;/g, '&')
writeFileSync(callbackFile(base), callback + '\n')
console.log(`wrote the callback address (not shown: it holds a code) into ${callbackFile(base)}`)
