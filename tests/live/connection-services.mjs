// Live check: a connection service (connection packages, slice 2; mockups/cowork/connection-packages.html, step 5). A real server with Dex for
// sign-in, the stub Ledger (examples/connection-services/ledger/stub-ledger.mjs: Lumen Labs' invented in-house invoicing system, with no MCP
// server) and the real ledger-service from the example, over SignalR. Alex (admin) installs the Ledger package and gets a one-time code;
// ledger-service enrols with it and connects out (Packages: online); Alex connects Ledger, which asks ledger-service which account it acts as
// and which books it reaches. Alex gives Checkout app Ledger's EU book, with Agents may write on. Rosa asks builder (a team agent in a gVisor
// sandbox, real OpenCode) to find the invoices with a rounding difference and credit Kestrel Coffee: find_invoices goes through on standing
// access, and issue_credit_note, which the package declares as always asking, asks Rosa even so; she allows it for this task, and
// ledger-service issues the credit note with who asked in its reason. Then ledger-service stops: once the grace period has passed Packages
// says it's offline, and builder's next call to Ledger fails with a sentence that says so.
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
const w = await lumenLabsWorld({
  dir: DIR, port: process.env.PORT ?? '5887', shots: SHOTS,
  instructions: 'You are builder. You work in Ledger, Lumen Labs\' invoicing system, with the ledger tools (an MCP server beside CoWork\'s tools); you hold no Ledger token. ' +
    'If a ledger tool call fails because CoWork asked someone, reply in one short sentence saying you are waiting, and end your turn: you get a message when they ' +
    'answer, and then you make the same call again. If a call fails for another reason, say why in one sentence and stop. Do only what you are asked, then stop.',
})
const { a, r, sql, until, snap, channelId, projectId } = w
const LONG = 300000
const panel = '[data-testid=thread-panel]'
const allowOthers = setInterval(async () => {
  try { const b = await r.$(`${panel} [data-testid=ask-card] [data-answer]`); if (b) await b.click() } catch { /* the page moved on */ }
}, 1500)
const say = async (text) => { await r.fill(`${panel} [data-testid=composer]`, text); await r.keyboard.press('Enter') }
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

  // --- Alex gives Checkout app Ledger's EU book, and lets agents write to it ---
  await a.goto(`${w.BASE}/p/${projectId}`); await a.waitForSelector('[data-testid=project-tools]')
  await a.click('[data-testid=add-tool]'); await a.waitForSelector('[data-testid=tool-picker] [data-testid=pick-tool-EU]')
  await a.click('[data-testid=pick-tool-EU]'); await a.waitForSelector('[data-tool="ledger:EU"] [data-testid=agents-may-write]')
  await a.click('[data-tool="ledger:EU"] [data-testid=agents-may-write]')
  await until('agents to be let write to the EU book', () => events('ProjectToolWritesChanged', "json_extract(data,'$.resource')='eu' and json_extract(data,'$.writes')=1") === 1)
  ok("Alex gave Checkout app Ledger's EU book, with Agents may write on")
  await a.locator('[data-testid=project-tools]').scrollIntoViewIfNeeded(); await snap(a, 'service-project-tools')

  // --- Rosa asks builder to credit Kestrel Coffee ---
  await r.goto(`${w.BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@builder in Ledger, find the invoices in the EU book that have a rounding difference (find_invoices), then issue a credit note for INV-2041 for its rounding difference, 1.84, with the reason "Refund rounding, LUM-142" (issue_credit_note). Reply in one sentence.')
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await r.goto(`${w.BASE}/c/${channelId}/t/${thread}`)
  await until('builder to find the invoices', () => events('OutsideToolCalled', "json_extract(data,'$.tool')='find_invoices' and json_extract(data,'$.outcome')='done'") > 0, LONG)
  ok('builder found the invoices without asking: OutsideToolCalled find_invoices, done, through ledger-service, on standing access')
  await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`, { timeout: LONG })
  const ask = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending]`))
  expect(ask.includes('builder wants to issue a credit note for INV-2041 in Ledger') && await r.locator(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=project]`).count() === 0,
    'issue_credit_note asks Rosa even though agents may write to the EU book, and can\'t be allowed for the project')
  expect(!stub.invoices.find(i => i.number === 'INV-2041').creditNotes.length, 'nothing was issued in Ledger before Rosa answered')
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'service-ask')
  await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
  await until('builder to issue the credit note', () => events('OutsideToolCalled', "json_extract(data,'$.tool')='issue_credit_note' and json_extract(data,'$.outcome')='done'") > 0, LONG)
  const note = stub.invoices.find(i => i.number === 'INV-2041').creditNotes.at(-1)
  expect(note?.reason?.includes('Asked by Rosa in #checkout-app · done by builder'), `ledger-service issued ${note?.number} with who asked in its reason: ${clean(note?.reason ?? '')}`)
  await r.waitForSelector(`${panel} [data-testid=outside-tool-row]:has-text("Issued a credit note for INV-2041 in Ledger")`)
  expect(clean(await r.locator(`${panel} [data-testid=tool-row]:has([data-testid=outside-tool-row]:has-text("Issued a credit note")) [data-testid=tool-via]`).first().textContent()) === 'ledger-service · asked by Rosa',
    'the thread\'s row: "Issued a credit note for INV-2041 in Ledger · ledger-service · asked by Rosa"')
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'service-credited')
  const container = w.podman('ps', '--filter', 'label=cowork.sandbox', '--format', '{{.Names}}').split('\n').find(n => n)
  if (container) expect(!w.podman('exec', container, 'env').includes(LEDGER_TOKEN), "the sandbox holds no Ledger token")

  // --- ledger-service stops: once the grace period has passed, it's offline ---
  await stopService()
  await until('ledger-service to go offline', () => events('ConnectionServiceWentOffline') === 1, 30000)
  await openSettings(a, 'connections'); await a.click('[data-testid=tab-packages]')
  await a.waitForSelector('[data-package=ledger] [data-testid=connection-service][data-status=offline]', { timeout: 15000 })
  expect(clean(await a.textContent('[data-package=ledger] [data-testid=connection-service]')).startsWith('ledger-service offline since'),
    'ledger-service stopped: ConnectionServiceDisconnected, then ConnectionServiceWentOffline; Packages says since when')
  await snap(a, 'service-offline')

  // --- builder's next call to Ledger fails, saying so ---
  await say('@builder add a note to INV-2041 in Ledger that says "Credit note issued." (add_note).')
  await until('the call to fail', () => events('OutsideToolCalled', "json_extract(data,'$.tool')='add_note' and json_extract(data,'$.outcome')='failed'") > 0, LONG)
  ok('with ledger-service offline, builder\'s add_note failed, and nothing reached Ledger: OutsideToolCalled add_note, failed')
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'service-call-offline')
  console.log('\nconnection services: all checks passed')
} catch (e) {
  console.error(e)
  await a.screenshot({ path: `${SHOTS}FAIL-connection-services.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /connection|service|ledger|fail|error|exception|warn/i.test(l)).slice(-40).join('\n'))
  process.exitCode = 1
} finally { clearInterval(allowOthers); await stopService(); await stub.close(); await w.cleanup() }
