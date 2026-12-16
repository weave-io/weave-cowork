// Documents and artifacts in search, end to end (Library, slice 1): three people signed in through Dex, a real runner and the scripted
// harness (scripted_canvas_agent.py, no model).
// The demo: Alex sets up Lumen Labs with #pricing and a private #leads; Rosa and Sam join → Rosa asks researcher to compare the packaging
// tiers, and it shows them (an artifact, pricing/packaging-tiers.md) → Rosa opens "Pricing and packaging v3" in that thread and names a version
// "Ready for sign-off" → Alex writes "Partner packaging" in #leads, where Sam isn't, and names it → Sam's search for "packaging" finds the v3
// document and the artifact under "Documents", between outcomes and threads, and not Alex's → Sam never gets Alex's document for "wholesale", which only it
// says (by its words or its meaning); Alex does → the arrow keys go through the documents before the threads → opening the document goes to its thread with it open,
// and opening the artifact the same. Screenshots dark and light, desktop and phone.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/search-documents.mjs
//   PORT (default 5884), SHOTS_DIR (default docs/screens/library/), COWORK_CONFIGURATION (default Debug); build web/, the server and the runner first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, toFullView } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('search-documents', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/library/`).replace(/\/?$/, '/')
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const documents = '[data-testid=search-documents]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  if (!x.ok) throw new Error(`${m} ${u}: ${x.status} ${await x.text()}`)
  return x.json().catch(() => null)
}, [method, path, body])
const markdown = (text) => ({ format: 'markdown', source: { kind: 'cowork' }, text })
/** The titles in the search page's Documents group. */
const documentTitles = (p) => p.$$eval(`${documents} [data-testid=search-hit] > span:first-child`, els => els.map(e => e.textContent.replace(/\s+/g, ' ').trim()))
async function search(p, q) {
  await p.goto(`${BASE}/search?q=${encodeURIComponent(q)}`)
  await p.waitForSelector('[data-testid=search-count], [data-testid=search-none]')
}
const theme = async (p, t) => { await p.evaluate(x => localStorage.setItem('weave:theme', x), t) }

