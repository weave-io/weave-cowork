// A document in an archived thread, end to end: an archived thread is read only, and so are its documents. Three people signed in through Dex.
// The demo: in #checkout-app, Sam answers Rosa's post, Rosa opens a document "Split payments spec" in the thread and they both open its card and
// write in it → Sam archives the thread → for both, the document is still there to read, as it ended, and says "Read only: this thread is archived.", with no
// toolbar, no "Name a version", no "Ask … to change this…" → what Sam types in it changes nothing, for anyone, after a reload too → the server refuses a suggestion
// and a named version. Screenshots dark and light.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/document-archived.mjs
//   PORT (default 5883), SHOTS_DIR (default docs/screens/writing-together/), COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO, until } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('document-archived', 5883)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const rich = `${canvas} [data-testid=document-rich]`
const editor = rich
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
const textOf = (p) => p.locator(editor).innerText()
/** Puts the caret at the end of the paragraph that has `words`, and types `text` there, as a person does. */
async function typeAfter(p, words, text) {
  const para = p.locator(`${rich} p:has-text("${words}")`)
  await para.click()
  await para.evaluate(el => { const last = el.lastChild; getSelection().collapse(last, last.nodeType === Node.TEXT_NODE ? last.length : last.childNodes.length) })
  await p.keyboard.type(text, { delay: 20 })
}

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up Lumen Labs and #checkout-app; Rosa and Sam join; Rosa posts "Split payments" and Sam's reply starts its thread ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  await a.click('[data-testid=create-channel]'); await a.fill('[name=name]', 'checkout-app'); await a.fill('[name=topic]', 'Cart, payment and order confirmation'); await a.click('button:has-text("Create channel")')
  await a.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const invite = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
    await p.goto(`${BASE}/invite/${invite}`)
    await ssoJoin(p, handle, name)
    await p.waitForSelector('[data-channel=checkout-app]')
  }
  const channel = cw.sql(`select id from channels where name='checkout-app'`)[0][0]
  const thread = (await api(r, 'POST', `/channels/${channel}/posts`, { body: 'Split payments: two cards for one order' })).json.id
  await api(s, 'POST', `/channels/${channel}/posts`, { body: 'Let\'s write the spec together.', threadId: thread })

  // --- Rosa opens a document in the thread; both open its card and write in it ---
  const opened = await api(r, 'POST', `/threads/${thread}/documents`, { title: 'Split payments spec', input: { format: 'markdown', source: { kind: 'cowork' },
    text: '# Split payments spec\n\n## Who pays what\n\nThe buyer types the amount for the first card.\n\n## Rounding\n\nThe cent goes on the first card.\n' } })
  expect(opened.status === 200, `Rosa opens "Split payments spec" in her thread (${opened.status})`)
  const doc = opened.json.canvasId
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}`); await p.waitForSelector(threadView)
    await p.click(`${threadView} [data-testid=canvas-card][data-canvas="${doc}"] [data-testid=canvas-card-open]`)
    await p.waitForSelector(editor)
  }
  await typeAfter(r, 'The buyer types the amount', ' The second card takes the rest.')
  await typeAfter(s, 'The cent goes on the first card.', ' Support sees both charges.')
  for (const p of [r, s]) await until('both people\'s words in both browsers', async () => { const t = await textOf(p); return t.includes('takes the rest.') && t.includes('both charges.') })
  await until('their words to be saved', async () => (await r.$(`${canvas} [data-testid=document-saved]`)) && (await s.$(`${canvas} [data-testid=document-saved]`)))
  ok('Rosa and Sam write in the document together')

  // --- Sam archives the thread (he started it, with his reply): its document is read only ---
  const archived = await api(s, 'POST', `/threads/${thread}/archive`)
  expect(archived.status === 200, `Sam, who started the thread, archives it (${archived.status})`)
  for (const p of [r, s]) {
    await p.reload(); await p.waitForSelector(editor)
    await p.waitForSelector(`${canvas} [data-testid=document-read-only]:has-text("Read only: this thread is archived.")`)
  }
  const ended = await textOf(s)
  expect(ended.includes('takes the rest.') && ended.includes('both charges.'), 'the document is still there to read, as it ended')
  expect(await s.getAttribute(editor, 'contenteditable') === 'false', 'its editor doesn\'t take typing')
  expect(await s.$(`${canvas} [data-testid=document-toolbar]`) === null && await s.$(`${canvas} [data-testid=document-name-version]`) === null, 'no toolbar and no "Name a version"')
  expect(await s.$('[data-testid=canvas-ask]') === null && await s.$('[data-testid=canvas-open-document]') === null, 'nobody asks an agent to change it, and nothing new opens beside the thread')
  await s.locator(`${rich} p:has-text("both charges.")`).click(); await s.keyboard.type(' too late', { delay: 20 })
  await s.reload(); await s.waitForSelector(editor)
  expect(await textOf(s) === ended && await textOf(r) === ended, 'what Sam types changes nothing, for anyone, after a reload too')

  // --- and the server refuses a suggestion and a named version (an edit sent to the hub: EditDocumentTests) ---
  expect((await api(s, 'POST', `/canvases/${doc}/suggestions`, { find: 'The cent goes on the first card.', replace: 'The cent goes on the larger share.' })).status === 409, 'a suggestion is refused (409)')
  expect((await api(r, 'POST', `/canvases/${doc}/versions`, { name: 'Ready for review' })).status === 409, 'a named version is refused (409)')
  const view = (await api(s, 'GET', `/canvases/${doc}`)).json
  expect(view.can.write === false && view.archived === true, 'the canvas says it can\'t be written, because its thread is archived')

  await shot(s, 'document-archived-dark')
  for (const p of [r]) { await p.evaluate(() => localStorage.setItem('weave:theme', 'light')); await p.reload(); await p.waitForSelector(editor) }
  await r.waitForSelector(`${canvas} [data-testid=document-read-only]`)
  await shot(r, 'document-archived-light')
  passed = true
} catch (e) {
  console.error(e)
  for (const [p, name] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${name}.png` }).catch(() => {})
  console.error(cw.tail(cw.server, 40))
} finally {
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
