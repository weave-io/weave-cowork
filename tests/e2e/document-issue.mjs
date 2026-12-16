// Documents from an issue, end to end (writing together, slice 3): two people signed in through Dex, the Linear stand-in
// (tests/live/linear-standin.mjs: Linear's OAuth and its MCP tools, get_issue, save_issue and save_comment as the real ones answer) and a
// scratch server. The demo: Alex connects the company's Linear and gives Checkout app the Checkout team, agents may write; Rosa joins → in a
// thread, Rosa opens LUM-142 ("Open a document", a Linear issue): its description to write in, its fields (state, priority, assignee) the
// tool's → Alex opens its card and both write in it → someone edits LUM-142 in Linear: "Changed in Linear", the change, and Save to Linear
// waits → Rosa brings it in and saves: LUM-142's description in Linear has both, and a comment names Rosa and Alex. Screenshots dark and
// light, a phone, and a recording of Rosa's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/document-issue.mjs
//   PORT (default 5884), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR, COWORK_CONFIGURATION; build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { startLinearStandIn, CLIENT_ID, CLIENT_SECRET } from '../live/linear-standin.mjs'
import { mkdirSync, renameSync, readdirSync } from 'node:fs'

const cw = scratch('document-issue', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const linear = await startLinearStandIn()
const browser = await launch()
const R = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const A = await person(browser)
const r = R.page, a = A.page
const canvas = '[data-testid=canvas]'
const rich = `${canvas} [data-testid=document-rich]`
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined }); return { status: res.status, body: await res.json().catch(() => null) } }, [method, path, body])
const pause = (p, ms) => p.waitForTimeout(ms)
/** Types at the end of the paragraph that has `words`, as a person does (the end of the paragraph, not of the wrapped line the click landed on). */
async function typeAfter(p, words, text) {
  const para = p.locator(`${rich} p:has-text("${words}")`)
  await para.click()
  await para.evaluate(el => { const last = el.lastChild; getSelection().collapse(last, last.nodeType === Node.TEXT_NODE ? last.length : last.childNodes.length) })
  await p.waitForTimeout(50)
  await p.keyboard.type(text, { delay: 20 })
}

