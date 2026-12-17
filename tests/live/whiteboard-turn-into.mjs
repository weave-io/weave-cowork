// Live check: Turn into a Diagram or a Plan with a REAL harness (whiteboard slice 4, decision 6). A scratch server signed in through Dex, a real
// runner and OpenCode 2.4.1 (with the person's own Copilot sign-in when it's there, tests/live/lib.mjs). The demo:
//   Rosa draws Happy path on "Retry flow" (boxes and arrows) and Sam adds three stickies → Rosa selects Happy path and picks Turn into → A Diagram:
//   it posts her mention "@researcher turn Happy path into a Diagram" in the thread, quoting the section → researcher reads it with
//   cowork_board_read and opens a Diagram with cowork_canvas_open and from, which links back → the Diagram says "Made by researcher from Happy path
//   on the whiteboard Retry flow, for Rosa" and "Open the section" takes Sam back to it; the section shows what it turned into, which opens it;
//   the sketch is as it was → Rosa turns Sam's three stickies into a Plan the same way → once the thread is archived, nothing turns into anything.
// What the model writes varies, so the check looks at the events, the board and the page, and prints what it made for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5886 node tests/live/whiteboard-turn-into.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default docs/screens/whiteboard/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync } from 'node:fs'
import { launch, person, expect, ok, setUp, ssoJoin, MODEL, newAgent } from './lib.mjs'
import { scratch, REPO, until } from '../e2e/scratch.mjs'

const cw = scratch('whiteboard-turn-into', 5886)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/whiteboard/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// OpenCode's own config and sign-in in the runner's scratch XDG folders: no shell, no edits of files, no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }

const browser = await launch()
const R = await person(browser, { colorScheme: 'dark' }), S = await person(browser, { colorScheme: 'dark' })
const r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const board = '[data-testid=canvas] [data-testid=whiteboard]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const setTheme = async (p, t) => { await p.evaluate(x => localStorage.setItem('weave:theme', x), t); await p.reload() }
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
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
  // nothing stays selected, so the selection bar doesn't sit where the next part goes: a click on the empty board's corner
  await tool(p, 'select'); await p.mouse.click(...await at(p, 30, 30))
}
/** Click the middle of a part, as drawn on the page. */
async function clickPart(p, id, shift = false) {
  const b = await p.locator(`${board} [data-testid=wb-part][data-id="${id}"] > :first-child`).boundingBox()
  if (shift) await p.keyboard.down('Shift')
  await p.mouse.click(b.x + b.width / 2, b.y + b.height / 2)
  if (shift) await p.keyboard.up('Shift')
}
/** Click an empty corner inside a section: it selects the section. */
async function clickSection(p, id) {
  const b = await p.locator(`${board} [data-testid=wb-part][data-id="${id}"] > rect`).boundingBox()
  await p.mouse.click(b.x + 16, b.y + b.height - 16)
}
const turnsEnded = () => cw.sql("select count(*) from events where type in ('TurnEnded','TurnFailed')")[0][0]
const waitTurns = (n) => until(`researcher's turn ${n} to end`, async () => turnsEnded() >= n, 300000)
const lastAgentPost = (handle) => cw.sql(`select p.body from posts p join members m on m.id=p.author_id where m.handle='${handle}' and p.kind='text' order by p.id desc limit 1`)[0]?.[0] ?? ''
const opened = (kind) => cw.sql(`select json_extract(data,'$.canvasId'), json_extract(data,'$.title'), json_extract(data,'$.from') from events where type='CanvasOpened' and json_extract(data,'$.kind')='${kind}' order by position desc limit 1`)[0]
// reading the board: cowork_board_read, or cowork_canvas_read of a whiteboard, which gives the same board lines
const boardReads = () => cw.sql("select json_extract(data,'$.tool'), json_extract(data,'$.refused') from events where type='CoworkToolCalled' and json_extract(data,'$.detail.kind')='whiteboard' and json_extract(data,'$.tool') in ('cowork_board_read','cowork_canvas_read') order by position")
const boardEditsByResearcher = () => cw.sql("select count(*) from events e join members m on m.id=e.actor_id where e.type='DocumentEdited' and m.handle='researcher'")[0][0]

