// Settings (docs/build/settings.md, slice 1): one page beside the rail. Alex (an admin) opens Settings from the rail and finds pools under
// Agents › Where agents run, with the sandboxes' idle time and when a done thread is archived beside them; "← Lumen Labs" and Escape go back to the channel Alex
// was in. Every section opens as a page; the server menu keeps its quick actions and Settings; a project's gear, its old address and the return
// from connecting a service land in Settings. Rosa, who isn't an admin, sees only what she could open before. On a phone, the list comes first,
// then a page with a back button. An agent's page (slice 2): Alex opens @reviewer, a team agent, from Agents, enables it in Checkout app and
// reads what it may do there; Rosa, who leads Docs site, sees @reviewer's card for Checkout app but can't enable Alex's agent in Docs site, and
// enables Rosa's own @scribe there. New agent, guided (slice 3): with no pool and no model provider, Alex adds a pool (a real one connects), a
// model provider (a stand-in checks out) and enables @reviewer in Checkout app without leaving it; Rosa's @scribe can't be a team agent and can't
// be enabled in Checkout app, which Alex leads. No runner (scribe's stand-in only enrols). Get started and the words explained (slice 4): on the
// fresh server Settings opens on Get started, 1 of 5, and "pool" explains itself by click and by keyboard; it counts what Alex does after. Rosa sees
// the team agents in her projects and her own, and Your machines. The rail's gear carries an accent dot for Alex until Get started is done, which
// connecting lumen-labs on GitHub (the GitHub stand-in, tests/live/github-standin.mjs) finishes. Screenshots, dark and light and on a phone, to docs/screens/settings/
// (SHOTS_DIR changes where).
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/settings.mjs     # PORT defaults to 5883
import { launch, person, expect, ok, setUp, ssoJoin, openSettings, leaveSettings, openAgent, newAgent } from '../live/lib.mjs'
import { scratch } from './scratch.mjs'
import { startGitHubStandIn, seedRepository } from '../live/github-standin.mjs'
import { mkdirSync, readFileSync } from 'node:fs'
import { createServer } from 'node:http'

const SHOTS = process.env.SHOTS_DIR ? process.env.SHOTS_DIR.replace(/\/?$/, '/') : new URL('../../docs/screens/settings/', import.meta.url).pathname
mkdirSync(SHOTS, { recursive: true })
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
const clean = (s) => (s ?? '').replace(/\s+/g, ' ').trim()
const path = (p) => new URL(p.url()).pathname
const api = (p, method, url, body) => p.evaluate(async ([m, u, b]) => {
  const res = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, url, body])
