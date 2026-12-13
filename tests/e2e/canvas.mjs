// The canvas, end to end: two people signed in through Dex, a real runner and a scripted harness (scripted_canvas_agent.py, no model) that
// calls CoWork's tools for real through the MCP server the runner gives it. Run on the dev machine and in CI (.github/workflows/ci.yml, "Canvas
// end to end"); every canvas pull request's screenshots come from this run.
// The demo: Rosa (admin) makes researcher, her personal agent, on her machine; Sam joins → Rosa asks researcher for a report in #checkout-app
// and looks at the thread's full view; Sam looks at it too → researcher writes a page with its CSS and an SVG chart and calls cowork_show: the
// canvas opens by itself for Rosa, who started the thread, with the page, its stylesheet and its image; Sam gets the card, and opening it shows
// him the same artifact → researcher shows a markdown document and a CSV table in the same thread: each opens in its own tab for Rosa and is
// drawn by its own viewer → researcher opens a plan, "Q1 launch" (cowork_canvas_kinds, cowork_canvas_open, a first cowork_canvas_read): it
// opens by itself for Rosa, drawn by Plan's own page in the sandboxed frame through the canvas SDK; Sam opens its card; Rosa ticks a step in
// the frame and Sam sees it at once; researcher's next cowork_canvas_read says what Rosa changed since → screenshots of each, dark and light,
// for Rosa and for Sam, and the plan on a phone → researcher shows the checkout flow as a .mmd file, drawn by Diagram (it ships with
// CoWork) as its viewer, and keeps a Diagram of the refund flow, which it changes with cowork_canvas_write.
// A later slice adds a scenario to scripted_canvas_agent.py and a step here that asks for it ("canvas:<scenario>").
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas.mjs
//   PORT (default 5888), SHOTS_DIR (default docs/screens/canvas/), COWORK_CONFIGURATION (default Debug); build web/ and the server and runner first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('canvas', 5888)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/canvas/`).replace(/\/?$/, '/')
// the scripted harness, on the runner's PATH under a short name, so the screens show neither this machine's paths nor its name
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const R = await person(browser), S = await person(browser)
const r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const cardOf = (p, title) => p.locator(`${threadView} [data-testid=artifact-card]`, { has: p.locator(`[data-testid=artifact-title]:text-is("${title}")`) })
const canvasFor = (p, id) => p.waitForSelector(`[data-testid=canvas][data-artifact="${id}"] [data-testid=artifact-view]`)
/** The page in the canvas's frame, once it has loaded and follows CoWork's theme (its own dark or light rules, switched by CoWork's script). */
const PAGE_BACKGROUND = { dark: 'rgb(23, 23, 27)', light: 'rgb(251, 250, 247)' }
async function canvasPage(p, theme = 'dark') {
  const f = await (await p.waitForSelector('[data-testid=canvas] [data-testid=artifact-frame]')).contentFrame()
  await f.waitForLoadState('load'); await f.waitForSelector('[data-testid=report-title]')
  await f.waitForFunction(bg => getComputedStyle(document.body).backgroundColor === bg, PAGE_BACKGROUND[theme])
  return f
}
/** The plan's card in the thread, and its page in the canvas's frame once it's drawn and follows CoWork's theme (the canvas SDK's colours). */
let plan = null
const planCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${plan}"]`)
const PLAN_BACKGROUND = { dark: 'rgb(27, 27, 32)', light: 'rgb(255, 255, 255)' }
async function planFrame(p, theme = 'dark') {
  const f = await (await p.waitForSelector(`[data-testid=canvas][data-canvas="${plan}"] [data-testid=canvas-frame]`)).contentFrame()
  await f.waitForSelector('[data-testid=plan-step]')
  await f.waitForFunction(bg => getComputedStyle(document.body).backgroundColor === bg, PLAN_BACKGROUND[theme])
  return f
}
/** A diagram drawn by Diagram's page, in a canvas's frame (its own kind) or an artifact's (the .mmd viewer), once it follows CoWork's theme. */
async function diagramFrame(p, sel, theme = 'dark') {
  const f = await (await p.waitForSelector(sel)).contentFrame()
  await f.waitForSelector('[data-testid=diagram] svg')
  await f.waitForFunction(bg => getComputedStyle(document.body).backgroundColor === bg, PLAN_BACKGROUND[theme])
  return f
}
let diagram = null
const diagramCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${diagram}"]`)
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
/** researcher's turn for `prompt` ended: its last words are in the thread. */
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 60000 })
const published = (thread) => cw.sql(`select data from events where type='ArtifactPublished' and stream_id='thread-${thread}' order by position`).map(([d]) => JSON.parse(d))
/** The theme, as a person picks it (it's remembered per browser), and the page drawn again in it: the canvas follows the address (?a=). */
async function inTheme(p, theme) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), theme)
  await p.reload(); await p.waitForSelector(threadView)
}
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })

