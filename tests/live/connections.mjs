// Connections (access on demand, slice 3, part 1; mockups/cowork/access-on-demand.html, step 1). A real server and the GitHub stand-in
// (tests/live/github-standin.mjs), two people in two browsers. The demo: Alex, an admin, opens Connections from the server menu, presses
// Connect a service, picks GitHub, sets CoWork's app up once (its id, name and private key), installs it on lumen-labs on the stand-in's install
// page, and is back in Connections with "GitHub is connected" and what it reaches; Rosa, who isn't an admin, has no Connections in her menu.
// The app's private key never reaches the event log. Then (slice 4) he connects the company's Linear the same way: the Linear stand-in
// (tests/live/linear-standin.mjs), CoWork's OAuth application installed in the workspace, acting as itself; its client secret and the refresh
// token Linear hands back never reach the event log either. As a lead of Checkout app he then gives the project Linear's Checkout team, read,
// from the project settings' Tools card, and lets agents write to it; Rosa, a contributor, sees the card but can't change it. Starts its own server (default port 5887) in ~/.cache/cowork-connections.
//   node tests/live/connections.mjs        (screenshots go to docs/screens/access-on-demand/)
import { launch, person, expect, ok, setUp, ssoJoin, SSO_ENV } from './lib.mjs'
import { startGitHubStandIn, seedRepository } from './github-standin.mjs'
import { startLinearStandIn, CLIENT_ID, CLIENT_SECRET } from './linear-standin.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, readFileSync } from 'node:fs'

const REPO = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const PORT = process.env.PORT ?? '5887'
const BASE = `http://127.0.0.1:${PORT}`
const DIR = `${homedir()}/.cache/cowork-connections`
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/access-on-demand/', import.meta.url).pathname
const SERVER = `${REPO}/src/CoWork.Server/bin/${process.env.CONFIGURATION ?? 'Release'}/net10.0/CoWork.Server.dll`
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 30000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 250)) } }
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })

