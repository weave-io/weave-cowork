// Live check: cards from agents' own threads (docs/build/library.md, slice 3). A real server with sign-in (Dex), a real pool (rootless podman)
// running a sandbox image of current code, and GitHub Copilot as the model provider. Rosa leads Growth and turns its library on (the built-in
// librarian holds the role). fixer, a team agent, settles two things and resolves each thread with a card through a real harness (OpenCode in
// its sandbox): "Packaging v3 sign-off" in #pricing, which Sam sees, and "Upgrade screen copy" in #upgrades, a private channel Sam isn't in. Rosa
// sees both cards in Growth's Library under Upgrades, marked unconfirmed, and follows one to its thread; Sam sees only the one from #pricing;
// @librarian, asked in #upgrades, finds the card with cowork_catalogue_search.
//   COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<a build of current code> PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/library-cards.mjs
// Build the image first (TAG=… CTX=~/.cache/cowork-sandbox-build-<you> deploy/sandbox/build.sh), and the web app and the runner.
// PORT (default 5885). Screenshots go to docs/screens/library/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, setModels, SANDBOX_IMAGE, openSettings } from './lib.mjs'
import { scratch, until } from '../e2e/scratch.mjs'
import { execFileSync } from 'node:child_process'
import { mkdirSync } from 'node:fs'

const S = scratch('lib3', 5885)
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
/** The card fixer drafted as it resolved `thread`, with its facts' texts. */
function cardOf(thread) {
  const card = S.sql(`select json_extract(data,'$.cardId'), stream_id, json_extract(data,'$.topics') from events where type='CardDrafted' and json_extract(data,'$.source.threadId')=${thread}`)[0]
  if (!card) return null
  const facts = S.sql(`select json_extract(data,'$.text') from events where type='FactRecorded' and json_extract(data,'$.cardId')='${card[0]}'`).map(x => x[0])
  return { id: card[0], stream: card[1], topics: JSON.parse(card[2]), facts }
}
function resolveCall(thread) {
  const calls = S.sql(`select json_extract(data,'$.refused'), json_extract(data,'$.detail') from events where type='CoworkToolCalled' and stream_id='thread-${thread}' and json_extract(data,'$.tool')='cowork_resolve_thread'`)
  return calls.map(c => clean(c[1])).join(' | ')
}

