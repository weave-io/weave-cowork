// Live check: a connection service (connection packages, slice 2; mockups/cowork/connection-packages.html, step 5). A real server with Dex for
// sign-in, the stub Ledger (examples/connection-services/ledger/stub-ledger.mjs: Lumen Labs' invented in-house invoicing system, with no MCP
// server) and the real ledger-service from the example, over SignalR. Alex (admin) installs the Ledger package and gets a one-time code;
// ledger-service enrols with it and connects out (Packages: online); Alex connects Ledger, which asks ledger-service which account it acts as
// and which books it reaches. Then ledger-service stops, and once the grace period has passed Packages says it's offline.
//   PORT=5887 SHOTS_DIR=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/connection-services.mjs
// Build web/, the server and the runner first, and `bun install` in examples/connection-services/ledger.
import { execFileSync, spawn } from 'node:child_process'
import { homedir } from 'node:os'
import { expect, ok, openSettings } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { startStubLedger, LEDGER_TOKEN } from '../../examples/connection-services/ledger/stub-ledger.mjs'

const REPO = new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const LEDGER = `${REPO}/examples/connection-services/ledger`
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/connection-packages/`
const DIR = `${homedir()}/.cache/cw-connection-services`
process.env.COWORK_CONNECTION_SERVICE_GRACE_SECONDS ??= '3'          // the server reads it from its environment: offline after 3 s, not 30
const stub = await startStubLedger()
const w = await lumenLabsWorld({ dir: DIR, port: process.env.PORT ?? '5887', shots: SHOTS, instructions: 'You are builder.' })
const { a, sql, until, snap } = w
const events = (type, where = '') => sql(`select count(*) from events where type='${type}'${where ? ' and ' + where : ''}`)[0][0]
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()
let service = null
const startService = (code) => {
  const p = spawn('node', ['service.mjs', '--server', w.BASE, ...(code ? ['--code', code] : [])], {
    cwd: LEDGER, detached: true, stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...process.env, LEDGER_URL: stub.url, LEDGER_TOKEN, LEDGER_SERVICE_HOME: `${DIR}/ledger-service`, LEDGER_SERVICE_HOST: 'finance-box' },
  })
  p.log = ''; p.stdout.on('data', d => { p.log += d; process.stdout.write('  [ledger-service] ' + d) }); p.stderr.on('data', d => { p.log += d; process.stdout.write('  [ledger-service!] ' + d) })
  return p
}
const stopService = () => new Promise(res => { if (!service || service.exitCode !== null) return res(); service.once('exit', res); try { process.kill(-service.pid, 'SIGTERM') } catch { res() } })

try {
  // --- Alex installs Ledger's package: it has its own connection service, so installing gives a one-time code ---
  const zip = `${DIR}/ledger-1.2.0.zip`
  execFileSync('python3', ['-I', '-c', `import sys,zipfile,os
z=zipfile.ZipFile(sys.argv[1],'w')
for f in os.listdir(sys.argv[2]): z.write(os.path.join(sys.argv[2], f), f)
z.close()`, zip, `${LEDGER}/package`])
  await openSettings(a, 'connections')
  await a.click('[data-testid=tab-packages]'); await a.click('[data-testid=install-connection-package]')
  await a.setInputFiles('[data-testid=connection-package-file]', zip)
  await a.waitForSelector('[data-testid=connection-package-declares]')
  const declares = clean(await a.textContent('[data-testid=connection-package-declares]'))
  expect(declares.includes('No hosted MCP server. ledger-service') && declares.includes('issue_credit_note: writes · its service says which book · always asks'),
    'the install sheet says ledger-service carries out its tools, and which always ask')
  await snap(a, 'service-package-declares')
  await a.click('[data-testid=do-install-connection-package]')
  await a.waitForSelector('[data-testid=connection-service-code]')
  const code = clean(await a.textContent('[data-testid=connection-service-code-value]'))
  expect(/^[A-Z0-9]{4}-[A-Z0-9]{4}$/.test(code) && events('ConnectionServiceCodeIssued', "stream_id='connection-service-ledger'") === 1,
    'installing Ledger gave a one-time code for ledger-service: ConnectionServiceCodeIssued')
  expect(clean(await a.textContent('[data-package=ledger] [data-testid=connection-service]')) === 'waiting for ledger-service', 'Packages: waiting for ledger-service')
  await snap(a, 'service-package-code')

  // --- ledger-service enrols with the code and connects out ---
  service = startService(code)
  await until('ledger-service to connect', () => events('ConnectionServiceConnected') === 1, 30000)
  await a.waitForSelector('[data-package=ledger] [data-testid=connection-service][data-status=online]', { timeout: 15000 })
  expect(clean(await a.textContent('[data-package=ledger] [data-testid=connection-service]')) === 'ledger-service online · on finance-box',
    'ledger-service enrolled and connected: ConnectionServiceEnrolled, ConnectionServiceConnected; Packages says it is online, on finance-box')
  await snap(a, 'service-online')

  // --- Alex connects Ledger: nothing to enter; CoWork asks ledger-service which account it acts as and what it reaches ---
  await a.click('[data-testid=tab-connections]'); await a.click('[data-testid=connect-a-service]')
  await a.waitForSelector('[data-group=tool] [data-kind=ledger]')
  await a.click('[data-kind=ledger]')
  await a.waitForSelector('[data-testid=connection-added]:has-text("Ledger is connected")')
  const row = clean(await a.textContent(`[data-connection="ledger:Lumen Labs' Ledger, as svc-cowork"] [data-testid=connection-reach]`))
  expect(row === "Through ledger-service · Lumen Labs' Ledger, as svc-cowork · reaches 2 books", `the connection: ${row}`)
  expect(stub.log.length > 0 && stub.log.every(l => l.token === 'good'), `ledger-service reached Ledger with its own token (${stub.log.length} requests)`)
  expect(sql(`select count(*) from events where data like '%${LEDGER_TOKEN}%'`)[0][0] === 0, "Ledger's token is in no event: only ledger-service holds it")
  await snap(a, 'service-connected')

  // --- ledger-service stops: once the grace period has passed, it's offline ---
  await stopService()
  await until('ledger-service to go offline', () => events('ConnectionServiceWentOffline') === 1, 30000)
  await a.click('[data-testid=tab-packages]')
  await a.waitForSelector('[data-package=ledger] [data-testid=connection-service][data-status=offline]', { timeout: 15000 })
  expect(clean(await a.textContent('[data-package=ledger] [data-testid=connection-service]')).startsWith('ledger-service offline since'),
    'ledger-service stopped: ConnectionServiceDisconnected, then ConnectionServiceWentOffline; Packages says since when')
  await snap(a, 'service-offline')
  console.log('\nconnection services: all checks passed')
} catch (e) {
  console.error(e)
  await a.screenshot({ path: `${SHOTS}FAIL-connection-services.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /connection|service|ledger|fail|error|exception|warn/i.test(l)).slice(-40).join('\n'))
  process.exitCode = 1
} finally { await stopService(); await stub.close(); await w.cleanup() }
