// Live check: a runner from before KeepWorkspace keeps the worktree of a thread someone continued while it was away (thread archive, slices 5
// and 6). A runner built between EndThread (#246) and KeepWorkspace (#253), 16 December 2026, ignores KeepWorkspace and removes the workspace
// EndThread gives it, so the server gives none with KeepWorkspace. Starts its own server (BASE, default http://127.0.0.1:5886) and that runner
// (RUNNER, built at 3dcda15f) with a real harness (OpenCode). Sam's personal agent researcher answers a thread on checkout-app, in its worktree.
// The runner goes away; Sam archives the thread and continues it in a new one, which takes its slug (the same branch, the same worktree). The
// runner comes back and gets the late EndThread: it ends the archived thread's harness session and answers "none", and the worktree, its files
// and the branch stay; researcher then answers in the continuing thread, in that worktree. thread-continue-offline-runner.mjs checks the same
// with this checkout's runner (its answer is "kept").
//   git worktree add --detach <dir> 3dcda15f && dotnet build <dir>/src/CoWork.Runner
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 RUNNER=<dir>/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll node tests/live/thread-continue-offline-older-runner.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/continue-older-runner-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = process.env.RUNNER
if (!RUNNER) { console.log('RUNNER must name a cowork-runner.dll built at 3dcda15f (see the top of this file)'); process.exit(2) }
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SCRATCH = freshHarnessHome('continue-older-runner')
const ENV = { ...SCRATCH.env, USERPROFILE: SCRATCH.env.HOME }
const RUNNER_DATA = `${SCRATCH.env.XDG_DATA_HOME}/cowork-runner`, RUNNER_STATE = `${SCRATCH.env.XDG_CONFIG_HOME}/cowork-runner`
const LONG = 180000
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true })
writeFileSync(`${SCRATCH.dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny' }, ...MODEL }))
const sql = (q) => { const d = new DatabaseSync(DB, { readOnly: true }); try { return d.prepare(q).all() } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'researcher', GIT_AUTHOR_EMAIL: 'researcher@lumen.example', GIT_COMMITTER_NAME: 'researcher', GIT_COMMITTER_EMAIL: 'researcher@lumen.example' } }).toString().trim()
const alive = (pid) => { try { process.kill(pid, 0); return true } catch { return false } }

// the invented repository: checkout-app with src/tax.ts on main
const seed = `${SCRATCH.dir}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/tax.ts`, 'export function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Tax')
const BARE = `${SCRATCH.dir}/git/checkout-app.git`
git(SCRATCH.dir, 'clone', '-q', '--bare', seed, BARE)

let server = null, runner = null, runnerLog = ''
// our own processes only, by their own process group: never by name
const stop = (p) => new Promise(res => {
  if (!p || p.exitCode !== null) return res()
  p.once('exit', res)
  try { process.kill(-p.pid, 'SIGTERM') } catch { return res() }
  setTimeout(res, 8000)
})
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 60000)
}
function startRunner(args) {
  runner = spawn('dotnet', [RUNNER, ...args], { env: ENV, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  const take = d => { runnerLog += d; process.stdout.write(String(d).split('\n').filter(Boolean).map(l => '  [runner] ' + l + '\n').join('')) }
  runner.stdout.on('data', take); runner.stderr.on('data', take)
}

const browser = await launch()
const A = await person(browser), S = await person(browser)
const a = A.page, s = S.page
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: x.ok ? await x.json().catch(() => null) : null } }, [method, path, body])
async function join(p, handle, name) {
  const code = (await api(a, 'POST', '/invites', {})).body.code
  await p.goto(`${BASE}/invite/${code}`)
  await ssoJoin(p, handle, name)
  await p.waitForSelector('[data-channel=general]')
}

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  await join(s, 'sam', 'Sam Okafor')
  // Sam brings researcher, on his own machine, with a real harness
  await newAgent(s, {
    kind: 'personal', handle: 'researcher', about: 'Looks things up in the checkout app', harness: HARNESS, folder: `${SCRATCH.dir}/own-workspace`,
    instructions: 'You are researcher, on the Lumen Labs checkout app. Answer in one short sentence.',
    connect: async command => { const parts = command.split(' '); startRunner(['connect', BASE, '--code', parts[parts.length - 1], '--host', 'sams-laptop']) },
  })
  const ids = Object.fromEntries(sql('select handle, id from members').map(m => [m.handle, m.id]))
  const project = (await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds for the web shop', memberIds: [ids.sam],
    folder: { kind: 'repository', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body.id
  expect((await api(a, 'PUT', `/projects/${project}/agents/${ids.researcher}`, { takesWorkFrom: 'members' })).status === 200, "Checkout app with Sam in it; researcher (Sam's, online on sams-laptop) takes work from anyone in it")
  const CH = sql("select id from channels where name='checkout-app'")[0].id

  const turnsEnded = () => sql("select count(*) n from events where type in ('TurnEnded','TurnFailed')")[0].n
  const ask = async (word) => {
    const before = turnsEnded()
    const id = (await api(s, 'POST', `/channels/${CH}/posts`, { body: `@researcher Reply with exactly one word, in capitals: ${word}.` })).body.id
    await until(`researcher's answer ${word}`, () => turnsEnded() > before, LONG)
    return id
  }
  const placeOf = (thread) => sql(`select branch, location from thread_agents where thread_id=${thread} and agent_id=${ids.researcher}`)[0]
  const agentRoot = () => `${RUNNER_DATA}/${readdirSync(RUNNER_DATA).find(d => d.endsWith('-' + ids.researcher))}`
  const worktreeOf = (thread) => { const { branch } = placeOf(thread); const root = `${agentRoot()}/worktrees`; const key = readdirSync(root)[0]; return `${root}/${key}/${branch.replace(/^cowork\//, '')}` }
  const branchIn = (thread) => { try { git(placeOf(thread).location, 'rev-parse', '--verify', '--quiet', 'refs/heads/' + placeOf(thread).branch); return true } catch { return false } }
  const store = () => { const f = readdirSync(RUNNER_STATE).find(n => n.startsWith('sessions-')); return f ? JSON.parse(readFileSync(`${RUNNER_STATE}/${f}`, 'utf8')) : {} }
  const ended = (thread) => sql(`select actor_id, data from events where stream_id='thread-${thread}' and type='HarnessSessionEnded'`).map(e => ({ actor: e.actor_id, ...JSON.parse(e.data) }))
  const archive = async (thread) => expect((await api(s, 'POST', `/threads/${thread}/archive`, undefined)).status === 200, `Sam archives thread ${thread}`)
  const harnessPid = () => Number([...runnerLog.matchAll(/started \S+opencode acp \(pid (\d+)\)/g)].at(-1)?.[1])

  const ta = await ask('FIRST')
  const wtA = worktreeOf(ta), brA = placeOf(ta).branch
  writeFileSync(`${wtA}/NOTES.md`, 'Rounding: per order, not per line.\n')
  expect(existsSync(wtA) && branchIn(ta), `researcher answered in thread ${ta}, in its worktree on ${brA}; it left NOTES.md there (not added)`)
  await stop(runner)
  await until('the runner to be offline', () => sql(`select count(*) n from events where type='RunnerDisconnected'`)[0].n >= 1, 20000)
  await archive(ta)
  const cont = await api(s, 'POST', `/threads/${ta}/continue`, { body: 'Picking the rounding up again' })
  const tn = cont.body?.id
  const slugs = sql(`select root_id, slug from threads where root_id in (${ta}, ${tn})`)
  expect(cont.status === 200 && slugs.length === 2 && slugs[0].slug === slugs[1].slug, `with the runner away, Sam continues thread ${ta} in thread ${tn}, on the same slug (${slugs[0]?.slug})`)
  runnerLog = ''
  startRunner(['run', '--host', 'sams-laptop'])
  const [endA] = await until(`HarnessSessionEnded in thread-${ta} once the runner is back`, () => ended(ta).length ? ended(ta) : null, 60000)
  console.log('  HarnessSessionEnded:', JSON.stringify(endA))
  expect(!store()[ta] && endA.worktree === 'none', `the runner came back and ended thread ${ta}'s harness session; given no workspace, it answered worktree ${endA.worktree}`)
  expect(existsSync(wtA) && existsSync(`${wtA}/NOTES.md`) && branchIn(ta), `the worktree the continuing thread shares is still there, with NOTES.md, and so is ${brA}`)
  const before = turnsEnded()
  await api(s, 'POST', `/channels/${CH}/posts`, { body: '@researcher Reply with exactly one word, in capitals: SECOND.', threadId: tn })
  await until('researcher to answer in the continuing thread', () => turnsEnded() > before, LONG)
  expect(placeOf(tn)?.branch === brA && existsSync(`${wtA}/NOTES.md`), `researcher answered in thread ${tn} on ${brA}, in the same worktree`)
  console.log('LIVE CHECK PASSED')
} catch (e) {
  console.log('FAILED', e.message)
  if (server?.log) console.log(server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await stop(runner); await stop(server)
  await browser.close()
  SCRATCH.cleanup()
  rmSync(DIR, { recursive: true, force: true })
}
