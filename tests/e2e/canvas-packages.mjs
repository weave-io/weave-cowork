// Canvas packages, end to end: three people signed in through Dex. Run on the dev machine and in CI (.github/workflows/ci.yml, "Canvas end to
// end"); the screenshots of the Canvas packages dialog and of project settings' Canvases come from this run.
// The demo: Sam sets the server up (an admin); Alex and Rosa join; Checkout app has Alex as a lead and Rosa as a contributor → Sam opens Canvas
// packages (Diagram and Plan ship with CoWork), chooses the Board example's .zip (examples/canvas-packages/board) and sees what its canvas.json declares
// before installing it, then installs it (CanvasPackageInstalled) → Alex turns Board on in Checkout app's Canvases (CanvasPackageEnabled), and
// Checkout app's Canvas kinds have it → Rosa sees the same Canvases, read-only: only a lead can change them → screenshots, dark and light,
// and on a phone.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/canvas-packages.mjs
//   PORT (default 5887), SHOTS_DIR (default docs/screens/canvas/), COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { mkdirSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

const cw = scratch('canvas-packages', 5887)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/canvas/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// the Board example, zipped in its folder as an admin would (python3's zipfile: no zip CLI needed)
const ZIP = `${cw.DIR}/board-0.3.0.zip`
execFileSync('python3', ['-I', '-c', `import sys,zipfile,pathlib
root=pathlib.Path(sys.argv[1])
with zipfile.ZipFile(sys.argv[2],'w') as z:
  [z.write(p, 'board/'+p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]`, `${REPO}/examples/canvas-packages/board`, ZIP])