let poolKey = null
const browser = await launch()
const R = await person(browser), M = await person(browser)
const r = R.page, s = M.page
try {
  await S.startServer()
  await r.goto(S.BASE); await setUp(r, 'rosa', 'Rosa')
  const code = (await api(r, 'POST', '/invites', {})).body.code
  await s.goto(`${S.BASE}/invite/${code}`); await ssoJoin(s, 'sam', 'Sam'); await s.waitForSelector('[data-channel=general]')
  const sam = handleId('sam')

  // the server's pool and models; Growth with #pricing (Sam sees it) and #upgrades (private: Rosa, fixer and the librarian)
  await openSettings(r, 'where-agents-run'); await r.click('[data-testid=add-pool]')
  const command = clean(await r.textContent('[data-testid=pool-command]'))
  S.startPool(command.replace(/--slots \d+/, '--slots 3').split(' ').slice(1))           // three threads, one after another; a resolved thread's sandbox may still hold its slot
  await r.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 })
  poolKey = (await until('the pool to say its key', () => /labels cowork\.pool=(\S+);/.exec(S.pool.log), 60000))[1]
  await r.keyboard.press('Escape')
  await setModels(r)
  const growth = (await api(r, 'POST', '/projects', { name: 'Growth', about: 'Pricing, packaging and launches', memberIds: [sam], channels: [{ name: 'pricing', kind: 'text' }] })).body.id
  const pricing = S.sql("select id from channels where name='pricing'")[0][0]
  const upgrades = (await api(r, 'POST', '/channels', { name: 'upgrades', isPrivate: true, projectId: growth })).body.id
  const builtIn = (await api(r, 'GET', '/agents/built-in')).body.librarian
  const agent = (o) => api(r, 'POST', '/agents', { harnessCommand: 'opencode acp', placement: 'pool', image: SANDBOX_IMAGE, model: 'claude-haiku-4.5', ...o })
  const librarian = (await agent({ handle: 'librarian', displayName: builtIn.displayName, about: builtIn.about, instructions: builtIn.instructions, builtIn: 'librarian' })).body.agentId
  const fixer = (await agent({ handle: 'fixer', displayName: 'fixer', about: 'Settles copy and small product decisions',
    instructions: 'You settle small product decisions for Growth. When a piece of work is done, resolve the thread with cowork_resolve_thread, and give it a card for the library when the project has one.' })).body.agentId
  expect((await api(r, 'PUT', `/projects/${growth}/agents/${fixer}`, { takesWorkFrom: 'members' })).status === 200, 'fixer is enabled in Growth')
  expect((await api(r, 'PUT', `/projects/${growth}/library`, { on: true })).status === 200, 'Rosa turned Growth\'s library on')
  for (const m of [fixer, librarian]) await api(r, 'PUT', `/channels/${upgrades}/members/${m}`)
  expect(S.sql(`select holder_id from libraries where project_id=${growth}`)[0][0] === librarian, 'the built-in librarian holds the role in Growth')
  ok('Lumen Labs: a pool, GitHub Copilot, Growth (Rosa leads, Sam contributes) with #pricing and the private #upgrades, its library on, fixer and @librarian')

  // --- 1. fixer settles "Packaging v3 sign-off" in #pricing, resolving it with a card ---
  const ask = (title, topics, facts) => `@fixer We settled this today, please write it down: resolve this thread now with cowork_resolve_thread, the outcome titled "${title}", `
    + `and a card for the library with the topics ${topics.map(t => `"${t}"`).join(' and ')} and these facts, each its own fact: ${facts.map(f => `"${f}"`).join('; ')}. Don't do anything else.`
  const packaging = await giveWork(r, pricing, ask('Packaging v3 sign-off', ['Pricing and packaging', 'Upgrades'],
    ['Team plan is €12 a seat a month from 1 February (holds from 2027-02-01)', 'Existing customers keep €10 until renewal']))
  const card1 = cardOf(packaging)
  expect(card1 && card1.stream === `library-${growth}` && card1.facts.length >= 2 && card1.topics.some(t => /upgrades/i.test(t)),
    `fixer drafted a card for "Packaging v3 sign-off" in library-${growth}: ${JSON.stringify(card1)} (resolve: ${resolveCall(packaging)})`)

  // --- 2. fixer settles "Upgrade screen copy" in the private #upgrades ---
  const copy = await giveWork(r, upgrades, ask('Upgrade screen copy', ['Upgrades'],
    ['The upgrade button says "Move to Team"', 'The headline says "Your team is growing"']))
  const card2 = cardOf(copy)
  expect(card2 && card2.facts.some(f => /Move to Team/.test(f)), `fixer drafted a card for "Upgrade screen copy": ${JSON.stringify(card2)} (resolve: ${resolveCall(copy)})`)

  // --- 3. Rosa opens Growth's Library: Upgrades has both cards, unconfirmed ---
  await r.goto(`${S.BASE}/c/${pricing}`)
  await r.waitForSelector(`[data-testid=sidebar-library][data-project-id="${growth}"]`)
  await r.click(`[data-testid=sidebar-library][data-project-id="${growth}"]`)
  await r.waitForSelector('[data-testid=library-view]')
  await r.click('[data-testid=library-topic][data-topic="Upgrades"]')
  await until('both cards under Upgrades', async () => (await r.$$('[data-testid=library-card]')).length === 2, 30000)
  const rosaTopics = (await r.$$eval('[data-testid=library-topics] [data-testid=library-topic]', els => els.map(e => e.textContent.replace(/\s+/g, ' ').trim())))
  expect(clean(await r.textContent('[data-testid=library-topic-line]')) === '2 cards from 2 channels', `Rosa's Upgrades: "2 cards from 2 channels" (topics: ${rosaTopics.join(', ')})`)
  expect((await r.$$('[data-testid=library-card-unconfirmed]')).length === 2, 'both cards are marked unconfirmed')
  expect((await r.textContent('[data-testid=library-view]')).includes('Move to Team') && (await r.textContent('[data-testid=library-view]')).includes('drafted by fixer as it resolved'),
    'the cards show their facts and that fixer drafted them as it resolved')
  await shots(r, '7-rosa-library-upgrades')

  // --- 4. a card's source opens its thread ---
  await r.click(`[data-card="${card2.id}"] [data-testid=library-card-source]`)
  await r.waitForURL(u => new URL(u).pathname === `/c/${upgrades}/threads/${copy}`)
  await r.waitForSelector('[data-testid=outcome-card], .outcome, [data-kind=outcome]', { timeout: 20000 }).catch(() => {})
  await r.waitForTimeout(1200)
  ok(`the card's source opened "Upgrade screen copy" (/c/${upgrades}/threads/${copy})`)
  await shots(r, '8-card-opens-its-thread')

  // --- 5. Sam: only the card from #pricing; nothing from #upgrades ---
  await s.goto(`${S.BASE}/p/${growth}/library?topic=Upgrades`)
  await s.waitForSelector('[data-testid=library-view]')
  await until('Sam\'s cards', async () => (await s.$$('[data-testid=library-card]')).length >= 1, 30000)
  const samCards = await api(s, 'GET', `/projects/${growth}/library/cards`)
  expect(samCards.body.cards.length === 1 && samCards.body.cards[0].id === card1.id && !(await s.textContent('[data-testid=library-view]')).includes('Move to Team'),
    'Sam sees only "Packaging v3 sign-off": the card from the private #upgrades isn\'t his to see, in the list or the API')
  expect(clean(await s.textContent('[data-testid=library-topic-line]')) === '1 card from 1 channel', 'Sam\'s Upgrades: "1 card from 1 channel"')
  await shots(s, '9-sam-library-upgrades')

  // --- 6. @librarian, asked in #upgrades, finds the card in the catalogue ---
  const asked = await giveWork(r, upgrades, '@librarian What did we settle for the upgrade screen copy? Look in the catalogue first. Answer in two sentences.')
  const search = S.sql(`select json_extract(data,'$.detail.found') from events where type='CoworkToolCalled' and stream_id='thread-${asked}' and json_extract(data,'$.tool')='cowork_catalogue_search'`).map(x => x[0])
  const answer = S.sql(`select body from posts where thread_id=${asked} and kind='text' and author_id=${librarian} order by id`).map(x => x[0]).join(' ')
  expect(search.some(n => n >= 1) && /Move to Team/i.test(answer), `@librarian called cowork_catalogue_search (found: ${search.join(', ')}) and answered: ` + clean(answer).slice(-240))
  expect(S.sql(`select count(*) from thread_agents where thread_id=${asked}`)[0][0] === 1, 'only @librarian works in its thread: the card names fixer without mentioning it')
  await r.goto(`${S.BASE}/c/${upgrades}/t/${asked}`)
  await r.waitForSelector('[data-testid=thread-panel]')
  await r.waitForTimeout(1500)
  await shots(r, '10-librarian-finds-the-card', { phone: false, prepare: () => r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })
  ok('all done')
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
