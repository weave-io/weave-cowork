// Live check: memory, slice 4b (the knobs and cowork_recall). Starts its own server (BASE, default http://127.0.0.1:5885) and a real runner with
// a real harness (OpenCode). fixer is Rosa's personal agent, enabled in Checkout app and Payments API; Rosa leads Payments API.
// 1. Rosa sets Payments API's agents' memories to "As suggestions" in Settings › Memory; Sam's thread there leaves fixer's lesson waiting for
//    her (Sam doesn't see it), and she keeps it on the memory page.
// 2. Alex, an admin, sets the budget to 1,000 tokens in Settings › Memory; Checkout app has twelve long told memories, so fixer starts with
//    some, the rest listed by title, and reads one of those with cowork_recall.
// 3. Alex pauses memory: a new thread starts with nothing and fixer's save is refused; the memory page says so.
// Screenshots go to docs/screens/memory-knobs/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/memory-knobs.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5885'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/memory-knobs-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/memory-knobs/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('memory-knobs')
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
async function inChannel(p, name) { await p.goto(BASE); await p.click(`[data-channel=${name}]`); await p.waitForSelector(`[data-testid=channel-title]:has-text("${name}")`) }
const remember = (text, how) => `Use your cowork_remember tool to remember exactly this lesson (kind learned, how: "${how}"): "${text}" Then reply in one short sentence.`

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  await r.goto(BASE)
  await newAgent(r, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are fixer, at Lumen Labs. Answer in one or two short sentences.',
    connect: async command => {
      const parts = command.split(' ')
      runner = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', 'rosas-laptop'], { env: ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
      runner.stdout.on('data', d => process.stdout.write('  [runner] ' + d)); runner.stderr.on('data', d => process.stdout.write('  [runner!] ' + d))
    },
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  const projects = {}
  for (const [name, channel] of [['Checkout app', 'checkout-app'], ['Payments API', 'payments']]) {
    projects[channel] = json(await api(a, 'POST', '/projects', { name, about: name, memberIds: [ids.rosa, ids.sam], channels: [{ name: channel, kind: 'text' }] })).id
    expect((await api(a, 'PUT', `/projects/${projects[channel]}/agents/${ids.fixer}`, { takesWorkFrom: 'members' })).status === 200, `${name} (#${channel}) with Rosa and Sam; fixer takes work from anyone in it`)
  }
  expect((await api(a, 'PUT', `/projects/${projects.payments}/members/${ids.rosa}`, { role: 'lead' })).status === 200, 'Rosa leads Payments API')

  // 1. Payments API: as suggestions
  await r.goto(`${BASE}/settings/memory`); await r.waitForSelector('[data-testid=memory-knobs-project]')
  await r.selectOption('[data-testid=memory-knobs-project-pick]', String(projects.payments))
  await r.waitForSelector('[data-testid=memory-knobs-project][data-can-change=true]')
  await r.click('[data-testid=memory-knobs-project] [data-knob=saves] [data-v=suggest]')
  await until('the setting', () => sql(`select saves from memory_project_settings where project_id=${projects.payments}`)[0]?.saves === 'suggest')
  expect(true, "Rosa set Payments API's agents' memories to As suggestions in Settings › Memory")
  expect(await r.locator('[data-testid=memory-knobs-server][data-can-change=false]').count() === 1, "she sees the server's knobs, but can't change them")
  await r.mouse.move(1, 1); await shots(r, 'memory-knobs-1-settings-a-lead')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'memory-knobs-2-settings-phone'); await r.setViewportSize({ width: 1440, height: 860 })
  await inChannel(s, 'payments')
  await post(s, '@fixer the tax sandbox lost our fixtures overnight. ' +
    remember("The tax API sandbox resets every night at 02:00 UTC: don't rely on fixtures across days.", 'fixtures made on 14 Dec were gone on 15 Dec'))
  await until("fixer's turn in Payments API", () => turnsEnded() >= 1, LONG)
  const waiting = sql(`select id, state from memories where layer='project' and owner_id=${projects.payments}`)
  expect(waiting.length === 1 && waiting[0].state === 'suggested', 'fixer\'s lesson waits for a lead, as a suggestion')
  expect(json(await api(s, 'GET', `/memory/project/${projects.payments}`)).waiting.length === 0, "Sam, a contributor, doesn't see it waiting")
  await r.goto(`${BASE}/memory?tab=project-${projects.payments}`); await r.waitForSelector(`[data-testid=memory-suggestion][data-memory="${waiting[0].id}"]`)
  expect(clean(await r.textContent('[data-testid=memory-waiting] h4')).startsWith('Waiting for a lead'), "Rosa sees it on Payments API's memory page, waiting for a lead")
  await r.mouse.move(1, 1); await shots(r, 'memory-knobs-3-waiting-for-a-lead')
  await r.click(`[data-testid=memory-suggestion][data-memory="${waiting[0].id}"] [data-testid=memory-keep]`)
  await r.waitForSelector(`[data-testid=memory-row][data-memory="${waiting[0].id}"]`)
  expect(sql(`select state from memories where id='${waiting[0].id}'`)[0].state === 'kept', 'she keeps it')

  // 2. the budget, and cowork_recall
  for (let n = 1; n <= 12; n++)
    await api(r, 'POST', '/memory', { layer: 'project', ownerId: projects['checkout-app'], text: `Lesson ${n}: ` + `refund step ${n} checks the ledger before it posts. `.repeat(7).trim() })
  await a.goto(`${BASE}/settings/memory`); await a.waitForSelector('[data-testid=memory-knobs-server][data-can-change=true]')
  await a.click('[data-testid=memory-knobs-server] [data-knob=budget] [data-v="1000"]')
  await until('the budget', () => sql('select budget from memory_server_settings')[0]?.budget === 1000)
  expect(true, 'Alex set the budget to 1,000 tokens')
  await a.mouse.move(1, 1); await shots(a, 'memory-knobs-4-settings-an-admin')
  const last = sql(`select id from memories where text like 'Lesson 12:%'`)[0].id
  await inChannel(s, 'checkout-app')
  await post(s, `@fixer use your cowork_recall tool to read memory ${last}, then tell me in one sentence which refund step it is about.`)
  await until("fixer's turn in Checkout app", () => turnsEnded() >= 2, LONG)
  const thread = lastThread()
  const loaded = JSON.parse(sql(`select ids from memory_loads where thread_id=${thread}`)[0].ids)
  expect(loaded.length < 12 && !loaded.includes(last), `fixer started with ${loaded.length} of Checkout app's 12, within 1,000 tokens; Lesson 12 was listed by title`)
  const said = answerIn(thread, ids.fixer)
  expect(/12/.test(said), `and read it with cowork_recall: "${said}"`)

  // 3. paused
  await a.click('[data-testid=memory-knobs-server] [data-knob=mode] [data-v=paused]')
  await until('paused', () => sql('select mode from memory_server_settings')[0]?.mode === 'paused')
  await post(s, '@fixer ' + remember('Refund webhooks retry three times, an hour apart.', 'the payment provider docs say so'))
  await until("fixer's turn while paused", () => turnsEnded() >= 3, LONG)
  const pausedThread = lastThread()
  expect(sql(`select count(*) n from memory_loads where thread_id=${pausedThread}`)[0].n === 0, 'paused: a new harness session starts with nothing')
  expect(sql("select count(*) n from memories where text like 'Refund webhooks%'")[0].n === 0, "and fixer's save is refused")
  await r.goto(`${BASE}/memory?tab=project-${projects['checkout-app']}`); await r.waitForSelector('[data-testid=memory-mode]')
  await r.mouse.move(1, 1); await shots(r, 'memory-knobs-5-paused')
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
