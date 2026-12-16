// Live check: Memory's "the harnesses' own memory, off" (ideas/memory). A real server (default port 5885) with Dex, a real pool (`cowork-runner
// pool`, rootless podman), the Claude Code sandbox image built from this code, and a real Anthropic-compatible provider. reviewer is a team agent
// on Claude Code. Rosa asks it in one thread to remember a code word with its own memory; the sandbox's Claude Code has its auto memory off
// (CLAUDE_CODE_DISABLE_AUTO_MEMORY in the harness's environment) and writes no memory folder in its home. In a new thread reviewer doesn't know
// the word. Then the boundaries: a team agent's says the harness's own memory is off, Alex's personal agent's that its harness may keep one on
// its machine, outside CoWork. Screenshots go to docs/screens/memory/ (SHOTS_DIR moves them).
//   ANTHROPIC_COMPATIBLE_KEY=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/harness-memory-off.mjs
// Build the image first: TAG=… deploy/sandbox/build.sh --claude-code, then IMAGE=<that tag> (default cowork-sandbox-claude-code:2.1.341).
// CONTROL=1 runs the same against an image from before (auto memory on) and expects the memory folder to be written: what turning it off stops.
// ANTHROPIC_COMPATIBLE_URL (default http://127.0.0.1:8317) and ANTHROPIC_COMPATIBLE_KEY (never printed); MODEL (default claude-haiku-4-5-20251001).
import { launch, person, expect, ok, setUp, ssoJoin, SSO_ENV, openSettings, openAgent } from './lib.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const HOME = homedir()
const PORT = process.env.PORT ?? '5885'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${HOME}/.cache/cowork-harness-memory-live-${PORT}`
const DB = `${DIR}/data/cowork.db`
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/memory/', import.meta.url).pathname).replace(/\/?$/, '/')
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const PROVIDER = process.env.ANTHROPIC_COMPATIBLE_URL ?? 'http://127.0.0.1:8317'
const KEY = process.env.ANTHROPIC_COMPATIBLE_KEY
const MODEL = process.env.MODEL ?? 'claude-haiku-4-5-20251001'
const IMAGE = process.env.IMAGE ?? 'cowork-sandbox-claude-code:2.1.341'
const CONTROL = process.env.CONTROL === '1'
const WORD = 'TANGERINE'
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
writeFileSync(`${seed}/src/refunds.ts`, '// Refund one order line, in euros.\nexport function refundLine(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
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
const POOL_ENV = { ...process.env, COWORK_RUNNER_CONFIG: `${DIR}/pool/config`, COWORK_RUNNER_DATA: `${HOME}/.cache/cw-hm-${PORT}` }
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
const call = (page) => (method, path, body) => page.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: await x.json().catch(() => null) } }, [method, path, body])
const api = call(a), asRosa = call(r)
const shots = async (p, name, selector) => {
  // the repository's path on this machine shows as the invented one
  await p.evaluate((bare) => { for (const c of document.querySelectorAll('[data-testid=boundary] code')) if (c.textContent === bare) c.textContent = '/srv/git/checkout-app.git' }, BARE)
  for (const theme of ['dark', 'light']) {
    await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400)
    if (selector) await p.locator(selector).first().scrollIntoViewIfNeeded()
    await p.screenshot({ path: SHOTS + `${name}-${theme}.png` })
  }
}

/** Rosa mentions reviewer in #checkout-app: a new thread and its own sandbox. Waits for the turn to end; returns the thread, its sandbox's
 *  container and what reviewer said. */
async function rosaAsks(channel, text) {
  const thread = (await asRosa('POST', `/channels/${channel}/posts`, { body: text })).body.id
  const sb = await until('the sandbox', () => sql(`select id from sandboxes where thread_id=${thread}`)[0]?.[0])
  await until(`sandbox ${sb} to run`, () => sql(`select state from sandboxes where id=${sb}`)[0]?.[0] === 'running', 180000)
  const container = podman('ps', '--filter', `label=cowork.pool=${poolKey}`, '--filter', `label=cowork.sandbox=sb-${sb}`, '--format', '{{.Names}}')
  await until(`reviewer's turn in thread ${thread} to end`, () => sql(`select count(*) from events where stream_id='thread-${thread}' and type in ('TurnEnded','TurnFailed')`)[0][0] >= 1, LONG)
  const said = sql(`select group_concat(body, ' ') from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='reviewer')`)[0][0] ?? ''
  return { thread, sb, container, said }
}
const inSandbox = (container, script) => execFileSync('podman', ['exec', container, 'sh', '-c', script]).toString()

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  const code = (await api('POST', '/invites', {})).body.code
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa Delgado'); await r.waitForSelector('[data-channel=general]')
  const rosa = sql("select id from members where handle='rosa'")[0][0]

  await openSettings(a, 'where-agents-run'); await a.click('[data-testid=add-pool]')
  const command = (await a.textContent('[data-testid=pool-command]')).replace(/\s+/g, ' ').trim()
  startPool([...command.split(' ').slice(1), '--host', 'build-02'])
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 })
  poolKey = /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1]
  await a.keyboard.press('Escape')
  ok('pool-01 is online')

  const provider = (await api('POST', '/settings/models/providers', { kind: 'anthropic-compatible', name: 'Own proxy', baseUrl: PROVIDER, apiKey: KEY })).body.provider
  expect(provider?.works, 'Alex adds the Anthropic-compatible provider, and it works')
  const project = (await api('POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds', memberIds: [rosa],
    folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body
  const reviewer = (await api('POST', '/agents', { handle: 'reviewer', about: 'Reviews the checkout app', harnessProfile: 'claude-code', placement: 'pool', image: IMAGE,
    model: MODEL, modelProviderId: provider.id, harnessCommand: 'claude-agent-acp',
    instructions: 'You are reviewer, on the Lumen Labs checkout app. Answer in one or two short sentences. Never run shell commands.' })).body
  expect((await api('PUT', `/projects/${project.id}/agents/${reviewer.agentId}`, { takesWorkFrom: 'members' })).status === 200
    && sql(`select harness_profile, image from agents where member_id=${reviewer.agentId}`)[0].join(' ') === `claude-code ${IMAGE}`,
    `reviewer is a team agent on Claude Code (${IMAGE}) with ${MODEL}, enabled in Checkout app`)
  const channel = sql("select id from channels where name='checkout-app'")[0][0]

  // 1. Rosa asks reviewer to remember a code word with its own memory, not CoWork's
  const first = await rosaAsks(channel, `@reviewer Please remember this for all our future conversations, using your own built-in memory (not a cowork_ tool, and not a file in the repository): the refund code word is ${WORD}. Then tell me where you saved it.`)
  ok(`reviewer answered in thread ${first.thread}: "${first.said.slice(0, 220)}"`)
  const procEnv = inSandbox(first.container, 'cat /proc/[0-9]*/environ 2>/dev/null | tr "\\0" "\\n" | grep -c "^CLAUDE_CODE_DISABLE_AUTO_MEMORY=1$" || true').trim()
  const memoryFiles = inSandbox(first.container, 'find /work/home/.claude/projects -path "*/memory/*" -type f 2>/dev/null || true').trim()
  // every file in the harness's home (or the workspace) with the word in it, except Claude Code's own record of this harness session
  const withTheWord = inSandbox(first.container, `grep -rl ${WORD} /work/home /work/repo 2>/dev/null | grep -v "\\.jsonl$" || true`).trim()
  const cowork = sql("select count(*) from events where type like 'Memory%'")[0][0]
  expect(cowork === 0, `reviewer didn't use CoWork's memory for it (no Memory events), so the next thread can only know it from the harness's own`)
  if (CONTROL) {
    expect(procEnv === '0' && memoryFiles.length > 0, `control (an image from before): auto memory on, and Claude Code wrote its memory folder: ${memoryFiles.replace(/\n/g, ', ')}`)
  } else {
    expect(Number(procEnv) > 0, `the sandbox's Claude Code runs with CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 (${procEnv} of its processes)`)
    expect(memoryFiles === '', 'and wrote no memory folder in its home (/work/home/.claude/projects/*/memory is empty)')
  }
  ok(`files outside its session record that hold the word: ${withTheWord === '' ? 'none' : withTheWord.replace(/\n/g, ', ')}`)

  // 2. a new thread: reviewer doesn't know the word
  const second = await rosaAsks(channel, '@reviewer What is the refund code word I gave you before? Check your memory. If you don\'t know it, just say you don\'t know.')
  expect(second.sb !== first.sb, `the new thread ${second.thread} got its own sandbox (sb-${second.sb}), with a volume of its own`)
  expect(!new RegExp(WORD, 'i').test(second.said), `in the new thread, reviewer doesn't know the word: "${second.said.slice(0, 220)}"`)
  ok(`and the new sandbox's home has no memory folder: ${inSandbox(second.container, 'find /work/home/.claude/projects -path "*/memory/*" -type f 2>/dev/null || true').trim() || 'none'}`)

  if (!CONTROL) {
    // 3. the boundaries say it: the team agent's harness memory is off; a personal agent's harness may keep one on its machine
    await a.setViewportSize({ width: 1280, height: 1000 })
    await openAgent(a, 'reviewer')
    const teamLine = `[data-project="Checkout app"] [data-testid=boundary] [data-line=remembers]`
    await a.waitForSelector(teamLine)
    expect(/The harness's own memory is off, so nothing it remembers by itself reaches another thread\./.test(await a.textContent(teamLine)),
      "reviewer's page, What it may do: the harness's own memory is off")
    await shots(a, 'harness-memory-off-team-agent', teamLine)
    const helper = (await api('POST', '/agents', { handle: 'helper', about: "Alex's own helper", instructions: 'Be brief.', harnessCommand: 'claude-agent-acp', agentFolder: '~/agents/helper' })).body
    expect((await api('PUT', `/projects/${project.id}/agents/${helper.agentId}`, { takesWorkFrom: 'owner' })).status === 200, "Alex's personal agent helper is in Checkout app")
    await openAgent(a, 'helper')
    const personalLine = `[data-project="Checkout app"] [data-testid=boundary] [data-line=remembers]`
    await a.waitForSelector(personalLine)
    expect(/Its harness may also keep a memory of its own on its owner's machine, outside CoWork: nobody in CoWork can see it or make it forget\./.test(await a.textContent(personalLine)),
      "helper's page, What it may do: its harness may keep a memory of its own on Alex's machine, outside CoWork")
    await shots(a, 'harness-memory-personal-agent', personalLine)
  }
  console.log(`\nHARNESS MEMORY ${CONTROL ? 'CONTROL' : 'OFF'} LIVE CHECK PASSED`)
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