const browser = await launch()
const S = await person(browser), A = await person(browser), R = await person(browser)
const s = S.page, a = A.page, r = R.page
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
/** A screenshot once nothing is moving (a dialog's fade, a row's highlight). */
const shot = async (p, name) => {
  await p.waitForFunction(() => document.getAnimations().every(x => x.playState !== 'running' || x.effect?.getTiming().iterations === Infinity))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
/** The theme, as a person picks it (it's remembered per browser), and the page drawn again in it. */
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
async function chooseBoard() {
  await s.click('[data-testid=install-package]')
  await s.setInputFiles('[data-testid=package-file]', ZIP)
  await s.waitForSelector('[data-testid=package-declares]')
}

let passed = false
try {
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
    folder: { kind: 'repository', name: 'app', url: 'https://forge.lumen.example/lumen/checkout-app.git', branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect((await api(s, 'PUT', `/projects/${project}/members/${id('alex')}`, { role: 'lead' })).status === 200, 'Sam (an admin) made Checkout app, with Alex as a lead and Rosa as a contributor')

  // --- Sam: Canvas packages, and what the Board example's canvas.json declares before it's installed (dark and light) ---
  for (const theme of ['light', 'dark']) {
    await inTheme(s, theme, '[data-channel=general]')
    await openPackages()
    const rows = await s.$$eval('[data-testid=canvas-packages] [data-package]', ls => ls.map(l => l.getAttribute('data-package')))
    expect(JSON.stringify(rows) === '["diagram","plan"]', `Sam's Canvas packages (${theme}): Diagram and Plan, which ship with CoWork; nothing installed yet`)
    await shot(s, `packages-${theme}`)
    await chooseBoard()
    const declares = clean(await s.innerText('[data-testid=package-declares]'))
    expect(/^Id board Version 0\.3\.0 Title Board · from Lumen Labs/.test(declares) && /Kinds board frame/.test(declares),
      `choosing board-0.3.0.zip shows what its canvas.json declares, before anything is installed: ${declares.slice(0, 80)}…`)
    await shot(s, `packages-install-${theme}`)
    if (theme === 'light') { await s.click('button:has-text("Cancel")'); await s.keyboard.press('Escape') }
  }
  expect(cw.sql(`select count(*) from events where type like 'CanvasPackage%'`)[0][0] === 0, 'checking the package recorded nothing')
  await s.click('[data-testid=do-install]')
  await s.waitForSelector('[data-testid=package-installed]:has-text("Board is installed")')
  const installed = cw.sql(`select stream_id, actor_id = ${id('sam')}, json_extract(data,'$.version') from events where type='CanvasPackageInstalled'`)
  const stored = cw.sql(`select count(*) from canvas_package_files where package_id='board'`)[0][0]
  expect(installed.length === 1 && installed[0][0] === 'canvas-package-board' && installed[0][1] === 1 && installed[0][2] === '0.3.0' && stored === 7,
    `Install: CanvasPackageInstalled in canvas-package-board, by Sam, with its ${stored} files in the artifact store`)
  expect(clean(await s.textContent('[data-package=board] [data-testid=package-from]')).startsWith('Lumen Labs · installed by Sam'), 'Board is in the list, from Lumen Labs, installed by Sam')
  await shot(s, 'packages-installed-dark')
  await s.keyboard.press('Escape')

  // --- Alex, a lead, turns Board on for Checkout app; then its Canvas kinds have it ---
  await a.goto(`${BASE}/p/${project}`); await a.waitForSelector('[data-testid=project-canvases] [data-canvas-kind=board]')
  expect(!(await a.isChecked('[data-testid=canvas-switch-board]')) && await a.isChecked('[data-testid=canvas-switch-plan]'),
    'in Alex\'s project settings, Plan is on (it ships with CoWork) and Board is off until a lead turns it on')
  await a.click('[data-testid=canvas-switch-board]')
  await a.waitForSelector('[data-testid=canvas-saved]')
  const enabled = cw.sql(`select stream_id, actor_id = ${id('alex')} from events where type='CanvasPackageEnabled'`)
  const kinds = (await api(r, 'GET', `/canvas-kinds?projectId=${project}`)).body.map(k => k.id)
  expect(enabled.length === 1 && enabled[0][0] === `project-${project}` && enabled[0][1] === 1 && kinds.includes('board'),
    `Alex turns Board on: CanvasPackageEnabled in project-${project}, by Alex; Checkout app's kinds are now ${kinds.join(', ')}`)

  // --- Rosa, a contributor, sees the same, and can't change it ---
  await r.goto(`${BASE}/p/${project}`); await r.waitForSelector('[data-testid=project-canvases] [data-canvas-kind=board]')
  expect(await r.isDisabled('[data-testid=canvas-switch-board]') && await r.isChecked('[data-testid=canvas-switch-board]') && await r.isVisible('[data-testid=canvases-lead-only]'),
    'Rosa sees Board on, but its switch is disabled: "Only a lead can change these"')
  const refused = await api(r, 'PUT', `/projects/${project}/canvas-packages/board`, { enabled: false })
  expect(refused.status === 403, `and the server refuses her (${refused.status}: ${refused.body?.error})`)

  // --- screenshots: Alex's and Rosa's Canvases, dark and light, and Rosa's on a phone ---
  for (const theme of ['dark', 'light']) {
    for (const [p, who] of [[a, 'alex'], [r, 'rosa']]) {
      await inTheme(p, theme, '[data-testid=project-canvases] [data-canvas-kind=board]')
      await p.locator('[data-testid=project-canvases]').scrollIntoViewIfNeeded()
      await shot(p, `project-canvases-${who}-${theme}`)
    }
    await inTheme(s, theme, '[data-channel=general]'); await openPackages()
    if (theme === 'light') await shot(s, 'packages-installed-light')
    await s.keyboard.press('Escape')
    await r.setViewportSize(PHONE); await r.reload(); await r.waitForSelector('[data-testid=project-canvases] [data-canvas-kind=board]')
    await r.locator('[data-testid=project-canvases]').scrollIntoViewIfNeeded()
    await shot(r, `project-canvases-rosa-phone-${theme}`)
    await r.setViewportSize(DESKTOP)
  }
  ok(`screenshots of Canvas packages and project settings' Canvases, dark and light, in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
  console.log('CANVAS PACKAGES END TO END PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server))
  try { await shot(s, 'failed-sam'); await shot(a, 'failed-alex'); await shot(r, 'failed-rosa') } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}
