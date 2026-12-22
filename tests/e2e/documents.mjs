// Documents written together, end to end (writing together, slice 1): three people signed in through Dex, a real runner and the scripted
// harness (scripted_canvas_agent.py, no model).
// The demo: Alex sets up Lumen Labs and researcher; Rosa and Sam join → researcher shows the split payments spec (a markdown artifact) in
// Alex's thread → Rosa opens it as a document ("Open a document", from this thread): it opens by itself for Alex, who started the thread, and
// Sam opens its card → Rosa types in "Who pays what" and Sam in "Rounding": each sees the other's words at once, and Alex sees both carets with
// their names → "Show who wrote what" tints their words in their colours → Alex follows Rosa to her caret → Rosa saves it as the artifact's
// version 2, "Ready for review": the artifact's card says v2, and the document's picker lists it, read-only → researcher suggests two changes
// (cowork_doc_suggest): Rosa accepts one and rejects the other, then lets it write directly, and its next change (cowork_doc_edit) lands at
// once, with its caret, which Alex follows → Sam opens a code document, split.ts, and Rosa writes in it with him → the server is killed before
// it records her last words, and her browser sends them again once it's back → with nobody in them, after a restart, both documents open from
// what's stored (a snapshot and its tail) → Alex's reply under the spec quotes it as it is now, no version → a phone → split.ts grows past what one
// edit or one hub message may be, in edits that each may, and comes through another crash with nothing refused → a paste too big for one edit (and
// for one hub message) is refused in the browser and taken back, the document says why, what's typed after it reaches everyone, and no hub
// connection drops. Screenshots dark and light, and a recording of Alex's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/documents.mjs
//   PORT (default 5886), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR (set: Alex's view is recorded there as documents.webm),
//   COWORK_CONFIGURATION (default Debug); build web/ and the server and runner first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, toFullView, until } from './scratch.mjs'
import { mkdirSync, renameSync, readdirSync } from 'node:fs'

const cw = scratch('documents', 5886)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const A = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page

const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const rich = `${canvas} [data-testid=document-rich]`
const code = `${canvas} [data-testid=document-code]`
const answered = (p, words) => p.waitForSelector(`${threadView} [data-post]:has-text("${words}")`, { timeout: 60000 })
const published = (thread) => cw.sql(`select data from events where type='ArtifactPublished' and stream_id='thread-${thread}' order by position`).map(([d]) => JSON.parse(d))
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const idOf = (handle) => cw.sql(`select id from members where handle='${handle}'`)[0][0]
const pause = (p, ms) => p.waitForTimeout(ms)       // only to let a recording show a move; nothing waits on it
/** Puts the caret at the end of the paragraph that has `words`, and types `text` there, as a person does. */
async function typeAfter(p, words, text) {
  const para = p.locator(`${rich} p:has-text("${words}")`)
  await para.click()
  // the end of the paragraph, not of the line the click landed on (End goes to the end of a wrapped line)
  await para.evaluate(el => { const last = el.lastChild; getSelection().collapse(last, last.nodeType === Node.TEXT_NODE ? last.length : last.childNodes.length) })
  await p.waitForTimeout(50)
  await p.keyboard.type(text, { delay: 25 })
}
/** Pastes `text` where the caret is, as Ctrl+V does: a paste event with the text on its clipboard, which the editor takes in one change.
 *  (keyboard.insertText goes through the page's DOM instead, which for hundreds of KB keeps a browser busy for minutes.) */
const paste = (p, text) => p.locator(':focus').evaluate((el, t) => {
  const clipboardData = new DataTransfer(); clipboardData.setData('text/plain', t)
  el.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }))
}, text)
/** A browser's app hub connecting again once the server is back: its new WebSocket's first answer (the hub's handshake). Wait on it, not on
 *  "Saved": a document still says "Saved" while the server is away, as long as nothing of this browser's is waiting for it. */
