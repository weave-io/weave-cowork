// Live check: side conversations, slice 3 (beside the thread). Starts its own server (BASE, default http://127.0.0.1:5882) and two real
// runners with a real harness (OpenCode): researcher, Alex's agent, and fixer, Sam's. Rosa asks fixer in #checkout-app and Sam adds a reply.
// Alex presses Talk privately on fixer's answer and picks researcher: a tab only Alex sees opens beside the thread ("researcher · only you"),
// with the private look, the banner and the reply box's about chip. Alex asks there; researcher reads the thread, answers and cites the posts it
// used, and a cite lands on Sam's reply in the Thread tab. The first message carries the about card, Direct messages says what it's about, and
// Rosa sees none of it. A thread in #payments-incidents, which researcher isn't in, says so in the banner. Screenshots go to
// docs/screens/side-conversations/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/side-conversations-beside.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5882'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/side-beside-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/side-conversations/`).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
// each agent's runner on a machine of its own: its own scratch home
const MACHINES = { researcher: freshHarnessHome('beside-researcher'), fixer: freshHarnessHome('beside-fixer') }
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
for (const m of Object.values(MACHINES)) writeFileSync(`${m.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

let server = null
const runners = []
// our own processes only, by their own PID (and the harness under the runner): never by name
const stop = (p) => new Promise(res => {
  if (!p || p.exitCode !== null) return res()
  p.once('exit', res)
  try { if (WINDOWS) execFileSync('taskkill', ['/PID', String(p.pid), '/T', '/F'], { stdio: 'ignore' }); else process.kill(-p.pid, 'SIGTERM') } catch { return res() }
  setTimeout(res, 8000)
})
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 60000)
}
const connect = (handle, host) => async command => {
  const parts = command.split(' '), m = MACHINES[handle]
  const r = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', host], { env: { ...m.env, USERPROFILE: m.env.HOME }, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
  r.stdout.on('data', d => process.stdout.write(`  [${handle}] ` + d)); r.stderr.on('data', d => process.stdout.write(`  [${handle}!] ` + d))
  runners.push(r)
}

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page
const theme = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
const shot = async (p, name) => { await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + name + '.png' }) }
const shots = async (p, name) => { for (const t of ['dark', 'light']) { await theme(p, t); await shot(p, `${name}-${t}`) } await theme(p, 'dark') }
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: x.ok ? await x.json().catch(() => null) : null } }, [method, path, body])
async function join(p, handle, name) {
  const code = (await api(a, 'POST', '/invites', {})).body.code
  await p.goto(`${BASE}/invite/${code}`)
  await ssoJoin(p, handle, name)
  await p.waitForSelector('[data-channel=general]')
}
async function post(p, text) { await p.fill('[data-testid=composer]', text); await p.keyboard.press('Enter') }
const sideComposer = '[data-testid=side-conversation] [data-testid=composer]'

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  const checkout = (await api(a, 'POST', '/channels', { name: 'checkout-app', isPrivate: false })).body.id
  await newAgent(s, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${MACHINES.fixer.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in two short sentences. Never use tools.', connect: connect('fixer', 'sams-laptop'),
  })
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Explains things to Alex', harness: HARNESS, folder: `${MACHINES.researcher.dir}/own-workspace`,
    instructions: "You are researcher, Alex's assistant at Lumen Labs. Answer in two or three short sentences, and cite the posts you used the way cowork_read_channel says.",
    connect: connect('researcher', 'alexs-laptop'),
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  for (const agent of ['fixer', 'researcher']) expect((await api(a, 'PUT', `/channels/${checkout}/members/${ids[agent]}`)).status === 200, `${agent} is in #checkout-app`)
  for (const p of [a, r, s]) { await p.goto(BASE); await p.waitForSelector('[data-channel=general]') }

  // Rosa's thread: she asks fixer, fixer answers, and Sam adds where the finance risk is
  await r.click('[data-channel=checkout-app]')
  await post(r, '@fixer Refunds come out a cent off the cart for orders with several discounted lines. Order 4471 paid 47.83 and got 47.84 back. Why might that be?')
  await until("fixer's answer", () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n >= 1, LONG)
  const thread = sql(`select root_id from threads where channel_id=${checkout}`)[0].root_id
  const fixersPost = await until("fixer's post", () => sql(`select id from posts where thread_id=${thread} and author_id=${ids.fixer} and kind='text' order by id desc limit 1`)[0]?.id)
  const samsReply = (await api(s, 'POST', `/channels/${checkout}/posts`, { body: 'Invoices are stored, never recalculated. But the finance export re-derives VAT per line for the quarterly return, so the return would be off by cents.', threadId: thread })).body.id
  expect(!!samsReply, "Sam's reply is in the thread")
  const threadEvents = () => sql(`select count(*) n from events where stream_id in ('thread-${thread}', 'channel-${checkout}')`)[0].n

  // 1. Alex points at fixer's message, presses Talk privately and picks researcher: a tab only Alex sees opens beside the thread, with the
  // banner and the reply box's about chip; nothing is sent yet
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`)
  const fixers = `[data-post="${fixersPost}"]`
  await a.waitForSelector(fixers)
  await a.hover(fixers); await a.click(`${fixers} [data-testid=post-talk-privately]`)
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]')
  await a.waitForSelector('[data-testid=side-tab-new][data-agent=researcher][aria-selected=true]')
  expect(clean(await a.textContent('[data-testid=side-tab-new]')) === 'researcher only you', 'the tab says "researcher · only you"')
  expect(clean(await a.textContent('[data-testid=side-banner]')).startsWith('Only you and researcher see this.'), 'the banner says only Alex and researcher see it')
  expect(clean(await a.textContent('[data-testid=side-about-chip]')).startsWith("About fixer's message ·"), "the reply box says it's about fixer's message")
  await a.fill(sideComposer, 'Which reply here says where the risk for finance is, and what is it? Cite it.')
  await a.mouse.move(1, 1); await shots(a, 'slice3-1-write-beside-the-thread')
  const eventsBefore = threadEvents()

  // 2. Alex sends it: the tab is now the side conversation (a thread in Alex's direct message with researcher); researcher reads the thread and
  // answers with cites
  await a.press(sideComposer, 'Enter')
  await a.waitForSelector('[data-testid=side-tab][data-agent=researcher][aria-selected=true]')
  const dm = sql("select id from channels where kind='direct'")[0].id
  const side = sql(`select root_id from threads where channel_id=${dm}`)[0].root_id
  expect(await a.getAttribute('[data-testid=side-tab]', 'data-side') === String(side), "the tab is the side conversation's thread")
  expect(new URL(a.url()).pathname === `/c/${checkout}/threads/${thread}`, 'and Alex is still beside the thread')
  await until("researcher's answer", () => sql(`select count(*) n from events where stream_id='thread-${side}' and type in ('TurnEnded','TurnFailed')`)[0].n >= 1, LONG)
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  const answer = await until("researcher's post", () => sql(`select body from posts where thread_id=${side} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body)
  console.log('  researcher said: ' + clean(answer))
  const reads = sql(`select data from events where type='CoworkToolCalled' and json_extract(data,'$.agentId')=${ids.researcher}`).map(e => JSON.parse(e.data))
  expect(reads.some(e => e.tool === 'cowork_read_channel' && !e.refused && e.detail?.threadId === thread), 'researcher read the thread with cowork_read_channel')
  expect(/\[post[\s:#]*\d+\]/i.test(answer), 'researcher cited posts by id, as the read output says')
  await a.waitForSelector('[data-testid=side-conversation] .body [data-cite]', { timeout: 20000 })
  expect(!/\[post[\s:#]*\d+\]/i.test(await a.textContent('[data-testid=side-conversation]')), "the answer's text shows no raw cites, only chips")
  expect(clean(await a.textContent('[data-testid=side-conversation] [data-testid=about-card]')).startsWith("About fixer's message in"), "the first message's about card says fixer's message")
  expect(clean(await a.textContent('[data-testid=side-about-chip]')).startsWith('About ') && !clean(await a.textContent('[data-testid=side-about-chip]')).includes("fixer's message"), 'after sending, the chip names the thread')
  await a.mouse.move(1, 1); await shots(a, 'slice3-2-researcher-answers-with-cites')

  // 3. A cite lands on the post it names in the Thread tab, lit: Sam's reply when researcher cited it
  const cited = await a.$$eval('[data-testid=side-conversation] .body [data-cite]', els => els.map(e => Number(e.getAttribute('data-cite'))))
  console.log('  cites: ' + cited.join(', ') + ` (Sam's reply is ${samsReply})`)
  const target = cited.includes(samsReply) ? samsReply : cited[0]
  await a.click(`[data-testid=side-conversation] .body [data-cite="${target}"]`)
  await a.waitForSelector('[data-testid=thread-tab][aria-selected=true]')
  await a.waitForSelector(`[data-testid=thread-view] [data-post="${target}"][data-focused]`)
  expect(await a.$(`[data-testid=thread-view] [data-post="${target}"].post-flash`) !== null, 'the cited post is lit in the Thread tab')
  await shots(a, 'slice3-3-cite-lands-on-the-post')
  expect(cited.includes(samsReply), "researcher cited Sam's reply")

  // 4. Nobody in the thread sees it: nothing new in Rosa's thread, no tabs for Rosa, nothing from the view for her
  expect(threadEvents() === eventsBefore, "nothing was recorded in Rosa's thread or #checkout-app")
  await r.goto(`${BASE}/c/${checkout}/threads/${thread}`); await r.waitForSelector(fixers)
  expect(!(await r.$('[data-testid=side-tabs]')), 'Rosa sees no tabs beside the thread')
  expect(((await api(r, 'GET', `/threads/${thread}/side-conversations`)).body ?? []).length === 0, "Rosa's view of the thread's side conversations is empty")
  await r.mouse.move(1, 1); await shots(r, 'slice3-4-rosa-sees-nothing')

  // 5. Under Direct messages, Alex's conversation with researcher says what it's about; opened there, the about card's "Open the thread" goes back
  await a.waitForSelector('[data-direct=researcher] [data-testid=direct-about]')
  expect(clean(await a.textContent('[data-direct=researcher] [data-testid=direct-about]')).startsWith('about '), 'the Direct messages row says "about …"')
  await a.goto(`${BASE}/c/${dm}/threads/${side}`); await a.waitForSelector('[data-testid=about-card] [data-testid=about-open-thread]')
  await a.mouse.move(1, 1); await shots(a, 'slice3-5-direct-message-about')
  await a.click('[data-testid=about-open-thread]')
  await a.waitForURL(u => new URL(u).pathname === `/c/${checkout}/threads/${thread}`)
  await a.waitForSelector(`[data-testid=thread-view] [data-post="${fixersPost}"]`)

  // 6. The quick look beside the channel has the tabs too
  await a.goto(`${BASE}/c/${checkout}/t/${thread}`); await a.waitForSelector('[data-testid=thread-panel] [data-testid=side-tab]')
  await a.click('[data-testid=thread-panel] [data-testid=side-tab]'); await a.waitForSelector('[data-testid=thread-panel] .body [data-cite]')
  await a.mouse.move(1, 1); await shots(a, 'slice3-6-quick-look')

  // 7. A thread in #payments-incidents, a private channel researcher isn't in: the banner says it reads this one thread because Alex can, and
  // where the text goes
  const incidents = (await api(a, 'POST', '/channels', { name: 'payments-incidents', isPrivate: true })).body.id
  const incident = (await api(a, 'POST', `/channels/${incidents}/posts`, { body: 'The retry queue holds 1,240 refund events; each retry re-sends the same refund. Pausing the worker until we know why.' })).body.id
  await a.goto(`${BASE}/c/${incidents}/threads/${incident}`); await a.waitForSelector(`[data-post="${incident}"]`)
  await a.click('[data-testid=thread-more]'); await a.click('[data-testid=thread-talk-privately]')
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]')
  await a.waitForSelector('[data-testid=side-tab-new]')
  expect(clean(await a.textContent('[data-testid=side-banner]')) === "researcher isn't in #payments-incidents. It may read this thread, and only this thread, because you can. It stops if you leave the channel. The thread's text goes to your machine, where researcher runs.",
    "the banner says researcher isn't in the channel, reads this thread because Alex can, and where the text goes")
  await a.mouse.move(1, 1); await shots(a, 'slice3-7-not-in-the-channel')

  // 8. On a phone: the tabs fit, and nothing overflows
  await a.setViewportSize({ width: 390, height: 844 })
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`); await a.waitForSelector('[data-testid=side-tab]')
  await a.click('[data-testid=side-tab]'); await a.waitForSelector('[data-testid=side-conversation] .body [data-cite]')
  expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'nothing overflows on a phone')
  await shots(a, 'slice3-8-phone')
  await a.setViewportSize({ width: 1440, height: 860 })
  console.log('LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await shot(p, 'FAIL-' + n).catch(() => {})
  if (server?.log) console.log(server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  for (const p of runners) await stop(p)
  await stop(server)
  await browser.close()
  for (const m of Object.values(MACHINES)) m.cleanup()
  if (!RUNNER_DATA_WAS_THERE) rmSync(RUNNER_DATA, { recursive: true, force: true })
}
