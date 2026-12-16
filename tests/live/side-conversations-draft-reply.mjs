// Live check: side conversations, slice 5 (a draft reply). Starts its own server (BASE, default http://127.0.0.1:5887) and two real runners
// with a real harness (OpenCode): researcher, Alex's agent, and fixer, Sam's. Rosa asks fixer in #checkout-app; Alex talks privately with
// researcher about the thread and asks for a reply. researcher writes a draft with cowork_draft_reply, which shows as a card in the side
// conversation's tab beside the thread; Alex puts it in the thread's reply box ("Drafted with researcher. It posts as you."), changes a word and sends it. Rosa sees
// Alex's post, with no mark, and nothing else. Screenshots go to docs/screens/side-conversations/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/side-conversations-draft-reply.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5887'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/side-draft-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/side-conversations/`).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
// each agent's runner on a machine of its own: its own scratch home
const MACHINES = { researcher: freshHarnessHome('draft-researcher'), fixer: freshHarnessHome('draft-fixer') }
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
  await post(r, '@fixer Refunds come out a cent off the cart for orders with several discounted lines. We plan a cut-over to half-even rounding from 1 October. Anything to watch?')
  await until("fixer's answer", () => turnsEnded() >= 1, LONG)
  const thread = sql(`select root_id from threads where channel_id=${checkout}`)[0].root_id
  const fixersPost = await until("fixer's post", () => sql(`select id from posts where thread_id=${thread} and author_id=${ids.fixer} and kind='text' order by id desc limit 1`)[0]?.id)

  // 1. Alex talks privately with researcher about the thread, and asks for a reply
  const talked = (await api(a, 'POST', `/threads/${thread}/side-conversations`, { agentId: ids.researcher, postId: fixersPost,
    body: 'Draft me a short reply for this thread, as me, asking whether the cut-over goes by order date or refund date: a September order refunded in October should round the way it was charged.' })).body
  expect(talked?.threadId, 'Alex started a side conversation with researcher')
  const side = talked.threadId
  await until("researcher's turn", () => sql(`select count(*) n from events where stream_id='thread-${side}' and type in ('TurnEnded','TurnFailed')`)[0].n >= 1, LONG)
  expect(sql(`select count(*) n from events where type='TurnFailed'`)[0].n === 0, 'no turn failed')
  const calls = sql(`select data from events where type='CoworkToolCalled' and json_extract(data,'$.agentId')=${ids.researcher}`).map(e => JSON.parse(e.data))
  expect(calls.some(e => e.tool === 'cowork_draft_reply' && !e.refused), 'researcher drafted with cowork_draft_reply: ' + JSON.stringify(calls.map(c => [c.tool, c.refused])))
  const drafted = sql("select stream_id, data from events where type='ReplyDrafted'")
  expect(drafted.length >= 1 && drafted.every(e => e.stream_id === `person-${ids.alex}`), "ReplyDrafted is in Alex's own stream")
  const draftText = JSON.parse(drafted.at(-1).data).text
  console.log('  researcher drafted: ' + clean(draftText))
  const threadPosts = () => sql(`select count(*) n from posts where thread_id=${thread} or id=${thread}`)[0].n
  const postsBefore = threadPosts()
  expect(sql(`select count(*) n from posts where (thread_id=${thread} or id=${thread}) and author_id=${ids.researcher}`)[0].n === 0, 'researcher posted nothing in the thread')

  // 2. The draft is a card in the side conversation, in its tab beside the thread
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`)
  await a.click('[data-testid=side-tab][data-agent=researcher]')
  await a.waitForSelector('[data-testid=side-conversation] [data-testid=draft-reply]')
  expect(clean(await a.textContent('[data-testid=draft-reply-text]')) === clean(draftText), 'the card shows the draft')
  expect(clean(await a.textContent('[data-testid=draft-reply]')).includes('in #checkout-app'), 'it says where it goes: #checkout-app')
  await a.mouse.move(1, 1); await shots(a, 'slice5-1-draft-card')

  // 3. Put it in my reply box: the Thread tab shows, with the draft in its reply box, saying it posts as Alex
  await a.click('[data-testid=draft-reply-place]')
  await a.waitForSelector('[data-testid=drafted-with]')
  expect(new URL(a.url()).pathname === `/c/${checkout}/threads/${thread}` && await a.getAttribute('[data-testid=thread-tab]', 'aria-selected') === 'true', 'the Thread tab shows')
  expect(clean(await a.textContent('[data-testid=drafted-with]')) === 'Drafted with researcher. It posts as you.', 'the reply box says "Drafted with researcher. It posts as you."')
  const box = await a.inputValue('[data-testid=thread-view] [data-testid=composer]')
  expect(box === draftText, 'the reply box holds the draft')
  await a.mouse.move(1, 1); await shots(a, 'slice5-2-in-the-reply-box')

  // 4. Alex changes a word and sends it: an ordinary post by Alex, with no mark
  const sent = box.includes('September') ? box.replace('September', 'late-September') : box + ' Thanks!'
  await a.fill('[data-testid=thread-view] [data-testid=composer]', sent)
  await a.keyboard.press('Enter')
  const mine = await until("Alex's reply", () => sql(`select id, body, meta from posts where thread_id=${thread} and author_id=${ids.alex} order by id desc limit 1`)[0])
  expect(mine.body === sent, "Alex's reply is what Alex sent, edited word and all")
  expect(!mine.meta || !/draft|researcher/i.test(mine.meta), 'with no drafted-by mark: ' + mine.meta)
  await a.waitForSelector('[data-testid=drafted-with]', { state: 'detached' })
  // back in researcher's tab, the card says it went in and was sent
  await a.click('[data-testid=side-tab][data-agent=researcher]'); await a.waitForSelector('[data-testid=draft-reply-placed]')
  expect(clean(await a.textContent('[data-testid=draft-reply-placed]')) === 'In your reply box · sent', 'the card says "In your reply box · sent"')
  await a.mouse.move(1, 1); await shots(a, 'slice5-3-back-in-the-side-conversation')

  // under Direct messages too: the side conversation's own thread shows the card, and its button opens the thread
  await a.goto(`${BASE}/c/${talked.channelId}/threads/${side}`); await a.waitForSelector('[data-testid=draft-reply-place]')
  await a.click('[data-testid=draft-reply-place]')
  await a.waitForURL(u => new URL(u).pathname === `/c/${checkout}/threads/${thread}`)
  expect(await a.inputValue('[data-testid=thread-view] [data-testid=composer]') === draftText, 'from Direct messages, the button opens the thread with the draft in its reply box')
  await a.fill('[data-testid=thread-view] [data-testid=composer]', '')

  // 5. Rosa sees Alex's post and nothing else: no card, no mark, no direct message
  await r.goto(`${BASE}/c/${checkout}/threads/${thread}`)
  await r.waitForSelector(`[data-post="${mine.id}"]`)
  expect(!(await r.$('[data-testid=draft-reply]')) && !(await r.$('[data-testid=drafted-with]')), 'Rosa sees no draft and no mark')
  expect(!clean(await r.textContent(`[data-post="${mine.id}"]`)).toLowerCase().includes('researcher'), "Alex's post names no researcher")
  expect(!(await r.$('[data-direct]')), 'Rosa has no direct message in her list')
  const rosas = await api(r, 'GET', `/threads/${thread}/drafts`)
  expect(rosas.status === 200 && rosas.body.length === 0, 'Rosa has no drafts for the thread')
  await r.mouse.move(1, 1); await shots(r, 'slice5-4-rosa-sees-alexs-post')

  // 6. On a phone, the card fits
  await a.setViewportSize({ width: 390, height: 844 })
  await a.goto(`${BASE}/c/${checkout}/threads/${thread}`)
  await a.click('[data-testid=side-tab][data-agent=researcher]'); await a.waitForSelector('[data-testid=draft-reply]')
  await a.locator('[data-testid=draft-reply]').scrollIntoViewIfNeeded()
  expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'nothing overflows on a phone')
  await shots(a, 'slice5-5-phone')
  await a.setViewportSize({ width: 1440, height: 860 })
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
