// Live check: reminders from agents (everyday conversation, slice 9). Starts its own server (BASE, default http://127.0.0.1:5884) and a real
// runner with a real harness (OpenCode). Rosa asks reviewer for a reminder tomorrow; reviewer calls cowork_remind. Rosa sees the reminder in the
// thread and in Later, set by reviewer; Sam sees nothing; Rosa cancels it. Screenshots go to docs/screens/everyday-conversation/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/agent-reminders.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/agent-reminders-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/everyday-conversation/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('agent-reminders')
// on Windows .NET finds the home folder without HOME: the runner keeps its workspaces there; remove them afterwards only if this run made them
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const ENV = { ...SCRATCH.env, USERPROFILE: SCRATCH.env.HOME }
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

// the invented repository: checkout-app with src/tax.ts on main
const seed = `${SCRATCH.dir}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/tax.ts`, 'export function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Tax')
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

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  // Alex brings reviewer, on a real runner with a real harness
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'reviewer'); await a.fill('[name=about]', 'Reviews the checkout app')
  await a.fill('[name=instructions]', 'You are reviewer, on the Lumen Labs checkout app. Answer in one short sentence.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${SCRATCH.dir}/own-workspace`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  const parts = (await a.textContent('[data-testid=runner-command]')).trim().split(' ')
  runner = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', 'build-01'], { env: ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
  runner.stdout.on('data', d => process.stdout.write('  [runner] ' + d)); runner.stderr.on('data', d => process.stdout.write('  [runner!] ' + d))
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 60000 })
  await a.click('button:has-text("Skip")')
  const ids = Object.fromEntries(sql("select handle, id from members").map(m => [m.handle, m.id]))
  const project = (await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds for the web shop', memberIds: [ids.rosa, ids.sam],
    folder: { kind: 'repository', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body.id
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.reviewer}`, { takesWorkFrom: 'members' })).status === 200, "Checkout app with Rosa and Sam; reviewer (Alex's, online on build-01) takes work from anyone in it")
  for (const p of [a, r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
  const tomorrow = new Date(Date.now() + 86400000); tomorrow.setUTCHours(9, 0, 0, 0)

  // 1. Rosa asks reviewer for a reminder; reviewer calls cowork_remind (a real harness, a real model)
  await post(r, `@reviewer I can't merge the refunds fix yet. Use your cowork_remind tool to remind me at ${tomorrow.toISOString()} to merge the refunds fix once CI on main is green. Then reply with one short sentence.`)
  await until("reviewer's turn", () => turnsEnded() >= 1, LONG)
  const set = sql("select stream_id, actor_id, data from events where type='ReminderSet'")
  expect(set.length === 1 && set[0].stream_id === `person-${ids.rosa}` && set[0].actor_id === ids.reviewer, `reviewer set the reminder, in Rosa's own stream: ${JSON.stringify(set.map(s => JSON.parse(s.data).note))}`)

  // 2. Rosa sees it in the thread (only Rosa), and in Later as set by reviewer; Sam sees nothing
  await r.click('[data-testid=thread-card]'); await r.waitForSelector('[data-testid=agent-reminder]')
  expect(clean(await r.textContent('[data-testid=agent-reminder]')).includes('set by reviewer'), "Rosa sees the reminder card in the thread, set by reviewer")
  await r.mouse.move(1, 1); await shots(r, 'agent-reminders-1-rosa-thread')
  await s.click('[data-testid=thread-card]'); await s.waitForSelector('[data-testid=thread-panel], [data-testid=thread-view]'); await s.waitForTimeout(800)
  expect(await s.locator('[data-testid=agent-reminder]').count() === 0, 'Sam sees no reminder: it is Rosa\'s')
  await r.click('[data-testid=later]'); await r.click('[data-tab=reminders]'); await r.waitForSelector('[data-testid=later-reminder]')
  expect(clean(await r.textContent('[data-testid=later-reminder]')).includes('set by reviewer'), "and in Later, set by reviewer")
  await shots(r, 'agent-reminders-2-rosa-later')

  // 3. Rosa cancels it from the thread
  await r.click('[data-channel=checkout-app]'); await r.click('[data-testid=thread-card]'); await r.waitForSelector('[data-testid=agent-reminder]')
  await r.click('[data-testid=agent-reminder-cancel]')
  await r.waitForSelector('[data-testid=agent-reminder]', { state: 'detached' })
  expect(sql("select count(*) n from events where type='ReminderCancelled'")[0].n === 1, 'Rosa cancels it, and it goes')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'agent-reminders-3-phone'); await r.setViewportSize({ width: 1440, height: 860 })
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
