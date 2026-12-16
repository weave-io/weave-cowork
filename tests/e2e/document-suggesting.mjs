// Tables and a person's suggestions in a document, end to end (writing together, slice 1's gaps): two people signed in through Dex.
// The demo: Rosa sets up Lumen Labs and #checkout-app, Sam joins; they start a thread and Rosa opens "Refunds this week" beside it, a document
// with a pipe table → both see the table as a table; Rosa types in a cell, adds a row and fills it with Tab, and Sam sees each change → Sam turns
// on Suggesting and changes two paragraphs in a row: his draft changes nothing for Rosa until he sends it; then Rosa sees "Sam suggests", the
// words it changes underlined in both paragraphs, and Sam sees his own with Withdraw → Rosa accepts it, and the text changes for both. The
// table's Markdown, written back, is a pipe table again. Screenshots dark and light, and a recording of Rosa's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/document-suggesting.mjs
//   PORT (default 5883), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR (set: Rosa's view is recorded there as document-suggesting.webm),
//   COWORK_CONFIGURATION (default Debug); build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { mkdirSync, renameSync, readdirSync } from 'node:fs'

const cw = scratch('document-suggesting', 5883)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const REFUNDS = `# Refunds this week

Lumen Labs checkout-app, invented figures.

| Order | Customer | Amount |
| :--- | :--- | ---: |
| LL-1042 | Rosa Delgado | €48.00 |
| LL-1043 | Sam Okafor | €12.50 |

The cent goes on the first card.

Refunds go back newest card first.
`

const browser = await launch()
const R = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const S = await person(browser)
const r = R.page, s = S.page
for (const p of [r, s]) p.on('console', m => { if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) console.log('CONSOLE', m.text().slice(0, 300)) })
const canvas = '[data-testid=canvas]'
const rich = `${canvas} [data-testid=document-rich]`
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const pause = (p, ms) => p.waitForTimeout(ms)       // only to let a recording show a move; nothing waits on it
/** Selects `words` in the paragraph or cell that has them (as a person drags over them) and types `text` over them. */
async function replaceWords(p, words, text) {
  await p.evaluate(w => {
    const root = document.querySelector('[data-testid=canvas] [data-testid=document-rich]')
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT)
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      const at = n.textContent.indexOf(w)
      if (at < 0) continue
      root.focus()
      const range = document.createRange(); range.setStart(n, at); range.setEnd(n, at + w.length)
      const sel = getSelection(); sel.removeAllRanges(); sel.addRange(range)
      return
    }
    throw new Error(`no "${w}" in the document`)
  }, words)
  await p.waitForTimeout(80)
  await p.keyboard.type(text, { delay: 25 })
}