/** Turn what's selected into a Diagram or a Plan, from the bar over the selection. */
async function turnInto(p, kind, shotName) {
  await p.click(`${board} [data-testid=wb-turn-into]`)
  await p.waitForSelector(`${board} [data-testid=wb-turn-menu]`)
  if (shotName) await shot(p, shotName)
  await p.click(`${board} [data-testid=wb-turn-kind][data-kind=${kind}]`)
  await p.waitForSelector(`${board} [data-testid=wb-turn-menu]`, { state: 'detached' })
}

let passed = false
try {
  await cw.startServer()

  // --- Rosa sets up Lumen Labs and brings researcher; Sam joins; Checkout app has them both ---
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  const invite = (await api(r, 'POST', '/invites', {})).json.code
  await s.goto(`${BASE}/invite/${invite}`)
  await ssoJoin(s, 'sam', 'Sam')
  await newAgent(r, {
    kind: 'personal', handle: 'researcher', about: 'Researches the checkout app', harness: HARNESS, folder: `${cw.DIR}/agent`,
    instructions: 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask about a canvas beside the thread.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { host: 'build-01' }) },
  })
  const ids = Object.fromEntries(cw.sql('select handle, id from members'))
  const project = (await api(r, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [ids.sam], channels: [{ name: 'checkout-app', kind: 'text' }] })).json.id
  expect((await api(r, 'PUT', `/projects/${project}/agents/${ids.researcher}`, { takesWorkFrom: 'members' })).status === 200,
    `researcher (Rosa's) runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}, and takes work from anyone in Checkout app`)

  // --- Rosa's thread, with researcher in it, and "Retry flow" beside it ---
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const thread = (await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Retry a declined card' })).json.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: '@researcher we\'re sketching how card retries work now on a whiteboard. Nothing to do yet: just say "ok".', threadId: thread })
  await waitTurns(1)
  const canvasId = (await api(r, 'POST', `/threads/${thread}/whiteboards`, { name: 'Retry flow' })).json.canvasId
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await p.waitForSelector(board)
    await p.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(p)).width > 1000)
  }
  await tool(r, 'section'); await drag(r, [90, 90], [700, 400]); await typeIn(r, 'Happy path', 'Enter')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 190, 200)); await typeIn(r, 'Charge card')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 400, 200)); await typeIn(r, 'Declined?')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 600, 200)); await typeIn(r, 'Retry in 1 h')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 400, 330)); await typeIn(r, 'Order paid')
  await tool(r, 'arrow'); await drag(r, [190, 200], [400, 200])
  await tool(r, 'arrow'); await drag(r, [400, 200], [600, 200])
  await tool(r, 'arrow'); await drag(r, [400, 200], [400, 330])
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 860, 150)); await typeIn(s, 'Customers get 3 emails for one decline')
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 860, 330)); await typeIn(s, 'Bank says "do not honour": retrying won\'t help')
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 1060, 240)); await typeIn(s, 'Support can\'t see which retry failed')
  await until('both boards to show all eleven parts', async () => await partCount(r) === 11 && await partCount(s) === 11)
  const parts = Object.fromEntries((await r.$$eval(`${board} [data-testid=wb-part]`, els => els.map(e => [e.getAttribute('data-id'), e.getAttribute('data-kind')]))))
  const section = Object.keys(parts).find(id => parts[id] === 'section'), stickies = Object.keys(parts).filter(id => parts[id] === 'sticky')
  ok(`Rosa draws Happy path (${section}) with four shapes and three arrows; Sam adds three stickies (${stickies.join(', ')}) beside it`)
  for (const p of [r, s]) { await tool(p, 'select'); await p.click('[data-testid=canvas-full]'); await until('the thread beside the board', async () => (await boxOf(p)).width < 1000); await p.click(`${board} [data-testid=wb-fit]`) }

  // --- Rosa selects Happy path and picks Turn into → A Diagram ---
  await clickSection(r, section)
  await r.waitForSelector(`${board} [data-testid=wb-turn-into]`)
  await r.click(`${board} [data-testid=wb-turn-into]`)
  const menu = clean(await r.$eval(`${board} [data-testid=wb-turn-menu]`, e => e.innerText))
  expect(menu.startsWith('Turn Happy path into') && menu.includes('Gives the work to researcher in this thread, as your mention. The sketch stays as it is.'), `the menu: "${menu}"`)
  await r.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(r)).width > 1000)
  await shot(r, 'whiteboard-turn-into-menu-dark')
  await r.click('[data-testid=canvas-full]'); await until('the thread beside the board', async () => (await boxOf(r)).width < 1000)
  await r.click(`${board} [data-testid=wb-turn-kind][data-kind=diagram]`)
  const posted = await until('Rosa\'s Turn into mention', async () => cw.sql("select m.handle, json_extract(e.data,'$.body'), json_extract(e.data,'$.quote.turnInto'), json_extract(e.data,'$.quote.parts') from events e join members m on m.id=e.actor_id where e.type='MessagePosted' and json_extract(e.data,'$.quote.turnInto') is not null order by e.position desc limit 1")[0])
  expect(posted[0] === 'rosa' && posted[1] === '@researcher turn Happy path into a Diagram' && posted[2] === 'diagram' && JSON.parse(posted[3]).join() === section,
    `it posts Rosa's mention "${posted[1]}" in the thread, quoting ${posted[3]} to turn into a ${posted[2]}`)
  await r.waitForSelector(`${threadView} [data-testid=post-quote-turn-into]`)
  const quoteLine = clean(await r.textContent(`${threadView} [data-testid=post-quote-turn-into]`))
  expect(quoteLine === 'Turn into a Diagram · from Happy path on Retry flow', `under it in the thread: "${quoteLine}"`)
  const before = await partCount(s)

  // --- researcher reads the section and opens a Diagram from it, which links back ---
  await waitTurns(2)
  console.log('  researcher said:\n' + lastAgentPost('researcher').split('\n').map(l => '    ' + l).join('\n'))
  const reads = boardReads()
  expect(reads.some(([, refused]) => !refused), `it read the board: ${reads.map(([t]) => t).join(', ')}`)
  const diagram = opened('diagram')
  expect(!!diagram && JSON.parse(diagram[2] ?? 'null')?.canvasId === canvasId, `it opened the Diagram "${diagram?.[1]}" (canvas ${diagram?.[0]}) from ${diagram?.[2]}`)
  const from = JSON.parse(diagram[2])
  expect(from.section === section, `the Diagram is from the section ${from.section}`)
  console.log('  its Mermaid:\n' + (JSON.parse(cw.sql(`select state from canvases where id=${diagram[0]}`)[0]?.[0] ?? '{}').source ?? '').split('\n').map(l => '    ' + l).join('\n'))
  expect(boardEditsByResearcher() === 0 && await partCount(s) === before, 'the sketch stays as it was: researcher made no edit on the board')

  // --- the Diagram says where it came from; Rosa's opened by itself ---
  await r.waitForSelector(`[data-testid=canvas][data-canvas="${diagram[0]}"] [data-testid=canvas-made-from]`, { timeout: 30000 })
  await r.waitForSelector(`[data-testid=canvas-made-from]:has-text("Happy path")`)
  const line = clean(await r.$eval('[data-testid=canvas-made-from]', e => e.innerText))
  expect(line === `Made by researcher from Happy path on the whiteboard Retry flow, for Rosa Open the section`, `the Diagram opens for Rosa and says: "${line}"`)
  await r.waitForTimeout(1500)            // the frame draws the flowchart
  await shot(r, 'whiteboard-turned-into-diagram-dark')

  // --- Sam: the section shows what it turned into, which opens the Diagram; Open the section goes back ---
  await s.waitForSelector(`${board} [data-testid=wb-turned-into][data-id="${section}"] [data-canvas="${diagram[0]}"]`, { timeout: 30000 })
  const chip = clean(await s.$eval(`${board} [data-testid=wb-turned-into][data-id="${section}"]`, e => e.innerText))
  expect(chip === diagram[1], `on Sam's board, by Happy path: "${chip}"`)
  await shot(s, 'whiteboard-section-turned-into-dark')
  await s.click(`${board} [data-testid=wb-turned-into] [data-canvas="${diagram[0]}"]`)
  await s.waitForSelector(`[data-testid=canvas][data-canvas="${diagram[0]}"] [data-testid=canvas-made-from]:has-text("Happy path")`)
  ok('Sam clicks it: the Diagram opens, saying where it came from')
  await s.click('[data-testid=canvas-made-from-open]')
  await s.waitForSelector(`${board} [data-testid=wb-flash][data-id="${section}"]`)
  ok('Sam clicks "Open the section": the board opens on Happy path and flashes it')

  // --- Rosa turns Sam's three stickies into a Plan ---
  await r.click(`[data-testid=canvas-tab][data-canvas="${canvasId}"]`); await r.waitForSelector(board)
  await clickPart(r, stickies[0]); await clickPart(r, stickies[1], true); await clickPart(r, stickies[2], true)
  await turnInto(r, 'plan')
  await waitTurns(3)
  console.log('  researcher said:\n' + lastAgentPost('researcher').split('\n').map(l => '    ' + l).join('\n'))
  const plan = opened('plan')
  const planFrom = JSON.parse(plan?.[2] ?? 'null')
  expect(!!plan && planFrom?.canvasId === canvasId && planFrom.parts.length >= 1 && planFrom.parts.every(id => stickies.includes(id)),
    `Turn into → A Plan on three stickies: it opened the Plan "${plan?.[1]}" from ${plan?.[2]}`)
  await r.click(`[data-testid=canvas-tab][data-canvas="${canvasId}"]`)
  await r.waitForSelector(`${board} [data-testid=wb-turned-into] [data-canvas="${plan[0]}"]`, { timeout: 30000 })
  await r.click(`${board} [data-testid=wb-fit]`)
  await shot(r, 'whiteboard-turned-into-both-dark')
  await r.click(`${board} [data-testid=wb-turned-into] [data-canvas="${plan[0]}"]`)
  await r.waitForSelector(`[data-testid=canvas][data-canvas="${plan[0]}"] [data-testid=canvas-made-from]:has-text("stickies")`)
  const planLine = clean(await r.$eval('[data-testid=canvas-made-from]', e => e.innerText))
  expect(planLine.startsWith('Made by researcher from') && planLine.includes('on the whiteboard Retry flow'), `the Plan says: "${planLine}"`)
  await r.waitForTimeout(1500)
  await shot(r, 'whiteboard-turned-into-plan-dark')

  // --- light ---
  await setTheme(s, 'light')
  await s.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await s.waitForSelector(`${board} [data-testid=wb-turned-into]`)
  await s.click(`${board} [data-testid=wb-fit]`)
  await shot(s, 'whiteboard-section-turned-into-light')
  await s.click(`${board} [data-testid=wb-turned-into] [data-canvas="${diagram[0]}"]`); await s.waitForSelector('[data-testid=canvas-made-from]:has-text("Happy path")')
  await s.waitForTimeout(1500)
  await shot(s, 'whiteboard-turned-into-diagram-light')
  await setTheme(r, 'light')
  await r.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await r.waitForSelector(board)
  await until('the board to load', async () => await partCount(r) > 0)
  await r.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(r)).width > 1000); await r.click(`${board} [data-testid=wb-fit]`)
  await clickSection(r, section); await r.click(`${board} [data-testid=wb-turn-into]`); await r.waitForSelector(`${board} [data-testid=wb-turn-menu]`)
  await shot(r, 'whiteboard-turn-into-menu-light')
  await r.keyboard.press('Escape'); await r.waitForSelector(`${board} [data-testid=wb-turn-menu]`, { state: 'detached' })
  await r.click('[data-testid=canvas-full]')

  // --- archived: nothing turns into anything ---
  expect((await api(r, 'POST', `/threads/${thread}/archive`)).status === 200, 'Rosa archives the thread')
  const refused = await api(r, 'POST', `/channels/${channel}/posts`, { body: '@researcher turn Happy path into a Diagram', threadId: thread, quote: { canvasId, version: 0, parts: [section], turnInto: 'diagram' } })
  expect(refused.status === 409, `Turn into in the archived thread is refused (${refused.status})`)
  await r.reload(); await r.waitForSelector(`${board}[data-readonly]`)
  await until('the board to load', async () => await partCount(r) > 0)
  await clickSection(r, section)
  await r.waitForTimeout(400)
  expect(!(await r.$(`${board} [data-testid=wb-turn-into]`)), 'on the read-only board, a selection has no Turn into')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-turn-into-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 30) + '\nrunner:\n' + cw.tail(cw.runner, 30))
} finally {
  for (const x of [R, S]) await x.ctx.close()
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
