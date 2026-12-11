// A pool that goes offline (brief 1.1, mockups/cowork/pool-offline.html). A real server, real pools (`cowork-runner pool`, rootless podman),
// the real sandbox image and harness (OpenCode through the gateway, GitHub Copilot signed in on this machine), three people in three browsers.
// The demo: Alex stops pool-01 while Rosa's thread is running → inside the grace period nothing alarms → after it, Rosa's card says "pool-01 is
// offline · waiting for it" and her pill "waiting for pool-01" → Sam replies; it waits and says so → Alex sees "No pool online" and Where agents
// run → pool-01 starts again: "pool-01 is back", the interrupted turn runs on its workspace, then Sam's reply. Then pool-01 goes again and Alex
// removes it: the thread says its sandbox can't come back; pool-02 connects and Rosa presses Start afresh. Last, pool-02's workspace is deleted
// while it's away: the resume says it started afresh. Starts its own server (default port 5889) in ~/.cache/cowork-pool-offline, with a
// 15 s grace period (COWORK_POOL_GRACE_SECONDS; 30 s unless set) so the run stays short.
//   node tests/live/pool-offline.mjs        (screenshots go to docs/screens/pool-offline/; REPO=<another checkout> runs that checkout's build)
import { launch, person, expect, ok, SANDBOX_IMAGE, setUp, ssoJoin, SSO_ENV } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const HOME = homedir()
const PORT = process.env.PORT ?? '5889'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${HOME}/.cache/cowork-pool-offline`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/pool-offline/', import.meta.url).pathname
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const GRACE = 15
const LONG = 240000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 250)) } }
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()
const clean = (s) => (s ?? '').replace(/\s+/g, ' ').trim()

// --- the invented repository: checkout-app with three files to read one at a time (a turn long enough to stop the pool in) ---
const seed = `${DIR}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/README.md`, '# checkout-app\n\nCart, payment and order confirmation for the Lumen Labs web shop.\n')
writeFileSync(`${seed}/src/tax.ts`, '// Tax for one order line, in euros.\nexport function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
writeFileSync(`${seed}/src/refunds.ts`, '// A refund rounds the total VAT once.\nexport function refundTotal(lines: number[]): number {\n  return Math.round(lines.reduce((a, b) => a + b, 0) * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Cart, tax and refunds')
const BARE = `${DIR}/git/checkout-app.git`
git(DIR, 'clone', '-q', '--bare', seed, BARE)

let server = null
const pools = {}            // name → { proc, key, dir }
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE, COWORK_POOL_GRACE_SECONDS: String(GRACE) }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
}
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
function startPool(name, args) {
  const dir = `${DIR}/${name}`
  const p = spawn('dotnet', [RUNNER, ...args], { env: { ...process.env, COWORK_RUNNER_CONFIG: `${dir}/config`, COWORK_RUNNER_DATA: `${dir}/data` }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  p.log = ''
  p.stdout.on('data', d => { p.log += d; process.stdout.write(`  [${name}] ` + d) }); p.stderr.on('data', d => { p.log += d; process.stdout.write(`  [${name}!] ` + d) })
  pools[name] = { ...(pools[name] ?? {}), proc: p, dir }
  return p
}
async function connected(name) {
  const p = pools[name]
  p.key = (await until(`${name} to connect`, () => /labels cowork\.pool=(\S+);/.exec(p.proc.log), 60000))[1]
}
function cleanupPodman(key) {
  if (!key) return
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
}

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page
const shots = async (p, name) => {
  for (const theme of ['dark', 'light']) { await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + `${name}-${theme}.png` }) }
}
const toBottom = (p) => p.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
const events = (type, thread) => sql(`select count(*) from events where type='${type}'${thread ? ` and stream_id='thread-${thread}'` : ''}`)[0][0]
const panel = '[data-testid=thread-panel]'
const card = `${panel} [data-testid=sandbox-card]`

try {
  await startServer()
  await a.goto(BASE); await setUp(a); await a.waitForSelector('[data-channel=general]')
  for (const [pg, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
    await pg.goto(`${BASE}/invite/${code}`); await ssoJoin(pg, handle, name); await pg.waitForSelector('[data-channel=general]')
  }

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-where]'); await a.click('[data-testid=add-pool]')
  const command = (await a.textContent('[data-testid=pool-command]')).replace(/\s+/g, ' ').trim()
  startPool('pool-01', [...command.split(' ').slice(1), '--host', 'build-02'])
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 }); await connected('pool-01')
  await a.keyboard.press('Escape')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-server-settings]')
  await a.click('[data-testid=provider-copilot]'); await a.click('[data-testid=save-models]'); await a.waitForSelector('[data-testid=models-saved]')
  await a.keyboard.press('Escape')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]'); await a.click('[data-testid=runs-on-pool]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Reads the code')
  await a.fill('[name=instructions]', 'You are researcher. Read files with your read tool, one at a time as asked; never run shell commands. Answer in two short sentences.')
  await a.fill('[name=image]', SANDBOX_IMAGE)
  await a.click('[data-testid=create-agent]'); await a.waitForSelector('[data-testid=team-agent-created]'); await a.keyboard.press('Escape')
  await a.click('[data-testid=new-project]')
  await a.fill('[name=projectName]', 'Checkout app'); await a.fill('[name=about]', 'Cart and payment')
  await a.click('[data-testid=start-repository]'); await a.fill('[name=repoUrl]', BARE); await a.fill('[name=branch]', 'main')
  for (const who of ['Rosa', 'Sam']) { await a.click('[data-testid=add-person]'); await a.click(`[role=option]:has-text("${who}")`) }
  await a.click('[data-testid=create-project]')
  await a.waitForSelector('[data-testid=project-settings-page] [data-testid=project-title]:has-text("Checkout app")')
  await a.click('[data-testid=add-agent]'); await a.waitForSelector('[data-testid=boundary] [data-line=stops]')
  await a.click('[data-testid=add-agent-confirm]'); await a.waitForSelector('[data-agent-row=researcher]')
  const channelId = sql("select id from channels where name='checkout-app'")[0][0]
  ok('pool-01 online, researcher (a team agent on a pool) enabled in Checkout app with Rosa and Sam')

  // --- 1. Rosa's thread is running; Alex stops pool-01 while researcher reads ---
  await r.goto(`${BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@researcher Read README.md, then src/tax.ts, then src/refunds.ts, one at a time, and tell me how refunds and tax round differently.')
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await until('researcher to start reading', () => events('ToolCallStarted', thread) >= 1, LONG)
  await stopGroup(pools['pool-01'].proc)
  const stoppedAt = Date.now()
  ok('Alex stopped pool-01 while researcher was reading')

  // inside the grace period: nothing alarming; the harness session's line says it's reconnecting
  await r.waitForSelector(`${panel} [data-testid=agent-status]:has-text("reconnecting to pool-01")`, { timeout: 10000 })
  expect(Date.now() - stoppedAt < GRACE * 1000 && sql(`select count(*) from posts where thread_id=${thread} and kind='notice'`)[0][0] === 0
    && await r.locator(`[data-testid=thread-row][data-thread="${thread}"] [data-testid=thread-dot][data-state=working]`).count() === 1,
    'inside the grace period: "reconnecting to pool-01…", its row in the channel list still working, no notice')

  // after it: the turn goes back in line, the card waits for pool-01, the pill says so
  await r.waitForSelector(`${card}[data-offline=true]`, { timeout: (GRACE + 20) * 1000 })
  expect(clean(await r.textContent(`${card}[data-offline=true] [data-step=pool]`)) === 'pool-01 is offline · waiting for it', 'Rosa\'s card: "pool-01 is offline · waiting for it"')
  expect(clean(await r.textContent(`${panel} [data-testid=agent-status]`)) === 'waiting for pool-01', 'the session line under her composer: "waiting for pool-01"')
  expect(clean(await r.textContent(`${panel} [data-testid=notice]`)).includes("researcher's turn stopped: pool-01 went offline. It runs again when pool-01 is back."), 'the notice: the turn stopped and runs again when pool-01 is back')
  expect(sql("select state from sandboxes")[0][0] === 'waiting' && sql('select offline_since from pools')[0][0] != null, 'the server: pool-01 offline, the sandbox waiting for it')
  await toBottom(r); await shots(r, '1-rosa-waiting-for-pool')

  // --- 2. Sam replies meanwhile: it waits, and says so ---
  await s.goto(`${BASE}/c/${channelId}/t/${thread}`); await s.waitForSelector(`${card}[data-offline=true]`)
  expect(clean(await s.textContent(`${panel} [data-testid=pool-wait-hint]`)) === 'pool-01 is offline. What you send waits and goes to researcher, in order, when it’s back.', 'above Sam\'s composer: what happens to what he sends')
  await s.fill(`${panel} [data-testid=composer]`, 'Also check whether partial refunds round the same way.')
  await s.keyboard.press('Enter')
  await s.waitForSelector(`${panel} [data-testid=post-waits]:has-text("Waits for pool-01")`, { timeout: 20000 })
  ok('Sam\'s reply is posted and marked "Waits for pool-01"')
  await toBottom(s); await shots(s, '2-sam-reply-waits')

  // --- 3. Alex: "No pool online", and Where agents run ---
  await a.goto(`${BASE}/c/${channelId}`); await a.waitForSelector('[data-testid=pool-bar]')
  const bar = clean(await a.textContent('[data-testid=pool-bar]'))
  expect(/^No pool online since \d{1,2}:\d{2}/.test(bar) && bar.includes('1 thread is waiting for pool-01'), 'Alex (admin) sees the bar: ' + bar)
  expect(await r.$('[data-testid=pool-bar]') === null && await s.$('[data-testid=pool-bar]') === null, 'Rosa and Sam (not admins) don\'t')
  await a.waitForSelector('[data-testid=server-menu-pool-dot]')
  await a.click('[data-testid=pool-bar-open]'); await a.waitForSelector('[data-pool=pool-01] [data-testid=pool-why]')
  const where = clean(await a.textContent('[data-pool=pool-01]'))
  expect(/offline for \d+ minute/.test(where) && where.includes('2 messages waiting') && where.includes('Remove pool-01'), 'Where agents run: offline for how long, what waits, Remove: ' + where.slice(0, 160))
  await shots(a, '3-alex-no-pool-online')
  await a.keyboard.press('Escape')

  // --- 4. pool-01 is back: the turn runs again on its workspace, then Sam's reply ---
  startPool('pool-01', ['pool', 'run', '--host', 'build-02'])
  await r.waitForSelector(`${card} [data-step=pool][data-step-state=done]:has-text("pool-01 is back")`, { timeout: 90000 })
  ok('Rosa\'s card: "pool-01 is back"')
  await until('both turns to end', () => events('TurnEnded', thread) >= 2, LONG)
  expect(events('TurnFailed', thread) === 0 && sql(`select count(*) from events where type='SandboxResumed' and stream_id='thread-${thread}'`)[0][0] >= 1, 'the sandbox resumed on its workspace; the interrupted turn and Sam\'s reply were both answered, nothing failed')
  const answers = sql(`select body from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='researcher') order by id`).map(x => x[0]).join(' | ')
  expect(/partial/i.test(answers), 'researcher answered Sam\'s reply too: ' + answers.slice(-160))
  expect(await r.$(`${panel} [data-testid=post-waits]`) === null && await a.$('[data-testid=pool-bar]') === null, 'nothing says "waits" any more, and Alex\'s bar went')
  expect(clean(await r.textContent(`${card} [data-testid=sandbox-footer]`)).startsWith('pool-01 was offline from'), 'the card says when pool-01 was away')
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: 30000 })
  await toBottom(r); await shots(r, '4-pool-back')

  // --- 5. pool-01 goes again and Alex removes it: the sandbox can't come back; pool-02 connects; Rosa starts afresh ---
  await stopGroup(pools['pool-01'].proc)
  await until('pool-01 to be offline', () => sql('select offline_since from pools where name=\'pool-01\'')[0][0] != null, (GRACE + 20) * 1000)
  await r.fill(`${panel} [data-testid=composer]`, '@researcher Which of the two files rounds per line?')
  await r.keyboard.press('Enter')
  await r.waitForSelector(`${card}[data-offline=true]`, { timeout: 20000 })
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-where]')
  await a.click('[data-testid=remove-pool-pool-01]')
  await a.waitForSelector('[role=alertdialog]')
  await shots(a, '5-alex-remove-pool')
  await a.click('[data-testid=confirm-action]')
  await r.waitForSelector(`${card}[data-state=lost]`, { timeout: 20000 })
  expect(clean(await r.textContent(`${card}[data-state=lost] [data-step=pool]`)) === 'pool-01 was removed, so this sandbox can’t come back' && clean(await r.textContent(`${panel} [data-testid=agent-status]`)) === 'sandbox lost',
    'Rosa\'s card: "pool-01 was removed, so this sandbox can’t come back"; the session line: "sandbox lost"')
  await a.keyboard.press('Escape')
  const code2 = await a.evaluate(async () => (await (await fetch('/api/pools', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  startPool('pool-02', ['pool', 'connect', BASE, '--code', code2, '--slots', '2', '--memory', '1500M', '--host', 'build-03'])
  await connected('pool-02')
  await toBottom(r); await shots(r, '6-sandbox-lost')
  const turnsBefore = events('TurnEnded', thread)
  await r.click(`${card}[data-state=lost] [data-testid=sandbox-afresh]`)
  await until('the waiting message to be answered in a new sandbox', () => events('TurnEnded', thread) > turnsBefore, LONG)
  expect(sql('select p.name from sandboxes s join pools p on p.id=s.pool_id')[0][0] === 'pool-02', 'Start afresh: a new sandbox on pool-02 answered the message that waited')
  await r.waitForSelector(`${card}[data-state=lost] [data-testid=sandbox-footer]:has-text("Rosa started afresh")`)
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: 30000 })
  await toBottom(r); await shots(r, '7-started-afresh')

  // --- 6. pool-02 restarts after its workspace volume was deleted: the resume says it started afresh ---
  await stopGroup(pools['pool-02'].proc)
  const sb = sql('select id from sandboxes')[0][0]
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${pools['pool-02'].key}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${pools['pool-02'].key}`, '--filter', `label=cowork.sandbox=sb-${sb}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
  startPool('pool-02', ['pool', 'run', '--host', 'build-03'])
  await until('pool-02 to say hello', () => /connected to/.test(pools['pool-02'].proc.log), 60000)
  await r.fill(`${panel} [data-testid=composer]`, '@researcher One word: what is the tax function called?')
  await r.keyboard.press('Enter')
  await r.waitForSelector(`${card} [data-step=workspace][data-step-state=warn]`, { timeout: 120000 })
  expect(clean(await r.textContent(`${card} [data-step=workspace][data-step-state=warn]`)).startsWith('Its workspace was gone from pool-02'), 'the resume found no workspace: the card says it started afresh')
  await until('the answer', () => events('TurnEnded', thread) > turnsBefore + 1, LONG)
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: 30000 })
  await toBottom(r); await shots(r, '8-workspace-gone')

  // phone, for the waiting state: stop pool-02 and look at Rosa's thread at phone width
  await stopGroup(pools['pool-02'].proc)
  await until('pool-02 to be offline', () => sql('select offline_since from pools where name=\'pool-02\'')[0][0] != null, (GRACE + 20) * 1000)
  await s.fill(`${panel} [data-testid=composer]`, '@researcher And the refund function?')
  await s.keyboard.press('Enter')
  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, storageState: await R.ctx.storageState() })
  const rp = await phone.newPage()
  await rp.goto(`${BASE}/c/${channelId}/t/${thread}`); await rp.waitForSelector(`${card}[data-offline=true]`, { timeout: 30000 })
  await toBottom(rp); await shots(rp, '9-phone-waiting-for-pool')
  await phone.close()
  console.log('POOL OFFLINE LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: SHOTS + `FAIL-${n}.png` }).catch(() => {})
  if (server?.log) console.log(server.log.split('\n').filter(l => /sandbox|pool|fail|error|exception|warn/i.test(l)).slice(-30).join('\n'))
  process.exitCode = 1
} finally {
  for (const p of Object.values(pools)) await stopGroup(p.proc)
  await stopGroup(server)
  await browser.close()
  for (const pass of [1, 2]) { for (const p of Object.values(pools)) { try { cleanupPodman(p.key) } catch (e) { console.log('cleanup:', e.message) } } if (pass === 1) await new Promise(r => setTimeout(r, 5000)) }
  console.log(`removed every container and volume labelled ${Object.values(pools).map(p => `cowork.pool=${p.key}`).join(' or ')}`)
  console.log('exit')
}
