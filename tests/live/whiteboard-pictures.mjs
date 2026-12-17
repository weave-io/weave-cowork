// Live check: pictures and versions of a whiteboard (whiteboard slice 3), with a REAL harness. A scratch server signed in through Dex, a real
// runner and OpenCode 2.4.1 (with the person's own Copilot sign-in when it's there, tests/live/lib.mjs). The demo:
//   Rosa draws Happy path on "Retry flow" and circles "Retry in 1 h" with the pen → she pastes a photo of the whiteboard in the office onto the
//   board: it becomes an artifact of the thread, Sam sees it on his board, and Alex, who isn't in Checkout app, can't open it → Rosa asks
//   researcher to check the happy path: it reads section s1 as a picture (cowork_board_read { section, picture }) and says what she circled →
//   Rosa names a version, "Agreed with support"; Sam opens it from the version picker, read only → Rosa exports the board as PNG and SVG, and
//   Happy path alone as SVG → she posts Happy path to the thread as a picture, a card everyone who sees the thread can open, and Alex can't.
// What the model writes varies, so the check looks at the events, the board and the page, and prints what it wrote for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5886 node tests/live/whiteboard-pictures.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default docs/screens/whiteboard/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync, readFileSync } from 'node:fs'
import { launch, person, expect, ok, setUp, ssoJoin, ssoSignIn, MODEL, newAgent } from './lib.mjs'
import { scratch, REPO, until } from '../e2e/scratch.mjs'

const cw = scratch('whiteboard-pictures', 5886)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/whiteboard/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }

const browser = await launch()
const R = await person(browser, { colorScheme: 'dark', acceptDownloads: true }), S = await person(browser, { colorScheme: 'dark' }), A = await person(browser, { colorScheme: 'dark' })
const P = await person(browser, { viewport: { width: 375, height: 760 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2, colorScheme: 'dark' })
const r = R.page, s = S.page, alex = A.page, phone = P.page

const threadView = '[data-testid=thread-view]'
const board = '[data-testid=canvas] [data-testid=whiteboard]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const theme = async (p, t) => { await p.evaluate(x => localStorage.setItem('weave:theme', x), t); await p.reload(); await p.waitForSelector(board); await until('the board to load', async () => Number(await p.getAttribute(board, 'data-parts')) > 0) }
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
const status = (p, path) => p.evaluate(async u => (await fetch(u)).status, path)
const boxOf = (p) => p.locator(board).boundingBox()
const at = async (p, x, y) => { const b = await boxOf(p); return [b.x + x, b.y + y] }
const partCount = async (p) => Number(await p.getAttribute(board, 'data-parts'))
const tool = (p, name) => p.click(`${board} [data-testid=wb-tool][data-tool=${name}]`)
async function drag(p, from, to, steps = 12) {
  await p.mouse.move(...await at(p, ...from)); await p.mouse.down()
  await p.mouse.move(...await at(p, ...to), { steps }); await p.mouse.up()
}
async function typeIn(p, text, end = 'Escape') {
  await p.waitForSelector(`${board} [data-testid=wb-editor]`)
  await p.keyboard.type(text, { delay: 10 })
  await p.keyboard.press(end)
  await p.waitForSelector(`${board} [data-testid=wb-editor]`, { state: 'detached' })
}
/** Click a part as drawn on the page: a section by its name, anything else in its middle. */
async function clickPart(p, id) {
  const label = p.locator(`${board} [data-testid=wb-part][data-id="${id}"][data-kind=section] > text`)
  const b = await (await label.count() ? label : p.locator(`${board} [data-testid=wb-part][data-id="${id}"] > :first-child`)).boundingBox()
  await p.mouse.click(b.x + Math.min(b.width / 2, 30), b.y + b.height / 2)
}
const menu = async (p, item) => { await p.click('[data-testid=canvas-more]'); await p.click(`[data-testid=${item}]`); await p.waitForSelector(`[data-testid=${item}]`, { state: 'hidden' }) }
const turnsEnded = () => cw.sql("select count(*) from events where type in ('TurnEnded','TurnFailed')")[0][0]
const lastAgentPost = (handle) => cw.sql(`select p.body from posts p join members m on m.id=p.author_id where m.handle='${handle}' and p.kind='text' order by p.id desc limit 1`)[0]?.[0] ?? ''
/** a photo of the whiteboard in the office, as a phone would take one: made in the page, pasted onto the board as a file */
const pastePhoto = (p) => p.locator(board).evaluate(async el => {
  const c = document.createElement('canvas'); c.width = 960; c.height = 640
  const g = c.getContext('2d')
  g.fillStyle = '#e9e6df'; g.fillRect(0, 0, 960, 640)
  g.fillStyle = '#fbfaf7'; g.fillRect(40, 40, 880, 560)
  g.strokeStyle = '#1d4ed8'; g.lineWidth = 6; g.font = '600 44px sans-serif'; g.fillStyle = '#1d4ed8'
  g.strokeRect(90, 120, 220, 100); g.fillText('Charge', 130, 185)
  g.strokeRect(390, 120, 220, 100); g.fillText('Declined?', 405, 185)
  g.beginPath(); g.moveTo(310, 170); g.lineTo(390, 170); g.stroke()
  g.strokeStyle = '#b91c1c'; g.beginPath(); g.ellipse(500, 420, 200, 90, 0, 0, Math.PI * 2); g.stroke()
  g.fillStyle = '#b91c1c'; g.fillText('24 h, not 3 tries', 330, 435)
  const blob = await new Promise(ok => c.toBlob(ok, 'image/png'))
  const clipboardData = new DataTransfer(); clipboardData.items.add(new File([blob], 'office-whiteboard.png', { type: 'image/png' }))
  el.focus()
  el.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }))
})

