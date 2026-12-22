// Live check: a reply reopens a done thread with an event (thread archive, slice 2). Starts its own server (BASE, default
// http://127.0.0.1:5885) and a real runner with a real harness (OpenCode). Rosa asks fixer, Alex's personal agent, for one word and to resolve
// the thread; it does, and the outcome card says done. Sam replies in the thread: its stream has ThreadReopened, by Sam, caused by the reply
// fixer's task took, and the outcome card Rosa has open says reopened, live. fixer answers Sam.
// Screenshots go to docs/screens/thread-archive/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/thread-reopen.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5885'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/thread-reopen-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/thread-archive/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('thread-reopen')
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
  // Alex brings fixer, on a real runner with a real harness
  await newAgent(a, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: "You are fixer, on the Lumen Labs checkout app. Answer in one short sentence. Use CoWork's tools (cowork_resolve_thread) when asked to.",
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
  const CH = sql("select id from channels where name='checkout-app'")[0].id
  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
  const said = (thread) => sql(`select body from posts where thread_id=${thread} and author_id=${ids.fixer} and kind='text' and deleted=0 order by id`).map(p => p.body).join(' ')
  const stream = (thread) => sql(`select position, type, actor_id, causation, data from events where stream_id='thread-${thread}' order by position`)

  // 1. Rosa asks fixer for one word and to resolve the thread; it does, and the outcome card says done
  await post(r, '@fixer Reply with exactly one word, in capitals: ROUNDED. Then call cowork_resolve_thread with the title "Tax rounds per order" and a one-line summary.')
  await until('the thread to be resolved', () => sql("select count(*) n from events where type='ThreadResolved'")[0].n >= 1, LONG)
  await until('the first turn to end', () => turnsEnded() >= 1, LONG)
  const t = sql("select root_id from threads order by root_id limit 1")[0].root_id
  for (const p of [r, s]) { await p.goto(`${BASE}/c/${CH}/threads/${t}`); await p.waitForSelector('[data-testid=thread-view] [data-testid=outcome-card]') }
  expect(await r.getAttribute('[data-testid=thread-view] [data-testid=outcome-card]', 'data-state') === 'done', `fixer answered (${clean(said(t)).slice(0, 60)}) and resolved the thread: the outcome card says done`)
  await r.mouse.move(1, 1); await shots(r, 'reopen-1-done')

  // 2. Sam mentions fixer in the done thread: fixer's task takes it, and the thread's stream says it reopened, by Sam, because of that reply
  const beforeReply = turnsEnded()
  await s.fill('[data-testid=thread-view] [data-testid=composer]', '@fixer It still rounds the tax per line on refunds. Reply with exactly one word, in capitals: AGAIN. Do not resolve the thread.')
  await s.keyboard.press('Enter')
  await until('the thread to reopen', () => stream(t).some(e => e.type === 'ThreadReopened'), 20000)
  const reply = sql(`select id from posts where thread_id=${t} and author_id=${ids.sam} order by id desc limit 1`)[0].id
  const took = sql(`select position from events where type='TaskTookReply' and json_extract(data,'$.postId')=${reply}`)[0]
  const reopened = stream(t).filter(e => e.type === 'ThreadReopened')
  expect(reopened.length === 1 && reopened[0].actor_id === ids.sam && reopened[0].causation === took?.position && reopened[0].data === `{"threadId":${t}}`,
    `thread-${t} has ThreadReopened at ${reopened[0]?.position}, by Sam, caused by TaskTookReply ${took?.position} (fixer's task took Sam's reply ${reply}), shape ${reopened[0]?.data}`)
  expect(sql(`select resolved_post from threads where root_id=${t}`)[0].resolved_post === null && sql(`select state from tasks where thread_id=${t}`)[0].state !== 'done',
    "the thread isn't done any more, and fixer's task is open again")
  await until("the outcome card Rosa has open to say reopened, live", async () => (await r.getAttribute('[data-testid=thread-view] [data-testid=outcome-card]', 'data-state')) === 'reopened', 15000)
  ok('the outcome card Rosa has open says reopened, without a reload')
  await r.mouse.move(1, 1); await shots(r, 'reopen-2-reopened')
  console.log('  thread-' + t + ': ' + stream(t).map(e => e.type).join(', '))

  // 3. fixer answers Sam
  await until("fixer's answer to Sam", () => turnsEnded() > beforeReply, LONG)
  await until('fixer to answer AGAIN', () => /AGAIN/.test(said(t)), 30000)
  ok(`fixer answered Sam: ${clean(said(t)).slice(-60)}`)
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'reopen-3-phone'); await r.setViewportSize({ width: 1440, height: 860 })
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
