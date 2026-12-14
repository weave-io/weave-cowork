// Live check: a team agent on Claude Code in a real sandbox (docs/build/model-providers.md, PR 3). A real server (default port 5887) with Dex,
// a real pool (`cowork-runner pool`, rootless podman), the cowork-sandbox-claude-code template (Claude Code through its ACP adapter), and a real
// Anthropic-compatible provider. Alex adds the provider in Server settings → Models (a wrong key first: refused, nothing saved) and makes reviewer
// a team agent on Claude Code with it in Add a team agent, where the provider from before (OpenAI's API only) is greyed; Rosa mentions reviewer in
// #checkout-app; the pool starts reviewer's sandbox from the Claude Code template, and Claude Code answers through CoWork's gateway with a token
// for that thread only. The call is counted against Rosa's thread, and the provider's key never enters the sandbox.
//   ANTHROPIC_COMPATIBLE_KEY=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/claude-code-sandbox.mjs
// Build the image first (deploy/sandbox/build.sh --claude-code). ANTHROPIC_COMPATIBLE_URL (default
// http://127.0.0.1:8317) and ANTHROPIC_COMPATIBLE_KEY (never printed); MODEL (default claude-haiku-4-5-20251001). Screenshots go to
// docs/screens/model-providers/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, setModels, SSO_ENV } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const HOME = homedir()
const PORT = process.env.PORT ?? '5887'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${HOME}/.cache/cowork-claude-code-live`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/model-providers/', import.meta.url).pathname).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const PROVIDER = process.env.ANTHROPIC_COMPATIBLE_URL ?? 'http://127.0.0.1:8317'
const KEY = process.env.ANTHROPIC_COMPATIBLE_KEY
const MODEL = process.env.MODEL ?? 'claude-haiku-4-5-20251001'
const LONG = 240000
if (!KEY) { console.error('Set ANTHROPIC_COMPATIBLE_KEY to the provider\'s key.'); process.exit(2) }
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);c.execute("PRAGMA busy_timeout=10000");print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 200)) } }
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

// the invented repository: checkout-app with src/refunds.ts on main
const seed = `${DIR}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/refunds.ts`, '// Refund one order line, in euros: each line is rounded on its own.\nexport function refundLine(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Refunds')
const BARE = `${DIR}/git/checkout-app.git`
git(DIR, 'clone', '-q', '--bare', seed, BARE)

let server = null, pool = null, poolKey = null
function startServer() {
  const env = { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE }; delete env.ANTHROPIC_COMPATIBLE_KEY
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
}
const stopGroup = (p, sig = 'SIGTERM') => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, sig) } catch { return res() } setTimeout(res, 8000) })
// a short data folder: the sandboxes' sockets live under it, and a unix socket's path can't pass 108 characters
const POOL_ENV = { ...process.env, COWORK_RUNNER_CONFIG: `${DIR}/pool/config`, COWORK_RUNNER_DATA: `${HOME}/.cache/cw-cc-${PORT}` }
delete POOL_ENV.ANTHROPIC_COMPATIBLE_KEY
rmSync(POOL_ENV.COWORK_RUNNER_DATA, { recursive: true, force: true })
function startPool(args) {
  pool = spawn('dotnet', [RUNNER, ...args], { env: POOL_ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  pool.log = ''
  pool.stdout.on('data', d => { pool.log += d }); pool.stderr.on('data', d => { pool.log += d })
}
function cleanupPodman() {
  if (!poolKey) return
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
}

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const api = (method, path, body) => a.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: await x.json().catch(() => null) } }, [method, path, body])
const shots = async (p, name) => {
  for (const theme of ['dark', 'light']) { await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + `${name}-${theme}.png` }) }
}

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  const code = (await api('POST', '/invites', {})).body.code
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa Delgado'); await r.waitForSelector('[data-channel=general]')
  const rosa = sql("select id from members where handle='rosa'")[0][0]

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-where]'); await a.click('[data-testid=add-pool]')
  const command = (await a.textContent('[data-testid=pool-command]')).replace(/\s+/g, ' ').trim()
  startPool([...command.split(' ').slice(1), '--host', 'build-02'])
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 })
  poolKey = /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1]
  await a.keyboard.press('Escape')
  ok('pool-01 is online')

  // the one provider set before there were several: OpenAI's chat API only (invented, never called)
  await setModels(a, { kind: 'openai-compatible', baseUrl: 'https://openrouter.ai/api/v1', apiKey: 'sk-or-v1-invented-0000a21c' })
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-server-settings]')
  await a.click('[data-testid=add-model-provider]')
  await a.click('[data-kind=anthropic-compatible]')
  await a.fill('[name=providerName]', 'Own proxy'); await a.fill('[name=providerUrl]', PROVIDER); await a.fill('[name=providerKey]', 'sk-not-the-key-0000Hnhv')
  await a.click('[data-testid=check-provider-dialog]'); await a.waitForSelector('[data-testid=check-fails]', { timeout: 40000 })
  expect(/said 401/.test(await a.textContent('[data-testid=check-fails]')), 'a wrong key: "It didn\'t work", in the provider\'s words, and nothing saved')
  await shots(a, 'add-provider-fails')
  await a.fill('[name=providerKey]', KEY)
  await a.click('[data-testid=check-provider-dialog]'); await a.waitForSelector('[data-testid=check-works]', { timeout: 40000 })
  expect(/Claude Code and OpenCode can use it/.test(await a.textContent('[data-testid=check-works]')), 'the real key: "It works", and Claude Code and OpenCode can use it')
  await shots(a, 'add-provider-works')
  await a.click('[data-testid=save-provider]')
  await a.waitForSelector('[data-provider="Own proxy"] [data-testid=provider-works]')
  expect(await a.isVisible('[data-provider="openrouter.ai"]') && await a.isVisible('[data-testid=provider-from-before]'), 'Server settings → Models lists Own proxy, working, and the provider from before')
  await shots(a, 'models-list')
  await a.keyboard.press('Escape')
  const provider = { id: sql("select id from model_providers where name='Own proxy'")[0][0] }

  // Add a team agent: Claude Code, its models from Own proxy (the provider from before is greyed: only OpenAI's API), one of its models
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]'); await a.click('[data-testid=runs-on-pool]')
  await a.fill('[name=handle]', 'reviewer'); await a.fill('[name=about]', 'Reviews the checkout app')
  await a.fill('[name=instructions]', 'You are reviewer, on the Lumen Labs checkout app. Answer in one short sentence. Read files with your read tool; never run shell commands.')
  await a.click('[data-testid=harness-claude-code]')
  await a.click('[data-testid=model]'); await a.click(`[role=option]:has-text("${MODEL}")`)
  await a.click('[data-testid=models-from]')
  const greyed = await a.getAttribute('[role=option][data-provider="openrouter.ai"]', 'data-disabled')
  expect(greyed !== null && /only OpenAI's API/.test(await a.textContent('[role=option][data-provider="openrouter.ai"]')), "the provider from before is shown greyed for Claude Code: only OpenAI's API")
  await shots(a, 'team-agent-claude-code')
  await a.click('[role=option][data-provider="Own proxy"]')
  await a.click('[data-testid=create-agent]'); await a.waitForSelector('[data-testid=team-agent-created]'); await a.keyboard.press('Escape')
  const agentId = sql("select id from members where handle='reviewer'")[0][0]
  expect(sql(`select harness_profile, image from agents where member_id=${agentId}`)[0].join(' ') === 'claude-code cowork-sandbox-claude-code:2.1.341',
    `reviewer is a team agent on Claude Code with ${MODEL} from Own proxy`)
  const made = { body: { agentId } }
  const project = (await api('POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds', memberIds: [rosa],
    folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body
  expect((await api('PUT', `/projects/${project.id}/agents/${made.body.agentId}`, { takesWorkFrom: 'members' })).status === 200, 'and enabled in Checkout app')

  await r.reload(); await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@reviewer What is the function in src/refunds.ts called? Read the file first.')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=sandbox-card]')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  const sb = await until('the sandbox', () => sql(`select id from sandboxes where thread_id=${thread}`)[0]?.[0])
  await until(`sandbox ${sb} to run`, () => sql(`select state from sandboxes where id=${sb}`)[0]?.[0] === 'running', 180000)
  const container = podman('ps', '--filter', `label=cowork.pool=${poolKey}`, '--filter', `label=cowork.sandbox=sb-${sb}`, '--format', '{{.Names}} {{.Image}}')
  expect(container.includes('cowork-sandbox-claude-code'), `the pool started reviewer's sandbox from the Claude Code template: ${container}`)

  await until("Rosa's turn to end", () => sql(`select count(*) from events where stream_id='thread-${thread}' and type in ('TurnEnded','TurnFailed')`)[0][0] >= 1, LONG)
  const answer = sql(`select group_concat(body, ' ') from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='reviewer')`)[0][0] ?? ''
  expect(/refundLine/.test(answer), 'Claude Code read the file and answered through the gateway: ' + answer.slice(0, 140))
  const used = sql(`select data from events where stream_id='thread-${thread}' and type='ModelUsageRecorded'`).map(([d]) => JSON.parse(d))
  expect(used.length > 0 && used.every(u => u.providerId === provider.id) && used.some(u => u.promptTokens > 0),
    `its ${used.length} model call(s) were counted against Rosa's thread, all through Own proxy: ${used.reduce((n, u) => n + (u.promptTokens ?? 0) + (u.completionTokens ?? 0), 0)} tokens`)

  // the key never entered the sandbox: not in its environment, not in any of its processes' environments
  const name = container.split(' ')[0]
  const inspected = podman('inspect', name, '--format', '{{json .Config.Env}}')
  const procEnv = execFileSync('podman', ['exec', name, 'sh', '-c', 'cat /proc/[0-9]*/environ 2>/dev/null | tr "\\0" "\\n"']).toString()
  expect(!inspected.includes(KEY) && !procEnv.includes(KEY), "the provider's key is nowhere in the sandbox: not in its environment, not in any process's")
  expect(/ANTHROPIC_BASE_URL=http:\/\/127\.0\.0\.1:3129\/gateway/.test(procEnv) && /ANTHROPIC_AUTH_TOKEN=added-by-the-pool/.test(procEnv),
    'Claude Code in the sandbox has the gateway on the pool socket and a token the pool host replaces')

  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: 30000 }).catch(() => {})
  const line = await r.waitForSelector('[data-testid=thread-panel] [data-testid=turn-usage]', { timeout: 30000 })
  const said = (await line.textContent()).trim()
  expect(said.startsWith(`Claude Code · ${MODEL} · `) && /tokens$/.test(said), `under reviewer's reply, in small type: "${said}"`)
  await shots(r, 'claude-code-in-a-thread')
  console.log('\nCLAUDE CODE SANDBOX LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  if (server?.log) console.log(server.log.split('\n').filter(l => /sandbox|pool|fail|error|exception|warn|gateway/i.test(l)).slice(-25).join('\n'))
  if (pool?.log) console.log('--- pool ---\n' + pool.log.split('\n').slice(-30).join('\n'))
  process.exitCode = 1
} finally {
  await stopGroup(pool); await stopGroup(server)
  await browser.close()
  for (const pass of [1, 2]) { try { cleanupPodman() } catch (e) { console.log('cleanup:', e.message) } if (pass === 1) await new Promise(r => setTimeout(r, 5000)) }
  if (poolKey) console.log(`removed every container and volume labelled cowork.pool=${poolKey}`)
}
