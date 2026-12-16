// Live check: continue in a new thread (thread archive, slice 5). "Sam continues the archived thread in a new one that links back." The world
// of connections-world.mjs: a real pool, a real OpenCode in its sandbox, fixer a team agent in Checkout app. Rosa asks fixer for one word and
// to resolve the thread, then archives it. Sam can't post in it (409 archived); its note offers Continue in a new thread, whose dialog quotes the
// outcome. Sam continues it mentioning @fixer and lands in the new thread, which shows "Continues …" with an archived pill. fixer starts afresh:
// a new sandbox on the archived thread's branch and a new harness session; it reads the archived thread with cowork_read_channel and answers
// with the word it said there. The archived thread says where it was continued, and stays archived.
// Starts its own server (default port 5887). Screenshots go to docs/screens/thread-archive/.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/thread-continue.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5887)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/thread-archive/', import.meta.url).pathname).replace(/\/?$/, '/')
const DIR = `${homedir()}/.cache/cw-continue-${PORT}`          // short: the pool's sockets live under it
const LONG = 180000

const instructions = 'You are fixer, a team agent at Lumen Labs, on the checkout app. Answer in one short sentence. Use CoWork\'s tools (cowork_resolve_thread, cowork_read_channel) when asked to.'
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
  for (const p of [r, s]) { await p.goto(BASE); await p.click('[data-channel=checkout-app]'); await p.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")') }

  // 1. Rosa asks fixer for one word and to resolve the thread; it does, and she archives it
  await r.fill('[data-testid=composer]', '@fixer Reply with exactly one word, in capitals: ROUNDED. Then call cowork_resolve_thread with the title "Refund totals round once" and a one-line summary.')
  await r.keyboard.press('Enter')
  await until('the thread to be resolved', () => sql("select count(*) from events where type='ThreadResolved'")[0][0] >= 1, LONG)
  await until('the turn to end', () => sql('select count(*) from open_turns')[0][0] === 0 && sql("select count(*) from events where type in ('TurnEnded','TurnFailed')")[0][0] >= 1, LONG)
  const t = sql('select root_id from threads order by root_id limit 1')[0][0]
  const firstBox = sql(`select id, branch from sandboxes where thread_id=${t}`)[0]
  await r.goto(`${BASE}/c/${CH}/threads/${t}`); await r.waitForSelector('[data-testid=done-banner]')
  expect((await status(r, 'POST', `/threads/${t}/archive`)).status === 200, `fixer answered and resolved thread ${t} (sandbox sb-${firstBox[0]} on ${firstBox[1]}); Rosa archived it`)

  // 2. Sam can't post in it; the archived thread's note offers Continue in a new thread
  const refused = await status(s, 'POST', `/channels/${CH}/posts`, { body: 'Is GBP the same?', threadId: t })
  expect(refused.status === 409 && refused.body?.archived === true, `Sam posting in it: ${refused.status} {archived: ${refused.body?.archived}}`)
  await s.goto(`${BASE}/c/${CH}/threads/${t}`); await s.waitForSelector('[data-testid=continue-thread-open]')
  ok(`Sam opens it: "${clean(await s.innerText('[data-testid=archived-note]'))}"`)
  await s.mouse.move(1, 1); await snap(s, 'continue-1-archived-note')

  // 3. Continue in a new thread: the dialog quotes the outcome; Sam mentions @fixer and lands in the new thread
  await s.click('[data-testid=continue-thread-open]'); await s.waitForSelector('[data-testid=continue-thread]')
  const quote = clean(await s.innerText('[data-testid=continue-thread-quote]'))
  expect(quote.includes('Continues “Refund totals round once”') && quote.includes('archived'), `the dialog quotes it: "${quote}"`)
  await s.fill('[data-testid=continue-thread-text]', '@fixer Refunds in GBP round twice again. First call cowork_read_channel for the archived thread this continues, then reply with exactly the one capital word you answered there.')
  await snap(s, 'continue-2-dialog')
  await s.click('[data-testid=continue-thread-send]')
  await until('Sam to land in the new thread', async () => /\/threads\/\d+$/.test(s.url()) && !s.url().endsWith(`/threads/${t}`), 15000)
  const n = Number(s.url().match(/\/threads\/(\d+)$/)[1])
  const started = JSON.parse(sql(`select data from events where type='ThreadStarted' and stream_id='thread-${n}'`)[0][0])
  expect(started.continues === t, `thread-${n} started, continuing thread ${t} (ThreadStarted continues: ${started.continues}, slug ${started.slug})`)
  await s.waitForSelector('[data-testid=continues-card]')
  const card = clean(await s.innerText('[data-testid=continues-card]'))
  expect(card.startsWith('Continues “Refund totals round once”') && await s.locator('[data-testid=continues-card] .status-pill.archived').count() === 1, `the new thread shows "${card}"`)

  // 4. fixer starts afresh: a new sandbox on the archived thread's branch, a new harness session; it reads the archived thread and answers
  await until('fixer\'s new sandbox', () => sql(`select count(*) from sandboxes where thread_id=${n}`)[0][0] === 1, 60000)
  const box = sql(`select id, branch from sandboxes where thread_id=${n}`)[0]
  expect(box[0] !== firstBox[0] && box[1] === firstBox[1], `a new sandbox sb-${box[0]} on the archived thread's branch ${box[1]}`)
  await until('fixer to answer in the new thread', () => sql(`select count(*) from posts where thread_id=${n} and kind='text' and author_id=(select id from members where handle='fixer') and body like '%ROUNDED%'`)[0][0] >= 1, LONG)
  const read = sql(`select body from posts where thread_id=${n} and kind='tool'`).map(([b]) => b).filter(x => /read_channel/i.test(x ?? ''))
  expect(read.length >= 1, `fixer read the archived thread with its tool (${read[0]}) and answered ROUNDED`)
  const prompt = JSON.parse(sql(`select data from events where stream_id='thread-${n}' and type='TurnStarted' order by position limit 1`)[0][0]).prompt
  expect(prompt.includes(`continues-thread="${t}"`) && !prompt.includes('ROUNDED'), 'its first prompt points at the archived thread, and doesn\'t paste it')
  await until('the turn to end', () => sql(`select count(*) from open_turns where thread_id=${n}`)[0][0] === 0, LONG)
  await s.mouse.move(1, 1); await snap(s, 'continue-3-new-thread')
  await phone(s, 'continue-3-new-thread')

  // 5. the archived thread says where it was continued, and stays archived; the card opens it
  await r.goto(`${BASE}/c/${CH}/threads/${t}`); await r.waitForSelector('[data-testid=continued-in]')
  expect(clean(await r.textContent('[data-testid=continued-in]')).startsWith('Continued in “Refunds in GBP round twice again'), `Rosa's archived thread: "${clean(await r.textContent('[data-testid=continued-in]'))}"`)
  expect(sql(`select archived_at is not null from threads where root_id=${t}`)[0][0] === 1 && await r.locator('[data-testid=thread-view] [data-testid=composer]').count() === 0, 'it stays archived, with no composer')
  await r.mouse.move(1, 1); await snap(r, 'continue-4-continued-in')
  await s.click('[data-testid=continues-card]'); await s.waitForSelector('[data-testid=archived-note]')
  expect(s.url().endsWith(`/threads/${t}`), 'Sam clicks "Continues …" and the archived thread opens, read only')
  console.log('  thread-' + n + ': ' + sql(`select type from events where stream_id='thread-${n}' order by position`).map(e => e[0]).join(', '))
  console.log('\nThread archive, slice 5: LIVE CHECK PASSED')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}FAIL-${n}.png` }).catch(() => {})
  console.error(w.server.log.split('\n').filter(l => /fail|error|exception/i.test(l)).slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await w.cleanup()
}
