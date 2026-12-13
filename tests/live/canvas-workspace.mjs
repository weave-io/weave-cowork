// Live check: the workspace canvases with a REAL harness. A scratch server, a real runner and OpenCode 2.4.1 (with the person's own Copilot
// sign-in when it's there, tests/live/lib.mjs), and a model that has to find Changes among the kinds and use CoWork's canvas tools on its own:
// Alex (an admin) makes Checkout app with a repository (a scratch checkout-app) → asks researcher, his personal agent, in #checkout-app to add
// a flag and use it in src/tax.ts, then show its changes beside the thread → it edits its worktree and opens Changes (cowork_canvas_kinds,
// cowork_canvas_open), which opens by itself beside Alex's thread with the files it changed → Alex asks what its branch changes → it reads
// Changes (cowork_canvas_read) and says so in the thread.
// What the model writes varies, so the check looks at the events and at what Changes shows, and prints the agent's answers for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5884 node tests/live/canvas-workspace.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default ~/.cache/cowork-tmp/canvas-workspace-shots/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'
import { launch, person, expect, ok, setUp, MODEL } from './lib.mjs'
import { scratch } from '../e2e/scratch.mjs'

const cw = scratch('canvas-workspace-live', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/canvas-workspace-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// OpenCode's own config and sign-in in the runner's scratch XDG folders (scratch.mjs): edits allowed, no shell, no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }
// an invented checkout-app: what researcher's worktree starts from
const SEED = `${cw.DIR}/seed`, BARE = `${cw.DIR}/checkout-app.git`
const git = (cwd, ...args) => execFileSync('git', ['-c', 'user.name=Alex', '-c', 'user.email=alex@lumen.example', ...args], { cwd }).toString()
mkdirSync(`${SEED}/src`, { recursive: true })
writeFileSync(`${SEED}/README.md`, '# checkout-app\n')
writeFileSync(`${SEED}/src/tax.ts`, "import { round } from './money'\nimport { rateFor } from './rates'\n\nexport async function taxFor(cart: Cart, to: Address) {\n  return round(cart.subtotal * rateFor(to.country))\n}\n")
git(SEED, 'init', '-q', '-b', 'main'); git(SEED, 'add', '.'); git(SEED, 'commit', '-q', '-m', 'Cart and tax'); git(cw.DIR, 'clone', '-q', '--bare', SEED, BARE)

const browser = await launch()
const A = await person(browser)
const a = A.page
const threadView = '[data-testid=thread-view]'
const events = (type) => cw.sql(`select stream_id, version, data, actor_id from events where type='${type}' order by position`)
const toolCalls = (tool) => cw.sql(`select json_extract(data,'$.refused'), json_extract(data,'$.detail') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='${tool}' order by position`)
const turnsEnded = () => cw.sql("select count(*) from events where type='TurnEnded'")[0][0]
const lastAnswer = async () => clean(await a.locator(`${threadView} [data-post]`).last().textContent())
const api = (method, path, body) => a.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])

let passed = false
try {
  await cw.startServer()
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  const { status, body: { id: project } } = await api('POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation',
    folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect(status === 200, 'Alex makes Checkout app with its repository, checkout-app on main')

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Works on the checkout app')
  await a.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask for something beside the thread.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await a.textContent('[data-testid=runner-command]')).split(' ').at(-1), { host: 'build-01' })
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.keyboard.press('Escape')
  const researcher = cw.sql("select id from members where handle='researcher'")[0][0]
  expect((await api('PUT', `/projects/${project}/agents/${researcher}`, { takesWorkFrom: 'members' })).status === 200,
    `researcher runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}, in Checkout app`)

  // --- Alex asks for a change and to see it; the model edits its worktree and opens Changes ---
  await a.click('[data-channel=checkout-app]')
  await a.fill('[data-testid=composer]', '@researcher Add src/flags.ts exporting `export const flags = { levyTax: false }`, and make taxFor in src/tax.ts return 0 when flags.levyTax is on. Then show me your changes beside this thread with CoWork\'s canvas tools (look at the kinds first). Don\'t commit.')
  await a.keyboard.press('Enter')
  await a.waitForSelector('[data-testid=thread-panel]'); await a.click('[data-testid=open-full-view]'); await a.waitForSelector(threadView)
  const until = async (what, probe, ms = 300000) => { const end = Date.now() + ms; for (;;) { const v = probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }
  await until('researcher\'s first turn to end', () => turnsEnded() >= 1)
  const opened = events('CanvasOpened').map(([, , d]) => JSON.parse(d))
  ok(`it asked for the kinds ${toolCalls('cowork_canvas_kinds').length} time(s); it opened: ${opened.map(d => `canvas-${d.canvasId} ${d.kind} "${d.title}"`).join(', ') || 'nothing'}`)
  const changes = opened.find(d => d.kind === 'changes')
  expect(changes && changes.input.agent === researcher, `it opened Changes for its own workspace: "${changes?.title}"`)
  const pane = `[data-testid=canvas][data-canvas="${changes.canvasId}"] [data-testid=changes]`
  await a.waitForSelector(`${pane} [data-testid=changes-file]`, { timeout: 30000 })
  const shown = await a.$$eval(`${pane} [data-testid=changes-file]`, ls => ls.map(l => l.getAttribute('data-path')))
  expect(shown.includes('src/flags.ts') && shown.includes('src/tax.ts'), `Changes opened by itself beside Alex's thread with the files it changed: ${shown.join(', ')} (${clean(await a.textContent(`${pane} [data-testid=changes-summary]`))})`)
  ok(`it said: "${await lastAnswer()}"`)
  await a.screenshot({ path: `${SHOTS}changes.png` })

  // --- Alex asks what its branch changes; the model reads Changes ---
  const reads = toolCalls('cowork_canvas_read').length
  await a.fill(`${threadView} [data-testid=composer]`, 'Read your Changes canvas and tell me which files your branch changes, with their line counts.')
  await a.keyboard.press('Enter')
  await until('researcher\'s second turn to end', () => turnsEnded() >= 2)
  const later = toolCalls('cowork_canvas_read').slice(reads)
  expect(later.some(([refused]) => !refused), `the model read Changes: ${later.map(([refused, d]) => refused ? 'refused' : `canvas ${JSON.parse(d).canvasId}, ${JSON.parse(d).kind}`).join('; ')}`)
  const answer = await lastAnswer()
  ok(`researcher's answer: "${answer}"`)
  expect(/flags\.ts/.test(answer) && /tax\.ts/.test(answer), 'its answer names the files its branch changes')
  await a.screenshot({ path: `${SHOTS}read.png` })
  passed = true
  console.log('CANVAS WORKSPACE LIVE CHECK PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner, 40))
  try { await a.screenshot({ path: `${SHOTS}failed.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}
