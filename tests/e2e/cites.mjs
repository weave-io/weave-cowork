// Cites in an ordinary thread, end to end: an agent writes the posts it used as "[post 221]", and people see each as a chip that opens the post.
// Two people signed in through Dex, a real runner and the scripted harness (scripted_canvas_agent.py, no model).
// The demo: in Rosa's thread in #checkout-app, Sam says what finance calls the October cut-over. researcher, Rosa's personal agent, answers citing
// Sam's reply, a reply in #payments and a post in #leads, which is private and Sam isn't in → Rosa sees three chips naming who wrote each; the first
// lights Sam's reply, the second opens the #payments thread at the reply it names → Sam sees "post N" for the one in #leads: no name, no time,
// nothing to press, and the server answers as for a post that isn't there → researcher resolves the thread, and the outcome's cite is a chip.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/cites.mjs
//   PORT (default 5889), SHOTS_DIR (default docs/screens/cites-in-threads/), COWORK_CONFIGURATION (default Debug); build web/, the server and the runner first.
import { launch, person, expect, ok, setUp, ssoJoin, newAgent } from '../live/lib.mjs'
import { scratch, REPO, until } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

const cw = scratch('cites', 5889)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/cites-in-threads/`).replace(/\/?$/, '/')
const HARNESS = 'scripted-canvas-agent'
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()

const browser = await launch()
const R = await person(browser), S = await person(browser)
const r = R.page, s = S.page
const threadView = '[data-testid=thread-view]'
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, json: await res.json().catch(() => null) }
}, [method, path, body])
const says = async (p, channel, body, threadId = null) => (await api(p, 'POST', `/channels/${channel}/posts`, { body, threadId })).json.id
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png`, animations: 'disabled' })
async function shots(p, name) {
  await p.mouse.move(1, 1)
  for (const t of ['dark', 'light', 'dark']) {
    await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
    if (t === 'light') await shot(p, `${name}-light`); else await shot(p, `${name}-dark`)
  }
}
const phone = async (p, name) => { await p.setViewportSize({ width: 390, height: 844 }); await shots(p, `${name}-phone`); await p.setViewportSize({ width: 1440, height: 860 }) }

