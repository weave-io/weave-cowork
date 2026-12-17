// A whiteboard drawn on together, end to end (ideas/whiteboard, slice 1): three people signed in through Dex, and Sam on a phone too.
// The demo: in #checkout-app, Rosa opens a whiteboard "Retry flow" on her thread "Retry a declined card" (the thread's ⋯ › Open a document or a
// whiteboard) and Sam opens its card → Rosa draws a section, "Happy path", two boxes and an arrow between them while Sam adds two stickies beside
// it: each sees the other's parts and cursor live, in their colour with their name → Rosa moves a box and the arrow follows it; she moves the
// section and what's in it moves with it → Alex clicks Rosa's face: "Following Rosa", his view pans and zooms with hers until he presses Esc
// → Rosa brings everyone here, and Sam follows her until he stops → on a phone, Sam pinches to zoom, follows Rosa, adds a sticky and draws
// with a finger → a reload, and a restart of the server: everything is still there → Rosa's thread is archived: the board is read only.
// Screenshots dark and light, desktop and phone.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/whiteboard.mjs
//   PORT (default 5884), SHOTS_DIR (default docs/screens/whiteboard/), COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin, ssoSignIn } from '../live/lib.mjs'
import { scratch, REPO, until } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('whiteboard', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/whiteboard/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const P = await person(browser, { viewport: { width: 375, height: 760 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 })
const a = A.page, r = R.page, s = S.page, phone = P.page

const threadView = '[data-testid=thread-view]'
const board = '[data-testid=canvas] [data-testid=whiteboard]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const idOf = (handle) => cw.sql(`select id from members where handle='${handle}'`)[0][0]
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
/** The board's box on the page, and a point in it (x, y from its top left). */
const boxOf = async (p) => (await p.locator(board).boundingBox())
const at = async (p, x, y) => { const b = await boxOf(p); return [b.x + x, b.y + y] }
const partIds = (p) => p.$$eval(`${board} [data-testid=wb-part]`, els => els.map(e => e.getAttribute('data-id')).sort())
const partCount = async (p) => Number(await p.getAttribute(board, 'data-parts'))
const zoomOf = async (p) => Number(await p.getAttribute(board, 'data-zoom'))
/** The board point in the middle of what someone sees. */
const centreOf = async (p) => { const [x, y] = (await p.getAttribute(board, 'data-view')).split(',').map(Number), z = await zoomOf(p), b = await boxOf(p); return [x + b.width / 2 / z, y + b.height / 2 / z] }
const near = ([x1, y1], [x2, y2], d = 3) => Math.hypot(x1 - x2, y1 - y2) <= d
/** A part's box as drawn (its shape's first rect, path or ellipse), on the page. */
const partBox = (p, id) => p.locator(`${board} [data-testid=wb-part][data-id="${id}"] > :first-child`).boundingBox()
const tool = (p, name) => p.click(`${board} [data-testid=wb-tool][data-tool=${name}]`)
async function drag(p, from, to, steps = 12) {
  await p.mouse.move(...await at(p, ...from)); await p.mouse.down()
  await p.mouse.move(...await at(p, ...to), { steps }); await p.mouse.up()
}
async function typeIn(p, text, end = 'Escape') {
  await p.waitForSelector(`${board} [data-testid=wb-editor]`)
  await p.keyboard.type(text, { delay: 15 })
  await p.keyboard.press(end)
  await p.waitForSelector(`${board} [data-testid=wb-editor]`, { state: 'detached' })
}
/** One finger, or two, on a touch screen (Chrome makes pointer events of them, as on a phone). */
async function touch(p, cdp, paths, steps = 10) {
  const b = await boxOf(p)
  const pts = (k) => paths.map((path, id) => { const [[x0, y0], [x1, y1]] = path; return { x: b.x + x0 + (x1 - x0) * k, y: b.y + y0 + (y1 - y0) * k, id } })
  // timestamped 16 ms apart, and the fingers rest before they lift, as a hand does: a lift at full speed is a fling,
  // and Chrome swallows the next tap to stop it
  let t = Date.now() / 1000
  const at = () => (t += 0.016)
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: pts(0), timestamp: at() })
  for (let i = 1; i <= steps; i++) await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: pts(i / steps), timestamp: at() })
  for (let i = 0; i < 12; i++) await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: pts(1), timestamp: at() })
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [], timestamp: at() })
}

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up Lumen Labs and #checkout-app; Rosa and Sam join; Rosa starts "Retry a declined card" ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  await a.click('[data-testid=create-channel]'); await a.fill('[name=name]', 'checkout-app'); await a.fill('[name=topic]', 'Cart, payment and order confirmation'); await a.click('button:has-text("Create channel")')
  await a.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const invite = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
    await p.goto(`${BASE}/invite/${invite}`)
    await ssoJoin(p, handle, name)
    await p.waitForSelector('[data-channel=checkout-app]')
  }
  const channel = cw.sql(`select id from channels where name='checkout-app'`)[0][0]
  const thread = (await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Retry a declined card' })).json.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Card retries are a mess. I\'m sketching what happens now on a whiteboard; add what support hears.', threadId: thread })
  const [rosa, sam] = [idOf('rosa'), idOf('sam')]
  ok('Rosa started "Retry a declined card" in #checkout-app')

  // --- Rosa opens a whiteboard, Retry flow; Sam opens its card ---
  for (const p of [r, s]) { await p.goto(`${BASE}/c/${channel}/threads/${thread}`); await p.waitForSelector(threadView) }
  await r.click(`${threadView} [data-testid=thread-more]`)
  await r.click('[data-testid=open-a-document]')
  await r.click('[data-testid=open-whiteboard]')
  await r.fill('[data-testid=open-whiteboard-name]', 'Retry flow')
  await shot(r, 'whiteboard-open-dark')
  await r.click('[data-testid=open-document-open]')
  await r.waitForSelector(`${board}`)
  const canvasId = Number(await r.getAttribute('[data-testid=canvas]', 'data-canvas'))
  expect(await r.textContent('[data-testid=canvas-title]') === 'Retry flow', 'Rosa\'s whiteboard "Retry flow" opens beside her thread, an empty board')
  await s.click(`${threadView} [data-testid=canvas-card][data-canvas="${canvasId}"] [data-testid=canvas-card-open]`)
  await s.waitForSelector(board)
  expect(await s.textContent(`${threadView} [data-testid=canvas-card][data-canvas="${canvasId}"]`).then(t => t.includes('drawn together')), 'its card in the thread says it\'s a whiteboard, drawn together, and Sam opens it')
  // room to draw: the canvas full screen for both
  for (const p of [r, s]) { await p.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(p)).width > 1000) }

  // --- Rosa draws the happy path in a section; Sam adds stickies beside it ---
  await tool(r, 'section'); await drag(r, [90, 90], [560, 380])
  await typeIn(r, 'Happy path', 'Enter')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 190, 210)); await typeIn(r, 'Charge card')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 430, 210)); await typeIn(r, 'Retry in 1 h')
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 660, 160)); await typeIn(s, 'Customers get 3 emails for one decline')
  await tool(r, 'arrow'); await drag(r, [190, 210], [430, 210])
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 660, 330)); await typeIn(s, 'Support can\'t see which retry failed')
  await until('both boards to show all six parts', async () => await partCount(r) === 6 && await partCount(s) === 6)
  expect(JSON.stringify(await partIds(r)) === JSON.stringify(['a1', 'b1', 'b2', 'n1', 'n2', 's1']), 'Rosa\'s section, boxes and arrow and Sam\'s stickies are on both boards, with ids an agent can say (s1, b1, b2, a1, n1, n2)')
  expect(await s.textContent(`${board} [data-id=b2]`) === 'Retry in 1 h' && (await r.textContent(`${board} [data-id=n1]`)).includes('Customers get 3 emails'), 'each sees what the other typed')
  expect(cw.sql(`select count(*) from canvases where id=${canvasId} and kind='whiteboard' and title='Retry flow'`)[0][0] === 1, 'the server has the whiteboard, keyed by its name in the thread')

  // --- cursors: each sees the other's, in their colour with their name ---
  await s.mouse.move(...await at(s, 700, 250))
  await r.mouse.move(...await at(r, 300, 300))
  await r.waitForSelector(`${board} [data-testid=wb-cursor][data-member="${sam}"]:has-text("Sam")`)
  await s.waitForSelector(`${board} [data-testid=wb-cursor][data-member="${rosa}"]:has-text("Rosa")`)
  ok('each sees the other\'s cursor live, with their name')

  // --- arrows follow their ends; sections hold what's in them ---
  const arrowBefore = await s.getAttribute(`${board} [data-id=a1] path`, 'd')
  await tool(r, 'select'); await drag(r, [190, 210], [190, 320])
  await until('Sam\'s arrow to follow the box', async () => (await s.getAttribute(`${board} [data-id=a1] path`, 'd')) !== arrowBefore)
  ok('Rosa moves Charge card down and, on Sam\'s board, the arrow follows it')
  const [b1Before, n1Before] = [await partBox(s, 'b1'), await partBox(s, 'n1')]
  await drag(r, [110, 75], [150, 115])            // the section's name, above it
  await until('the section\'s contents to move on Sam\'s board', async () => Math.abs((await partBox(s, 'b1')).x - b1Before.x - 40) < 2)
  expect(Math.abs((await partBox(s, 'n1')).x - n1Before.x) < 1, 'Rosa moves the section: Charge card moves with it, Sam\'s sticky outside it stays')
  await r.mouse.click(...await at(r, 640, 560))  // nothing selected
  await s.mouse.move(...await at(s, 720, 300))
  await shot(r, 'whiteboard-dark')

  // --- Alex follows Rosa ---
  await a.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`)
  await a.waitForSelector(board)
  await a.click(`[data-testid=canvas-face][data-member="${rosa}"]`)
  await a.waitForSelector('[data-testid=canvas-followbar]:has-text("Following Rosa")')
  await r.mouse.move(...await at(r, 320, 240))
  const alexZoom = await zoomOf(a)
  await r.keyboard.down('Control'); await r.mouse.wheel(0, -400); await r.keyboard.up('Control')
  await until('Alex\'s view to zoom with Rosa\'s', async () => await zoomOf(a) > alexZoom * 1.2 && near(await centreOf(a), await centreOf(r)))
  await r.mouse.wheel(160, 90)
  await until('Alex\'s view to pan with Rosa\'s', async () => near(await centreOf(a), await centreOf(r)))
  ok('Alex clicks Rosa\'s face: "Following Rosa", and his view pans and zooms with hers')
  await shot(a, 'whiteboard-follow-dark')
  await a.keyboard.press('Escape')
  await a.waitForSelector('[data-testid=canvas-followbar]', { state: 'detached' })
  ok('Esc stops following')

  // --- Rosa brings everyone here ---
  await r.click('[data-testid=canvas-more]'); await r.click('[data-testid=canvas-bring]')
  await s.waitForSelector('[data-testid=canvas-followbar]:has-text("Following Rosa")')
  await until('Sam\'s view to go where Rosa\'s is', async () => near(await centreOf(s), await centreOf(r)))
  await s.click('[data-testid=canvas-follow-stop]')
  await r.click('[data-testid=canvas-bring-stop]')
  ok('Rosa brings everyone here: Sam\'s view goes to hers until he stops')

  // --- Sam on a phone: pinch, follow Rosa, a sticky, a drawing ---
  await phone.goto(BASE); await ssoSignIn(phone, 'sam')
  await phone.waitForSelector('[data-testid=channel-title], [data-testid=open-nav], [data-channel]', { state: 'attached' })
  await phone.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`)
  await phone.waitForSelector(board)
  const phoneTools = await phone.$$eval(`${board} [data-testid=wb-tool]`, els => els.map(e => e.getAttribute('data-tool')))
  expect(JSON.stringify(phoneTools) === JSON.stringify(['select', 'pen', 'sticky', 'text']), 'on a phone the tools are select, pen, sticky and text: sections and arrows wait for a wider screen')
  const cdp = await P.ctx.newCDPSession(phone)
  const before = await zoomOf(phone)
  await touch(phone, cdp, [[[150, 300], [100, 250]], [[220, 370], [280, 430]]])
  await until('the phone\'s board to zoom in', async () => await zoomOf(phone) > before * 1.3)
  ok('Sam pinches to zoom on the phone')
  await phone.locator(`[data-testid=canvas-face][data-member="${rosa}"]`).tap()
  await phone.waitForSelector('[data-testid=canvas-followbar]:has-text("Following Rosa")')
  ok('Sam follows Rosa on the phone')
  await phone.locator(`${board} [data-testid=wb-tool][data-tool=sticky]`).tap()
  await phone.waitForSelector('[data-testid=canvas-followbar]', { state: 'detached' })
  const pb = await boxOf(phone)
  await phone.touchscreen.tap(pb.x + 190, pb.y + 330)
  await phone.waitForSelector(`${board} [data-testid=wb-editor]`)
  await phone.keyboard.type('Send one email, after the last try', { delay: 10 })
  await phone.touchscreen.tap(pb.x + 60, pb.y + 140)
  await phone.waitForSelector(`${board} [data-testid=wb-editor]`, { state: 'detached' })
  await phone.locator(`${board} [data-testid=wb-tool][data-tool=pen]`).tap()
  await touch(phone, cdp, [[[40, 520], [170, 470]]], 16)
  await until('Rosa to see the phone\'s sticky and drawing', async () => (await partIds(r)).includes('n3') && (await partIds(r)).includes('k1'))
  expect((await r.textContent(`${board} [data-id=n3]`)).includes('Send one email'), 'on the phone Sam adds a sticky and draws with a finger, and Rosa sees both')
  await phone.locator(`${board} [data-testid=wb-tool][data-tool=select]`).tap()
  await phone.waitForSelector(`${board} [data-testid=wb-tool][data-tool=select][aria-pressed=true]`)
  await shot(phone, 'whiteboard-phone-dark')

  // --- a reload, and a restart: everything is still there ---
  const all = await partIds(r)
  await r.reload(); await r.waitForSelector(board)
  await until('Rosa\'s reloaded board to have every part', async () => JSON.stringify(await partIds(r)) === JSON.stringify(all))
  ok(`Rosa reloads: all ${all.length} parts are still there`)
  await cw.stopServer()
  await cw.startServer()
  await s.reload(); await s.waitForSelector(board)
  await until('Sam\'s board after a restart to have every part', async () => JSON.stringify(await partIds(s)) === JSON.stringify(all), 30000)
  ok('the server restarts: everything is still there, from what it recorded')

  // --- light theme, desktop and phone ---
  for (const p of [r, phone]) { await p.evaluate(() => localStorage.setItem('weave:theme', 'light')); await p.reload(); await p.waitForSelector(board); await until('the board to load', async () => await partCount(p) === all.length) }
  const samSees = await boxOf(s)
  await s.mouse.move(samSees.x + samSees.width * 0.6, samSees.y + samSees.height * 0.45)
  await r.waitForSelector(`${board} [data-testid=wb-cursor][data-member="${sam}"]`)
  await shot(r, 'whiteboard-light')
  await shot(phone, 'whiteboard-phone-light')

  // --- the thread is archived: the board is read only ---
  expect((await api(r, 'POST', `/threads/${thread}/archive`)).status === 200, 'Rosa archives her thread')
  await r.reload(); await r.waitForSelector(board)
  await r.waitForSelector(`${board}[data-readonly] [data-testid=wb-status]:has-text("Read only: this thread is archived.")`)
  expect(await r.$(`${board} [data-testid=wb-tools]`) === null && JSON.stringify(await partIds(r)) === JSON.stringify(all), 'its whiteboard is read only: everything is there to look at, and no tools')
  await r.evaluate(() => localStorage.setItem('weave:theme', 'dark')); await r.reload(); await r.waitForSelector(board)
  await until('the archived board to load', async () => await partCount(r) === all.length)
  await shot(r, 'whiteboard-archived-dark')
  expect((await api(s, 'POST', `/threads/${thread}/whiteboards`, { name: 'Another board' })).status === 409, 'no new whiteboard opens in the archived thread')
  passed = true
} catch (e) {
  console.error(e)
  for (const [p, name] of [[a, 'alex'], [r, 'rosa'], [s, 'sam'], [phone, 'phone']]) await p.screenshot({ path: `${SHOTS}failed-${name}.png` }).catch(() => {})
  console.error(cw.tail(cw.server, 40))
} finally {
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
