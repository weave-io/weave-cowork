// Live check: the custom Board with a REAL harness. A scratch server, a real runner and OpenCode 2.4.1 (with the person's own Copilot sign-in
// when it's there, tests/live/lib.mjs), and a model that has to find Board among the kinds and use CoWork's canvas tools on its own:
// Alex (an admin, and the lead of Checkout app) installs the Board example (examples/canvas-packages/board) and turns it on for Checkout app →
// asks researcher, his personal agent, in #checkout-app to keep a launch board → it opens one (cowork_canvas_kinds, cowork_canvas_open), which
// opens by itself beside Alex's thread, drawn by Board's page → Alex moves a card in the frame → asks what moved → it reads the board again
// (cowork_canvas_read), which says Alex moved it since its last read, and says so in the thread.
// What the model writes varies, so the check looks at the events and the board, and prints the agent's answers for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5884 node tests/live/canvas-board.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default ~/.cache/cowork-tmp/canvas-board-shots/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync, readFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'
import { launch, person, expect, ok, setUp, MODEL } from './lib.mjs'
import { scratch, REPO } from '../e2e/scratch.mjs'

const cw = scratch('canvas-board', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/canvas-board-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// OpenCode's own config and sign-in in the runner's scratch XDG folders (scratch.mjs): edits allowed, no shell, no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }
// the Board example, zipped as an admin would
const ZIP = `${cw.DIR}/board-0.3.0.zip`
execFileSync('python3', ['-I', '-c', `import sys,zipfile,pathlib
root=pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2],'w') as z:
  [z.write(p, 'board/'+p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]`, `${REPO}/examples/canvas-packages/board`, ZIP])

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
  const { body: { id: project } } = await api('POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', channels: [{ name: 'checkout-app', kind: 'text' }] })
  const installed = await a.evaluate(async (b64) => {
    const form = new FormData(); form.append('file', new Blob([Uint8Array.from(atob(b64), c => c.charCodeAt(0))], { type: 'application/zip' }), 'board-0.3.0.zip')
    return (await fetch('/api/canvas-packages', { method: 'POST', body: form })).status
  }, readFileSync(ZIP).toString('base64'))
  const enabled = await api('PUT', `/projects/${project}/canvas-packages/board`, { enabled: true })
  expect(installed === 200 && enabled.status === 200, 'Alex installs the Board example and turns it on for Checkout app')

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Plans the checkout work')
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

  // --- Alex asks for a board; the model finds Board among the kinds and opens one ---
  await a.click('[data-channel=checkout-app]')
  await a.fill('[data-testid=composer]', '@researcher Keep a board beside this thread, named "Launch board", with three cards in To do: Price page copy (Sam\'s), Tell support what changes (Rosa\'s), Refund rounding check (mine), and one in Doing: Levy adapter behind a flag (yours). Use CoWork\'s canvas tools, then read the board once so you know where it stands.')
  await a.keyboard.press('Enter')
  await a.waitForSelector('[data-testid=thread-panel]'); await a.click('[data-testid=open-full-view]'); await a.waitForSelector(threadView)
  const until = async (what, probe, ms = 240000) => { const end = Date.now() + ms; for (;;) { const v = probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }
  await until('researcher\'s first turn to end', () => turnsEnded() >= 1)
  const kinds = toolCalls('cowork_canvas_kinds')
  const opened = events('CanvasOpened')
  ok(`it asked for the kinds ${kinds.length} time(s); it opened: ${opened.map(([s, v, d]) => `${s} v${v} ${JSON.parse(d).kind} "${JSON.parse(d).title}"`).join(', ') || 'nothing'}`)
  const board = opened.map(([, , d]) => JSON.parse(d)).find(d => d.kind === 'board')
  const cards = board?.state?.cards ?? []
  expect(board && cards.length >= 3, `a board with ${cards.length} cards: ${cards.map(c => `${c.text} [${c.column}]${c.owner ? ` (@${c.owner})` : ''}`).join('; ')}`)
  ok(`it read the board ${toolCalls('cowork_canvas_read').length} time(s) in its first turn; it said: "${await lastAnswer()}"`)
  await a.screenshot({ path: `${SHOTS}opened.png` })

  // --- the board opened by itself for Alex, drawn by Board's page in the frame; he moves a card there; the model reads it and says what moved ---
  const frame = await (await a.waitForSelector(`[data-testid=canvas][data-canvas="${board.canvasId}"] [data-testid=canvas-frame]`, { timeout: 20000 })).contentFrame()
  await frame.waitForSelector('[data-testid=board-card]')
  const card = frame.locator('[data-testid=board-card]', { hasText: /support/i }).first()
  const was = await card.evaluate(c => c.closest('[data-column]').dataset.column)
  await card.click()
  await until('the move to be recorded', () => events('CanvasStateChanged').length >= 1, 20000)
  const moved = events('CanvasStateChanged')
  expect(moved.length === 1, `Alex moves "${clean(await card.locator('.t').textContent())}" on from ${was} (CanvasStateChanged, version ${moved[0]?.[1]})`)
  await a.screenshot({ path: `${SHOTS}moved.png` })
  const reads = toolCalls('cowork_canvas_read').length
  await a.fill(`${threadView} [data-testid=composer]`, 'I just moved a card on the board. Read it and tell me what moved since you last read it.')
  await a.keyboard.press('Enter')
  await until('researcher\'s second turn to end', () => turnsEnded() >= 2)
  const later = toolCalls('cowork_canvas_read').slice(reads)
  expect(later.some(([refused]) => !refused), `the model read the board again: ${later.map(([refused, d]) => refused ? 'refused' : `version ${JSON.parse(d).version}, last read ${JSON.parse(d).since ?? 'never'}`).join('; ')}`)
  const answer = await lastAnswer()
  ok(`researcher's answer: "${answer}"`)
  expect(/support|alex|moved|doing/i.test(answer), 'its answer names what Alex moved')
  await a.screenshot({ path: `${SHOTS}read.png` })
  passed = true
  console.log('CANVAS BOARD LIVE CHECK PASSED')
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