let passed = false
try {
  await cw.startServer()

  // --- Rosa sets up Lumen Labs and brings researcher; Sam joins Checkout app; Alex joins Lumen Labs, but not Checkout app ---
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  const invite = (await api(r, 'POST', '/invites', {})).json.code
  await s.goto(`${BASE}/invite/${invite}`); await ssoJoin(s, 'sam', 'Sam')
  const invite2 = (await api(r, 'POST', '/invites', {})).json.code
  await alex.goto(`${BASE}/invite/${invite2}`); await ssoJoin(alex, 'alex', 'Alex')
  await newAgent(r, {
    kind: 'personal', handle: 'researcher', about: 'Researches the checkout app', harness: HARNESS, folder: `${cw.DIR}/agent`,
    instructions: 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask about a canvas beside the thread.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { host: 'build-01' }) },
  })
  const ids = Object.fromEntries(cw.sql('select handle, id from members'))
  const project = (await api(r, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [ids.sam], channels: [{ name: 'checkout-app', kind: 'text' }] })).json.id
  expect((await api(r, 'PUT', `/projects/${project}/agents/${ids.researcher}`, { takesWorkFrom: 'members' })).status === 200,
    `researcher (Rosa's) runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}; Sam is in Checkout app, Alex isn't`)

  // --- Rosa's thread and Retry flow: Happy path, two boxes and an arrow, and her circle around Retry in 1 h ---
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const thread = (await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Retry a declined card' })).json.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Sketching the retry flow we agreed with support.', threadId: thread })
  const canvasId = (await api(r, 'POST', `/threads/${thread}/whiteboards`, { name: 'Retry flow' })).json.canvasId
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await p.waitForSelector(board)
    await p.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(p)).width > 1000)
  }
  await tool(r, 'section'); await drag(r, [90, 90], [560, 380]); await typeIn(r, 'Happy path', 'Enter')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 190, 210)); await typeIn(r, 'Card declined')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 430, 210)); await typeIn(r, 'Retry in 1 h')
  await tool(r, 'arrow'); await drag(r, [190, 210], [430, 210])
  await tool(r, 'pen')
  {
    const [cx, cy] = await at(r, 430, 210)
    await r.mouse.move(cx + 110, cy); await r.mouse.down()
    for (let i = 1; i <= 36; i++) await r.mouse.move(cx + 110 * Math.cos(i / 36 * Math.PI * 2), cy + 62 * Math.sin(i / 36 * Math.PI * 2))
    await r.mouse.up()
  }
  await until('Rosa\'s five parts on both boards', async () => await partCount(r) === 5 && await partCount(s) === 5)
  ok('Rosa draws Happy path (s1) with Card declined (b1) → Retry in 1 h (b2), and circles Retry in 1 h with the pen (k1)')

  // --- Rosa pastes a photo of the office whiteboard: an artifact of the thread; Sam sees it; Alex can't open it ---
  await tool(r, 'select')
  await r.mouse.move(...await at(r, 900, 300))
  await pastePhoto(r)
  await r.waitForSelector(`${board} [data-testid=wb-part][data-kind=image]`)
  const artifact = Number(await r.getAttribute(`${board} [data-testid=wb-part][data-kind=image]`, 'data-artifact'))
  const row = cw.sql(`select a.thread_id, m.handle, a.kind from artifacts a join members m on m.id=a.agent_id where a.id=${artifact}`)[0]
  expect(row?.[0] === thread && row[1] === 'rosa' && row[2] === 'image', `the photo is artifact ${artifact} of the thread, shown by Rosa (${row?.join(', ')}), and the board holds its reference`)
  await s.waitForSelector(`${board} [data-testid=wb-part][data-kind=image][data-artifact="${artifact}"]`)
  expect(await status(s, `/api/artifacts/${artifact}/versions/1/image`) === 200, 'Sam sees the photo on his board (the picture loads for him)')
  await alex.goto(BASE)
  expect(await status(alex, `/api/artifacts/${artifact}/versions/1/image`) === 404 && (await api(alex, 'GET', `/artifacts/${artifact}`)).status === 404,
    'Alex, who isn\'t in Checkout app, can\'t open it: 404, as if it weren\'t there')
  await r.click(`${board} [data-testid=wb-fit]`); await s.click(`${board} [data-testid=wb-fit]`)
  await shot(r, 'whiteboard-image-dark')

  // --- Rosa asks researcher to check the happy path: it reads s1 as a picture ---
  await r.click('[data-testid=canvas-full]'); await until('the thread beside the board', async () => (await boxOf(r)).width < 1000)
  await r.click(`${board} [data-testid=wb-fit]`)
  // (SKIP_AGENT=1 leaves the agent out, to check the rest without a model)
  if (!process.env.SKIP_AGENT) {
    await r.fill(`${threadView} [data-testid=composer]`, '@researcher please check the happy path on the whiteboard Retry flow. Look at section s1 as a picture (cowork_board_read with section "s1" and picture true) and tell me in two sentences what I circled.')
    await r.keyboard.press('Enter')
    await until('researcher\'s turn to end', async () => turnsEnded() >= 1, 300000)
    console.log('  researcher said:\n' + lastAgentPost('researcher').split('\n').map(l => '    ' + l).join('\n'))
    const reads = cw.sql("select json_extract(data,'$.detail.section'), json_extract(data,'$.detail.picture'), json_extract(data,'$.refused') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='cowork_board_read' order by position")
    console.log('  its board reads (section, picture, refused): ' + JSON.stringify(reads))
    expect(reads.some(([sec, pic, refused]) => sec === 's1' && pic && !refused), 'researcher reads section s1 as a picture: cowork_board_read { section: "s1", picture: true }')
  }

  // --- Rosa names a version; Sam opens it read only from the picker ---
  await menu(r, 'whiteboard-name-version')
  await r.fill(`${board} [data-testid=wb-version-name]`, 'Agreed with support')
  await shot(r, 'whiteboard-name-version-dark')
  await r.click(`${board} [data-testid=wb-version-save]`)
  await r.waitForSelector(`${board} [data-testid=wb-name-version]`, { state: 'detached' })
  const named = cw.sql("select json_extract(data,'$.name'), json_extract(data,'$.text') from events where type='WhiteboardVersionNamed'")[0]
  expect(named?.[0] === 'Agreed with support' && named[1].includes('section s1 "Happy path"'), 'Rosa names this version "Agreed with support": WhiteboardVersionNamed, with the board as its lines')
  await s.click('[data-testid=canvas-full]'); await until('the thread beside the board', async () => (await boxOf(s)).width < 1000)
  await s.click('[data-testid=canvas-version]')
  await s.waitForSelector('[data-testid=canvas-version-item][data-mark=named]:has-text("Agreed with support")')
  await shot(s, 'whiteboard-versions-dark')
  await s.click('[data-testid=canvas-version-item][data-mark=named]')
  await s.waitForSelector(`${board}[data-earlier]`)
  await until('the version\'s parts', async () => await partCount(s) === 6)
  const said = clean(await s.textContent(`${board} [data-testid=wb-status]`))
  expect(said.includes('Agreed with support') && said.includes('read only') && !(await s.$(`${board} [data-testid=wb-tools]`)), `Sam opens it from the version picker, read only: "${said}"`)
  await shot(s, 'whiteboard-version-read-only-dark')
  await s.click('[data-testid=canvas-version]'); await s.click('[data-testid=canvas-version-item][data-mark=now]')
  await s.waitForSelector(`${board}:not([data-earlier]) [data-testid=wb-tools]`)

  // --- Rosa exports the board as PNG and SVG, and Happy path alone as SVG ---
  const saved = async (go) => { const [d] = await Promise.all([r.waitForEvent('download'), go()]); const path = `${cw.DIR}/${d.suggestedFilename()}`; await d.saveAs(path); return { name: d.suggestedFilename(), bytes: readFileSync(path) } }
  const pngFile = await saved(() => menu(r, 'whiteboard-export-png'))
  expect(pngFile.name === 'retry-flow.png' && pngFile.bytes.subarray(1, 4).toString() === 'PNG' && pngFile.bytes.length > 20000, `Export as PNG: ${pngFile.name}, ${Math.round(pngFile.bytes.length / 1024)} KB`)
  const svgFile = await saved(() => menu(r, 'whiteboard-export-svg'))
  const svg = svgFile.bytes.toString()
  expect(svgFile.name === 'retry-flow.svg' && svg.startsWith('<svg') && svg.includes('data:image/png;base64,') && svg.includes('Happy path') && !svg.includes('var(--'),
    `Export as SVG: ${svgFile.name}, ${Math.round(svg.length / 1024)} KB, standing alone (the photo and the font inlined, no CSS variables)`)
  await clickPart(r, 's1')
  await r.waitForSelector(`${board} [data-testid=wb-bar] [data-testid=wb-post]`)
  await shot(r, 'whiteboard-section-bar-dark')
  const sectionSvg = await saved(async () => { await r.click(`${board} [data-testid=wb-export]`); await r.click('[data-testid=wb-export-svg]') })
  const only = sectionSvg.bytes.toString()
  expect(sectionSvg.name === 'happy-path-retry-flow.svg' && only.includes('Retry in 1 h') && !only.includes('data:image/png;base64,'), `the section's Export → As SVG: ${sectionSvg.name}, Happy path alone (no photo)`)

  // --- Rosa posts Happy path to the thread: a card everyone who sees the thread can open ---
  await clickPart(r, 's1')
  await r.click(`${board} [data-testid=wb-bar] [data-testid=wb-post]`)
  const title = 'Happy path · Retry flow, version “Agreed with support”'
  await r.waitForSelector(`${threadView} [data-testid=artifact-card][aria-label="Open ${title}"]`)
  const posted = Number(await r.getAttribute(`${threadView} [data-testid=artifact-card][aria-label="Open ${title}"]`, 'data-artifact'))
  await s.waitForSelector(`${threadView} [data-testid=artifact-card][data-artifact="${posted}"]`)
  expect(await status(s, `/api/artifacts/${posted}/versions/1/image`) === 200 && await status(alex, `/api/artifacts/${posted}/versions/1/image`) === 404,
    `Rosa posts Happy path to the thread: a card "${title}" (artifact ${posted}) Sam sees and opens; Alex can't`)
  await s.locator(`${threadView} [data-testid=artifact-card][data-artifact="${posted}"]`).scrollIntoViewIfNeeded()
  await shot(s, 'whiteboard-posted-dark')
  await s.click(`${threadView} [data-testid=artifact-card][data-artifact="${posted}"]`)
  await s.waitForSelector(`[data-testid=canvas][data-artifact="${posted}"]`)
  await shot(s, 'whiteboard-posted-open-dark')

  // --- light, and on Sam's phone ---
  await s.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await s.waitForSelector(board)
  await theme(s, 'light'); await s.click(`${board} [data-testid=wb-fit]`)
  await s.waitForSelector(`${board} [data-testid=wb-part][data-kind=image]`)
  await shot(s, 'whiteboard-image-light')
  await s.locator(`${threadView} [data-testid=artifact-card][data-artifact="${posted}"]`).scrollIntoViewIfNeeded()
  await shot(s, 'whiteboard-posted-light')
  await phone.goto(BASE); await ssoSignIn(phone, 'sam')
  await phone.waitForSelector('[data-testid=channel-title], [data-testid=open-nav], [data-channel]', { state: 'attached' })
  await phone.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await phone.waitForSelector(board)
  await phone.waitForSelector(`${board} [data-testid=wb-part][data-kind=image]`)
  await shot(phone, 'whiteboard-image-phone-dark')
  await theme(phone, 'light'); await shot(phone, 'whiteboard-image-phone-light')
  ok('Sam sees the photo in light, and on his phone')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [s, 'sam'], [phone, 'phone']]) await p.screenshot({ path: `${SHOTS}failed-pictures-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 30) + '\nrunner:\n' + cw.tail(cw.runner, 30))
} finally {
  for (const x of [R, S, A, P]) await x.ctx.close()
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
