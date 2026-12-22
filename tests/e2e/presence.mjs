// Presence and follow in the canvas, end to end (writing together, slice 1): three people signed in through Dex, a real runner and the scripted
// harness (scripted_canvas_agent.py, no model).
// The demo: Alex sets up Lumen Labs, makes #checkout-app and researcher, his personal agent; Rosa and Sam join → Alex asks researcher for the
// split payments spec (a markdown artifact) and a plan; Rosa and Sam open the spec beside the thread → Alex sees their faces in the canvas
// header and dots on the tab; Rosa reads down to Refunds: a "Rosa ↓" pill at the bottom edge and a tick in the scrollbar → Alex clicks her face
// and follows her: a frame and a bar in her colour, his view where hers is; she opens the plan and his view goes with her, then back → Esc
// stops it → Alex brings everyone here: Rosa and Sam follow him, and his bar says so; he scrolls and Rosa's view goes with his; Sam presses Esc
// and Alex's bar says only Rosa follows now → Alex stops, and Rosa is let go. Screenshots dark and light, a phone, and a recording of Alex's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/presence.mjs
//   PORT (default 5887), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR (set: Alex's view is recorded there as presence.webm),
//   COWORK_CONFIGURATION (default Debug); build web/ and the server and runner first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, toFullView } from './scratch.mjs'
import { mkdirSync, renameSync, readdirSync } from 'node:fs'

