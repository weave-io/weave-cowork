// Live check: an agent on a whiteboard with a REAL harness (whiteboard slice 2). A scratch server signed in through Dex, a real runner and
// OpenCode 2.4.1 (with the person's own Copilot sign-in when it's there, tests/live/lib.mjs), and a model that has to find and use the board
// tools on its own. The demo:
//   Rosa and Sam draw "Retry flow" beside Rosa's thread "Retry a declined card": a section, two boxes and an arrow, and three stickies →
//   Rosa looks at Happy path with "Retry in 1 h" selected; Sam selects two stickies and "Retry in 1 h" and asks in the canvas's ask box
//   "@researcher what can you infer?" → researcher reads the board as board lines (cowork_board_read), with who's on it and what they've
//   selected, and answers in the thread citing parts, which show as chips, and asks back: the parts its questions are about are ringed on the
//   board in its colour with a question mark → Sam clicks a chip and the board goes to the part → Rosa asks it to tidy the stickies: one
//   step (cowork_board_draw), its cursor on the board while it draws, a bar under the board "researcher made a section …" → Rosa clicks
//   "Undo researcher's change" and the whole step goes back; Redo puts it back.
// What the model writes varies, so the check looks at the events, the board and the page, and prints what it wrote for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5885 node tests/live/whiteboard-agents.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default docs/screens/whiteboard/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync } from 'node:fs'
import { launch, person, expect, ok, setUp, ssoJoin, ssoSignIn, MODEL, newAgent } from './lib.mjs'
import { scratch, REPO, until } from '../e2e/scratch.mjs'

