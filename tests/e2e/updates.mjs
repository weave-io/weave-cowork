// Updates, end to end (ideas/version-and-updates, slice 2): a scratch server, Alex (an admin) signed in twice, dark and light, and Rosa (not an
// admin), through Dex. The updater is the real single-host script (deploy/single-host/cowork-host.sh), sourced in a scratch HOME whose data
// folder is the scratch server's, with its build and its systemd stubbed: its reports go to the server with the token the server wrote.
// The demo: Alex opens Updates: no updater reports → the script says how it's set up and that main has nothing newer: up to date → main moves:
// 3 behind, 2 passed → an update starts and its build reaches its second step: updating, with the step it's on, its number out of how many
// and since when → its build fails twice, at the sandbox image: the bar appears for Alex by itself, with a dot on
// the server menu and on Updates, and Updates says why; Rosa sees no bar and no Updates, and is refused the view → an update works and
// automatic updates are turned off: the bar goes, and Updates says how to turn them on. Screenshots of each, dark and light, and on a phone.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/updates.mjs
//   PORT (default 5886), SHOTS_DIR (default docs/screens/version-and-updates/), COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin, ssoSignIn, openSettings } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { mkdirSync, symlinkSync, existsSync, readFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

const cw = scratch('updates', 5886)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/version-and-updates/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
// invented commits on main, newer than the one the scratch server runs
const NEXT = '4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e', LATER = '7aa31c4b2be0f17d4419a8c03e4b9a81c5d09d0b'

// The updater's scratch HOME: its data folder ($HOME/.local/share/cowork-host/data) is the scratch server's, where the server wrote the token.
const UPDATER_HOME = `${cw.DIR}/updater-home`
/** Runs some of cowork-host.sh's own functions, as auto-update does, against the scratch server. Its machine is "lumen-host" and its clone
 *  ~/cowork, so the screens show neither this machine's name nor its paths. */
function updater(commands) {
  return execFileSync('bash', ['-c', `. "${REPO}/deploy/single-host/cowork-host.sh"
hostname() { echo lumen-host; }
systemctl() { :; }
${commands}`], { env: { ...process.env, HOME: UPDATER_HOME, COWORK_HOST_REPO: `${UPDATER_HOME}/cowork`, COWORK_HOST_REPORT_URL: `${BASE}/api/hosting/updates` }, stdio: ['ignore', 'pipe', 'pipe'] }).toString()
}
/** An update whose build fails at the sandbox image, as on the demo on 13 December 2026: update_to with the build stubbed. */
const aFailingUpdate = (from, to) => updater(`build_commit() { printf '%s\\n' '== [1/4] Building the web app from ~/cowork' '== [2/4] Building the server and the runner' '== [3/4] Building the sandbox image (OpenCode 2.4.1 from npm, checked)' '$ deploy/sandbox/fetch-gvisor.sh' 'tar (child): bzip2: Cannot exec: No such file or directory' 'tar: Child returned status 2' 'tar: Error is not recoverable: exiting now'; return 1; }
update_to ${from} ${to} || true`)

const browser = await launch()
const GB = { locale: 'en-GB', timezoneId: 'Europe/Amsterdam' }       // times as the prototype writes them: "13 Dec, 09:10"
const AD = await person(browser, { colorScheme: 'dark', ...GB }), AL = await person(browser, GB), R = await person(browser, { colorScheme: 'dark', ...GB })
const ad = AD.page, al = AL.page, r = R.page
/** A screenshot once nothing is moving (a dialog's fade, a row's highlight). */
const shot = async (p, name) => {
  await p.waitForFunction(() => document.getAnimations().every(x => x.playState !== 'running' || x.effect?.getTiming().iterations === Infinity))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
async function inTheme(p, theme) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), theme)
  await p.reload(); await p.waitForSelector('[data-channel=general]')
}
const stateOf = async (p, kind) => clean(await (await p.waitForSelector(`[data-testid=updates-state][data-state="${kind}"]`)).textContent())
async function openUpdates(p) {
  if (await p.$('[data-testid=updates-state]')) return
  await openSettings(p, 'updates')
  await p.waitForSelector('[data-testid=updates-state]')
}
/** Each of Alex's browsers shows Updates in `kind`, and both are photographed: `updates-<name>-dark` and `-light`. */
async function bothShow(kind, name) {
  for (const [p, theme] of [[ad, 'dark'], [al, 'light']]) { await openUpdates(p); await stateOf(p, kind); await shot(p, `updates-${name}-${theme}`) }
}

