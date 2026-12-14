// A canvas service, end to end: three people signed in through Dex, the Forge example (examples/canvas-services/forge) with its own process,
// forge-service, against the stub forge. Run on the dev machine and in CI (.github/workflows/ci.yml, "Canvas end to end"); the screenshots of a
// service package, a service kind's canvas, an action that asks and a service gone offline come from this run.
// The demo: Sam sets the server up (an admin); Alex and Rosa join; Checkout app has Alex as a lead and Rosa as a contributor → Sam installs the
// Forge package after seeing what it declares (a service kind; merge asks), and gets forge-service's one-time code; its row says it hasn't
// connected yet → forge-service enrols with the code and connects (CanvasServiceEnrolled, CanvasServiceConnected); the row says it's online →
// Alex turns Forge on in Checkout app → researcher, Alex's personal agent on a real runner with the scripted harness, opens "PR 42" in Rosa's
// thread; forge-service gives its state (a version by forge-service), drawn by the Forge's frame → Rosa asks researcher to merge it: merge is
// declared with asks, so Alex (who answers for researcher) gets Allow and Deny and Rosa sees "researcher is waiting for Alex" → Alex allows;
// forge-service merges it on the forge with its own token and pushes the new state; the canvas shows it merged, and researcher's
// cowork_canvas_act returns "Merged pull request 42 into main." → forge-service stops: past the grace period the canvas says "Waiting for
// forge-service", and an action researcher asks for then waits → forge-service starts again, the action runs, and its comment shows.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-services.mjs
//   PORT (default 5885), FORGE_PORT (default 5895), SHOTS_DIR (default docs/screens/canvas/), COWORK_CONFIGURATION (default Debug); build web/
//   and the server first, and `bun install` in examples/canvas-services/forge.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO, toFullView, until } from './scratch.mjs'
import { mkdirSync, createWriteStream } from 'node:fs'
import { execFileSync, spawn } from 'node:child_process'

process.env.COWORK_CANVAS_SERVICE_GRACE_SECONDS ??= '2'      // the scratch server counts forge-service offline after 2 s, not 30
process.env.COWORK_CANVAS_ACT_WAIT_SECONDS ??= '120'          // researcher's cowork_canvas_act waits while the screenshots of its ask are taken
const cw = scratch('canvas-services', 5885)
const { BASE } = cw
const FORGE_PORT = process.env.FORGE_PORT ?? '5895'
const FORGE = `${REPO}/examples/canvas-services/forge`
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/canvas/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const HARNESS = 'scripted-canvas-agent'

// the Forge package, zipped in its folder as an admin would (python3's zipfile: no zip CLI needed)
const ZIP = `${cw.DIR}/forge-0.2.0.zip`
execFileSync('python3', ['-I', '-c', `import sys,zipfile,pathlib
root=pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2],'w') as z:
  [z.write(p, 'forge/'+p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]`, `${FORGE}/package`, ZIP])

// the stub forge and forge-service: node processes with their output in log files, stopped by their own group
const procs = []
function node(label, args, env) {
  const log = createWriteStream(`${cw.DIR}/${label}.log`)
  const p = spawn('node', args, { cwd: FORGE, env: { ...process.env, ...env }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  p.log = ''
  for (const s of [p.stdout, p.stderr]) s.on('data', d => { p.log += d; log.write(d) })
  procs.push(p)
  return p
}
const stop = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
const FORGE_ENV = { FORGE_URL: `http://127.0.0.1:${FORGE_PORT}`, FORGE_TOKEN: 'stub-forge-token', FORGE_POLL_MS: '1000', FORGE_SERVICE_HOST: 'forge-box', FORGE_SERVICE_HOME: `${cw.DIR}/forge-service` }
let service = null
const startService = (code) => { service = node('forge-service', ['service.mjs', '--server', BASE, ...(code ? ['--code', code] : [])], FORGE_ENV) }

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
async function openPackages() {
  await s.click('[data-testid=server-menu]'); await s.click('[data-testid=menu-canvas-packages]')
  await s.waitForSelector('[data-testid=canvas-packages] [data-package=plan]')
}
const serviceRow = '[data-testid=canvas-packages] [data-package=forge] [data-testid=package-service]'
const threadView = '[data-testid=thread-view]'
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 90000 })
let pr = null
const prCard = (p) => p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${pr}"]`)
/** The pull request's page in the canvas's frame, once forge-service's state is drawn there in CoWork's theme. */
const BACKGROUND = { dark: 'rgb(27, 27, 32)', light: 'rgb(255, 255, 255)' }
async function prFrame(p, theme = 'dark', status = null) {
  const f = await (await p.waitForSelector(`[data-testid=canvas][data-canvas="${pr}"] [data-testid=canvas-frame]`)).contentFrame()
  await f.waitForSelector(status ? `[data-testid=pr][data-status=${status}]` : '[data-testid=pr]', { timeout: 30000 })
  await f.waitForFunction(bg => getComputedStyle(document.body).backgroundColor === bg, BACKGROUND[theme])
  return f
}
const openPr = async (p) => { await prCard(p).waitFor(); await prCard(p).locator('[data-testid=canvas-card-open]').click() }