let passed = false
try {
  await cw.startServer()

  // --- Rosa sets the server up with #checkout-app, #payments, a private #leads and her agent researcher; Sam joins ---
  await r.goto(BASE)
  await setUp(r, 'rosa', 'Rosa Delgado')
  const channel = async (name, isPrivate = false) => (await api(r, 'POST', '/channels', { name, isPrivate })).json.id
  const checkout = await channel('checkout-app'), payments = await channel('payments'), leads = await channel('leads', true)
  const code = (await api(r, 'POST', '/invites', {})).json.code
  await s.goto(`${BASE}/invite/${code}`)
  await ssoJoin(s, 'sam', 'Sam Okafor')
  await s.waitForSelector('[data-channel=checkout-app]')
  await r.goto(`${BASE}/c/${checkout}`); await r.waitForSelector('[data-channel=leads]')
  await newAgent(r, {
    kind: 'personal', handle: 'researcher', about: 'Finds who said what', harness: HARNESS, folder: `${cw.DIR}/agent`, channels: ['checkout-app'],
    instructions: 'You are researcher, on the Lumen Labs checkout app.',
    connect: async command => { cw.startRunner(command.split(' ').at(-1), { harness: [HARNESS, 'tests/e2e/scripted_canvas_agent.py'], host: 'build-01' }) },
  })
  await r.waitForSelector('[data-agent=researcher]:has-text("online")')

  // --- what researcher will cite: Sam's reply in Rosa's thread, a reply in a #payments thread, and a post in #leads ---
  const thread = await says(r, checkout, 'What does finance call the October cut-over?')
  const sams = await says(s, checkout, 'They call the October cut-over HERON.', thread)
  const date = await says(s, payments, 'Which weekend do we switch the payment provider?')
  const agreed = await says(r, payments, 'The 18th. Payments is fine with it.', date)
  const budget = await says(r, leads, 'The cut-over budget is signed off.')
  for (const p of [r, s]) { await p.goto(`${BASE}/c/${checkout}/threads/${thread}`); await p.waitForSelector(`${threadView} [data-post="${sams}"]`) }

  // --- Rosa asks; researcher's answer cites all three ---
  await r.fill(`${threadView} [data-testid=composer]`, `@researcher who decided what? Look at posts ${sams}, ${agreed}, ${budget} (canvas:cite)`)
  await r.keyboard.press('Enter')
  const answerOf = async (p) => p.locator(`${threadView} [data-post]:has-text("Finance calls the October cut-over HERON") .body`)
  for (const p of [r, s]) await (await answerOf(p)).waitFor({ timeout: 60000 })
  const chip = async (p, id) => (await answerOf(p)).locator(`button[data-cite="${id}"]`)

  for (const id of [sams, agreed, budget]) await (await chip(r, id)).waitFor()
  const rosaReads = clean(await (await answerOf(r)).textContent())
  expect(!/\[post/.test(rosaReads) && /HERON .*Sam Okafor · .*date .*Rosa Delgado · .*signed off .*Rosa Delgado · /.test(rosaReads), `Rosa reads: "${rosaReads}"`)
  await shots(r, 'rosa-sees-who-said-it'); await phone(r, 'rosa-sees-who-said-it')

  // --- Sam isn't in #leads: its cite gives nothing away ---
  await (await chip(s, agreed)).waitFor()
  const unseen = (await answerOf(s)).locator('.cite-unknown[title]')
  await unseen.waitFor()
  expect(clean(await unseen.textContent()) === `post ${budget}` && await (await chip(s, budget)).count() === 0, `Sam, who isn't in #leads, sees only "${clean(await unseen.textContent())}", with nothing to press`)
  const told = await api(s, 'GET', `/posts/${budget}`), missing = await api(s, 'GET', '/posts/999999')
  expect(told.status === 404 && JSON.stringify(told) === JSON.stringify(missing), `and the server answers as for a post that isn't there: ${told.status} ${JSON.stringify(told.json)}`)
  await shots(s, 'sam-cannot-see-leads')

  // --- a chip opens its post: beside the answer, it's lit; in another channel, that thread opens at it ---
  await (await chip(r, sams)).click()
  await r.waitForSelector(`${threadView} [data-post="${sams}"][data-focused]`)
  ok("Rosa presses the first chip: Sam's reply above is lit")
  await shots(r, 'a-chip-lights-the-post')
  await (await chip(r, agreed)).click()
  await r.waitForURL(u => u.pathname === `/c/${payments}/threads/${date}`)
  await r.waitForSelector(`${threadView} [data-post="${agreed}"][data-focused]`)
  ok('and the second: the #payments thread opens at the reply it names, lit')

  // --- the outcome's summary is the agent's too ---
  await r.goto(`${BASE}/c/${checkout}/threads/${thread}`); await r.waitForSelector(`${threadView} [data-post="${sams}"]`)
  await until("researcher's turn to end", () => cw.sql("select count(*) from events where type='TurnEnded'")[0][0] >= 1)
  await r.fill(`${threadView} [data-testid=composer]`, `@researcher thanks, wrap it up from posts ${sams} (canvas:resolve-citing)`)
  await r.keyboard.press('Enter')
  const inOutcome = `${threadView} [data-testid=outcome-summary] button[data-cite="${sams}"]`
  await r.waitForSelector(inOutcome, { timeout: 60000 })
  expect(!/\[post/.test(await r.textContent('[data-testid=outcome-summary]')), `the outcome says: "${clean(await r.textContent('[data-testid=outcome-summary]'))}"`)
  await r.locator(inOutcome).scrollIntoViewIfNeeded(); await shots(r, 'outcome')
  await r.click(inOutcome); await r.waitForSelector(`${threadView} [data-post="${sams}"][data-focused]`)
  ok("and its chip lights Sam's reply")
  passed = true
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner))
  try { await shot(r, 'failed-rosa'); await shot(s, 'failed-sam') } catch { }
} finally {
  await browser.close().catch(() => {})
  await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
