// Access asks (access on demand, slice 3, part 2; mockups/cowork/access-on-demand.html, steps 3 and 4). The world of connections-world.mjs:
// a real server, the GitHub stand-in, a real pool under gVisor and real OpenCode 2.4.1. The demo: Rosa asks builder to get write access to
// lumen-labs/payments-api; builder finds it with cowork_find_resources and asks with cowork_request_access; the ask card waits for Rosa, and
// Alex (a lead) sees whom it waits for and when he may answer; Rosa allows it for this task; builder is told; the thread's access chip lists
// it, "allowed by Rosa"; builder resolves the thread, and the access ends: the thread says so and the list says "ended".
// Starts its own server (default port 5886) in ~/.cache/cowork-access-asks.
//   node tests/live/access-asks.mjs        (screenshots go to docs/screens/access-on-demand/)
import { expect, ok } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { homedir } from 'node:os'

const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/access-on-demand/', import.meta.url).pathname
const LONG = 240000
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()
const w = await lumenLabsWorld({
  dir: `${homedir()}/.cache/cowork-access-asks`, port: process.env.PORT ?? '5886', shots: SHOTS,
  instructions: 'You are builder. When someone needs a repository, first call cowork_find_resources to find it, then cowork_request_access({ resource, level: "write", why }) once. ' +
    'If CoWork asked someone, reply in one short sentence and end your turn. When a message says access was allowed, reply in one sentence that you have it. ' +
    'Only when someone tells you the work is done, call cowork_resolve_thread with a one-line summary. Never run shell commands.',
})
const { sql, until, a, r, snap, channelId } = w
const events = (type) => sql(`select count(*) from events where type='${type}'`)[0][0]
const panel = '[data-testid=thread-panel]'
try {
  await r.goto(`${w.BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@builder the refund webhook needs a fix in payments-api, in our GitHub. Get write access to it for this task; that is all for now.')
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await r.goto(`${w.BASE}/c/${channelId}/t/${thread}`)
  await r.waitForSelector(`${panel} [data-testid=access-ask]`, { timeout: LONG })
  expect(clean(await r.textContent(`${panel} [data-testid=access-ask-title]`)) === 'builder wants to push to lumen-labs/payments-api', 'the ask card: "builder wants to push to lumen-labs/payments-api"')
  expect(clean(await r.textContent(`${panel} [data-testid=access-ask-why]`)).endsWith("write, until this task ends · as CoWork, through Lumen Labs' GitHub"), 'it says the level, how long and through which connection')
  expect(await r.locator(`${panel} [data-testid=access-ask] [data-answer=task]`).count() === 1 && await r.locator(`${panel} [data-testid=access-ask] [data-answer=project]`).count() === 0,
    'Rosa, who started the thread, may allow it for this task; she is not a lead, so not for the project')
  expect(sql("select count(*) from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='cowork_find_resources'")[0][0] >= 1, 'builder looked it up with cowork_find_resources first')
  await r.waitForSelector(`${panel} [data-testid=access-chip]`)
  await snap(r, 'access-ask-rosa')

  await a.goto(`${w.BASE}/c/${channelId}/t/${thread}`); await a.waitForSelector(`${panel} [data-testid=access-ask]`)
  const waiting = clean(await a.textContent(`${panel} [data-testid=access-ask]`))
  expect(waiting.includes('builder is waiting for Rosa') && waiting.includes(', and allow it for the project') && await a.locator(`${panel} [data-testid=access-ask] [data-answer]`).count() === 0,
    'Alex, a lead, sees whom it waits for and when he may answer, and allow it for the project: ' + waiting.slice(-110))
  await snap(a, 'access-ask-alex')

  await r.click(`${panel} [data-testid=access-ask] [data-answer=task]`)
  await until('access to be granted', () => events('AccessGranted') === 1, 30000)
  await r.waitForSelector(`${panel} [data-testid=access-ask-answered]:has-text("Rosa allowed it for this task")`)
  ok('Rosa allowed it for this task: AccessGranted, and the card says so')
  await until('builder to be told and answer', () => sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${thread}'`)[0][0] >= 2, LONG)
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector('[data-testid=access-list]')
  const granted = clean(await r.textContent('[data-testid=access-list] [data-access="lumen-labs/payments-api"]'))
  expect(granted.startsWith('lumen-labs/payments-api') && granted.includes('write, until this task ends · allowed by Rosa at'), 'the access chip lists it: ' + granted)
  await snap(r, 'access-chip-granted')
  await r.keyboard.press('Escape')

  await r.fill(`${panel} [data-testid=composer]`, '@builder thanks, that is all for this task: resolve the thread.')
  await r.keyboard.press('Enter')
  await until('the access to end with the task', () => events('AccessEnded') === 1, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ended]:has-text("builder's access ended with the task: lumen-labs/payments-api")`)
  ok('builder resolved the thread: AccessEnded, and the thread says "builder\'s access ended with the task"')
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector('[data-testid=access-list] [data-state=ended]')
  expect(clean(await r.textContent('[data-testid=access-list] [data-state=ended]')).includes('ended when the thread was resolved'), 'the list says it ended when the thread was resolved')
  await snap(r, 'access-ended')
  await r.keyboard.press('Escape')
  expect(sql("select count(*) from events where data like '%ghs_%' or data like '%PRIVATE KEY%'")[0][0] === 0, 'no token and no key in any event')
  console.log('\naccess asks: all checks passed')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa']]) await p.screenshot({ path: `${SHOTS}FAIL-access-asks-${n}.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /access|connection|fail|error|exception|warn/i.test(l)).slice(-30).join('\n'))
  process.exitCode = 1
} finally { await w.cleanup() }
