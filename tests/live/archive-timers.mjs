// Live check: the archive timers (thread archive, slice 4). "A thread done 7 days ago, and one quiet for 30 days, archive themselves", with the
// times short: Alex sets "Archive a done thread after" to 20 seconds in Sandboxes, and the server runs with COWORK_ARCHIVE_QUIET_SECONDS=45. The
// world of connections-world.mjs: a real pool, a real OpenCode in its sandbox, fixer a team agent in Checkout app. Rosa asks fixer two things:
// one it answers without resolving (quiet), one it resolves (done). Nobody archives either: CoWork does, each line saying which rule did it, the
// done one's volume is deleted (because archived), and Sam's list moves both to Archived.
// Starts its own server (default port 5887). Screenshots go to docs/screens/thread-archive/.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/archive-timers.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5887)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const DIR = `${homedir()}/.cache/cw-timers-${PORT}`          // short: the pool's sockets live under it
const LONG = 180000, DONE = 20, QUIET = 45

const instructions = 'You are fixer, a team agent at Lumen Labs, on the checkout app. Answer in one short sentence. Use CoWork\'s tools (cowork_resolve_thread) only when asked to.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Fixes the checkout app', env: { COWORK_ARCHIVE_QUIET_SECONDS: String(QUIET) } })
const { BASE, sql, until, a, r, s, snap } = w
const clean = t => (t ?? '').replace(/\s+/g, ' ').trim()
const archivedEvent = t => sql(`select actor_id, data from events where type='ThreadArchived' and stream_id='thread-${t}'`)

try {
  const CH = w.channelId

  // 1. Alex: Where agents run › Sandboxes, "Archive a done thread after" 20 seconds (and idle 20 seconds)
  await a.goto(`${BASE}/settings/where-agents-run`); await a.waitForSelector('[data-testid=settings-sandboxes] [name=archiveDoneSeconds]')
  await a.fill('[name=idleSeconds]', '20'); await a.fill('[name=archiveDoneSeconds]', String(DONE))
  await a.click('[data-testid=save-idle]'); await a.waitForSelector('[data-testid=idle-saved]')
  expect(sql("select value from settings where key='sandbox_retention_seconds'")[0][0] === String(DONE), `Sandboxes: "Archive a done thread after" ${DONE} seconds, stored as sandbox_retention_seconds`)
  await a.locator('[data-testid=settings-sandboxes]').scrollIntoViewIfNeeded(); await a.mouse.move(1, 1); await snap(a, 'timers-1-setting')

  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  // 2. Rosa asks fixer something it answers without resolving: nobody resolves that thread
  await r.fill('[data-testid=composer]', '@fixer Reply with exactly one word, in capitals: RECEIPTS. Do not resolve the thread.')
  await r.keyboard.press('Enter')
  await until('the quiet thread to start', () => sql('select count(*) from threads')[0][0] >= 1, LONG)
  const quiet = sql('select root_id from threads order by root_id limit 1')[0][0]

  // 3. and something it answers and resolves
  await r.fill('[data-testid=composer]', '@fixer Reply with exactly one word, in capitals: ROUNDED. Then call cowork_resolve_thread with the title "Refund totals round once" and a one-line summary.')
  await r.keyboard.press('Enter')
  await until('the done thread to be resolved', () => sql("select count(*) from events where type='ThreadResolved'")[0][0] >= 1, LONG)
  const done = sql("select json_extract(data,'$.postId'), stream_id from events where type='ThreadResolved'")[0][1].slice('thread-'.length) * 1
  expect(done !== quiet && sql(`select resolved_at from threads where root_id=${quiet}`)[0][0] === null, `fixer answered thread ${quiet} without resolving it, and resolved thread ${done}`)

  // 4. nobody archives either: CoWork does, the done one 20 s after it was done, the quiet one 45 s after its last post
  await until('the done thread to archive itself', () => archivedEvent(done).length === 1, (DONE + 60) * 1000)
  const d = JSON.parse(archivedEvent(done)[0][1])
  expect(archivedEvent(done)[0][0] === null && d.why === 'done' && d.after === DONE, `thread-${done}: ThreadArchived by CoWork (no actor), why done, after ${d.after} s`)
  await until('the quiet thread to archive itself', () => archivedEvent(quiet).length === 1, (QUIET + 120) * 1000)
  const q = JSON.parse(archivedEvent(quiet)[0][1])
  expect(archivedEvent(quiet)[0][0] === null && q.why === 'quiet' && q.after === QUIET, `thread-${quiet}: ThreadArchived by CoWork, why quiet, after ${q.after} s`)
  const lastPost = sql(`select max(created_at) from posts where (thread_id=${quiet} or id=${quiet}) and kind='text'`)[0][0]
  const at = sql(`select occurred_at from events where type='ThreadArchived' and stream_id='thread-${quiet}'`)[0][0]
  expect(at - lastPost >= QUIET * 1000, `the quiet thread archived ${Math.round((at - lastPost) / 1000)} s after its last post (at least ${QUIET})`)

  // 5. each thread's line says which rule archived it
  await r.goto(`${BASE}/c/${CH}/threads/${done}`); await r.waitForSelector('[data-testid=archived-line]')
  const doneLine = clean(await r.textContent('[data-testid=archived-line]'))
  expect(doneLine.startsWith(`Archived ${DONE} seconds after it was done. fixer left.`), `the done thread says "${doneLine}"`)
  await r.mouse.move(1, 1); await snap(r, 'timers-2-done-archived')
  await r.goto(`${BASE}/c/${CH}/threads/${quiet}`); await r.waitForSelector('[data-testid=archived-line]')
  const quietLine = clean(await r.textContent('[data-testid=archived-line]'))
  expect(quietLine.startsWith(`Archived after ${QUIET} seconds without a post. fixer left.`) && await r.locator('[data-testid=archived-note]').count() === 1,
    `the quiet thread says "${quietLine}", and has no composer`)
  await r.mouse.move(1, 1); await snap(r, 'timers-3-quiet-archived')

  // 6. Sam's list: both left it for Archived
  await s.goto(`${BASE}/c/${CH}`)
  await until('Sam\'s list to show Archived 2', async () => await s.locator('[data-testid=archived-threads][data-count="2"]').count() === 1, 15000)
  await s.click('[data-testid=archived-threads]'); await s.waitForSelector(`[data-testid=threads-row][data-thread="${quiet}"]`)
  ok('Sam\'s list: both threads left it, under "Archived 2"')
  await s.mouse.move(1, 1); await snap(s, 'timers-4-archived-list')

  // 7. the done thread's volume goes (Retire an archived thread's sandbox), once its sandbox has stopped
  const box = sql(`select id from sandboxes where thread_id=${done}`)[0][0]
  await until('the done thread\'s volume to be deleted', () => ['deleted', 'kept'].includes(sql(`select state from sandboxes where id=${box}`)[0][0]), 120000)
  const asked = sql(`select data from events where type='SandboxDeleteRequested' and stream_id='thread-${done}'`)
  expect(asked.length === 1 && JSON.parse(asked[0][0]).because === 'archived', `sb-${box}: SandboxDeleteRequested because archived, and the pool says ${sql(`select state from sandboxes where id=${box}`)[0][0]}`)
  for (const t of [done, quiet]) console.log('  thread-' + t + ': ' + sql(`select type from events where stream_id='thread-${t}' order by position`).map(e => e[0]).join(', '))
  console.log('\nThread archive, slice 4: LIVE CHECK PASSED')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}FAIL-timers-${n}.png` }).catch(() => {})
  console.error(w.server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await w.cleanup()
}
