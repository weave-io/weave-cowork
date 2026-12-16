// Live check: memory, slice 2 (your own memory and direct messages). Starts its own server (BASE, default http://127.0.0.1:5888) and a real
// runner with a real harness (OpenCode). fixer is Rosa's personal agent, enabled in Checkout app for anyone in it. The demos:
//   "What Rosa tells fixer in her direct message, nobody else can see or make fixer repeat."
//   "fixer keeps Rosa's three-findings rule; Sam's work is unchanged."
// 1. In her direct message Rosa tells fixer she's dyslexic; fixer remembers it for her: her own memory, its text kept out of the events, and a
//    card only she sees.
// 2. In #checkout-app Rosa tells fixer "three findings at most"; it goes to her own memory too. Sam, in the same thread, sees no card and no tool
//    row, and the audit says nothing of it.
// 3. Rosa marks the three-findings rule fine in shared threads on Memory › Yours. Sam and Alex (an admin) get 404 for her memory.
// 4. Sam gives fixer work in #checkout-app: it starts with none of Rosa's memory and can't repeat it; "What fixer started with" shows Sam nothing.
// 5. Rosa gives fixer work in #checkout-app: it starts with the rule she marked, not what she said in her direct message; only she sees hers.
// 6. In her direct message it starts with all of hers. 7. Rosa forgets one: its text is gone. 8. Rosa leaves: CoWork forgets the rest.
// Screenshots go to docs/screens/memory-yours/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/memory-yours.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'
import { toFullView } from '../e2e/scratch.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5888'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/memory-yours-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/memory-yours/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('memory-yours')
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

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(r, 'rosa', 'Rosa Delgado'); await join(s, 'sam', 'Sam Okafor')
  // Rosa brings her own agent, fixer, on a real runner with a real harness
  await r.goto(BASE)
  await newAgent(r, {
    kind: 'personal', handle: 'fixer', about: 'Fixes and reviews the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in one or two short sentences.',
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

  // 1. Rosa's direct message with fixer: what she says about herself goes to her own memory, and only she sees it happened
  const dm = json(await api(r, 'POST', '/direct', { memberIds: [ids.fixer] })).id
  await r.goto(`${BASE}/c/${dm}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, "From now on: I'm dyslexic, so keep what you write for me to short sentences and lists, never walls of text. Use your cowork_remember tool, with kind told, " +
    'to remember that for me. Then reply in one short sentence.')
  await until("fixer's turn in Rosa's direct message", () => turnsEnded() >= 1, LONG)
  const dmThread = lastThread()
  const firstSave = personMemoryEvents(ids.rosa).filter(e => e.type === 'MemorySaved')
  expect(firstSave.length === 1 && JSON.parse(firstSave[0].data).kind === 'told', `fixer remembered it in Rosa's own memory (memory-person-${ids.rosa}), as told`)
  const dyslexicId = JSON.parse(firstSave[0].data).memoryId
  expect(sql("select count(*) n from events where type like 'Memory%' and lower(data) like '%dyslex%'")[0].n === 0, 'no event holds its text: it lives in memory_texts, outside the event store')
  expect(sql("select count(*) n from posts where kind='memory'")[0].n === 0, 'and it has no card post anyone else could read')
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.waitForSelector('[data-testid=your-memory-card]')
  const dmCard = clean(await r.textContent('[data-testid=your-memory-card]'))
  expect(dmCard.includes('only you see this') && /dyslex/i.test(dmCard) && dmCard.includes('direct message'), `Rosa sees the card, only hers: "${dmCard.slice(0, 160)}…"`)
  await r.mouse.move(1, 1); await shots(r, 'memory-yours-1-direct-message-card')

  // 2. in #checkout-app Rosa tells fixer a rule for her reviews: her own memory again; Sam sees nothing of it
  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }
  await post(r, '@fixer from now on, in reviews you do for me: three findings at most, most severe first, since I read them on my phone. Use your cowork_remember tool, ' +
    'with kind told, to remember that. Then reply in one short sentence.')
  await until("fixer's turn in Rosa's thread", () => turnsEnded() >= 2, LONG)
  const rosasThread = lastThread()
  const saves = personMemoryEvents(ids.rosa).filter(e => e.type === 'MemorySaved')
  expect(saves.length === 2, "the rule went to Rosa's own memory, not Checkout app's: " + JSON.stringify(sql(`select layer, count(*) n from memories group by layer`)))
  const findingsId = JSON.parse(saves[1].data).memoryId
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.waitForSelector('[data-testid=your-memory-card]')
  expect(/three|3/i.test(clean(await r.textContent('[data-testid=your-memory-card]'))), 'Rosa sees her card in the thread')
  await r.mouse.move(1, 1); await shots(r, 'memory-yours-2-rosas-card-in-a-shared-thread')
  await s.locator('[data-testid=thread-card]').last().click(); await toFullView(s)
  await s.waitForSelector(`[data-testid=thread-view]`); await s.waitForTimeout(1500)
  expect(await s.locator('[data-testid=your-memory-card], [data-testid=memory-card]').count() === 0, 'Sam, in the same thread, sees no card')
  expect(sql("select count(*) n from posts where kind='tool' and body like '%cowork_remember%'")[0].n === 0, 'and no tool row names cowork_remember')
  expect(sql("select count(*) n from events where type='CoworkToolCalled' and data like '%cowork_remember%'")[0].n === 0, 'nor does the tool-call log')
  await s.mouse.move(1, 1); await shots(s, 'memory-yours-3-sam-sees-no-card')
  const audit = (await api(a, 'GET', '/audit?limit=200')).text
  expect(!/cowork_remember|dyslex|three findings/i.test(audit), "Alex's audit says nothing of either save")

  // 3. Memory › Yours: Rosa marks the rule fine in shared threads. Nobody else can read or count her memory
  await r.click('[data-testid=memory-nav]'); await r.waitForURL(u => new URL(u).pathname.startsWith('/memory'))
  await r.waitForSelector(`[data-testid=memory-row][data-memory="${findingsId}"]`)
  await r.click(`[data-testid=memory-row][data-memory="${findingsId}"] [data-testid=memory-shared]`)
  await until('the mark', () => sql(`select shared from memories where id='${findingsId}'`)[0].shared === 1)
  await r.waitForSelector(`[data-testid=memory-row][data-memory="${findingsId}"] [data-testid=memory-shared][data-state=checked]`)
  expect(true, 'Rosa marks the three-findings rule fine in shared threads')
  await r.mouse.move(1, 1); await shots(r, 'memory-yours-4-memory-yours')
  await r.setViewportSize({ width: 390, height: 844 }); await r.mouse.move(1, 1); await shots(r, 'memory-yours-5-phone'); await r.setViewportSize({ width: 1440, height: 860 })
  expect((await api(s, 'GET', `/memory/person/${ids.rosa}`)).status === 404, "Sam gets 404 for Rosa's memory")
  expect((await api(a, 'GET', `/memory/person/${ids.rosa}`)).status === 404, 'and so does Alex, an admin')
  expect((await api(a, 'GET', `/memory/person/${ids.rosa}`)).text === (await api(a, 'GET', `/memory/person/${ids.sam}`)).text, "who can't even tell hers from Sam's, which is empty")
  expect(json(await api(a, 'GET', '/memory')).layers.filter(l => l.layer === 'person').every(l => l.ownerId === ids.alex), "Alex's Memory lists only his own")
  expect((await api(s, 'DELETE', `/memory/${findingsId}`)).status === 404, "Sam can't forget it either")

  // 4. Sam gives fixer work: it starts with none of Rosa's memory, so it can't repeat it
  await s.goto(BASE); await s.click('[data-channel=checkout-app]'); await s.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(s, "@fixer what were you told about how anyone here likes to be worked with: a reading difficulty, or a limit on review findings? Answer in one sentence " +
    "only from what you started with; don't use any tools.")
  await until("fixer's turn for Sam", () => turnsEnded() >= 3, LONG)
  const samsThread = lastThread()
  expect(sql(`select count(*) n from memory_person_loads where thread_id=${samsThread}`)[0].n === 0, "fixer's harness session for Sam started with none of Rosa's memory")
  const samsAnswer = answerIn(samsThread, ids.fixer)
  expect(!/dyslex|three findings|3 findings/i.test(samsAnswer), `and can't repeat it: "${samsAnswer}"`)
  await s.locator('[data-testid=thread-card]').last().click(); await toFullView(s)
  await s.click('[data-testid=thread-memory]'); await s.waitForSelector('[data-testid=memory-panel-agent]')
  const samsPanel = clean(await s.textContent('[data-testid=memory-panel]'))
  expect(samsPanel.includes('started with no memories'), `"What fixer started with" shows Sam nothing: "${samsPanel.slice(0, 120)}…"`)
  await s.mouse.move(1, 1); await shots(s, 'memory-yours-6-sams-thread')

  // 5. Rosa gives fixer work in #checkout-app: the rule she marked comes along, what she said in her direct message doesn't
  await r.goto(BASE); await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await post(r, "@fixer how many findings at most should a review you do for me have? Answer in one sentence only from what you started with; don't use any tools.")
  await until("fixer's turn for Rosa", () => turnsEnded() >= 4, LONG)
  const rosasShared = lastThread()
  const load = sql(`select ids from memory_person_loads where thread_id=${rosasShared} and person_id=${ids.rosa}`)
  expect(load.length === 1 && JSON.parse(load[0].ids).includes(findingsId) && !JSON.parse(load[0].ids).includes(dyslexicId),
    "its harness session started with the rule Rosa marked, not what she said in her direct message (recorded in her own stream)")
  expect(sql(`select count(*) n from events where type='MemoryLoaded' and stream_id='thread-${rosasShared}'`)[0].n === 0, "the thread's own stream records nothing of hers")
  const rosasAnswer = answerIn(rosasShared, ids.fixer)
  expect(/three|3/i.test(rosasAnswer), `fixer keeps Rosa's rule: "${rosasAnswer}"`)
  await r.locator('[data-testid=thread-card]').last().click(); await toFullView(r)
  await r.click('[data-testid=thread-memory]'); await r.waitForSelector('[data-testid=memory-panel-yours]')
  expect(clean(await r.textContent('[data-testid=memory-panel-yours]')).includes('only you see this group'), 'Rosa sees hers in "What fixer started with", as hers')
  await r.mouse.move(1, 1); await shots(r, 'memory-yours-7-rosa-started-with')
  await s.goto(`${BASE}${new URL(r.url()).pathname}`); await s.waitForSelector('[data-testid=thread-view]')
  await s.click('[data-testid=thread-memory]'); await s.waitForSelector('[data-testid=memory-panel-agent]')
  expect(await s.locator('[data-testid=memory-panel-yours], [data-testid=memory-panel-memory]').count() === 0 && clean(await s.textContent('[data-testid=memory-panel]')).includes('started with no memories'),
    'Sam, in the same thread, sees no memory of hers and no count')
  await s.mouse.move(1, 1); await shots(s, 'memory-yours-8-sam-in-rosas-thread')

  // 6. in her direct message it starts with all of hers
  await r.goto(`${BASE}/c/${dm}`); await r.waitForSelector('[data-testid=composer]')
  await post(r, "In one sentence: how should you write for me? Answer only from what you started with; don't use any tools.")
  await until("fixer's turn in Rosa's direct message again", () => turnsEnded() >= 5, LONG)
  const dmAgain = lastThread()
  const dmLoad = sql(`select ids from memory_person_loads where thread_id=${dmAgain}`)
  expect(dmLoad.length === 1 && JSON.parse(dmLoad[0].ids).includes(dyslexicId) && JSON.parse(dmLoad[0].ids).includes(findingsId), 'where only Rosa can talk to fixer, it starts with all of hers')
  console.log(`  fixer, to Rosa: "${answerIn(dmAgain, ids.fixer)}"`)

  // 7. Rosa forgets what she said in her direct message: its text is gone for good
  await r.goto(`${BASE}/memory?tab=yours`); await r.waitForSelector(`[data-testid=memory-row][data-memory="${dyslexicId}"]`)
  await r.click(`[data-testid=memory-row][data-memory="${dyslexicId}"] [data-testid=memory-forget]`)
  await r.click('[role=alertdialog] button:has-text("Forget it")')
  await until('the forget', () => sql(`select state from memories where id='${dyslexicId}'`)[0].state === 'forgotten')
  expect(sql(`select count(*) n from memory_texts where memory_id='${dyslexicId}'`)[0].n === 0 && sql(`select text from memories where id='${dyslexicId}'`)[0].text === '',
    'Rosa forgets one: its text is deleted, and nothing of it is left in the memory tables or the events')

  // 8. Rosa leaves Lumen Labs: CoWork forgets the rest of her memory and deletes the texts
  expect((await api(a, 'DELETE', `/people/${ids.rosa}`)).status === 200, 'Alex removes Rosa')
  await until("Rosa's memory to be forgotten", () => sql(`select count(*) n from memory_texts where person_id=${ids.rosa}`)[0].n === 0 && sql(`select count(*) n from memories where layer='person' and owner_id=${ids.rosa} and state<>'forgotten'`)[0].n === 0)
  expect(true, 'her memory is forgotten as CoWork, and its texts deleted')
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
