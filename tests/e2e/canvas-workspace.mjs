// The workspace canvases, end to end: Changes, an agent's workspace against its branch base, and Preview, a dev server in it, both live from its
// runner. Run on the dev machine and
// in CI (.github/workflows/ci.yml, "Canvas end to end"); the PR screenshots of Changes come from this run.
// The demo: Sam sets the server up (an admin); Alex and Rosa join; Checkout app has a repository (a scratch checkout-app with src/tax.ts and
// test/tax.test.ts on main) and #checkout-app → researcher, Alex's personal agent on a real runner with the scripted harness
// (scripted_canvas_agent.py), takes work from anyone in Checkout app → Rosa asks it to wire Levy in: in its worktree on the thread's branch it
// adds src/tax/levy.ts and changes src/tax.ts (tool rows), then opens Changes (CanvasOpened), which opens by itself for Rosa with the two files
// and the diff; Sam opens its card → Rosa asks for the test to turn the flag on: Rosa's and Sam's Changes get the third file without a reload
// (the live line's canvas-live) → researcher reads Changes with cowork_canvas_read and says its summary → Rosa asks to try the checkout: it
// starts a small dev server in its workspace and opens Preview, which opens by itself for Rosa on a host of its own (*.localhost here), and
// Sam opens it at his own address; researcher edits the page and both previews reload by themselves (the dev server's WebSocket, through the
// relay); researcher reads Preview → the runner stops: Changes and Preview say they're waiting for researcher's runner → screenshots, dark
// and light, and on a phone.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-workspace.mjs
//   PORT (default 5886), SHOTS_DIR (default docs/screens/canvas/), COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin, chromiumPath } from '../live/lib.mjs'
import { scratch, REPO, toFullView } from './scratch.mjs'
import { mkdirSync, writeFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

process.env.COWORK_CHROMIUM ??= chromiumPath()        // the runner's Preview actions drive Playwright's Chromium, where no Chrome is on PATH
const cw = scratch('canvas-workspace', 5886)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/canvas/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const HARNESS = 'scripted-canvas-agent'

// an invented checkout-app: what researcher's worktree starts from
const SEED = `${cw.DIR}/seed`, BARE = `${cw.DIR}/checkout-app.git`
const git = (cwd, ...args) => execFileSync('git', ['-c', 'user.name=Alex', '-c', 'user.email=alex@lumen.example', ...args], { cwd }).toString()
for (const [path, text] of Object.entries({
  'README.md': '# checkout-app\n\nCart, payment and order confirmation for Lumen Labs.\n',
  'src/tax.ts': "import { round } from './money'\nimport { rateFor } from './rates'\n\nexport async function taxFor(cart: Cart, to: Address) {\n  return round(cart.subtotal * rateFor(to.country))\n}\n",
  'test/tax.test.ts': "describe('taxFor', () => {\n  it('rounds each line like refunds do', async () => {\n    const tax = await taxFor(aCart(3), anAddress('DE'))\n    expect(tax).toBe(11.40)\n  })\n})\n",
})) { mkdirSync(`${SEED}/${path.split('/').slice(0, -1).join('/')}`, { recursive: true }); writeFileSync(`${SEED}/${path}`, text) }
git(SEED, 'init', '-q', '-b', 'main'); git(SEED, 'add', '.'); git(SEED, 'commit', '-q', '-m', 'Cart and tax'); git(cw.DIR, 'clone', '-q', '--bare', SEED, BARE)

const browser = await launch()
const S = await person(browser), A = await person(browser), R = await person(browser)
const s = S.page, a = A.page, r = R.page
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
const shot = async (p, name) => {
  await p.waitForFunction(() => document.getAnimations().every(x => x.playState !== 'running' || x.effect?.getTiming().iterations === Infinity))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
async function inTheme(p, theme, ready) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), theme)
  await p.reload(); await p.waitForSelector(ready)
}
const api = (p, method, path, body) => p.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])
const threadView = '[data-testid=thread-view]'
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 60000 })
let changes = null, preview = null
const changesCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${changes}"]`)
const previewCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${preview}"]`)
const previewPane = '[data-testid=canvas][data-kind=preview] [data-testid=preview]'
/** The preview's page in its frame, once the shop is drawn. */
async function previewFrame(p) {
  const f = await (await p.waitForSelector(`${previewPane} [data-testid=preview-frame]`, { timeout: 30000 })).contentFrame()
  await f.waitForSelector('[data-testid=tax]', { timeout: 30000 })
  return f
}
const pane = (p) => `[data-testid=canvas][data-canvas="${changes}"] [data-testid=changes]`
/** The files Changes lists, in order. */
const files = (p) => p.$$eval(`${pane(p)} [data-testid=changes-file]`, ls => ls.map(l => l.getAttribute('data-path')))
async function reply(p, text, words) {
  await p.fill(`${threadView} [data-testid=composer]`, text); await p.keyboard.press('Enter')
  return clean(await (await answered(p, words)).textContent())
}

