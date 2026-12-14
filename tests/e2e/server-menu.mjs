// The server menu shows the whole version: "CoWork <date> · <7-character commit>" is never cut, whatever the date and the commit's digits.
// Alex (an admin, whose menu has every item) and Rosa (who isn't one) open it in dark and light, with the server's answer carrying the widest
// version a build can have, so a narrower menu or a longer label shows here and not in a bug report. Screenshots to
// docs/screens/version-and-updates/ (SHOTS_DIR changes where).
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/server-menu.mjs     # PORT defaults to 5884
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const SHOTS = process.env.SHOTS_DIR ? process.env.SHOTS_DIR.replace(/\/?$/, '/') : new URL('../../docs/screens/version-and-updates/', import.meta.url).pathname
mkdirSync(SHOTS, { recursive: true })
// The widest version label in Inter at the menu's size (measured 14 Dec 2026): the widest day ("30"), month ("May") and year up to 2030, and a
// short id of the widest hex digits ("0" and "4"). "28 Dec 2026 · 4ab6504", which was cut, is 8px narrower.
const WIDEST = { commit: '0404040d2c0e8f1a9b3c7d5e6f2a4b8c0d1e3f5a', shortCommit: '0404040', date: Date.UTC(2030, 4, 30, 12, 0) }
const LABEL = 'CoWork 30 May 2030 · 0404040'

const cw = scratch('server-menu', 5884)
const browser = await launch()
const settle = (p) => p.evaluate(() => Promise.all(document.getAnimations().map(x => x.finished.catch(() => {}))))
/** The server's bootstrap answers with WIDEST as its version (everything else, and any refusal, as the server said it). */
async function withWidestVersion(page) {
  await page.route('**/api/bootstrap', async route => {
    const res = await route.fetch()
    if (!res.ok()) return route.fulfill({ response: res })
    const body = await res.json()
    body.server.version = WIDEST
    await route.fulfill({ response: res, json: body })
  })
}
async function theme(p, id) {
  await p.click('[data-testid=user-menu]'); await p.click('[data-testid=theme-menu]'); await p.click(`[data-theme-option=${id}]`)
  await p.keyboard.press('Escape'); await p.keyboard.press('Escape'); await p.waitForSelector('[role=menu]', { state: 'detached' })
}
/** The server menu's version line as it shows now: its label's text, and whether the label is cut short (its text is wider than its box). */
const versionLine = (page) => page.locator('[data-testid=server-version]').evaluate(el => {
  const label = el.querySelector('span')
  return { text: label.textContent.trim(), clipped: label.scrollWidth > label.clientWidth, menu: Math.round(el.closest('[role=menu]').getBoundingClientRect().width) }
})
async function closeMenu(page) { await page.keyboard.press('Escape'); await page.waitForSelector('[role=menu]', { state: 'detached' }) }

let failed = false
try {
  await cw.startServer()
  const clipboard = { permissions: ['clipboard-read', 'clipboard-write'] }
  const A = await person(browser, clipboard), R = await person(browser, clipboard)
  const a = A.page, r = R.page
  await withWidestVersion(a); await withWidestVersion(r)
  await a.goto(cw.BASE)
  await setUp(a)
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${cw.BASE}/invite/${code}`)
  await ssoJoin(r, 'rosa', 'Rosa')
  await r.waitForSelector('[data-channel=general]')
  ok('Alex set the server up, and Rosa joined')

  // every screenshot first, then the checks, so a run that fails still shows each menu as it was
  const seen = []
  for (const [who, page, scheme] of [['alex', a, 'light'], ['alex', a, 'dark'], ['rosa', r, 'dark'], ['rosa', r, 'light']]) {
    await theme(page, scheme)
    await page.click('[data-testid=server-menu]'); await page.waitForSelector('[data-testid=server-version]'); await settle(page)
    seen.push({ who, scheme, state: 'at rest', ...await versionLine(page) })
    await page.screenshot({ path: `${SHOTS}menu-version-${who}-${scheme}.png`, clip: { x: 0, y: 0, width: 520, height: 520 } })
    // copying it says so for a moment, beside the version
    await page.click('[data-testid=server-version]'); await page.waitForSelector('[data-testid=server-version-copied]')
    seen.push({ who, scheme, state: 'just copied', ...await versionLine(page) })
    await closeMenu(page)
  }
  for (const v of seen) {
    expect(v.text === LABEL, `${v.who} (${v.scheme}, ${v.state}) sees "${LABEL}" at the bottom of the server menu`)
    expect(!v.clipped, `${v.who}'s version line (${v.scheme}, ${v.state}) isn't cut short in a ${v.menu}px menu`)
  }
} catch (e) {
  failed = true
  console.error(e.message)
  console.error('server log:\n' + cw.tail(cw.server, 30))
} finally {
  await browser.close()
  await cw.stop()
}
process.exit(failed ? 1 : 0)
