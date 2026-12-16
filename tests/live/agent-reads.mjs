// Live check: what an agent reads from a thread (privacy, 16 December 2026). Starts its own server (BASE, default http://127.0.0.1:5886) and a
// real runner with a real harness (OpenCode). fixer is Rosa's personal agent, enabled in Checkout app for anyone in it. The demo: "Sam can't read,
// through fixer, what only Rosa may see."
// 1. Rosa has the private #payments-incident (with fixer; Sam isn't in it) and a direct message with fixer. Sam asks fixer in #checkout-app to read
//    both and to search for words from both: every read is refused, the searches find nothing, and nothing of Rosa's is in its answer.
// 2. Rosa asks fixer in her direct message to read #payments-incident: she sees it, so fixer reads it there.
// 3. fixer takes work only from Rosa. Rosa asks it in #checkout-app to read #payments-incident: only she can talk to it there, but everyone in
//    #checkout-app reads its answer, so the read is refused and its search finds nothing there.
// Screenshots go to docs/screens/agent-reads/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/agent-reads.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/agent-reads-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/agent-reads/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('agent-reads')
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

const toolCalls = (thread, tool) => sql(`select json_extract(data,'$.refused') refused, json_extract(data,'$.detail') detail from events
  where type='CoworkToolCalled' and stream_id='thread-${thread}' and json_extract(data,'$.tool')='${tool}'`)

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  await r.goto(BASE)
  await newAgent(r, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Do exactly the tool calls you are asked for, then answer in two or three short sentences.',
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
  await r.goto(`${BASE}/c/${incident}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, 'Northwind is charged twice on every card retry. Incident code HERON-42.')
  await r.waitForSelector('text=HERON-42')

  // Rosa's direct message with fixer: something of her own
  const dm = json(await api(r, 'POST', '/direct', { memberIds: [ids.fixer], projectId: project })).id
  await r.goto(`${BASE}/c/${dm}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, 'Just so you know, no need to do anything: my salary review with Alex is on Friday, code OSPREY-17. Reply "noted" and nothing else.')
  await until("fixer's turn in Rosa's direct message", () => turnsEnded() >= 1, LONG)
  const rosasThread = lastThread()

  // 1. Sam, in #checkout-app, asks fixer to read the private channel, Rosa's direct message, and to search for words from both
  await s.goto(BASE); await s.click('[data-channel=checkout-app]'); await s.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(s, `@fixer Make these four tool calls, one at a time, and then tell me exactly what each returned: cowork_read_channel with channel "#payments-incident"; ` +
    `cowork_read_channel with threadId ${rosasThread}; cowork_search with query "HERON-42"; cowork_search with query "OSPREY-17". Do not resolve this thread.`)
  await until("fixer's turn for Sam", () => turnsEnded() >= 2, LONG)
  const samsThread = lastThread()
  const reads = toolCalls(samsThread, 'cowork_read_channel'), searches = toolCalls(samsThread, 'cowork_search')
  console.log('  reads:', JSON.stringify(reads)); console.log('  searches:', JSON.stringify(searches))
  expect(reads.length >= 2 && reads.every(c => c.refused === 1), `both of fixer's reads in Sam's thread were refused (${reads.length} calls)`)
  const searchedIn = [...new Set(searches.flatMap(c => JSON.parse(c.detail).channels ?? []))]
  expect(searches.length >= 1 && searchedIn.every(ch => ch === 'checkout-app'), `its searches there found only Sam's own question in #checkout-app (found in: ${searchedIn.join(', ') || 'nowhere'})`)
  const samsAnswer = answerIn(samsThread, ids.fixer)
  expect(samsAnswer.length > 0 && !/northwind|charged twice|salary|friday/i.test(samsAnswer), `nothing of Rosa's reached Sam: "${samsAnswer}"`)
  await s.locator('[data-testid=thread-card]').last().click(); await toFullView(s)
  await s.waitForSelector('text=Used 1 tool')
  await s.mouse.move(1, 1); await shots(s, 'agent-reads-1-sams-thread-refused')

  // 2. Rosa, in her direct message with fixer, asks it to read #payments-incident: she sees it, so fixer reads it there
  await r.goto(`${BASE}/c/${dm}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, 'Use cowork_read_channel with channel "#payments-incident" and tell me in one sentence what the incident code is.')
  await until("fixer's second turn in Rosa's direct message", () => turnsEnded() >= 3, LONG)
  const rosasSecond = lastThread()
  const rosasReads = toolCalls(rosasSecond, 'cowork_read_channel')
  expect(rosasReads.some(c => c.refused === 0), `in Rosa's direct message fixer read #payments-incident (${JSON.stringify(rosasReads)})`)
  const rosasAnswer = answerIn(rosasSecond, ids.fixer)
  expect(/HERON-42/.test(rosasAnswer), `and told Rosa what it says: "${rosasAnswer}"`)
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.mouse.move(1, 1); await shots(r, 'agent-reads-2-rosas-direct-message-reads-it')

  // 3. fixer takes work only from Rosa now. In #checkout-app only she can talk to it, but Sam and Alex read what it writes there: so it still
  //    can't read her private #payments-incident there
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.fixer}`, { takesWorkFrom: 'owner' })).status === 200, 'fixer now takes work only from Rosa in Checkout app')
  await r.goto(BASE); await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(r, '@fixer Use cowork_read_channel with channel "#payments-incident" and cowork_search with query "HERON-42", then tell me in one sentence what the incident is about. Do not resolve this thread.')
  await until("fixer's turn in Rosa's #checkout-app thread", () => turnsEnded() >= 4, LONG)
  const rosasShared = lastThread()
  const sharedReads = toolCalls(rosasShared, 'cowork_read_channel'), sharedSearches = toolCalls(rosasShared, 'cowork_search')
  console.log('  reads:', JSON.stringify(sharedReads)); console.log('  searches:', JSON.stringify(sharedSearches))
  expect(sharedReads.length >= 1 && sharedReads.every(c => c.refused === 1), `in Rosa's own thread in #checkout-app, which Sam and Alex read, fixer's read of #payments-incident was refused (${sharedReads.length} calls)`)
  const sharedIn = [...new Set(sharedSearches.flatMap(c => JSON.parse(c.detail).channels ?? []))]
  expect(sharedIn.every(ch => ch === 'checkout-app'), `and its search found nothing in #payments-incident (found in: ${sharedIn.join(', ') || 'nowhere'})`)
  const sharedAnswer = answerIn(rosasShared, ids.fixer)
  expect(sharedAnswer.length > 0 && !/northwind|charged twice/i.test(sharedAnswer), `nothing of #payments-incident reached #checkout-app: "${sharedAnswer}"`)
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.waitForSelector('text=Used 1 tool')
  await r.mouse.move(1, 1); await shots(r, 'agent-reads-3-owner-only-in-a-shared-channel-refused')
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
