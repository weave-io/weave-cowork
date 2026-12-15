// Live check: automations, slice 3, part 1 (schedules, approvals and the Post step; mockups/cowork/automations.html, steps 15 and 16). The
// demo: "on its day, Friday digest gives scribe the week, waits for Rosa's 'Post it', then posts scribe's answer in #general as scribe, via
// Friday digest." Rosa makes the digest in the builder (a schedule due two minutes from now, in UTC); when it comes due the run opens its
// thread in #checkout-app as the automation, scribe (a team agent: real pool, real OpenCode) writes the week up, the approval waits for Rosa
// (Sam sees "Friday digest is waiting for Rosa"), and Rosa presses Post it.
// Starts its own server (default port 5885) in ~/.cache/cw-auto-<port>.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-digest.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5885)
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/automations/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cw-auto-${PORT}`
const instructions = 'You are scribe, a team agent at Lumen Labs. You write short, plain summaries. Never use tools that change anything.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'scribe', about: 'Writes summaries' })
const { BASE, sql, until, a, r, s, api, snap } = w
const phone = async (p, name) => {
  const ctx = await w.browser.newContext({ viewport: { width: 390, height: 844 }, storageState: await p.context().storageState() })
  const ph = await ctx.newPage()
  for (const theme of ['dark', 'light']) {
    await ph.goto(p.url()); await ph.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme)
    await ph.reload(); await ph.waitForTimeout(1200); await ph.screenshot({ path: `${SHOTS}${name}-phone-${theme}.png` })
  }
  await ctx.close(); ok(`phone screenshots of ${name}`)
}

try {
  const project = w.projectId
  const rosa = sql("select id from members where handle='rosa'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })
  const checkoutApp = w.channelId
  await api(s, 'POST', `/channels/${checkoutApp}/posts`, { body: 'Shipped saved cards today. The refund rounding fix goes out tomorrow.' })
  for (const p of [r, s]) await p.reload()

  // Rosa makes Friday digest in the builder: a schedule due two minutes from now (UTC), three steps
  const due = new Date(Date.now() + 2 * 60_000 + 30_000)
  const at = `${String(due.getUTCHours()).padStart(2, '0')}:${String(due.getUTCMinutes()).padStart(2, '0')}`
  await r.goto(`${BASE}/p/${project}/automations/new`)
  await r.waitForSelector('[data-testid=automation-builder]')
  await r.fill('[data-testid=builder-name]', 'Friday digest')
  await r.click('[data-testid=builder-kind-schedule]')
  await r.click('[data-day="5"]')                                                   // Friday off (it's on by default) …
  await r.click(`[data-day="${due.getUTCDay()}"]`)                                   // … and today on, so it comes due now
  await r.fill('[data-testid=builder-at]', at)
  await r.fill('[data-testid=builder-zone]', 'Etc/UTC')
  await r.click('[data-testid=builder-agent]'); await r.click('[role=option]:has-text("scribe")')
  await r.fill('[data-testid=builder-instruction]', 'Write up the week in Checkout app for the team in three short bullet points (shipped, failed deploys, waiting on someone), from what you can read in #checkout-app with cowork_read_channel. Answer in this thread with the digest only.')
  await r.click('[data-testid=builder-add-step]'); await r.click('[data-testid=add-approval]')
  await r.fill('[data-testid=builder-question]', "Post scribe's digest in #general?")
  await r.fill('[data-testid=builder-yes]', 'Post it'); await r.fill('[data-testid=builder-no]', 'Not this week')
  await r.click('[data-testid=builder-add-step]'); await r.click('[data-testid=add-post]')
  await r.click('[data-testid=builder-post-channel]'); await r.click('[role=option]:has-text("#general")')
  expect((await r.textContent('[data-testid=builder-post-what]')).includes("scribe's last answer"), "the Post step posts scribe's last answer by default")
  await snap(r, 'builder-digest')
  await r.click('[data-testid=builder-save]')
  await r.waitForURL(/\/automations\/\d+$/)
  const digest = sql("select member_id from automations where name='Friday digest'")[0][0]
  const def = JSON.parse(sql(`select definition from automations where member_id=${digest}`)[0][0])
  expect(def.trigger.kind === 'schedule' && def.trigger.at === at && def.steps.map(x => x.kind).join() === 'giveWork,approval,post', `Rosa saves it, on: a schedule at ${at} UTC; give work, approval, post`)
  await phone(r, 'builder-digest')

  // its time comes
  await until('ScheduleDue', () => sql(`select count(*) from events where type='ScheduleDue' and stream_id='automation-${digest}'`)[0][0] === 1, 240000)
  const thread = await until('the run to open its thread', () => sql(`select thread_id from automation_runs where automation_id=${digest} and n=1`)[0]?.[0])
  expect(sql(`select channel_id, author_id from posts where id=${thread}`)[0].join() === `${checkoutApp},${digest}`, 'the run opens its thread in #checkout-app, as the automation')
  const card = await until('scribe to answer and the run to ask Rosa', () => sql("select id from posts where kind='approval'")[0]?.[0], 300000)
  ok('scribe answered, and the run asks Rosa')
  await s.goto(`${BASE}/c/${checkoutApp}/t/${thread}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=approval-waiting]')
  expect((await s.textContent('[data-testid=thread-panel] [data-testid=approval-waiting]')).trim() === 'Friday digest is waiting for Rosa', 'Sam sees "Friday digest is waiting for Rosa"')
  await snap(s, 'digest-waiting')
  await r.goto(`${BASE}/c/${checkoutApp}/t/${thread}`)
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=approval-card] [data-answer=yes]')
  expect((await r.textContent('[data-testid=thread-panel] [data-testid=approval-card] [data-answer=yes]')).trim() === 'Post it', 'Rosa gets "Post it" and "Not this week"')
  await snap(r, 'digest-approval')
  await phone(r, 'digest-approval')
  expect((await api(r, 'GET', '/unread')).asks >= 1, 'the approval counts in her Activity')

  // Post it
  await r.click('[data-testid=thread-panel] [data-testid=approval-card] [data-answer=yes]')
  await until('the run to finish', () => sql(`select state from automation_runs where automation_id=${digest} and n=1`)[0]?.[0] === 'finished', 30000)
  const general = sql("select id from channels where name='general'")[0][0]
  const posted = sql(`select author_id, json_extract(meta,'$.via.name') from posts where channel_id=${general} and thread_id is null order by id desc limit 1`)[0]
  expect(posted[0] === w.agentId && posted[1] === 'Friday digest', "scribe's answer posts in #general as scribe, via Friday digest")
  await r.goto(`${BASE}/c/${general}`)
  await r.waitForSelector('[data-testid=post-via]')
  expect((await r.textContent('[data-testid=post-via]')).trim() === 'via Friday digest', '#general shows it "via Friday digest"')
  await snap(r, 'digest-general')
  await phone(r, 'digest-general')
  await r.goto(`${BASE}/p/${project}/automations/${digest}/runs/1`)
  await r.waitForSelector('[data-testid=run-events] .ev')
  const evs = (await r.locator('[data-testid=run-events] .ev .chip').allTextContents()).map(x => x.trim())
  expect(['RunStarted', 'Give work', 'StepDone', 'Ask for approval', 'ApprovalAsked', 'ApprovalGiven', 'StepDone', 'Post', 'StepDone', 'RunFinished'].join() === evs.join(), `run 1's stream: ${evs.join(', ')}`)
  await snap(r, 'digest-run')
  console.log('\nAutomations, slice 3 (schedules, approvals, the Post step): all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup()
}
