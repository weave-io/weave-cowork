// Live check: automations, slice 3 (agents' drafts; mockups/cowork/automations.html, steps 14 to 16). The demo: "scribe drafts Friday
// digest, Rosa turns it on, and on Friday it waits for her 'Post it' before posting in #general." Rosa asks scribe (a team agent: real pool,
// real OpenCode) for a weekly digest; scribe drafts it with cowork_draft_automation; Sam sees it waiting for a lead; Rosa reviews it in the
// builder, moves its time to two minutes from now (so "Friday" is now) and turns it on; it comes due, scribe writes the week up, the approval
// waits for Rosa, and she presses Post it.
// Starts its own server (default port 5885) in ~/.cache/cw-auto-<port>.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-draft.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5885)
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/automations/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cw-auto-${PORT}`
const instructions = 'You are scribe, a team agent at Lumen Labs. You write short, plain summaries. Never use tools that change anything. When someone asks for work that should happen by itself, draft an automation with cowork_draft_automation.'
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

  // Rosa asks scribe for a weekly digest; scribe drafts it
  const ask = (await api(r, 'POST', `/channels/${checkoutApp}/posts`, { body: '@scribe every Friday at 16:00, write up the week in Checkout app (what shipped, failed deploys, threads still waiting on someone) and post it in #general. I want to approve it before it goes to #general. Draft an automation for it, called Friday digest, with you writing it, me approving, then your answer posted in #general.' })).id
  const drafted = await until('scribe to draft it', () => sql("select member_id, state from automations where name='Friday digest'")[0], 300000)
  expect(drafted[1] === 'draft', 'scribe drafts Friday digest with cowork_draft_automation; it is a draft, off')
  const digest = drafted[0]
  const def = JSON.parse(sql(`select definition from automations where member_id=${digest}`)[0][0])
  expect(def.trigger.kind === 'schedule' && def.trigger.days.includes(5) && def.whoAnswers.personId === rosa, `its trigger: ${def.trigger.kind} on days ${def.trigger.days} at ${def.trigger.at}; steps ${def.steps.map(x => x.kind).join(', ')}; Rosa answers`)
  await until('scribe to finish its turn', () => sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${ask}'`)[0][0] > 0, 120000)
  await s.goto(`${BASE}/c/${checkoutApp}/t/${ask}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=draft-waiting]')
  expect((await s.textContent('[data-testid=thread-panel] [data-testid=draft-waiting]')).includes('Waiting for a lead of Checkout app'), 'Sam sees the draft card: "Waiting for a lead of Checkout app (…) to turn it on"')
  await snap(s, 'draft-card')
  await r.goto(`${BASE}/c/${checkoutApp}/t/${ask}`)
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=draft-review]')
  await snap(r, 'draft-card-rosa')
  await phone(r, 'draft-card-rosa')

  // Rosa reviews it: so that "Friday" is now, it runs today, two minutes from now (UTC); she turns it on
  await r.click('[data-testid=thread-panel] [data-testid=draft-review]')
  await r.waitForSelector('[data-testid=builder-draft]')
  await snap(r, 'draft-review')
  const due = new Date(Date.now() + 2 * 60_000 + 30_000)
  const at = `${String(due.getUTCHours()).padStart(2, '0')}:${String(due.getUTCMinutes()).padStart(2, '0')}`
  if (!(await r.getAttribute(`[data-day="${due.getUTCDay()}"]`, 'aria-pressed') === 'true')) await r.click(`[data-day="${due.getUTCDay()}"]`)
  await r.fill('[data-testid=builder-at]', at)
  await r.fill('[data-testid=builder-zone]', 'Etc/UTC')
  await r.click('[data-testid=builder-save]')
  await until('version 2', () => sql(`select version from automations where member_id=${digest}`)[0][0] === 2)
  await r.click('[data-testid=builder-on]')
  await until('it to be on', () => sql(`select state from automations where member_id=${digest}`)[0][0] === 'on')
  ok(`Rosa moves it to ${at} UTC today and turns it on`)
  await s.goto(`${BASE}/c/${checkoutApp}/t/${ask}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=draft-on]')
  ok('the draft card says it is on, with its next run')
  await snap(s, 'draft-on')

  // its time comes: scribe writes, the approval waits for Rosa, she posts it
  await until('ScheduleDue', () => sql(`select count(*) from events where type='ScheduleDue' and stream_id='automation-${digest}'`)[0][0] === 1, 240000)
  const thread = await until('the run to open its thread', () => sql(`select thread_id from automation_runs where automation_id=${digest} and n=1`)[0]?.[0])
  const steps = def.steps.map(x => x.kind)
  if (steps.includes('approval')) {
    await until('the run to ask Rosa', () => sql("select id from posts where kind='approval'")[0]?.[0], 300000)
    await s.goto(`${BASE}/c/${checkoutApp}/t/${thread}`)
    await s.waitForSelector('[data-testid=thread-panel] [data-testid=approval-waiting]')
    expect((await s.textContent('[data-testid=thread-panel] [data-testid=approval-waiting]')).trim() === 'Friday digest is waiting for Rosa', 'on "Friday", Sam sees "Friday digest is waiting for Rosa"')
    await r.goto(`${BASE}/c/${checkoutApp}/t/${thread}`)
    await r.click('[data-testid=thread-panel] [data-testid=approval-card] [data-answer=yes]')
    ok('Rosa presses its yes')
  }
  await until('the run to finish', () => sql(`select state from automation_runs where automation_id=${digest} and n=1`)[0]?.[0] === 'finished', 300000)
  if (steps.includes('post')) {
    const general = sql("select id from channels where name='general'")[0][0]
    const posted = sql(`select author_id, json_extract(meta,'$.via.name') from posts where channel_id=${general} and thread_id is null order by id desc limit 1`)[0]
    expect(posted?.[1] === 'Friday digest', `it posts in #general, via Friday digest (as ${posted?.[0] === w.agentId ? 'scribe' : 'the automation'})`)
    await r.goto(`${BASE}/c/${general}`); await r.waitForSelector('[data-testid=post-via]')
    await snap(r, 'draft-general')
  }
  console.log('\nAutomations, slice 3 (drafts): all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup()
}
