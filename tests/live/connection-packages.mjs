// Live check: an admin installs a connection package (connection packages, slice 1; mockups/cowork/connection-packages.html, steps 1 and 2).
// A real server, Dex for sign-in, and the Linear stand-in (linear-standin.mjs), which here also plays Lumen Labs' own tracker: a package an
// admin installs from a .zip, declaring the stand-in's OAuth pages and MCP server. Alex (admin) opens Connections → Packages: Linear ships
// with CoWork. A package with problems is refused with each one listed; the tracker's package shows what it declares, installs, and its kind
// is one more in Connect a service, which connects to the stand-in as the company. Removing it is refused while it's connected, and works
// once it's disconnected. Rosa, who isn't an admin, can't list packages. Screenshots (dark and light) go to SHOTS_DIR.
//   PORT=5886 SHOTS_DIR=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/connection-packages.mjs
import { execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { expect, ok } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { CLIENT_ID, CLIENT_SECRET } from './linear-standin.mjs'

const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/connection-packages/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cowork-connection-packages`
const w = await lumenLabsWorld({ dir: DIR, port: process.env.PORT ?? '5886', shots: SHOTS, linear: true, instructions: 'You are builder.' })
const { a, r, sql, until, snap } = w
const events = (type, where = '') => sql(`select count(*) from events where type='${type}'${where ? ' and ' + where : ''}`)[0][0]
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()

// a package's .zip, written with python's zipfile (no zip tool needed)
const zip = (name, manifest) => {
  const path = `${DIR}/${name}`
  execFileSync('python3', ['-I', '-c', `import sys,zipfile
z=zipfile.ZipFile(sys.argv[1],'w'); z.writestr('connection.json', sys.argv[2])
z.writestr('icon.svg', '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="black" stroke-width="2"><rect x="4" y="4" width="16" height="16" rx="3"/><path d="M8 9h8M8 13h5"/></svg>'); z.close()`, path, JSON.stringify(manifest, null, 2)])
  return path
}
const tracker = {
  id: 'tracker', version: '1.0.0', engines: { 'cowork-connections': '^1' }, title: 'Tracker', publisher: 'Lumen Labs IT', summary: "Lumen Labs' own issue tracker",
  connect: { oauth: { authorize: `${w.linear.url}/oauth/authorize`, token: `${w.linear.url}/oauth/token`, scopes: 'read,write', extras: { actor: 'app' } },
    says: "Sign in as CoWork's account in Lumen Labs' tracker", connected: "CoWork's account in the {account} tracker" },
  mcp: [{ name: 'tracker', url: `${w.linear.url}/mcp` }],
  account: { tool: 'get_workspace', name: '/name', id: '/id' },
  resources: { board: { one: 'board', many: 'boards', list: { tool: 'list_teams', items: '/teams', id: '/id', name: '/name', key: '/key' },
    named: [{ arguments: ['team', 'teamId'] }, { arguments: ['issueId'], pattern: '^([A-Za-z][A-Za-z0-9_]{0,9})-\\d{1,9}$' }],
    inResults: [{ fields: ['teamId', 'team'] }] } },
  writes: { from: 'readOnlyHint', unknown: 'write' },
  whoAsked: { save_comment: '/body' },
  words: { save_comment: ['comment on {issueId}', 'Commented on {issueId}'] },
}
const broken = { ...tracker, version: 'one', account: undefined }

try {
  // --- Rosa isn't an admin: no packages for her ---
  const rosaSees = await r.evaluate(async () => (await fetch('/api/connection-packages')).status)
  expect(rosaSees === 403, 'Rosa, who is not an admin, can\'t list connection packages')

  // --- Alex: Connections → Packages; Linear ships with CoWork ---
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-connections]')
  await a.click('[data-testid=tab-packages]'); await a.waitForSelector('[data-testid=connection-packages] [data-package=linear]')
  expect(clean(await a.textContent('[data-package=linear]')).includes('Ships with CoWork'), 'Packages lists Linear as shipping with CoWork')
  await snap(a, 'packages')

  // --- a package with problems is refused, each problem listed ---
  await a.click('[data-testid=install-connection-package]'); await a.waitForSelector('[data-testid=connection-package-drop]')
  await a.setInputFiles('[data-testid=connection-package-file]', zip('broken-1.0.0.zip', broken))
  await a.waitForSelector('[data-testid=connection-package-problems]')
  const problems = await a.locator('[data-testid=connection-package-problems] li').allTextContents()
  expect(problems.some(p => p.startsWith('"version"')) && problems.some(p => p.startsWith('"account"')), `a broken package is refused with its problems: ${problems.join(' / ')}`)
  await snap(a, 'package-problems')

  // --- the tracker's package: what it declares, then installed ---
  await a.setInputFiles('[data-testid=connection-package-file]', zip('tracker-1.0.0.zip', tracker))
  await a.waitForSelector('[data-testid=connection-package-declares]')
  const declares = clean(await a.textContent('[data-testid=connection-package-declares]'))
  expect(declares.includes('A board, listed by list_teams') && declares.includes("save_comment's body"), 'the install sheet says what the package declares')
  expect(events('ConnectionPackageInstalled') === 0, 'checking a package records nothing')
  await snap(a, 'package-declares')
  await a.click('[data-testid=do-install-connection-package]')
  await a.waitForSelector('[data-testid=package-installed]:has-text("Tracker is installed")')
  expect(events('ConnectionPackageInstalled', "stream_id='connection-package-tracker'") === 1, 'ConnectionPackageInstalled, in connection-package-tracker')
  await snap(a, 'package-installed')

  // --- its kind is one more in Connect a service, and connects as the company ---
  await a.click('[data-testid=tab-connections]'); await a.click('[data-testid=connect-a-service]')
  await a.waitForSelector('[data-group=tool] [data-kind=tracker]')
  await snap(a, 'packages-connect-a-service')
  await a.click('[data-kind=tracker]'); await a.waitForSelector('[data-testid=kind-setup]')
  await a.fill('[name=clientId]', CLIENT_ID); await a.fill('[name=clientSecret]', CLIENT_SECRET)
  await a.click('[data-testid=save-and-install]')
  await a.waitForURL(u => u.toString().startsWith(w.linear.url)); await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]:has-text("Tracker is connected")')
  const row = clean(await a.textContent('[data-connection="tracker:Lumen Labs"] [data-testid=connection-reach]'))
  expect(row === "CoWork's account in the Lumen Labs tracker · reaches 6 boards", `the connection: ${row}`)
  await snap(a, 'package-connected')

  // --- removing it waits until it's disconnected ---
  const refused = await a.evaluate(async () => (await fetch('/api/connection-packages/tracker', { method: 'DELETE' })).status)
  expect(refused === 409, 'removing a package that is connected is refused')
  const connection = sql("select id from connections where kind='tracker' and removed_at is null")[0][0]
  await a.evaluate(async id => { await fetch(`/api/connections/${id}`, { method: 'DELETE' }) }, connection)
  await a.reload(); await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-connections]')
  await a.click('[data-testid=tab-packages]'); await a.click('[data-testid=connection-package-menu-tracker]')
  await a.click('[data-testid=remove-connection-package-tracker]'); await a.click('[role=alertdialog] button:has-text("Remove Tracker")')
  await until('the package to be removed', () => events('ConnectionPackageRemoved', "stream_id='connection-package-tracker'") === 1)
  await a.waitForSelector('[data-testid=connection-packages] [data-package=tracker]', { state: 'detached' })
  ok('once disconnected, Tracker was removed: ConnectionPackageRemoved, and Packages lists only Linear')
} finally { await w.cleanup() }