const cw = scratch('whiteboard-agents', 5885)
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
const P = await person(browser, { viewport: { width: 375, height: 760 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2, colorScheme: 'dark' })
const r = R.page, s = S.page, phone = P.page

const threadView = '[data-testid=thread-view]'
const board = '[data-testid=canvas] [data-testid=whiteboard]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const theme = async (p, t) => { await p.evaluate(x => localStorage.setItem('weave:theme', x), t); await p.reload(); await p.waitForSelector(board); await until('the board to load', async () => Number(await p.getAttribute(board, 'data-parts')) > 0) }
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
}
/** Click the middle of a part, as drawn on the page. */
async function clickPart(p, id, shift = false) {
  const b = await p.locator(`${board} [data-testid=wb-part][data-id="${id}"] > :first-child`).boundingBox()
  if (shift) await p.keyboard.down('Shift')
  await p.mouse.click(b.x + b.width / 2, b.y + b.height / 2)
  if (shift) await p.keyboard.up('Shift')
}
const toolCalls = (t) => cw.sql(`select json_extract(data,'$.refused') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='${t}' order by position`)
const turnsEnded = () => cw.sql("select count(*) from events where type in ('TurnEnded','TurnFailed')")[0][0]
const waitTurns = (n) => until(`researcher's turn ${n} to end`, async () => turnsEnded() >= n, 300000)
const lastAgentPost = (handle) => cw.sql(`select p.body from posts p join members m on m.id=p.author_id where m.handle='${handle}' and p.kind='text' order by p.id desc limit 1`)[0]?.[0] ?? ''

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

  // --- Rosa's thread, and the whiteboard Retry flow beside it, drawn by Rosa and Sam ---
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const thread = (await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Retry a declined card' })).json.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Card retries are a mess. I\'m sketching what happens now on a whiteboard; Sam, add what support hears.', threadId: thread })
  const canvasId = (await api(r, 'POST', `/threads/${thread}/whiteboards`, { name: 'Retry flow' })).json.canvasId
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await p.waitForSelector(board)
    await p.click('[data-testid=canvas-full]'); await until('the board to fill the screen', async () => (await boxOf(p)).width > 1000)
  }
  await tool(r, 'section'); await drag(r, [90, 90], [560, 380]); await typeIn(r, 'Happy path', 'Enter')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 190, 210)); await typeIn(r, 'Card declined')
  await tool(r, 'shape'); await r.mouse.click(...await at(r, 430, 210)); await typeIn(r, 'Retry in 1 h')
  await tool(r, 'arrow'); await drag(r, [190, 210], [430, 210])
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 680, 150)); await typeIn(s, 'Customers get 3 emails for one decline')
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 680, 330)); await typeIn(s, 'Support can\'t see which retry failed')
  await tool(s, 'sticky'); await s.mouse.click(...await at(s, 880, 420)); await typeIn(s, 'A new card still gets retried on the old one')
  await until('both boards to show all seven parts', async () => await partCount(r) === 7 && await partCount(s) === 7)
  ok('Rosa draws Happy path (s1) with Card declined (b1) → Retry in 1 h (b2); Sam adds three stickies (n1, n2, n3) beside it')

  // --- Rosa looks at Happy path with b2 selected; Sam selects n1, n2 and b2 and asks in the ask box ---
  for (const p of [r, s]) { await tool(p, 'select'); await p.click('[data-testid=canvas-full]'); await until('the thread beside the board', async () => (await boxOf(p)).width < 1000); await p.click(`${board} [data-testid=wb-fit]`) }
  await clickPart(r, 'b2')
  await clickPart(s, 'n1'); await clickPart(s, 'n2', true); await clickPart(s, 'b2', true)
  await s.waitForSelector('[data-testid=canvas-ask-quote]:has-text("3 selected")')
  const quoted = clean(await s.textContent('[data-testid=canvas-ask-quote]'))
  expect(quoted === 'Quoting Retry flow as it is now · 3 selected: 2 stickies and Retry in 1 h', `Sam's ask box says what it quotes: "${quoted}"`)
  await s.fill('[data-testid=canvas-ask]', '@researcher what can you infer from these? Ask us about anything the board doesn\'t say.')
  await shot(s, 'whiteboard-ask-selection-dark')
  await s.press('[data-testid=canvas-ask]', 'Enter')
  const asked = await until('Sam\'s reply quoting the parts', async () => cw.sql("select json_extract(data,'$.quote.parts') from events where type='MessagePosted' and json_extract(data,'$.quote.parts') is not null")[0]?.[0])
  expect(JSON.stringify(JSON.parse(asked)) === '["n1","n2","b2"]', `Sam's reply goes into the thread quoting the board with the parts selected: ${asked}`)

  // --- researcher reads the board and answers, citing parts and asking back ---
  await waitTurns(1)
  const answer = lastAgentPost('researcher')
  console.log('  researcher said:\n' + answer.split('\n').map(l => '    ' + l).join('\n'))
  const reads = toolCalls('cowork_board_read')
  expect(reads.some(([refused]) => !refused), `the model found the board: cowork_board_read ×${reads.length}`)
  await s.waitForSelector(`${threadView} [data-board-cite]`)
  const chips = await s.$$eval(`${threadView} [data-board-cite]`, els => els.map(e => `${e.getAttribute('data-board-cite')} "${e.textContent.trim()}"`))
  expect(chips.length >= 1, `its answer cites parts, shown as chips: ${chips.join(', ')}`)
  await until('the rings on the board', async () => (await s.$$(`${board} [data-testid=wb-question]`)).length >= 1, 15000)
  const rings = await s.$$eval(`${board} [data-testid=wb-question]`, els => els.map(e => e.getAttribute('data-id')))
  expect(rings.length >= 1, `the parts its open questions are about are ringed in its colour with a question mark: ${rings.join(', ')}`)
  await shot(s, 'whiteboard-agent-answers-dark')

  // --- Sam clicks a chip: the board goes to the part ---
  const first = await s.getAttribute(`${threadView} [data-board-cite]`, 'data-board-cite')
  await s.click(`${board} [data-testid=wb-zoom-out]`); await s.click(`${board} [data-testid=wb-zoom-out]`); await s.click(`${board} [data-testid=wb-zoom-out]`)
  await s.click(`${threadView} [data-board-cite]`)
  await s.waitForSelector(`${board} [data-testid=wb-flash][data-id="${first}"]`)
  ok(`Sam clicks the chip for ${first}: the board goes to it and flashes it`)

  // --- the answer and the rings, light, and on Sam's phone ---
  await phone.goto(BASE); await ssoSignIn(phone, 'sam')
  await phone.waitForSelector('[data-testid=channel-title], [data-testid=open-nav], [data-channel]', { state: 'attached' })
  await phone.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${canvasId}`); await phone.waitForSelector(board)
  await until('the rings on the phone', async () => (await phone.$$(`${board} [data-testid=wb-question]`)).length >= 1, 15000)
  await shot(phone, 'whiteboard-agent-answers-phone-dark')
  await theme(s, 'light'); await until('the rings', async () => (await s.$$(`${board} [data-testid=wb-question]`)).length >= 1, 15000)
  await shot(s, 'whiteboard-agent-answers-light')
  await theme(phone, 'light'); await until('the rings', async () => (await phone.$$(`${board} [data-testid=wb-question]`)).length >= 1, 15000)
  await shot(phone, 'whiteboard-agent-answers-phone-light')
  await theme(s, 'dark'); await theme(phone, 'dark')

  // --- Rosa asks it to tidy the stickies: one step, drawn live with its cursor ---
  await r.fill(`${threadView} [data-testid=composer]`, '@researcher thanks. Please tidy Sam\'s three stickies on the board into a section called "What support hears".')
  await r.keyboard.press('Enter')
  let cursorSeen = false
  await until('researcher\'s second turn to end', async () => {
    if (!cursorSeen && await r.$(`${board} [data-testid=wb-cursor][data-member="${ids.researcher}"]`)) cursorSeen = true
    return turnsEnded() >= 2
  }, 300000)
  console.log('  researcher said:\n' + lastAgentPost('researcher').split('\n').map(l => '    ' + l).join('\n'))
  const draws = toolCalls('cowork_board_draw')
  expect(draws.some(([refused]) => !refused), `cowork_board_draw ×${draws.length} (${draws.filter(([x]) => x).length} refused)`)
  const step = cw.sql("select json_extract(data,'$.step.id'), json_extract(data,'$.step.summary') from events where type='DocumentEdited' and json_extract(data,'$.step.kind')='drawn' order by position desc limit 1")[0]
  expect(!!step, `recorded as researcher's DocumentEdited with step ${step?.[0]}: "${step?.[1]}"`)
  await r.waitForSelector(`${board} [data-testid=wb-part][data-kind=section]:has-text("What support hears")`)
  ok(cursorSeen ? 'the section "What support hears" is on Rosa\'s board, and she saw researcher\'s cursor where it drew' : 'the section "What support hears" is on Rosa\'s board (its cursor came and went between polls)')
  await r.waitForSelector(`${board} [data-testid=wb-step]:not([data-undone])`)
  const bar = clean(await r.textContent(`${board} [data-testid=wb-step] span.truncate`))
  const undoWords = await r.getAttribute(`${board} [data-testid=wb-step-undo]`, 'aria-label')
  expect(bar.startsWith('researcher ') && undoWords === 'Undo researcher\'s change', `under the board: "${bar}" [${undoWords}]`)
  await r.click(`${board} [data-testid=wb-fit]`)
  await shot(r, 'whiteboard-agent-step-dark')
  await phone.reload(); await phone.waitForSelector(`${board} [data-testid=wb-step]`)
  await shot(phone, 'whiteboard-agent-step-phone-dark')

  // --- Rosa undoes it: the whole step goes back; Redo puts it back ---
  const sections = async (p) => (await p.$$(`${board} [data-testid=wb-part][data-kind=section]`)).length
  await r.click(`${board} [data-testid=wb-step-undo]`)
  await until('the section to go', async () => await sections(r) === 1 && await sections(s) === 1, 15000)
  await r.waitForSelector(`${board} [data-testid=wb-step][data-undone]:has-text("Undid researcher's change")`)
  const undone = cw.sql(`select m.handle from events e join members m on m.id=e.actor_id where e.type='DocumentEdited' and json_extract(e.data,'$.step.kind')='undone'`)[0]?.[0]
  expect(undone === 'rosa', 'Rosa clicks "Undo researcher\'s change": the whole step goes back, on Sam\'s board too, recorded as her edit')
  await shot(r, 'whiteboard-agent-undone-dark')
  await theme(r, 'light'); await r.waitForSelector(`${board} [data-testid=wb-step][data-undone]`)
  await shot(r, 'whiteboard-agent-undone-light')
  await r.click(`${board} [data-testid=wb-step-redo]`)
  await until('the section to come back', async () => await sections(r) === 2 && await sections(s) === 2, 15000)
  await r.waitForSelector(`${board} [data-testid=wb-step]:not([data-undone])`)
  await shot(r, 'whiteboard-agent-step-light')
  ok('Redo puts it back')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [s, 'sam'], [phone, 'phone']]) await p.screenshot({ path: `${SHOTS}failed-agents-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 30) + '\nrunner:\n' + cw.tail(cw.runner, 30))
} finally {
  for (const x of [R, S, P]) await x.ctx.close()
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
