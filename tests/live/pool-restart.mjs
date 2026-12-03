// A sandbox that is `starting` when its pool process dies and starts again. A real server, a real pool (`cowork-runner pool`, rootless
// podman), the real sandbox image and harness (OpenCode through the gateway, GitHub Copilot signed in on this machine).
// The demo: Rosa asks researcher (a team agent on pool-01) → the pool process is killed the moment it starts making her sandbox → it starts
// again (`cowork-runner pool run`) and says hello with nothing running → the server asks it to create the sandbox again with a new thread
// token → one container runs and researcher answers her message. Starts its own server (default port 5882) in ~/.cache/cowork-pool-restart.
//   node tests/live/pool-restart.mjs        (screenshots go to docs/screens/pool-restart/; REPO=<another checkout> runs that checkout's build)
import { launch, person, expect, ok, SANDBOX_IMAGE, setUp, ssoJoin, SSO_ENV } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const HOME = homedir()
const PORT = process.env.PORT ?? '5882'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${HOME}/.cache/cowork-pool-restart`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/pool-restart/', import.meta.url).pathname
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const IMAGE = SANDBOX_IMAGE
const LONG = 240000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 200)) } }
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

const seed = `${DIR}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/tax.ts`, '// Tax for one order line, in euros.\nexport function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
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
}
const events = (type, thread) => sql(`select count(*) from events where type='${type}'${thread ? ` and stream_id='thread-${thread}'` : ''}`)[0][0]
const containersOf = (id) => podman('ps', '-a', '--filter', `label=cowork.pool=${poolKey}`, '--filter', `label=cowork.sandbox=sb-${id}`, '--format', '{{.Names}} {{.State}}').split('\n').filter(Boolean)

try {
  await startServer()
  await a.goto(BASE); await setUp(a); await a.waitForSelector('[data-channel=general]')
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-where]'); await a.click('[data-testid=add-pool]')
  const command = (await a.textContent('[data-testid=pool-command]')).replace(/\s+/g, ' ').trim()
  startPool([...command.split(' ').slice(1), '--host', 'build-02'])
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 })
  poolKey = /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1]
  await a.keyboard.press('Escape')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-server-settings]')
  await a.click('[data-testid=provider-copilot]'); await a.click('[data-testid=save-models]'); await a.waitForSelector('[data-testid=models-saved]')
  await a.keyboard.press('Escape')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]'); await a.click('[data-testid=runs-on-pool]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Reads the code')
  await a.fill('[name=instructions]', 'You are researcher. Answer in one short sentence. Read files with your read tool; never run shell commands.')
  await a.fill('[name=image]', IMAGE)
  await a.click('[data-testid=create-agent]'); await a.waitForSelector('[data-testid=team-agent-created]'); await a.keyboard.press('Escape')
  await a.click('[data-testid=new-project]')
  await a.fill('[name=projectName]', 'Checkout app'); await a.fill('[name=about]', 'Cart and payment')
  await a.click('[data-testid=start-repository]'); await a.fill('[name=repoUrl]', BARE); await a.fill('[name=branch]', 'main')
  await a.click('[data-testid=add-person]'); await a.click('[role=option]:has-text("Rosa")')
  await a.click('[data-testid=create-project]')
  await a.waitForSelector('[data-testid=project-settings-page] [data-testid=project-title]:has-text("Checkout app")')
  await a.click('[data-testid=add-agent]'); await a.waitForSelector('[data-testid=boundary] [data-line=stops]')
  await a.click('[data-testid=add-agent-confirm]'); await a.waitForSelector('[data-agent-row=researcher]')
  ok('pool-01 online, researcher (team agent on a pool) enabled in Checkout app')

  // Rosa asks; the pool process (its podman children with it) is killed the moment it starts making her sandbox, before it can report it running
  let killed = null
  pool.stdout.on('data', d => { if (!killed && /sb-\d+: volume /.test(String(d))) { killed = Date.now(); try { process.kill(-pool.pid, 'SIGKILL') } catch { } } })
  await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@researcher What is the function in src/tax.ts called? Read the file first.')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=sandbox-card]')
  const thread = await until('the thread', () => sql("select root_id from threads")[0]?.[0])
  const sb = await until('the sandbox to be starting', () => { const x = sql(`select id, state from sandboxes where thread_id=${thread}`)[0]; return x?.[1] === 'starting' ? x[0] : null })
  await until('the pool to be killed mid-start', () => killed && (pool.exitCode !== null || pool.signalCode !== null), 60000)
  const tokenBefore = sql(`select token_hash from thread_tokens where sandbox_id=${sb} and revoked_at is null`)[0]?.[0]
  expect(sql(`select state from sandboxes where id=${sb}`)[0][0] === 'starting', `the pool process was killed while sandbox ${sb} was starting (containers now: ${containersOf(sb).join(', ') || 'none'})`)

  // the pool starts again: it stops what the dead process left and says hello with nothing running
  startPool(['pool', 'run', '--host', 'build-02'])
  await until('the restarted pool to say hello', () => /connected to/.test(pool.log), 60000)
  ok('the pool process started again and said hello')
    try {
    await until(`sandbox ${sb} to leave 'starting'`, () => sql(`select state from sandboxes where id=${sb}`)[0][0] !== 'starting', 45000)
  } catch (e) {
    await shots(r, 'stuck')
    throw new Error(`FAILED: sandbox ${sb} is still 'starting' 45 s after the restarted pool's hello; slots busy: ${sql("select count(*) from sandboxes where state in ('starting','resuming','running','suspending')")[0][0]}; containers: ${containersOf(sb).join(', ') || 'none'}`)
  }
  await until(`sandbox ${sb} to run`, () => sql(`select state from sandboxes where id=${sb}`)[0][0] === 'running', 120000)
  expect(containersOf(sb).length === 1 && containersOf(sb)[0].endsWith('running'), `one container for the sandbox, running: ${containersOf(sb).join(', ')}`)
  const live = sql(`select token_hash from thread_tokens where sandbox_id=${sb} and revoked_at is null`)
  expect(live.length === 1 && live[0][0] !== tokenBefore, 'one live thread token, not the one from before the restart')
  await until("Rosa's turn to end", () => events('TurnEnded', thread) >= 1, LONG)
  const answer = sql(`select group_concat(body, ' ') from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='researcher')`)[0][0] ?? ''
  expect(/roundTax/.test(answer), 'the queued message reached the sandbox and researcher answered: ' + answer.slice(0, 120))
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: 20000 })
  await shots(r, 'answered')
  console.log('POOL RESTART LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  if (server?.log) console.log(server.log.split('\n').filter(l => /sandbox|pool|fail|error|exception|warn/i.test(l)).slice(-25).join('\n'))
  process.exitCode = 1
} finally {
  await stopGroup(pool); await stopGroup(server)
  await browser.close()
  for (const pass of [1, 2]) { try { cleanupPodman() } catch (e) { console.log('cleanup:', e.message) } if (pass === 1) await new Promise(r => setTimeout(r, 5000)) }
  if (poolKey) console.log(`removed every container and volume labelled cowork.pool=${poolKey}`)
  console.log('exit')
}
