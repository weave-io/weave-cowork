// Live check: a continued thread picks up the archived thread's work that was never pushed (thread archive, slice 5). "fixer commits but doesn't
// push; Rosa archives the thread; Sam continues it; fixer's new sandbox has the commit." The world of connections-world.mjs, with a repository:
// a real pool (rootless podman under gVisor), a real OpenCode in its sandbox, fixer a team agent in Checkout app, whose repository checkout-app
// is a bare repository on this machine (main with src/refunds.ts).
//   1. Rosa asks fixer to change src/refunds.ts and commit it on the thread's branch, without pushing, then resolve the thread. Rosa archives it.
//      Its sandbox stops, and the pool keeps its volume ("… has 1 commit not on main"): the branch exists only there.
//   2. Sam continues it in a new thread, mentioning fixer. fixer gets a new sandbox on the same branch, on the pool with the kept volume, which
//      starts from the kept volume's branch: the new volume's HEAD is the archived thread's commit, and fixer names it from git log.
//   3. The kept volume goes once the new sandbox has started from it (Free a continued thread's kept volume: deleted because continued), and the
//      archived thread's outcome says its commits went on in the thread that continues it.
//   4. The repository itself never got the branch: nothing was pushed.
// Starts its own server (default port 5888). Screenshots go to docs/screens/thread-archive/.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/thread-continue-kept-work.mjs
import { homedir } from 'node:os'
import { execFileSync } from 'node:child_process'
import { mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { ok, expect, SANDBOX_IMAGE } from './lib.mjs'
import { lumenLabsWorld, REFUNDS_TS } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5888)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const DIR = `${homedir()}/.cache/cw-kept-${PORT}`          // short: the pool's sockets live under it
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

const instructions = 'You are fixer, a team agent at Lumen Labs, on the checkout app. Answer in one short sentence. Work in your workspace with your shell and ' +
  'git when asked to. Never push. Use CoWork\'s tools (cowork_resolve_thread, cowork_read_channel) when asked to.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Fixes the checkout app',
  folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' } })
const { BASE, sql, until, a, r, s, snap, podman } = w
const clean = t => (t ?? '').replace(/\s+/g, ' ').trim()
const status = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  return { status: x.status, body: await x.json().catch(() => null) }
}, [method, path, body])
// the pool's name for a sandbox's volume (Pool.ContainerName): cowork-<pool key>-sb-<id>
const key = () => /labels cowork\.pool=(\S+);/.exec(w.pool().log)[1]
const volume = (box) => `cowork-${key()}-sb-${box}`
// what a volume's repository has, read by a throwaway container of the sandbox's image with no network (the files are the sandbox user's)
const inVolume = (box, script) => podman('run', '--rm', '--network', 'none', '--entrypoint', '/bin/sh', '-v', `${volume(box)}:/work:ro`, IMAGE, '-c',
  `export HOME=/tmp; git config --global --add safe.directory /work/repo; cd /work/repo && ${script}`)
