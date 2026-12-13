// Live check: a plan canvas with a REAL harness. A scratch server, a real runner and OpenCode 2.4.1 (with the person's own Copilot sign-in when
// it's there, tests/live/lib.mjs), and a model that has to find and use CoWork's canvas tools on its own: Rosa asks researcher, her personal
// agent, to keep a plan for the Q1 launch → it opens one (cowork_canvas_kinds, cowork_canvas_open), which opens by itself beside Rosa's thread →
// Rosa ticks "Tax rounding" in the plan's frame → Rosa asks what changed → it reads the plan again (cowork_canvas_read), which says Rosa ticked
// it since its last read, and says so in the thread.
// What the model writes varies, so the check looks at the events and the plan, and prints the agent's answers for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5885 node tests/live/canvas-plan.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default ~/.cache/cowork-tmp/canvas-plan-shots/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync } from 'node:fs'
import { launch, person, expect, ok, setUp, MODEL } from './lib.mjs'
import { scratch } from '../e2e/scratch.mjs'

const cw = scratch('canvas-plan', 5885)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/canvas-plan-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// OpenCode's own config and sign-in in the runner's scratch XDG folders (scratch.mjs): edits allowed, no shell, no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }

const browser = await launch()
const R = await person(browser)
const r = R.page
const threadView = '[data-testid=thread-view]'
const events = (type) => cw.sql(`select stream_id, version, data, actor_id from events where type='${type}' order by position`)
const toolCalls = (tool) => cw.sql(`select json_extract(data,'$.refused'), json_extract(data,'$.detail') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='${tool}' order by position`)
const turnsEnded = () => cw.sql("select count(*) from events where type='TurnEnded'")[0][0]
const lastAnswer = async () => clean(await r.locator(`${threadView} [data-post]`).last().textContent())

let passed = false
try {
  await cw.startServer()
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  await r.click('[data-testid=create-channel]'); await r.fill('[name=name]', 'checkout-app'); await r.fill('[name=topic]', 'Cart, payment and order confirmation'); await r.click('button:has-text("Create channel")')
  await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.click('[data-testid=server-menu]'); await r.click('[data-testid=menu-invite-agent]')
  await r.fill('[name=handle]', 'researcher'); await r.fill('[name=about]', 'Plans and researches the checkout work')
  await r.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask for something beside the thread.')
  await r.fill('[name=harness]', HARNESS); await r.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await r.click('button:has-text("Create agent")')
  await r.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await r.textContent('[data-testid=runner-command]')).split(' ').at(-1), { host: 'build-01' })
  await r.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await r.check('[data-pick=checkout-app]'); await r.click('[data-testid=join-channels]'); await r.keyboard.press('Escape')
  await r.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok(`researcher runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}`)

  // --- Rosa asks for a plan; the model finds the canvas tools and opens one ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Keep a plan beside this thread, named "Q1 launch", with these steps: Compare three tax APIs (yours, done), Tax rounding (mine), Tell support what changes (Sam\'s). Use CoWork\'s canvas tools, then read the plan once so you know where it stands.')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel]'); await r.click('[data-testid=open-full-view]'); await r.waitForSelector(threadView)
  const until = async (what, probe, ms = 240000) => { const end = Date.now() + ms; for (;;) { const v = probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }
  await until('researcher\'s first turn to end', () => turnsEnded() >= 1)
  const opened = events('CanvasOpened')
  expect(opened.length === 1, `the model opened one canvas: ${opened.map(([s, v, d]) => `${s} v${v} ${JSON.parse(d).kind} "${JSON.parse(d).title}"`).join(', ')}`)
  const plan = JSON.parse(opened[0][2])
  const steps = plan.state?.steps ?? []
  expect(plan.kind === 'plan' && steps.length >= 3, `a plan with ${steps.length} steps: ${steps.map(s => `${s.done ? '☑' : '☐'} ${s.text}${s.owner ? ` (@${s.owner})` : ''}`).join('; ')}`)
  const reads = toolCalls('cowork_canvas_read')
  ok(`it read the plan ${reads.length} time(s) in its first turn; it said: "${await lastAnswer()}"`)
  await r.screenshot({ path: `${SHOTS}opened.png` })

  // --- the plan opened by itself for Rosa, drawn by Plan's page in the frame; she ticks Tax rounding there; the model reads it and says what changed ---
  const frame = await (await r.waitForSelector(`[data-testid=canvas][data-canvas="${plan.canvasId}"] [data-testid=canvas-frame]`, { timeout: 20000 })).contentFrame()
  await frame.waitForSelector('[data-testid=plan-step]')
  const rounding = frame.locator('[data-testid=plan-step]', { hasText: /rounding/i }).first()
  await rounding.click()
  await frame.locator('[data-testid=plan-step][aria-checked=true]', { hasText: /rounding/i }).first().waitFor()
  const ticked = events('CanvasStateChanged')
  expect(ticked.length === 1, `Rosa ticks "${clean(await rounding.textContent())}" in the plan's frame (CanvasStateChanged, version ${ticked[0]?.[1]})`)
  await r.screenshot({ path: `${SHOTS}ticked.png` })
  await r.fill(`${threadView} [data-testid=composer]`, 'I just ticked something in the plan. Read it and tell me what changed since you last read it.')
  await r.keyboard.press('Enter')
  await until('researcher\'s second turn to end', () => turnsEnded() >= 2)
  const later = toolCalls('cowork_canvas_read').slice(reads.length)
  expect(later.some(([refused]) => !refused), `the model read the plan again: ${later.map(([refused, d]) => refused ? 'refused' : `version ${JSON.parse(d).version}, last read ${JSON.parse(d).since ?? 'never'}`).join('; ')}`)
  const answer = await lastAnswer()
  ok(`researcher's answer: "${answer}"`)
  expect(/rosa|rounding|tick/i.test(answer), 'its answer names what Rosa changed')
  await r.screenshot({ path: `${SHOTS}read.png` })
  passed = true
  console.log('CANVAS PLAN LIVE CHECK PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner, 40))
  try { await r.screenshot({ path: `${SHOTS}failed.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}
