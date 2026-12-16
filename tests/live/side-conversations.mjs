// Live check: side conversations, slices 1 (Talk privately starts a side conversation) and 2 (it reads the thread because you can). Starts its own server (BASE, default
// http://127.0.0.1:5886) and two real runners with a real harness (OpenCode): researcher, Alex's agent, and fixer, Sam's. Rosa asks fixer in
// #checkout-app; Alex presses Talk privately on fixer's answer, sees fixer greyed out with why, picks researcher and asks it about the thread.
// researcher is told which thread and post (not given them), reads the thread itself and answers in Alex's direct message with it. Rosa's thread
// shows nothing of it. Then Rosa's incident thread in #payments-incidents, a private channel researcher isn't in: researcher reads it because
// Alex can, and after Alex leaves the channel its reads are refused. Screenshots go to docs/screens/side-conversations/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/side-conversations.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/side-conversations-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/side-conversations/`).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
// each agent's runner on a machine of its own: its own scratch home
const MACHINES = { researcher: freshHarnessHome('side-researcher'), fixer: freshHarnessHome('side-fixer') }
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
for (const m of Object.values(MACHINES)) writeFileSync(`${m.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

let server = null
const runners = []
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
const connect = (handle, host) => async command => {
  const parts = command.split(' '), m = MACHINES[handle]
  const r = spawn('dotnet', [RUNNER, 'connect', BASE, '--code', parts[parts.length - 1], '--host', host], { env: { ...m.env, USERPROFILE: m.env.HOME }, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
  r.stdout.on('data', d => process.stdout.write(`  [${handle}] ` + d)); r.stderr.on('data', d => process.stdout.write(`  [${handle}!] ` + d))
  runners.push(r)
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
  const checkout = (await api(a, 'POST', '/channels', { name: 'checkout-app', isPrivate: false })).body.id
  // Sam brings fixer and Alex brings researcher, each on a real runner with a real harness; both are in #checkout-app (a thread in a channel
  // researcher isn't in comes after, in #payments-incidents)
  await newAgent(s, {
    kind: 'personal', handle: 'fixer', about: 'Fixes the checkout app', harness: HARNESS, folder: `${MACHINES.fixer.dir}/own-workspace`,
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in two short sentences. Never use tools.', connect: connect('fixer', 'sams-laptop'),
  })
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Explains things to Alex', harness: HARNESS, folder: `${MACHINES.researcher.dir}/own-workspace`,
    instructions: 'You are researcher, Alex\'s assistant at Lumen Labs. Answer in two or three short sentences.', connect: connect('researcher', 'alexs-laptop'),
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  for (const agent of ['fixer', 'researcher']) expect((await api(a, 'PUT', `/channels/${checkout}/members/${ids[agent]}`)).status === 200, `${agent} is in #checkout-app`)
  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
  for (const p of [a, r, s]) { await p.goto(BASE); await p.waitForSelector('[data-channel=general]') }

  // Rosa's thread: she asks fixer, and fixer answers
  await r.click('[data-channel=checkout-app]')
  await post(r, '@fixer Refunds come out a cent off the cart for orders with several discounted lines. Order 4471 paid 47.83 and got 47.84 back. Why might that be?')
  await until("fixer's answer", () => turnsEnded() >= 1, LONG)
  const thread = sql(`select root_id from threads where channel_id=${checkout}`)[0].root_id
  const fixersPost = await until("fixer's post", () => sql(`select id from posts where thread_id=${thread} and author_id=${ids.fixer} and kind='text' order by id desc limit 1`)[0]?.id)
  const threadPosts = () => sql(`select count(*) n from posts where thread_id=${thread} or id=${thread}`)[0].n
  const threadEvents = () => sql(`select count(*) n from events where stream_id in ('thread-${thread}', 'channel-${checkout}')`)[0].n
  const before = { posts: threadPosts(), events: threadEvents() }

  // 1. Alex points at fixer's message and presses Talk privately: researcher (Alex's own) and fixer, greyed out with why
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`)
  const fixers = `[data-post="${fixersPost}"]`
  await a.waitForSelector(fixers)
  await a.hover(fixers); await a.click(`${fixers} [data-testid=post-talk-privately]`)
  await a.waitForSelector('[data-testid=talk-privately-agents] [data-agent=researcher]')
  expect(clean(await a.textContent('[data-testid=talk-privately-agents] [data-agent=researcher] [data-testid=talk-privately-why]')) === 'Your agent', 'researcher is offered: "Your agent"')
  expect(await a.getAttribute('[data-testid=talk-privately-agents] [data-agent=fixer]', 'aria-disabled') === 'true', 'fixer is greyed out')
  expect(clean(await a.textContent('[data-testid=talk-privately-agents] [data-agent=fixer] [data-testid=talk-privately-why]')) === "Sam Okafor's agent: it takes work only from Sam Okafor here.", 'with why: it takes work only from Sam')
  await a.mouse.move(1000, 600); await shots(a, 'slice1-1-talk-privately-picker')

  // 2. Alex picks researcher and writes privately, about fixer's message, in a tab beside the thread (slice 3: no dialog)
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]')
  await a.waitForSelector('[data-testid=side-tab-new][data-agent=researcher][aria-selected=true]')
  expect(clean(await a.textContent('[data-testid=side-about-chip]')).startsWith("About fixer's message"), "the reply box says it's about fixer's message")
  await a.fill('[data-testid=side-conversation] [data-testid=composer]', "I'm lost on this. In plain words: what is this thread about, and what did fixer say causes it?")
  await shots(a, 'slice1-2-write-privately')
  await a.press('[data-testid=side-conversation] [data-testid=composer]', 'Enter')

  // 3. It is Alex's direct message with researcher, a thread of its own there, in its tab; researcher reads the thread itself and answers
  await a.waitForSelector('[data-testid=side-tab][data-agent=researcher][aria-selected=true]')
  const dm = sql("select id from channels where kind='direct'")[0].id
  const side = sql(`select root_id from threads where channel_id=${dm}`)[0].root_id
  expect(await a.getAttribute('[data-testid=side-tab][data-agent=researcher]', 'data-side') === String(side), "the tab is the direct message's thread it started")
  await until("researcher's answer", () => sql(`select count(*) n from events where stream_id='thread-${side}' and type in ('TurnEnded','TurnFailed')`)[0].n >= 1, LONG)
  const prompt = JSON.parse(sql(`select data from events where stream_id='thread-${side}' and type='TurnStarted'`)[0].data).prompt
  expect(prompt.includes(`about-thread="${thread}" about-post="${fixersPost}"`), 'researcher is told which thread and post it is about')
  expect(!prompt.includes('47.84'), 'and nothing of the thread is pasted in')
  const reads = sql(`select data from events where type='CoworkToolCalled' and json_extract(data,'$.agentId')=${ids.researcher}`).map(e => JSON.parse(e.data))
  expect(reads.some(e => e.tool === 'cowork_read_channel' && !e.refused && e.detail?.threadId === thread), 'researcher read the thread itself, with cowork_read_channel: ' + JSON.stringify(reads))
  const answer = await until("researcher's post", () => sql(`select body from posts where thread_id=${side} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body)
  console.log('  researcher said: ' + clean(answer))
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  await a.waitForSelector(`[data-post] :text("${clean(answer).slice(0, 30).replace(/"/g, '\\"')}")`).catch(() => {})
  await a.mouse.move(1, 1); await shots(a, 'slice1-3-researcher-answers')

  // 4. Nobody in the thread sees anything: nothing new in Rosa's thread or its channel, and no direct message in Rosa's list
  expect(threadPosts() === before.posts && threadEvents() === before.events, "nothing was recorded in Rosa's thread or #checkout-app")
  await r.goto(`${BASE}/c/${checkout}/threads/${thread}`); await r.waitForSelector(fixers)
  expect(!(await r.$('[data-direct]')), 'Rosa has no direct message in her list')
  await r.mouse.move(1, 1); await shots(r, 'slice1-4-rosa-sees-nothing')

  // 5. Talk privately is in the thread's ⋯ menu too, about the whole thread
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`); await a.waitForSelector(fixers)
  await a.click('[data-testid=thread-more]'); await a.click('[data-testid=thread-talk-privately]')
  await a.waitForSelector('[data-testid=talk-privately-agents] [data-agent=researcher]')
  expect(await a.getAttribute('[data-testid=talk-privately-agents] [data-agent=fixer]', 'aria-disabled') === 'true', "the thread's ⋯ offers the same agents, fixer greyed out")
  await a.hover('[data-testid=talk-privately-agents] [data-agent=researcher]'); await shots(a, 'slice1-5-thread-menu')
  await a.keyboard.press('Escape'); await a.keyboard.press('Escape')

  // 6. On a phone: the post's tool is an icon, and the tab fits
  await a.setViewportSize({ width: 390, height: 844 })
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`); await a.waitForSelector(fixers)
  await a.hover(fixers); await a.click(`${fixers} [data-testid=post-talk-privately]`)
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]'); await a.waitForSelector('[data-testid=side-tab-new]')
  expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'nothing overflows on a phone')
  await shots(a, 'slice1-6-phone')
  await a.setViewportSize({ width: 1440, height: 860 })

  // Slice 2: it reads the thread because you can. Rosa's incident thread is in #payments-incidents, a private channel with Alex in it and not
  // researcher. Alex talks privately with researcher about it: researcher reads it on Alex's behalf. Once Alex leaves the channel, it can't.
  const incidents = (await api(r, 'POST', '/channels', { name: 'payments-incidents', isPrivate: true })).body.id
  expect((await api(r, 'PUT', `/channels/${incidents}/members/${ids.alex}`)).status === 200, 'Rosa adds Alex to #payments-incidents')
  expect(sql(`select count(*) n from channel_audience where channel_id=${incidents} and member_id=${ids.researcher}`)[0].n === 0, "researcher isn't in #payments-incidents")
  const incident = (await api(r, 'POST', `/channels/${incidents}/posts`, { body: 'Card payments fail for orders over 1,000 euros since 09:40. About 30 orders so far.' })).body.id
  await api(r, 'POST', `/channels/${incidents}/posts`, { body: "Found it: the payment provider lowered our single-payment limit to 1,000 euros overnight. I've asked them to put it back.", threadId: incident })
  const readsOf = (t) => sql(`select data from events where type='CoworkToolCalled' and json_extract(data,'$.agentId')=${ids.researcher}`).map(e => JSON.parse(e.data))
    .filter(e => e.tool === 'cowork_read_channel' && e.detail?.threadId === t)
  // 7. Alex presses Talk privately in the incident thread's ⋯ and asks researcher
  await a.goto(`${BASE}/c/${incidents}/threads/${incident}`); await a.waitForSelector(`[data-post="${incident}"]`)
  await a.click('[data-testid=thread-more]'); await a.click('[data-testid=thread-talk-privately]')
  await a.click('[data-testid=talk-privately-agents] [data-agent=researcher]'); await a.waitForSelector('[data-testid=side-tab-new][data-agent=researcher][aria-selected=true]')
  expect(clean(await a.textContent('[data-testid=side-banner]')).startsWith("researcher isn't in #payments-incidents. It may read this thread, and only this thread, because you can."), 'the banner says researcher reads it because Alex can')
  await a.fill('[data-testid=side-conversation] [data-testid=composer]', 'What did Rosa find caused the failed card payments, and is it fixed yet?')
  await a.press('[data-testid=side-conversation] [data-testid=composer]', 'Enter')
  await a.waitForSelector('[data-testid=side-tab][data-agent=researcher][aria-selected=true]')
  const side2 = Number(await a.getAttribute('[data-testid=side-tab][data-agent=researcher]', 'data-side'))
  expect(side2 !== side && sql(`select channel_id from threads where root_id=${side2}`)[0]?.channel_id === dm, "it is a new thread in Alex's direct message with researcher")
  const sideTurns = () => sql(`select count(*) n from events where stream_id='thread-${side2}' and type in ('TurnEnded','TurnFailed')`)[0].n
  await until("researcher's answer about the incident", () => sideTurns() >= 1, LONG)
  const onBehalf = readsOf(incident).filter(e => !e.refused)
  expect(onBehalf.length > 0 && onBehalf.every(e => e.detail.onBehalfOf === ids.alex), "researcher read the incident thread on Alex's behalf: " + JSON.stringify(readsOf(incident)))
  const answer2 = await until("researcher's post", () => sql(`select body from posts where thread_id=${side2} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body)
  console.log('  researcher said: ' + clean(answer2))
  expect(/1[,.]?000|limit/i.test(answer2), 'and its answer uses what Rosa found (the limit)')
  await a.waitForSelector(`[data-testid=side-conversation] [data-post]:has-text("${clean(answer2).slice(0, 30).replace(/"/g, '\\"')}")`).catch(() => {})
  await a.mouse.move(1, 1); await shots(a, 'slice2-1-reads-because-alex-can')
  // 8. Alex leaves #payments-incidents and asks again: researcher's read is refused, and it says it can't read it now
  expect((await api(a, 'DELETE', `/channels/${incidents}/members/${ids.alex}`)).status === 200, 'Alex leaves #payments-incidents')
  const readsBefore = readsOf(incident).length
  await api(a, 'POST', `/channels/${dm}/posts`, { body: 'Read the incident thread again with cowork_read_channel now: has Rosa said anything new since?', threadId: side2 })
  await until("researcher's second answer", () => sideTurns() >= 2, LONG)
  const after = readsOf(incident).slice(readsBefore)
  expect(after.length > 0 && after.every(e => e.refused), "after Alex left, researcher's reads of the incident thread are refused: " + JSON.stringify(after))
  const answer3 = sql(`select body from posts where thread_id=${side2} and author_id=${ids.researcher} and kind='text' order by id desc limit 1`)[0]?.body
  console.log('  researcher said: ' + clean(answer3))
  await a.goto(`${BASE}/c/${dm}/threads/${side2}`); await a.waitForSelector(`[data-post="${side2}"]`)
  await a.waitForTimeout(600); await a.mouse.move(1, 1); await shots(a, 'slice2-2-after-alex-leaves')
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  console.log('LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await shot(p, 'FAIL-' + n).catch(() => {})
  if (server?.log) console.log(server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  for (const p of runners) await stop(p)
  await stop(server)
  await browser.close()
  for (const m of Object.values(MACHINES)) m.cleanup()
  if (!RUNNER_DATA_WAS_THERE) rmSync(RUNNER_DATA, { recursive: true, force: true })
}
