// Live check: vectors for cards and documents (docs/build/library.md, slice 7). A real server with sign-in (Dex) and its embedding model on (the
// files from COWORK_LIBRARY__MODELS, ~/.cache/cowork-models unless given, fetched once), a real pool (rootless podman) running a sandbox image of
// current code, and GitHub Copilot as the model provider. Rosa leads Growth and turns its library on (the built-in librarian holds the role).
// fixer, a team agent, resolves two threads with cards that never say "price": "Packaging v3 sign-off" in #pricing (Sam sees it, €12 a seat a
// month) and "Partner seats" in #leads, a private channel only Rosa and fixer are in. Sam asks @librarian in #pricing for the "seat price": its
// cowork_catalogue_search finds the #pricing card by meaning (no card has the word) and never the #leads one. Then Rosa names a version of a
// document "Packaging v3" in #pricing, and Sam's search for "seat price" shows it under Documents, though its words don't match either.
//   COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<a build of current code> PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/library-vectors.mjs
// Build the image first (TAG=… CTX=~/.cache/cowork-sandbox-build-<you> deploy/sandbox/build.sh), and the web app and the runner.
// PORT (default 5886). Screenshots go to docs/screens/library/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, setModels, SANDBOX_IMAGE, openSettings } from './lib.mjs'
import { scratch, until } from '../e2e/scratch.mjs'
import { execFileSync } from 'node:child_process'
import { mkdirSync, readFileSync } from 'node:fs'

const S = scratch('lib7', 5886)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/library/', import.meta.url).pathname).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const LONG = 300000
const PHONE = { width: 390, height: 844 }
const clean = (s) => (s ?? '').replace(/\s+/g, ' ').trim()
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const api = (page, method, path, body) => page.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  return { status: x.status, body: await x.json().catch(() => null) }
}, [method, path, body])
/** Each of dark and light, at the page's size and on a phone. */
async function shots(page, name, { phone = true, prepare } = {}) {
  const size = page.viewportSize()
  for (const [form, viewport] of phone ? [['desktop', size], ['phone', PHONE]] : [['desktop', size]]) {
    await page.setViewportSize(viewport)
    if (prepare) await prepare(form)
    for (const theme of ['dark', 'light']) {
      await page.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme)
      await page.waitForTimeout(400)
      await page.screenshot({ path: `${SHOTS}${name}-${form}-${theme}.png` })
    }
  }
  await page.setViewportSize(size)
}
const handleId = (h) => S.sql(`select id from members where handle='${h}'`)[0][0]
const rssMb = (pid) => Math.round(Number(/VmRSS:\s+(\d+)/.exec(readFileSync(`/proc/${pid}/status`, 'utf8'))[1]) / 1024)
/** Posts `text` in a channel as the page's person, then waits for the thread it starts to end its agent's turn. */
async function giveWork(page, channel, text) {
  const before = S.sql('select coalesce(max(root_id),0) from threads')[0][0]
  const post = await api(page, 'POST', `/channels/${channel}/posts`, { body: text })
  if (post.status !== 200) throw new Error(`FAILED: posting answered ${post.status}`)
  const thread = await until('the thread', () => S.sql(`select root_id from threads where root_id>${before} order by root_id limit 1`)[0]?.[0])
  await until('its turn to end', () => S.sql(`select count(*) from events where type in ('TurnEnded','TurnFailed') and stream_id='thread-${thread}'`)[0][0] >= 1, LONG)
  expect(S.sql(`select count(*) from events where type='TurnFailed' and stream_id='thread-${thread}'`)[0][0] === 0, `thread ${thread}: the turn ended without failing`)
  return thread
}
const cardOf = (thread) => S.sql(`select json_extract(data,'$.cardId') from events where type='CardDrafted' and json_extract(data,'$.source.threadId')=${thread}`)[0]?.[0]

