// Resolving frees the slot (slice 1 of docs/build/thread-archive.md, step 2 of mockups/cowork/thread-lifecycle.html). A real server, a real pool
// (`cowork-runner pool`, rootless podman), the real sandbox image and harness (OpenCode through the gateway, GitHub Copilot signed in on this
// machine), Alex (admin) and Rosa in two browsers.
// The demo: Rosa asks researcher (a team agent on pool-01), which answers and resolves the thread → as soon as its turn ends, its sandbox stops
// (reason done), long before the 15 idle minutes: the container goes, the volume stays, pool-01 has the slot back → the thread says
// "researcher's sandbox stopped: the thread is done." under the outcome, for Rosa and Alex → Rosa's follow-up resumes the same sandbox on its
// volume and researcher answers. Starts its own server (default port 5884) in ~/.cache/cw-rfs.
//   COWORK_SANDBOX_IMAGE=<a current build> node tests/live/resolve-frees-the-slot.mjs   (screenshots go to docs/screens/thread-archive/)
import { launch, person, expect, ok, SANDBOX_IMAGE, setUp, ssoJoin, SSO_ENV, setModels, openSettings, newAgent } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const HOME = homedir()
const PORT = process.env.PORT ?? '5884'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${HOME}/.cache/cw-rfs`                     // short: the pool's sandbox sockets live under it
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const IMAGE = SANDBOX_IMAGE
const LONG = 240000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 200)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

if (!podman('images', '-q', IMAGE)) { console.log(`FAILED: the image ${IMAGE} isn't built here. Run TAG=${IMAGE} deploy/sandbox/build.sh first.`); process.exit(1) }
const seed = `${DIR}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/tax.ts`, '// Tax for one order line, in euros, rounded to the cent.\nexport function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Tax')
const BARE = `${DIR}/git/checkout-app.git`
git(DIR, 'clone', '-q', '--bare', seed, BARE)

let server = null, pool = null, poolKey = null
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
}
const stopGroup = (p, sig = 'SIGTERM') => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, sig) } catch { return res() } setTimeout(res, 8000) })
const POOL_ENV = { ...process.env, COWORK_RUNNER_CONFIG: `${DIR}/pool/config`, COWORK_RUNNER_DATA: `${DIR}/pool/data` }
function startPool(args) {
  pool = spawn('dotnet', [RUNNER, ...args], { env: POOL_ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  pool.log = ''
  pool.stdout.on('data', d => { pool.log += d; process.stdout.write('  [pool] ' + d) }); pool.stderr.on('data', d => { pool.log += d; process.stdout.write('  [pool!] ' + d) })
}
function cleanupPodman() {
  if (!poolKey) return
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
}

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const shots = async (p, name) => {
  for (const theme of ['dark', 'light']) { await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + `${name}-${theme}.png` }) }
  await p.evaluate(() => { localStorage.setItem('weave:theme', 'dark'); document.documentElement.dataset.theme = 'dark'; document.documentElement.style.colorScheme = 'dark' })
}
const events = (type, thread) => sql(`select count(*) from events where type='${type}'${thread ? ` and stream_id='thread-${thread}'` : ''}`)[0][0]
const at = (type, thread) => sql(`select max(occurred_at) from events where type='${type}' and stream_id='thread-${thread}'`)[0][0]
const running = (id) => podman('ps', '--filter', `label=cowork.pool=${poolKey}`, '--filter', `label=cowork.sandbox=sb-${id}`, '--format', '{{.Names}}').split('\n').filter(Boolean)
const volumes = () => podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)
const toBottom = (p) => p.evaluate(() => { for (const el of document.querySelectorAll('[data-testid=thread-panel] *')) if (el.scrollHeight > el.clientHeight + 4) el.scrollTop = el.scrollHeight })

