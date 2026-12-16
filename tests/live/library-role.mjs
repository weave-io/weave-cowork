// Live check: the librarian role (docs/build/library.md, slice 2). A real server with sign-in (Dex), a real pool (rootless podman) running a
// sandbox image of current code, and GitHub Copilot as the model provider. Rosa (the admin, and the lead of Growth) sets up the built-in
// librarian from Settings › Agents' card and turns Growth's library on, which gives it the librarian role and enables it in Growth; Sam, a
// contributor, sees Project settings › Library but can't change it; Sam mentions @librarian in #pricing and the librarian answers through a real
// harness (OpenCode in its sandbox), from what Growth wrote.
//   COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<a build of current code> PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/library-role.mjs
// Build the image first (TAG=… CTX=~/.cache/cowork-sandbox-build-<you> deploy/sandbox/build.sh), and the web app and the runner.
// PORT (default 5884). Screenshots go to docs/screens/library/ (SHOTS_DIR moves them).
import { launch, person, expect, ok, setUp, ssoJoin, setModels, SANDBOX_IMAGE, openSettings, leaveSettings } from './lib.mjs'
import { scratch, until } from '../e2e/scratch.mjs'
import { execFileSync } from 'node:child_process'
import { mkdirSync } from 'node:fs'

const S = scratch('lib2', 5884)
const SHOTS = (process.env.SHOTS_DIR ?? new URL('../../docs/screens/library/', import.meta.url).pathname).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const LONG = 300000
const PHONE = { width: 390, height: 844 }
const clean = (s) => (s ?? '').replace(/\s+/g, ' ').trim()
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const api = (page, method, path, body) => page.evaluate(async ([m, u, b]) => {
  const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
  return { status: x.status, body: await x.json().catch(() => null) }
}, [method, path, body])
/** Each of dark and light, at the page's size and on a phone. */
async function shots(page, name, { phone = true, prepare } = {}) {
  const size = page.viewportSize()
  for (const [form, viewport] of phone ? [['desktop', size], ['phone', PHONE]] : [['desktop', size]]) {
    await page.setViewportSize(viewport)
    if (prepare) await prepare(form)
    for (const theme of ['dark', 'light']) {
      await page.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme)
      await page.waitForTimeout(400)
      await page.screenshot({ path: `${SHOTS}${name}-${form}-${theme}.png` })
    }
  }
  await page.setViewportSize(size)
}
/** Scrolls the page's scroller so `selector` is at its top, with a little room above it. */
const scrollTo = (page, selector) => page.evaluate(sel => {
  const el = document.querySelector(sel), scroller = el?.closest('.thin-scrollbar')
  if (el && scroller) scroller.scrollTop += el.getBoundingClientRect().top - scroller.getBoundingClientRect().top - 16
}, selector)

