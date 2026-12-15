// Live check: direct messages with agents (everyday conversation, slice 7). Starts its own server (BASE, default http://127.0.0.1:5884) and a
// real runner with a real harness (OpenCode). Alex messages reviewer, Alex's own agent: each message is its own thread. Rosa can't message
// reviewer alone. In a group of Alex, Rosa and reviewer, Rosa's mention gets a private line and Alex a request; Alex lets Rosa in.
// Screenshots go to docs/screens/everyday-conversation/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/direct-agents.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/direct-agents-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/everyday-conversation/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('direct-agents')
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
  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
  for (const p of [a, r, s]) { await p.goto(BASE); await p.waitForSelector('[data-channel=general]') }

  // 1. Alex messages reviewer, Alex's own agent: each message is its own thread
  await a.click('[data-testid=new-message]'); await a.waitForSelector('[data-testid=new-message-people] [data-agent=reviewer]')
  await a.click('[data-testid=new-message-people] [data-agent=reviewer]')
  await a.waitForSelector('[data-testid=new-message-works-in]')
  await a.mouse.move(1, 1); await shots(a, 'direct-agents-1-new-message')
  await a.click('[data-testid=new-message-start]')
  await a.waitForSelector('[data-testid=direct-title]:has-text("reviewer")')
  expect(clean(await a.textContent('[data-testid=direct-privacy]')) === 'reviewer works in its agent folder', 'the header says where reviewer works')
  expect((await a.getAttribute('[data-testid=composer]', 'placeholder')) === 'Message reviewer: each message starts a thread', 'the composer says each message starts a thread')
  await post(a, 'In one short sentence: what is two plus two?')
  await until('the first turn', () => turnsEnded() >= 1, LONG)
  await post(a, 'In one short sentence: what colour is the sky on a clear day?')
  await until('the second turn', () => turnsEnded() >= 2, LONG)
  const dm = sql("select id from channels where kind='direct'")[0].id
  expect(sql(`select count(*) n from threads where channel_id=${dm}`)[0].n === 2, 'two messages, two threads, each with its own harness session')
  await a.waitForSelector('[data-testid=thread-card] >> nth=1')
  await a.mouse.move(1, 1); await shots(a, 'direct-agents-2-two-threads')

  // 2. Rosa's New message: reviewer is Alex's, so it's greyed with why
  await r.click('[data-testid=new-message]'); await r.waitForSelector('[data-testid=new-message-people] [data-agent=reviewer]')
  expect(clean(await r.textContent('[data-testid=new-message-people] [data-agent=reviewer] [data-testid=new-message-why]')) === "Alex Morgan's agent: it takes work only from Alex Morgan here. Start a conversation with Alex Morgan and add it there.", "Rosa can't message reviewer alone, and is told why")
  await r.mouse.move(1, 1); await shots(r, 'direct-agents-3-rosa-cant')
  await r.click('[role=dialog] button:has-text("Cancel")'); await r.waitForSelector('[role=dialog]', { state: 'detached' })

  // 3. A group: Alex, Rosa and reviewer. Rosa's mention gets a private line, and Alex a request; Alex lets Rosa in, and Rosa asks again
  await a.click('[data-testid=new-message]'); await a.click('[data-testid=new-message-people] [data-person=rosa]'); await a.click('[data-testid=new-message-people] [data-agent=reviewer]'); await a.click('[data-testid=new-message-start]')
  await a.waitForSelector('[data-testid=direct-title]:has-text("Rosa Delgado")')
  await r.waitForSelector('[data-direct]:has-text("reviewer")')
  await r.click('[data-direct]:has-text("reviewer")')
  await post(r, '@reviewer In one short sentence: what is three plus three?')
  await r.waitForSelector('[data-testid=private-line]')
  expect(clean(await r.textContent('[data-testid=private-line-says]')) === "reviewer didn't take this: in direct messages it only takes work from Alex Morgan.", 'only Rosa sees why: ' + clean(await r.textContent('[data-testid=private-line]')))
  await r.mouse.move(1, 1); await shots(r, 'direct-agents-4-rosa-private-line')
  await a.waitForSelector('[data-testid=activity-badge]')
  await a.click('[data-testid=activity]'); await a.waitForSelector('[data-testid=request][data-reason=direct]')
  expect(clean(await a.textContent('[data-testid=request-fix]')) === 'Let Rosa Delgado give reviewer work here', 'Alex gets a request: Let Rosa Delgado give reviewer work here')
  await a.mouse.move(1, 1); await shots(a, 'direct-agents-5-alex-request')
  await a.click('[data-testid=request-fix]'); await a.waitForSelector('[data-testid=request-done]')
  await r.waitForSelector('[data-testid=private-line-fixed]')
  ok("Alex lets Rosa in; Rosa's line says so")
  await r.click('[data-testid=private-line-close]')
  const before = turnsEnded()
  await post(r, '@reviewer In one short sentence: what is three plus three?')
  await until("reviewer to answer Rosa", () => turnsEnded() > before, LONG)
  ok('reviewer takes work from Rosa in this conversation now')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'direct-agents-6-phone'); await r.setViewportSize({ width: 1440, height: 860 })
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