let passed = false
try {
  await cw.startServer()
  mkdirSync(`${UPDATER_HOME}/.local/share/cowork-host`, { recursive: true })
  symlinkSync(`${cw.DIR}/data`, `${UPDATER_HOME}/.local/share/cowork-host/data`)

  // --- the server wrote the updater's token, for its user only ---
  const tokenFile = `${cw.DIR}/data/updater.token`
  expect(existsSync(tokenFile) && (execFileSync('stat', ['-c', '%a', tokenFile]).toString().trim() === '600'), 'the server wrote the updater’s token to its data folder, readable by its user only (600)')
  const refused = await fetch(`${BASE}/api/hosting/updates`, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: 'Bearer not-the-token' }, body: '{"report":"main","behind":1,"passed":1}' })
  expect(refused.status === 401, 'a report without the updater’s token is refused (401)')

  // --- Alex sets the server up; Rosa joins; Alex signs in again in a light browser ---
  await ad.goto(BASE); await setUp(ad); await inTheme(ad, 'dark')
  const invite = await ad.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${BASE}/invite/${invite}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]'); await inTheme(r, 'dark')
  await al.goto(BASE); await ssoSignIn(al, 'alex'); await al.waitForSelector('[data-channel=general]'); await inTheme(al, 'light')
  const running = await ad.evaluate(async () => (await (await fetch('/api/version')).json()).commit)
  expect(/^[0-9a-f]{40}$/.test(running ?? ''), `the server runs ${running?.slice(0, 7)}`)

  // --- No updater (step 6) ---
  await bothShow('none', 'none')
  ok('Updates says no updater reports to this server')

  // --- the updater says how it's set up, and that main has nothing newer: up to date (step 2), live in the open dialog ---
  updater(`report_setup true; report report=main behind:=0 passed:=0 newest=`)
  const upToDate = await stateOf(ad, 'up-to-date')
  expect(upToDate.startsWith('Up to date') && upToDate.includes('Nothing newer on main'), `the open Updates changed by itself: "${upToDate}"`)
  expect(clean(await ad.textContent('[data-testid=updates-updater]')).includes('The single-host script on lumen-host follows main: every 5 minutes'), 'Updates says which updater updates the server, on which machine, and how')
  await bothShow('up-to-date', 'up-to-date')

  // --- main moves: 3 behind, 2 passed their checks (step 3, an update is coming) ---
  updater(`report report=main behind:=3 passed:=2 newest=${LATER}`)
  const behind = await stateOf(ad, 'behind')
  expect(behind.includes('3 commits behind main') && behind.includes('2 passed their checks. Updating to 7aa31c4 within 5 minutes'), `behind main: "${behind}"`)
  await bothShow('behind', 'behind')

  // --- an update starts (step 3, updating now), and its build says its steps as it reaches them: the script reports each ---
  updater(`report report=started from=${running} to=${NEXT} step="Building the new version"`)
  expect((await stateOf(ad, 'updating')).includes('Updating to 4f2c9e1'), 'an update that started shows as updating, to the version it goes to')
  updater(`printf '%s\\n' '' '== [1/4] Building the web app from ~/cowork' 'vite v6 building for production…' '' '== [2/4] Building the server and the runner' | follow_build ${running} ${NEXT} "$HOME/update-build.log" >/dev/null`)
  await ad.waitForSelector('[data-testid=updates-state][data-state=updating]:has-text("step 2 of 5")')
  const updating = await stateOf(ad, 'updating')
  expect(updating.includes('Building the server and the runner (step 2 of 5) · started just now'), `the open Updates shows the step the build reached, its number out of how many, and since when: "${updating}"`)
  await bothShow('updating', 'updating')
  for (const p of [ad, al]) await p.keyboard.press('Escape')

  // --- its build fails at the sandbox image, twice (step 4): the bar comes by itself, for admins only ---
  aFailingUpdate(running, NEXT)
  await ad.waitForSelector('[data-testid=update-bar]')
  aFailingUpdate(running, LATER)
  const bar = clean(await (await ad.waitForSelector('[data-testid=update-bar]:has-text("2 tries")')).textContent())
  expect(bar.startsWith('Updates have failed since') && bar.includes(`still on`) && bar.includes(running.slice(0, 7)), `Alex sees the bar without a reload: "${bar}"`)
  for (const [p, theme] of [[ad, 'dark'], [al, 'light']]) {
    await p.waitForSelector('[data-testid=update-bar]:has-text("2 tries")')
    await p.click('[data-testid=server-menu]'); await p.waitForSelector('[data-testid=menu-settings-dot]')
    await shot(p, `update-bar-${theme}`)
    await p.keyboard.press('Escape')
    await openSettings(p, 'profile'); await p.waitForSelector('[data-testid=settings-updates-dot]'); await p.keyboard.press('Escape')
  }
  ok('the server menu, its Settings item and Settings › Updates carry a dot while updates fail')
  for (const p of [ad, al]) { await p.click('[data-testid=update-bar-open]'); await p.waitForSelector('[data-testid=updates-output]') }
  const failing = await stateOf(ad, 'failing')
  expect(failing.includes('failed while building the sandbox image') && failing.includes('bzip2: Cannot exec'), `Updates says which step failed, with its output: "${failing.slice(0, 160)}…"`)
  expect(failing.includes('The server kept running, untouched.') && failing.includes('~/cowork/deploy/single-host/cowork-host.sh logs update'), 'and that the server was left alone, and the command for the whole log')
  await bothShow('failing', 'failing')
  for (const p of [ad, al]) await p.keyboard.press('Escape')
  await ad.setViewportSize(PHONE); await ad.reload(); await ad.waitForSelector('[data-testid=update-bar]')
  await shot(ad, 'update-bar-phone-dark')
  await ad.click('[data-testid=update-bar-open]'); await stateOf(ad, 'failing'); await shot(ad, 'updates-failing-phone-dark')
  await ad.keyboard.press('Escape'); await ad.setViewportSize(DESKTOP); await ad.reload(); await ad.waitForSelector('[data-channel=general]')

  // --- Rosa, not an admin: no bar, no Updates, and the view is refused ---
  await r.reload(); await r.waitForSelector('[data-channel=general]')
  expect(!(await r.$('[data-testid=update-bar]')), 'Rosa sees no bar')
  await r.click('[data-testid=server-menu]'); await r.waitForSelector('[data-testid=server-version]')
  expect(!(await r.$('[data-testid=menu-settings-dot]')) && !(await r.$('[data-testid=server-menu-updates-dot]')), 'Rosa’s server menu has no dot')
  await shot(r, 'menu-rosa-while-failing-dark')
  await r.keyboard.press('Escape')
  const rosaAsks = await r.evaluate(async () => (await fetch('/api/hosting/updates')).status)
  expect(rosaAsks === 403, 'Rosa is refused Updates (403)')

  // --- an update works, then automatic updates are turned off (step 3, off): the bar goes ---
  updater(`report report=started from=${running} to=${LATER} step="Building the new version"; report report=updated from=${running} to=${LATER} took:=252`)
  await ad.waitForSelector('[data-testid=update-bar]', { state: 'detached' })
  ok('an update that worked takes the bar away by itself')
  updater(`cmd_auto_update off >/dev/null; report report=main behind:=12 passed:=11 newest=${LATER}`)
  for (const p of [ad, al]) await openUpdates(p)
  const off = await stateOf(ad, 'off')
  expect(off.includes('Automatic updates are off · 12 commits behind main') && off.includes('~/cowork/deploy/single-host/cowork-host.sh auto-update on'), `automatic updates off, with how to turn them on: "${off}"`)
  await bothShow('off', 'off')
  const recent = clean(await ad.textContent('[data-testid=updates-recent]'))
  expect(recent.includes(`Updated from ${running.slice(0, 7)} to 7aa31c4`) && recent.includes('Couldn’t update to 7aa31c4; still on'), `Recent updates lists what happened: "${recent.slice(0, 140)}…"`)
  await al.keyboard.press('Escape'); await al.setViewportSize(PHONE); await al.reload(); await al.waitForSelector('[data-testid=phone-menu]')
  await openUpdatesOnPhone(al); await stateOf(al, 'off'); await shot(al, 'updates-off-phone-light')

  const log = readFileSync(`${UPDATER_HOME}/.local/share/cowork-host/updates.log`, 'utf8')
  expect(log.includes("4f2c9e1 didn't build; still on"), 'the script logged its failed updates as before')
  passed = true
  console.log('UPDATES END TO END PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server))
  try { await ad.screenshot({ path: `${SHOTS}failed-alex-dark.png` }); await al.screenshot({ path: `${SHOTS}failed-alex-light.png` }); await r.screenshot({ path: `${SHOTS}failed-rosa.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
  if (!passed) process.exitCode = 1
}

/** On a phone the server menu sits behind the menu button. */
async function openUpdatesOnPhone(p) {
  await p.click('[data-testid=phone-menu]'); await p.waitForSelector('[data-testid=phone-nav] [data-testid=server-menu]')
  await openSettings(p, 'updates')
  await p.waitForSelector('[data-testid=updates-state]')
}