let passed = false
try {
  await cw.startServer()
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  await r.click('[data-testid=create-channel]'); await r.fill('[name=name]', 'checkout-app'); await r.fill('[name=topic]', 'Cart, payment and order confirmation'); await r.click('button:has-text("Create channel")')
  await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  const invite = await r.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await s.goto(`${BASE}/invite/${invite}`)
  await ssoJoin(s, 'sam', 'Sam')
  await s.waitForSelector('[data-channel=checkout-app]')
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const thread = await r.evaluate(async ch => {
    const post = (body, threadId) => fetch(`/api/channels/${ch}/posts`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ body, threadId }) }).then(x => x.json())
    const root = await post('Refunds this week: let\'s write them up for finance')
    await post('I\'ll check the figures', root.id)
    return root.id
  }, channel)
  const doc = await r.evaluate(async ([t, text]) => (await (await fetch(`/api/threads/${t}/documents`, { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ title: 'Refunds this week', input: { format: 'markdown', source: { kind: 'cowork' }, text } }) })).json()).canvasId, [thread, REFUNDS])
  for (const p of [r, s]) {
    await p.goto(`${BASE}/c/${channel}/threads/${thread}?canvas=${doc}`)
    await p.waitForSelector(`${rich} table td:has-text("LL-1043")`)
  }
  const headers = await r.$$eval(`${rich} table tr:first-child > *`, cells => cells.map(c => c.tagName.toLowerCase() + ':' + c.textContent))
  expect(headers.join(', ') === 'th:Order, th:Customer, th:Amount', `the document's pipe table is a table for both: ${headers.join(', ')}`)

  // --- Rosa edits the table; Sam sees it ---
  await replaceWords(r, '€12.50', '€12.60')
  await s.waitForSelector(`${rich} table td:has-text("€12.60")`)
  ok('Rosa changes a cell: Sam sees it at once')
  await r.click(`${canvas} [data-testid=document-table-row]`)
  await r.keyboard.type('LL-1047', { delay: 25 }); await r.keyboard.press('Tab')
  await r.keyboard.type('Lumen Labs', { delay: 25 }); await r.keyboard.press('Tab')
  await r.keyboard.type('€230.00', { delay: 25 })
  await s.waitForSelector(`${rich} table tr:has-text("LL-1047"):has-text("€230.00")`)
  expect(await s.locator(`${rich} table tr`).count() === 4, 'Rosa adds a row and fills it with Tab between cells: Sam sees the new row')
  await pause(r, 800)
  await shot(r, 'document-table-dark')

  // --- Sam suggests a change across two paragraphs ---
  await s.click(`${canvas} [data-testid=document-suggesting]`)
  await s.waitForSelector(`${canvas} [data-testid=document-draft]`)
  await replaceWords(s, 'the first card', 'the card with the larger share')
  await replaceWords(s, 'newest card first', 'oldest card first')
  await s.waitForSelector(`${canvas} [data-testid=document-draft-send]:not([disabled])`)
  expect(await r.locator(`${rich} p:has-text("The cent goes on the first card.")`).count() === 1, 'Sam turns on Suggesting and changes two paragraphs: Rosa\'s document doesn\'t change')
  await shot(s, 'document-suggesting-draft-dark')
  await s.click(`${canvas} [data-testid=document-draft-send]`)
  await s.waitForSelector(`${canvas} [data-testid=document-draft]`, { state: 'detached' })
  await r.waitForSelector(`${canvas} [data-testid=document-suggestion]`)
  await r.waitForSelector(`${rich} p:has-text("The cent goes") .doc-suggested`)
  await r.waitForSelector(`${rich} p:has-text("Refunds go back") .doc-suggested`)
  expect(/Sam\s*suggests/.test(clean(await r.textContent(`${canvas} [data-testid=document-suggestion]`))),
    'Sam sends it: Rosa sees "Sam suggests", its words underlined in both paragraphs')
  await s.waitForSelector(`${canvas} [data-testid=document-suggestion] [data-testid=document-suggestion-withdraw]`)
  expect(await s.locator(`${canvas} [data-testid=document-suggestion-accept]`).count() === 0, 'Sam sees his own as "You suggest", with Withdraw and no Accept')
  await pause(r, 800)
  await shot(r, 'document-suggestion-across-dark')

  // --- Rosa accepts ---
  await r.click(`${canvas} [data-testid=document-suggestion-accept]`)
  for (const p of [r, s]) {
    await p.waitForSelector(`${rich} p:has-text("The cent goes on the card with the larger share.")`)
    await p.waitForSelector(`${rich} p:has-text("Refunds go back oldest card first.")`)
  }
  ok('Rosa accepts it: both paragraphs change, for both of them')
  const markdown = await r.evaluate(async d => (await (await fetch(`/api/canvases/${d}/versions`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{"name":"For finance"}' })).json()), doc)
  const named = cw.sql(`select json_extract(data,'$.text') from events where type='DocumentVersionNamed'`)[0][0]
  expect(named.includes('| LL-1047 | Lumen Labs | €230.00 |') && named.includes('| :--- | :--- | ---: |'), `its Markdown keeps the table a pipe table, the new row and the alignment in it (version ${markdown.number})`)

  // --- light ---
  await r.evaluate(t => localStorage.setItem('weave:theme', t), 'light'); await r.reload()
  await r.waitForSelector(`${rich} table`)
  await pause(r, 500)
  await shot(r, 'document-table-light')
  ok('the same in light')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [s, 'sam']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await R.ctx.close(); await S.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'document-suggesting.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/document-suggesting.webm`) }
  await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