let passed = false
try {
  if (execFileSync('ss', ['-ltnH', `sport = :${FORGE_PORT}`]).toString().trim()) throw new Error(`FAILED: something already listens on port ${FORGE_PORT}; pass FORGE_PORT=<a free one>`)
  const stub = node('stub-forge', ['stub-forge.mjs'], { STUB_FORGE_PORT: FORGE_PORT, STUB_FORGE_TOKEN: FORGE_ENV.FORGE_TOKEN })
  await until('the stub forge to listen', () => stub.log.includes('stub forge on'))
  await cw.startServer()

  // --- Sam sets the server up; Alex and Rosa join; Checkout app with Alex as a lead and Rosa as a contributor ---
  await s.goto(BASE)
  await setUp(s, 'sam', 'Sam')
  for (const [p, handle, name] of [[a, 'alex', 'Alex'], [r, 'rosa', 'Rosa']]) {
    const { body: { code } } = await api(s, 'POST', '/invites', {})
    await p.goto(`${BASE}/invite/${code}`); await ssoJoin(p, handle, name); await p.waitForSelector('[data-channel=general]')
  }
  const id = (h) => cw.sql(`select id from members where handle='${h}'`)[0][0]
  const { body: { id: project } } = await api(s, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [id('alex'), id('rosa')],
    channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect((await api(s, 'PUT', `/projects/${project}/members/${id('alex')}`, { role: 'lead' })).status === 200, 'Sam (an admin) made Checkout app, with Alex as a lead and Rosa as a contributor')

  // --- Sam installs the Forge, after seeing what it declares: a service kind, and merge asks (dark and light) ---
  for (const theme of ['light', 'dark']) {
    await inTheme(s, theme, '[data-channel=general]')
    await openPackages()
    await s.click('[data-testid=install-package]')
    await s.setInputFiles('[data-testid=package-file]', ZIP)
    await s.waitForSelector('[data-testid=package-declares]')
    const declares = clean(await s.innerText('[data-testid=package-declares]'))
    expect(/Kinds forge service/.test(declares) && /Actions merge asks comment/.test(declares) && await s.isVisible('[data-testid=package-service-note]'),
      `choosing forge-0.2.0.zip (${theme}) shows a service kind whose merge asks: ${declares.slice(declares.indexOf('Kinds'), declares.indexOf('Kinds') + 60)}…`)
    await shot(s, `forge-install-${theme}`)
    if (theme === 'light') { await s.click('button:has-text("Cancel")'); await s.keyboard.press('Escape') }
  }
  await s.click('[data-testid=do-install]')
  await s.waitForSelector('[data-testid=service-code]')
  const code = clean(await s.textContent('[data-testid=service-code-value]'))
  const issued = cw.sql(`select type from events where stream_id='canvas-service-forge' order by version`).map(x => x[0])
  expect(/^[A-Z0-9]{4}-[A-Z0-9]{4}$/.test(code) && issued.join() === 'CanvasServiceCodeIssued' && clean(await s.textContent(serviceRow)) === "forge-service hasn't connected yet",
    `Sam installs it (CanvasPackageInstalled) and gets forge-service's one-time code, ${code} (CanvasServiceCodeIssued); the row says "forge-service hasn't connected yet"`)
  await shot(s, 'forge-installed-dark')

  // --- forge-service enrols with the code and connects; the row says it's online ---
  startService(code)
  await s.waitForSelector(`${serviceRow}[data-status=online]`, { timeout: 30000 })
  const connected = cw.sql(`select type from events where stream_id='canvas-service-forge' order by version`).map(x => x[0])
  expect(connected.join() === 'CanvasServiceCodeIssued,CanvasServiceEnrolled,CanvasServiceConnected',
    `forge-service trades the code for a token (CanvasServiceEnrolled), connects to /hubs/canvas and declares Forge's canvas.json (CanvasServiceConnected): "${clean(await s.textContent(serviceRow))}"`)
  await shot(s, 'forge-online-dark')
  await s.keyboard.press('Escape')

  // --- Alex, a lead, turns Forge on in Checkout app ---
  expect((await api(a, 'PUT', `/projects/${project}/canvas-packages/forge`, { enabled: true })).status === 200
    && (await api(r, 'GET', `/canvas-kinds?projectId=${project}`)).body.some(k => k.id === 'forge' && k.drawn === 'service' && k.service === 'forge-service'),
    'Alex turns Forge on in Checkout app: its kinds now have forge, drawn by forge-service')

  // --- researcher, Alex's personal agent, on a real runner with the scripted harness ---
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Works on the checkout app')
  await a.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await a.textContent('[data-testid=runner-command]')).split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'alex-laptop' })
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.keyboard.press('Escape')
  expect((await api(a, 'PUT', `/projects/${project}/agents/${id('researcher')}`, { takesWorkFrom: 'members' })).status === 200,
    'researcher, Alex\'s personal agent, runs on a real runner with the scripted harness and takes work from anyone in Checkout app')

  // --- Rosa asks for pull request 42: researcher opens it; forge-service gives its state; it opens by itself for Rosa ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Open pull request 42 on the forge beside this thread, please (canvas:open-pr)')
  await r.keyboard.press('Enter')
  await toFullView(r)
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await answered(r, 'Pull request 42 is beside the thread')
  pr = cw.sql(`select json_extract(data,'$.canvasId') from events where type='CanvasOpened' and json_extract(data,'$.kind')='forge'`)[0]?.[0]
  const rf = await prFrame(r, 'dark', 'open')
  const byService = cw.sql(`select version, by_service from canvas_versions where canvas_id=${pr} order by version`)
  expect(byService.length === 2 && byService[1][1] === 'forge' && clean(await rf.textContent('h1')) === 'Add Levy tax adapter #42'
    && clean(await r.textContent('[data-testid=canvas-byline]')) === 'from forge-service',
    `researcher opens "PR 42" (CanvasOpened, v1); forge-service answers Open with the pull request (v2, by forge-service), drawn by Forge's frame for Rosa: "${clean(await rf.textContent('h1'))}"`)
  await a.goto(`${BASE}/c/${channel}/threads/${thread}`); await a.waitForSelector(threadView)
  await openPr(a); await prFrame(a, 'dark', 'open')

  // --- Rosa asks researcher to merge it: merge asks, so Alex gets Allow and Deny, and Rosa sees that it waits for Alex ---
  await r.fill(`${threadView} [data-testid=composer]`, '@researcher Looks good on the preview. Go ahead and merge it (canvas:merge-pr)')
  await r.keyboard.press('Enter')
  const ask = `${threadView} [data-testid=canvas-action-ask][data-status=pending]`
  await a.waitForSelector(`${ask} [data-answer=allow]`, { timeout: 30000 })
  await r.waitForSelector(`${ask} [data-testid=ask-waiting]`)
  const requested = cw.sql(`select json_extract(data,'$.asks') from events where type='CanvasActionRequested'`)
  expect(requested.length === 1 && requested[0][0] === 1 && cw.sql(`select count(*) from events where type='CanvasActionStarted'`)[0][0] === 0
    && clean(await r.textContent(`${ask} [data-testid=ask-waiting]`)) === 'researcher is waiting for Alex',
    `researcher's cowork_canvas_act records CanvasActionRequested (asks); Run action raises the ask: Alex gets Allow and Deny, Rosa sees "${clean(await r.textContent(`${ask} [data-testid=ask-waiting]`))}", and nothing has started`)
  for (const theme of ['dark', 'light']) {
    for (const [p, who] of [[a, 'alex'], [r, 'rosa']]) {
      await inTheme(p, theme, ask)
      await openPr(p); await prFrame(p, theme, 'open')
      await p.locator(ask).scrollIntoViewIfNeeded()
      await shot(p, `forge-ask-${who}-${theme}`)
    }
  }

  // --- Alex allows it: forge-service merges with its own token and pushes the new state; researcher's tool returns the outcome ---
  await a.click(`${ask} [data-answer=allow]`)
  const said = clean(await (await answered(r, 'Merged pull request 42 into main')).textContent())
  const af = await prFrame(a, 'light', 'merged')
  const facts = cw.sql(`select type from events where stream_id like 'canvas-action-%' order by position`).map(x => x[0])
  expect(facts.join() === 'CanvasActionRequested,CanvasActionStarted,CanvasActed' && cw.sql(`select count(*) from events where type='PermissionGranted'`)[0][0] === 1,
    `Alex allows (PermissionGranted); Run action sends it once (CanvasActionStarted) and forge-service's Outcome records CanvasActed: ${facts.join(', ')}`)
  expect(/Merged by forge-service for researcher, allowed by Alex/.test(clean(await af.textContent('[data-testid=pr-acts]'))) && said.includes('Merged pull request 42 into main.'),
    `the canvas shows it merged ("${clean(await af.textContent('[data-testid=pr-acts]'))}"), and researcher's cowork_canvas_act returned "Merged pull request 42 into main."`)
  await r.waitForSelector(`${threadView} [data-testid=canvas-action-ask-answered]:has-text("Merged pull request 42")`)
  for (const theme of ['dark', 'light']) {
    await inTheme(r, theme, threadView)
    await openPr(r); await prFrame(r, theme, 'merged')
    await shot(r, `forge-merged-rosa-${theme}`)
  }

  // --- forge-service stops: past the grace period the canvas says it waits for it, and an action asked for then waits too ---
  await stop(service)
  await r.waitForSelector('[data-testid=service-waiting]', { timeout: 30000 })
  expect(clean(await r.textContent('[data-testid=service-waiting] b')) === 'Waiting for forge-service' && await r.isVisible('[data-testid=canvas-tab-waiting]')
    && cw.sql(`select count(*) from events where type='CanvasServiceWentOffline'`)[0][0] === 1,
    'forge-service stops (CanvasServiceDisconnected), and past the grace period it is offline (CanvasServiceWentOffline): the canvas says "Waiting for forge-service", and its tab has a ring')
  await r.fill(`${threadView} [data-testid=composer]`, '@researcher Leave a note on the pull request that Levy is live (canvas:comment-pr)')
  await r.keyboard.press('Enter')
  await until('the comment to wait for forge-service', () => cw.sql(`select state from canvas_actions where action='comment'`)[0]?.[0] === 'requested')
  for (const theme of ['dark', 'light']) {
    await inTheme(r, theme, threadView)
    await openPr(r); await r.waitForSelector('[data-testid=service-waiting]'); await prFrame(r, theme, 'merged')
    await shot(r, `forge-offline-rosa-${theme}`)
  }
  await r.setViewportSize(PHONE); await r.waitForSelector('[data-testid=canvas-back]'); await prFrame(r, 'light', 'merged')
  await shot(r, 'forge-offline-rosa-phone-light')
  await r.setViewportSize(DESKTOP)
  await s.goto(BASE); await inTheme(s, 'dark', '[data-channel=general]'); await openPackages()
  await s.waitForSelector(`${serviceRow}[data-status=offline]`)
  await shot(s, 'forge-offline-packages-dark')
  await s.keyboard.press('Escape')

  // --- forge-service starts again with its token: the comment runs, and shows in the canvas ---
  startService()
  const commented = clean(await (await answered(r, 'Commented on pull request 42')).textContent())
  await r.waitForSelector('[data-testid=service-waiting]', { state: 'detached', timeout: 30000 })
  const rf2 = await prFrame(r, 'light', 'merged')
  await rf2.waitForSelector('[data-testid=pr-comment]:has-text("Levy is live")')
  expect(commented.includes('Commented on pull request 42.') && cw.sql(`select state from canvas_actions where action='comment'`)[0][0] === 'acted',
    'forge-service connects again; the comment that waited runs (CanvasActed), shows in the canvas, and researcher\'s tool returned "Commented on pull request 42."')
  await shot(r, 'forge-back-rosa-light')

  // --- researcher reads the pull request: its state, from forge-service ---
  await r.fill(`${threadView} [data-testid=composer]`, '@researcher Is it merged? (canvas:read-pr)'); await r.keyboard.press('Enter')
  const read = clean(await (await answered(r, 'Pull request 42 is merged')).textContent())
  expect(/says forge-service/.test(read), `researcher's cowork_canvas_read: "${read}"`)
  ok(`screenshots of the Forge, dark and light, in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
  console.log('CANVAS SERVICES END TO END PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server))
  console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner))
  console.log('--- forge-service log (tail) ---\n' + cw.tail(service))
  try { await s.screenshot({ path: `${SHOTS}failed-sam.png` }); await a.screenshot({ path: `${SHOTS}failed-alex.png` }); await r.screenshot({ path: `${SHOTS}failed-rosa.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  for (const p of procs.reverse()) await stop(p)
  await cw.stop()
  if (!passed) process.exitCode = 1
}
