// Sending a message you can trust (decided 3 December 2026, mockups/cowork/sending.html). Browsers for Alex (admin) and Rosa, and a REAL
// runner with REAL OpenCode 2.4.1 for Alex's agent, reviewer, under a fresh scratch home. Alex's browser is made to fail in the ways a real
// network does: the server refusing a send (500), a send that takes long, and the worst one: the server stores the message but the answer
// never reaches the browser (the request is forwarded, then the answer is cut, and the hub's live copy of it is held back).
// The demo: a refused send keeps the message, says "Didn't send", Rosa sees nothing; Try again posts it once, for both → a slow send says
// "Sending…" → a mention of reviewer whose answer is lost shows "Didn't send" although the server has it; Try again sends the same client
// id: one post, one prompt, reviewer answers once → a reply in a thread that didn't send stays in the thread with Try again → a message
// that's too long says why, and Edit puts it back in the composer → reloading with a message that didn't send asks first.
// Starts its own server (default port 5884, folder ~/.cache/cowork-sending). Screenshots go to docs/screens/sending/.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/sending.mjs
import { launch, person, expect, ok, freshHarnessHome, MODEL, setUp, ssoJoin, SSO_ENV } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const HOME = homedir()
const PORT = process.env.PORT ?? '5884'
const BASE = `http://127.0.0.1:${PORT}`
const REPO = new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const DIR = process.env.SCRATCH_DIR ?? `${HOME}/.cache/cowork-sending`
const DB = `${DIR}/data/cowork.db`
const SCRATCH = freshHarnessHome('sending')
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/sending/`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const HARNESS = process.env.HARNESS ?? `${HOME}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
// reviewer only answers: no edits, no shell commands, nothing to approve
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q, ...args) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2], sys.argv[3:]).fetchall()))', DB, q, ...args.map(String)]).toString())
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }

