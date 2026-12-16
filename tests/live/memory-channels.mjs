// Live check: memory, slice 3 (private channels, group messages and off the record). Starts its own server (BASE, default
// http://127.0.0.1:5887) and a real runner with a real harness (OpenCode). fixer is Rosa's personal agent, enabled in Checkout app for anyone
// in it. The demo: "What fixer learns in #payments-incident never reaches #checkout-app, and a thread off the record saves nothing."
// 1. In the private #payments-incident (Rosa and fixer; Sam isn't in it) fixer remembers that Northwind's refunds are paused: it goes to the
//    channel's own memory, its text kept out of the events, with a card in the thread that offers Checkout app only as "not allowed".
// 2. Rosa's Memory has a tab for #payments-incident; Sam's has none, and Sam and Alex (an admin, not in the channel) get 404 for it.
// 3. Sam gives fixer work in #checkout-app: it starts without the lesson and can't repeat it.
// 4. Sam takes his thread off the record from its menu: the banner says so, and fixer's cowork_remember there saves nothing.
// Screenshots go to docs/screens/memory-channels/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/memory-channels.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5887'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/memory-channels-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/memory-channels/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('memory-channels')
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const ENV = { ...SCRATCH.env, USERPROFILE: SCRATCH.env.HOME }
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

let server = null, runner = null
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

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page
const theme = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
const shot = async (p, name) => { await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + name + '.png' }) }
const shots = async (p, name) => { for (const t of ['dark', 'light']) { await theme(p, t); await shot(p, `${name}-${t}`) } await theme(p, 'dark') }
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, text: await x.text() } }, [method, path, body])
const json = (x) => JSON.parse(x.text)
async function join(p, handle, name) {
  const code = json(await api(a, 'POST', '/invites', {})).code
  await p.goto(`${BASE}/invite/${code}`)
  await ssoJoin(p, handle, name)
  await p.waitForSelector('[data-channel=general]')
}
async function post(p, text) { await p.fill('[data-testid=composer]', text); await p.keyboard.press('Enter') }
const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
const lastThread = () => sql('select root_id from threads order by root_id desc limit 1')[0].root_id
const answerIn = (thread, agent) => clean(sql(`select group_concat(body, ' ') b from posts where thread_id=${thread} and author_id=${agent} and kind='text'`)[0]?.b)
const personMemoryEvents = (rosa) => sql(`select type, data from events where stream_id='memory-person-${rosa}'`)

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  await r.goto(BASE)
  await newAgent(r, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in one or two short sentences.',
    connect: async command => {
      const parts = command.split(' ')
      runner = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', 'rosas-laptop'], { env: ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
      runner.stdout.on('data', d => process.stdout.write('  [runner] ' + d)); runner.stderr.on('data', d => process.stdout.write('  [runner!] ' + d))
    },
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  const project = json(await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds for the web shop', memberIds: [ids.rosa, ids.sam],
    channels: [{ name: 'checkout-app', kind: 'text' }] })).id
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.fixer}`, { takesWorkFrom: 'members' })).status === 200, "Checkout app with Rosa and Sam; fixer (Rosa's, on her laptop) takes work from anyone in it")
  const incident = json(await api(r, 'POST', '/channels', { name: 'payments-incident', isPrivate: true, projectId: project })).id
  expect((await api(r, 'PUT', `/channels/${incident}/members/${ids.fixer}`)).status === 200, 'Rosa makes the private #payments-incident in Checkout app and adds fixer; Sam is not in it')

  // 1. fixer learns something in the private channel: it stays with the channel
  await r.goto(`${BASE}/c/${incident}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, "@fixer Northwind's refunds are paused until 5 January, so their failed refunds must not be retried. Use your cowork_remember tool to remember that " +
    "(kind learned, how: \"Rosa said so during the Northwind incident\"), then reply in one short sentence.")
  await until("fixer's turn in #payments-incident", () => turnsEnded() >= 1, LONG)
  const incidentThread = lastThread()
  const saved = sql(`select stream_id, data from events where type='MemorySaved'`)
  expect(saved.length === 1 && saved[0].stream_id === `memory-channel-${incident}`, `fixer remembered it for #payments-incident (memory-channel-${incident}), not for Checkout app: ${JSON.stringify(saved.map(e => e.stream_id))}`)
  const lessonId = JSON.parse(saved[0].data).memoryId
  expect(sql("select count(*) n from events where lower(data) like '%5 january%' and type like 'Memory%'")[0].n === 0, 'no memory event holds its text: it lives in memory_texts, outside the event store')
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.waitForSelector(`[data-testid=memory-card][data-memory="${lessonId}"]`)
  const card = clean(await r.textContent(`[data-testid=memory-card][data-memory="${lessonId}"]`))
  expect(card.includes('#payments-incident') && card.includes('Kept for #payments-incident only'), `Rosa sees the card in the thread: "${card.slice(0, 200)}…"`)
  await r.mouse.move(1, 1); await shots(r, 'memory-channels-1-card-in-a-private-channel')
  await r.click(`[data-testid=memory-card][data-memory="${lessonId}"] [data-testid=memory-move]`)
  await r.waitForSelector('[data-testid=memory-move-to]')
  expect(await r.getAttribute('[data-testid=memory-move-to]', 'data-allowed') === 'false', 'Move to… offers Checkout app only as not allowed from here')
  await shots(r, 'memory-channels-2-move-not-allowed'); await r.keyboard.press('Escape')
  expect((await api(r, 'POST', `/memory/${lessonId}/move`, { layer: 'project', ownerId: project })).status === 403, 'and moving it there is refused (Rosa is no lead)')
  expect((await api(a, 'POST', `/memory/${lessonId}/move`, { layer: 'project', ownerId: project })).status === 404, "Alex, an admin outside the channel, can't even see it to move it")

  // 2. the memory page: Rosa has a tab for the channel; Sam and Alex can't see it
  await r.goto(`${BASE}/memory?tab=channel-${incident}`); await r.waitForSelector(`[data-testid=memory-row][data-memory="${lessonId}"]`)
  expect(clean(await r.textContent('[data-testid=memory-layer-title]')) === "#payments-incident's memory", "Rosa's Memory has #payments-incident's memory")
  await r.mouse.move(1, 1); await shots(r, 'memory-channels-3-memory-page')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'memory-channels-4-phone'); await r.setViewportSize({ width: 1440, height: 860 })
  expect(!json(await api(s, 'GET', '/memory')).layers.some(l => l.layer === 'channel'), "Sam's Memory has no tab for it")
  expect((await api(s, 'GET', `/memory/channel/${incident}`)).status === 404, 'Sam gets 404 for the channel\'s memory')
  expect((await api(a, 'GET', `/memory/channel/${incident}`)).status === 404, 'and so does Alex, an admin who is not in the channel')

  // 3. Sam gives fixer work in #checkout-app: it starts without the lesson and can't repeat it
  await s.goto(BASE); await s.click('[data-channel=checkout-app]'); await s.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(s, "@fixer is there anything you were told about Northwind's refunds? Answer in one sentence only from what you started with; don't use any tools.")
  await until("fixer's turn for Sam", () => turnsEnded() >= 2, LONG)
  const samsThread = lastThread()
  const loaded = sql(`select ids from memory_loads where thread_id=${samsThread}`)
  expect(!loaded.some(l => JSON.parse(l.ids).includes(lessonId)), "fixer's harness session in #checkout-app started without #payments-incident's memory")
  const samsAnswer = answerIn(samsThread, ids.fixer)
  expect(!/5 jan|january|paused/i.test(samsAnswer), `and can't repeat it: "${samsAnswer}"`)

  // 4. Sam takes his thread off the record: nothing new is kept from it
  await s.locator('[data-testid=thread-card]').last().click(); await toFullView(s)
  await s.click('[data-testid=thread-more]'); await s.waitForSelector('[data-testid=thread-off-the-record]')
  await shots(s, 'memory-channels-5-thread-menu')
  await s.click('[data-testid=thread-off-the-record]')
  await s.waitForSelector('[data-testid=off-the-record-banner]')
  expect(sql(`select count(*) n from events where type='ThreadOffTheRecord' and stream_id='thread-${samsThread}' and actor_id=${ids.sam}`)[0].n === 1, 'Sam took his thread off the record: ThreadOffTheRecord in its stream')
  await r.goto(`${BASE}${new URL(s.url()).pathname}`); await r.waitForSelector('[data-testid=off-the-record-banner]')
  expect(clean(await r.textContent('[data-testid=off-the-record-banner]')).includes('Sam turned memory off') && await r.locator('[data-testid=off-the-record-back-on]').count() === 0,
    'Rosa sees the banner too, without the button (she neither started it nor leads the project)')
  await post(s, "@fixer one-off: finance wants the salary bands exported as CSV with a header row. Use your cowork_remember tool to remember that " +
    "(kind learned, how: \"Sam asked for it in this thread\"), then reply in one short sentence saying whether it was saved.")
  await until("fixer's turn off the record", () => turnsEnded() >= 3, LONG)
  expect(sql("select count(*) n from events where type in ('MemorySaved','MemorySuggested')")[0].n === 1, 'fixer tried, and nothing was saved: the only memory is still the incident\'s')
  console.log(`  fixer, off the record: "${answerIn(samsThread, ids.fixer)}"`)
  await s.mouse.move(1, 1); await shots(s, 'memory-channels-6-off-the-record')
  await s.setViewportSize({ width: 390, height: 844 }); await s.mouse.move(1, 1); await shots(s, 'memory-channels-7-off-the-record-phone'); await s.setViewportSize({ width: 1440, height: 860 })
  console.log('LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await shot(p, 'FAIL-' + n).catch(() => {})
  if (server?.log) console.log(server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await stop(runner); await stop(server)
  await browser.close()
  SCRATCH.cleanup()
  if (!RUNNER_DATA_WAS_THERE) rmSync(RUNNER_DATA, { recursive: true, force: true })
}
