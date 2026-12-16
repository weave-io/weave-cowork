// Live check: withdraw and correct cards (docs/build/library.md, slice 6). A real server with sign-in (Dex), a real pool (rootless podman) running
// a sandbox image of current code, and GitHub Copilot as the model provider. Rosa leads Growth (its library on); Alex and Sam are in it. In
// #pricing, Rosa and Alex sign off Packaging v3 and Rosa asks fixer, a team agent, to resolve the thread with a card whose first fact cites Alex's
// price post;
// in the private #upgrades (Rosa, fixer), fixer resolves "Upgrade screen copy" with a card. Alex redacts his post: the card is gone from Rosa's
// Library within a second (the API and the screen), with a banner, and none of the fact's words are left. Rosa corrects a fact on the other card,
// which then says "corrected by Rosa"; Sam, who can't see #upgrades, gets no Correct button and a 403. Last, one fact is aged in the scratch
// database (six months can't pass in a live check) and the server restarted, so Flag stale facts flags it on start. Filing rounds run every 30 s
// here: after the redaction the thread waits to be filed again, and the next round refiles it, which the banner then says.
//   COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<a build of current code> PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/library-withdraw.mjs
// Build the image first (TAG=… CTX=~/.cache/cowork-sandbox-build-<you> deploy/sandbox/build.sh), and the web app and the runner.
// PORT (default 5886). Screenshots go to docs/screens/library/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, ssoSignIn, setModels, SANDBOX_IMAGE, openSettings } from './lib.mjs'
import { scratch, until } from '../e2e/scratch.mjs'
import { execFileSync } from 'node:child_process'
import { mkdirSync } from 'node:fs'

const S = scratch('lib6', 5886)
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
const turnsEnded = (thread) => S.sql(`select count(*) from events where type in ('TurnEnded','TurnFailed') and stream_id='thread-${thread}'`)[0][0]
/** Posts `text` as the page's person (in `thread`, or starting one), then waits for the thread's agent to end one more turn. */
async function say(page, channel, text, thread) {
  const before = S.sql('select coalesce(max(root_id),0) from threads')[0][0]
  const turns = thread ? turnsEnded(thread) : 0
  const post = await api(page, 'POST', `/channels/${channel}/posts`, { body: text, threadId: thread })
  if (post.status !== 200) throw new Error(`FAILED: posting answered ${post.status}`)
  const t = thread ?? await until('the thread', () => S.sql(`select root_id from threads where root_id>${before} order by root_id limit 1`)[0]?.[0])
  await until('its turn to end', () => turnsEnded(t) > turns, LONG)
  expect(S.sql(`select count(*) from events where type='TurnFailed' and stream_id='thread-${t}'`)[0][0] === 0, `thread ${t}: the turn ended without failing`)
  return { thread: t, post: post.body.id }
}
/** The card fixer drafted as it resolved `thread`: its id, and its facts with the posts each cites. */
function cardOf(thread) {
  const card = S.sql(`select json_extract(data,'$.cardId') from events where type='CardDrafted' and json_extract(data,'$.source.threadId')=${thread} order by position desc`)[0]
  if (!card) return null
  const facts = S.sql(`select json_extract(data,'$.factId'), json_extract(data,'$.text'), json_extract(data,'$.posts') from events where type='FactRecorded' and json_extract(data,'$.cardId')='${card[0]}' order by position`)
    .map(([id, text, posts]) => ({ id, text, posts: JSON.parse(posts) }))
  return { id: card[0], facts }
}
const resolveCall = (thread) => S.sql(`select json_extract(data,'$.detail') from events where type='CoworkToolCalled' and stream_id='thread-${thread}' and json_extract(data,'$.tool')='cowork_resolve_thread'`).map(c => clean(c[0])).join(' | ')
/** A write to the scratch database (sql() only reads). */
const write = (q) => execFileSync('python3', ['-I', '-c', 'import sqlite3,sys;c=sqlite3.connect(sys.argv[1]);c.execute(sys.argv[2]);c.commit()', S.DB, q])
async function openLibrary(page, growth, topic) {
  await page.goto(`${S.BASE}/p/${growth}/library?topic=${encodeURIComponent(topic)}`)
  await page.waitForSelector('[data-testid=library-view]')
}

