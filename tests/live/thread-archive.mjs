// Live check: archive a thread (thread archive, slice 3). "Rosa archives her done thread: it leaves the list for Archived, fixer leaves, the
// volume goes, and search still finds it." The world of connections-world.mjs: a real pool, a real OpenCode in its sandbox, fixer a team agent
// in Checkout app. Rosa asks fixer for one word and to resolve the thread. Sam, who neither started it nor leads, sees the done banner without
// Archive; Rosa archives it from the banner's dialog. Sam sees it leave the list for Archived (live), opens it from there read only, and
// can't post in it (409 archived). Once the sandbox has stopped (idle), its volume is deleted (because archived). Search finds it, archived.
// Starts its own server (default port 5886). Screenshots go to docs/screens/thread-archive/.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/thread-archive.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5886)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const DIR = `${homedir()}/.cache/cw-archive-${PORT}`          // short: the pool's sockets live under it
const LONG = 180000

const instructions = 'You are fixer, a team agent at Lumen Labs, on the checkout app. Answer in one short sentence. Use CoWork\'s tools (cowork_resolve_thread) when asked to.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Fixes the checkout app' })
const { BASE, sql, until, a, r, s, api, snap } = w
const clean = t => (t ?? '').replace(/\s+/g, ' ').trim()
const status = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  return { status: x.status, body: await x.json().catch(() => null) }
}, [method, path, body])
const phone = async (p, name) => {
  const ctx = await w.browser.newContext({ viewport: { width: 390, height: 844 }, storageState: await p.context().storageState() })
  const ph = await ctx.newPage()
  for (const theme of ['dark', 'light']) {
    await ph.goto(p.url()); await ph.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme)
    await ph.reload(); await ph.waitForTimeout(1500); await ph.screenshot({ path: `${SHOTS}${name}-phone-${theme}.png` })
  }
  await ctx.close(); ok(`phone screenshots of ${name}`)
}

