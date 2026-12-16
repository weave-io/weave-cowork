// Live check: memory, slice 4 (Lumen Labs' memory and promotion). Starts its own server (BASE, default http://127.0.0.1:5886) and a real runner
// with a real harness (OpenCode). fixer is Rosa's personal agent, enabled in Checkout app, Payments API and Tax service for anyone in them.
// The demo: "Alex makes a lesson learned in two projects Lumen Labs' memory, and every project starts with it."
// 1. fixer learns the same CI lesson in Checkout app (Sam's thread) and in Payments API (Sam's thread), in other words each time.
// 2. The automation suggests it for Lumen Labs: only admins see it waiting; Alex sees where it came from and makes it Lumen Labs', which
//    replaces both project memories.
// 3. Rosa gives fixer work in Tax service, a third project: it starts with the lesson and can say it.
// 4. Rosa moves one of her own memories to Lumen Labs: "an admin agrees", so it waits for Alex, its text kept out of the events.
// Screenshots go to docs/screens/memory-lumen-labs/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/memory-lumen-labs.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/memory-lumen-labs-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/memory-lumen-labs/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('memory-lumen-labs')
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
  for (const [name, channel, members] of [['Checkout app', 'checkout-app', [ids.rosa, ids.sam]], ['Payments API', 'payments', [ids.rosa, ids.sam]], ['Tax service', 'tax', [ids.rosa]]]) {
    projects[channel] = json(await api(a, 'POST', '/projects', { name, about: name, memberIds: members, channels: [{ name: channel, kind: 'text' }] })).id
    expect((await api(a, 'PUT', `/projects/${projects[channel]}/agents/${ids.fixer}`, { takesWorkFrom: 'members' })).status === 200, `${name} (#${channel}); fixer, Rosa's, takes work from anyone in it`)
  }

  // 1. the same lesson, learned in two projects
  await inChannel(s, 'checkout-app')
  await post(s, '@fixer CI on the refunds PR was red, then went green when the cancelled shard was rerun. ' +
    remember('CI cancels a shard at its time limit: rerun the failed jobs before looking for a bug in the code.', '#188 went green when rerun'))
  await until("fixer's turn in Checkout app", () => turnsEnded() >= 1, LONG)
  await inChannel(s, 'payments')
  await post(s, '@fixer the payouts PR was red until its cancelled CI shard was rerun. ' +
    remember("A CI shard cancelled at the time limit isn't a failure: rerun the failed jobs before looking for a bug.", '#77 went green when rerun'))
  await until("fixer's turn in Payments API", () => turnsEnded() >= 2, LONG)
  const saved = sql("select stream_id, json_extract(data,'$.memoryId') id from events where type='MemorySaved' order by position")
  expect(saved.length === 2 && saved[0].stream_id === `memory-project-${projects['checkout-app']}` && saved[1].stream_id === `memory-project-${projects.payments}`,
    `fixer remembered it in Checkout app and in Payments API: ${JSON.stringify(saved.map(e => e.stream_id))}`)

  // 2. suggested for Lumen Labs; only admins see it; Alex makes it Lumen Labs'
  await until('the suggestion for Lumen Labs', () => sql("select count(*) n from events where type='MemorySuggested' and stream_id='memory-server'")[0].n === 1)
  const suggestion = sql("select id, text, takes_place_of from memories where layer='server' and state='suggested'")[0]
  expect(JSON.parse(suggestion.takes_place_of).length === 2, `the automation suggested it for Lumen Labs, taking the place of both: "${suggestion.text}"`)
  expect(json(await api(r, 'GET', '/memory/server/0')).waiting.length === 0, "Rosa, who isn't an admin, doesn't see it waiting")
  await a.goto(`${BASE}/memory?tab=server`); await a.waitForSelector(`[data-testid=memory-suggestion][data-memory="${suggestion.id}"]`)
  const from = await a.locator(`[data-testid=memory-suggestion][data-memory="${suggestion.id}"] [data-testid=memory-suggestion-from]`).allTextContents()
  expect(from.length === 2 && from.some(f => f.includes('Checkout app')) && from.some(f => f.includes('Payments API')), `Alex sees where it was learned: ${from.join(' and ')}`)
  await a.mouse.move(1, 1); await shots(a, 'memory-lumen-labs-1-learned-in-two-projects')
  await a.setViewportSize({ width: 390, height: 844 }); await a.mouse.move(1, 1); await shots(a, 'memory-lumen-labs-2-phone'); await a.setViewportSize({ width: 1440, height: 860 })
  await a.click(`[data-testid=memory-suggestion][data-memory="${suggestion.id}"] [data-testid=memory-keep]`)
  await a.waitForSelector(`[data-testid=memory-row][data-memory="${suggestion.id}"]`)
  expect(sql(`select count(*) n from memories where id in ('${saved[0].id}','${saved[1].id}') and state='replaced'`)[0].n === 2, "Make it Lumen Labs' replaced both project memories")
  await a.mouse.move(1, 1); await shots(a, 'memory-lumen-labs-3-kept')

  // 3. a third project starts with it
  await inChannel(r, 'tax')
  await post(r, "@fixer what should you do when a CI shard is cancelled at its time limit? Answer in one sentence only from what you started with; don't use any tools.")
  await until("fixer's turn in Tax service", () => turnsEnded() >= 3, LONG)
  const taxThread = lastThread()
  const loaded = sql(`select ids from memory_loads where thread_id=${taxThread}`)
  expect(loaded.some(l => JSON.parse(l.ids).includes(suggestion.id)), "fixer's harness session in Tax service started with Lumen Labs' memory")
  const said = answerIn(taxThread, ids.fixer)
  expect(/rerun|re-run/i.test(said), `and it says so: "${said}"`)
  await r.goto(`${BASE}/memory?tab=server`); await r.waitForSelector(`[data-testid=memory-row][data-memory="${suggestion.id}"]`)
  expect(await r.locator('[data-testid=memory-suggestion]').count() === 0 && await r.locator('[data-testid=memory-add]').count() === 0, "Rosa sees Lumen Labs' memory, without anything waiting and without Add")
  await r.mouse.move(1, 1); await shots(r, 'memory-lumen-labs-4-everyone-sees-it')

  // 4. Rosa suggests one of her own for Lumen Labs
  await r.goto(`${BASE}/memory?tab=yours`); await r.waitForSelector('[data-testid=memory-your-switches]')
  expect((await api(r, 'POST', '/memory', { layer: 'person', ownerId: ids.rosa, text: 'Write dates as 16 Dec 2026, never 12/16.' })).status === 200, 'Rosa tells her own memory: dates as 16 Dec 2026')
  await r.reload(); await r.waitForSelector('[data-testid=memory-row] [data-testid=memory-move]')
  await r.click('[data-testid=memory-row] [data-testid=memory-move]'); await r.waitForSelector('[data-testid=memory-move-to][data-layer=server]')
  const offered = clean(await r.textContent('[data-testid=memory-move-to][data-layer=server]'))
  expect(offered === 'Lumen Labs · an admin agrees', `Move to… offers "${offered}"`)
  await shots(r, 'memory-lumen-labs-5-move-to-lumen-labs')
  await r.click('[data-testid=memory-move-to][data-layer=server]')
  await until("Rosa's suggestion", () => sql("select count(*) n from memories where layer='server' and state='suggested'")[0].n === 1)
  expect(sql("select count(*) n from events where data like '%12/16%'")[0].n === 0, 'it waits for an admin, its text still out of the events')
  await a.goto(`${BASE}/memory?tab=server`); await a.waitForSelector('[data-testid=memory-suggestion]')
  await a.mouse.move(1, 1); await shots(a, 'memory-lumen-labs-6-waiting-for-an-admin')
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