let passed = false
try {
  await cw.startServer()

  // --- Sam sets the server up; Alex and Rosa join; Checkout app with its repository, Alex as a lead ---
  await s.goto(BASE)
  await setUp(s, 'sam', 'Sam')
  for (const [p, handle, name] of [[a, 'alex', 'Alex'], [r, 'rosa', 'Rosa']]) {
    const { body: { code } } = await api(s, 'POST', '/invites', {})
    await p.goto(`${BASE}/invite/${code}`); await ssoJoin(p, handle, name); await p.waitForSelector('[data-channel=general]')
  }
  const id = (h) => cw.sql(`select id from members where handle='${h}'`)[0][0]
  const { body: { id: project } } = await api(s, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [id('alex'), id('rosa'), id('sam')],
    folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect((await api(s, 'PUT', `/projects/${project}/members/${id('alex')}`, { role: 'lead' })).status === 200, 'Sam (an admin) made Checkout app with its repository, checkout-app on main, and Alex as a lead')

  // --- researcher, Alex's personal agent, on a real runner with the scripted harness ---
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Works on the checkout app')
  await a.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Show your changes beside the thread.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await a.textContent('[data-testid=runner-command]')).split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' })
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.keyboard.press('Escape')
  expect((await api(a, 'PUT', `/projects/${project}/agents/${id('researcher')}`, { takesWorkFrom: 'members' })).status === 200,
    'researcher, Alex\'s personal agent, runs on a real runner with the scripted harness and takes work from anyone in Checkout app')

  // --- Rosa asks researcher to wire Levy in: it edits its worktree and opens Changes, which opens by itself for Rosa; Sam opens its card ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Tax APIs: wire Levy in behind a flag (canvas:open-changes)')
  await r.keyboard.press('Enter')
  await toFullView(r)      // or Changes, opening by itself for her, takes her there first
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await s.goto(`${BASE}/c/${channel}/threads/${thread}`); await s.waitForSelector(threadView)
  await answered(r, 'Changes is beside the thread')
  const opened = cw.sql(`select stream_id, json_extract(data,'$.canvasId'), json_extract(data,'$.title'), json_extract(data,'$.input.agent') = ${id('researcher')} from events where type='CanvasOpened' and json_extract(data,'$.kind')='changes'`)
  changes = opened[0]?.[1]
  const branch = opened[0]?.[2]
  expect(opened.length === 1 && opened[0][0] === `canvas-${changes}` && /^cowork\/tax-apis-wire-levy-in-\d+$/.test(branch) && opened[0][3] === 1,
    `cowork_canvas_open opens Changes: CanvasOpened in ${opened[0]?.[0]}, titled with the thread's branch (${branch}), for researcher's own workspace`)
  await r.waitForSelector(`${pane(r)} [data-testid=changes-file]`)
  expect(JSON.stringify(await files(r)) === '["src/tax.ts","src/tax/levy.ts"]' && clean(await r.textContent(`${pane(r)} [data-testid=changes-summary]`)) === `${branch} against main · 2 files +13 −0`,
    `it opened by itself for Rosa, who started the thread: ${clean(await r.textContent(`${pane(r)} [data-testid=changes-summary]`))}`)
  expect(await r.isVisible('[data-testid=canvas-live]') && clean(await r.textContent('[data-testid=canvas-byline]')) === "from researcher's workspace",
    'its header says "live" where a version picker would be, and "from researcher\'s workspace"')
  const firstDiff = await r.$$eval(`${pane(r)} [data-testid=changes-diff] .ln`, ls => ls.map(l => l.getAttribute('data-kind')))
  expect(firstDiff[0] === 'hunk' && firstDiff.filter(k => k === 'add').length === 3, `the first file's diff: a hunk, three added lines (${firstDiff.join(' ')})`)
  await changesCard(s).waitFor()
  expect(clean(await changesCard(s).locator('[data-testid=canvas-card-meta]').textContent()).startsWith('changes · live'), `Sam gets its card in the thread: ${clean(await changesCard(s).locator('[data-testid=canvas-card-meta]').textContent())}`)
  await changesCard(s).locator('[data-testid=canvas-card-open]').click()
  await s.waitForSelector(`${pane(s)} [data-testid=changes-file]`)

  // --- researcher changes the test: Rosa's and Sam's Changes get it without a reload ---
  await reply(r, 'Make the tax test turn the flag on (canvas:edit-tests)', 'The tax test turns the levyTax flag on now')
  for (const [p, who] of [[r, 'Rosa'], [s, 'Sam']]) {
    await p.waitForSelector(`${pane(p)} [data-testid=changes-file][data-path="test/tax.test.ts"]`)
    expect(JSON.stringify(await files(p)) === '["src/tax.ts","src/tax/levy.ts","test/tax.test.ts"]', `${who}'s Changes shows the test's edit as researcher makes it, without a reload: ${(await files(p)).join(', ')}`)
  }

  // --- researcher reads Changes: the summary, as CoWork reads it out ---
  const told = await reply(r, 'What does your branch change? (canvas:read-changes)', 'Changes says')
  expect(told.includes(`${branch} against main: 3 files changed, +14 −0`), `researcher's cowork_canvas_read gives it the files and their counts: "${told}"`)

  // --- Rosa asks to try the checkout: researcher starts its dev server in the workspace and opens Preview; Rosa and Sam use the running page ---
  await reply(r, 'Run the checkout so Sam and I can try it (canvas:start-preview)', 'Preview is beside the thread')
  const pv = cw.sql(`select json_extract(data,'$.canvasId'), json_extract(data,'$.title'), json_extract(data,'$.input.port') from events where type='CanvasOpened' and json_extract(data,'$.kind')='preview'`)
  preview = pv[0]?.[0]; const port = pv[0]?.[2]
  expect(pv.length === 1 && pv[0][1] === `localhost:${port}`, `cowork_canvas_open opens Preview of researcher's dev server: CanvasOpened, canvas ${preview}, "${pv[0]?.[1]}"`)
  const rf = await previewFrame(r)
  const rosaAt = new URL(rf.url())
  expect(/^p\d+-\d+-[0-9a-z]+-[0-9a-f]{24}\.localhost$/.test(rosaAt.hostname) && rosaAt.port === new URL(BASE).port && clean(await rf.innerText('[data-testid=tax]')) === 'Tax · Germany 19% $11.40',
    `it opened by itself for Rosa: the running page, on a host of its own (${rosaAt.hostname.replace(/-[0-9a-f]{24}\./, '-…​.')}), not the app's`)
  expect(clean(await r.innerText(`${previewPane} [data-testid=preview-address]`)) === `localhost:${port} · from researcher's workspace`, `its address bar: "localhost:${port} · from researcher's workspace"`)
  const reachesTheApp = await rf.evaluate(base => fetch(base + '/api/bootstrap', { credentials: 'include' }).then(() => 'read it', () => 'blocked'), BASE)
  expect(reachesTheApp === 'blocked', 'the page in the preview can\'t read CoWork\'s API with Rosa\'s sign-in: the browser blocks it')
  await previewCard(s).waitFor()
  await previewCard(s).locator('[data-testid=canvas-card-open]').click()
  const sf = await previewFrame(s)
  expect(new URL(sf.url()).hostname !== rosaAt.hostname, 'Sam opens its card and gets the page at an address signed for him, not Rosa\'s')

  // --- researcher changes the page: the dev server's hot reload (a WebSocket through the relay) reloads Rosa's and Sam's previews by themselves ---
  await reply(r, 'Show the Levy tax in the checkout (canvas:edit-page)', 'The checkout uses Levy for tax now')
  for (const [f, who] of [[rf, 'Rosa'], [sf, 'Sam']]) {
    await f.waitForSelector('[data-testid=tax]:has-text("Levy")', { timeout: 20000 })
    expect(clean(await f.textContent('[data-testid=flag]')) === 'levyTax: on', `${who}'s preview reloaded by itself with the edit (the dev server's WebSocket reached the page through the relay)`)
  }
  await s.click(`${previewPane} [data-testid=preview-reload]`)
  await s.frameLocator(`${previewPane} [data-testid=preview-frame]`).locator('[data-testid=tax]:has-text("Levy")').waitFor({ timeout: 20000 })
  ok('Sam\'s reload button loads the page again')
  const said = await reply(r, 'Is the checkout up? (canvas:read-preview)', 'Preview says')
  expect(said.includes(`localhost:${port} answers 200 OK, page title "Lumen shop"`), `researcher's cowork_canvas_read gives it the address, the status and the page's title: "${said}"`)
  const tried = await reply(r, 'Try the checkout as a shopper would (canvas:preview-act)', 'Tried the checkout in the preview')
  const acted = cw.sql(`select json_extract(data,'$.action'), json_extract(data,'$.text') from events where type='CanvasActed' and json_extract(data,'$.kind')='preview' order by position`)
  expect(/its total is \$71\.40; clicking Pay shows Paid; and its screenshot is a [\d,]+ byte PNG/.test(tried) && acted.map(a => a[0]).join() === 'read,click,screenshot',
    `researcher reads the checkout, clicks Pay and takes a screenshot with Preview's actions, in a headless browser its runner drives beside the dev server: "${tried}"; recorded: ${acted.map(a => a[1]).join(' | ')}`)

  // --- screenshots: Rosa's and Sam's Changes, dark and light, a file picked, and on a phone ---
  for (const theme of ['dark', 'light']) {
    for (const [p, who] of [[r, 'rosa'], [s, 'sam']]) {
      await inTheme(p, theme, threadView)
      await changesCard(p).locator('[data-testid=canvas-card-open]').click(); await p.waitForSelector(`${pane(p)} [data-testid=changes-file]`)
      await shot(p, `${who}-changes-${theme}`)
    }
    await s.click(`${pane(s)} [data-testid=changes-file][data-path="test/tax.test.ts"]`)
    await s.waitForSelector(`${pane(s)} [data-testid=changes-diff][data-path="test/tax.test.ts"]`)
    await shot(s, `sam-changes-test-${theme}`)
    await s.setViewportSize(PHONE); await s.waitForSelector('[data-testid=canvas-back]'); await s.waitForSelector(`${pane(s)} [data-testid=changes-file]`)
    await shot(s, `sam-changes-phone-${theme}`)
    await s.setViewportSize(DESKTOP)
  }

  // --- screenshots: Rosa's and Sam's Preview, dark and light, and on a phone; and researcher's Preview actions in Rosa's thread ---
  for (const theme of ['dark', 'light']) {
    await inTheme(r, theme, threadView)
    await previewCard(r).locator('[data-testid=canvas-card-open]').click(); await previewFrame(r)
    const acts = r.locator(`${threadView} [data-testid=tool-run]`).last()
    await acts.locator('[data-testid=tool-run-summary]').click()
    await r.locator(`${threadView} [data-post]`).last().scrollIntoViewIfNeeded()
    await shot(r, `rosa-preview-act-${theme}`)
    for (const [p, who] of [[r, 'rosa'], [s, 'sam']]) {
      await inTheme(p, theme, threadView)
      await previewCard(p).locator('[data-testid=canvas-card-open]').click(); await previewFrame(p)
      await shot(p, `${who}-preview-${theme}`)
    }
    await s.setViewportSize(PHONE); await s.waitForSelector('[data-testid=canvas-back]'); await previewFrame(s)
    await shot(s, `sam-preview-phone-${theme}`)
    await s.setViewportSize(DESKTOP)
  }

  // --- the runner stops: Changes says it's waiting for researcher's runner, over the last changes it had ---
  await cw.stopRunner()
  for (const theme of ['dark', 'light']) {
    await inTheme(s, theme, threadView)
    await changesCard(s).locator('[data-testid=canvas-card-open]').click()
    await s.waitForSelector(`${pane(s)} [data-testid=changes-waiting]`, { timeout: 30000 })
    if (theme === 'dark') expect(clean(await s.textContent(`${pane(s)} [data-testid=changes-waiting] b`)) === "Waiting for researcher's runner" && (await files(s)).length === 5,
      `with researcher's runner stopped, Sam's Changes says "Waiting for researcher's runner", over the last changes it had (${(await files(s)).length} files)`)
    await shot(s, `sam-changes-waiting-${theme}`)
    await previewCard(s).locator('[data-testid=canvas-card-open]').click()
    await s.waitForSelector(`${previewPane} [data-testid=preview-waiting]`, { timeout: 30000 })
    if (theme === 'dark') expect(clean(await s.textContent(`${previewPane} [data-testid=preview-waiting] b`)) === "Waiting for researcher's runner",
      'and Sam\'s Preview says "Waiting for researcher\'s runner"')
    await shot(s, `sam-preview-waiting-${theme}`)
  }

  // --- project settings: Changes among the built-in kinds ---
  await a.goto(`${BASE}/p/${project}`); await a.waitForSelector('[data-testid=project-canvases] [data-canvas-kind=changes]')
  expect(clean(await a.innerText('[data-testid=project-canvases] [data-canvas-kind=changes]')).toLowerCase().startsWith('changes changes the thread workspace\'s diff against its branch, from the runner built in')
    && clean(await a.innerText('[data-testid=project-canvases] [data-canvas-kind=preview]')).toLowerCase().startsWith('preview preview a dev server in the thread\'s workspace, relayed through its runner built in'),
    `Alex's project settings list Changes and Preview among the built-in kinds: ${clean(await a.innerText('[data-testid=project-canvases] [data-canvas-kind=preview]'))}`)
  for (const theme of ['dark', 'light']) {
    await inTheme(a, theme, '[data-testid=project-canvases] [data-canvas-kind=changes]')
    await a.locator('[data-testid=project-canvases]').scrollIntoViewIfNeeded()
    await shot(a, `project-canvases-changes-${theme}`)
  }
  ok(`screenshots of Changes and Preview, dark and light, in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
  console.log('CANVAS WORKSPACE END TO END PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server))
  console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner))
  try { await s.screenshot({ path: `${SHOTS}failed-sam.png` }); await a.screenshot({ path: `${SHOTS}failed-alex.png` }); await r.screenshot({ path: `${SHOTS}failed-rosa.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}
