// Live check: automations, CoWork's own triggers (mockups/cowork/automations.html, the trigger menu's "In CoWork"). The demo: "Rosa makes
// Bugs to fixer in the builder: when someone reacts 🐛 to a post anywhere in Checkout app, fixer looks into it, then whoever reacted approves.
// Sam reacts 🐛 to a post in #checkout-app; fixer answers in its thread, for Sam. Sam leaves the approval for over a minute, so Nudge (an ask
// that waits longer than 1 minute) posts in #checkout-app. Sam approves and resolves the thread with ✅ on fixer's answer, so Resolved notes
// (a thread is resolved) posts in #general. Sam leaves Checkout app and joins it again, so Welcome gives fixer a thread 'Sam joined Checkout
// app'. Try it on past events shows the 🐛 reactions it would have run on."
// The world of connections-world.mjs (real pool, real OpenCode). Starts its own server (default port 5885).
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-cowork-triggers.mjs
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5885)
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/automations/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cw-auto-${PORT}`          // short: the pool's sockets live under it

const instructions = 'You are fixer, a team agent at Lumen Labs. You look into bugs in checkout-app. Keep answers to one sentence. Never change anything.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Looks into bugs' })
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
const react = (page, post, emoji) => api(page, 'PUT', `/posts/${post}/reactions/${encodeURIComponent(emoji)}`)
const runsOf = id => sql(`select n, state from automation_runs where automation_id=${id} order by n`)

try {
  const project = w.projectId, checkout = w.channelId
  const rosa = sql("select id from members where handle='rosa'")[0][0], sam = sql("select id from members where handle='sam'")[0][0]
  const general = sql("select id from channels where name='general'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })

  // Rosa makes Bugs to fixer in the builder
  await r.goto(`${BASE}/p/${project}/automations/new`)
  await r.waitForSelector('[data-testid=builder-name]')
  await r.fill('[data-testid=builder-name]', 'Bugs to fixer')
  await r.click('[data-testid=builder-kind-reaction]')
  await r.fill('[data-testid=builder-emoji]', '🐛')
  await r.click('[data-testid=builder-channel]'); await r.click('[role=option]:has-text("anywhere in the project")')
  await r.click('[data-testid=builder-agent]'); await r.click('[role=option]:has-text("fixer")')
  await r.fill('[data-testid=builder-instruction]', 'Someone marked {post.link} as a bug. Read it and say in one sentence what might cause it. Do nothing else.')
  await r.click('[data-testid=builder-add-step]'); await r.click('[data-testid=add-approval]')
  await r.fill('[data-testid=builder-question]', 'Is that the cause?')
  await r.click('[data-testid=who-caused]')
  expect((await r.textContent('[data-testid=who-caused] + span')).includes('Who reacted'), 'the builder: "Whoever caused it" says "Who reacted"')
  await snap(r, 'trigger-reaction-builder')
  await r.click('[data-testid=builder-save]')
  await r.waitForURL(/automations\/\d+$/)
  await phone(r, 'trigger-reaction-builder')
  const bugs = Number(r.url().split('/').pop())
  await until('Bugs to fixer to be on', () => sql(`select state from automations where member_id=${bugs}`)[0]?.[0] === 'on')
  ok('Rosa saved Bugs to fixer: a 🐛 reaction anywhere in Checkout app gives fixer the post, then whoever reacted approves')

  // the other three, through the API (the builder's own screenshots below)
  const make = async body => { const { id } = await api(r, 'POST', `/projects/${project}/automations`, body); await api(r, 'POST', `/projects/${project}/automations/${id}/on`); return id }
  const nudge = await make({ name: 'Nudge', trigger: { kind: 'waiting', channelId: null, waitMinutes: 1 }, whoAnswers: { kind: 'person', personId: rosa },
    steps: [{ kind: 'post', channelId: checkout, text: 'An approval has waited over a minute: have a look when you can.' }] })
  const notes = await make({ name: 'Resolved notes', trigger: { kind: 'resolved', channelId: checkout, resolvedBy: w.agentId }, whoAnswers: { kind: 'person', personId: rosa },
    steps: [{ kind: 'post', channelId: general, text: 'A thread in #checkout-app was resolved.' }] })
  const welcome = await make({ name: 'Welcome', trigger: { kind: 'joined', channelId: checkout }, whoAnswers: { kind: 'person', personId: rosa },
    steps: [{ kind: 'giveWork', agentId: w.agentId, instruction: 'Welcome {person.name} to Checkout app in one friendly sentence. Do nothing else.' }] })
  await r.goto(`${BASE}/p/${project}/automations`)
  await r.waitForSelector('[data-automation=Welcome]')
  const list = (await r.textContent('body')).replace(/\s+/g, ' ')
  expect(list.includes('When someone reacts 🐛 to a post anywhere in the project') && list.includes('When an ask waits longer than 1 minute anywhere in the project')
    && list.includes('When fixer resolves a thread in #checkout-app') && list.includes('When someone joins the project'), 'the list says each in a sentence')
  await snap(r, 'trigger-list')

  // Sam reacts 🐛 to a post in #checkout-app
  const bug = (await api(s, 'POST', `/channels/${checkout}/posts`, { body: 'Refunds on saved cards come out a cent short.' })).id
  await react(s, bug, '🐛')
  await until('fixer to take the post, for Sam', () => sql(`select count(*) from events where type='TaskAccepted' and json_extract(data,'$.threadId')=${bug}`)[0][0] === 1, 60000)
  ok('Sam reacts 🐛 to a post: Bugs to fixer gives fixer that post, for Sam')
  const card = await until('fixer to answer and the approval to wait for Sam', () => sql(`select id from posts where kind='approval' and thread_id=${bug}`)[0]?.[0], 240000)
  const answer = sql(`select id, body from posts where thread_id=${bug} and author_id=${w.agentId} and kind='text' order by id desc limit 1`)[0]
  ok(`fixer answered in the post's thread: "${answer[1].slice(0, 120)}"`)

  // Sam leaves the approval: after a minute Nudge posts
  const nudged = await until('Nudge to post', () => sql(`select body from posts where channel_id=${checkout} and author_id=${nudge} and thread_id is null`)[0]?.[0], 120000)
  expect(nudged.startsWith('An approval has waited'), `the approval waited over a minute: Nudge posted "${nudged}"`)
  expect(sql(`select json_extract(data,'$.forId') from events where stream_id='run-${nudge}-1' and type='RunStarted'`)[0][0] === rosa, "Nudge's run is for Rosa, whom it names")
  await s.goto(`${BASE}/c/${checkout}`)
  await s.waitForSelector(`text=${nudged.slice(0, 30)}`)
  const hints = (await s.textContent('body')).replace(/\s+/g, ' ')
  expect(hints.includes('Bugs to fixer watches 🐛 reactions here') && hints.includes('Nudge watches asks that wait here') && hints.includes('Resolved notes watches resolved threads here') && hints.includes('Welcome posts here'),
    "under #checkout-app's composer: what each automation watches there, the project-wide ones too")
  await snap(s, 'trigger-waiting-nudge')

  // Sam approves and resolves the thread with ✅ on fixer's answer
  await s.goto(`${BASE}/c/${checkout}/t/${bug}`)
  await s.waitForSelector('[data-testid=approval-card] [data-answer=yes]')
  await snap(s, 'trigger-reaction-thread')
  await phone(s, 'trigger-reaction-thread')
  await s.click('[data-testid=approval-card] [data-answer=yes]')
  await until('the run to finish', () => runsOf(bugs)[0]?.[1] === 'finished', 30000)
  // the loop guard: a 🐛 on the post its own run made (the instruction in the thread) starts nothing, and says so
  const instruction = sql(`select id from posts where thread_id=${bug} and author_id=${bugs} and kind='text' order by id limit 1`)[0][0]
  await react(s, instruction, '🐛')
  await until('the reaction on its own post to be skipped', () => runsOf(bugs)[1]?.[1] === 'skipped', 30000)
  ok("Sam reacts 🐛 to the instruction Bugs to fixer posted: run 2 is skipped (posted in one of its own runs)")
  await react(s, answer[0], '✅')
  const resolved = await until('Resolved notes to post in #general', () => sql(`select body from posts where channel_id=${general} and author_id=${notes}`)[0]?.[0], 30000)
  expect(resolved === 'A thread in #checkout-app was resolved.', `Sam resolves the thread with ✅ on fixer's answer (fixer's outcome): Resolved notes, by fixer only, posts "${resolved}" in #general`)
  expect(sql(`select json_extract(data,'$.postId') from events where stream_id='run-${notes}-1' and type='RunStarted'`)[0][0] === bug, "its run is about the thread's root")

  // Sam leaves Checkout app and joins it again; a new role isn't joining
  await api(a, 'PUT', `/projects/${project}/members/${sam}`, { role: 'lead' })
  await api(a, 'PUT', `/projects/${project}/members/${sam}`, { role: 'member' })
  await new Promise(res => setTimeout(res, 2000))
  expect(runsOf(welcome).length === 0, 'Sam made lead and back: no run (a new role is not joining)')
  await api(a, 'DELETE', `/projects/${project}/members/${sam}`)
  await api(a, 'PUT', `/projects/${project}/members/${sam}`, { role: 'member' })
  const thread = await until('Welcome to start a thread', () => sql(`select thread_id from automation_runs where automation_id=${welcome}`)[0]?.[0], 30000)
  expect(sql(`select body from posts where id=${thread}`)[0][0] === 'Sam joined Checkout app', 'Sam joins again: Welcome opens a thread "Sam joined Checkout app"')
  const hello = await until('fixer to welcome Sam', () => sql(`select body from posts where thread_id=${thread} and author_id=${w.agentId} and kind='text' and body like '%Sam%' order by id desc`)[0]?.[0], 240000)
  expect(hello.includes('Sam'), `fixer welcomes Sam: "${hello.slice(0, 120)}"`)
  expect(sql(`select body from posts where thread_id=${thread} and author_id=${welcome}`)[0][0] === 'Welcome Sam to Checkout app in one friendly sentence. Do nothing else.', 'the instruction names Sam, unmarked')
  await r.goto(`${BASE}/c/${checkout}/t/${thread}`)
  await r.waitForSelector(`text=${hello.slice(0, 20)}`)
  await snap(r, 'trigger-joined-thread')

  // Try it on past events, on Bugs to fixer
  await react(r, bug, '👍')
  await r.goto(`${BASE}/p/${project}/automations/${bugs}`)
  await r.click('[data-testid=replay-run]')
  await r.waitForSelector('[data-testid=replay-summary]')
  const summary = (await r.textContent('[data-testid=replay-summary]')).replace(/\s+/g, ' ')
  expect(summary.includes('in Checkout app: 1 run') && (await r.textContent('[data-testid=replay]')).includes("2 reactions didn't match"), `Try it on past events: "${summary}"; Sam's ✅ and Rosa's 👍 didn't match`)
  await snap(r, 'trigger-reaction-replay')

  // the resolved builder: by fixer
  await r.goto(`${BASE}/p/${project}/automations/${notes}`)
  await r.waitForSelector('[data-testid=builder-resolved-by]')
  expect((await r.textContent('[data-testid=builder-resolved-by]')).includes('fixer'), 'the builder shows Resolved notes is for threads fixer resolves')
  await snap(r, 'trigger-resolved-builder')
  await phone(r, 'trigger-resolved-builder')

  // the waiting builder, for its screenshot
  await r.goto(`${BASE}/p/${project}/automations/${nudge}`)
  await r.waitForSelector('[data-testid=builder-wait]')
  expect(await r.inputValue('[data-testid=builder-wait]') === '1' && (await r.textContent('[data-testid=builder-wait-unit]')).includes('minutes'), 'the builder shows Nudge waits 1 minute')
  await snap(r, 'trigger-waiting-builder')
  console.log('\nAutomations, CoWork\'s own triggers: all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup()
}
