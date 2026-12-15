// Settings (docs/build/settings.md, slice 1): one page beside the rail. Alex (an admin) opens Settings from the rail and finds pools under
// Agents › Where agents run, with the sandboxes' idle and retention times beside them; "← Lumen Labs" and Escape go back to the channel Alex
// was in. Every section opens as a page; the server menu keeps its quick actions and Settings; a project's gear, its old address and the return
// from connecting a service land in Settings. Rosa, who isn't an admin, sees only what she could open before. On a phone, the list comes first,
// then a page with a back button. An agent's page (slice 2): Alex opens @reviewer, a team agent, from Agents, enables it in Checkout app and
// reads what it may do there; Rosa, who leads Docs site, sees @reviewer's card for Checkout app but can't enable Alex's agent in Docs site, and
// enables Rosa's own @scribe there. No runner (scribe's stand-in only enrols). Screenshots, dark and light and on a phone, to docs/screens/settings/
// (SHOTS_DIR changes where).
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/settings.mjs     # PORT defaults to 5883
import { launch, person, expect, ok, setUp, ssoJoin, openSettings, leaveSettings, openAgent, setModels } from '../live/lib.mjs'
import { scratch } from './scratch.mjs'
import { mkdirSync } from 'node:fs'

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
try {
  await cw.startServer()
  const A = await person(browser), R = await person(browser)
  const a = A.page, r = R.page
  await a.goto(cw.BASE)
  await setUp(a)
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
  await a.waitForSelector('[data-testid=settings-nav]')
  expect(path(a) === '/settings/agents' && await a.$('[data-testid=server-menu]') === null && await a.getAttribute('[data-testid=rail-settings]', 'aria-current') === 'page',
    'the rail’s Settings opens Settings on Agents, its list in place of the channel list')
  expect(JSON.stringify(await groups(a)) === JSON.stringify([
    'You: Profile and appearance', 'Agents: Agents, Where agents run, Models', 'Projects: Checkout app, New project', 'People: People, Services',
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
  await a.click('[data-testid=menu-settings]'); await a.waitForURL(u => new URL(u).pathname === '/settings/agents')
  ok('its Settings opens Settings')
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
  expect(JSON.stringify(await groups(r)) === JSON.stringify(['You: Profile and appearance', 'Agents: Agents', 'Projects: Checkout app, New project', 'People: People, Services']),
    'Rosa’s list: ' + (await groups(r)).join(' · '))
  await r.goto(`${cw.BASE}/settings/audit`); await r.waitForSelector('[data-testid=settings-page-title]:has-text("Only admins see this")')
  ok('Rosa, at Audit’s address, is told only admins see it')
  await openSettings(r, 'agents'); await shot(r, 'rosa-agents-dark')

  // --- 10. an agent's page: what it may do, project by project ---
  await setModels(a)
  const reviewer = await api(a, 'POST', '/agents', { handle: 'reviewer', about: 'Reviews pull requests for the checkout app', instructions: 'You review code. Be concise, and say what you checked.',
    harnessCommand: 'opencode acp', placement: 'pool', image: 'cowork-sandbox-opencode:2.4.1', model: 'claude-haiku-4.5' })
  const docs = await api(r, 'POST', '/projects', { name: 'Docs site', about: 'The public docs', memberIds: [] })
  const scribeCode = (await api(r, 'POST', '/agents', { handle: 'scribe', about: 'Keeps notes from my threads', instructions: 'Keep short notes.', harnessCommand: 'opencode acp', agentFolder: '/home/rosa/notes' })).body.code
  const enrolled = await fetch(`${cw.BASE}/api/runner/enrol`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: scribeCode, host: 'rosa-laptop' }) })
  expect(reviewer.status === 200 && docs.status === 200 && enrolled.ok, `Alex made the team agent @reviewer, Rosa made Docs site (Rosa leads it) and Rosa's own @scribe on rosa-laptop`)
  await openAgent(a, 'reviewer')
  expect(path(a) === '/settings/agents/reviewer' && await a.getAttribute('[data-testid=settings-nav] [data-section=agents]', 'aria-current') === 'page'
    && clean(await a.textContent('[data-testid=agent-kind]')).startsWith('Team agent · Reviews pull requests for the checkout app'),
    'Alex opens @reviewer from Agents: its page, under Agents, says it’s a team agent and what it’s for')
  const tabs = await a.$$eval('[role=tablist] [role=tab]', els => els.map(e => e.textContent.trim()))
  expect(JSON.stringify(tabs) === JSON.stringify(['What it may do', 'Where it runs', 'Who it is', 'Activity']) && await a.getAttribute('[data-tab=access]', 'aria-selected') === 'true',
    'its tabs: ' + tabs.join(', ') + ', What it may do first')
  expect(clean(await a.textContent('[data-testid=agent-everywhere] [data-perm=models]')).includes('claude-haiku-4.5') && await a.$('[data-project="Checkout app"][data-enabled=false]') !== null,
    'an Everywhere card (its model through the gateway), and Checkout app, which it isn’t in yet')
  await a.click('[data-project="Checkout app"] [data-testid=enable-in-project]')
  await a.waitForSelector('[data-project="Checkout app"][data-enabled=true] [data-testid=boundary]')
  const sees = clean(await a.textContent('[data-project="Checkout app"] [data-line=asks]'))
  expect(cw.sql(`select takes_work_from from project_agents where project_id=${projectId} and agent_id=${reviewer.body.agentId ?? reviewer.body.id}`)[0]?.[0] === 'members' && sees.startsWith('Whoever started the thread; Alex'),
    `"Enable in Checkout app" enables it there, and its card says what it may do, from its boundary: asks go to "${sees}"`)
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
    await leaveSettings(a)
  }
  await a.setViewportSize(DESKTOP)
} catch (e) {
  failed = true
  console.error(e.message)
  console.error('server log:\n' + cw.tail(cw.server, 30))
} finally {
  await browser.close()
  await cw.stop()
}
process.exit(failed ? 1 : 0)
