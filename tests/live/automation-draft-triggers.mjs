// Live check: agents draft any trigger (cowork_draft_automation). The demo: "Rosa asks scribe to set up bug triage; scribe drafts Bug triage,
// a 🐛 reaction anywhere in Checkout app, and its card says so; Rosa reviews it and turns it on; Sam reacts 🐛 to a post and scribe takes it.
// Rosa asks scribe for a bug report form; its draft card lists the form's questions."
// The world of connections-world.mjs (real pool, real OpenCode). Starts its own server (default port 5885).
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-draft-triggers.mjs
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
const trigger = name => JSON.parse(sql(`select definition from automations where name='${name}'`)[0][0]).trigger

try {
  const project = w.projectId, checkoutApp = w.channelId
  const rosa = sql("select id from members where handle='rosa'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })

  // Rosa asks scribe to set up bug triage; scribe drafts a reaction trigger
  const ask = (await api(r, 'POST', `/channels/${checkoutApp}/posts`, { body: '@scribe whenever someone reacts 🐛 to a post anywhere in Checkout app, I want you to read that post and say in one sentence what might cause it. Draft an automation for it called Bug triage, with you doing the work. Leave its channel out, so it watches every channel of the project.' })).id
  await until('scribe to draft Bug triage', () => sql("select member_id from automations where name='Bug triage'")[0], 300000)
  const t = trigger('Bug triage')
  expect(t.kind === 'reaction' && t.emoji === '🐛', `scribe drafted Bug triage: a ${t.kind} trigger, ${t.emoji}, ${t.channelId === 0 ? 'anywhere in the project' : `channel ${t.channelId}`}`)
  const triage = sql("select member_id from automations where name='Bug triage'")[0][0]
  expect(sql(`select state from automations where member_id=${triage}`)[0][0] === 'draft', 'it is a draft: it does nothing')
  await until('scribe to finish its turn', () => sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${ask}'`)[0][0] > 0, 120000)
  await r.goto(`${BASE}/c/${checkoutApp}/t/${ask}`)
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=draft-review]')
  const sentence = (await r.textContent('[data-testid=thread-panel] [data-testid=draft-sentence]')).replace(/\s+/g, ' ')
  expect(sentence.includes('When someone reacts 🐛 to a post'), `the draft card says "${sentence}"`)
  await snap(r, 'draft-reaction-card')
  await phone(r, 'draft-reaction-card')

  // Rosa reviews it and turns it on
  await r.click('[data-testid=thread-panel] [data-testid=draft-review]')
  await r.waitForSelector('[data-testid=builder-emoji]')
  expect(await r.inputValue('[data-testid=builder-emoji]') === '🐛', 'the builder shows the reaction and its emoji')
  await r.click('[data-testid=builder-on]')
  await until('Bug triage to be on', () => sql(`select state from automations where member_id=${triage}`)[0][0] === 'on')
  ok('Rosa turns Bug triage on')
  await snap(r, 'draft-reaction-on')

  // Sam reacts 🐛 to a post; scribe takes it
  const bug = (await api(s, 'POST', `/channels/${checkoutApp}/posts`, { body: 'Refunds on saved cards come out a cent short.' })).id
  await api(s, 'PUT', `/posts/${bug}/reactions/${encodeURIComponent('🐛')}`)
  await until('scribe to take the post', () => sql(`select count(*) from events where type='TaskAccepted' and json_extract(data,'$.threadId')=${bug}`)[0][0] === 1, 60000)
  ok('Sam reacts 🐛 to a post: scribe takes it, for Rosa')

  // Rosa asks scribe for a bug report form, in the same thread (its sandbox, as the pool has room for two); its draft card lists the questions
  const turns = sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${ask}'`)[0][0]
  await api(r, 'POST', `/channels/${checkoutApp}/posts`, { threadId: ask, body: '@scribe I also want a form in #checkout-app called Report a checkout bug, with two questions: "What happened" (a long answer) and "Order number" (optional). When someone fills it in, you read the answers and say in one sentence what might cause it. Draft the automation, called Bug reports.' })
  await until('scribe to draft Bug reports', () => sql("select member_id from automations where name='Bug reports'")[0], 300000)
  const f = trigger('Bug reports')
  expect(f.kind === 'form' && f.form.questions.length === 2, `scribe drafted Bug reports: a form, "${f.form.title}", with ${f.form.questions.map(q => q.label).join(' and ')}`)
  await until('scribe to finish its turn', () => sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${ask}'`)[0][0] > turns, 120000)
  await s.goto(`${BASE}/c/${checkoutApp}/t/${ask}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=draft-questions]')
  const questions = (await s.textContent('[data-testid=thread-panel] [data-testid=draft-questions]')).replace(/\s+/g, ' ')
  expect(questions.includes('What happened') && questions.includes('Order number'), `the draft card lists the questions: "${questions}"`)
  await snap(s, 'draft-form-card')
  await phone(s, 'draft-form-card')
  console.log('\nAutomations, drafting any trigger: all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
  try { console.error('refused drafts:', JSON.stringify(sql("select data from events where type='CoworkToolCalled' and json_extract(data,'$.refused')=1"))) } catch { }
} finally {
  await w.cleanup()
}