try {
  await startServer()
  await a.goto(BASE); await setUp(a); await a.waitForSelector('[data-channel=general]')
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')

  await openSettings(a, 'where-agents-run'); await a.click('[data-testid=add-pool]')
  const command = (await a.textContent('[data-testid=pool-command]')).replace(/\s+/g, ' ').trim()
  startPool([...command.split(' ').slice(1), '--host', 'build-02'])
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 })
  poolKey = /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1]
  await a.keyboard.press('Escape')
  await openSettings(a, 'models')
  await setModels(a)
  await a.keyboard.press('Escape')
  await a.click('[data-testid=new-project]')
  await a.fill('[name=projectName]', 'Checkout app'); await a.fill('[name=about]', 'Cart and payment')
  await a.click('[data-testid=start-repository]'); await a.fill('[name=repoUrl]', BARE); await a.fill('[name=branch]', 'main')
  await a.click('[data-testid=add-person]'); await a.click('[role=option]:has-text("Rosa")')
  await a.click('[data-testid=create-project]')
  await a.waitForSelector('[data-testid=project-settings-page] [data-testid=project-title]:has-text("Checkout app")')
  await newAgent(a, { kind: 'team', handle: 'researcher', about: 'Reads the code', image: IMAGE, model: 'claude-haiku-4.5', projects: ['Checkout app'],
    instructions: 'You are researcher. Answer in one short sentence. Read files with your read tool; never run shell commands. When asked to resolve the thread, call cowork_resolve_thread with a short title and a one-line summary after you have answered.' })
  const idle = Number(sql("select value from settings where key='sandbox_idle_seconds'")[0]?.[0] ?? 900)
  ok(`pool-01 online, researcher (team agent on a pool) enabled in Checkout app; the idle time is ${idle / 60} minutes`)

  // --- 1. researcher answers Rosa and resolves the thread ---
  await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@researcher What is the function in src/tax.ts called? Read the file first, answer, then resolve the thread.')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=sandbox-card]')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  const sb = await until('the sandbox', () => sql(`select id from sandboxes where thread_id=${thread}`)[0]?.[0])
  await until('the thread to be resolved', () => events('ThreadResolved', thread) >= 1, LONG)
  await until("researcher's turn to end", () => events('TurnEnded', thread) >= 1, LONG)
  const answer = sql(`select group_concat(body, ' ') from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='researcher')`)[0][0] ?? ''
  expect(/roundTax/.test(answer), 'researcher answered and resolved the thread: ' + answer.slice(0, 120))

  // --- 2. its sandbox stops at once: reason done, the container gone, the volume kept ---
  await until('the sandbox to stop', () => events('SandboxSuspended', thread) >= 1, 30000)
  const reason = sql(`select json_extract(data,'$.reason') from events where type='SandboxSuspending' and stream_id='thread-${thread}'`)[0][0]
  const after = (at('SandboxSuspending', thread) - Math.max(at('TurnEnded', thread), at('ThreadResolved', thread))) / 1000
  expect(reason === 'done' && after < 5, `sandbox ${sb} was asked to stop ${after.toFixed(1)} s after the turn ended, reason "${reason}" (not after ${idle / 60} idle minutes)`)
  expect(sql(`select state from sandboxes where id=${sb}`)[0][0] === 'suspended' && running(sb).length === 0, 'its container is stopped: pool-01 has the slot back')
  expect(volumes().length === 1, `its volume is kept (${volumes().join(', ')})`)

  // --- 3. the thread says so, for Rosa and for Alex ---
  const line = r.locator('[data-testid=thread-panel] [data-testid=sandbox-stopped]')
  await line.waitFor({ timeout: 20000 })
  expect(clean(await line.textContent()) === 'researcher’s sandbox stopped: the thread is done. Its slot on pool-01 is free; its workspace stays, so a follow-up picks up where it left off.',
    'Rosa sees, live, under the outcome: ' + clean(await line.textContent()))
  const order = await r.$$eval('[data-testid=thread-panel] [data-testid=outcome-card], [data-testid=thread-panel] [data-testid=sandbox-stopped]', els => els.map(e => e.dataset.testid))
  expect(order.join(',') === 'outcome-card,sandbox-stopped', 'the line comes after the outcome: ' + order.join(' → '))
  expect(/Stopped: the thread is done/.test(clean(await r.textContent('[data-testid=thread-panel] [data-testid=sandbox-footer]'))), "the sandbox's card says why it stopped")
  await toBottom(r); await shots(r, 'resolve-frees-the-slot-rosa')
  await a.goto(`${BASE}/c/${sql("select id from channels where name='checkout-app'")[0][0]}`)
  await a.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await a.click(`[data-post="${thread}"] [data-testid=thread-card-title], [data-post="${thread}"] [data-testid=thread-outcome]`)
  await a.waitForSelector('[data-testid=thread-panel] [data-testid=sandbox-stopped]')
  ok('Alex sees the same line in the thread')
  await toBottom(a); await shots(a, 'resolve-frees-the-slot-alex')
  await openSettings(a, 'where-agents-run')
  await a.waitForTimeout(600)
  await shots(a, 'resolve-frees-the-slot-pool')
  await a.keyboard.press('Escape')

  // --- 4. a follow-up resumes the same sandbox on its volume ---
  await r.fill('[data-testid=thread-panel] [data-testid=composer]', '@researcher One word: does it round to cents? Do not resolve the thread this time.')
  await r.keyboard.press('Enter')
  await until('the sandbox to resume', () => events('SandboxResumed', thread) >= 1, LONG)
  await until("researcher's second turn to end", () => events('TurnEnded', thread) >= 2, LONG)
  expect(events('SandboxStarted', thread) === 1 && sql(`select count(*) from sandboxes where thread_id=${thread}`)[0][0] === 1, `Rosa's follow-up resumed sandbox ${sb} on its volume (no new sandbox)`)
  const second = sql(`select body from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='researcher') order by id desc limit 1`)[0]?.[0] ?? ''
  expect(second.length > 0 && sql(`select resolved_at from threads where root_id=${thread}`)[0][0] === null, 'researcher answered the follow-up in the reopened thread: ' + second.slice(0, 80))
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=sandbox-card][data-resume=true]')
  await toBottom(r); await shots(r, 'resolve-frees-the-slot-follow-up')
  console.log('RESOLVE FREES THE SLOT LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  try { await shots(r, 'failed-rosa') } catch { }
  if (server?.log) console.log(server.log.split('\n').filter(l => /sandbox|pool|fail|error|exception|warn/i.test(l)).slice(-25).join('\n'))
  process.exitCode = 1
} finally {
  await stopGroup(pool); await stopGroup(server)
  await browser.close()
  for (const pass of [1, 2]) { try { cleanupPodman() } catch (e) { console.log('cleanup:', e.message) } if (pass === 1) await new Promise(r => setTimeout(r, 5000)) }
  if (poolKey) console.log(`removed every container and volume labelled cowork.pool=${poolKey}`)
  console.log('exit')
}