let poolKey = null
const browser = await launch()
const R = await person(browser), M = await person(browser)
const r = R.page, s = M.page
try {
  await S.startServer()
  await r.goto(S.BASE); await setUp(r, 'rosa', 'Rosa')
  const code = (await api(r, 'POST', '/invites', {})).body.code
  await s.goto(`${S.BASE}/invite/${code}`); await ssoJoin(s, 'sam', 'Sam'); await s.waitForSelector('[data-channel=general]')
  const sam = S.sql("select id from members where handle='sam'")[0][0]

  // the server's pool and models, and Growth with #pricing, where the project decided something
  await openSettings(r, 'where-agents-run'); await r.click('[data-testid=add-pool]')
  const command = clean(await r.textContent('[data-testid=pool-command]'))
  S.startPool(command.split(' ').slice(1))
  await r.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 })
  poolKey = (await until('the pool to say its key', () => /labels cowork\.pool=(\S+);/.exec(S.pool.log), 60000))[1]
  await r.keyboard.press('Escape')
  await setModels(r)
  const growth = (await api(r, 'POST', '/projects', { name: 'Growth', about: 'Pricing, packaging and launches', memberIds: [sam], channels: [{ name: 'pricing', kind: 'text' }] })).body.id
  const pricing = S.sql("select id from channels where name='pricing'")[0][0]
  await api(r, 'POST', `/channels/${pricing}/posts`, { body: 'Packaging v3 sign-off: from 1 February the seat price goes from €10 to €12 a month. Annual plans keep €10 until renewal.' })
  ok('Rosa set up Lumen Labs with a pool, GitHub Copilot as its models, and Growth (Rosa leads it, Sam contributes) with #pricing')

  // --- 1. Rosa sets up the built-in librarian from Settings › Agents ---
  await openSettings(r, 'agents')
  await r.waitForSelector('[data-testid=built-in-librarian][data-set-up=false]')
  expect(clean(await r.textContent('[data-testid=built-in-librarian]')).includes('Set up'), 'Settings › Agents: the built-in librarian\'s card offers Set up')
  await shots(r, '1-librarian-card-not-set-up')
  await r.click('[data-testid=set-up-librarian]')
  await r.waitForSelector('[data-current="Who it is"]')
  expect(await r.inputValue('[name=handle]') === 'librarian' && (await r.inputValue('[name=instructions]')).includes('cowork_search'),
    'Set up opens New agent at Who it is, prefilled: @librarian and CoWork\'s instructions')
  await shots(r, '2-set-up-librarian-prefilled', { phone: false })
  await r.click('[data-testid=new-agent-next]')
  await r.waitForSelector('[data-current="Where it runs"]')
  await r.click('[data-testid="harness-own-image"]'); await r.fill('[name=image]', SANDBOX_IMAGE)
  await r.waitForSelector('[data-testid=pools-online]')
  await r.click('[data-testid=new-agent-next]')
  await r.waitForSelector('[data-current="Models"]')
  if (await r.$('[data-testid=model]')) {
    await r.click('[data-testid=model]'); await r.waitForSelector('[role=option]')
    const listed = r.locator('[role=option]:has-text("claude-haiku-4.5")')
    if (await listed.count()) await listed.first().click(); else await r.keyboard.press('Escape')
  } else await r.fill('[name=model]', 'claude-haiku-4.5')
  await r.click('[data-testid=new-agent-next]')
  await r.waitForSelector('[data-current="What it may do"]')
  await r.click('[data-testid=new-agent-next]')
  await r.waitForSelector('[data-current="Review"]')
  await r.waitForSelector('[data-testid=review-ready]')
  ok('Review: everything it needs is set up, with no project picked (a lead\'s library enables it)')
  await r.click('[data-testid=create-agent]')
  await r.waitForSelector('[data-testid=agent-ready][data-handle="librarian"]', { timeout: 30000 })
  expect(S.sql("select json_extract(data,'$.builtIn') from events where type='AgentCreated'")[0][0] === 'librarian', 'AgentCreated says builtIn: "librarian"')
  await openSettings(r, 'agents')
  await r.waitForSelector('[data-testid=built-in-librarian][data-set-up=true]')
  ok('the card now says the librarian is set up, with Open')
  await shots(r, '3-librarian-card-set-up')

  // --- 2. Sam: Growth's Library section, off, and not his to change ---
  await openSettings(s, `project-${growth}`)
  await s.waitForSelector('[data-testid=project-library][data-on=false]')
  expect(await s.isVisible('[data-testid=library-lead-only]') && await s.isDisabled('[data-testid=library-switch]'), 'Sam sees Library, off, "Only a lead can change this", the switch disabled')

  // --- 3. Rosa turns Growth's library on ---
  await openSettings(r, `project-${growth}`)
  await r.waitForSelector('[data-testid=project-library][data-on=false]')
  expect(clean(await r.textContent('[data-testid=librarian-holder]')) === '@librarian (built in) takes it when the library is turned on', 'Rosa, before: the built-in librarian takes the role when she turns it on')
  await r.click('[data-testid=library-switch]')
  await r.waitForSelector('[data-testid=project-library][data-on=true]')
  await r.waitForSelector('[data-testid=library-saved]')
  expect(clean(await r.textContent('[data-testid=librarian-holder]')) === '@librarian (built in)', 'Rosa turned it on: @librarian (built in) holds the role')
  expect(clean(await r.textContent('[data-testid=librarian-answers]')) === "Growth's leads: Rosa", 'Answers for the librarian: Growth\'s leads: Rosa')
  expect(S.sql(`select count(*) from events where stream_id='library-${growth}' and type in ('LibraryTurnedOn','LibrarianRoleGiven')`)[0][0] === 2
    && S.sql(`select count(*) from project_agents where project_id=${growth} and agent_id=(select id from members where handle='librarian')`)[0][0] === 1,
    `library-${growth}: LibraryTurnedOn and LibrarianRoleGiven; the librarian is enabled in Growth`)
  await r.waitForSelector('[data-agent-row=librarian]')
  ok('Growth\'s Agents list has librarian')
  await shots(r, '4-rosa-library-on', { prepare: () => scrollTo(r, '[data-testid=project-library]') })

  // --- 4. Sam sees it on, and still can't change it ---
  await s.waitForSelector('[data-testid=project-library][data-on=true]', { timeout: 20000 })
  expect(clean(await s.textContent('[data-testid=librarian-holder]')) === '@librarian (built in)' && await s.isDisabled('[data-testid=library-switch]')
    && !(await s.$('[data-testid=give-librarian-role]')), 'Sam sees it on, held by @librarian, with no switch or button of his own')
  const refused = await api(s, 'PUT', `/projects/${growth}/library`, { on: false })
  expect(refused.status === 403 && refused.body.error === "Only the project's leads can change its library.", 'Sam turning it off himself: refused, "Only the project\'s leads can change its library."')
  await shots(s, '5-sam-library-read-only', { prepare: () => scrollTo(s, '[data-testid=project-library]') })
  await leaveSettings(s)

  // --- 5. Sam asks @librarian in #pricing, and a real harness answers ---
  await s.goto(`${S.BASE}/c/${pricing}`); await s.waitForSelector('[data-testid=channel-title]:has-text("pricing")')
  await s.fill('[data-testid=composer]', '@librarian What is our seat price now, and what did it replace? Answer in two sentences.')
  await s.keyboard.press('Enter')
  const thread = await until('the thread', () => S.sql('select root_id from threads')[0]?.[0])
  await until('its turn to end', () => S.sql(`select count(*) from events where type in ('TurnEnded','TurnFailed') and stream_id='thread-${thread}'`)[0][0] >= 1, LONG)
  const answer = S.sql(`select body from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='librarian') order by id`).map(x => x[0]).join(' ')
  const searched = S.sql(`select count(*) from events where type='CoworkToolCalled' and stream_id='thread-${thread}' and json_extract(data,'$.tool') in ('cowork_search','cowork_read_channel')`)[0][0]
  expect(S.sql(`select count(*) from events where type='TurnFailed' and stream_id='thread-${thread}'`)[0][0] === 0 && searched > 0 && /12/.test(answer),
    `the librarian searched Growth (${searched} calls) and answered: ` + clean(answer).slice(-240))
  await s.goto(`${S.BASE}/c/${pricing}/t/${thread}`)
  await s.waitForSelector('[data-testid=thread-panel]')
  await s.waitForTimeout(1500)
  await shots(s, '6-librarian-answers', { prepare: () => s.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight })) })
  ok('all done')
} catch (e) {
  console.error(e.message)
  console.error('--- server ---\n' + S.tail(S.server, 30))
  console.error('--- pool ---\n' + S.tail(S.pool, 30))
  await r.screenshot({ path: `${S.DIR}/failed-rosa.png` }).catch(() => {}); await s.screenshot({ path: `${S.DIR}/failed-sam.png` }).catch(() => {})
  process.exitCode = 1
} finally {
  await browser.close()
  await S.stop()
  if (poolKey) {
    for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
    for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
  }
}
