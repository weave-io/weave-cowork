// Live check: the Forge, a canvas service, with a REAL harness. A scratch server, a real runner and OpenCode 2.4.1 (with the person's own
// Copilot sign-in when it's there, tests/live/lib.mjs), forge-service against the stub forge (examples/canvas-services/forge), and a model that
// has to find the Forge among the kinds and use cowork_canvas_act on its own:
// Alex (an admin, and the lead of Checkout app) installs the Forge, starts forge-service with its one-time code and turns Forge on → asks
// researcher, his personal agent, to open pull request 42 on lumen/checkout-app and merge it → it opens the canvas (forge-service gives its
// state) and calls cowork_canvas_act merge, which asks Alex (who answers for researcher) → Alex allows → forge-service merges it on the stub
// forge and pushes the new state, and the model says it's merged.
// What the model writes varies, so the check looks at the events and the canvas, and prints the agent's answer for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5883 node tests/live/canvas-forge.mjs
//   (build web/, the server and the runner first, and `bun install` in examples/canvas-services/forge; SHOTS_DIR for the screenshots,
//   default ~/.cache/cowork-tmp/canvas-forge-shots/; FORGE_PORT, default 5896)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync, readFileSync, createWriteStream } from 'node:fs'
import { execFileSync, spawn } from 'node:child_process'
import { launch, person, expect, ok, setUp, MODEL } from './lib.mjs'
import { scratch, REPO } from '../e2e/scratch.mjs'

const cw = scratch('canvas-forge', 5883)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/canvas-forge-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const FORGE = `${REPO}/examples/canvas-services/forge`
const FORGE_PORT = process.env.FORGE_PORT ?? '5896'
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }
const ZIP = `${cw.DIR}/forge-0.2.0.zip`
execFileSync('python3', ['-I', '-c', `import sys,zipfile,pathlib
root=pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2],'w') as z:
  [z.write(p, 'forge/'+p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]`, `${FORGE}/package`, ZIP])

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
const until = async (what, probe, ms = 240000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }

const browser = await launch()
const A = await person(browser)
const a = A.page
const threadView = '[data-testid=thread-view]'
const events = (type) => cw.sql(`select stream_id, version, data, actor_id from events where type='${type}' order by position`)
const toolCalls = (tool) => cw.sql(`select json_extract(data,'$.refused'), json_extract(data,'$.detail') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='${tool}' order by position`)
const turnsEnded = () => cw.sql("select count(*) from events where type='TurnEnded'")[0][0]
const api = (method, path, body) => a.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])

let passed = false, service = null
try {
  const stub = node('stub-forge', ['stub-forge.mjs'], { STUB_FORGE_PORT: FORGE_PORT, STUB_FORGE_TOKEN: 'live-forge-token' })
  await until('the stub forge', () => stub.log.includes('stub forge on'), 15000)
  await cw.startServer()
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  const { body: { id: project } } = await api('POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', channels: [{ name: 'checkout-app', kind: 'text' }] })
  const installed = await a.evaluate(async (b64) => {
    const form = new FormData(); form.append('file', new Blob([Uint8Array.from(atob(b64), c => c.charCodeAt(0))], { type: 'application/zip' }), 'forge-0.2.0.zip')
    const res = await fetch('/api/canvas-packages', { method: 'POST', body: form })
    return { status: res.status, body: await res.json() }
  }, readFileSync(ZIP).toString('base64'))
  service = node('forge-service', ['service.mjs', '--server', BASE, '--code', installed.body.service.code],
    { FORGE_URL: `http://127.0.0.1:${FORGE_PORT}`, FORGE_TOKEN: 'live-forge-token', FORGE_SERVICE_HOME: `${cw.DIR}/forge-service`, FORGE_SERVICE_HOST: 'forge-box' })
  await until('forge-service to connect', () => events('CanvasServiceConnected').length === 1, 30000)
  expect((await api('PUT', `/projects/${project}/canvas-packages/forge`, { enabled: true })).status === 200,
    'Alex installs the Forge, starts forge-service with its one-time code (it connects), and turns Forge on for Checkout app')

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Works on the checkout app')
  await a.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask for something beside the thread.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await a.textContent('[data-testid=runner-command]')).split(' ').at(-1), { host: 'alex-laptop' })
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.keyboard.press('Escape')
  const researcher = cw.sql("select id from members where handle='researcher'")[0][0]
  expect((await api('PUT', `/projects/${project}/agents/${researcher}`, { takesWorkFrom: 'members' })).status === 200,
    `researcher runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}, in Checkout app`)

  // --- Alex asks for pull request 42, merged; the model finds the Forge, opens it and asks to merge it ---
  await a.click('[data-channel=checkout-app]')
  await a.fill('[data-testid=composer]', '@researcher Open pull request 42 on lumen/checkout-app beside this thread with CoWork\'s canvas tools, then merge it through the canvas.')
  await a.keyboard.press('Enter')
  await a.waitForSelector('[data-testid=thread-panel], [data-testid=thread-view]')
  if (await a.isVisible('[data-testid=thread-panel] [data-testid=open-full-view]')) await a.click('[data-testid=open-full-view]').catch(() => {})
  await a.waitForSelector(threadView)
  const opened = await until('the pull request\'s canvas', () => events('CanvasOpened').map(([, , d]) => JSON.parse(d)).find(d => d.kind === 'forge'))
  ok(`it asked for the kinds ${toolCalls('cowork_canvas_kinds').length} time(s), and opened canvas ${opened.canvasId}, "${opened.title}" with ${JSON.stringify(opened.input)}`)
  const ask = `${threadView} [data-testid=canvas-action-ask][data-status=pending] [data-answer=allow]`
  await a.waitForSelector(ask, { timeout: 240000 })
  const requested = events('CanvasActionRequested').map(([, , d]) => JSON.parse(d))
  expect(requested.some(r => r.action === 'merge' && r.asks), `the model called cowork_canvas_act merge (CanvasActionRequested, asks), and Alex, who answers for researcher, gets Allow and Deny`)
  await a.screenshot({ path: `${SHOTS}ask.png` })

  // --- Alex allows: forge-service merges it; the model says so ---
  await a.click(ask)
  await until('the merge', () => events('CanvasActed').length >= 1, 60000)
  const state = JSON.parse(cw.sql(`select state from canvases where id=${opened.canvasId}`)[0][0])
  expect(state.status === 'merged' && state.merged?.allowedBy === 'Alex', `forge-service merged it on the stub forge and pushed the new state: ${state.status}, allowed by ${state.merged?.allowedBy}`)
  await until('researcher\'s turn to end', () => turnsEnded() >= 1)
  const answer = clean(await a.locator(`${threadView} [data-post]`).last().textContent())
  ok(`the tool returned ${JSON.stringify(toolCalls('cowork_canvas_act').map(([refused, d]) => `${refused ? 'refused' : JSON.parse(d).state}`))}; researcher's answer: "${answer}"`)
  expect(/merged/i.test(answer), 'its answer says the pull request is merged')
  await a.screenshot({ path: `${SHOTS}merged.png` })
  passed = true
  console.log('CANVAS FORGE LIVE CHECK PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner, 40))
  console.log('--- forge-service log (tail) ---\n' + cw.tail(service))
  try { await a.screenshot({ path: `${SHOTS}failed.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  for (const p of procs.reverse()) await stop(p)
  await cw.stop()
  if (!passed) process.exitCode = 1
}