const PRICING = `# Pricing and packaging v3

Team seats are €12 a month, billed yearly. Starter stays free for three seats.

## What changes

- Business gets single sign-on and audit logs.
- Packaging moves the canvas packages into Team.`

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up Lumen Labs, #pricing and a private #leads; Rosa and Sam join ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  await a.click('[data-testid=create-channel]'); await a.fill('[name=name]', 'pricing'); await a.fill('[name=topic]', 'Plans, seats and what each tier gets'); await a.click('button:has-text("Create channel")')
  await a.waitForSelector('[data-testid=channel-title]:has-text("pricing")')
  const leads = (await api(a, 'POST', '/channels', { name: 'leads', topic: 'Leads only', isPrivate: true })).id
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const invite = (await api(a, 'POST', '/invites', {})).code
    await p.goto(`${BASE}/invite/${invite}`)
    await ssoJoin(p, handle, name)
    await p.waitForSelector('[data-channel=pricing]')
  }
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Researches pricing', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['pricing'],
    instructions: 'You are researcher, on Lumen Labs pricing.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  await a.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok('Alex, Rosa and Sam are in Lumen Labs with #pricing and a private #leads; researcher runs on a real runner with the scripted harness')

  // --- researcher shows the packaging tiers in Rosa's thread; Rosa writes the v3 document there and names a version ---
  await r.click('[data-channel=pricing]')
  await r.fill('[data-testid=composer]', '@researcher Compare the packaging tiers for v3 (canvas:show-packaging)')
  await r.keyboard.press('Enter')
  await toFullView(r)
  const [, pricing, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await r.waitForSelector(`${threadView} [data-post]:has-text("The comparison is beside the thread")`, { timeout: 60000 })
  const artifact = cw.sql(`select id from artifacts where thread_id=${thread}`)[0][0]
  const doc = (await api(r, 'POST', `/threads/${thread}/documents`, { title: 'Pricing and packaging v3', input: markdown(PRICING) })).canvasId
  await api(r, 'POST', `/canvases/${doc}/versions`, { name: 'Ready for sign-off' })
  await api(s, 'POST', `/channels/${pricing}/posts`, { body: 'Packaging v3 sign-off is on Friday; finance has read the document.' })
  ok(`researcher shows "Packaging tiers compared" (artifact ${artifact}); Rosa writes "Pricing and packaging v3" (canvas ${doc}) and names "Ready for sign-off"`)

  // --- Alex's document in #leads, where Sam isn't ---
  const root = (await api(a, 'POST', `/channels/${leads}/posts`, { body: 'Partner terms, before we tell anyone' })).id
  await api(a, 'POST', `/channels/${leads}/posts`, { body: 'A first ladder below', threadId: root })
  const ladder = (await api(a, 'POST', `/threads/${root}/documents`, { title: 'Partner packaging', input: markdown('Resellers get a wholesale discount on yearly seats.') })).canvasId
  await api(a, 'POST', `/canvases/${ladder}/versions`, { name: 'Draft' })
  ok(`Alex writes "Partner packaging" (canvas ${ladder}) in #leads and names it`)

  // --- Sam finds the document and the artifact, not Alex's ---
  await theme(s, 'dark')
  await search(s, 'packaging')
  await s.waitForSelector(documents)
  const found = await documentTitles(s)
  expect(found.some(t => t.startsWith('Pricing and packaging v3')) && found.some(t => t.startsWith('Packaging tiers compared')),
    `Sam's search for "packaging" lists the v3 document and the artifact under Documents: ${JSON.stringify(found)}`)
  expect(!found.some(t => t.startsWith('Partner packaging')), 'and not Alex\'s "Partner packaging", in #leads, which Sam can\'t see')
  expect(clean(await s.textContent(`${documents} h3`)) === `Documents · ${found.length}`,
    `the group says "Documents · ${found.length}"`)
  const order = await s.$$eval('#search-results > section', els => els.map(e => e.dataset.testid))
  expect(order.indexOf('search-documents') >= 0 && order.indexOf('search-documents') < order.indexOf('search-threads'),
    `Documents comes before Threads: ${order.join(', ')}`)
  expect(clean(await s.textContent(`${documents} [data-kind=document][data-canvas="${doc}"] [data-testid=search-version]`)) === 'v1 · Ready for sign-off',
    'the document says the version it was found in: v1 · Ready for sign-off')
  await s.waitForTimeout(300)
  await shot(s, 'search-documents-dark')

  // with the embedding model loaded, a search also finds what's close in meaning (the v3 document, about seats), but only among what Sam sees
  await search(s, 'wholesale')
  expect(await s.$(`[data-kind=document][data-canvas="${ladder}"]`) === null && !(await s.textContent('[data-testid=search-view]')).includes('Partner packaging'),
    'Sam\'s search for "wholesale", which only Alex\'s private document says, never shows it, by its words or its meaning')
  await search(a, 'wholesale')
  await a.waitForSelector(`${documents} [data-kind=document][data-canvas="${ladder}"]`)
  ok('Alex, in #leads, finds "Partner packaging" by the same word')
  await theme(a, 'dark'); await a.reload(); await a.waitForSelector(`${documents} [data-kind=document][data-canvas="${ladder}"]`)
  await a.waitForTimeout(300)
  await shot(a, 'search-documents-private-dark')

  // --- the keyboard goes through the documents before the threads ---
  await search(s, 'packaging')
  await s.waitForSelector(documents)
  await s.focus('[data-testid=search-input]')
  const before = await s.$eval('[data-testid=search-hit][data-active=true]', e => e.dataset.kind)
  for (let i = 0; i < found.length; i++) await s.keyboard.press('ArrowDown')
  const after = await s.$eval('[data-testid=search-hit][data-active=true]', e => e.dataset.kind)
  expect(['document', 'artifact'].includes(before) && after === 'thread', `↓ goes from the documents (${before}) to the threads (${after})`)

  // --- opening a document or an artifact goes to its thread with it open ---
  await s.click(`${documents} [data-kind=document][data-canvas="${doc}"]`)
  await s.waitForSelector(threadView)
  await s.waitForSelector(`${canvas} [data-testid=document-rich] h1:has-text("Pricing and packaging v3")`, { timeout: 40000 })
  const opened = new URL(s.url())
  expect(opened.pathname === `/c/${pricing}/threads/${thread}` && opened.searchParams.get('canvas') === String(doc),
    `opening the document goes to its thread with the document open (${opened.pathname}${opened.search})`)
  await s.waitForTimeout(500)
  await shot(s, 'search-document-opened-dark')
  await search(s, 'packaging')
  await s.click(`${documents} [data-kind=artifact][data-artifact="${artifact}"]`)
  await s.waitForSelector(`${canvas}[data-artifact="${artifact}"]`, { timeout: 40000 })
  expect(new URL(s.url()).searchParams.get('a') === String(artifact), 'opening the artifact goes to its thread with the artifact open')

  // --- light, and a phone ---
  await theme(s, 'light')
  await search(s, 'packaging'); await s.waitForSelector(documents); await s.waitForTimeout(300)
  await shot(s, 'search-documents-light')
  await s.setViewportSize({ width: 390, height: 844 })
  await search(s, 'packaging'); await s.waitForSelector(documents); await s.waitForTimeout(300)
  await shot(s, 'search-documents-phone-light')
  await theme(s, 'dark')
  await search(s, 'packaging'); await s.waitForSelector(documents); await s.waitForTimeout(300)
  await shot(s, 'search-documents-phone-dark')
  const overflow = await s.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  expect(overflow <= 0, `on a phone, the search page fits the screen (${overflow}px over)`)
  ok('the same in light, and on a phone')
  passed = true
} catch (e) {
  console.error(e)
  for (const [p, who] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${who}.png` }).catch(() => {})
  console.error('--- server ---\n' + cw.tail(cw.server, 40))
  console.error('--- runner ---\n' + cw.tail(cw.runner, 20))
} finally {
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
