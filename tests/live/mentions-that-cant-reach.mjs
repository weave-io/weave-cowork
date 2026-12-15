// Live check: a mention that can't reach the agent (ideas/mentions-that-cant-reach, decided 12 December 2026). Starts its own server (default port
// 5884) and a real runner with a real harness (OpenCode). Alex's reviewer takes work from Alex only; Rosa mentions it. Only Rosa sees why, in a
// private line; Sam sees nothing; Alex gets a request in Mentions, presses its button, and Rosa's line says so; Rosa mentions reviewer again and
// it takes the work. Screenshots go to docs/screens/mentions-that-cant-reach/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/mentions-that-cant-reach.mjs
// On a machine without podman, start a provider with Dex's sign-in form at 127.0.0.1:5556 yourself and set DEX_EXTERNAL=1.
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/mentions-live`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/mentions-that-cant-reach/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('mentions')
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
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.reviewer}`, { takesWorkFrom: 'owner' })).status === 200, "Checkout app with Rosa and Sam; reviewer (Alex's, online on build-01) takes work from Alex only")
  for (const p of [a, r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  // 1. Rosa mentions reviewer: only Rosa is told, in a private line; no thread, no turn
  const turns = () => sql("select count(*) n from events where type='TurnStarted'")[0].n
  await post(r, '@reviewer compare how the cart and the refunds round VAT, and tell me which one is right.')
  await r.waitForSelector('[data-testid=private-line]')
  expect(clean(await r.textContent('[data-testid=private-line-says]')) === "reviewer didn't take this: in Checkout app it only takes work from Alex Morgan."
    && clean(await r.textContent('[data-testid=private-line-asked]')) === 'Alex Morgan has been asked to let others give it work.', 'Rosa sees why, and that Alex has been asked: ' + clean(await r.textContent('[data-testid=private-line]')))
  expect(await r.locator('[data-testid=feed] [data-testid=thread-card]').count() === 0 && turns() === 0 && sql("select count(*) n from events where type='ThreadStarted'")[0].n === 0, 'no thread opened, no turn started')
  await shots(r, '1-rosa-private-line')

  // 2. Sam sees Rosa's post and nothing else
  await s.waitForSelector('[data-testid=feed] :text("compare how the cart")')
  await s.waitForTimeout(1500)
  expect(await s.locator('[data-testid=private-line]').count() === 0 && await s.locator('[data-testid=notice]').count() === 0 && await s.locator('[data-testid=feed] [data-testid=thread-card]').count() === 0, 'Sam sees Rosa\'s post and nothing under it')
  await shots(s, '2-sam-sees-nothing')

  // 3. Alex's request, in Mentions
  await a.waitForSelector('[data-testid=activity-badge]:has-text("1")')
  await a.click('[data-testid=activity]'); await a.waitForSelector('[data-testid=request]')
  expect(clean(await a.textContent('[data-testid=request-fix]')) === 'Let anyone in Checkout app give it work' && clean(await a.textContent('[data-testid=request-why]')) === 'In Checkout app, reviewer only takes work from you.',
    'Alex\'s Mentions counts 1 and shows Rosa\'s request with "Let anyone in Checkout app give it work"')
  await shots(a, '3-alex-request')

  // 4. Alex presses it: the grant changes as in the project's settings
  await a.click('[data-testid=request-fix]')
  await a.waitForSelector('[data-testid=request-done]')
  await until('the grant to widen', () => sql(`select takes_work_from g from project_agents where agent_id=${ids.reviewer}`)[0].g === 'members')
  expect(sql("select count(*) n from events where type='AgentGrantsChanged'")[0].n === 1, 'the button wrote AgentGrantsChanged, as the settings screen does')
  await shots(a, '4-alex-done')
  await a.keyboard.press('Escape')
  await a.waitForSelector('[data-testid=activity-badge]', { state: 'detached' })
  ok('the count goes')

  // 5. Rosa's line says so
  await r.waitForSelector('[data-testid=private-line-fixed]')
  expect(clean(await r.textContent('[data-testid=private-line-fixed]')) === 'Alex Morgan let reviewer take work from anyone in Checkout app.', 'Rosa\'s line turns green and says who let reviewer take work')
  await shots(r, '5-rosa-told')
  await r.setViewportSize({ width: 390, height: 844 }); await shots(r, '6-rosa-phone'); await r.setViewportSize({ width: 1440, height: 860 })

  // 6. Rosa asks again: reviewer takes it, and the real harness runs
  await r.click('[data-testid=private-line-close]')
  await r.waitForSelector('[data-testid=private-line]', { state: 'detached' })
  ok('Rosa closes the line')
  await post(r, '@reviewer in one sentence: what does src/tax.ts do?')
  await until('a turn to start', () => turns() === 1, 60000)
  ok('reviewer takes the work: a thread opens and a turn starts')
  const end = await until('the turn to end', () => sql("select type from events where type in ('TurnEnded','TurnFailed') order by position desc limit 1")[0]?.type, LONG)
  const said = sql("select body from posts where author_id=" + ids.reviewer + " and kind='text' order by id desc limit 1")[0]?.body
  ok(`the harness answered (${end}): ${clean(said ?? sql("select body from posts where kind='notice' order by id desc limit 1")[0]?.body).slice(0, 160)}`)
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