let passed = false
try {
  await cw.startServer({ COWORK_CONNECTIONPACKAGES__LINEAR__ORIGIN: linear.url })
  await a.goto(BASE); await setUp(a, 'alex', 'Alex')
  const invite = (await api(a, 'POST', '/invites', {})).body.code
  await r.goto(`${BASE}/invite/${invite}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')
  await api(a, 'PUT', '/connections/kinds/linear', { settings: { clientId: CLIENT_ID }, secret: CLIENT_SECRET })
  await a.goto(`${BASE}/api/connections/linear/authorize`); await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]:has-text("Linear is connected")'); await a.keyboard.press('Escape')
  const rosaId = cw.sql("select id from members where handle='rosa'")[0][0]
  const project = (await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart and payment', memberIds: [rosaId], channels: [{ name: 'checkout-app', kind: 'text' }] })).body.id
  const connection = cw.sql("select id from connections where kind='linear'")[0][0]
  await api(a, 'POST', `/projects/${project}/tools`, { connectionId: connection, resource: 'team-checkout' })
  const writes = await api(a, 'PUT', `/projects/${project}/tools/${connection}/team-checkout/writes`, { writes: true })
  expect(writes.status < 300, 'Alex connected the company\'s Linear (the stand-in) and gave Checkout app the Checkout team, agents may write; Rosa joined')

  // --- a thread; Rosa opens LUM-142 ---
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const root = (await api(a, 'POST', `/channels/${channel}/posts`, { body: 'LUM-142 needs sharper acceptance criteria', clientId: 'e2e-root' })).body.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: 'I\'ll open it here so we can write them together.', threadId: root, clientId: 'e2e-reply' })
  for (const p of [r, a]) { await p.goto(`${BASE}/c/${channel}/threads/${root}`); await p.waitForSelector('[data-testid=thread-view]') }
  await r.click('[data-testid=thread-view] [data-testid=thread-more]'); await r.click('[data-testid=open-a-document]')
  await r.click('[data-testid=open-document-outside][data-service=linear][data-kind=issue]')
  await r.fill('[data-testid=open-document-outside-id]', 'LUM-142')
  await shot(r, 'issue-open-dark')
  await r.click('[data-testid=open-document-open]')
  await r.waitForSelector(`${rich} p:has-text("A refund of three lines rounds once")`)
  const fields = clean(await r.textContent(`${canvas} [data-testid=document-source-fields]`))
  expect(clean(await r.textContent(`${canvas} [data-testid=canvas-byline]`)) === 'Linear · LUM-142' && fields.includes('Priority High') && fields.includes('Assignee Rosa'),
    `Rosa opens LUM-142: its description to write in, "Linear · LUM-142", its fields the tool's (${fields.slice(0, 60)}…)`)
  const doc = cw.sql(`select id from canvases where kind='document'`)[0][0]
  await a.click(`[data-testid=thread-view] [data-testid=canvas-card][data-canvas="${doc}"] [data-testid=canvas-card-open]`).catch(() => {})
  await a.waitForSelector(`${rich} p:has-text("A refund of three lines")`)

  // --- both write in it ---
  await typeAfter(r, 'A refund of three lines', ' Each line rounds on its own.')
  await a.waitForSelector(`${rich} p:has-text("Each line rounds on its own.")`)
  await a.click(`${rich} p:has-text("A refund of three lines")`); await a.keyboard.press('Control+End'); await a.keyboard.press('Enter'); await a.keyboard.type('Receipts show each card\'s share.', { delay: 20 })
  await r.waitForSelector(`${rich} p:has-text("Receipts show each card")`)
  ok('Rosa and Alex write in it at once')

  // --- edited in Linear meanwhile ---
  linear.editInLinear('LUM-142', 'Refunds per line. ' + linear.issues['LUM-142'].description)
  await api(r, 'POST', `/canvases/${doc}/source/check`)
  for (const p of [r, a]) await p.waitForSelector(`${canvas} [data-testid=document-source-changed]:has-text("Changed in Linear")`)
  expect(await r.isDisabled(`${canvas} [data-testid=document-source-commit]`), 'someone edits LUM-142 in Linear: both see "Changed in Linear", and Save to Linear waits')
  await r.click(`${canvas} [data-testid=document-source-show]`); await pause(r, 500)
  await shot(r, 'issue-changed-dark')
  await r.click(`${canvas} [data-testid=document-source-bring-in]`)
  await r.waitForSelector(`${canvas} [data-testid=document-source-changed]`, { state: 'detached' })
  await a.waitForSelector(`${rich} p:has-text("Refunds per line.")`)
  ok('Rosa brings it in: the change in Linear and both their edits are there')

  // --- Save to Linear ---
  await r.click(`${canvas} [data-testid=document-source-commit]`)
  await r.waitForSelector('[data-testid=toast]:has-text("Saved LUM-142 to Linear")')
  const saved = linear.issues['LUM-142'].description, comment = linear.comments['LUM-142']?.at(-1)?.body ?? ''
  expect(saved.includes('Refunds per line.') && saved.includes('Each line rounds on its own.') && saved.includes('Receipts show each card') && /Edited in CoWork by (Rosa and Alex|Alex and Rosa)\./.test(comment),
    `Rosa saves it to Linear: LUM-142's description has all three, and a comment says "${comment}"`)
  await pause(r, 600); await shot(r, 'issue-saved-dark')

  // --- light, and a phone ---
  await a.evaluate(t => localStorage.setItem('weave:theme', t), 'light'); await a.goto(`${BASE}/c/${channel}/threads/${root}?canvas=${doc}`)
  await a.waitForSelector(`${rich} p:has-text("Refunds per line.")`); await pause(a, 500); await shot(a, 'issue-light')
  await a.setViewportSize({ width: 390, height: 844 }); await a.reload(); await a.waitForSelector(`${rich} p:has-text("Refunds per line.")`); await pause(a, 500); await shot(a, 'issue-phone-light')
  ok('the same in light, and on a phone')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [a, 'alex']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await R.ctx.close(); await A.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'document-issue.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/document-issue.webm`) }
  await browser.close(); await linear.close(); await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