let passed = false
try {
  await cw.startServer()

  // --- Rosa sets the server up, makes #checkout-app and her personal agent researcher; Sam joins ---
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  await r.click('[data-testid=create-channel]'); await r.fill('[name=name]', 'checkout-app'); await r.fill('[name=topic]', 'Cart, payment and order confirmation'); await r.click('button:has-text("Create channel")')
  await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  const code = await r.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await s.goto(`${BASE}/invite/${code}`)
  await ssoJoin(s, 'sam', 'Sam')
  await s.waitForSelector('[data-channel=checkout-app]')
  await r.click('[data-testid=server-menu]'); await r.click('[data-testid=menu-invite-agent]')
  await r.fill('[name=handle]', 'researcher'); await r.fill('[name=about]', 'Researches and writes reports')
  await r.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Show reports with cowork_show.')
  await r.fill('[name=harness]', HARNESS); await r.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await r.click('button:has-text("Create agent")')
  await r.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await r.textContent('[data-testid=runner-command]')).split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' })
  await r.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await r.check('[data-pick=checkout-app]'); await r.click('[data-testid=join-channels]'); await r.keyboard.press('Escape')
  await r.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok('Rosa and Sam are in #checkout-app; researcher, Rosa\'s personal agent, runs on a real runner with the scripted harness')

  // --- Rosa asks for a report and looks at the thread's full view; Sam looks at it too ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Compare three tax APIs for EU refunds, as a report I can share with finance (canvas:show-page)')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel]'); await r.click('[data-testid=open-full-view]')
  await r.waitForSelector(threadView)
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await s.goto(`${BASE}/c/${channel}/threads/${thread}`); await s.waitForSelector(threadView)
  ok(`Rosa and Sam are looking at the thread's full view (/c/${channel}/threads/${thread})`)

  // --- a page: the canvas opens by itself for Rosa; Sam gets the card and opens the same artifact ---
  await answered(r, 'The report is beside the thread')
  const [page] = published(thread)
  expect(page?.path === 'reports/tax-apis/index.html' && page.kind === 'html' && page.version === 1 && page.files.length === 3,
    `cowork_show through the runner's MCP relay: ArtifactPublished for ${page?.path} (${page?.kind}, v${page?.version}) with ${page?.files.map(f => f.path).join(', ')}`)
  await canvasFor(r, page.artifactId)
  const rf = await canvasPage(r)
  const inside = await rf.evaluate(() => ({ h: document.querySelector('[data-testid=report-title]').textContent, size: getComputedStyle(document.querySelector('h1')).fontSize, img: document.querySelector('img').naturalWidth }))
  expect(inside.h === 'Tax APIs compared' && inside.size === '26px' && inside.img > 0, `the canvas opened by itself for Rosa, who started the thread: the page, its stylesheet (h1 ${inside.size}) and its chart (${inside.img}px wide)`)
  const card = cardOf(s, 'Tax APIs compared')
  await card.waitFor()
  expect(clean(await card.locator('[data-testid=kind-chip]').textContent()) === 'html' && /^page · v1 · \d+ KB · shown/.test(clean(await card.locator('[data-testid=artifact-meta]').textContent())),
    `Sam sees the card: "Tax APIs compared", html, ${clean(await card.locator('[data-testid=artifact-meta]').textContent())}`)
  expect(await s.locator('[data-testid=canvas]').count() === 0, 'Sam\'s canvas didn\'t open by itself: he didn\'t start the thread')
  await card.locator('[data-testid=artifact-open]').click()
  await canvasFor(s, page.artifactId)
  const sf = await canvasPage(s)
  expect(await sf.textContent('[data-testid=report-title]') === 'Tax APIs compared' && new URL(s.url()).searchParams.get('a') === String(page.artifactId),
    `opening the card shows Sam the same artifact (${page.artifactId}) in his canvas, and its address says ?a=${page.artifactId}`)

  // --- a document and a table, each in its own tab for Rosa, each drawn by its own viewer ---
  await r.fill(`${threadView} [data-testid=composer]`, 'Now a short review of src/tax.ts, please (canvas:show-document)'); await r.keyboard.press('Enter')
  await answered(r, 'The review is beside the thread')
  const doc = published(thread)[1]
  await canvasFor(r, doc.artifactId)
  expect(await r.getAttribute('[data-testid=canvas] [data-testid=artifact-view]', 'data-kind') === 'markdown' && clean(await r.textContent('[data-testid=artifact-doc] h1')) === 'Review of src/tax.ts'
    && await r.locator('[data-testid=artifact-doc] table').count() === 1, 'a markdown document opens in a new tab for Rosa, rendered: its heading, list and table')
  await r.fill(`${threadView} [data-testid=composer]`, 'And this week\'s refunds as a table (canvas:show-table)'); await r.keyboard.press('Enter')
  await answered(r, 'refunds are beside the thread')
  const table = published(thread)[2]
  await canvasFor(r, table.artifactId)
  const rows = await r.$$eval('[data-testid=canvas] [data-testid=artifact-table] tbody tr', trs => trs.map(t => [...t.children].map(c => c.textContent)))
  expect(rows.length === 3 && rows[2][1] === 'Lumen Labs, Inc.', `a CSV file opens as a table: ${rows.length} rows, a quoted field kept whole ("${rows[2]?.[1]}")`)
  const tabs = await r.$$eval('[data-testid=canvas-tab]', ts => ts.map(t => [t.getAttribute('data-artifact'), t.querySelector('[data-testid=kind-chip]').textContent.trim()]))
  expect(JSON.stringify(tabs) === JSON.stringify([[String(page.artifactId), 'html'], [String(doc.artifactId), 'md'], [String(table.artifactId), 'csv']]), `Rosa has three tabs, one per artifact, each with its kind: ${tabs.map(t => t[1]).join(', ')}`)
  const words = await cardOf(s, 'Refunds this week').locator('[data-testid=artifact-meta]').textContent()
  expect(/^table · v1/.test(clean(words)), `Sam's card for the CSV file says what it is in words: ${clean(words)}`)

  // --- a plan: researcher opens "Q1 launch" beside the thread, and it opens by itself for Rosa; Sam opens its card; Rosa ticks a step in the
  //     plan's own page and Sam sees it at once; researcher's next read says what she changed ---
  await r.fill(`${threadView} [data-testid=composer]`, 'Keep a plan for the Q1 launch so Sam and I can tick things off (canvas:open-plan)'); await r.keyboard.press('Enter')
  await answered(r, 'The plan Q1 launch is beside the thread')
  const [[planStream, planVersion, planId]] = cw.sql(`select stream_id, version, json_extract(data,'$.canvasId') from events where type='CanvasOpened'`)
  plan = planId
  expect(planStream === `canvas-${plan}` && planVersion === 1, `cowork_canvas_kinds and cowork_canvas_open through the runner's MCP relay: CanvasOpened, version 1 of its own stream, ${planStream}`)
  const rp = await planFrame(r)
  const rosaSees = await rp.$$eval('[data-testid=plan-step]', ss => ss.map(x => [x.querySelector('.st').textContent, x.getAttribute('aria-checked')]))
  expect(rosaSees.length === 4 && rosaSees[0][1] === 'true' && clean(await rp.textContent('[data-testid=plan-progress]')).startsWith('1 of 4 done'),
    `the plan opened by itself for Rosa, who started the thread, drawn by Plan's own page in the frame: ${rosaSees.map(([t, c]) => `${c === 'true' ? '☑' : '☐'} ${t}`).join('; ')}`)
  const planTab = await r.$eval(`[data-testid=canvas-tab][data-canvas="${plan}"]`, t => [t.getAttribute('data-kind'), t.querySelector('[data-testid=kind-chip]').textContent.trim()])
  expect(planTab[0] === 'plan' && planTab[1] === 'plan' && new URL(r.url()).searchParams.get('canvas') === String(plan),
    `its tab is a plan, beside the artifacts' tabs, and the address says ?canvas=${plan}`)
  await planCard(s).waitFor()
  expect(clean(await planCard(s).locator('[data-testid=canvas-card-meta]').textContent()).startsWith('plan · v1'), `Sam gets the plan's card in the thread: ${clean(await planCard(s).locator('[data-testid=canvas-card-meta]').textContent())}`)
  await planCard(s).locator('[data-testid=canvas-card-open]').click()
  const sp = await planFrame(s)
  await rp.click('[data-testid=plan-step]:nth-child(2)')
  await rp.waitForSelector('[data-testid=plan-step]:nth-child(2)[aria-checked=true]')
  await sp.waitForSelector('[data-testid=plan-step]:nth-child(2)[aria-checked=true]')
  const ticked = cw.sql(`select version, actor_id = (select id from members where handle='rosa') from events where type='CanvasStateChanged'`)
  expect(ticked.length === 1 && ticked[0][0] === 2 && ticked[0][1] === 1 && clean(await sp.textContent('[data-testid=plan-progress]')).startsWith('2 of 4 done')
    && await s.getAttribute('[data-testid=canvas]', 'data-version') === '2',
    'Rosa ticks "Tax rounding" in the plan (CanvasStateChanged, version 2, as Rosa), and Sam sees it ticked at once, at version 2')
  await r.fill(`${threadView} [data-testid=composer]`, 'What changed in the plan since you last looked? (canvas:read-plan)'); await r.keyboard.press('Enter')
  const told = clean(await (await answered(r, 'Since I last read the plan')).textContent())
  expect(/version 2, by Rosa: replace \/steps\/1\/done: true/.test(told), `researcher's next cowork_canvas_read says what Rosa changed since its last read: "${told}"`)

  // --- Diagram (ships with CoWork): a .mmd file researcher shows is drawn by Diagram's page as its viewer; then a diagram of its own ---
  await r.fill(`${threadView} [data-testid=composer]`, 'Can you draw the checkout flow? (canvas:show-diagram-file)'); await r.keyboard.press('Enter')
  await answered(r, 'The checkout flow is beside the thread')
  const flow = published(thread)[3]
  expect(flow?.path === 'docs/checkout-flow.mmd' && flow.kind === 'file', `cowork_show: ArtifactPublished for ${flow?.path}, stored as a ${flow?.kind} (its kind never changes)`)
  const rd = await diagramFrame(r, '[data-testid=canvas] [data-testid=package-viewer-frame]')
  const drawn = await rd.$eval('[data-testid=diagram]', d => [d.dataset.nodes, d.dataset.edges, d.querySelector('svg').getAttribute('aria-label')])
  expect(drawn[0] === '8' && drawn[1] === '8' && clean(await rd.textContent('[data-testid=diagram-source]')) === 'from checkout-flow.mmd · drawn by the Diagram package',
    `the .mmd file opens for Rosa drawn by Diagram's page, handed the file's text by the canvas host: ${drawn[0]} nodes, ${drawn[1]} edges (${drawn[2]})`)
  const flowCard = cardOf(s, 'Checkout flow'); await flowCard.waitFor()
  expect(clean(await flowCard.locator('[data-testid=kind-chip]').textContent()) === 'mmd' && clean(await flowCard.locator('[data-testid=artifact-meta]').textContent()).startsWith('diagram · v1'),
    `Sam's card says what it is: mmd, ${clean(await flowCard.locator('[data-testid=artifact-meta]').textContent())}`)
  await r.fill(`${threadView} [data-testid=composer]`, 'And keep a diagram of the refund flow (canvas:open-diagram)'); await r.keyboard.press('Enter')
  await answered(r, 'The diagram Refund flow is beside the thread')
  ;[[diagram]] = cw.sql(`select json_extract(data,'$.canvasId') from events where type='CanvasOpened' and json_extract(data,'$.kind')='diagram'`)
  const rdk = await diagramFrame(r, `[data-testid=canvas][data-canvas="${diagram}"] [data-testid=canvas-frame]`)
  await rdk.waitForSelector('[data-testid=diagram][data-nodes="5"]')
  const v = cw.sql(`select max(version) from events where stream_id='canvas-${diagram}'`)[0][0]
  expect(v === 2, `researcher opens a Diagram, "Refund flow", and adds a step with cowork_canvas_write: Rosa's frame draws version ${v}, with 5 nodes`)

  // --- screenshots: each kind in Rosa's canvas, and Sam's, dark and light ---
  for (const theme of ['dark', 'light']) {
    await inTheme(r, theme)
    for (const [title, a, name] of [['Tax APIs compared', page, 'page'], ['Review of src/tax.ts', doc, 'document'], ['Refunds this week', table, 'table']]) {
      await cardOf(r, title).locator('[data-testid=artifact-open]').click()
      await canvasFor(r, a.artifactId)
      if (name === 'page') await canvasPage(r, theme)
      await shot(r, `rosa-${name}-${theme}`)
    }
    await planCard(r).locator('[data-testid=canvas-card-open]').click(); await planFrame(r, theme)
    await shot(r, `rosa-plan-${theme}`)
    await cardOf(r, 'Checkout flow').locator('[data-testid=artifact-open]').click(); await diagramFrame(r, '[data-testid=canvas] [data-testid=package-viewer-frame]', theme)
    await shot(r, `rosa-diagram-file-${theme}`)
    await diagramCard(r).locator('[data-testid=canvas-card-open]').click(); await diagramFrame(r, `[data-testid=canvas][data-canvas="${diagram}"] [data-testid=canvas-frame]`, theme)
    await shot(r, `rosa-diagram-${theme}`)
    await inTheme(s, theme)
    await cardOf(s, 'Tax APIs compared').locator('[data-testid=artifact-open]').click(); await canvasFor(s, page.artifactId); await canvasPage(s, theme)
    await shot(s, `sam-page-${theme}`)
    await planCard(s).locator('[data-testid=canvas-card-open]').click(); await planFrame(s, theme)
    await shot(s, `sam-plan-${theme}`)
    // on a phone the canvas fills the screen, with a back button
    await s.setViewportSize(PHONE); await s.waitForSelector('[data-testid=canvas-back]'); await planFrame(s, theme)
    await shot(s, `sam-plan-phone-${theme}`)
    await s.setViewportSize(DESKTOP)
    await r.click('[data-testid=canvas-close]')
    // the tool rows around the plan's card, open (a reload closes them): cowork_canvas_kinds before the card, cowork_canvas_open and _read after it
    await r.evaluate(() => {
      const card = document.querySelector('[data-testid=thread-view] [data-testid=canvas-card]')
      const runs = [...document.querySelectorAll('[data-testid=thread-view] [data-testid=tool-run-summary]')]
      const before = runs.filter(x => x.compareDocumentPosition(card) & Node.DOCUMENT_POSITION_FOLLOWING).at(-1)
      const after = runs.find(x => card.compareDocumentPosition(x) & Node.DOCUMENT_POSITION_FOLLOWING)
      for (const x of [before, after]) x?.click()
    })
    await r.locator(`${threadView} [data-post]:has-text("Since I last read the plan")`).scrollIntoViewIfNeeded()
    await shot(r, `rosa-plan-read-${theme}`)
  }
  ok(`screenshots of the page, the document and the table, dark and light, in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
  console.log('CANVAS END TO END PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner))
  try { await shot(r, 'failed-rosa'); await shot(s, 'failed-sam') } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}
