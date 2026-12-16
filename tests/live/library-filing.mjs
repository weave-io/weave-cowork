// Live check: the librarian files and confirms cards in filing rounds, and answers from the catalogue (docs/build/library.md, slices 4 and 5).
// A real server with sign-in (Dex), a real pool (rootless podman) running a sandbox image of current code, and GitHub Copilot as the model
// provider; filing rounds every 30 s instead of every hour (COWORK_FILING_ROUND_SECONDS). Rosa leads Growth and turns its library on (the
// built-in librarian holds the role). Growth has #pricing (public) and #upgrades (private: Rosa, fixer and the librarian). Rosa and Sam settle
// "Packaging for launch" (€10) in #pricing and Rosa archives it; Rosa settles "Upgrade screen, first copy" ("Upgrade now") in #upgrades. A
// public round, in Growth's library channel, files the first; a round in #upgrades files the second; neither says anything of the other's.
// Then fixer resolves "Upgrade screen copy" in #upgrades with a card ("Move to Team"), and Rosa and Sam sign off "Packaging v3" (€12 from
// 1 February) in #pricing: the #upgrades round confirms fixer's draft (its fact replacing "Upgrade now") and the public round files the sign-off
// (€12 replacing €10). Sam's Filing tab shows the public rounds only. The topic page shows €12 first and €10 struck through below it. Sam asks
// @librarian in #checkout-app (another project) for the latest on pricing and gets €12, what it replaced and where it was decided.
//   COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<a build of current code> PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/library-filing.mjs
// Build the image first (TAG=… CTX=~/.cache/cowork-sandbox-build-<you> deploy/sandbox/build.sh), and the web app and the runner.
// PORT (default 5886). Screenshots go to docs/screens/library/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, setModels, SANDBOX_IMAGE, openSettings } from './lib.mjs'
import { scratch, until } from '../e2e/scratch.mjs'
import { execFileSync } from 'node:child_process'
import { mkdirSync } from 'node:fs'

const S = scratch('lib4', Number(process.env.PORT ?? 5886))
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/library/', import.meta.url).pathname).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const LONG = 420000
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
/** Rosa opens `opening` in a channel, `replier` (Sam's page, or Rosa's own) answers in its thread, and Rosa (Growth's lead) archives it, nobody
 *  having resolved it. */
async function peopleSettle(r, replier, channel, opening, reply) {
  const root = (await api(r, 'POST', `/channels/${channel}/posts`, { body: opening })).body.id
  expect((await api(replier, 'POST', `/channels/${channel}/posts`, { body: reply, threadId: root })).status === 200, `an answer in "${opening.slice(0, 40)}…"`)
  const archived = await api(r, 'POST', `/threads/${root}/archive`)
  expect(archived.status === 200, `Rosa archived thread ${root} (answered ${archived.status})`)
  return root
}
/** The librarian's tool calls in a thread: tool, refused, detail. */
const calls = (thread) => S.sql(`select json_extract(data,'$.tool'), json_extract(data,'$.refused'), json_extract(data,'$.detail') from events where type='CoworkToolCalled' and stream_id='thread-${thread}'`)
const callLine = (thread) => calls(thread).map(c => `${c[0]}${c[1] ? ' (refused)' : ''}`).join(', ')
const pos = () => S.sql('select coalesce(max(position),0) from events')[0][0]
/** The first filing round matching `where` started after event position `after`, once it has ended (its first turn ended). */
async function roundAfter(label, where, after) {
  const t = await until(`the ${label} round to start`, () => S.sql(`select thread_id from filing_rounds where ${where} and position>${after} order by position limit 1`)[0]?.[0], 120000)
  await until(`the ${label} round to end`, () => S.sql(`select ended_at from filing_rounds where thread_id=${t}`)[0]?.[0] != null, LONG)
  expect(S.sql(`select count(*) from events where type='TurnFailed' and stream_id='thread-${t}'`)[0][0] === 0, `the ${label} round (thread ${t}) ended without failing: ${callLine(t)}`)
  return t
}
/** Everything said in a round's thread, people's and the librarian's. */
const said = (t) => S.sql(`select body from posts where (id=${t} or thread_id=${t}) and kind='text'`).map(x => x[0]).join(' ')
/** The sources a round's librarian filed, confirmed or skipped. */
const handled = (t) => calls(t).filter(c => ['cowork_file_card', 'cowork_confirm_card', 'cowork_skip_source'].includes(c[0]) && !c[1]).map(c => JSON.parse(c[2])).map(d => d.source ?? d.card)
const factId = (re) => S.sql('select json_extract(data,\'$.factId\'), json_extract(data,\'$.text\') from events where type=\'FactRecorded\'').find(f => re.test(f[1]))?.[0]

