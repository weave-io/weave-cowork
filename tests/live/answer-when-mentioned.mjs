// Live check: agents answer only when mentioned (ideas/agents-answer-when-mentioned). Starts its own server (BASE, default
// http://127.0.0.1:5885) and a real runner with a real harness (OpenCode); Alex, Rosa and Sam are signed in. Rosa asks fixer, Alex's personal
// agent, something in #checkout-app; then Rosa and Sam talk to each other in its thread and fixer gets none of it, while it's idle and while it
// works. A mention brings it back: its prompt says how many replies are new, it reads them, and it uses what Sam said in between. An edit that adds a
// forgotten mention gives it the work. The box under a page fixer showed posts Rosa's words with the mention, and fixer changes the page. In
// Alex's direct message with fixer, and in a side conversation, a follow-up needs no mention.
// Screenshots go to docs/screens/agents-answer-when-mentioned/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/answer-when-mentioned.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5885'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/answer-when-mentioned-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/agents-answer-when-mentioned/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const WINDOWS = process.platform === 'win32'
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode${WINDOWS ? '.exe' : ''} acp`
const SCRATCH = freshHarnessHome('answer-when-mentioned')
// on Windows .NET finds the home folder without HOME: the runner keeps its workspaces there; remove them afterwards only if this run made them
const RUNNER_DATA = `${homedir()}/.local/share/cowork-runner`, RUNNER_DATA_WAS_THERE = existsSync(RUNNER_DATA)
const ENV = { ...SCRATCH.env, USERPROFILE: SCRATCH.env.HOME }
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'deny' }, ...MODEL }))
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
    instructions: "You are fixer, on the Lumen Labs checkout app. Answer in one or two short sentences, and only what you were asked. Never resolve a thread.",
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

  const view = '[data-testid=thread-view]', box = `${view} [data-testid=composer]`, who = `${view} [data-testid=who-gets-this]`
  const line = async (p) => clean(await p.textContent(who))
  const turns = (type, thread) => sql(`select count(*) n from events where type='${type}' and stream_id='thread-${thread}'`)[0].n
  const settled = (thread) => turns('TurnStarted', thread) === turns('TurnEnded', thread)
  const said = (thread) => clean(sql(`select body from posts where thread_id=${thread} and author_id=${ids.fixer} and kind='text' and deleted=0 order by id desc limit 1`)[0]?.body)
  const lastPrompt = (thread) => sql(`select json_extract(data,'$.prompt') p from events where type='TurnStarted' and stream_id='thread-${thread}' order by position desc limit 1`)[0]?.p ?? ''
  const taken = (post) => sql(`select count(*) n from events where type='TaskTookReply' and json_extract(data,'$.postId')=${post}`)[0].n
  const postOf = (body) => sql(`select id, body from posts where body like '%${body}%' and kind='text' order by id desc limit 1`)[0]
  /** types a reply in the thread's reply box and sends it; the id of the post the server made of it */
  async function reply(p, text, find) {
    await p.fill(box, text); await p.keyboard.press('Enter')
    return (await until(`"${find}" to be posted`, () => postOf(find))).id
  }
  /** waits for fixer to end `n` turns in the thread, with none failed */
  async function ended(thread, n) {
    await until(`fixer's turn ${n} in thread ${thread} to end`, () => turns('TurnEnded', thread) + turns('TurnFailed', thread) >= n, LONG)
    if (turns('TurnFailed', thread)) throw new Error('FAILED: a turn failed: ' + sql(`select data from events where type='TurnFailed' and stream_id='thread-${thread}'`)[0].data)
  }
  const phone = async (p, name) => { await p.setViewportSize({ width: 390, height: 844 }); await p.mouse.move(1, 1); await shots(p, name + '-phone'); await p.setViewportSize({ width: 1440, height: 860 }) }

  // --- 1. Rosa asks fixer; it answers in the thread ---
  await post(r, '@fixer order 4471 paid €47.83 and got €47.84 back. In one sentence: what does roundTax in src/tax.ts do?')
  const t = (await until('the thread', () => sql("select root_id from threads order by root_id limit 1")[0])).root_id
  await ended(t, 1)
  ok(`fixer answered Rosa: "${said(t).slice(0, 120)}"`)
  for (const p of [r, s]) { await p.goto(`${BASE}/c/${CH}/threads/${t}`); await p.waitForSelector(who) }
  expect(await line(s) === 'Only people get this. Give it to@fixer' && await s.getAttribute(box, 'placeholder') === 'Reply in thread…', `under Sam's empty reply box: "${await line(s)}"`)

  // --- 2. Rosa and Sam talk to each other: fixer gets none of it ---
  const talk = [
    await reply(s, 'Is this what finance complained about last month? They call the October cut-over HERON.', 'HERON'),
    await reply(r, 'I think so. Ten minutes after lunch to go through it?', 'Ten minutes after lunch'),
    await reply(s, "1:30 works. I'll bring the export.", 'bring the export'),
  ]
  await r.waitForSelector(`${view} [data-post="${talk[2]}"]`)
  await r.fill(box, 'See you then')
  expect(talk.every(id => taken(id) === 0) && turns('TurnStarted', t) === 1 && settled(t), `Rosa and Sam wrote ${talk.length} replies; fixer was given none of them and started no turn`)
  await r.mouse.move(1, 1); await shots(r, '1-people-talk'); await phone(r, '1-people-talk')

  // --- 3. pressing its name gives fixer the reply; it's told 3 replies are new, reads them, and uses what Sam said ---
  await r.fill(box, 'what name does finance use for the October cut-over? Sam said it in this thread.')
  await r.click(`${who} [data-give=fixer]`)
  expect((await r.inputValue(box)).startsWith('@fixer what name') && await line(r) === 'fixer gets this, and is told 3 replies are new in the thread.', `Rosa presses @fixer: the mention goes first, and the line says "${await line(r)}"`)
  await r.mouse.move(1, 1); await shots(r, '2-fixer-gets-this'); await phone(r, '2-fixer-gets-this')
  await r.focus(box); await r.keyboard.press('Enter')
  await ended(t, 2)
  const prompt = lastPrompt(t)
  expect(prompt.includes('new-replies="3"') && prompt.includes(`cowork_read_channel({ threadId: ${t} })`) && prompt.includes(`after: ${t} }`) && !prompt.includes('HERON'), `its prompt says so, and pastes nothing: ${prompt.slice(0, prompt.indexOf('>') + 1)}`)
  const reads = sql(`select data from events where type='CoworkToolCalled' and stream_id='thread-${t}'`).map(e => JSON.parse(e.data)).filter(e => e.tool === 'cowork_read_channel' && e.detail?.threadId === t)
  expect(reads.length >= 1 && reads.every(e => !e.refused), `fixer read the thread itself: ${JSON.stringify(reads.map(e => e.detail))}`)
  expect(/HERON/i.test(said(t)), `and used what Sam said while it wasn't listening: "${said(t)}"`)
  // the read's output tells it to cite posts as [post <id>]: whatever it cited shows as a chip, never as raw text
  const answer = r.locator(`${view} [data-post]:has-text("HERON")`).last()
  const cited = [...said(t).matchAll(/\[post[\s:#]*(\d+)\]/gi)].map(m => Number(m[1]))
  for (const id of cited) await answer.locator(`[data-cite="${id}"]`).first().waitFor()
  expect(!/\[post[\s:#]*\d+\]/i.test(await answer.textContent()), cited.length ? `its cites (${cited.join(', ')}) are chips: "${clean(await answer.textContent())}"` : 'it cited no post this time')
  await r.mouse.move(1, 1); await shots(r, '3-back-in-the-thread')

  // --- 4. a forgotten mention, added by editing the reply ---
  const forgot = await reply(s, 'What is 17 plus 25? Answer with only the number.', '17 plus 25')
  expect(taken(forgot) === 0, 'Sam forgot the mention: fixer was not given it')
  await s.hover(`${view} [data-post="${forgot}"]`); await s.click(`${view} [data-post="${forgot}"] [aria-label^="Edit"]`)
  expect(await s.locator('[data-testid=post-editor-tell]').count() === 0, "editing it doesn't offer to tell fixer about the change: it never had it")
  await s.fill('[data-testid=post-editor-text]', '@fixer What is 17 plus 25? Answer with only the number.'); await s.click('[data-testid=post-editor-save]')
  await ended(t, 3)
  expect(taken(forgot) === 1 && /42/.test(said(t)), `Sam edits the reply to add it: fixer takes it and answers "${said(t)}"`)

  // --- 5. while fixer works on a page, people talk and nothing is queued; the line says a mention waits ---
  await reply(r, '@fixer write a small HTML page at reports/refunds/index.html titled "Refunds a cent off" with a table of orders 4471 (paid €47.83, refunded €47.84) and 4502 (paid €112.10, refunded €112.09), then show it with cowork_show.', 'Refunds a cent off')
  await until('fixer to be working', () => turns('TurnStarted', t) === 4, 60000)
  await r.waitForSelector(`${view} [data-testid=agent-status]:has-text("working")`)
  const meanwhile = await reply(s, 'Rosa, shall we ask finance to join at 1:30?', 'ask finance to join')
  await s.fill(box, '@fixer and add the date'); const waits = await line(s)
  const busy = turns('TurnEnded', t) === 3
  if (busy) { await s.mouse.move(1, 1); await shots(s, '4-while-it-works') }
  expect(taken(meanwhile) === 0 && (!busy || waits === 'fixer gets this when it finishes.'), `while fixer works Sam's reply to Rosa isn't queued for it; a mention: "${waits}"`)
  await s.fill(box, '')
  await until('fixer to show the page', () => turns('ArtifactPublished', t) >= 1, LONG); await ended(t, 4)

  // --- 6. the box under the page posts Rosa's words with the mention, and fixer changes the page ---
  if (!await r.isVisible('[data-testid=canvas]')) await r.locator(`${view} [data-testid=artifact-card]`).last().click()
  await r.waitForSelector('[data-testid=canvas][data-version="1"] [data-testid=canvas-ask]')
  const under = async () => clean(await r.textContent('[data-testid=canvas-ask-under]'))
  await r.fill('[data-testid=canvas-ask]', 'Add a line under the table that says: Checked by Rosa')
  expect((await under()).startsWith('Posts in the thread as @fixer and your words, quoting “Refunds a cent off'), `under the page's box: "${await under()}"`)
  await r.mouse.move(1, 1); await shots(r, '5-canvas-box'); await phone(r, '5-canvas-box')
  await r.click('[data-testid=canvas-send]')
  const asked = await until("Rosa's words in the thread", () => postOf('Checked by Rosa'))
  expect(asked.body === '@fixer Add a line under the table that says: Checked by Rosa' && taken(asked.id) === 1, `posted as "${asked.body}", and fixer was given it`)
  await until('fixer to show version 2', () => turns('ArtifactPublished', t) >= 2, LONG); await ended(t, 5)
  await r.waitForSelector('[data-testid=canvas][data-version="2"]'); await r.mouse.move(1, 1); await shots(r, '6-canvas-changed')
  ok('fixer changed the page: version 2 is beside the thread')

  // --- 7. Alex's direct message with fixer: a follow-up needs no mention ---
  const dm = (await api(a, 'POST', '/direct', { memberIds: [ids.fixer] })).body.id
  await a.goto(`${BASE}/c/${dm}`); await a.waitForSelector('[data-testid=composer]')
  await post(a, 'Remember the number 7 for me. Reply with only: ok')
  const d = (await until('the direct message to open a thread', () => sql(`select root_id from threads where channel_id=${dm} order by root_id desc limit 1`)[0])).root_id
  await ended(d, 1)
  await a.goto(`${BASE}/c/${dm}/threads/${d}`); await a.waitForSelector(box)
  expect(await a.locator(who).count() === 0, 'its reply box says nothing about who gets it: everything is for fixer')
  const follow = await reply(a, 'Which number was it? Answer with only the number.', 'Which number was it')
  await ended(d, 2)
  expect(taken(follow) === 1 && /7/.test(said(d)) && !lastPrompt(d).includes('this-thread='), `fixer answers the follow-up without a mention: "${said(d)}"`)
  await a.mouse.move(1, 1); await shots(a, '7-direct-message')

  // --- 8. and so does a side conversation about the thread ---
  const side = (await api(a, 'POST', `/threads/${t}/side-conversations`, { agentId: ids.fixer, body: 'Reply with only: ok' })).body
  await ended(side.threadId, 1)
  const more = (await api(a, 'POST', `/channels/${side.channelId}/posts`, { body: 'And now reply with only: still here', threadId: side.threadId })).body.id
  await ended(side.threadId, 2)
  expect(taken(more) === 1 && /still here/i.test(said(side.threadId)), `fixer answers a side conversation's follow-up without a mention: "${said(side.threadId)}"`)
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
