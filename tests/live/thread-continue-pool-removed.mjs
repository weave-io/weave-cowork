// Live check: a continued thread whose kept workspace went with a removed pool (thread archive, Continue in a new thread). "fixer commits but
// doesn't push; Rosa archives the thread and the pool keeps its volume; pool-01 goes offline and Sam continues the thread, which waits for
// pool-01; Alex removes pool-01; the card says the work never pushed went with it, and fixer starts on pool-02 from the branch alone."
// The world of connections-world.mjs, with a repository: a real pool (rootless podman under gVisor), a real OpenCode in its sandbox, fixer a
// team agent in Checkout app, whose repository checkout-app is a bare repository on this machine (main with src/refunds.ts).
//   1. Rosa asks fixer to change src/refunds.ts and commit it, without pushing, then resolve the thread. Rosa archives it; the pool keeps its volume.
//   2. pool-01 stops. Sam continues the thread, mentioning fixer: the new sandbox waits for pool-01, which has the archived thread's workspace, and
//      its card says fixer starts a new sandbox from that work when pool-01 is back (not that it picks up where it was).
//   3. Alex removes pool-01: the continuing thread's card stops waiting for it and says what never got pushed went with it.
//   4. Alex adds pool-02: fixer's new sandbox starts there from the branch as the repository has it (main: no commit), the card still says so.
// Starts its own server (default port 5887). Screenshots go to docs/screens/thread-archive/.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/thread-continue-pool-removed.mjs
import { homedir } from 'node:os'
import { execFileSync } from 'node:child_process'
import { mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { ok, expect, SANDBOX_IMAGE } from './lib.mjs'
import { lumenLabsWorld, REFUNDS_TS } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5887)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const DIR = `${homedir()}/.cache/cw-gone-${PORT}`          // short: the pool's sockets live under it
const REPOS = `${DIR}-repos`
const LONG = 240000
const IMAGE = process.env.COWORK_SANDBOX_IMAGE || SANDBOX_IMAGE
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

// the invented repository: checkout-app with src/refunds.ts on main, as a bare repository the pool mirrors
rmSync(REPOS, { recursive: true, force: true }); mkdirSync(`${REPOS}/seed/src`, { recursive: true })
writeFileSync(`${REPOS}/seed/README.md`, '# checkout-app\n\nCart, payment and refunds for the Lumen Labs web shop.\n'); writeFileSync(`${REPOS}/seed/src/refunds.ts`, REFUNDS_TS)
git(`${REPOS}/seed`, 'init', '-q', '-b', 'main'); git(`${REPOS}/seed`, 'add', '.'); git(`${REPOS}/seed`, 'commit', '-q', '-m', 'Refunds')
git(REPOS, 'clone', '-q', '--bare', `${REPOS}/seed`, `${REPOS}/checkout-app.git`)
const BARE = `${REPOS}/checkout-app.git`
const MAIN = git(REPOS, '--git-dir', BARE, 'log', '-1', '--format=%s', 'main')

const instructions = 'You are fixer, a team agent at Lumen Labs, on the checkout app. Answer in one short sentence. Work in your workspace with your shell and ' +
  'git when asked to. Never push. Use CoWork\'s tools (cowork_resolve_thread, cowork_read_channel) when asked to.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Fixes the checkout app',
  folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' } })
const { BASE, sql, until, a, r, s, snap, podman } = w
const status = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  return { status: x.status, body: await x.json().catch(() => null) }
}, [method, path, body])
const key = () => /labels cowork\.pool=(\S+);/.exec(w.pool().log)[1]
const firstKey = key()
// OpenCode's own shell and edit asks in a thread go to whoever started it: they allow them, so the run doesn't stall
const allow = (p) => setInterval(async () => { try { const b = await p.$('[data-testid=ask-card] [data-answer]'); if (b) await b.click() } catch { /* the page moved on */ } }, 1500)
const allowing = [allow(r), allow(s)]
const card = (n) => JSON.parse(sql(`select p.meta from sandboxes s join posts p on p.id=s.post_id where s.thread_id=${n}`)[0][0])
const footer = (p) => p.locator('[data-testid=sandbox-card]').last().innerText()