try {
  const CH = w.channelId
  const ids = Object.fromEntries(sql('select handle, id from members').map(([h, id]) => [h, id]))
  await api(a, 'PUT', '/settings/sandboxes', { idleSeconds: 20 })          // the sandbox stops soon after its turn (slice 1 stops a done one at once)
  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  // 1. Rosa asks fixer for one word and to resolve the thread; it does
  await r.fill('[data-testid=composer]', '@fixer Reply with exactly one word, in capitals: ROUNDED. Then call cowork_resolve_thread with the title "Refund totals round once" and a one-line summary.')
  await r.keyboard.press('Enter')
  await until('the thread to be resolved', () => sql("select count(*) from events where type='ThreadResolved'")[0][0] >= 1, LONG)
  await until('the turn to end', () => sql('select count(*) from open_turns')[0][0] === 0 && sql("select count(*) from events where type in ('TurnEnded','TurnFailed')")[0][0] >= 1, LONG)
  const t = sql('select root_id from threads order by root_id limit 1')[0][0]
  ok(`fixer (a team agent, its sandbox on the pool) answered and resolved thread ${t}`)

  // 2. Sam opens it: done, with the day it's archived unless someone replies, but no Archive (he neither started it nor leads)
  await s.goto(`${BASE}/c/${CH}/threads/${t}`); await s.waitForSelector('[data-testid=done-banner]')
  expect(/Done\. Archived on \w{3} \d{1,2} unless someone replies\./.test(clean(await s.textContent('[data-testid=done-banner]'))) && await s.locator('[data-testid=archive-thread]').count() === 0,
    `Sam sees "${clean(await s.textContent('[data-testid=done-banner]'))}", without Archive`)
  expect((await status(s, 'POST', `/threads/${t}/archive`)).status === 403, 'Sam archiving it anyway: 403')

  // 3. Rosa, who started it, archives it from the banner; the dialog says what goes and what stays
  await r.goto(`${BASE}/c/${CH}/threads/${t}`); await r.waitForSelector('[data-testid=archive-thread]')
  await r.mouse.move(1, 1); await snap(r, 'archive-1-done-banner')
  await r.click('[data-testid=archive-thread]'); await r.waitForSelector('[data-testid=archive-dialog]')
  const frees = clean(await r.textContent('[data-testid=archive-frees]'))
  expect(/@fixer leaves the thread\. Its workspace on \S+ is deleted; its branch is kept if it has changes\./.test(frees), `the dialog says what goes: "${frees}"`)
  await snap(r, 'archive-2-dialog')
  await r.click('[data-testid=archive-confirm]')
  await r.waitForSelector('[data-testid=archived-note]')
  const archived = sql(`select actor_id, data from events where type='ThreadArchived' and stream_id='thread-${t}'`)
  expect(archived.length === 1 && archived[0][0] === ids.rosa && JSON.parse(archived[0][1]).why === 'person', `thread-${t} has ThreadArchived by Rosa, a person: ${archived[0]?.[1]}`)
  expect(await r.locator('[data-testid=thread-view] [data-testid=composer]').count() === 0 && clean(await r.textContent('[data-testid=archived-line]')).startsWith('Rosa archived this thread. fixer left.'),
    'Rosa\'s thread has no composer: "Archived. Its history stays here and in search.", and a line says she archived it and fixer left')
  expect(await r.locator('[data-testid=thread-archived-pill]').count() === 1 && await r.locator('[data-testid=reopen]').count() === 0, 'its header says archived, and its outcome offers no Reopen')
  expect(sql(`select state from tasks where thread_id=${t}`)[0][0] === 'over', "fixer's task is over")
  await r.mouse.move(1, 1); await snap(r, 'archive-3-archived')

  // 4. Sam's list: the thread has left it, live, for an Archived row; it opens the channel's archived threads, and the thread, read only
  await s.goto(`${BASE}/c/${CH}`)
  await until('Sam\'s list to show Archived', async () => await s.locator('[data-testid=archived-threads][data-count="1"]').count() === 1, 15000)
  expect(await s.locator(`[data-testid=thread-row][data-thread="${t}"]`).count() === 0, 'Sam\'s list: the thread is gone, and "Archived 1" is under #checkout-app')
  await s.click('[data-testid=archived-threads]'); await s.waitForSelector(`[data-testid=threads-row][data-thread="${t}"]`)
  expect(clean(await s.textContent('[data-testid=threads-row-archived]')).startsWith('archived by Rosa'), 'the Archived list shows it, "archived by Rosa"')
  await s.mouse.move(1, 1); await snap(s, 'archive-4-archived-list')
  await s.click(`[data-testid=threads-row][data-thread="${t}"]`); await s.waitForSelector('[data-testid=archived-note]')
  expect(await s.locator('[data-testid=outcome-card]').count() === 1 && /ROUNDED/.test(await s.textContent('[data-testid=thread-view]')), 'Sam opens it: every post and the outcome are there, with no composer')
  const refused = await status(s, 'POST', `/channels/${CH}/posts`, { body: 'Does this cover partial refunds?', threadId: t })
  expect(refused.status === 409 && refused.body?.archived === true, `Sam posting in it anyway: ${refused.status} {archived: ${refused.body?.archived}}`)
  await phone(s, 'archive-5-archived-thread')

  // 5. the sandbox's volume goes once it has stopped (the branch stays if it has changes)
  const box = sql(`select id from sandboxes where thread_id=${t}`)[0][0]
  await until('the sandbox to stop', () => ['suspended', 'deleting', 'deleted', 'kept'].includes(sql(`select state from sandboxes where id=${box}`)[0][0]), 120000)
  await until('the volume to be deleted', () => ['deleted', 'kept'].includes(sql(`select state from sandboxes where id=${box}`)[0][0]), 60000)
  const asked = sql(`select data from events where type='SandboxDeleteRequested' and stream_id='thread-${t}'`)
  expect(asked.length === 1 && JSON.parse(asked[0][0]).because === 'archived', `sb-${box}: SandboxDeleteRequested because archived, and the pool says ${sql(`select state from sandboxes where id=${box}`)[0][0]}`)

  // 6. search still finds it, marked archived
  await s.goto(`${BASE}/search?q=${encodeURIComponent('Refund totals')}`)
  await s.waitForSelector('[data-testid=search-archived]')
  ok('Sam searches "Refund totals": the outcome is found, marked archived')
  await s.mouse.move(1, 1); await snap(s, 'archive-6-search')
  console.log('  thread-' + t + ': ' + sql(`select type from events where stream_id='thread-${t}' order by position`).map(e => e[0]).join(', '))
  console.log('\nThread archive, slice 3: LIVE CHECK PASSED')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}FAIL-${n}.png` }).catch(() => {})
  console.error(w.server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await w.cleanup()
}
