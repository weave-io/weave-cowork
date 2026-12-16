// Live check: side conversations, slice 4 (new since it last read). Starts its own server (BASE, default http://127.0.0.1:5884) and a real
// runner with a real harness (OpenCode): researcher, Alex's agent. Rosa's thread in #checkout-app has Sam's reply. Alex talks privately with
// researcher about it; researcher reads the thread (a line says so). Three replies later the Thread tab says "3 new" while the side conversation
// shows. Alex asks a follow-up: researcher is told new-replies="3", reads only those (after), and a line says "researcher read 3 new replies
// since it last read". Nothing is recorded in Rosa's thread. Screenshots go to docs/screens/side-conversations/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/side-conversations-new.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/side-new-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/side-conversations/`).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
// each agent's runner on a machine of its own: its own scratch home
const MACHINES = { researcher: freshHarnessHome('new-researcher') }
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
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Explains things to Alex', harness: HARNESS, folder: `${MACHINES.researcher.dir}/own-workspace`,
    instructions: "You are researcher, Alex's assistant at Lumen Labs. Answer in two or three short sentences, and cite the posts you used the way cowork_read_channel says.",
    connect: connect('researcher', 'alexs-laptop'),
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  expect((await api(a, 'PUT', `/channels/${checkout}/members/${ids.researcher}`)).status === 200, 'researcher is in #checkout-app')
  for (const p of [a, r, s]) { await p.goto(BASE); await p.waitForSelector('[data-channel=general]') }

  // Rosa's thread, with Sam's reply
  const say = async (p, body, threadId) => (await api(p, 'POST', `/channels/${checkout}/posts`, { body, threadId })).body.id
  const thread = await say(r, 'Refunds come out a cent off the cart for orders with several discounted lines. Order 4471 paid 47.83 and got 47.84 back.')
  await say(s, 'The cart rounds VAT per line, half-up; refunds round once on the total. Moving both to per-line half-even fixes it.', thread)
  await say(r, 'Invoices are stored, never recalculated, so old invoices stay as they are.', thread)

  // 1. Alex talks privately with researcher about the thread; researcher reads it, and a line in the side conversation says so
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`); await a.waitForSelector(`[data-post="${thread}"]`)
  await a.click('[data-testid=thread-more]'); await a.click('[data-testid=thread-talk-privately]')
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]')
  await a.waitForSelector('[data-testid=side-tab-new]')
  await a.fill(sideComposer, 'In plain words, what is going on in this thread? Read it first.')
  await a.press(sideComposer, 'Enter')
  await a.waitForSelector('[data-testid=side-tab][data-agent=researcher][aria-selected=true]')
  const dm = sql("select id from channels where kind='direct'")[0].id
  const side = sql(`select root_id from threads where channel_id=${dm}`)[0].root_id
  const ended = (n) => until(`researcher's turn ${n} to end`, () => sql(`select count(*) n from events where stream_id='thread-${side}' and type in ('TurnEnded','TurnFailed')`)[0].n >= n, LONG)
  await ended(1)
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  const readsOf = () => sql(`select stream_id, data from events where type='ThreadReadByAgent' order by position`).map(e => ({ stream: e.stream_id, ...JSON.parse(e.data) }))
  const first = readsOf()
  expect(first.length === 1 && first[0].stream === `thread-${side}` && first[0].threadId === thread && first[0].first === true,
    "reading the thread recorded ThreadReadByAgent in the side conversation's own stream")
  await a.waitForSelector('[data-testid=side-conversation] [data-testid=read-line]', { timeout: 20000 })
  const line1 = clean(await a.textContent('[data-testid=side-conversation] [data-testid=read-line]'))
  console.log('  line: ' + line1)
  expect(line1.startsWith('researcher read the thread') && line1.endsWith('(3 posts)'), 'the side conversation says researcher read the thread (3 posts)')
  expect(!(await a.$('[data-testid=thread-tab-new]')), 'the Thread tab says nothing new yet')
  console.log('  researcher said: ' + clean(sql(`select body from posts where thread_id=${side} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body))

  // 2. The thread moves on: three replies. While the side conversation shows, the Thread tab says "3 new"
  await say(s, "Q3's return was filed with half-up, so we can't change how Q3 rounds.", thread)
  await say(r, 'Then we need a cut-over: half-up before 1 October, half-even from then.', thread)
  await say(s, 'Agreed. I will add the cut-over to the change.', thread)
  // (it counts up as each reply lands)
  const says3 = await a.waitForFunction(() => document.querySelector('[data-testid=thread-tab-new]')?.textContent?.trim() === '3 new', null, { timeout: 20000 }).then(() => true, () => false)
  expect(says3, 'the Thread tab says "3 new"')
  await a.mouse.move(1, 1); await shots(a, 'slice4-1-thread-tab-3-new')
  await a.click('[data-testid=thread-tab]')
  expect(!(await a.$('[data-testid=thread-tab-new]')), 'with the Thread tab showing, the count goes')
  await a.click('[data-testid=side-tab]'); await a.waitForSelector('[data-testid=thread-tab-new]')

  // 3. Alex asks a follow-up: researcher is told 3 replies are new, reads only those, and a line says so; the count goes
  await a.fill(sideComposer, 'Anything new since? Should I worry about Q3?')
  await a.press(sideComposer, 'Enter')
  await ended(2)
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  const prompt = JSON.parse(sql(`select data from events where stream_id='thread-${side}' and type='TurnStarted' order by position desc limit 1`)[0].data).prompt
  console.log('  sent: ' + clean(prompt).slice(0, 400))
  expect(prompt.includes(`about-thread="${thread}" new-replies="3"`), 'the follow-up told researcher 3 replies are new')
  expect(!prompt.includes('cut-over'), 'and pasted none of them')
  const tools = sql(`select data from events where type='CoworkToolCalled' and stream_id='thread-${side}' order by position`).map(e => JSON.parse(e.data)).filter(e => e.tool === 'cowork_read_channel')
  console.log('  reads: ' + JSON.stringify(tools.map(t => t.detail)))
  const second = readsOf()
  expect(second.length === 2 && second[1].posts === 3 && second[1].first === false, 'researcher read the 3 new replies, recorded once more')
  expect(tools.at(-1)?.detail?.after === first[0].upTo, 'researcher read only those (after where it last read)')
  await a.waitForFunction(() => document.querySelectorAll('[data-testid=side-conversation] [data-testid=read-line]').length === 2, null, { timeout: 20000 })
  const line2 = clean(await a.$$eval('[data-testid=side-conversation] [data-testid=read-line]', els => els.at(-1).textContent))
  expect(line2 === 'researcher read 3 new replies since it last read', 'the side conversation says "researcher read 3 new replies since it last read"')
  await a.waitForFunction(() => !document.querySelector('[data-testid=thread-tab-new]'), null, { timeout: 20000 })
  console.log('  researcher said: ' + clean(sql(`select body from posts where thread_id=${side} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body))
  await a.mouse.move(1, 1); await shots(a, 'slice4-2-read-only-the-new-replies')

  // 4. Nobody in the thread knows: nothing of it in Rosa's thread's stream or the channel's
  expect(sql(`select count(*) n from events where type='ThreadReadByAgent' and stream_id in ('thread-${thread}', 'channel-${checkout}')`)[0].n === 0, "nothing was recorded in Rosa's thread")
  expect(((await api(r, 'GET', `/threads/${thread}/side-conversations`)).body ?? []).length === 0, "Rosa's view of the thread's side conversations is empty")

  // 5. On a phone: nothing overflows
  await a.setViewportSize({ width: 390, height: 844 })
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`); await a.waitForSelector('[data-testid=side-tab]')
  await a.click('[data-testid=side-tab]'); await a.waitForSelector('[data-testid=side-conversation] [data-testid=read-line]')
  expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'nothing overflows on a phone')
  await shots(a, 'slice4-3-phone')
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