const hubBack = (p) => p.waitForEvent('websocket', { predicate: ws => ws.url().includes('/hubs/app'), timeout: 60000 })
  .then(ws => ws.waitForEvent('framereceived', { timeout: 60000 }))
const caretOf = (p, name) => p.waitForSelector(`${canvas} .doc-caret-flag:has-text("${name}"), ${canvas} .cm-ySelectionInfo:text-is("${name}")`)

let passed = false
try {
  await cw.startServer()

  // --- Alex sets up Lumen Labs, #checkout-app and researcher; Rosa and Sam join ---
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
  await newAgent(a, {
    kind: 'personal', handle: 'researcher', about: 'Researches and writes specs', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['checkout-app'],
    instructions: 'You are researcher, on the Lumen Labs checkout app.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  await a.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok('Alex, Rosa and Sam are in #checkout-app; researcher runs on a real runner with the scripted harness')

  // --- the spec, as researcher's artifact; Rosa opens it as a document ---
  await a.click('[data-channel=checkout-app]')
  await a.fill('[data-testid=composer]', '@researcher Draft the split payments spec, and we\'ll finish it together (canvas:show-spec)')
  await a.keyboard.press('Enter')
  await toFullView(a)
  const [, channel, thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(a.url()).pathname)
  await answered(a, 'The spec is beside the thread')
  const spec = published(thread)[0]
  for (const p of [r, s]) { await p.goto(`${BASE}/c/${channel}/threads/${thread}`); await p.waitForSelector(threadView) }
  await r.click(`${threadView} [data-testid=thread-more]`)
  await r.click('[data-testid=open-a-document]')
  await r.click(`[data-testid=open-document-artifact][data-artifact="${spec.artifactId}"]`)
  await shot(r, 'document-open-dark')
  await r.click('[data-testid=open-document-open]')
  await r.waitForSelector(`${rich} h1:has-text("Split payments")`)
  const doc = cw.sql(`select id from canvases where thread_id=${thread} and kind='document'`)[0][0]
  expect(clean(await r.textContent(`${canvas} [data-testid=canvas-byline]`)) === 'from split-payments.md v1',
    `Rosa opens split-payments.md v1 as a document (canvas ${doc}): the spec's text, "from split-payments.md v1"`)
  await a.waitForSelector(`${canvas}[data-canvas="${doc}"] ${'[data-testid=document-rich]'} h1:has-text("Split payments")`)
  ok('it opens by itself for Alex, who started the thread')
  await s.click(`${threadView} [data-testid=canvas-card][data-canvas="${doc}"] [data-testid=canvas-card-open]`)
  await s.waitForSelector(`${rich} h1:has-text("Split payments")`)
  ok('Sam opens its card')

  // --- Rosa and Sam write at once; everyone sees it, and the carets ---
  await typeAfter(r, 'The buyer types the amount', ' Each card shows its share beside its form.')
  await s.waitForSelector(`${rich} p:has-text("Each card shows its share beside its form.")`)
  ok('Rosa types in "Who pays what": Sam sees her words as she types')
  await typeAfter(s, 'one cent has to go somewhere', ' The cent goes on the card with the larger share.')
  await r.waitForSelector(`${rich} p:has-text("The cent goes on the card with the larger share.")`)
  ok('Sam types in "Rounding" at the same time: Rosa sees his')
  await a.waitForSelector(`${rich} p:has-text("Each card shows its share")`)
  await a.waitForSelector(`${rich} p:has-text("The cent goes on the card")`)
  await caretOf(a, 'Rosa'); await caretOf(a, 'Sam')
  ok('Alex sees both changes, and Rosa\'s and Sam\'s carets with their names')
  await pause(a, 800)
  await shot(a, 'document-carets-dark')

  // --- who wrote what ---
  await a.click(`${canvas} [data-testid=canvas-more]`)
  await a.click('[data-testid=document-authors]')
  const [rosa, sam] = [idOf('rosa'), idOf('sam')]
  await a.waitForSelector(`${rich} .doc-author[data-author="${rosa}"]`)
  await a.waitForSelector(`${rich} .doc-author[data-author="${sam}"]`)
  expect(clean(await a.textContent(`${rich} .doc-author[data-author="${rosa}"]`)).includes('Each card shows its share'),
    '"Show who wrote what": Rosa\'s words tinted in her colour, Sam\'s in his')
  await pause(a, 800)
  await shot(a, 'document-who-wrote-what-dark')
  await a.click(`${canvas} [data-testid=canvas-more]`)
  await a.click('[data-testid=document-authors]')

  // --- Alex follows Rosa to her caret ---
  await a.click(`${canvas} [data-testid=canvas-face][data-member="${rosa}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar-text]:has-text("Following Rosa")`)
  await typeAfter(r, 'newest card first', ' A refund never splits a cent.')
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar-text]:has-text("in “Refunds”")`)
  const inView = await a.$eval(`${rich} p:has-text("A refund never splits a cent.")`, el => { const b = el.getBoundingClientRect(), s = el.closest('[data-doc-scroller]').getBoundingClientRect(); return b.top >= s.top && b.bottom <= s.bottom })
  expect(inView, `Alex follows Rosa: "${clean(await a.textContent(`${canvas} [data-testid=canvas-followbar-text]`))}", and her caret in "Refunds" is in his view`)
  await pause(a, 1000)
  await shot(a, 'document-following-dark')
  await a.keyboard.press('Escape')

  // --- Rosa saves it as the artifact's version 2 ---
  await r.click(`${canvas} [data-testid=document-name-version]`)
  await r.fill('[data-testid=document-version-name]', 'Ready for review')
  await r.click('[data-testid=document-version-save]')
  await r.waitForSelector('[data-testid=toast]:has-text("Saved v2 of split-payments.md")')
  await a.waitForSelector(`${threadView} [data-testid=artifact-meta]:has-text("v2")`)
  await r.waitForSelector(`${canvas} [data-testid=canvas-byline]:has-text("split-payments.md · saved as v2")`)
  expect(published(thread).at(-1)?.version === 2, 'Rosa saves it, "Ready for review": the artifact\'s version 2, by Rosa; its card says v2, and the document "split-payments.md · saved as v2"')
  // the picker: now, the named version, and the version everyone's edits before it were grouped into (Canvas history)
  await a.click(`${canvas} [data-testid=canvas-version]`)
  await a.waitForSelector('[data-testid=canvas-version-item][data-mark="named"]')
  const picker = await a.$$eval('[data-testid=canvas-version-item]', els => els.map(e => [e.dataset.mark, e.querySelector('[data-testid=canvas-version-label]').textContent.trim()]))
  expect(picker[0][0] === 'now' && picker.some(([m, l]) => m === 'named' && l === 'v1 · Ready for review') && picker.some(([m]) => m === 'auto'),
    'the picker lists the document now, v1 "Ready for review", and the edits before it as a version named by its time: ' + picker.map(([m, l]) => `${m}: ${l}`).join(', '))
  await pause(a, 400)
  await shot(a, 'document-versions-dark')
  await a.click('[data-testid=canvas-version-item][data-mark="auto"]')
  await a.waitForSelector(`${canvas} [data-testid=document-named]:has-text("You're looking at today")`)
  expect(clean(await a.textContent(`${canvas} [data-testid=document-text]`)).includes('Each card shows its share'),
    `an automatic version opens read-only, by its time and who wrote it: "${clean(await a.textContent(`${canvas} [data-testid=document-named]`))}"`)
  await shot(a, 'document-earlier-version-dark')
  await a.click(`${canvas} [data-testid=canvas-version]`)
  await a.click('[data-testid=canvas-version-item][data-mark="named"]')
  await a.waitForSelector(`${canvas} [data-testid=document-named]:has-text("v1, “Ready for review”")`)
  expect(clean(await a.textContent(`${canvas} [data-testid=document-text]`)).includes('Each card shows its share'), 'the document\'s picker lists v1, "Ready for review": read-only, as it was saved')
  await shot(a, 'document-named-version-dark')
  await a.click(`${canvas} [data-testid=canvas-version]`)
  await a.click('[data-testid=canvas-version-item][data-mark="now"]')

  // --- researcher suggests; Rosa accepts one and rejects the other; then lets it write directly ---
  await r.fill(`${threadView} [data-testid=composer]`, `@researcher add the edge cases from the payment provider's docs, as suggestions (canvas:doc-suggest document ${doc})`)
  await r.keyboard.press('Enter')
  await answered(r, 'I suggested an edge case')
  for (const p of [a, r]) await p.waitForSelector(`${canvas} [data-testid=document-suggestion][data-number="2"]`)
  await a.waitForSelector(`${rich} .doc-suggested[data-suggestion="2"]`)
  const researcherId = idOf('researcher')
  expect(clean(await a.textContent(`${canvas} [data-testid=document-suggestion][data-number="1"] [data-testid=document-suggestion-change]`)).includes('A card\'s currency isn\'t the order\'s'),
    'researcher reads the spec and suggests two changes: both listed for everyone, the one in Rounding underlined in its colour where it is')
  await a.waitForSelector(`${canvas} [data-testid=canvas-face][data-member="${researcherId}"]`)
  ok('researcher shows in the document\'s faces while it suggests')
  await pause(a, 600)
  await shot(a, 'document-suggestions-dark')
  await r.click(`${canvas} [data-testid=document-suggestion][data-number="1"] [data-testid=document-suggestion-accept]`)
  await a.waitForSelector(`${rich} li:has-text("A card's currency isn't the order's")`)
  await r.click(`${canvas} [data-testid=document-let-write][data-agent="${researcherId}"]`)
  await r.waitForSelector('[data-testid=toast]:has-text("researcher writes directly in this document now")')
  await r.click(`${canvas} [data-testid=document-suggestion][data-number="2"] [data-testid=document-suggestion-reject]`)
  await a.waitForSelector(`${canvas} [data-testid=document-suggestion]`, { state: 'detached' })
  expect(await a.locator(`${rich} p:has-text("it goes on the first card")`).count() === 1,
    'Rosa accepts the edge case (everyone sees it in the list), lets researcher write directly, and rejects the change to Rounding (the text stays)')
  await r.fill(`${threadView} [data-testid=composer]`, `@researcher now add the support runbook to Rollout (canvas:doc-edit document ${doc})`)
  await r.keyboard.press('Enter')
  await a.waitForSelector(`${rich} p:has-text("Support gets the runbook a week before.")`)
  await caretOf(a, 'researcher')
  expect(await a.locator(`${canvas} [data-testid=document-suggestion]`).count() === 0,
    'Rosa lets researcher write directly: its next change lands at once, as its own, with its caret named in the document')
  await a.click(`${canvas} [data-testid=canvas-face][data-member="${researcherId}"]`)
  await a.waitForSelector(`${canvas} [data-testid=canvas-followbar-text]:has-text("Following researcher · writing in “Rollout”")`)
  ok('Alex follows researcher to where it wrote: "Following researcher · writing in “Rollout”"')
  await pause(a, 1000)
  await shot(a, 'document-agent-writes-dark')
  await a.keyboard.press('Escape')

  // --- a Word file, read only (decision 7) ---
  await a.fill(`${threadView} [data-testid=composer]`, '@researcher And the refund policy, the Word file (canvas:show-word)'); await a.keyboard.press('Enter')
  await answered(a, 'The refund policy is beside the thread')
  const word = published(thread).at(-1)
  await a.waitForSelector(`${canvas}[data-artifact="${word.artifactId}"] [data-testid=artifact-word-doc] h1:has-text("Refund policy")`)
  expect(word.kind === 'word' && await a.locator(`${canvas} [data-testid=artifact-word-doc] strong:has-text("Partial refunds")`).count() === 1,
    'researcher shows refunds.docx: a Word file, drawn read only as a document (its heading, its bold), with "Download it to change it in Word"')
  await pause(a, 500); await shot(a, 'document-word-dark')

  // --- a code document ---
  await s.click(`${canvas} [data-testid=canvas-open-document]`)
  await s.click('[data-testid=open-document-code]')
  await s.fill('[data-testid=open-document-file]', 'split.ts')
  await s.click('[data-testid=open-document-open]')
  await s.waitForSelector(code)
  await s.click(code)
  await s.keyboard.type('export function split(total: number, first: number) {\n  return [first, total - first]\n', { delay: 15 })
  const ts = cw.sql(`select id from canvases where thread_id=${thread} and kind='document' and id<>${doc}`)[0][0]
  await r.click(`${threadView} [data-testid=canvas-card][data-canvas="${ts}"] [data-testid=canvas-card-open]`)
  await r.waitForSelector(`${code}:has-text("export function split")`)
  await r.click(`${code} .cm-line:has-text("return")`)
  await r.keyboard.press('End')
  await r.keyboard.type(' // the cent goes first', { delay: 20 })
  await s.waitForSelector(`${code}:has-text("the cent goes first")`)
  await caretOf(s, 'Rosa')
  ok('Sam opens split.ts as a code document and writes it; Rosa opens its card and writes in it with him, her caret named in his')
  await pause(s, 800)
  await shot(s, 'document-code-dark')

  // --- a crash: the server is killed before it records Rosa's last words, and her browser sends what the server lacks again when it's back ---
  const recorded = (canvasId) => cw.sql(`select count(*) from events where type='DocumentEdited' and stream_id='canvas-${canvasId}'`)[0][0]
  await r.keyboard.type(' // and on refunds', { delay: 20 })
  await s.waitForSelector(`${code}:has-text("and on refunds")`)
  const before = recorded(ts)
  await cw.stopServer('SIGKILL')
  await cw.startServer()
  await until('the words typed before the crash, sent again and recorded', async () => recorded(ts) > before)
  ok('the server is killed before it records Rosa\'s last words; once it\'s back, her browser sends what the server lacks again and it\'s recorded')

  // --- what's stored: everyone leaves the documents, the server restarts, and they open from their snapshot and its tail ---
  await r.goto(`${BASE}/c/${channel}`); await s.goto(`${BASE}/c/${channel}`)
  await cw.stopServer(); await cw.startServer()
  await a.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${ts}`)
  await a.waitForSelector(`${code}:has-text("the cent goes first // and on refunds")`, { timeout: 40000 })
  await a.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${doc}`)
  await a.waitForSelector(`${rich} p:has-text("Each card shows its share beside its form.")`, { timeout: 40000 })
  await a.waitForSelector(`${rich} p:has-text("The cent goes on the card with the larger share.")`)
  const tails = cw.sql(`select canvas_id, count(*) from document_updates group by canvas_id`)
  ok(`after a restart, with nobody in them, both documents open with everything written (their tails now: ${JSON.stringify(tails)})`)

  // --- a reply under the document quotes it as it is now, not its canvas's version ---
  await a.fill(`${canvas} [data-testid=canvas-ask]`, 'Does the cent rule hold for refunds?')
  await a.click(`${canvas} [data-testid=canvas-send]`)
  const quote = await a.waitForSelector(`${threadView} [data-post]:has-text("Does the cent rule hold for refunds?") [data-testid=post-quote]`)
  const quoted = clean(await quote.textContent())
  if (/· v\d/.test(quoted)) throw new Error(`FAILED: the reply quotes a version of the document: "${quoted}"`)
  ok(`a reply under the document quotes it as it is now: "${quoted}"`)
  await pause(a, 400)
  await shot(a, 'document-reply-quote-dark')

  // --- light, and a phone ---
  await s.evaluate(t => localStorage.setItem('weave:theme', t), 'light')
  await s.setViewportSize({ width: 390, height: 844 })
  await s.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${doc}`)
  await s.waitForSelector(`${canvas} [data-testid=document]`, { timeout: 40000 })
  await s.waitForSelector(`${rich} h1:has-text("Split payments")`, { timeout: 40000 })
  await pause(s, 600)
  await shot(s, 'document-phone-light')
  // split.ts opened by itself for Alex, who started the thread: back to the spec, in light
  await a.evaluate(t => localStorage.setItem('weave:theme', t), 'light'); await a.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${doc}`)
  await a.waitForSelector(`${rich} h1:has-text("Split payments")`)
  await pause(a, 600)
  await shot(a, 'document-light')
  ok('the same in light, and on a phone')

  // --- a document bigger than one edit, or one hub message, may be: split.ts grows to ~400 KB in edits of ~100 KB, then the server crashes; after
  // the reconnect each browser sends only what the server hasn't got (all of it would be refused, or close the connection), so nothing is refused ---
  const hubDrops = (p) => { const seen = []; p.on('console', m => { if (/Connection disconnected|maximum message size/i.test(m.text())) seen.push(m.text()) }); return seen }
  const rosasDrops = hubDrops(r), alexsDrops = hubDrops(a)
  const block = '// a line of the settlement log, kept in split.ts for the auditors\n'.repeat(1500)          // ~100 KB: one edit may be 256 KB
  await r.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${ts}`)
  await r.waitForSelector(`${code}:has-text("the cent goes first")`, { timeout: 40000 })
  await a.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${ts}`)
  await a.waitForSelector(`${code}:has-text("the cent goes first")`, { timeout: 40000 })
  for (let i = 0; i < 4; i++) {
    await r.click(code); await r.keyboard.press('Control+End')            // the end of split.ts (its first lines leave the view as it grows)
    const was = recorded(ts)
    await paste(r, block)
    await until(`block ${i + 1} of the settlement log recorded`, async () => recorded(ts) > was)
  }
  const before400 = recorded(ts)
  const back = [r, a].map(hubBack)
  await cw.stopServer('SIGKILL')
  await cw.startServer()
  await Promise.all(back)
  await until('the reconnected browsers saying Saved again', async () => (await r.$(`${canvas} [data-testid=document-saved]`)) && (await a.$(`${canvas} [data-testid=document-saved]`)))
  await r.click(code); await r.keyboard.press('Control+Home'); await r.keyboard.press('End'); await r.keyboard.type(' // after the crash', { delay: 20 })
  await a.waitForSelector(`${code}:has-text("after the crash")`, { timeout: 20000 })
  for (const [p, who] of [[r, 'Rosa'], [a, 'Alex']])
    if (await p.$(`${canvas} [data-testid=document-error]`)) throw new Error(`FAILED: after the reconnect ${who}'s split.ts says "${clean(await p.textContent(`${canvas} [data-testid=document-error]`))}"`)
  await until('the words typed before and after the crash recorded', async () => recorded(ts) > before400)
  ok(`split.ts grew to ~${Math.round(4 * block.length / 1024)} KB in four edits each recorded, came through a crash with nothing refused, and Rosa's next words reached Alex`)

  // --- a paste too big for one edit, and for one hub message: the browser refuses it before sending, takes it back out of the document, and
  // the document says why in the server's words until the person's next change, which Sam sees (Rosa in dark, Alex in light); no hub drops ---
  rosasDrops.length = 0; alexsDrops.length = 0                                                          // the crash's own drops are over
  const log = '// a pasted log line, long enough to fill the buffer up with text\n'.repeat(6300)          // ~400 KB: over 256 KB, and over the hub's 512 KB in base64
  await s.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${ts}`)
  await s.waitForSelector(`${code}:has-text("the cent goes first")`, { timeout: 40000 })
  for (const [p, theme, who] of [[r, 'dark', 'Rosa'], [a, 'light', 'Alex']]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${ts}`)
    await p.waitForSelector(`${code}:has-text("the cent goes first")`, { timeout: 40000 })
    await p.click(`${code} .cm-line:has-text("return")`)
    await p.keyboard.press('End'); await p.keyboard.press('Enter')
    await paste(p, log)
    const error = clean(await (await p.waitForSelector(`${canvas} [data-testid=document-error]`, { timeout: 20000 })).textContent())
    if (!/^One edit is at most 256 KB; that one is \d+ KB\.$/.test(error)) throw new Error(`FAILED: the document says "${error}" under a paste too big for one edit`)
    await p.waitForSelector(`${code}:has-text("a pasted log line")`, { state: 'detached', timeout: 20000 }).catch(() => { throw new Error(`FAILED: the refused paste is still in ${who}'s split.ts`) })
    await pause(p, 400)
    // the view goes back with the caret, as an undo does: the line it's on (where they pasted, near the top) is on screen, with nobody scrolling
    const caretShown = await p.evaluate(() => {
      const box = document.querySelector('[data-testid=canvas] [data-doc-scroller]')?.getBoundingClientRect()
      const line = document.querySelector('[data-testid=canvas] .cm-activeLine')?.getBoundingClientRect()
      return !!box && !!line && line.top >= box.top && line.bottom <= box.bottom
    })
    if (!caretShown) throw new Error(`FAILED: once the paste was taken back, ${who}'s view stays where it ended, not where the caret went back to`)
    const under = await p.evaluate(() => {
      const g = document.querySelector('[data-testid=canvas] .cm-gutters')?.getBoundingClientRect(), c = document.querySelector('[data-testid=canvas] .cm-content')?.getBoundingClientRect()
      return g && c ? Math.round(g.right - c.left) : 0
    })
    if (under > 1) throw new Error(`FAILED: once the paste was taken back, ${who}'s split.ts has its text ${under} px under its line numbers`)
    const still = clean(await p.locator(`${canvas} [data-testid=document-error]`).textContent({ timeout: 2000 }).catch(() => ''))
    if (still !== error) throw new Error(`FAILED: once the paste was taken back, the document says "${still}", not why it was refused`)
    await shot(p, `document-edit-too-big-${theme}`)
    ok(`a paste of ${Math.round(log.length / 1024)} KB in split.ts is refused and taken back out of it, and the document says why under it (${theme}): "${error}"`)
    // what they type next builds on the refused paste's Yjs items: the server has to have them (taken back) for Sam to see it
    const line = `// checked by ${who}`
    await p.click(`${code} .cm-line:has-text("return")`)
    await p.keyboard.press('End'); await p.keyboard.press('Enter')
    await p.keyboard.type(line, { delay: 25 })
    await s.waitForSelector(`${code} .cm-line:has-text("${line}")`, { timeout: 20000 }).catch(() => { throw new Error(`FAILED: Sam never sees "${line}", typed after the refused paste`) })
    await p.waitForSelector(`${canvas} [data-testid=document-error]`, { state: 'detached', timeout: 20000 }).catch(() => { throw new Error('FAILED: the reason stays under the document after the next change was taken') })
    ok(`${who}'s next line after it reaches Sam at once, and the reason goes once it's taken: "${line}"`)
  }
  if (clean(await s.locator(code).textContent()).includes('a pasted log line')) throw new Error('FAILED: Sam sees a refused paste')
  ok('Sam never sees either refused paste')
  if (/maximum message size/i.test(cw.tail(cw.server, 400))) throw new Error('FAILED: the server closed a hub connection over a message too big')
  if (rosasDrops.length || alexsDrops.length) throw new Error(`FAILED: a browser's hub dropped: ${JSON.stringify([...rosasDrops, ...alexsDrops])}`)
  ok('no hub connection was closed over a message too big: the server log and both browsers\' consoles say nothing of it')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await A.ctx.close(); await R.ctx.close(); await S.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'documents.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/documents.webm`) }
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