let poolKey = null
const browser = await launch()
const R = await person(browser), A = await person(browser), M = await person(browser)
const r = R.page, a = A.page, s = M.page
try {
  await S.startServer({ COWORK_FILING_ROUND_SECONDS: '30' })
  await r.goto(S.BASE); await setUp(r, 'rosa', 'Rosa')
  for (const [page, handle, name] of [[a, 'alex', 'Alex'], [s, 'sam', 'Sam']]) {
    const code = (await api(r, 'POST', '/invites', {})).body.code
    await page.goto(`${S.BASE}/invite/${code}`); await ssoJoin(page, handle, name); await page.waitForSelector('[data-channel=general]')
  }
  const alex = handleId('alex'), sam = handleId('sam')

  await openSettings(r, 'where-agents-run'); await r.click('[data-testid=add-pool]')
  const command = clean(await r.textContent('[data-testid=pool-command]'))
  S.startPool(command.replace(/--slots \d+/, '--slots 3').split(' ').slice(1))
  await r.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 })
  poolKey = (await until('the pool to say its key', () => /labels cowork\.pool=(\S+);/.exec(S.pool.log), 60000))[1]
  await r.keyboard.press('Escape')
  await setModels(r)
  const growth = (await api(r, 'POST', '/projects', { name: 'Growth', about: 'Pricing, packaging and launches', memberIds: [alex, sam], channels: [{ name: 'pricing', kind: 'text' }] })).body.id
  const pricing = S.sql("select id from channels where name='pricing'")[0][0]
  const upgrades = (await api(r, 'POST', '/channels', { name: 'upgrades', isPrivate: true, projectId: growth })).body.id
  const builtIn = (await api(r, 'GET', '/agents/built-in')).body.librarian
  const agent = (o) => api(r, 'POST', '/agents', { harnessCommand: 'opencode acp', placement: 'pool', image: SANDBOX_IMAGE, model: 'claude-haiku-4.5', ...o })
  const librarian = (await agent({ handle: 'librarian', displayName: builtIn.displayName, about: builtIn.about, instructions: builtIn.instructions, builtIn: 'librarian' })).body.agentId
  const fixer = (await agent({ handle: 'fixer', displayName: 'fixer', about: 'Settles copy and small product decisions',
    instructions: 'You settle small product decisions for Growth. Do exactly what you are asked, briefly. When asked to write something down, resolve the thread with cowork_resolve_thread and give it the card for the library you were asked for.' })).body.agentId
  expect((await api(r, 'PUT', `/projects/${growth}/agents/${fixer}`, { takesWorkFrom: 'members' })).status === 200, 'fixer is enabled in Growth')
  expect((await api(r, 'PUT', `/projects/${growth}/library`, { on: true })).status === 200, 'Rosa turned Growth\'s library on')
  for (const m of [fixer, librarian]) await api(r, 'PUT', `/channels/${upgrades}/members/${m}`)
  ok('Lumen Labs: a pool, GitHub Copilot, Growth (Rosa leads; Alex and Sam) with #pricing and the private #upgrades (Rosa, fixer), its library on')

  // --- 1. "Packaging v3 sign-off" in #pricing: Rosa opens it, Alex says the price, fixer files a card whose first fact cites Alex's post ---
  const t1 = (await api(r, 'POST', `/channels/${pricing}/posts`, { body: 'Packaging v3 sign-off: existing customers keep €10 until renewal. Alex, the new price?' })).body.id
  const price = (await api(a, 'POST', `/channels/${pricing}/posts`, { body: 'Team is €12 a seat a month from 1 February.', threadId: t1 })).body.id
  expect(!!t1 && !!price, `Rosa and Alex talk in a thread in #pricing (post ${t1}, Alex's price ${price})`)
  await say(r, pricing, `@fixer Please write this down now: resolve this thread with cowork_resolve_thread, the outcome titled "Packaging v3 sign-off", and a card for the library with the topics "Pricing and packaging" and "Upgrades" and exactly these two facts: `
    + `{ "text": "Team is €12 a seat a month from 1 February", "holdsFrom": "2027-02-01", "posts": [${price}] } and { "text": "Existing customers keep €10 until renewal", "posts": [${t1}] }. Don't do anything else.`, t1)
  const card1 = cardOf(t1)
  expect(card1 && card1.facts.some(f => f.posts.includes(price) && /€12/.test(f.text)), `fixer filed "Packaging v3 sign-off" with a fact citing Alex's post ${price}: ${JSON.stringify(card1)} (resolve: ${resolveCall(t1)})`)

  // --- 2. "Upgrade screen copy" in the private #upgrades ---
  const t2 = (await say(r, upgrades, '@fixer We settled this today, please write it down: resolve this thread now with cowork_resolve_thread, the outcome titled "Upgrade screen copy", '
    + 'and a card for the library with the topic "Upgrades" and these facts, each its own fact: "The upgrade button says Move to Team"; "The headline says Your team is growing". Don\'t do anything else.')).thread
  const card2 = cardOf(t2)
  expect(card2 && card2.facts.length >= 2, `fixer filed "Upgrade screen copy": ${JSON.stringify(card2)} (resolve: ${resolveCall(t2)})`)

  await openLibrary(r, growth, 'Upgrades')
  await until('both cards under Upgrades', async () => (await r.$$('[data-testid=library-card]')).length === 2, 30000)
  ok('Rosa sees both cards under Upgrades')

  // --- 3. Alex redacts his price post: the card is gone within a second, in the API and on Rosa's screen ---
  const t0 = Date.now()
  const redact = await api(a, 'POST', `/posts/${price}/redact`)
  expect(redact.status === 200, 'Alex redacted his post')
  let apiGone = null, screenGone = null
  await until('the card to leave Rosa\'s API', async () => {
    const cards = (await api(r, 'GET', `/projects/${growth}/library/cards`)).body.cards
    if (!cards.some(k => k.id === card1.id)) apiGone ??= Date.now() - t0
    return apiGone !== null
  }, 5000)
  await until('the card to leave Rosa\'s screen and the banner to show', async () => {
    const gone = !(await r.$(`[data-card="${card1.id}"]`)) && !!(await r.$('[data-testid=library-withdrawn]'))
    if (gone) screenGone ??= Date.now() - t0
    return gone
  }, 5000)
  const server = S.sql(`select (select occurred_at from events where type='CardWithdrawn') - (select occurred_at from events where type='MessageRedacted')`)[0][0]
  expect(apiGone < 1000 && screenGone < 1000, `the card was withdrawn within a second: gone from Rosa's API ${apiGone} ms and her screen ${screenGone} ms after the redaction; CardWithdrawn ${server} ms after MessageRedacted`)
  const banner = clean(await r.textContent('[data-testid=library-withdrawn]'))
  expect(/^A post in Packaging v3 sign-off was redacted at \d\d:\d\d, so its card was withdrawn\. 1 fact came only from that post and is gone\.$/.test(banner), `the banner: "${banner}"`)
  const words = S.sql("select count(*) from events where type in ('FactRecorded','CardCorrected') and data like '%€12%'")[0][0]
    + S.sql("select count(*) from catalogue_facts where text like '%€12%'")[0][0] + S.sql("select count(*) from catalogue_fts where facts like '%€12%'")[0][0]
  expect(words === 0 && !(await r.textContent('[data-testid=library-view]')).includes('€12'), 'none of the redacted fact\'s words are left: not in its events, the catalogue, its words or the screen')
  await shots(r, '11-redaction-withdraws')

  // --- 3b. the withdrawn card's thread waits in the filing queue again; the next round files it without the redacted post, and the banner says so ---
  await until('the thread to be filed again', () => ['filed', 'confirmed'].includes(S.sql(`select state from filing_queue where kind='thread' and ref_id=${t1}`)[0]?.[0]), 300000)
  await openLibrary(r, growth, 'Upgrades')
  await until('the banner to say it was refiled', async () => !!(await r.$('[data-testid=library-withdrawn-refiled]')), 30000)
  const citing = S.sql(`select count(*) from library_fact_posts fp join library_cards c on c.card_id=fp.card_id where fp.post_id=${price} and c.withdrawn=0`)[0][0]
  expect(citing === 0, `the thread was filed again, and no fact cites the redacted post; the banner says "${clean(await r.textContent('[data-testid=library-withdrawn]'))}"`)
  await shots(r, '21-withdrawn-card-refiled')

  // --- 4. Rosa corrects a fact on "Upgrade screen copy" ---
  const button = card2.facts.find(f => /Move to Team/i.test(f.text))
  expect(!!button, `the card has the button's fact: ${JSON.stringify(card2.facts)}`)
  await r.click(`[data-card="${card2.id}"] [data-testid=library-correct]`)
  await r.waitForSelector('[data-testid=library-correct-form]')
  const index = card2.facts.findIndex(f => f.id === button.id)
  await r.locator('[data-testid=library-correct-text]').nth(index).fill('The upgrade button says "Upgrade to Team"')
  await shots(r, '12-correct-a-card', { phone: false })
  await r.click('[data-testid=library-correct-save]')
  await until('the corrected card', async () => !(await r.$('[data-testid=library-correct-form]')) && clean(await r.textContent(`[data-card="${card2.id}"]`)).includes('Upgrade to Team'), 10000)
  const line = clean(await r.textContent(`[data-card="${card2.id}"] [data-testid=library-card-line]`))
  expect(line.endsWith('corrected by Rosa'), `the card says who corrected it: "${line}"`)
  expect(S.sql(`select actor_id from events where type='CardCorrected'`)[0][0] === handleId('rosa'), 'CardCorrected is Rosa\'s')
  await shots(r, '13-corrected-card')

  // --- 5. Sam doesn't see #upgrades: no card, no Correct, and the API refuses ---
  await openLibrary(s, growth, 'Upgrades')
  await s.waitForTimeout(1000)
  // (the refiled "Packaging v3 sign-off" is from #pricing, which Sam sees, so he may correct that one)
  expect(!(await s.$(`[data-card="${card2.id}"]`)), 'Sam sees no card from #upgrades, so no Correct button on it')
  const refused = await api(s, 'POST', `/projects/${growth}/library/cards/${card2.id}/corrections`, { facts: [{ factId: button.id, text: 'The upgrade button says Buy' }] })
  expect(refused.status === 403, `Sam's correction is refused: ${refused.status} ${JSON.stringify(refused.body)}`)

  // --- 6. a fact nobody has touched in six months: aged by hand, flagged when the server starts ---
  const other = card2.facts.find(f => f.id !== button.id)
  await S.stopServer()
  write(`update library_facts set touched_at = touched_at - ${200 * 24 * 3600 * 1000} where fact_id='${other.id}'`)
  await S.startServer({ COWORK_FILING_ROUND_SECONDS: '30' })
  await until('Flag stale facts to flag it', () => S.sql("select count(*) from events where type='FactFlagged'")[0][0] === 1, 30000)
  await openLibrary(r, growth, 'Upgrades')
  if (!(await r.$('[data-testid=library-view]'))) { await ssoSignIn(r, 'rosa'); await openLibrary(r, growth, 'Upgrades') }
  await until('the flagged fact', async () => !!(await r.$('[data-testid=library-fact-flagged]')), 15000)
  expect(clean(await r.textContent('[data-testid=library-fact-flagged]')) === 'possibly out of date', 'the fact nobody touched in six months is "possibly out of date"')
  await shots(r, '14-flagged-fact')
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
