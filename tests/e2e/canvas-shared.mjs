// A canvas package with shared state and presence, end to end (writing together, decision 9): two people signed in through Dex, a real runner
// and the scripted harness (scripted_canvas_agent.py, no model).
// The demo: Alex sets up Lumen Labs and installs the Notes example (examples/canvas-packages/notes, "state": { "shared": true }), makes
// Checkout app with Rosa in it and turns Notes on there; researcher, Alex's personal agent, takes work from anyone in it → Rosa asks for a
// wall of notes: researcher opens "Launch retro", which opens by itself for her, drawn by Notes' own page through the canvas SDK; Sam opens
// its card → Rosa adds a note and types in it: Sam sees her note and her words as she types, her note ringed in her colour with her name
// (presence from the page, through the SDK) → Sam types in the same note at the same moment: both keep what they typed (the Yjs document the
// page bundles, merged by CoWork) → both appear in the canvas header's faces → a reload of Sam's page brings the wall back as it is. Screenshots
// dark and light, and a recording of Rosa's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-shared.mjs
//   PORT (default 5882), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR (set: Rosa's view is recorded there as canvas-shared.webm),
//   COWORK_CONFIGURATION (default Debug); build web/, the server and the runner, and examples/canvas-packages/notes (bun run build), first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, toFullView } from './scratch.mjs'
import { mkdirSync, readFileSync, readdirSync, renameSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

const cw = scratch('canvas-shared', 5882)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// the Notes example, zipped as its README says: the page and its built script, not its sources or its build's node_modules
const ZIP = `${cw.DIR}/notes-0.1.0.zip`
execFileSync('python3', ['-I', '-c', `import sys,zipfile,pathlib
root=pathlib.Path(sys.argv[1]); keep=lambda p: not any(part in ('node_modules','src') for part in p.relative_to(root).parts) and p.name not in ('package.json','bun.lock','.gitignore')
with zipfile.ZipFile(sys.argv[2],'w') as z:
  [z.write(p, 'notes/'+p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file() and keep(p)]`, `${REPO}/examples/canvas-packages/notes`, ZIP])

const browser = await launch()
const A = await person(browser)
const R = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const S = await person(browser)
const a = A.page, r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const pause = (p, ms) => p.waitForTimeout(ms)       // only to let a recording show a move; nothing waits on it
const api = (p, method, path, body) => p.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])
const id = (h) => cw.sql(`select id from members where handle='${h}'`)[0][0]
let wall = null
/** The wall's page in someone's canvas frame, once Notes' page has drawn it. */
async function notesFrame(p) {
  const f = await (await p.waitForSelector(`${canvas}[data-canvas="${wall}"] [data-testid=canvas-frame]`)).contentFrame()
  await f.waitForSelector('#notes:not([aria-busy])')
  return f
}

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up; Rosa and Sam join; Notes installed and on in Checkout app; researcher takes work from anyone in it ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const { body: { code } } = await api(a, 'POST', '/invites', {})
    await p.goto(`${BASE}/invite/${code}`); await ssoJoin(p, handle, name); await p.waitForSelector('[data-channel=general]')
  }
  const installed = await a.evaluate(async b64 => {
    const form = new FormData()
    form.append('file', new Blob([Uint8Array.from(atob(b64), c => c.charCodeAt(0))], { type: 'application/zip' }), 'notes-0.1.0.zip')
    const res = await fetch('/api/canvas-packages', { method: 'POST', body: form })
    return { status: res.status, body: await res.json().catch(() => null) }
  }, readFileSync(ZIP).toString('base64'))
  expect(installed.status === 200 && installed.body.id === 'notes', `Alex installs the Notes example (${installed.status}: ${installed.body?.title ?? installed.body?.error})`)
  const { body: { id: project } } = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [id('rosa'), id('sam')],
    channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect((await api(a, 'PUT', `/projects/${project}/canvas-packages/notes`, { enabled: true })).status === 200, 'and turns it on in Checkout app')
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Runs the retro', harness: HARNESS, folder: `${cw.DIR}/agent`,
    instructions: 'You are researcher, on the Lumen Labs checkout app.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  expect((await api(a, 'PUT', `/projects/${project}/agents/${id('researcher')}`, { takesWorkFrom: 'members' })).status === 200, 'researcher runs on a real runner and takes work from anyone in Checkout app')

  // --- Rosa asks for a wall; it opens by itself for her; Sam opens its card ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher Open a wall of notes for the launch retro (canvas:open-notes)')
  await r.keyboard.press('Enter')
  await toFullView(r)
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await r.waitForSelector(`${threadView} [data-post]:has-text("The wall Launch retro is beside the thread")`, { timeout: 60000 })
  wall = cw.sql(`select id from canvases where thread_id=${thread} and kind='notes'`)[0][0]
  const rf = await notesFrame(r)
  expect(await rf.locator('[data-testid=notes-empty]').count() === 1, `researcher opens "Launch retro" (canvas ${wall}, its state shared): it opens by itself for Rosa, drawn by Notes' own page`)
  await s.goto(`${BASE}/c/${channel}/threads/${thread}`); await s.waitForSelector(threadView)
  await s.click(`${threadView} [data-testid=canvas-card][data-canvas="${wall}"] [data-testid=canvas-card-open]`)
  const sf = await notesFrame(s)
  ok('Sam opens its card')

  // --- Rosa adds a note and types; Sam sees it as she types, ringed in her colour ---
  await rf.click('[data-testid=notes-add]')
  await rf.waitForSelector('[data-testid=note] textarea:focus')
  await r.keyboard.type('Split payments went out on Tuesday.', { delay: 30 })
  await sf.waitForFunction(() => document.querySelector('[data-testid=note] textarea')?.value === 'Split payments went out on Tuesday.')
  ok('Rosa adds a note and types in it: Sam sees her words as she types (the page\'s Yjs document, relayed by CoWork through the SDK)')
  await sf.waitForSelector('[data-testid=note].with [data-testid=note-here] .who:text-is("Rosa")')
  ok('her note is ringed in her colour on Sam\'s wall, with her name: where she is, from her page, as presence')
  await s.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${id('rosa')}"]`)
  await r.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${id('sam')}"]`)
  ok('Rosa and Sam are in each other\'s canvas header')
  await pause(r, 800)
  await shot(s, 'canvas-shared-sam-sees-rosa-dark')

  // --- Sam types in the same note at the same moment: both keep what they typed ---
  await sf.click('[data-testid=note] textarea')
  await sf.evaluate(() => { const t = document.querySelector('[data-testid=note] textarea'); t.setSelectionRange(0, 0) })
  const typing = [s.keyboard.type('Retro: ', { delay: 40 }), r.keyboard.type(' Refunds next.', { delay: 40 })]
  await Promise.all(typing)
  const both = (f) => f.waitForFunction(() => { const v = document.querySelector('[data-testid=note] textarea')?.value ?? ''; return v.includes('Retro:') && v.includes('Refunds next.') && v.includes('Split payments went out') })
  await both(rf); await both(sf)
  const final = [await rf.$eval('[data-testid=note] textarea', t => t.value), await sf.$eval('[data-testid=note] textarea', t => t.value)]
  expect(final[0] === final[1], `Sam types at the start of the note while Rosa types at its end: both keep what they typed, the same on both walls ("${final[0]}")`)
  await rf.waitForSelector('[data-testid=note].with [data-testid=note-here] .who:text-is("Sam")')
  ok('and Rosa sees Sam in the note')
  await pause(r, 1000)
  await shot(r, 'canvas-shared-rosa-dark')

  // --- a second note from Sam; the wall comes back as it is after a reload, in light ---
  await sf.click('[data-testid=notes-add]')
  await sf.waitForSelector('[data-testid=note]:nth-child(2) textarea:focus')
  await s.keyboard.type('Ask support how the first week went.', { delay: 20 })
  await rf.waitForFunction(() => document.querySelectorAll('[data-testid=note]').length === 2)
  await pause(r, 800)
  await s.evaluate(t => localStorage.setItem('weave:theme', t), 'light')
  await s.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${wall}`)
  const sf2 = await notesFrame(s)
  await sf2.waitForFunction(() => [...document.querySelectorAll('[data-testid=note] textarea')].map(t => t.value).join('|').includes('Ask support'))
  expect(await sf2.locator('[data-testid=note]').count() === 2, 'Sam adds a second note; after a reload his wall comes back as everyone left it (what CoWork recorded, merged)')
  await pause(s, 800)
  await shot(s, 'canvas-shared-light')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await A.ctx.close(); await R.ctx.close(); await S.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'canvas-shared.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/canvas-shared.webm`) }
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
