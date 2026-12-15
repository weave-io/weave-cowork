// Live check: Later and pins (everyday conversation, slice 5). Starts its own server (BASE, default http://127.0.0.1:5884); no agent. Rosa pins
// Sam's checklist and Sam sees it at once; Rosa saves Alex's question and asks to be reminded; a reminder comes due by the clock and shows in
// Rosa's Activity without a reload. Screenshots go to docs/screens/everyday-conversation/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/later.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/later-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/everyday-conversation/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('later')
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
  const ids = Object.fromEntries(sql("select handle, id from members").map(m => [m.handle, m.id]))
  await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds for the web shop', memberIds: [ids.rosa, ids.sam],
    folder: { kind: 'repository', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  for (const p of [a, r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }
  const menu = async (p, text, item) => { const post = p.locator('[data-post]', { hasText: text }).first(); await post.hover(); await post.locator('[data-testid=post-more]').click(); await p.waitForSelector('[data-testid=post-menu]'); if (item) await p.click(item) }

  // 1. Sam posts the checklist; Rosa pins it, and Sam sees the pin at once, and in the channel's pins
  await post(s, "Thursday's release, the checklist: freeze at 14:00, run the refunds migration, watch #checkout-alerts for an hour.")
  await post(a, 'Has anyone tried the new card form on a small phone? The pay button sits under the keyboard.')
  await r.locator('[data-post]', { hasText: 'card form' }).waitFor()
  await menu(r, "Thursday's release", '[data-testid=post-pin]')
  await r.waitForSelector('[data-testid=toast]:has-text("Pinned to #checkout-app")')
  await s.waitForSelector('[data-post] [data-testid=post-pinned]:has-text("pinned by Rosa Delgado")')
  expect(clean(await s.textContent('[data-testid=channel-pins-count]')) === '1', 'Sam sees "pinned by Rosa Delgado", and the header counts one pin')
  await s.click('[data-testid=channel-pins]'); await s.waitForSelector('[data-testid=pin]')
  await s.mouse.move(1, 1); await shots(s, 'later-1-sam-pins'); await s.keyboard.press('Escape')

  // 2. Rosa saves Alex's question for later, and asks to be reminded in an hour
  await menu(r, 'card form', '[data-testid=post-save]')
  await r.waitForSelector('[data-testid=later-count]:has-text("1")')
  await menu(r, 'card form'); await r.hover('[data-testid=post-remind]'); await r.click('[data-remind="In an hour"]')
  await r.waitForSelector('[data-testid=toast]:has-text("remind you in an hour")')
  await r.waitForSelector('[data-testid=later-count]:has-text("2")')
  ok('Rosa saves it and sets a reminder; Later counts both')
  expect(sql("select count(*) n from events where stream_id='person-" + ids.rosa + "' and type in ('MessageSaved','ReminderSet')")[0].n === 2, "both are in Rosa's own stream")
  await r.click('[data-testid=later]'); await r.waitForSelector('[data-testid=later-saved]')
  await r.mouse.move(1, 1); await shots(r, 'later-2-rosa-saved')
  await r.click('[data-tab=reminders]'); await r.waitForSelector('[data-testid=later-reminder]')
  await shots(r, 'later-3-rosa-reminders')
  expect(await s.locator('[data-testid=later-count]').count() === 0, "Sam's Later is empty: Rosa's is Rosa's only")

  // 3. A reminder comes due by the clock: Rosa's Activity counts it without a reload, and Done takes it away
  const question = sql("select id from posts where body like 'Has anyone tried%'")[0].id
  expect((await api(r, 'POST', `/posts/${question}/reminders`, { dueAt: Date.now() + 4000 })).status === 200, 'a second reminder, due in four seconds')
  await r.click('[data-testid=activity]')
  await r.waitForSelector('[data-testid=activity-badge]:has-text("1")', { timeout: 20000 })
  await r.waitForSelector('[data-testid=activity-reminder]', { timeout: 20000 })
  ok('when it comes due, Activity counts it and shows it under Needs you')
  await r.mouse.move(1, 1); await shots(r, 'later-4-rosa-due')
  await r.click('[data-testid=activity-reminder-done]')
  await r.waitForSelector('[data-testid=activity-badge]', { state: 'detached' })
  ok('Done takes it away')
  await r.click('[data-testid=later]'); await r.click('[data-tab=reminders]'); await r.waitForSelector('[data-testid=later-reminder]')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'later-5-phone'); await r.setViewportSize({ width: 1440, height: 860 })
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