let poolKey = null
const browser = await launch()
const R = await person(browser), M = await person(browser)
const r = R.page, s = M.page
try {
  await S.startServer({ COWORK_LIBRARY__VECTORS: 'on' })
  await until('the embedding model to load', () => /The embedding model \S+ is loaded/.test(S.server.log), 180000)
  ok(`the server loaded its embedding model (RSS ${rssMb(S.server.pid)} MB)`)
  await r.goto(S.BASE); await setUp(r, 'rosa', 'Rosa')
  const code = (await api(r, 'POST', '/invites', {})).body.code
  await s.goto(`${S.BASE}/invite/${code}`); await ssoJoin(s, 'sam', 'Sam'); await s.waitForSelector('[data-channel=general]')
  const sam = handleId('sam')

  // the server's pool and models; Growth with #pricing (Sam sees it) and #leads (private: Rosa and fixer, not Sam, not the librarian)
  await openSettings(r, 'where-agents-run'); await r.click('[data-testid=add-pool]')
  const command = clean(await r.textContent('[data-testid=pool-command]'))
  S.startPool(command.replace(/--slots \d+/, '--slots 3').split(' ').slice(1))
  await r.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 })
  poolKey = (await until('the pool to say its key', () => /labels cowork\.pool=(\S+);/.exec(S.pool.log), 60000))[1]
  await r.keyboard.press('Escape')
  await setModels(r)
  const growth = (await api(r, 'POST', '/projects', { name: 'Growth', about: 'Pricing, packaging and launches', memberIds: [sam], channels: [{ name: 'pricing', kind: 'text' }] })).body.id
  const pricing = S.sql("select id from channels where name='pricing'")[0][0]
  const leads = (await api(r, 'POST', '/channels', { name: 'leads', isPrivate: true, projectId: growth })).body.id
  const builtIn = (await api(r, 'GET', '/agents/built-in')).body.librarian
  const agent = (o) => api(r, 'POST', '/agents', { harnessCommand: 'opencode acp', placement: 'pool', image: SANDBOX_IMAGE, model: 'claude-haiku-4.5', ...o })
  const librarian = (await agent({ handle: 'librarian', displayName: builtIn.displayName, about: builtIn.about, instructions: builtIn.instructions, builtIn: 'librarian' })).body.agentId
  const fixer = (await agent({ handle: 'fixer', displayName: 'fixer', about: 'Settles copy and small product decisions',
    instructions: 'You settle small product decisions for Growth. When a piece of work is done, resolve the thread with cowork_resolve_thread, and give it a card for the library when the project has one.' })).body.agentId
  expect((await api(r, 'PUT', `/projects/${growth}/agents/${fixer}`, { takesWorkFrom: 'members' })).status === 200, 'fixer is enabled in Growth')
  expect((await api(r, 'PUT', `/projects/${growth}/library`, { on: true })).status === 200, 'Rosa turned Growth\'s library on')
  await api(r, 'PUT', `/channels/${leads}/members/${fixer}`)
  ok('Lumen Labs: a pool, GitHub Copilot, Growth (Rosa leads, Sam contributes) with #pricing and the private #leads (Rosa and fixer), its library on, fixer and @librarian')

  // --- 1. fixer resolves two threads with cards about what a seat costs, neither saying "price" ---
  const ask = (title, topics, facts) => `@fixer We settled this today, please write it down: resolve this thread now with cowork_resolve_thread, the outcome titled "${title}", `
    + `and a card for the library with the topics ${topics.map(t => `"${t}"`).join(' and ')} and these facts, word for word, each its own fact: ${facts.map(f => `"${f}"`).join('; ')}. Don't do anything else.`
  const packaging = await giveWork(r, pricing, ask('Packaging v3 sign-off', ['Packaging'], ['The Team plan is €12 a seat a month from 1 February', 'Existing customers keep €10 a seat until renewal']))
  const card1 = cardOf(packaging)
  expect(card1, `fixer drafted a card for "Packaging v3 sign-off" (${card1})`)
  const partners = await giveWork(r, leads, ask('Partner seats', ['Partners'], ['Partners pay €9 a seat a month on yearly plans']))
  const card2 = cardOf(partners)
  expect(card2, `fixer drafted a card for "Partner seats" in the private #leads (${card2})`)
  await until('both cards to have vectors', () => S.sql('select count(*) from catalogue_vectors')[0][0] === 2, 60000)
  const words = S.sql(`select count(*) from catalogue_fts where catalogue_fts match '"seat" "price"*'`)[0][0]
  expect(words === 0, 'both cards have vectors, and neither is found by the words "seat price" alone')

  // --- 2. Sam asks @librarian in #pricing for the seat price: found by meaning, and only what the librarian may see ---
  const asked = await giveWork(s, pricing, '@librarian What is our seat price? Call cowork_catalogue_search with the query "seat price" first. Answer in two sentences.')
  const searches = S.sql(`select json_extract(data,'$.detail.query'), json_extract(data,'$.detail.cards') from events where type='CoworkToolCalled' and stream_id='thread-${asked}' and json_extract(data,'$.tool')='cowork_catalogue_search'`)
  const found = searches.flatMap(x => JSON.parse(x[1] ?? '[]'))
  const answer = S.sql(`select body from posts where thread_id=${asked} and kind='text' and author_id=${librarian} order by id`).map(x => x[0]).join(' ')
  expect(found.includes(card1) && /€\s?12/.test(answer), `@librarian's cowork_catalogue_search (${searches.map(x => `"${x[0]}"`).join(', ')}) found the #pricing card and it answered: ${clean(answer).slice(-240)}`)
  expect(!found.includes(card2) && !/€\s?9/.test(answer), 'the card from #leads, which the librarian isn\'t in, was never found for Sam\'s question')
  await s.goto(`${S.BASE}/c/${pricing}/t/${asked}`)
  await s.waitForSelector('[data-testid=thread-panel]')
  await s.waitForTimeout(1500)
  await shots(s, '11-seat-price-by-meaning', { prepare: () => s.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })

  // --- 3. a named document version, found by meaning on the search page ---
  const thread = (await api(r, 'POST', `/channels/${pricing}/posts`, { body: 'Writing up Packaging v3' })).body.id
  await api(r, 'POST', `/channels/${pricing}/posts`, { body: 'Draft below', threadId: thread })
  const doc = (await api(r, 'POST', `/threads/${thread}/documents`, { title: 'Packaging v3', input: { format: 'markdown', source: { kind: 'cowork' }, text: '# Packaging v3\n\nTeam seats are €12 a month, billed yearly. Existing customers keep €10 until renewal.' } })).body.canvasId
  expect((await api(r, 'POST', `/canvases/${doc}/versions`, { name: 'Ready for sign-off' })).status === 200, 'Rosa named version 1 of "Packaging v3"')
  await until('the document to have a vector', () => S.sql('select count(*) from search_vectors')[0][0] === 1, 60000)
  await s.goto(`${S.BASE}/search?q=${encodeURIComponent('seat price')}`)
  await s.waitForSelector('[data-testid=search-documents]', { timeout: 20000 })
  expect(await s.$(`[data-testid=search-documents] [data-canvas="${doc}"]`) !== null, 'Sam\'s search for "seat price" shows "Packaging v3" under Documents, by meaning')
  await shots(s, '12-search-documents-by-meaning')
  ok(`all done (server RSS ${rssMb(S.server.pid)} MB)`)
} catch (e) {
  console.error(e.message)
  console.error('--- server ---\n' + S.tail(S.server, 30))
  console.error('--- pool ---\n' + S.tail(S.pool, 30))
  await r.screenshot({ path: `${S.DIR}/failed-rosa.png` }).catch(() => {}); await s.screenshot({ path: `${S.DIR}/failed-sam.png` }).catch(() => {})
  process.exitCode = 1
} finally {
  await browser.close()
  await S.stop()
  if (poolKey) {
    for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
    for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
  }
}