const cw = scratch('presence', 5887)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const A = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 60000 })
const published = (thread) => cw.sql(`select data from events where type='ArtifactPublished' and stream_id='thread-${thread}' order by position`).map(([d]) => JSON.parse(d))
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const idOf = (handle) => cw.sql(`select id from members where handle='${handle}'`)[0][0]
/** The scroller of the artifact shown in someone's canvas: where its window is, as fractions of the whole. */
const scroller = `${canvas} [data-testid=artifact-view]`
const windowOf = (p) => p.$eval(scroller, el => ({ top: el.scrollTop / el.scrollHeight, view: el.clientHeight / el.scrollHeight }))
const scrollTo = (p, fraction) => p.$eval(scroller, (el, f) => { el.scrollTop = f * (el.scrollHeight - el.clientHeight) }, fraction)
const pause = (p, ms) => p.waitForTimeout(ms)       // only to let a recording show a move; nothing waits on it

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up Lumen Labs, #checkout-app and researcher; Rosa and Sam join ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  await a.click('[data-testid=create-channel]'); await a.fill('[name=name]', 'checkout-app'); await a.fill('[name=topic]', 'Cart, payment and order confirmation'); await a.click('button:has-text("Create channel")')
  await a.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
    await p.goto(`${BASE}/invite/${code}`)
    await ssoJoin(p, handle, name)
    await p.waitForSelector('[data-channel=checkout-app]')
  }
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Researches and writes specs', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['checkout-app'],
    instructions: 'You are researcher, on the Lumen Labs checkout app.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  await a.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok('Alex, Rosa and Sam are in #checkout-app; researcher runs on a real runner with the scripted harness')

  // --- the spec and a plan beside Alex's thread; Rosa and Sam open the spec ---
  await a.click('[data-channel=checkout-app]')
  await a.fill('[data-testid=composer]', '@researcher Let\'s write the split payments spec together (canvas:show-spec)')
  await a.keyboard.press('Enter')
  await toFullView(a)
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(a.url()).pathname)
  await answered(a, 'The spec is beside the thread')
  const spec = published(thread)[0]
  await a.fill(`${threadView} [data-testid=composer]`, '@researcher And keep a plan for the rollout (canvas:open-plan)'); await a.keyboard.press('Enter')
  await answered(a, 'beside the thread (canvas')
  const plan = cw.sql(`select id from canvases where thread_id=${thread} and kind='plan'`)[0][0]
  await a.click(`${canvas} [data-testid=canvas-tab][data-artifact="${spec.artifactId}"]`)
  await a.waitForSelector(`${canvas}[data-artifact="${spec.artifactId}"] [data-testid=artifact-doc]`)
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}`)
    await p.click(`${threadView} [data-testid=thread-canvases]`)          // "2 canvases": both in tabs, the spec in front
    await p.waitForSelector(`${canvas}[data-artifact="${spec.artifactId}"] [data-testid=artifact-doc]`)
  }
  const [rosa, sam] = [idOf('rosa'), idOf('sam')]
  await a.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${sam}"]`)
  const dots = await a.locator(`${canvas} [data-testid=canvas-tab][data-artifact="${spec.artifactId}"] [data-testid=canvas-tab-here] i`).count()
  expect(dots === 2, `Alex sees Rosa's and Sam's faces in the canvas header and ${dots} dots on the spec's tab`)

  // --- Rosa reads down to Refunds: a pill at the bottom edge and a tick for her ---
  await scrollTo(r, 1)
  await a.waitForSelector(`${canvas} [data-testid=canvas-edge-bottom] [data-member="${rosa}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-tick][data-member="${rosa}"]`)
  expect(clean(await a.textContent(`${canvas} [data-testid=canvas-edge-bottom] [data-member="${rosa}"]`)).endsWith('Rosa ↓'),
    'Rosa scrolls to the end of the spec: Alex gets a "Rosa ↓" pill at the bottom edge and her tick in the scrollbar')
  await pause(a, 1200)
  await shot(a, 'presence-pills-dark')

  // --- Alex follows Rosa: her colour, her place, her tab ---
  await a.click(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar]:has-text("Following Rosa")`)
  await a.waitForFunction(sel => { const el = document.querySelector(sel); return el.scrollTop > 0 && el.scrollTop + el.clientHeight >= el.scrollHeight - 4 }, scroller)
  expect(await a.locator(`${canvas} [data-testid=canvas-follow-frame]`).count() === 1, `Alex clicks Rosa's face: a frame and "${clean(await a.textContent('[data-testid=canvas-followbar-text]'))}", and his view goes to the end with hers`)
  await pause(a, 1200)
  await shot(a, 'presence-following-dark')
  await scrollTo(r, 0.35)
  await a.waitForFunction(sel => { const el = document.querySelector(sel); const f = el.scrollTop / el.scrollHeight; return f > 0.2 && f < 0.5 }, scroller)
  ok('Rosa scrolls back up to Rounding: Alex\'s view goes with hers')
  await pause(a, 1200)
  await r.click(`${canvas} [data-testid=canvas-tab][data-canvas="${plan}"]`)
  await a.waitForSelector(`${canvas}[data-canvas="${plan}"] [data-testid=canvas-frame]`)
  expect(await a.locator(`${canvas} [data-testid=canvas-followbar]:has-text("Following Rosa")`).count() === 1, 'Rosa opens the plan: Alex\'s canvas goes to the plan with her, still following')
  await pause(a, 1500)
  await shot(a, 'presence-following-plan-dark')
  await r.click(`${canvas} [data-testid=canvas-tab][data-artifact="${spec.artifactId}"]`)
  await a.waitForSelector(`${canvas}[data-artifact="${spec.artifactId}"] [data-testid=artifact-doc]`)
  ok('Rosa goes back to the spec: so does Alex')
  await pause(a, 1200)
  await a.keyboard.press('Escape')
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar]`, { state: 'detached' })
  expect(clean(await a.textContent('[data-testid=toast]')) === 'Stopped following Rosa', 'Esc stops following: "Stopped following Rosa"')

  // --- Alex brings everyone here ---
  await scrollTo(a, 0)
  await a.click(`${canvas} [data-testid=canvas-more]`)
  await a.click('[data-testid=canvas-bring]')
  for (const p of [r, s]) await p.waitForSelector(`${canvas} [data-testid=canvas-followbar]:has-text("Following Alex")`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-bringbar]:has-text("Rosa and Sam are following you")`)
  ok('Alex brings everyone here: Rosa and Sam follow him, and his bar says "Rosa and Sam are following you"')
  await shot(r, 'presence-brought-rosa-dark')
  await scrollTo(a, 0.6)
  const alexAt = await windowOf(a)
  await r.waitForFunction(([sel, top]) => { const el = document.querySelector(sel); return Math.abs(el.scrollTop / el.scrollHeight - top) < 0.03 }, [scroller, alexAt.top])
  ok('Alex scrolls to Refunds: Rosa\'s view goes with his')
  await pause(a, 1200)
  await shot(a, 'presence-bringing-dark')
  await s.keyboard.press('Escape')
  await a.waitForSelector(`${canvas} [data-testid=canvas-bringbar]:has-text("Rosa is following you")`)
  ok('Sam presses Esc: Alex\'s bar says only Rosa follows him now')
  await pause(a, 1200)
  await a.click(`${canvas} [data-testid=canvas-bring-stop]`)
  await r.waitForSelector(`${canvas} [data-testid=canvas-followbar]`, { state: 'detached' })
  ok('Alex stops: Rosa is let go')

  // --- light, and a phone ---
  await scrollTo(r, 1)
  await a.evaluate(t => localStorage.setItem('weave:theme', t), 'light'); await a.reload()
  await a.waitForSelector(`${canvas} [data-testid=canvas-edge-bottom] [data-member="${rosa}"]`)
  await shot(a, 'presence-pills-light')
  await a.click(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar]:has-text("Following Rosa")`)
  await pause(a, 800)
  await shot(a, 'presence-following-light')
  await s.setViewportSize({ width: 390, height: 844 })
  await a.keyboard.press('Escape')
  await s.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await s.click(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await s.waitForSelector(`${canvas} [data-testid=canvas-followbar]:has-text("Following Rosa")`)
  await shot(s, 'presence-following-phone-dark')
  ok('the same in light, and on a phone')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await A.ctx.close(); await R.ctx.close(); await S.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'presence.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/presence.webm`) }
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
