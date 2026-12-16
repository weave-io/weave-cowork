// Live check: a connection package over several MCP servers with a lookup (connection packages, decision 3; mockups/cowork/connection-packages.html,
// steps 2 to 4): Google Docs, whose calls name a file and never its shared drive. A real server with Dex, a real pool and builder (a team agent,
// real OpenCode in a gVisor sandbox). Alex installs examples/connection-packages/google-docs, connects CoWork's own account (its account comes
// from the sign-in) and gives Checkout app the Checkout shared drive. Rosa asks builder to read Refund rules: CoWork asks Drive which shared drive
// it's in (get_file_metadata → sharedDriveId) as the company, and lets the read through on standing access. A doc in no shared drive is
// account-wide, so reading it asks Rosa. Changing Refund rules is a write, so it asks too.
//
// Against the stand-in (google-standin.mjs) by default. GOOGLE=real runs it against the real Google, which settles the two facts the package's
// lookup rests on (whether get_file_metadata gives a shared drive's file its sharedDriveId, and none to a file outside every shared drive):
//   GOOGLE=real GOOGLE_CLIENT_ID=… GOOGLE_CLIENT_SECRET=…        an OAuth client (Web application) whose redirect URI is
//                                                                http://127.0.0.1:<PORT>/api/connections/callback
//   GOOGLE_SHARED_DOC=<a Doc's link or id, in a shared drive>     GOOGLE_SHARED_DRIVE=<that shared drive's name>
//   GOOGLE_OTHER_DOC=<a Doc's link or id, in no shared drive, shared with CoWork's account>
//   GOOGLE_WRITE=1                                                also let builder change GOOGLE_SHARED_DOC (it inserts one sentence)
// It signs in by the paste route (connect-by-paste.mjs) unless HEADED=1. PORT defaults to 5888; SHOTS_DIR moves the screenshots.
import { execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { expect, ok, openSettings } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { connectByPaste } from './connect-by-paste.mjs'
import { startGoogleStandIn, CLIENT_ID, CLIENT_SECRET } from './google-standin.mjs'

const REPO = new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/connection-packages/`
const DIR = `${homedir()}/.cache/cw-google-docs`
const LONG = 300000
const real = process.env.GOOGLE === 'real'
const idOf = (link) => /\/d\/([A-Za-z0-9_-]+)/.exec(link ?? '')?.[1] ?? link
const SHARED_DOC = real ? idOf(process.env.GOOGLE_SHARED_DOC) : 'doc-refund-rules'
const OTHER_DOC = real ? idOf(process.env.GOOGLE_OTHER_DOC) : 'doc-my-notes'
const SHARED_DRIVE = real ? process.env.GOOGLE_SHARED_DRIVE : 'Checkout'
const WRITE = !real || process.env.GOOGLE_WRITE === '1'
if (real && !(process.env.GOOGLE_CLIENT_ID && process.env.GOOGLE_CLIENT_SECRET && SHARED_DOC && OTHER_DOC && SHARED_DRIVE))
  throw new Error('GOOGLE=real needs GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET, GOOGLE_SHARED_DOC, GOOGLE_SHARED_DRIVE and GOOGLE_OTHER_DOC')
const google = real ? null : await startGoogleStandIn()
if (google) Object.assign(process.env, google.env)          // the server reads them from its environment: the package's addresses, at the stand-in

const w = await lumenLabsWorld({
  dir: DIR, port: process.env.PORT ?? '5888', shots: SHOTS,
  instructions: 'You are builder. You read and change Google Docs with the google-docs tools (an MCP server beside CoWork\'s tools); you hold no Google token. ' +
    'If a call fails because CoWork asked someone, reply in one short sentence saying you are waiting, and end your turn: you get a message when they answer, ' +
    'and then you make the same call again. If someone denied it, say so in one sentence and stop. Do only what you are asked, then stop.',
})
const { a, r, sql, until, snap, channelId, projectId } = w
const events = (type, where = '') => sql(`select count(*) from events where type='${type}'${where ? ' and ' + where : ''}`)[0][0]
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()
const panel = '[data-testid=thread-panel]'
const allowOthers = setInterval(async () => {
  try { const b = await r.$(`${panel} [data-testid=ask-card] [data-answer]`); if (b) await b.click() } catch { /* the page moved on */ }
}, 1500)
const say = async (text) => { await r.fill(`${panel} [data-testid=composer]`, text); await r.keyboard.press('Enter') }
const called = (tool, outcome = 'done') => events('OutsideToolCalled', `json_extract(data,'$.tool')='${tool}' and json_extract(data,'$.outcome')='${outcome}'`)

try {
  // --- Alex installs the Google Docs package: two MCP servers, a lookup, and its account from the sign-in ---
  const zip = `${DIR}/google-docs-1.0.0.zip`
  execFileSync('python3', ['-I', '-c', `import sys,zipfile,os
z=zipfile.ZipFile(sys.argv[1],'w')
for f in os.listdir(sys.argv[2]):
  if f.endswith('.json') or f.endswith('.svg'): z.write(os.path.join(sys.argv[2], f), f)
z.close()`, zip, `${REPO}/examples/connection-packages/google-docs`])
  await openSettings(a, 'connections')
  await a.click('[data-testid=tab-packages]'); await a.click('[data-testid=install-connection-package]')
  await a.setInputFiles('[data-testid=connection-package-file]', zip)
  await a.waitForSelector('[data-testid=connection-package-declares]')
  const declares = clean(await a.textContent('[data-testid=connection-package-declares]'))
  expect(declares.includes('Its hosted MCP servers at docsmcp.googleapis.com and drivemcp.googleapis.com') && declares.includes('is placed by asking drive/get_file_metadata first (its sharedDriveId)'),
    'the install sheet says it reaches Docs and Drive, and that a call naming a file is placed by asking Drive first')
  await snap(a, 'google-declares')
  await a.click('[data-testid=do-install-connection-package]')
  await a.waitForSelector('[data-testid=package-installed]:has-text("Google Docs is installed")')

  // --- Alex connects CoWork's own account ---
  await a.click('[data-testid=tab-connections]'); await a.click('[data-testid=connect-a-service]')
  await a.click('[data-kind=google-docs]'); await a.waitForSelector('[data-testid=kind-setup]')
  await a.fill('[name=clientId]', real ? process.env.GOOGLE_CLIENT_ID : CLIENT_ID); await a.fill('[name=clientSecret]', real ? process.env.GOOGLE_CLIENT_SECRET : CLIENT_SECRET)
  if (real && !process.env.HEADED) {
    await a.evaluate(async ([id, secret]) => fetch('/api/connections/kinds/google-docs', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ settings: { clientId: id }, secret }) }),
      [process.env.GOOGLE_CLIENT_ID, process.env.GOOGLE_CLIENT_SECRET])
    await connectByPaste(a, w.BASE, 'google-docs')
  } else {
    await a.click('[data-testid=save-and-install]')
    if (real) { console.log(`  Sign in as CoWork's account in the Google window (${a.url()}) …`); await a.waitForURL(u => u.toString().startsWith(w.BASE), { timeout: LONG }) }
    else { await a.waitForURL(u => u.toString().startsWith(google.url)); await a.click('#allow') }
  }
  await a.waitForSelector('[data-testid=connection-added]:has-text("Google Docs is connected")', { timeout: LONG })
  const account = sql("select account from connections where kind='google-docs' and removed_at is null")[0][0]
  const row = clean(await a.textContent(`[data-connection="google-docs:${account}"] [data-testid=connection-reach]`))
  expect(/^CoWork's account, \S+@\S+ · reaches \d+ shared drives?$/.test(row), `the connection names the account that signed in, and the shared drives Drive lists: ${row}`)
  await snap(a, 'google-connected')

  // --- Alex gives Checkout app the shared drive ---
  await a.goto(`${w.BASE}/p/${projectId}`); await a.waitForSelector('[data-testid=project-tools]')
  await a.click('[data-testid=add-tool]'); await a.waitForSelector(`[data-testid=tool-picker] [data-testid="pick-tool-${SHARED_DRIVE}"]`)
  await a.click(`[data-testid="pick-tool-${SHARED_DRIVE}"]`); await a.waitForSelector(`[data-tool="google-docs:${SHARED_DRIVE}"]`)
  ok(`Alex gave Checkout app the ${SHARED_DRIVE} shared drive, read`)
  await a.locator('[data-testid=project-tools]').scrollIntoViewIfNeeded(); await snap(a, 'google-project-tools')

  // --- Rosa asks builder to read the doc: CoWork looks up its shared drive first, and the read goes through on standing access ---
  await r.goto(`${w.BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', `@builder read the Google Doc with documentId ${SHARED_DOC} (read_doc) and tell me in one sentence what it says.`)
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await r.goto(`${w.BASE}/c/${channelId}/t/${thread}`)
  await until('builder to read the doc', () => called('read_doc') > 0, LONG)
  const placed = sql("select json_extract(data,'$.resources[0].name') from events where type='OutsideToolCalled' and json_extract(data,'$.tool')='read_doc' and json_extract(data,'$.outcome')='done'")[0][0]
  expect(placed === SHARED_DRIVE && events('PermissionRequested', "json_extract(data,'$.about')='access'") === 0,
    `the read was placed in the ${SHARED_DRIVE} shared drive by the lookup (get_file_metadata → sharedDriveId), and went through without asking`)
  if (google) expect(google.log.filter(l => l.tool === 'get_file_metadata').length === 1 && google.log.some(l => l.server === 'docs' && l.tool === 'read_doc'),
    'CoWork asked Drive once, then sent read_doc to Docs')
  await r.waitForSelector(`${panel} [data-testid=tool-lookup]`, { timeout: 30000 })
  const lookedUp = clean(await r.locator(`${panel} [data-testid=tool-lookup]`).first().textContent())
  expect(lookedUp === `CoWork looked it up first: get_file_metadata said the ${SHARED_DRIVE} shared drive`, `under the row: "${lookedUp}"`)
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'google-read')

  // --- a doc in no shared drive is account-wide: reading it asks Rosa ---
  await say(`@builder now read the Google Doc with documentId ${OTHER_DOC} (read_doc) and tell me in one sentence what it says.`)
  await until('an ask for account-wide', () => events('AccessRequested', "json_extract(data,'$.resource')='account-wide'") > 0, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`, { timeout: LONG })
  const wide = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending]`))
  expect(wide.includes('what names no shared drive in Google Docs'), `a doc outside every shared drive is account-wide, and reading it asks: "${wide.slice(0, 160)}"`)
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'google-ask-account-wide')
  await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
  await until('builder to read it', () => called('read_doc') > 1, LONG)
  ok('Rosa allowed it for this task, and builder read the doc')
  await r.waitForFunction(() => [...document.querySelectorAll('[data-testid=thread-panel] [data-testid=tool-lookup]')].some(el => /account-wide/.test(el.textContent ?? '')), null, { timeout: 30000 })
  ok('under its row: "CoWork looked it up first: get_file_metadata said it\'s in no shared drive, so it\'s account-wide"')
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'google-read-account-wide')

  // --- changing the doc is a write: it asks ---
  if (WRITE) {
    await say(`@builder add the sentence "Refunds round each line." at the start of the Google Doc ${SHARED_DOC} with update_doc, requests [{"insertText":{"location":{"index":1},"text":"Refunds round each line. "}}].`)
    await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`, { timeout: LONG })
    const change = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending]`))
    expect(change.includes(`write to the ${SHARED_DRIVE} shared drive`), `changing the doc asks to write to the ${SHARED_DRIVE} shared drive`)
    await snap(r, 'google-ask-write')
    await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
    await until('builder to change the doc', () => called('update_doc') > 0, LONG)
    if (google) expect(google.files.find(f => f.id === SHARED_DOC).text.includes('Refunds round each line.'), 'the doc on the stand-in has the new sentence')
    ok('Rosa allowed the write for this task, and builder changed the doc: OutsideToolCalled update_doc, done')
  }
  if (google) expect(google.log.length > 0 && google.log.every(l => l.token === 'good'), `every request reached Google's servers with a good token (${google.log.length})`)
  const container = w.podman('ps', '--filter', 'label=cowork.sandbox', '--format', '{{.Names}}').split('\n').find(n => n)
  if (container) expect(!/ya29\.|1\/\//.test(w.podman('exec', container, 'env')), 'the sandbox holds no Google token')
  expect(sql("select count(*) from events where data like '%ya29.%' or data like '%1//%'")[0][0] === 0, 'no Google token in any event')
  console.log('\ngoogle docs: all checks passed')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa']]) await p.screenshot({ path: `${SHOTS}FAIL-google-${n}.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /tool|access|connection|google|fail|error|exception|warn/i.test(l)).slice(-40).join('\n'))
  if (google) console.error('--- stand-in log ---\n' + JSON.stringify(google.log.slice(-20)))
  process.exitCode = 1
} finally { clearInterval(allowOthers); await google?.close(); await w.cleanup() }
