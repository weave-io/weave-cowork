// Live check: archiving ends a personal agent's harness session and removes its worktree (thread archive, slice 6). Starts its own server
// (BASE, default http://127.0.0.1:5886) and a real runner with a real harness (OpenCode). Sam brings researcher, his personal agent, on his
// machine; it answers three threads on checkout-app. Nothing shows on screen: the checks read the runner's log, its session store and its
// worktrees, and the server's events.
//   1. Thread A has a commit on its branch. Sam archives it: the runner closes its harness session, forgets it, removes the worktree and keeps
//      the branch; HarnessSessionEnded says so. The harness keeps running, since thread B still uses it.
//   2. Sam archives thread B, which has no changes: the worktree and the branch go, and so does the harness, which no thread uses any more.
//   3. Thread C: the runner stops, Sam archives C while it's offline, and the runner, started again, ends C's session as it connects and
//      removes its worktree, found again after the restart.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/thread-archive-end-thread.mjs
import { spawn, execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin, freshHarnessHome, MODEL, newAgent } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/thread-archive-end-live-${process.pid}`
const DB = `${DIR}/data/cowork.db`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const HARNESS = process.env.HARNESS ?? `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SCRATCH = freshHarnessHome('thread-archive-end')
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

  // three threads with researcher, all in Checkout app's harness
  const ta = await ask('FIRST'), tb = await ask('SECOND')
  const wtA = worktreeOf(ta), wtB = worktreeOf(tb)
  expect(existsSync(wtA) && existsSync(wtB) && store()[ta] && store()[tb], `researcher answered in threads ${ta} and ${tb}, each in its own worktree (${placeOf(ta).branch}, ${placeOf(tb).branch}) with a saved harness session`)
  const pid = harnessPid()
  expect(pid && alive(pid), `one OpenCode harness for Checkout app (pid ${pid})`)
  // thread A's branch gets a commit, as the agent would have made
  writeFileSync(`${wtA}/NOTES.md`, 'Rounding: per order, not per line.\n'); git(wtA, 'add', 'NOTES.md'); git(wtA, 'commit', '-q', '-m', 'Notes on rounding')

  // 1. Sam archives thread A: the session ends and the worktree goes; the branch stays (a commit); the harness stays for thread B
  await archive(ta)
  const [endA] = await until(`HarnessSessionEnded in thread-${ta}`, () => ended(ta).length ? ended(ta) : null)
  expect(endA.actor === ids.researcher && endA.worktree === 'removed' && endA.branchKept === true && endA.branch === placeOf(ta).branch,
    `thread-${ta} has HarnessSessionEnded by researcher: worktree ${endA.worktree}, ${endA.branch} kept (${endA.reason})`)
  expect(!existsSync(wtA) && branchIn(ta), `the worktree ${wtA.split('/').slice(-2).join('/')} is gone from Sam's machine; its branch, with the commit, is still in the clone`)
  expect(!store()[ta] && store()[tb], "the runner's session store forgot thread A's harness session and still has thread B's")
  expect(new RegExp(`thread ${ta}: ended harness session \\S+ \\(the harness closed it\\)`).test(runnerLog), "the runner's log: it ended thread A's harness session, and OpenCode closed it (ACP session/close)")
  expect(alive(pid), `the harness (pid ${pid}) still runs: thread B uses it`)

  // 2. Sam archives thread B: no changes, so the worktree and the branch go, and the harness, which no thread uses any more
  await archive(tb)
  const [endB] = await until(`HarnessSessionEnded in thread-${tb}`, () => ended(tb).length ? ended(tb) : null)
  expect(endB.worktree === 'removed' && endB.branchKept === false, `thread-${tb} has HarnessSessionEnded: worktree ${endB.worktree}, branch deleted`)
  expect(!existsSync(wtB) && !branchIn(tb) && !store()[tb], `its worktree and ${placeOf(tb).branch} are gone, and so is its saved harness session`)
  await until('the harness to stop', () => !alive(pid), 15000)
  expect(/no thread uses the harness \(pid \d+\) any more; stopping it/.test(runnerLog), `the harness (pid ${pid}) stopped: no thread uses it any more`)

  // 3. thread C, archived while the runner is offline: it's ended as soon as the runner connects again, after a restart
  const tc = await ask('THIRD')
  const wtC = worktreeOf(tc)
  expect(existsSync(wtC) && store()[tc], `researcher answered in thread ${tc} (a new harness), in its worktree ${placeOf(tc).branch}`)
  await stop(runner)
  await until('the runner to be offline', () => sql(`select count(*) n from events where type='RunnerDisconnected'`)[0].n >= 1, 20000)
  await archive(tc)
  expect(ended(tc).length === 0 && existsSync(wtC), "with the runner offline, nothing is ended yet: thread C's worktree is still there")
  runnerLog = ''
  startRunner(['run', '--host', 'sams-laptop'])
  const [endC] = await until(`HarnessSessionEnded in thread-${tc} once the runner is back`, () => ended(tc).length ? ended(tc) : null, 60000)
  expect(endC.worktree === 'removed' && !existsSync(wtC) && !branchIn(tc) && !store()[tc], `the restarted runner ended thread ${tc} as it connected: worktree found again and removed, branch deleted, session forgotten`)
  expect(ended(ta).length === 1 && ended(tb).length === 1, 'threads A and B were not ended a second time on reconnect')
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