let server = null, runner = null
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
}
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
function startRunner(args) {
  runner = spawn('dotnet', [RUNNER, ...args], { env: SCRATCH.env, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  runner.stdout.on('data', d => process.stdout.write('  [runner] ' + d)); runner.stderr.on('data', d => process.stdout.write('  [runner!] ' + d))
}

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const setTheme = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
const shot = async (p, name) => { await p.waitForTimeout(300); await p.screenshot({ path: SHOTS + name + '.png' }) }
/** the same screen in the default dark theme and in light */
const shots = async (p, name) => { for (const t of ['dark', 'light']) { await setTheme(p, t); await shot(p, `${name}-${t}`) } await setTheme(p, 'dark') }

// Alex's hub: while `holdBack` is set, live messages that contain it never reach the page (the answer to a send was lost, and so was its live copy)
let holdBack = null
await a.routeWebSocket(/\/hubs\/app/, ws => {
  const srv = ws.connectToServer()
  srv.onMessage(m => {
    if (typeof m !== 'string' || !holdBack) return ws.send(m)
    const kept = m.split('\x1e').filter(rec => !rec.includes(holdBack)).join('\x1e')
    if (kept.replace(/\x1e/g, '')) ws.send(kept)
  })
  ws.onMessage(m => srv.send(m))
})
const POSTS = '**/api/channels/*/posts'
const isSend = (route) => route.request().method() === 'POST'
const refuse = (status, error) => a.route(POSTS, route => isSend(route) ? route.fulfill({ status, contentType: 'application/json', body: JSON.stringify({ error }) }) : route.continue())
const dropAnswer = () => a.route(POSTS, async route => { if (!isSend(route)) return route.continue(); await route.fetch(); await route.abort('connectionreset') })
const slow = () => a.route(POSTS, async route => { if (!isSend(route)) return route.continue(); await new Promise(res => setTimeout(res, 2500)); await route.continue() })
const healthy = () => a.unroute(POSTS)
const composer = (p, where = '') => p.locator(`${where} [data-testid=composer]`.trim())
const say = async (p, text, where = '') => { await composer(p, where).fill(text); await composer(p, where).press('Enter') }
const feedText = (p) => p.locator('[data-testid=feed]').innerText()
const copies = async (p, text, scope = '[data-testid=feed]') => (await p.locator(`${scope} [data-post]`, { hasText: text }).count())

try {
  await startServer()
  await a.goto(BASE); await setUp(a)
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'reviewer'); await a.fill('[name=about]', 'Reviews the checkout app')
  await a.fill('[name=instructions]', 'You are reviewer, on the Lumen Labs checkout app. Answer in one short sentence. Use no tools.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${SCRATCH.dir}/own-workspace`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  const parts = (await a.textContent('[data-testid=runner-command]')).trim().split(' ')
  startRunner(['connect', BASE, '--code', parts[parts.length - 1], '--host', 'build-01'])
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.click('button:has-text("Skip")')
  const boot = await a.evaluate(async () => (await fetch('/api/bootstrap')).json())
  const general = boot.channels.find(c => c.name === 'general').id, reviewerId = boot.members.find(m => m.handle === 'reviewer').id
  const added = await a.evaluate(async ([ch, id]) => (await fetch(`/api/channels/${ch}/members/${id}`, { method: 'PUT' })).status, [general, reviewerId])
  expect(added === 200, 'Alex and Rosa are in Lumen Labs; reviewer runs on a real runner with real OpenCode, and is in #general')
  await a.goto(`${BASE}/c/${general}`); await r.goto(`${BASE}/c/${general}`)
  await a.waitForSelector('[data-testid=composer]'); await r.waitForSelector('[data-testid=composer]')

  // --- 1. the server refuses a send: the message stays, says so, and Rosa sees nothing ---
  const first = 'Finance flagged a cent of drift on orders with three items or more.'
  await refuse(500, 'Something went wrong (500).')
  await say(a, first)
  await a.waitForSelector('[data-testid=outgoing-post][data-state=failed]')
  expect(await composer(a).inputValue() === '', 'the composer is free for the next message at once')
  const failedText = (await a.locator('[data-testid=outgoing-failed]').innerText()).replace(/\s+/g, ' ').trim()
  expect(failedText === "Didn't send. Something went wrong (500). Try again Delete",
    'the message stays at the end of #general: "Didn\'t send. Something went wrong (500)." with Try again and Delete')
  await shots(a, 'channel-didnt-send')
  expect(!(await feedText(r)).includes(first), 'Rosa sees nothing: the server doesn\'t have it')

  // --- 2. Try again: posted once, for both ---
  await healthy()
  await a.click('[data-testid=outgoing-retry]')
  await r.waitForSelector(`[data-testid=feed] [data-post]:has-text("${first}")`)
  await until('Alex\'s message to settle', async () => (await a.locator('[data-testid=outgoing-post]').count()) === 0)
  expect(await copies(a, first) === 1 && await copies(r, first) === 1, 'Try again posts it: one copy for Alex, one for Rosa')
  await shots(a, 'channel-sent')

  // --- 3. a slow send says "Sending…" after a second ---
  await slow()
  const second = 'Rounding happens per line, not on the total.'
  await say(a, second)
  await a.waitForSelector('[data-testid=outgoing-sending]', { timeout: 5000 })
  await shot(a, 'channel-sending-dark')
  await a.waitForSelector(`[data-testid=feed] [data-post]:has-text("${second}")`)
  await healthy()
  expect(await a.locator('[data-testid=outgoing-post]').count() === 0, 'a send that takes long is dimmed, says "Sending…" after a second, and becomes the post')

  // --- 4. the answer is lost although the server stored the message: Try again is the same post, and reviewer is asked once ---
  const ask = '@reviewer in one sentence: should cart tax be rounded per line or on the total?'
  holdBack = 'should cart tax be rounded per line'
  await dropAnswer()
  await say(a, ask)
  await a.waitForSelector('[data-testid=outgoing-post][data-state=failed]')
  const stored = sql("SELECT id, client_id FROM posts WHERE body=?", ask)
  expect(stored.length === 1 && stored[0][1], 'the server stored it (with its client id) though Alex\'s browser saw the connection drop')
  await r.waitForSelector(`[data-testid=feed] [data-post]:has-text("in one sentence")`)
  await shots(a, 'channel-answer-lost')
  await healthy(); holdBack = null
  await a.click('[data-testid=outgoing-retry]')
  await a.waitForSelector('[data-testid=thread-panel]')           // the answer to Try again is the post, which started a thread: it opens
  expect(await copies(a, 'in one sentence') === 1 && await copies(r, 'in one sentence') === 1, 'Try again sent the same client id: one post for Alex and for Rosa, and its thread opens')
  const root = stored[0][0]
  expect(sql("SELECT COUNT(*) FROM events WHERE type='MessagePosted' AND json_extract(data,'$.body')=?", ask)[0][0] === 1
    && sql("SELECT COUNT(*) FROM events WHERE type='TaskTookReply' AND stream_id LIKE ?", `task-${root}-%`)[0][0] === 1, 'one MessagePosted, one reply taken by reviewer\'s task (TaskTookReply)')
  await until('reviewer to answer', () => sql("SELECT COUNT(*) FROM events WHERE type='TurnEnded' AND stream_id=?", `thread-${root}`)[0][0] >= 1, LONG)
  await until('reviewer\'s answer in the thread', () => sql("SELECT COUNT(*) FROM posts WHERE thread_id=? AND author_id=? AND kind='text'", root, reviewerId)[0][0] >= 1, LONG)
  expect(sql("SELECT COUNT(*) FROM events WHERE type='TurnStarted' AND stream_id=?", `thread-${root}`)[0][0] === 1, 'reviewer (real OpenCode) answered once: one turn in the thread')

  // --- 5. a reply in the thread that doesn't send stays in the thread ---
  const reply = 'Thanks, that settles it.'
  await refuse(503, 'Something went wrong (503).')
  await say(a, reply, '[data-testid=thread-panel]')
  await a.waitForSelector('[data-testid=thread-panel] [data-testid=outgoing-post][data-state=failed]')
  expect(!(await feedText(a)).includes(reply), 'a reply that didn\'t send stays in the thread, with Try again, not in the channel')
  await shots(a, 'thread-didnt-send')
  // on a phone, the thread fills the screen
  await a.setViewportSize({ width: 390, height: 844 })
  await shots(a, 'phone-thread-didnt-send')
  await a.setViewportSize({ width: 1440, height: 860 })
  await healthy()
  await a.click('[data-testid=thread-panel] [data-testid=outgoing-retry]')
  await r.goto(`${BASE}/c/${general}/t/${root}`)
  await r.waitForSelector(`[data-testid=thread-panel] [data-post]:has-text("${reply}")`)
  expect(await copies(r, reply, '[data-testid=thread-panel]') === 1, 'Try again posts the reply once; Rosa sees it in the thread')

  // --- 6. too long: the server's reason, and Edit puts the text back ---
  await a.click('[data-testid=thread-panel] button[aria-label="Close thread"]')
  const long = 'Receipt diff: ' + 'line 1 €3.33 · line 2 €3.33 · line 3 €3.34 · '.repeat(200)
  await composer(a).fill(long); await composer(a).press('Enter')
  await a.waitForSelector('[data-testid=outgoing-post][data-state=refused]')
  expect((await a.locator('[data-testid=outgoing-failed]').innerText()).includes('Didn\'t send: That\'s too long (8,000 characters at most).'), 'a message that\'s too long says why, with Edit and Delete')
  await shots(a, 'channel-refused')
  await a.click('[data-testid=outgoing-edit]')
  expect(await composer(a).inputValue() === long.trim() && await a.locator('[data-testid=outgoing-post]').count() === 0, 'Edit puts the text back in the composer')
  await composer(a).fill('')

  // --- 7. reloading with a message that didn't send asks first ---
  await refuse(500, 'Something went wrong (500).')
  await say(a, 'One more thing about the receipts.')
  await a.waitForSelector('[data-testid=outgoing-post][data-state=failed]')
  await a.setViewportSize({ width: 390, height: 844 })
  await shots(a, 'phone-channel-didnt-send')
  await a.setViewportSize({ width: 1440, height: 860 })
  const asked = new Promise(res => a.once('dialog', d => { res(d.type()); d.dismiss() }))
  await a.close({ runBeforeUnload: true })
  expect(await Promise.race([asked, new Promise(res => setTimeout(() => res('none'), 5000))]) === 'beforeunload', 'leaving with a message that didn\'t send asks first')
  ok('done')
} catch (e) {
  console.log(e.message)
  console.log('--- server log (tail) ---\n' + (server?.log ?? '').split('\n').slice(-40).join('\n'))
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await stopGroup(runner); await stopGroup(server)
  SCRATCH.cleanup()
}