async function theme(p, id) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), id)
  await p.reload(); await p.waitForSelector('[data-testid=settings-nav], [data-testid=settings-page], [data-testid=composer]')
}
/** A theme without reloading (New agent's draft lives in the page), then a screenshot in each. */
const flip = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
async function shots(p, name) { for (const t of ['dark', 'light']) { await flip(p, t); await shot(p, `${name}-${t}`) } await flip(p, 'dark') }
/** A stand-in for an Anthropic-compatible model provider, as a check of it sees one: it lists two models and answers a message. */
function aStandInProvider() {
  const seen = { messages: 0, url: '' }
  const srv = createServer((req, res) => {
    res.setHeader('Content-Type', 'application/json')
    if (req.url.startsWith('/v1/models')) return res.end(JSON.stringify({ data: [{ id: 'claude-sonnet-4.5' }, { id: 'claude-haiku-4.5' }] }))
    if (req.url.startsWith('/v1/messages')) { seen.messages++; return res.end(JSON.stringify({ id: 'msg_1', type: 'message', role: 'assistant', content: [{ type: 'text', text: 'hi' }] })) }
    res.statusCode = 404; res.end('{}')
  })
  return new Promise(ok => srv.listen(0, '127.0.0.1', () => { seen.url = `http://127.0.0.1:${srv.address().port}`; srv.unref(); ok(seen) }))
}
async function shot(p, name) {
  await p.mouse.move(1, 1); await p.evaluate(() => document.activeElement?.blur())
  // what's still moving settles first; a waiting dot pulses for ever, so it isn't waited for
  await p.evaluate(() => Promise.all(document.getAnimations().filter(x => x.effect?.getComputedTiming().iterations !== Infinity).map(x => x.finished.catch(() => {}))))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
const groups = (p) => p.$$eval('[data-testid=settings-nav] [data-settings-group]', els => els.map(g =>
  `${g.dataset.settingsGroup}: ${[...g.querySelectorAll('[data-section]')].map(b => b.querySelector('span').textContent.trim()).join(', ')}`))

const cw = scratch('settings', 5883)
const browser = await launch()
let failed = false
const github = await startGitHubStandIn({ dir: `${cw.DIR}/github`, setupUrl: `${cw.BASE}/api/connections/callback` })
seedRepository(`${cw.DIR}/github`, 'checkout-app', { 'README.md': '# checkout-app\n' })
try {
  await cw.startServer({ COWORK_GITHUB__APIURL: github.url, COWORK_GITHUB__WEBURL: github.url })
  const A = await person(browser), R = await person(browser)
  const a = A.page, r = R.page
  await a.goto(cw.BASE)
  await setUp(a)

  // --- 0. a fresh server: the rail's gear has a dot, Settings opens on Get started, and its words explain themselves ---
  await a.waitForSelector('[data-testid=rail-settings-dot]')
  expect(await a.getAttribute('[data-testid=rail-settings-dot]', 'data-tone') === 'get-started' && await a.getAttribute('[data-testid=rail-settings-dot]', 'aria-label') === 'Get started: 1 of 5 done'
    && await a.getAttribute('[data-testid=rail-settings]', 'aria-describedby') === 'rail-settings-dot' && await a.getAttribute('[data-testid=rail-settings]', 'aria-label') === 'Settings',
    'on a fresh server the rail’s Settings carries the accent dot, “Get started: 1 of 5 done”, which describes the button')
  for (const t of ['dark', 'light']) { await flip(a, t); await shot(a, `rail-get-started-${t}`); await a.screenshot({ path: `${SHOTS}rail-get-started-close-${t}.png`, clip: { x: 0, y: 560, width: 300, height: 300 } }) }
  await flip(a, 'dark')
  await a.click('[data-testid=rail-settings]')
  await a.waitForSelector('[data-testid=get-started] [data-item=agent]')
  expect(path(a) === '/settings/get-started' && clean(await a.textContent('[data-testid=settings-nav] [data-section=get-started]')) === 'Get started1 of 5',
    'on a fresh server the rail’s Settings opens on Get started, at the top of the list with “1 of 5”')
  const ticked = await a.$$eval('[data-testid=get-started] [data-item]', els => els.map(e => `${e.dataset.item}${e.classList.contains('done') ? ' ✓' : ''}`))
  expect(JSON.stringify(ticked) === JSON.stringify(['server ✓', 'agent', 'project', 'people', 'git-host']), 'its five: ' + ticked.join(', '))
  expect(await a.isVisible('[data-testid=how-team-agents-run]') && await a.isVisible('[data-testid=how-personal-agents-run]'), 'under them, how a team agent and a personal agent run')
  for (const t of ['dark', 'light']) { await flip(a, t); await shot(a, `get-started-${t}`) }
  await a.click('[data-testid=get-started] [data-term=pool]'); await a.waitForSelector('[data-testid=term-card]')
  expect(clean(await a.textContent('[data-testid=term-card]')).startsWith('PoolA machine (or a cloud service) that starts a sandbox') && clean(await a.textContent('[data-testid=term-link]')) === 'Where agents run',
    'click “pool”: a card says what a pool is, with a link to Where agents run')
  for (const t of ['light', 'dark']) { await flip(a, t); await a.screenshot({ path: `${SHOTS}term-pool-${t}.png` }) }
  await a.keyboard.press('Escape'); await a.waitForSelector('[data-testid=term-card]', { state: 'detached' })
  expect(path(a) === '/settings/get-started' && await a.evaluate(() => document.activeElement?.dataset.term) === 'pool', 'Escape closes the card only, and focus goes back to “pool”')
  await a.keyboard.press('Enter'); await a.waitForSelector('[data-testid=term-card]')
  ok('Enter on the word opens it again')
  await a.click('[data-testid=term-link]'); await a.waitForURL(u => new URL(u).pathname === '/settings/where-agents-run')
  ok('its link opens Where agents run')
  await a.setViewportSize(PHONE)
  for (const t of ['dark', 'light']) {
    await flip(a, t); await a.goto(`${cw.BASE}/settings/get-started`); await a.waitForSelector('[data-testid=get-started] [data-item=agent]')
    expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), `Get started fits a phone (${t})`)
    await shot(a, `phone-get-started-${t}`)
  }
  await a.setViewportSize(DESKTOP); await flip(a, 'dark')
  await leaveSettings(a)
  const code = (await api(a, 'POST', '/invites', {})).body.code
  await r.goto(`${cw.BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')
  const rosaId = (await api(a, 'GET', '/bootstrap')).body.members.find(m => m.handle === 'rosa').id
  const project = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'The shop’s checkout', memberIds: [rosaId] })
  expect(project.status === 200 || project.status === 201, `Alex set Lumen Labs up, Rosa joined, and Alex made Checkout app with Rosa in it (${project.status})`)
  const projectId = project.body.id
  await a.waitForSelector('[data-project="Checkout app"]'); await r.waitForSelector('[data-project="Checkout app"]')
  await a.click('[data-channel=general]'); await a.waitForSelector('[data-testid=channel-title]:has-text("general")')
  const general = path(a)

  // --- 1. the rail's Settings opens Settings beside the rail, in place of the channel list ---
  await a.click('[data-testid=rail-settings]')
  await a.waitForSelector('[data-testid=get-started] [data-item=people].done')
  expect(path(a) === '/settings/get-started' && await a.$('[data-testid=server-menu]') === null && await a.getAttribute('[data-testid=rail-settings]', 'aria-current') === 'page',
    'the rail’s Settings opens Settings on Get started while it isn’t done, its list in place of the channel list')
  expect(clean(await a.textContent('[data-testid=get-started-count]')) === '3 of 5', 'with Rosa invited and Checkout app made, Get started is 3 of 5')
  expect(JSON.stringify(await groups(a)) === JSON.stringify([
    ': Get started', 'You: Profile and appearance', 'Agents: Agents, Where agents run, Models', 'Projects: Checkout app, New project', 'People: People, Services',
    'Outside services: Connections, Canvas packages', 'Server: General, Emoji, Updates, Audit']), 'Alex’s list: ' + (await groups(a)).join(' · '))

  // --- 2. Agents › Where agents run: pools, Add a pool, the sandboxes' times, machines ---
  await a.click('[data-testid=settings-nav] [data-section=where-agents-run]')
  await a.waitForSelector('[data-testid=settings-sandboxes] [data-testid=save-idle]')
  expect(path(a) === '/settings/where-agents-run' && clean(await a.textContent('[data-testid=settings-page-title]')) === 'Where agents run', 'Agents › Where agents run is a page at /settings/where-agents-run')
  await a.click('[data-testid=add-pool]')
  const command = clean(await a.textContent('[data-testid=pool-command]'))
  expect(/^cowork-runner pool connect http:\/\/127\.0\.0\.1:\d+ --code \S+/.test(command), 'Add a pool gives the one-time code and the command, on the page: ' + command.replace(/--code \S+/, '--code …'))
  await a.fill('[name=idleSeconds]', '600'); await a.click('[data-testid=save-idle]'); await a.waitForSelector('[data-testid=idle-saved]')
  expect(cw.sql("select value from settings where key='sandbox_idle_seconds'")[0][0] === '600', 'the sandboxes’ idle time, moved here from Server settings, saves as before')
  for (const t of ['dark', 'light']) {
    await theme(a, t); await a.waitForSelector('[data-testid=settings-sandboxes] [data-testid=save-idle]')
    await a.click('[data-testid=add-pool]'); await a.waitForSelector('[data-testid=pool-command]'); await shot(a, `where-agents-run-${t}`)
  }

  // --- 3. "← Lumen Labs" goes back to the channel Alex was in; so does Escape ---
  await leaveSettings(a)
  expect(path(a) === general && await a.isVisible('[data-testid=server-menu]'), `"← Lumen Labs" goes back to #general (${general})`)
  await openSettings(a, 'people')
  await a.keyboard.press('Escape'); await a.waitForSelector('[data-testid=settings-nav]', { state: 'detached' })
  expect(path(a) === general, 'Escape leaves Settings for #general too')

  // --- 4. every section is a page ---
  const titles = { profile: 'Profile and appearance', agents: 'Agents', models: 'Models', people: 'People', services: 'Services', connections: 'Connections',
    'canvas-packages': 'Canvas packages', general: 'General', emoji: 'Emoji', updates: 'Updates', audit: 'Audit', 'new-project': 'New project' }
  const seen = []
  for (const [section, title] of Object.entries(titles)) {
    await openSettings(a, section)
    seen.push(`${section}: ${clean(await a.textContent('[data-testid=settings-page-title]'))}`)
  }
  expect(JSON.stringify(seen) === JSON.stringify(Object.entries(titles).map(([s, t]) => `${s}: ${t}`)), 'every section opens as its own page: ' + seen.map(x => x.split(': ')[1]).join(', '))
  await openSettings(a, 'models'); await a.waitForSelector('[data-testid=settings-models] [data-testid=add-model-provider]')
  await a.click('[data-testid=add-model-provider]'); await a.waitForSelector('[role=dialog]')
  await a.keyboard.press('Escape'); await a.waitForSelector('[role=dialog]', { state: 'detached' })
  expect(path(a) === '/settings/models', 'Add a model provider opens over Models, and Escape closes only the dialog')
  await openSettings(a, 'agents'); await shot(a, 'agents-light')
  await openSettings(a, 'people'); await shot(a, 'people-light')
  await openSettings(a, 'profile'); await shot(a, 'profile-light')
  await leaveSettings(a)

  // --- 5. the server menu: quick actions, then Settings ---
  await a.click('[data-testid=server-menu]'); await a.waitForSelector('[data-testid=server-version]')
  const items = await a.$$eval('[role=menu] [role=menuitem]', els => els.map(e => e.textContent.trim()).filter(t => !t.startsWith('CoWork')))
  expect(JSON.stringify(items) === JSON.stringify(['Invite people', 'New agent', 'New project', 'Settings']), 'the server menu keeps Invite people, New agent, New project and Settings: ' + items.join(', '))
  await shot(a, 'server-menu-light')
  await a.click('[data-testid=menu-settings]'); await a.waitForURL(u => new URL(u).pathname === '/settings/get-started')
  ok('its Settings opens Settings, on Get started')
  await leaveSettings(a)

  // --- 6. a project's settings show under Projects: from its gear, and from its old address ---
  await a.click('[data-project="Checkout app"] [data-testid=project-settings]')
  await a.waitForSelector('[data-testid=project-settings-page] [data-testid=project-title]:has-text("Checkout app")')
  expect(path(a) === `/settings/projects/${projectId}` && await a.getAttribute(`[data-testid=settings-nav] [data-section=project-${projectId}]`, 'aria-current') === 'page',
    'Checkout app’s gear opens its settings in Settings, under Projects')
  await shot(a, 'project-light')
  await a.goto(`${cw.BASE}/p/${projectId}`); await a.waitForURL(u => new URL(u).pathname === `/settings/projects/${projectId}`)
  ok(`its old address, /p/${projectId}, lands there too`)

  // --- 7. back from connecting a service: Connections says so ---
  await a.goto(`${cw.BASE}/?connected=GitHub`)
  await a.waitForSelector('[data-testid=connection-added]')
  expect(path(a) === '/settings/connections' && clean(await a.textContent('[data-testid=connection-added]')).startsWith('GitHub is connected.'), 'the return from connecting a service lands on Settings › Connections, which says it’s connected')
  await a.goto(`${cw.BASE}/?connection-error=${encodeURIComponent('GitHub said 401: Bad credentials.')}`)
  await a.waitForSelector('[data-testid=connections-error]')
  expect(path(a) === '/settings/connections' && clean(await a.textContent('[data-testid=connections-error]')).includes('GitHub said 401'), 'and a failed one lands there with why')

  // --- 8. dark ---
  await theme(a, 'dark')
  for (const [section, name] of [['agents', 'agents-dark'], ['people', 'people-dark'], ['profile', 'profile-dark'], [`project-${projectId}`, 'project-dark']]) { await openSettings(a, section); await shot(a, name) }
  await leaveSettings(a)
  await a.click('[data-testid=server-menu]'); await a.waitForSelector('[data-testid=server-version]'); await shot(a, 'server-menu-dark'); await a.keyboard.press('Escape')

  // --- 9. Rosa, not an admin: only what she could open before ---
  await openSettings(r, 'profile')
  expect(JSON.stringify(await groups(r)) === JSON.stringify(['You: Profile and appearance', 'Agents: Agents, Your machines', 'Projects: Checkout app, New project', 'People: People']),
    'Rosa’s list, no Get started and no Services: ' + (await groups(r)).join(' · '))
  await r.goto(`${cw.BASE}/settings/services`); await r.waitForSelector('[data-testid=settings-page-title]:has-text("Only admins see this")')
  ok('Services is an admin’s now')
  await r.goto(`${cw.BASE}/settings/audit`); await r.waitForSelector('[data-testid=settings-page-title]:has-text("Only admins see this")')
  ok('Rosa, at Audit’s address, is told only admins see it')

  // --- 10. New agent, guided (slice 3): on a server with no pool and no model provider, Alex makes the team agent @reviewer without leaving it ---
  const provider = await aStandInProvider()
  const docs = await api(r, 'POST', '/projects', { name: 'Docs site', about: 'The public docs', memberIds: [] })
  expect(docs.status === 200 && cw.sql('select count(*) from model_providers')[0][0] === 0 && cw.sql('select count(*) from pools where enrolled_at is not null')[0][0] === 0,
    'Rosa made Docs site (Rosa leads it); the server has no pool connected and no model provider')
  await newAgent(a, {
    kind: 'team', handle: 'reviewer', about: 'Reviews pull requests for the checkout app', instructions: 'You review code. Be concise, and say what you checked.',
    provider: 'Lumen proxy', model: 'claude-sonnet-4.5', projects: ['Checkout app'], stay: true,
    async onStep(step) {
      if (step === 'Kind') {
        expect(path(a) === '/settings/agents/new' && await a.getAttribute('[data-testid=settings-nav] [data-section=agents]', 'aria-current') === 'page'
          && clean(await a.textContent('[data-testid=settings-page-title]')) === 'New agent', 'Settings › Agents › New agent opens New agent at /settings/agents/new, under Agents')
        await a.click('[data-testid=new-agent] [data-kind=team]'); await shots(a, 'new-agent-kind')
      }
      if (step === 'Where it runs') {
        await a.keyboard.press('Escape')
        expect(path(a) === '/settings/agents/new' && await a.$('[data-testid=no-pool]') !== null, 'with a name typed, Escape keeps the draft; Where it runs says there’s no pool yet')
        expect(clean(await a.textContent('[data-testid=new-agent-summary] [data-line=runs]')).includes('Needs a pool') && await a.$('[data-testid=still-needed] [data-fix="Where it runs"]') !== null,
          'the summary, “How @reviewer will work”, has the pool, the models and a project in amber, each a link to its step')
        await a.click('[data-testid=add-pool]')
        const command = clean(await a.textContent('[data-testid=pool-command]'))
        await shots(a, 'new-agent-add-pool')
        cw.startPool([...command.split(' ').slice(1), '--host', 'build-02'])
        await a.waitForSelector('[data-testid=pool-connected]', { timeout: 60000 }); await a.waitForSelector('[data-testid=pools-online]')
        expect(path(a) === '/settings/agents/new' && clean(await a.textContent('[data-testid=new-agent-summary] h5')) === 'How @reviewer will work', 'Add a pool, inside New agent: the command, then waiting until the pool connects; it connects, and the draft is still there')
        expect(clean(await a.textContent('[data-testid=new-agent-summary] [data-line=runs] .v')).startsWith('A fresh sandbox per thread, on pool-'), 'the summary now says where it runs')
      }
      if (step === 'Models') {
        await a.waitForSelector('[data-testid=no-provider]'); await a.click('[data-testid=add-provider]')
        await a.click('[data-testid=inline-provider] [data-kind=anthropic-compatible]')
        await a.fill('[name=providerName]', 'Lumen proxy'); await a.fill('[name=providerUrl]', provider.url); await a.fill('[name=providerKey]', 'sk-lumen-test')
        await shots(a, 'new-agent-add-provider')
        await a.click('[data-testid=check-and-add-provider]')
        await a.waitForSelector('[role=radio][data-provider="Lumen proxy"][aria-checked=true]')
        expect(cw.sql('select name from model_providers')[0]?.[0] === 'Lumen proxy' && provider.messages > 0,
          'Add a model provider, inside New agent: it checks it (one message to the stand-in), adds it and picks it')
      }
      if (step === 'What it may do') {
        await a.click('[data-project="Checkout app"] [role=switch]'); await a.waitForSelector('[data-project="Checkout app"] [data-perm=budget]')
        await shots(a, 'new-agent-what-it-may-do')
      }
      if (step === 'Review') {
        await a.waitForSelector('[data-testid=ready-to-create]'); await shots(a, 'new-agent-review')
      }
    },
  })
  const reviewerId = cw.sql("select id from members where handle='reviewer'")[0][0]
  expect(cw.sql(`select a.placement, am.model, p.name from agents a join agent_models am on am.agent_id=a.member_id join model_providers p on p.id=am.provider_id where a.member_id=${reviewerId}`)[0]?.join() === 'pool,claude-sonnet-4.5,Lumen proxy'
    && cw.sql(`select takes_work_from from project_agents where project_id=${projectId} and agent_id=${reviewerId}`)[0]?.[0] === 'members',
    'Create @reviewer: a team agent with claude-sonnet-4.5 from Lumen proxy, enabled in Checkout app')
  expect(clean(await a.textContent('[data-testid=agent-ready]')).includes('@reviewer is ready') && clean(await a.textContent('[data-testid=ready-go-channel]')) === 'Go to #checkout-app',
    '“@reviewer is ready”, with a link to Checkout app’s channel and its page')
  await shots(a, 'new-agent-ready')
  await a.click('[data-testid=ready-open-agent]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents/reviewer')
  expect(clean(await a.textContent('[data-testid=agent-kind]')).startsWith('Team agent · Reviews pull requests for the checkout app'), 'Open its page: @reviewer’s page, under Agents')
  const tabs = await a.$$eval('[role=tablist] [role=tab]', els => els.map(e => e.textContent.trim()))
  expect(JSON.stringify(tabs) === JSON.stringify(['What it may do', 'Where it runs', 'Who it is', 'Activity']) && await a.getAttribute('[data-tab=access]', 'aria-selected') === 'true',
    'its tabs: ' + tabs.join(', ') + ', What it may do first')
  await a.waitForSelector('[data-project="Checkout app"][data-enabled=true] [data-testid=boundary]')
  const sees = clean(await a.textContent('[data-project="Checkout app"] [data-line=asks]'))
  expect(clean(await a.textContent('[data-testid=agent-everywhere] [data-perm=models]')).includes('claude-sonnet-4.5') && sees.startsWith('Whoever started the thread; Alex')
    && await a.$('[data-project="Docs site"][data-enabled=false] [data-testid=enable-in-project]') !== null,
    `an Everywhere card (its model through the gateway), its card for Checkout app from its boundary (asks go to "${sees}"), and Enable in Docs site`)
  for (const t of ['dark', 'light']) {
    await theme(a, t); await a.waitForSelector('[data-project="Checkout app"] [data-testid=boundary]'); await shot(a, `agent-access-${t}`)
    for (const tab of ['where', 'profile', 'activity']) {
      await a.click(`[role=tablist] [data-tab=${tab}]`)
      await a.waitForSelector({ where: '[data-testid=agent-where]', profile: '[data-testid=agent-form]', activity: '[data-testid=activity-summary]' }[tab])
      await shot(a, `agent-${tab}-${t}`)
    }
    await a.click('[role=tablist] [data-tab=access]')
  }
  expect(new URL(a.url()).search === '', 'each tab is in the address (?tab=), What it may do without one')
  await a.click('[data-testid=settings-crumb]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents')
  ok('the crumb "Agents /" goes back to the list')

  // Rosa: Checkout app's card (Rosa is in it); Docs site, which Rosa leads, but Alex's team agent isn't Rosa's to add, so no button
  await openAgent(r, 'reviewer')
  await r.waitForSelector('[data-project="Checkout app"][data-enabled=true] [data-testid=boundary]')
  expect(await r.$('[data-project="Docs site"][data-enabled=false]') !== null && await r.$('[data-project="Docs site"] [data-testid=enable-in-project]') === null && await r.$('[data-testid=remove-agent]') === null,
    'Rosa sees @reviewer in Checkout app, and Docs site without "Enable": a lead adds their own agents, an admin any (and no Remove: it isn’t Rosa’s)')
  await r.click('[role=tablist] [data-tab=profile]'); await r.waitForSelector('[data-testid=agent-profile-readonly]')
  ok('its Who it is is read only for Rosa')
  // Rosa makes her own @scribe with New agent: a team agent is an admin's; Checkout app, which Alex leads, says so
  const { command: scribeCommand } = await newAgent(r, {
    kind: 'personal', handle: 'scribe', about: 'Keeps notes from my threads', instructions: 'Keep short notes.', folder: '/home/rosa/notes', stay: true,
    async onStep(step) {
      if (step === 'Kind') expect(clean(await r.textContent('[data-testid=new-agent] [data-kind=team] .who')) === 'Only an admin makes one. Ask Alex.' && await r.getAttribute('[data-kind=team]', 'aria-disabled') === 'true',
        'for Rosa, a team agent says only an admin makes one: ask Alex')
      if (step === 'What it may do') {
        expect(clean(await r.textContent('[data-project="Checkout app"] [data-testid=lead-adds-agents]')) === 'Alex adds agents here' && await r.$('[data-project="Checkout app"] [role=switch]') === null
          && await r.$('[data-project="Docs site"] [role=switch]') !== null, 'What it may do: Docs site, which Rosa leads, has a switch; Checkout app says “Alex adds agents here”')
        await shots(r, 'new-agent-personal-what-it-may-do')
      }
    },
  })
  await r.waitForSelector('[data-testid=connect-runner]'); await shots(r, 'new-agent-connect-runner')
  const enrolled = await fetch(`${cw.BASE}/api/runner/enrol`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: scribeCommand.split(' ').pop(), host: 'rosa-laptop' }) })
  expect(enrolled.ok, `Create @scribe: “Connect @scribe” gives the enrol command as before (${scribeCommand.replace(/--code \S+/, '--code …')}), and its code enrols rosa-laptop`)
  await openAgent(r, 'scribe')
  expect(await r.$('[data-project="Checkout app"] [data-testid=enable-in-project]') === null, 'Rosa’s own @scribe can’t be enabled in Checkout app, which Rosa doesn’t lead')
  await r.click('[data-project="Docs site"] [data-testid=enable-in-project]')
  await r.waitForSelector('[data-project="Docs site"][data-enabled=true] [data-testid=boundary-warning]')
  ok('Rosa enables @scribe in Docs site, which Rosa leads; its card warns it runs unsandboxed on rosa-laptop')
  await shot(r, 'rosa-scribe-access-dark')
  await openAgent(a, 'scribe')
  await a.waitForSelector('[data-project="Docs site"][data-enabled=true]')
  ok('Alex, an admin, sees @scribe in Docs site too, without being in it')
  await openAgent(r, 'scribe', 'where'); await shot(r, 'rosa-scribe-where-dark')

  // Rosa's Agents: the team agents in her projects and her own; Your machines: the machine her agents' runners connect from
  await openSettings(r, 'agents'); await r.waitForSelector('[data-agent=reviewer]')
  const rosaSees = await r.$$eval('[data-testid=agents-list] [data-agent]', els => els.map(e => e.dataset.agent))
  expect(JSON.stringify(rosaSees) === JSON.stringify(['reviewer', 'scribe']), 'Rosa’s Agents: @reviewer, a team agent in Checkout app, and her own @scribe: ' + rosaSees.join(', '))
  await r.click('[data-testid=agent-filters] [data-filter=yours]')
  expect(JSON.stringify(await r.$$eval('[data-testid=agents-list] [data-agent]', els => els.map(e => e.dataset.agent))) === '["scribe"]', 'Yours: only @scribe')
  await r.click('[data-testid=agent-filters] [data-filter=all]')
  for (const t of ['dark', 'light']) { await flip(r, t); await shot(r, `rosa-agents-${t}`) }
  await openSettings(r, 'where-agents-run'); await r.waitForSelector('[data-testid=your-machines] [data-machine=rosa-laptop]')
  expect(clean(await r.textContent('[data-testid=settings-page-title]')) === 'Your machines' && clean(await r.textContent('[data-machine=rosa-laptop]')).includes('Runs @scribe')
    && await r.$('[data-testid=pools]') === null, 'Rosa’s Your machines: rosa-laptop runs @scribe, and no pools')
  for (const t of ['dark', 'light']) { await flip(r, t); await shot(r, `rosa-your-machines-${t}`) }
  await r.setViewportSize(PHONE)
  for (const t of ['dark', 'light']) { await flip(r, t); await r.reload(); await r.waitForSelector('[data-testid=your-machines]'); await shot(r, `phone-rosa-your-machines-${t}`) }
  await r.setViewportSize(DESKTOP); await flip(r, 'dark')
  await openAgent(a, 'reviewer')
  expect(clean(await a.textContent('[data-testid=agent-access] .pd')).includes('standing access') && await a.$('[data-testid=agent-access] [data-term=standing]') !== null && await a.$('[data-testid=agent-access] [data-term=answers]') !== null,
    'an agent’s page explains “standing access” and “whoever answers”')

  // --- 11. on a phone: the list, then a page with a back button ---
  for (const t of ['dark', 'light']) {
    await a.setViewportSize(PHONE); await theme(a, t)
    await a.goto(`${cw.BASE}${general}`); await a.waitForSelector('[data-testid=phone-menu]')
    await a.click('[data-testid=phone-menu]'); await a.click('[data-testid=rail-settings]')
    await a.waitForSelector('[data-testid=settings-nav]')
    expect(path(a) === '/settings' && await a.$('[data-testid=settings-page]') === null, `on a phone (${t}), Settings is its list first`)
    await shot(a, `phone-list-${t}`)
    await a.click('[data-testid=settings-nav] [data-section=where-agents-run]'); await a.waitForSelector('[data-testid=settings-list-back]')
    expect(await a.$('[data-testid=settings-nav]') === null, 'then a section is a page of its own, with a back button')
    await a.waitForSelector('[data-testid=settings-sandboxes] [data-testid=save-idle]'); await shot(a, `phone-where-agents-run-${t}`)
    await a.click('[data-testid=settings-list-back]'); await a.waitForSelector('[data-testid=settings-nav]')
    await leaveSettings(a)
    expect(path(a) === general, 'its back button goes to the list, and "← Lumen Labs" to #general')
    await openAgent(a, 'reviewer'); await a.waitForSelector('[data-project="Checkout app"] [data-testid=boundary]'); await shot(a, `phone-agent-access-${t}`)
    await a.click('[data-testid=settings-list-back]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents')
    ok(`on a phone (${t}), an agent's page goes back to Agents`)
    await a.click('[data-testid=settings-list-back]'); await a.waitForSelector('[data-testid=settings-nav]')
    // New agent on a phone: the steps scroll sideways, and the summary comes after the step
    await a.click('[data-testid=settings-nav] [data-section=agents]'); await a.click('[data-testid=settings-new-agent]'); await a.waitForSelector('[data-current=Kind]')
    await a.click('[data-testid=new-agent] [data-kind=team]'); await shot(a, `phone-new-agent-kind-${t}`)
    await a.click('[data-testid=new-agent-next]'); await a.fill('[name=handle]', 'triage'); await a.click('[data-testid=new-agent-next]'); await a.waitForSelector('[data-current="Where it runs"]')
    expect(await a.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), `New agent fits a phone (${t}): nothing wider than the screen`)
    await shot(a, `phone-new-agent-where-${t}`)
    await a.click('[data-testid=new-agent-cancel]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents')
    await a.click('[data-testid=settings-list-back]'); await a.waitForSelector('[data-testid=settings-nav]')
    await leaveSettings(a)
  }
  await a.setViewportSize(DESKTOP)

  // --- 12. Get started done: with @reviewer, Checkout app and Rosa, connecting a git host is the last of five, and the rail's dot goes ---
  await a.goto(`${cw.BASE}${general}`); await a.waitForSelector('[data-testid=rail-settings-dot]')
  expect(await a.getAttribute('[data-testid=rail-settings-dot]', 'aria-label') === 'Get started: 4 of 5 done',
    'with @reviewer, Checkout app and Rosa, the dot says “Get started: 4 of 5 done”')
  expect(await r.$('[data-testid=rail-settings-dot]') === null, 'Rosa, who isn’t an admin, has no dot on her rail')
  await api(a, 'PUT', '/connections/kinds/github', { settings: { appId: '4242', appName: 'cowork-lumen' }, secret: readFileSync(`${cw.DIR}/github/app.pem`, 'utf8') })
  await a.goto(`${cw.BASE}/api/connections/github/authorize`); await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]')
  await a.waitForSelector('[data-testid=settings-nav] [data-section=get-started]', { state: 'detached' })
  expect(await a.$('[data-testid=rail-settings-dot]') === null && await a.$('[data-testid=rail-settings]') !== null,
    'Alex connects lumen-labs on GitHub, the last of the five: Get started leaves the list and the rail’s dot goes')
  await leaveSettings(a); await a.click('[data-testid=rail-settings]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents')
  expect(await a.$('[data-testid=rail-settings-dot]') === null, 'and with it done, the rail’s Settings opens on Agents, with no dot')
  for (const t of ['dark', 'light']) { await flip(a, t); await a.screenshot({ path: `${SHOTS}rail-done-close-${t}.png`, clip: { x: 0, y: 560, width: 300, height: 300 } }) }
} catch (e) {
  failed = true
  console.error(e.message)
  console.error('server log:\n' + cw.tail(cw.server, 30))
} finally {
  await browser.close()
  await cw.stop()
  await github.close()
}
process.exit(failed ? 1 : 0)
