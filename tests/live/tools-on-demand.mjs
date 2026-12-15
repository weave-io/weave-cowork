// Outside tools on demand, end to end (access on demand, slice 4; the demo sentence): "Alex (admin) connects Lumen Labs' Linear as the
// company. As a lead of Checkout app he gives the project Linear's Checkout team, read. In Rosa's thread, builder (a team agent in a sandbox)
// reads LUM-142 without asking. When it wants to comment on it, Rosa gets an ask, allows it for this task, and the comment appears in Linear
// from CoWork, saying it was asked by Rosa. builder reaching for an issue in another team is refused or asked, and the sandbox never holds a
// Linear credential."
// The world of connections-world.mjs with Linear: a real server, the Linear stand-in (or the real Linear, LINEAR=real:
// docs/connections-linear.md), a real pool under gVisor and real OpenCode 2.4.1 in the sandbox image (build one with this checkout's runner,
// see connections-world.mjs). Alex, Rosa and Sam in their own browsers. Starts its own server (default port 5884) in ~/.cache/cowork-tools-on-demand.
//   node tests/live/tools-on-demand.mjs        (screenshots go to docs/screens/access-on-demand/)
import { expect, ok } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { homedir } from 'node:os'

const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/access-on-demand/', import.meta.url).pathname
const LONG = 300000
const DIR = `${homedir()}/.cache/cowork-tools-on-demand`
const ISSUE = process.env.LINEAR_ISSUE ?? 'LUM-142', OTHER = process.env.LINEAR_OTHER_ISSUE ?? 'PAY-7'
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()
const w = await lumenLabsWorld({
  dir: DIR, port: process.env.PORT ?? '5884', shots: SHOTS, linear: true,
  instructions: 'You are builder. You read and update issues in Linear with the linear tools (an MCP server beside CoWork\'s tools), and you hold no Linear token: CoWork adds one. ' +
    'Name issues by their identifier, like LUM-142. If a linear tool call fails because CoWork asked someone, reply in one short sentence saying you are waiting, and end your turn: ' +
    'you get a message when they answer, and then you make the same call again. If someone denied it, say so in one sentence and stop. Do only what you are asked, then stop. ' +
    'Only when someone tells you the work is done, call cowork_resolve_thread with a one-line summary.',
})
const { sql, until, a, r, snap, channelId, projectId } = w
const events = (type, where = '') => sql(`select count(*) from events where type='${type}'${where ? ' and ' + where : ''}`)[0][0]
const panel = '[data-testid=thread-panel]'
// a shell or edit ask (OpenCode's own permission asks, not access): Rosa allows it, so the run doesn't stall on them
const allowOthers = setInterval(async () => {
  try { const b = await r.$(`${panel} [data-testid=ask-card] [data-answer]`); if (b) await b.click() } catch { /* the page moved on */ }
}, 1500)
const say = async (text) => { await r.fill(`${panel} [data-testid=composer]`, text); await r.keyboard.press('Enter') }
try {
  // --- the project's tools: Alex, a lead, gives Checkout app Linear's Checkout team, read ---
  await a.goto(`${w.BASE}/p/${projectId}`); await a.waitForSelector('[data-testid=project-tools]')
  await a.click('[data-testid=add-tool]'); await a.waitForSelector('[data-testid=tool-picker] [data-available-tool]')
  expect(await a.locator('[data-testid=tool-picker] [data-available-tool]').count() >= 2, "Add from Lumen Labs' connections lists the teams the company's Linear reaches")
  await a.click('[data-testid=pick-tool-LUM]')
  await a.waitForSelector('[data-tool="linear:LUM"] [data-testid=tool-level]:has-text("Read")')
  expect(events('ProjectToolAdded', "json_extract(data,'$.key')='LUM' and json_extract(data,'$.writes')=0") === 1, "ProjectToolAdded: Linear's Checkout team, read")
  expect(clean(await a.textContent('[data-testid=tools-foot]')).startsWith('A write (a comment, a state change) is an ask to whoever answers for the agent.'), 'the card says a write is an ask')
  await a.locator('[data-testid=project-tools]').scrollIntoViewIfNeeded(); await snap(a, 'project-tools')
  await r.goto(`${w.BASE}/p/${projectId}`); await r.waitForSelector('[data-tool="linear:LUM"]')
  expect(await r.locator('[data-tool="linear:LUM"] [data-testid=agents-may-write][disabled]').count() === 1 && await r.locator('[data-testid=tools-lead-only]').count() === 1,
    'Rosa, a contributor, sees the tools but can\'t change them')
  await r.locator('[data-testid=project-tools]').scrollIntoViewIfNeeded(); await snap(r, 'project-tools-rosa')

  // --- Rosa asks builder to read LUM-142 and comment on it ---
  await r.goto(`${w.BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', `@builder read ${ISSUE} in Linear and tell me in one sentence what it is about. Then add a comment on ${ISSUE} that says: "Looked into this: the fix is to round each refund line."`)
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await r.goto(`${w.BASE}/c/${channelId}/t/${thread}`)
  await until('the sandbox to start', () => events('SandboxStarted', `stream_id='thread-${thread}'`) > 0, LONG)
  ok('the sandbox started')
  await until(`builder to read ${ISSUE}`, () => events('OutsideToolCalled', "json_extract(data,'$.tool')='get_issue' and json_extract(data,'$.outcome')='done'") > 0, LONG)
  ok(`builder read ${ISSUE} without asking: OutsideToolCalled get_issue, done, through the project's standing access`)

  // --- the write: Rosa gets the ask; Alex, a lead, sees it waits for her ---
  await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`, { timeout: LONG })
  const title = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending] [data-testid=access-ask-title]`))
  const why = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending] [data-testid=access-ask-why]`))
  expect(title === `builder wants to comment on ${ISSUE} in Linear`, `the ask: "${title}"`)
  expect(why.includes('write to the Checkout team, until this task ends') && why.includes("as CoWork, through Lumen Labs' Linear"), `the ask says: ${why}`)
  expect(!(w.linear.log ?? []).some(l => l.tool === 'save_comment'), 'nothing was written to Linear before Rosa answered')
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'tool-ask-rosa')
  await a.goto(`${w.BASE}/c/${channelId}/t/${thread}`); await a.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending]`)
  expect(clean(await a.textContent(`${panel} [data-testid=access-ask][data-status=pending]`)).includes('builder is waiting for Rosa'), 'Alex sees "builder is waiting for Rosa"')
  await a.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(a, 'tool-ask-alex')

  // --- Rosa allows it for this task; builder comments, and the comment says who asked ---
  await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
  await until('the write to be granted', () => events('AccessGranted', "json_extract(data,'$.level')='write' and json_extract(data,'$.because')='asked'") > 0, LONG)
  ok('Rosa allowed it for this task: AccessGranted, write, asked')
  await until('builder to comment', () => events('OutsideToolCalled', "json_extract(data,'$.tool')='save_comment' and json_extract(data,'$.outcome')='done'") > 0, LONG)
  if (!w.realLinear) {
    const comment = (w.linear.comments[ISSUE] ?? []).at(-1)?.body ?? ''
    expect(comment.includes('Asked by Rosa in #checkout-app · done by builder'), `the comment in Linear is by CoWork and says who asked: ${clean(comment).slice(0, 160)}`)
  }
  const called = sql("select on_behalf_of, json_extract(data,'$.via') from events where type='OutsideToolCalled' and json_extract(data,'$.tool')='save_comment' and json_extract(data,'$.outcome')='done'")[0]
  expect(called[0] === sql("select id from members where handle='rosa'")[0][0] && called[1] === 'as CoWork · asked by Rosa', 'OutsideToolCalled names Rosa as whom builder worked for')
  await r.waitForSelector(`${panel} [data-testid=outside-tool-row]:has-text("Commented on ${ISSUE} in Linear")`)
  expect(clean(await r.locator(`${panel} [data-testid=tool-row]:has([data-testid=outside-tool-row]:has-text("Commented on ${ISSUE}")) [data-testid=tool-via]`).first().textContent()) === 'as CoWork · asked by Rosa',
    `the thread's row: "Commented on ${ISSUE} in Linear · as CoWork · asked by Rosa"`)
  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'tool-commented')
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector('[data-testid=access-list] [data-access="Linear · Checkout team"][data-state=granted]')
  const lines = await r.locator('[data-testid=access-list] [data-access="Linear · Checkout team"]').allTextContents()
  expect(lines.some(l => clean(l).includes("read · the project's standing access")) && lines.some(l => clean(l).includes('write, until this task ends · allowed by Rosa')),
    'the access list: Linear · Checkout team, read (standing) and write (allowed by Rosa for this task)')
  await snap(r, 'tool-access-list')
  await r.keyboard.press('Escape')

  // --- another team: builder reaches for PAY-7; it asks for Payments, and Rosa denies it ---
  await say(`@builder also read ${OTHER} in Linear and tell me in one sentence whether it is related.`)
  await until(`an ask for ${OTHER}'s team`, () => events('AccessRequested', "json_extract(data,'$.name')='Payments'") > 0, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=deny]`, { timeout: LONG })
  const other = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending] [data-testid=access-ask-title]`))
  expect(other === `builder wants to read ${OTHER} in Linear`, `another team is asked for, read: "${other}"`)
  await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=deny]`)
  await until('the read to be refused', () => events('AccessRefused', "json_extract(data,'$.because')='denied'") > 0, LONG)
  expect(!(w.linear.log ?? []).some(l => JSON.stringify(l.args ?? {}).includes(OTHER)), `nothing about ${OTHER} reached Linear: Rosa denied it`)

  if (!w.realLinear) {
    // the stand-in saw every MCP request with a good company token, and none without one: the gateway added it, the sandbox held none
    const verdicts = w.linear.log.map(l => l.token)
    expect(verdicts.length > 0 && verdicts.every(v => v === 'good'), `every request reached Linear's MCP server with a good token (${verdicts.length} requests)`)
  }
  // inside the sandbox: no Linear token in its environment or its files, and the harness reaches Linear only through 127.0.0.1:3129
  const container = w.podman('ps', '--filter', 'label=cowork.sandbox', '--format', '{{.Names}}').split('\n').find(n => n)
  if (container) {
    const env = w.podman('exec', container, 'env')
    const files = w.podman('exec', container, 'sh', '-c', 'grep -rIl -e lin_oauth_ -e lin_refresh_ -e lin_api_ -e "$0" $HOME /work /tmp 2>/dev/null; true', 'lin-secret-')
    expect(!/lin_oauth_|lin_refresh_|lin_api_|lin-secret-/.test(env) && files.trim() === '', 'the sandbox holds no Linear credential: none in its environment or files')
  }
  expect(sql("select count(*) from events where data like '%lin_oauth_%' or data like '%lin_refresh_%' or data like '%lin-secret-%'")[0][0] === 0, 'no Linear token or secret in any event')

  // --- account-wide: what names no team. Listing Linear's projects names no team, so it asks for Linear account-wide; Rosa allows it for this
  // task, and the call goes through. Then Alex, a lead, gives Checkout app Linear account-wide from the picker: read, and writes there always ask ---
  await say('@builder now list the projects in Linear with the list_projects tool, passing no team, and tell me their names in one sentence.')
  await until('an ask for account-wide', () => events('AccessRequested', "json_extract(data,'$.resource')='account-wide'") > 0, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`, { timeout: LONG })
  const wide = clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending]`))
  expect(wide.includes('builder wants to list projects in Linear') && wide.includes('what names no team in Linear'), `the ask for account-wide: "${wide.slice(0, 200)}"`)
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'tool-ask-account-wide')
  await r.click(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
  await until('builder to list the projects', () => events('OutsideToolCalled', "json_extract(data,'$.tool')='list_projects' and json_extract(data,'$.outcome')='done' and json_extract(data,'$.resources[0].id')='account-wide'") > 0, LONG)
  ok('Rosa allowed it for this task, and builder listed Linear\'s projects through account-wide: OutsideToolCalled list_projects, done')
  await a.goto(`${w.BASE}/p/${projectId}`); await a.waitForSelector('[data-testid=project-tools]')
  await a.click('[data-testid=add-tool]'); await a.waitForSelector('[data-testid=tool-picker] [data-testid=pick-tool-account-wide]')
  await a.locator('[data-testid=tool-picker]').scrollIntoViewIfNeeded(); await snap(a, 'project-tools-pick-account-wide')
  await a.click('[data-testid=pick-tool-account-wide]')
  await a.waitForSelector('[data-tool="linear:account-wide"] [data-testid=writes-always-ask]')
  expect(events('ProjectToolAdded', "json_extract(data,'$.resource')='account-wide' and json_extract(data,'$.writes')=0") === 1 &&
    await a.locator('[data-tool="linear:account-wide"] [data-testid=agents-may-write]').count() === 0,
    'Alex gave Checkout app Linear account-wide: ProjectToolAdded, read; "Writes always ask", and no switch')
  await a.locator('[data-testid=project-tools]').scrollIntoViewIfNeeded(); await snap(a, 'project-tools-account-wide')

  // --- Rosa says it's done; builder resolves the thread, and the access ends ---
  await say('@builder thanks, that is all: resolve the thread.')
  await until('the access to end with the task', () => events('AccessEnded') > 0, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ended]`)
  ok('builder resolved the thread: AccessEnded, and the thread says so')
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector('[data-testid=access-list] [data-access="Linear · Checkout team"][data-state=ended]')
  await snap(r, 'tool-access-ended')
  await r.keyboard.press('Escape')

  const phone = await w.browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, storageState: await w.R.ctx.storageState() })
  const rp = await phone.newPage()
  await rp.goto(`${w.BASE}/c/${channelId}/t/${thread}`); await rp.waitForSelector('[data-testid=access-chip]')
  await rp.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(rp, 'tool-phone')
  await phone.close()
  console.log('\ntools on demand: all checks passed')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa']]) await p.screenshot({ path: `${SHOTS}FAIL-tools-${n}.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /tool|access|connection|sandbox|linear|fail|error|exception|warn/i.test(l)).slice(-40).join('\n'))
  if (w.linear?.log) console.error('--- stand-in MCP log ---\n' + JSON.stringify(w.linear.log.slice(-20)))
  process.exitCode = 1
} finally { clearInterval(allowOthers); await w.cleanup() }
