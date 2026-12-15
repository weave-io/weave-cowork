// Live check: an agent in a document with a REAL harness (writing together, slice 1). A scratch server, a real runner and OpenCode 2.4.1 (with
// the person's own Copilot sign-in when it's there, tests/live/lib.mjs), and a model that has to find and use CoWork's document tools on its own:
// Rosa opens the split payments spec beside her thread with researcher → asks it to suggest an edge case: it reads the document
// (cowork_doc_read) and suggests one (cowork_doc_suggest), which Rosa sees marked with its name and accepts → she lets it write directly, and
// asks it to add a line to Rollout: it changes the document (cowork_doc_edit), at once, as its own, its caret in the document.
// What the model writes varies, so the check looks at the events and the document, and prints what it wrote for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5884 node tests/live/documents-agent.mjs
//   (build web/, the server and the runner first; SHOTS_DIR for the screenshots, default ~/.cache/cowork-tmp/documents-agent-shots/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync } from 'node:fs'
import { launch, person, expect, ok, setUp, MODEL, newAgent } from './lib.mjs'
import { scratch, toFullView } from '../e2e/scratch.mjs'

const cw = scratch('documents-agent', 5884)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/documents-agent-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

// OpenCode's own config and sign-in in the runner's scratch XDG folders: no shell, no edits of files, no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'deny', bash: 'deny', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }

const SPEC = `# Split payments

## Who pays what

On the payment step, "Split between two cards" opens a second card form under the first. The buyer types the amount for the first card; the second takes the rest.

## Edge cases

- One card expires between the check and the charge.
- The second card is declined after the first was charged: we release the first and say so.

## Rollout

Behind the split-payments flag, for Lumen Labs staff first, then everyone.
`

const browser = await launch()
const R = await person(browser)
const r = R.page
const threadView = '[data-testid=thread-view]'
const canvas = '[data-testid=canvas]'
const rich = `${canvas} [data-testid=document-rich]`
const toolCalls = (tool) => cw.sql(`select json_extract(data,'$.refused') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='${tool}' order by position`)
const turnsEnded = () => cw.sql("select count(*) from events where type='TurnEnded'")[0][0]
const until = async (what, probe, ms = 240000) => { const end = Date.now() + ms; for (;;) { const v = probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }
const lastAnswer = async () => clean(await r.locator(`${threadView} [data-post]`).last().textContent())
const ask = async (text) => { await r.fill(`${threadView} [data-testid=composer]`, text); await r.keyboard.press('Enter') }

let passed = false
try {
  await cw.startServer()
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa')
  await r.click('[data-testid=create-channel]'); await r.fill('[name=name]', 'checkout-app'); await r.fill('[name=topic]', 'Cart, payment and order confirmation'); await r.click('button:has-text("Create channel")')
  await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await newAgent(r, {
    kind: 'personal', handle: 'researcher', about: 'Researches and writes specs', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['checkout-app'],
    instructions: 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask for something in a document beside the thread.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { host: 'build-01' }) },
  })
  await r.waitForSelector('[data-agent=researcher]:has-text("online")')
  ok(`researcher runs on a real runner with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}`)

  // --- Rosa's thread with researcher, and the spec beside it ---
  await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', '@researcher I\'m opening our split payments spec beside this thread. Just say "Ready." for now.')
  await r.keyboard.press('Enter')
  await toFullView(r)
  const [, , thread] = /\/c\/(\d+)\/threads\/(\d+)/.exec(new URL(r.url()).pathname)
  await until('researcher\'s first turn to end', () => turnsEnded() >= 1)
  const doc = await r.evaluate(async ([t, text]) => (await (await fetch(`/api/threads/${t}/documents`, { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ title: 'Split payments spec', input: { format: 'markdown', source: { kind: 'cowork' }, text } }) })).json()).canvasId, [thread, SPEC])
  await r.waitForSelector(`${rich} h1:has-text("Split payments")`)
  ok(`Rosa opens the spec beside the thread (document ${doc})`)

  // --- researcher suggests an edge case ---
  await ask(`@researcher The spec is document ${doc} beside this thread. Read it, then suggest one more edge case at the end of the "Edge cases" list, as a suggestion I can accept.`)
  await until('researcher\'s second turn to end', () => turnsEnded() >= 2)
  console.log('  researcher said:', await lastAnswer())
  const reads = toolCalls('cowork_doc_read'), suggests = [...toolCalls('cowork_doc_suggest'), ...toolCalls('cowork_doc_edit')]
  expect(reads.length >= 1 && suggests.some(([refused]) => !refused), `the model found the tools: cowork_doc_read ×${reads.length}, then a suggestion (${suggests.length} call(s), ${suggests.filter(([x]) => !x).length} taken)`)
  const made = cw.sql("select json_extract(data,'$.find'), json_extract(data,'$.replace') from events where type='SuggestionMade' order by position")
  expect(made.length >= 1, `SuggestionMade: "${clean(made[0][0]).slice(0, 80)}" becomes "${clean(made[0][1]).slice(0, 120)}"`)
  await r.waitForSelector(`${canvas} [data-testid=document-suggestion]`)
  await r.waitForSelector(`${canvas} [data-testid=canvas-face]`)
  ok('Rosa sees it marked with researcher\'s name, and researcher\'s face in the document')
  await r.screenshot({ path: `${SHOTS}live-agent-suggests-dark.png` })
  await r.click(`${canvas} [data-testid=document-suggestion] [data-testid=document-suggestion-accept]`)
  await r.waitForSelector(`${canvas} [data-testid=document-suggestion]`, { state: 'detached' })
  const items = await r.locator(`${rich} ul li`).count()
  expect(items >= 3, `Rosa accepts it: the edge cases list has ${items} items now`)

  // --- Rosa lets it write directly; it adds a line to Rollout ---
  const researcher = cw.sql("select id from members where handle='researcher'")[0][0]
  await r.evaluate(async ([d, a]) => fetch(`/api/canvases/${d}/writers/${a}`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: '{"allowed":true}' }), [doc, researcher])
  await ask(`@researcher I've let you write directly in document ${doc}. Add one sentence at the end of the Rollout section saying support gets a runbook a week before.`)
  await until('researcher\'s third turn to end', () => turnsEnded() >= 3)
  console.log('  researcher said:', await lastAnswer())
  const edits = toolCalls('cowork_doc_edit')
  expect(edits.some(([refused]) => !refused), `cowork_doc_edit ×${edits.length}`)
  await r.waitForSelector(`${rich} p:has-text("runbook")`)
  const rollout = clean(await r.textContent(`${rich} p:has-text("runbook")`))
  expect(/runbook/i.test(rollout), `the change lands at once in Rosa's document: "${rollout}"`)
  await r.screenshot({ path: `${SHOTS}live-agent-writes-dark.png` })
  passed = true
} catch (e) {
  console.log(e.message)
  await r.screenshot({ path: `${SHOTS}failed-rosa.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 30) + '\nrunner:\n' + cw.tail(cw.runner, 30))
} finally {
  await R.ctx.close(); await browser.close()
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