// OpenCode's own shell and edit asks in a thread go to whoever started it: they allow them, so the run doesn't stall
const allow = (p) => setInterval(async () => { try { const b = await p.$('[data-testid=ask-card] [data-answer]'); if (b) await b.click() } catch { /* the page moved on */ } }, 1500)
const allowing = [allow(r), allow(s)]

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
  const [firstBox, branch] = sql(`select id, branch from sandboxes where thread_id=${t}`)[0]
  await until('the sandbox to stop (done)', () => ['suspended', 'deleting', 'kept', 'deleted'].includes(sql(`select state from sandboxes where id=${firstBox}`)[0][0]), 60000)
  const committed = inVolume(firstBox, 'git log -1 --format="%H %s"')
  expect(committed.endsWith(' Round refunds once'), `fixer committed on ${branch} in sb-${firstBox}: ${committed}`)
  expect((await status(r, 'POST', `/threads/${t}/archive`)).status === 200, `Rosa archived thread ${t}`)
  await until('the volume to be kept', () => ['kept', 'deleted'].includes(sql(`select state from sandboxes where id=${firstBox}`)[0][0]), 60000)
  const [state, why] = sql(`select state, reason from sandboxes where id=${firstBox}`)[0]
  expect(state === 'kept' && why === `${branch} has 1 commit not on main, so its volume is kept`, `the pool kept sb-${firstBox}'s volume: "${why}"`)
  expect(git(REPOS, '--git-dir', BARE, 'branch', '--list', branch) === '', `${branch} isn't in the repository: the commit is only in the kept volume`)

  // 2. Sam continues it, mentioning fixer: the new sandbox starts the branch from the kept volume's
  await s.goto(`${BASE}/c/${CH}/threads/${t}`); await s.waitForSelector('[data-testid=continue-thread-open]')
  await s.click('[data-testid=continue-thread-open]'); await s.waitForSelector('[data-testid=continue-thread]')
  await s.fill('[data-testid=continue-thread-text]', '@fixer GBP refunds still round per line. Before anything else, run git log -1 --format=%s in your workspace and reply with exactly what it prints.')
  await s.click('[data-testid=continue-thread-send]')
  await until('Sam to land in the new thread', async () => /\/threads\/\d+$/.test(s.url()) && !s.url().endsWith(`/threads/${t}`), 15000)
  const n = Number(s.url().match(/\/threads\/(\d+)$/)[1])
  await until('fixer\'s new sandbox to start', () => sql(`select count(*) from events where type='SandboxStarted' and stream_id='thread-${n}'`)[0][0] > 0, LONG)
  const [box, boxBranch] = sql(`select id, branch from sandboxes where thread_id=${n}`)[0]
  expect(box !== firstBox && boxBranch === branch, `a new sandbox sb-${box} on the archived thread's branch ${boxBranch}`)
  const head = inVolume(box, 'echo "$(git rev-parse --abbrev-ref HEAD) $(git log -1 --format="%H %s")"')
  expect(head === `${branch} ${committed}`, `its workspace starts from the archived thread's commit: ${head}`)
  await until('fixer to answer in the new thread', () => sql(`select count(*) from posts where thread_id=${n} and kind='text' and author_id=(select id from members where handle='fixer') and body like '%Round refunds once%'`)[0][0] >= 1, LONG)
  ok('fixer, asked for its newest commit, answers "Round refunds once"')
  await until('the turn to end', () => sql(`select count(*) from open_turns where thread_id=${n}`)[0][0] === 0, LONG)
  await s.mouse.move(1, 1); await snap(s, 'continue-kept-work')

  // 3. the kept volume goes, now that the commit lives in the new one; the archived thread's outcome says where its branch went on
  await until('the kept volume to be deleted', () => sql(`select state from sandboxes where id=${firstBox}`)[0][0] === 'deleted', 60000)
  const because = sql(`select json_extract(data,'$.because') from events where type='SandboxDeleteRequested' and json_extract(data,'$.sandboxId')=${firstBox} order by position`).map(x => x[0])
  expect(because.join(',') === 'archived,continued', `sb-${firstBox} was asked to go when archived (kept), then once continued: deleted`)
  let gone = false; try { podman('volume', 'exists', volume(firstBox)) } catch { gone = true }
  expect(gone, `the pool no longer has ${volume(firstBox)}`)
  const outcome = JSON.parse(sql(`select meta from posts where thread_id=${t} and kind='outcome' order by id desc limit 1`)[0][0]).branch
  expect(outcome.state === 'kept' && outcome.reason === 'its commits went on in the thread that continues it', `the archived thread's outcome: ${outcome.name} · ${outcome.reason}`)
  await r.goto(`${BASE}/c/${CH}/threads/${t}`); await r.waitForSelector('[data-testid=archived-note]')
  await r.mouse.move(1, 1); await snap(r, 'continue-kept-work-archived-outcome')

  // 4. nothing was pushed: the repository still has only main
  expect(git(REPOS, '--git-dir', BARE, 'branch', '--format=%(refname:short)') === 'main', 'the repository still has only main: nothing was pushed')
  console.log('  thread-' + n + ': ' + sql(`select type from events where stream_id='thread-${n}' order by position`).map(e => e[0]).join(', '))
  console.log('\nContinue in a new thread, with work never pushed: LIVE CHECK PASSED')
} catch (e) {
  console.error(e)
  for (const [p, name] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}FAIL-${name}.png` }).catch(() => {})
  console.error(w.server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  allowing.forEach(clearInterval)
  await w.cleanup()
  rmSync(REPOS, { recursive: true, force: true })
}
