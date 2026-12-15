// Live check: reactions (everyday conversation, slice 1). Starts its own server (BASE, default http://127.0.0.1:5884) and a real runner with a
// real harness (OpenCode). Rosa reacts to Sam's post and Sam sees it live; Sam adds the same; Rosa mentions reviewer and it reacts 👀 because it
// took the work, then answers; Rosa takes her reaction away. Screenshots go to docs/screens/everyday-conversation/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/reactions.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5884'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/reactions-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/everyday-conversation/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('reactions')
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

  // 1. Sam posts the checklist; Rosa reacts 🎉 from the post's tools, and Sam sees it without a reload
  await post(s, "Thursday's release, the checklist: freeze at 14:00, run the refunds migration, watch #checkout-alerts for an hour.")
  const checklist = r.locator('[data-post]', { hasText: "Thursday's release" })
  await checklist.waitFor()
  await checklist.hover(); await checklist.locator('[data-testid=post-react]').click()
  await r.click('[data-testid=reaction-picker] [data-emoji="🎉"]')
  await r.waitForSelector('[data-post] [data-reaction="🎉"][data-mine]')
  await r.waitForSelector('[data-testid=reaction-picker]', { state: 'detached' })
  ok('the picker closes once Rosa picks')
  const samSees = s.locator('[data-post]', { hasText: "Thursday's release" }).locator('[data-reaction="🎉"]')
  await samSees.waitFor({ timeout: 10000 })
  expect(clean(await samSees.textContent()) === '🎉1' && await samSees.getAttribute('title') === 'Rosa Delgado', "Rosa's 🎉 shows on Sam's screen live, with Rosa's name")
  expect(sql("select count(*) n from events where type='ReactionAdded'")[0].n === 1, 'one ReactionAdded, in the channel stream')

  // 2. Sam adds the same: one chip, two, tinted for Sam
  await samSees.click()
  await s.waitForSelector('[data-post] [data-reaction="🎉"][data-mine]')
  await r.waitForSelector('[data-post] [data-reaction="🎉"]:has-text("2")')
  ok('Sam clicks the chip: 🎉 2 for both, tinted for Sam')
  await r.mouse.move(1, 1)
  await shots(r, 'reactions-1-rosa')

  // 3. Rosa mentions reviewer: it reacts 👀 (it took the work) and the real harness answers
  await post(r, '@reviewer in one sentence: what does src/tax.ts do?')
  const asked = s.locator('[data-post]', { hasText: 'what does src/tax.ts do' })
  await asked.locator('[data-reaction="👀"] [data-testid=reaction-agent]').waitFor({ timeout: 15000 })
  expect(await asked.locator('[data-reaction="👀"]').getAttribute('title') === 'reviewer', "Sam sees reviewer's 👀 on Rosa's post, with reviewer's avatar instead of a count")
  const added = sql(`select stream_id, actor_id, on_behalf_of from events where type='ReactionAdded' and actor_id=${ids.reviewer}`)
  expect(added.length === 1 && added[0].stream_id.startsWith('channel-') && added[0].on_behalf_of === ids.rosa, "reviewer's ReactionAdded is in the post's channel stream, on Rosa's behalf")
  const end = await until('the turn to end', () => sql("select type from events where type in ('TurnEnded','TurnFailed') order by position desc limit 1")[0]?.type, LONG)
  const said = sql(`select body from posts where author_id=${ids.reviewer} and kind='text' order by id desc limit 1`)[0]?.body
  ok(`the harness answered (${end}): ${clean(said).slice(0, 140)}`)
  await s.mouse.move(1, 1)
  await shots(s, 'reactions-2-sam-agent-took-it')

  // 4. Rosa takes her 🎉 away
  await r.locator('[data-post]', { hasText: "Thursday's release" }).locator('[data-reaction="🎉"]').click()
  await s.waitForSelector('[data-post] [data-reaction="🎉"]:has-text("1")')
  expect(sql("select count(*) n from events where type='ReactionRemoved'")[0].n === 1, "Rosa's 🎉 goes, for Sam too (ReactionRemoved)")

  // 5. the picker, and a phone
  const target = r.locator('[data-post]', { hasText: "Thursday's release" })
  await target.hover(); await target.locator('[data-testid=post-react]').click()
  await r.waitForSelector('[data-testid=reaction-picker]')
  await shots(r, 'reactions-3-picker')
  await r.keyboard.press('Escape')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'reactions-4-phone'); await r.setViewportSize({ width: 1440, height: 860 })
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