const github = await startGitHubStandIn({ dir: `${DIR}/github`, setupUrl: `${BASE}/api/connections/callback` })
for (const name of ['checkout-app', 'payments-api', 'design-notes']) seedRepository(`${DIR}/github`, name, { 'README.md': `# ${name}\n` })
const linear = await startLinearStandIn()
const server = spawn('dotnet', [SERVER], {
  cwd: `${REPO}/src/CoWork.Server`, detached: true, stdio: ['ignore', 'pipe', 'pipe'],
  env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE, COWORK_GITHUB__APIURL: github.url, COWORK_GITHUB__WEBURL: github.url,
    COWORK_LINEAR__WEBURL: linear.url, COWORK_LINEAR__APIURL: linear.url, COWORK_LINEAR__MCPURL: `${linear.url}/mcp` },
})
server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const shots = async (p, name) => {
  for (const theme of ['dark', 'light']) { await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + `${name}-${theme}.png` }) }
}
try {
  await until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } })
  await a.goto(BASE); await setUp(a)
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')
  ok('Alex set the server up and Rosa joined')

  await r.click('[data-testid=server-menu]'); await r.waitForSelector('[role=menu]')
  expect(await r.locator('[data-testid=menu-connections]').count() === 0, 'Rosa, who is not an admin, has no Connections in the server menu')
  await r.keyboard.press('Escape')

  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-connections]')
  await a.waitForSelector('[role=dialog]:has-text("No connections yet")')
  await shots(a, 'connections-empty')
  await a.click('[data-testid=connect-a-service]'); await a.waitForSelector('[data-kind=github]')
  await shots(a, 'connect-a-service')
  await a.click('[data-kind=github]'); await a.waitForSelector('[data-testid=kind-setup]')
  expect((await a.textContent('[data-testid=callback-url]')).trim() === `${BASE}/api/connections/callback`, 'setting GitHub up says the Setup URL to give the app: the server\'s connect callback')
  await a.fill('[name=appId]', '4242'); await a.fill('[name=appName]', 'cowork-lumen')
  await shots(a, 'connections-set-up-github')            // before the key is pasted: no screenshot shows a key, even the stand-in's
  await a.fill('[name=privateKey]', readFileSync(`${DIR}/github/app.pem`, 'utf8'))
  await a.click('[data-testid=save-and-install]')
  await a.waitForURL(u => u.toString().startsWith(github.url)); await a.waitForSelector('#install')
  ok("Save and install took Alex to the app's install page on the stand-in")
  await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]:has-text("GitHub is connected")')
  await a.waitForSelector('[data-connection="github:lumen-labs"] [data-testid=connection-reach]:has-text("reaches 3 repositories")')
  ok('back in Connections: "GitHub is connected", and GitHub · lumen-labs reaches 3 repositories')
  await shots(a, 'connections-connected')
  expect(sql("select count(*) from events where type='ConnectionAdded' and json_extract(data,'$.account')='lumen-labs'")[0][0] === 1, 'ConnectionAdded is recorded for lumen-labs')
  expect(sql("select count(*) from events where data like '%PRIVATE KEY%'")[0][0] === 0, "the app's private key is in no event")
  expect(sql("select protected from server_secrets where key='connection_kind_github'")[0][0] === 1, "the app's private key is kept encrypted")

  // the company's Linear: CoWork's OAuth application, installed in the workspace on the stand-in's authorize page, acting as itself
  await a.click('[data-testid=connect-a-service]'); await a.waitForSelector('[data-group=tool] [data-kind=linear]')
  await shots(a, 'connect-a-service')
  await a.click('[data-kind=linear]'); await a.waitForSelector('[data-testid=kind-setup]')
  expect((await a.textContent('[data-testid=kind-setup-note]')).includes(`${BASE}/api/connections/callback as its callback URL`), "setting Linear up says the callback URL to give the OAuth application")
  await a.fill('[name=clientId]', CLIENT_ID)
  await shots(a, 'connections-set-up-linear')            // before the secret is typed
  await a.fill('[name=clientSecret]', CLIENT_SECRET)
  await a.click('[data-testid=save-and-install]')
  await a.waitForURL(u => u.toString().startsWith(linear.url)); await a.waitForSelector('#install')
  expect(new URL(a.url()).searchParams.get('actor') === 'app', "Save and install took Alex to Linear's authorize page for CoWork's app acting as itself (actor=app)")
  await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]:has-text("Linear is connected")')
  await a.waitForSelector('[data-connection="linear:Lumen Labs"] [data-testid=connection-reach]:has-text("reaches 6 teams")')
  expect((await a.textContent('[data-connection="linear:Lumen Labs"] [data-testid=connection-reach]')).includes("CoWork's app in the Lumen Labs workspace · acts as CoWork"), 'back in Connections: "Linear is connected", Linear · Lumen Labs acts as CoWork and reaches 6 teams')
  await shots(a, 'connections-linear-connected')
  expect(sql("select count(*) from events where type='ConnectionAdded' and json_extract(data,'$.kind')='linear'")[0][0] === 1, 'ConnectionAdded is recorded for the Lumen Labs workspace')
  expect(sql(`select count(*) from events where data like '%${CLIENT_SECRET}%' or data like '%lin_refresh_%' or data like '%lin_oauth_%'`)[0][0] === 0, "the application's secret and Linear's tokens are in no event")
  expect(sql("select count(*) from server_secrets where protected=1 and key in ('connection_kind_linear', 'connection_2')")[0][0] === 2, "the application's secret and the connection's refresh token are kept encrypted")

  // a project's tools: Alex, a lead of Checkout app, gives it Linear's Checkout team, read; Rosa, a contributor, can't change it
  await a.keyboard.press('Escape')
  const rosaId = sql("select id from members where handle='rosa'")[0][0]
  const project = await a.evaluate(async (rosa) => (await (await fetch('/api/projects', { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name: 'Checkout app', about: 'Cart, payment and refunds', memberIds: [rosa], folder: { kind: 'none' }, channels: [{ name: 'checkout-app', kind: 'text' }] }) })).json()).id, rosaId)
  await a.goto(`${BASE}/p/${project}`); await a.waitForSelector('[data-testid=project-tools]')
  await a.click('[data-testid=add-tool]'); await a.waitForSelector('[data-testid=tool-picker] [data-available-tool=LUM]')
  expect(await a.locator('[data-testid=tool-picker] [data-available-tool]').count() === 6, "Add from Lumen Labs' connections lists the 6 teams the company's Linear reaches")
  await shots(a, 'project-tools-picker')
  await a.click('[data-testid=pick-tool-LUM]')
  await a.waitForSelector('[data-tool="linear:LUM"] [data-testid=tool-level]:has-text("Read")')
  expect(sql("select count(*) from events where type='ProjectToolAdded' and json_extract(data,'$.key')='LUM' and json_extract(data,'$.writes')=0")[0][0] === 1, "ProjectToolAdded: Linear's Checkout team, read")
  expect((await a.textContent('[data-tool="linear:LUM"]')).includes("Lumen Labs' Linear · agents read it without asking, as CoWork"), 'the card says agents read it without asking, as CoWork')
  await shots(a, 'project-tools')
  await a.click('[data-tool="linear:LUM"] [data-testid=agents-may-write]'); await a.waitForSelector('[data-testid=tool-saved]')
  expect(sql("select json_extract(data,'$.writes') from events where type='ProjectToolWritesChanged'")[0]?.[0] === 1, '"Agents may write" on: ProjectToolWritesChanged')
  expect((await a.textContent('[data-testid=tools-foot]')).startsWith('Agents write to the Checkout team as CoWork without asking.'), 'the card says agents write to the Checkout team without asking')
  await shots(a, 'project-tools-writes')
  await a.click('[data-tool="linear:LUM"] [data-testid=agents-may-write]'); await a.waitForSelector('[data-tool="linear:LUM"] [data-testid=tool-level]:has-text("Read")')
  await r.goto(`${BASE}/p/${project}`); await r.waitForSelector('[data-tool="linear:LUM"]')
  expect(await r.locator('[data-tool="linear:LUM"] [data-testid=agents-may-write][disabled]').count() === 1 && await r.locator('[data-testid=tools-lead-only]').count() === 1,
    "Rosa, a contributor, sees the project's tools but can't change them")
  await shots(r, 'project-tools-rosa')

  await a.goto(BASE); await a.waitForSelector('[data-channel=general]')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-connections]')
  await a.waitForSelector('[data-testid=connections-projects]:has-text("Linear\'s Checkout team")')
  ok('Connections says Checkout app uses Linear\'s Checkout team')
  await a.setViewportSize({ width: 390, height: 844 }); await a.waitForTimeout(300)
  await shots(a, 'connections-connected-phone')
  ok('the dialog checked at phone width too')
  console.log('\nconnections: all checks passed')
} catch (e) {
  console.error(e); console.error('--- server log (tail) ---\n' + server.log.slice(-4000)); process.exitCode = 1
} finally {
  await browser.close(); await stopGroup(server); await github.close(); await linear.close()
}