let poolKey = null
const browser = await launch()
const R = await person(browser), M = await person(browser)
const r = R.page, s = M.page
try {
  await S.startServer({ COWORK_FILING_ROUND_SECONDS: '30' })
  await r.goto(S.BASE); await setUp(r, 'rosa', 'Rosa')
  const code = (await api(r, 'POST', '/invites', {})).body.code
  await s.goto(`${S.BASE}/invite/${code}`); await ssoJoin(s, 'sam', 'Sam'); await s.waitForSelector('[data-channel=general]')
  const sam = handleId('sam')

  // the server's pool and models; Growth with #pricing, the Checkout app with #checkout-app; Sam in both
  await openSettings(r, 'where-agents-run'); await r.click('[data-testid=add-pool]')
  const command = clean(await r.textContent('[data-testid=pool-command]'))
  S.startPool(command.replace(/--slots \d+/, '--slots 5').split(' ').slice(1))       // rounds' threads aren't resolved: their sandboxes stay until they're idle
  await r.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 })
  poolKey = (await until('the pool to say its key', () => /labels cowork\.pool=(\S+);/.exec(S.pool.log), 60000))[1]
  await r.keyboard.press('Escape')
  await setModels(r)
  const growth = (await api(r, 'POST', '/projects', { name: 'Growth', about: 'Pricing, packaging and launches', memberIds: [sam], channels: [{ name: 'pricing', kind: 'text' }] })).body.id
  const checkout = (await api(r, 'POST', '/projects', { name: 'Checkout app', about: 'Cart and payment', memberIds: [sam], channels: [{ name: 'checkout-app', kind: 'text' }] })).body.id
  const pricing = S.sql("select id from channels where name='pricing'")[0][0]
  const upgrades = (await api(r, 'POST', '/channels', { name: 'upgrades', isPrivate: true, projectId: growth })).body.id
  const checkoutApp = S.sql("select id from channels where name='checkout-app'")[0][0]
  const builtIn = (await api(r, 'GET', '/agents/built-in')).body.librarian
  const agent = (o) => api(r, 'POST', '/agents', { harnessCommand: 'opencode acp', placement: 'pool', image: SANDBOX_IMAGE, model: 'claude-haiku-4.5', ...o })
  const librarian = (await agent({ handle: 'librarian', displayName: builtIn.displayName, about: builtIn.about, instructions: builtIn.instructions, builtIn: 'librarian' })).body.agentId
  const fixer = (await agent({ handle: 'fixer', displayName: 'fixer', about: 'Settles copy and small product decisions',
    instructions: 'You settle small product decisions for Growth. When a piece of work is done, resolve the thread with cowork_resolve_thread, and give it a card for the library when the project has one.' })).body.agentId
  expect((await api(r, 'PUT', `/projects/${growth}/agents/${fixer}`, { takesWorkFrom: 'members' })).status === 200, 'fixer is enabled in Growth')
  for (const m of [fixer, librarian]) await api(r, 'PUT', `/channels/${upgrades}/members/${m}`)
  expect((await api(r, 'PUT', `/projects/${growth}/library`, { on: true })).status === 200, 'Rosa turned Growth\'s library on')
  expect((await api(r, 'PUT', `/projects/${checkout}/agents/${librarian}`, { takesWorkFrom: 'members' })).status === 200, '@librarian is enabled in the Checkout app too')
  expect(S.sql(`select holder_id from libraries where project_id=${growth}`)[0][0] === librarian, 'the built-in librarian holds the role in Growth')
  ok('Lumen Labs: a pool, GitHub Copilot, Growth (Rosa leads, Sam contributes) with #pricing, the private #upgrades and its library on, the Checkout app with #checkout-app, fixer and @librarian')

  // --- 1. people settle things in #pricing and #upgrades; a public round and an #upgrades round each file their own ---
  const p0 = pos()
  const launchThread = await peopleSettle(r, s, pricing, 'Packaging for launch\nThe Team plan is €10 a seat a month, from 14 June.', 'Agreed, €10 it is.')
  const firstCopy = await peopleSettle(r, r, upgrades, 'Upgrade screen copy for launch\nDecided: the upgrade button says "Upgrade now".', 'Signed off: that is the button\'s copy from launch on.')
  const public1 = await roundAfter('first public', `audience='public' and project_id=${growth}`, p0)
  const private1 = await roundAfter('first #upgrades', `audience='channel' and channel_id=${upgrades}`, p0)
  expect(S.sql(`select ch.kind from channels ch join filing_rounds r on r.channel_id=ch.id where r.thread_id=${public1}`)[0][0] === 'library', 'the public round is in Growth\'s library channel')
  const round1States = S.sql(`select ref_id, state from filing_queue where kind='thread' and ref_id in (${launchThread},${firstCopy})`)
  expect(round1States.every(x => x[1] === 'filed'), `both filed: ${JSON.stringify(round1States)} (public: ${callLine(public1)}; #upgrades: ${callLine(private1)})`)
  expect(handled(public1).join() === `thread-${launchThread}` && handled(private1).join() === `thread-${firstCopy}`,
    `each round filed only its own: public ${JSON.stringify(handled(public1))}, #upgrades ${JSON.stringify(handled(private1))}`)
  expect(!/upgrade now/i.test(said(public1)) && !/€\s?10/.test(said(private1)), 'neither round says anything of the other\'s sources')
  const ten = factId(/€\s?10|10\s?€|EUR ?10/i), upgradeNow = factId(/Upgrade now/i)
  expect(!!ten && !!upgradeNow, `facts say €10 and "Upgrade now" (${S.sql(`select json_extract(data,'$.text') from events where type='FactRecorded'`).map(x => x[0]).join(' | ')})`)

  // --- 2. fixer drafts a card in #upgrades; Rosa and Sam sign off v3 in #pricing; the rounds start ---
  const p1 = pos()
  const fixerAsk = '@fixer We settled this today, please write it down: resolve this thread now with cowork_resolve_thread, the outcome titled "Upgrade screen copy", '
    + 'and a card for the library with the topic "Upgrades" and this fact: "The upgrade button says \\"Move to Team\\"". Don\'t do anything else.'
  const copy = await giveWork(r, upgrades, fixerAsk)
  const draft = S.sql(`select card_id from filing_queue where kind='thread' and ref_id=${copy}`)[0]?.[0]
  expect(!!draft, `fixer drafted a card for "Upgrade screen copy" (its calls: ${callLine(copy)})`)
  const signOff = await peopleSettle(r, s, pricing, 'Packaging v3 sign-off\nThe Team plan goes to €12 a seat a month from 1 February 2027. That replaces the €10 launch price.',
    'Signed off. Existing customers keep €10 until their renewal.')

  // --- 3. Rosa's Filing tab while the rounds go ---
  await until('both rounds to start', () => S.sql(`select count(*) from filing_rounds where project_id=${growth} and position>${p1}`)[0][0] === 2, 120000)
  await r.goto(`${S.BASE}/p/${growth}/library?tab=filing`)
  await r.waitForSelector('[data-testid=library-filing]')
  await until('Rosa\'s rounds', async () => (await r.$$('[data-testid=library-round]')).length === 4, 30000)
  await shots(r, '15-filing-tab-rounds')

  // --- 4. the #upgrades round confirms fixer's draft, the public round files the sign-off; what replaces what ---
  const private2 = await roundAfter('second #upgrades', `audience='channel' and channel_id=${upgrades}`, p1)
  const public2 = await roundAfter('second public', `audience='public' and project_id=${growth}`, p1)
  const states = S.sql(`select ref_id, state, card_id from filing_queue where kind='thread' and ref_id in (${copy},${signOff})`)
  expect(states.find(x => x[0] === copy)?.[1] === 'confirmed', `fixer's draft was confirmed (${callLine(private2)})`)
  expect(states.find(x => x[0] === signOff)?.[1] === 'filed', `"Packaging v3 sign-off" was filed (${callLine(public2)})`)
  expect(handled(private2).join() === draft && handled(public2).join() === `thread-${signOff}`,
    `each round handled only its own: #upgrades ${JSON.stringify(handled(private2))}, public ${JSON.stringify(handled(public2))}`)
  expect(!/move to team|upgrade/i.test(said(public2)), 'the public round says nothing of #upgrades')
  const replaced = S.sql(`select f.fact_id, f.replaced_by, (select json_extract(data,'$.text') from events where type='FactRecorded' and json_extract(data,'$.factId')=f.replaced_by) from library_facts f where f.replaced_by is not null`)
  expect(replaced.some(x => x[0] === ten && /12/.test(x[2] ?? '')), `€12 replaces €10: ${JSON.stringify(replaced)}`)
  expect(replaced.some(x => x[0] === upgradeNow && /Move to Team/i.test(x[2] ?? '')), `fixer's "Move to Team" replaces "Upgrade now": ${JSON.stringify(replaced)}`)
  const confirmedUnder = JSON.parse(S.sql(`select json_extract(data,'$.topics') from events where type='CardConfirmed' and json_extract(data,'$.cardId')='${draft}'`)[0]?.[0] ?? '[]')
  ok(`fixer's draft was confirmed under ${confirmedUnder.join(', ')} (it drafted Upgrades)`)

  // --- 5. who sees which round: Sam the public ones, in the library channel; Rosa the #upgrades ones too ---
  const samRounds = (await api(s, 'GET', `/projects/${growth}/library/filing`)).body.rounds
  expect(samRounds.length === 2 && samRounds.every(x => x.audience === 'public'), `Sam sees the two public rounds and not #upgrades': ${JSON.stringify(samRounds.map(x => x.audience))}`)
  const libraryChannel = S.sql(`select channel_id from library_channels where project_id=${growth}`)[0][0]
  await s.goto(`${S.BASE}/c/${libraryChannel}/t/${public2}`)
  await s.waitForSelector('[data-testid=thread-panel]')
  await s.waitForTimeout(1500)
  await shots(s, '19-sam-reads-the-public-round', { phone: false, prepare: () => s.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })
  await r.goto(`${S.BASE}/c/${upgrades}/t/${private2}`)
  await r.waitForSelector('[data-testid=thread-panel]')
  await r.waitForTimeout(1500)
  await shots(r, '20-rosa-reads-the-upgrades-round', { phone: false, prepare: () => r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })

  // --- 6. the topic page: latest first, €10 struck through below €12 ---
  const topic = S.sql(`select t.name from library_topics t where t.project_id=${growth} and lower(t.name) like '%pric%' order by length(t.name) limit 1`)[0]?.[0]
  await r.goto(`${S.BASE}/p/${growth}/library?topic=${encodeURIComponent(topic)}`)
  await r.waitForSelector('[data-testid=library-latest]')
  const latest = await r.$$eval('[data-testid=library-latest-fact]', els => els.map(e => ({ text: e.textContent.replace(/\s+/g, ' ').trim(), replaced: e.dataset.replaced === 'true' })))
  const at12 = latest.findIndex(l => /12/.test(l.text) && !l.replaced), at10 = latest.findIndex(l => /€\s?10/.test(l.text) && l.replaced && /replaced on/.test(l.text))
  expect(at12 >= 0 && at10 > at12, `${topic}: €12 in force, €10 struck through below it: ${JSON.stringify(latest)}`)
  await shots(r, '16-topic-latest-first')

  // --- 7. Sam asks @librarian in #checkout-app for the latest on pricing ---
  const asked = await giveWork(s, checkoutApp, '@librarian What\'s the latest on our Team plan pricing? What did it replace, and where was it decided? Answer in a few sentences.')
  const used = calls(asked).map(c => c[0])
  const answer = S.sql(`select body from posts where thread_id=${asked} and kind='text' and author_id=${librarian} order by id`).map(x => x[0]).join(' ')
  expect(used.some(t => t === 'cowork_topic_facts' || t === 'cowork_catalogue_search'), `@librarian read the catalogue (${used.join(', ')})`)
  expect(/12/.test(answer) && /10/.test(answer) && /v3|sign-off|pricing/i.test(answer), 'the answer says €12, what it replaced and where: ' + clean(answer).slice(0, 400))
  expect(S.sql(`select count(*) from thread_agents where thread_id=${asked}`)[0][0] === 1, 'only @librarian works in its thread: nobody else was mentioned')
  const took = S.sql(`select (select min(occurred_at) from events where type='TurnEnded' and stream_id='thread-${asked}') - (select occurred_at from events where type='MessagePosted' and stream_id='channel-${checkoutApp}' order by position desc limit 1)`)[0][0]
  ok(`Sam's answer took ${Math.round(took / 1000)} s, with ${used.length} tool calls`)
  await s.goto(`${S.BASE}/c/${checkoutApp}/t/${asked}`)
  await s.waitForSelector('[data-testid=thread-panel]')
  await s.waitForTimeout(1500)
  await shots(s, '17-sam-asks-the-librarian', { prepare: () => s.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })

  // --- 8. Rosa's Filing tab afterwards: nothing waits, and the topic changes ---
  await r.goto(`${S.BASE}/p/${growth}/library?tab=filing`)
  await r.waitForSelector('[data-testid=library-filing]')
  await r.waitForTimeout(800)
  expect((await r.$$('[data-testid=library-queued]')).length === 0, 'nothing waits on the Filing tab')
  ok(`topic changes Rosa sees: ${(await r.$$eval('[data-testid=library-topic-change]', els => els.map(e => e.textContent.replace(/\s+/g, ' ').trim()))).join(' | ')}`)
  await shots(r, '18-filing-tab-done', { phone: false })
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
