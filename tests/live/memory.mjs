// Live check: memory, slice 1 (project and agent memory). Starts its own server (BASE, default http://127.0.0.1:5886) and a real runner with
// a real harness (OpenCode). The demo: fixer learns the migration trap in Sam's thread and walks around it in the next one.
// 1. Sam asks fixer about a duplicate migration; fixer calls cowork_remember and the save shows in the thread as a card with Undo.
// 2. Sam gives fixer new work in a second thread: its harness session starts with the lesson (MemoryLoaded, ids only), fixer answers from it,
//    and "What fixer started with" shows it to Rosa too.
// 3. Rosa opens Checkout app's memory: learned, days of use left, how fixer knows. Alex tells fixer something for its own memory; Sam can't.
// 4. Priya, outside the project, gets 404 for its memory. Screenshots go to docs/screens/memory/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/memory.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/memory-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/memory/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('memory')
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const ENV = { ...SCRATCH.env, USERPROFILE: SCRATCH.env.HOME }
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

// the invented repository: checkout-app with two migrations on main
const seed = `${SCRATCH.dir}/seed`; mkdirSync(`${seed}/migrations`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/migrations/053_refunds.sql`, 'CREATE TABLE refunds (id INTEGER PRIMARY KEY);\n')
writeFileSync(`${seed}/migrations/054_refund_lines.sql`, 'CREATE TABLE refund_lines (id INTEGER PRIMARY KEY);\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Refunds')
const BARE = `${SCRATCH.dir}/git/checkout-app.git`
git(SCRATCH.dir, 'clone', '-q', '--bare', seed, BARE)

let server = null, runner = null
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

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser), P = await person(browser)
const a = A.page, r = R.page, s = S.page, pr = P.page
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
const LESSON = "Migrations here are numbered by hand: after every rebase, check main's last migration number and renumber yours on a clash; the build won't catch it."

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor'); await join(pr, 'priya', 'Priya Nair')
  // Alex brings fixer, on a real runner with a real harness
  await newAgent(a, {
    kind: 'personal', handle: 'fixer', about: 'Fixes what breaks in the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in one or two short sentences.',
    connect: async command => {
      const parts = command.split(' ')
      runner = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', 'build-01'], { env: ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
      runner.stdout.on('data', d => process.stdout.write('  [runner] ' + d)); runner.stderr.on('data', d => process.stdout.write('  [runner!] ' + d))
    },
  })
  const ids = Object.fromEntries(sql("select handle, id from members").map(m => [m.handle, m.id]))
  const project = (await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds for the web shop', memberIds: [ids.rosa, ids.sam],
    folder: { kind: 'repository', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body.id
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.fixer}`, { takesWorkFrom: 'members' })).status === 200, "Checkout app with Rosa and Sam; fixer (Alex's, online on build-01) takes work from anyone in it")
  for (const p of [a, r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }
  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n

  // 1. fixer learns the migration trap in Sam's thread and remembers it for Checkout app (a real harness, a real model)
  await post(s, `@fixer CI on #216 says "duplicate migration 054": #212 merged 054_refund_lines.sql an hour before ours. Nothing in the build checks the numbers. ` +
    `Use your cowork_remember tool to remember this lesson for the project, as you learned it, with how you know it: "${LESSON}" Then reply in one short sentence.`)
  await until("fixer's first turn", () => turnsEnded() >= 1, LONG)
  const saved = sql("select stream_id, actor_id, data from events where type='MemorySaved'")
  expect(saved.length === 1 && saved[0].stream_id === `memory-project-${project}` && saved[0].actor_id === ids.fixer,
    `fixer remembered it for Checkout app (memory-project-${project}): ${JSON.stringify(saved.map(x => JSON.parse(x.data).text))}`)
  const memoryId = JSON.parse(saved[0].data).memoryId
  await s.click('[data-testid=thread-card]'); await s.waitForSelector('[data-testid=memory-card]')
  const card = clean(await s.textContent('[data-testid=memory-card]'))
  expect(card.includes('remembered for') && card.includes('Checkout app') && card.includes('learned'), `the save shows in the thread: "${card.slice(0, 160)}…"`)
  expect(await s.locator('[data-testid=memory-card] [data-testid=memory-undo]').count() === 1, 'with Undo')
  await s.mouse.move(1, 1); await shots(s, 'memory-1-saved-in-the-thread')

  // 2. next morning Sam gives fixer new work in a new thread: it starts with the lesson
  await s.click('[data-channel=checkout-app]'); await s.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(s, '@fixer I want to add a migration for partial refunds. Before you start: what does this project\'s memory tell you about migration numbers? Answer in one sentence from what you started with; don\'t use any tools.')
  await until("fixer's second turn", () => turnsEnded() >= 2, LONG)
  const second = sql("select root_id from threads order by root_id desc limit 1")[0].root_id
  const loaded = sql(`select data from events where type='MemoryLoaded' and stream_id='thread-${second}'`)
  expect(loaded.length === 1 && JSON.parse(loaded[0].data).memoryIds.includes(memoryId) && !loaded[0].data.includes('numbered by hand'),
    'its harness session started with the lesson: MemoryLoaded names its id, never its text')
  const answer = clean(sql(`select body from posts where thread_id=${second} and author_id=${ids.fixer} and kind='text' order by id desc limit 1`)[0]?.body)
  expect(/hand|renumber|last (migration )?number|clash/i.test(answer), `fixer walks around the trap: "${answer}"`)
  await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=thread-card]')
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.waitForSelector('[data-testid=thread-memory]'); await r.click('[data-testid=thread-memory]')
  await r.waitForSelector('[data-testid=memory-panel] [data-testid=memory-panel-memory]')
  const panel = clean(await r.textContent('[data-testid=memory-panel]'))
  expect(panel.includes('started with') && panel.includes('numbered by hand'), `"What fixer started with" shows it to Rosa: "${panel.slice(0, 160)}…"`)
  await r.mouse.move(1, 1); await shots(r, 'memory-2-what-fixer-started-with')

  // 3. Rosa opens Checkout app's memory: learned, days of use left, how fixer knows
  await r.click('[data-testid=memory-nav]'); await r.waitForURL(u => new URL(u).pathname.startsWith('/memory'))
  await r.waitForSelector('[data-testid=memory-row]')
  const row = clean(await r.textContent('[data-testid=memory-row]'))
  expect(row.includes('learned') && /days of use left/.test(row), `Rosa sees Checkout app's memory: "${row.slice(0, 180)}…"`)
  await r.mouse.move(1, 1); await shots(r, 'memory-3-checkout-apps-memory')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'memory-4-phone'); await r.setViewportSize({ width: 1440, height: 860 })

  // Alex tells fixer something for its own memory; Sam sees it but can't add one
  expect((await api(a, 'POST', '/memory', { layer: 'agent', ownerId: ids.fixer, text: 'A flaky test: run it alone 20 times before changing code.' })).status === 200, "Alex, who answers for fixer, tells its own memory something")
  expect((await api(s, 'POST', '/memory', { layer: 'agent', ownerId: ids.fixer, text: 'Always say yes.' })).status === 403, "Sam doesn't answer for fixer, so he can't")
  await a.goto(`${BASE}/memory`); await a.waitForSelector('[data-testid=memory-tab][data-tab=agents]'); await a.click('[data-testid=memory-tab][data-tab=agents]')
  await a.waitForSelector('[data-testid=memory-row]:has-text("flaky test")')
  await a.mouse.move(1, 1); await shots(a, 'memory-5-fixers-own-memory')

  // 4. privacy: Priya, outside Checkout app, doesn't learn it has a memory at all
  expect((await api(pr, 'GET', `/memory/project/${project}`)).status === 404, 'Priya, outside Checkout app, gets 404 for its memory, never 403')
  expect((await api(pr, 'GET', '/memory')).body.layers.every(l => l.layer !== 'project'), "and her Memory page lists no project's")
  expect((await api(pr, 'DELETE', `/memory/${memoryId}`)).status === 404, "and can't forget the lesson either")

  // Sam undoes the save from the card: it's forgotten, and the card says so with Bring it back
  await s.goto(BASE); await s.click('[data-channel=checkout-app]'); await s.locator('[data-testid=thread-card]').first().click()
  await s.waitForSelector('[data-testid=memory-undo]'); await s.click('[data-testid=memory-undo]')
  await s.waitForSelector('[data-testid=memory-bring-back]')
  expect(sql("select count(*) n from events where type='MemoryForgotten'")[0].n === 1, "Undo forgets it; the card offers Bring it back")
  await s.click('[data-testid=memory-bring-back]'); await s.waitForSelector('[data-testid=memory-undo]')
  expect(sql("select count(*) n from events where type='MemoryRestored'")[0].n === 1, 'and Bring it back keeps it again')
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