try {
  const CH = w.channelId
  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  // 1. fixer commits on the thread's branch and doesn't push; Rosa archives the thread; the pool keeps its volume for the commit
  await r.fill('[data-testid=composer]', '@fixer In src/refunds.ts, change the comment on the first line to "// A refund rounds the order total once." ' +
    'Then commit it with git, with exactly the message "Round refunds once". Do not push. Then call cowork_resolve_thread with the title "Refund rounding" and a one-line summary.')
  await r.keyboard.press('Enter')
  const t = await until('the thread', () => sql('select root_id from threads order by root_id limit 1')[0]?.[0])
  await r.goto(`${BASE}/c/${CH}/threads/${t}`)
  await until('the thread to be resolved', () => sql(`select count(*) from events where type='ThreadResolved' and stream_id='thread-${t}'`)[0][0] >= 1, LONG)
  await until('the turn to end', () => sql(`select count(*) from open_turns where thread_id=${t}`)[0][0] === 0, LONG)
  const [firstBox, branch, poolId] = sql(`select id, branch, pool_id from sandboxes where thread_id=${t}`)[0]
  await until('the sandbox to stop (done)', () => ['suspended', 'deleting', 'kept', 'deleted'].includes(sql(`select state from sandboxes where id=${firstBox}`)[0][0]), 60000)
  expect((await status(r, 'POST', `/threads/${t}/archive`)).status === 200, `Rosa archived thread ${t}`)
  await until('the volume to be kept', () => ['kept', 'deleted'].includes(sql(`select state from sandboxes where id=${firstBox}`)[0][0]), 60000)
  expect(sql(`select state from sandboxes where id=${firstBox}`)[0][0] === 'kept', `the pool kept sb-${firstBox}'s volume: ${branch} has a commit not on main`)
  const poolName = sql(`select name from pools where id=${poolId}`)[0][0]

  // 2. the pool stops; Sam continues the thread: the new sandbox waits for the pool with the archived thread's workspace
  await w.stopGroup(w.pool())
  await until(`${poolName} to be offline`, () => sql(`select offline_since from pools where id=${poolId}`)[0][0] !== null, 90000)
  await s.goto(`${BASE}/c/${CH}/threads/${t}`); await s.waitForSelector('[data-testid=continue-thread-open]')
  await s.click('[data-testid=continue-thread-open]'); await s.waitForSelector('[data-testid=continue-thread]')
  await s.fill('[data-testid=continue-thread-text]', '@fixer GBP refunds still round per line. Before anything else, run git log -1 --format=%s in your workspace and reply with exactly what it prints.')
  await s.click('[data-testid=continue-thread-send]')
  await until('Sam to land in the new thread', async () => /\/threads\/\d+$/.test(s.url()) && !s.url().endsWith(`/threads/${t}`), 15000)
  const n = Number(s.url().match(/\/threads\/(\d+)$/)[1])
  await until('the new sandbox to wait', () => sql(`select count(*) from sandboxes where thread_id=${n} and state='waiting'`)[0][0] === 1, 15000)
  expect(card(n).waiting === `Waiting for ${poolName} to come back online: it has the archived thread's workspace`, `the new sandbox waits for ${poolName}: "${card(n).waiting}"`)
  // its footer says what happens when the pool is back (a new sandbox from the archived thread's work), not that fixer picks up where it was
  await s.waitForSelector('[data-testid=sandbox-card][data-continues=true][data-offline=true][data-state=waiting]')
  const offline = await footer(s)
  expect(offline.includes(`The archived thread’s work is on ${poolName}. When ${poolName} is back, fixer starts a new sandbox from it. Replies sent now wait in order.`),
    `Sam's card says fixer starts a new sandbox from the archived thread's work when ${poolName} is back: "${offline}"`)
  expect(!offline.includes('picks up where'), 'and not that fixer picks up where it was')
  await s.mouse.move(1, 1); await snap(s, 'continue-pool-offline-waiting')

  // 3. Alex removes the pool: the card stops waiting for it and says what never got pushed went with it
  expect((await status(a, 'DELETE', `/pools/${poolId}`)).status === 200, `Alex removed ${poolName}`)
  await s.waitForSelector('[data-testid=sandbox-card][data-kept-lost=true][data-state=waiting]')
  const waiting = await footer(s)
  expect(waiting.includes(`${poolName} was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer starts on another pool, from the branch as the repository has it.`),
    `Sam's card says the work went with ${poolName} (while it waits)`)
  expect(!waiting.includes('come back online'), 'and no longer waits for it')
  await s.mouse.move(1, 1); await snap(s, 'continue-pool-removed-waiting')

  // 4. Alex adds another pool: fixer's sandbox starts there from the branch as the repository has it
  await a.goto(BASE); await w.enrolPool()
  await until('fixer\'s new sandbox to start', () => sql(`select count(*) from events where type='SandboxStarted' and stream_id='thread-${n}'`)[0][0] > 0, LONG)
  const [box, newPool] = sql(`select s.id, p.name from sandboxes s join pools p on p.id=s.pool_id where s.thread_id=${n}`)[0]
  expect(newPool !== poolName, `sb-${box} started on ${newPool}`)
  await until('fixer to answer in the new thread', () => sql(`select count(*) from posts where thread_id=${n} and kind='text' and author_id=(select id from members where handle='fixer') and body like '%${MAIN}%'`)[0][0] >= 1, LONG)
  await until('the turn to end', () => sql(`select count(*) from open_turns where thread_id=${n}`)[0][0] === 0, LONG)
  const said = sql(`select body from posts where thread_id=${n} and kind='text' and author_id=(select id from members where handle='fixer') order by id`).map(x => x[0]).join(' / ')
  expect(!said.includes('Round refunds once'), `fixer's newest commit is main's "${MAIN}", not the archived thread's (it went with ${poolName}): "${said}"`)
  await s.waitForSelector('[data-testid=sandbox-card][data-kept-lost=true][data-state=running]')
  expect((await footer(s)).includes(`${poolName} was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer started from the branch as the repository has it.`),
    'Sam\'s card still says so once fixer runs')
  await s.mouse.move(1, 1); await snap(s, 'continue-pool-removed-running')
  console.log('  thread-' + n + ': ' + sql(`select type from events where stream_id='thread-${n}' order by position`).map(e => e[0]).join(', '))
  console.log('\nContinue in a new thread, its kept workspace gone with a removed pool: LIVE CHECK PASSED')
} catch (e) {
  console.error(e)
  for (const [p, name] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}FAIL-${name}.png` }).catch(() => {})
  console.error(w.server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  allowing.forEach(clearInterval)
  await w.cleanup()
  // the removed pool's containers and its kept volume: cleanup only removes what the world's last pool labelled
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${firstKey}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${firstKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
  rmSync(REPOS, { recursive: true, force: true })
}
