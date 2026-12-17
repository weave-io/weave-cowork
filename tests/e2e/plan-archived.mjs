// A plan in an archived thread, end to end: an archived thread is read only, and so is every canvas in it, whatever its kind (a document's or a
// whiteboard's: document-archived.mjs, whiteboard.mjs). Two people signed in through Dex, a real runner and the scripted harness
// (scripted_canvas_agent.py, no model).
// The demo: Rosa asks researcher, her personal agent, to keep a plan for the Q1 launch in #checkout-app; it opens "Q1 launch" beside the thread
// and Rosa ticks a step → Rosa archives the thread → for Rosa and Sam the plan is still there to read, as it ended, and says "Read only: this
// thread is archived.", its byline too; its steps can't be ticked; there's no "Ask … to change this…" → the server refuses a tick, an action and
// closing it (409), and the canvas says it can't be written because its thread is archived. Screenshots dark and light.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/plan-archived.mjs
//   PORT (default 5884), SHOTS_DIR (default docs/screens/canvas/), COWORK_CONFIGURATION (default Debug); build web/, the server and the runner first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, toFullView, until } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('plan-archived', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/canvas/`).replace(/\/?$/, '/')
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const R = await person(browser), S = await person(browser)
const r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
let plan = null
const planCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${plan}"]`)
const PLAN_BACKGROUND = { dark: 'rgb(27, 27, 32)', light: 'rgb(255, 255, 255)' }
async function planFrame(p, theme = 'dark') {
  const f = await (await p.waitForSelector(`[data-testid=canvas][data-canvas="${plan}"] [data-testid=canvas-frame]`)).contentFrame()
  await f.waitForSelector('[data-testid=plan-step]')
  await f.waitForFunction(bg => getComputedStyle(document.body).backgroundColor === bg, PLAN_BACKGROUND[theme])
  return f
}
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 60000 })
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const ticks = async (f) => f.$$eval('[data-testid=plan-step]', ss => ss.map(x => x.getAttribute('aria-checked')).join(''))

let passed = false
try {
  await cw.startServer()

  // --- Rosa sets the server up, makes #checkout-app and her personal agent researcher; Sam joins ---
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  await r.click('[data-testid=create-channel]'); await r.fill('[name=name]', 'checkout-app'); await r.fill('[name=topic]', 'Cart, payment and order confirmation'); await r.click('button:has-text("Create channel")')
  await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  const code = await r.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await s.goto(`${BASE}/invite/${code}`)
  await ssoJoin(s, 'sam', 'Sam')
  await s.waitForSelector('[data-channel=checkout-app]')
  await newAgent(r, {
    kind: 'personal', handle: 'researcher', about: 'Researches and keeps plans', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['checkout-app'],
    instructions: 'You are researcher, on the Lumen Labs checkout app. Keep plans with cowork_canvas_open.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  await r.waitForSelector('[data-agent=researcher]:has-text("online")')

  // --- Rosa asks for a plan; researcher opens "Q1 launch" beside the thread, and Rosa ticks a step ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Keep a plan for the Q1 launch so Sam and I can tick things off (canvas:open-plan)')
  await r.keyboard.press('Enter')
  await toFullView(r)
  await answered(r, 'The plan Q1 launch is beside the thread')
  const [[planId, thread, channel]] = cw.sql(`select json_extract(data,'$.canvasId'), json_extract(data,'$.threadId'), json_extract(data,'$.channelId') from events where type='CanvasOpened'`)
  plan = planId
  const rp = await planFrame(r)
  await rp.click('[data-testid=plan-step]:nth-child(2)')
  await rp.waitForSelector('[data-testid=plan-step]:nth-child(2)[aria-checked=true]')
  const before = await ticks(rp)
  ok(`researcher opens the plan "Q1 launch" (canvas ${plan}) in Rosa's thread, and Rosa ticks a step: ${before}`)

  // --- Rosa archives the thread: the plan is read only, for her and for Sam ---
  await until('Rosa to archive the thread once researcher\'s turn has ended', async () => (await api(r, 'POST', `/threads/${thread}/archive`)).status === 200)
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${plan}`); await p.waitForSelector(threadView)
    if (!(await p.$(`[data-testid=canvas][data-canvas="${plan}"]`))) await planCard(p).locator('[data-testid=canvas-card-open]').click()
    await p.waitForSelector(`[data-testid=canvas][data-canvas="${plan}"] [data-testid=canvas-archived]:has-text("Read only: this thread is archived.")`)
  }
  const sp = await planFrame(s)
  expect(await ticks(sp) === before, `the plan is still there to read, as it ended: ${await ticks(sp)}`)
  const steps = await sp.$$eval('[data-testid=plan-step]', ss => ss.map(x => x.getAttribute('aria-disabled')))
  expect(steps.every(d => d === 'true'), 'its steps can\'t be ticked (aria-disabled)')
  expect(clean(await s.textContent('[data-testid=canvas]')).includes('read only: the thread is archived'), 'its byline says it\'s read only because the thread is archived')
  expect(await s.$('[data-testid=canvas-ask]') === null && await s.$('[data-testid=canvas-open-document]') === null, 'nobody asks an agent to change it, and nothing new opens beside the thread')
  await sp.click('[data-testid=plan-step]:nth-child(3)', { force: true })
  await s.reload(); await s.waitForSelector(threadView)
  expect(await ticks(await planFrame(s)) === before, 'Sam\'s click on a step changes nothing, after a reload too')

  // --- and the server refuses a tick, an action and closing it ---
  const latest = (await api(s, 'GET', `/canvases/${plan}`)).json
  expect(latest.can.write === false && latest.archived === true, 'the canvas says it can\'t be written, because its thread is archived')
  const tick = await api(s, 'PATCH', `/canvases/${plan}/state`, { patch: [{ op: 'replace', path: '/steps/2/done', value: true }], ifVersion: latest.version })
  expect(tick.status === 409 && tick.json.error === '"Q1 launch" is read only: its thread is archived.', `a tick is refused (${tick.status}: ${tick.json?.error})`)
  expect((await api(s, 'DELETE', `/canvases/${plan}`)).status === 409, 'closing it is refused (409)')
  expect(cw.sql(`select count(*) from events where type in ('CanvasStateChanged','CanvasClosed') and stream_id='canvas-${plan}'`)[0][0] === 1, 'nothing was recorded after Rosa\'s tick')

  await shot(s, 'plan-archived-dark')
  await r.evaluate(() => localStorage.setItem('weave:theme', 'light')); await r.reload(); await r.waitForSelector(threadView)
  await planFrame(r, 'light'); await r.waitForSelector('[data-testid=canvas-archived]')
  await shot(r, 'plan-archived-light')
  ok(`screenshots in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner))
  try { await shot(r, 'failed-rosa'); await shot(s, 'failed-sam') } catch { }
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)

