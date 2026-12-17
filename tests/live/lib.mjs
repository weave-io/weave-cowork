// Shared helpers for the live checks (Playwright against a scratch server). Run with:
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 BASE=http://127.0.0.1:5881 node tests/live/phase1.mjs
import { homedir } from 'node:os'
import { execFileSync } from 'node:child_process'
// Playwright: PLAYWRIGHT_MODULE (the path of its index.mjs), else wherever node finds it, else the dev machine's install (see AGENTS.md)
const { chromium } = await (async () => {
  for (const m of [process.env.PLAYWRIGHT_MODULE, 'playwright', `${homedir()}/source/crumb/node_modules/playwright/index.mjs`].filter(Boolean)) { try { return await import(m) } catch { /* next */ } }
  throw new Error('Playwright not found: install it, or set PLAYWRIGHT_MODULE to its index.mjs')
})()
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, rmSync, existsSync, symlinkSync } from 'node:fs'
export const BASE = process.env.BASE ?? 'http://127.0.0.1:5881'
export const SHOTS = process.env.SHOTS_DIR ? process.env.SHOTS_DIR.replace(/\/?$/, '/') : new URL('../../docs/screens/', import.meta.url).pathname
export const TIMEOUT = 20000
/** The sandbox image the live checks' team agents run (decided 25 Nov 2026): never cowork-sandbox-opencode:2.4.1, the tag the user's
 *  trial pool runs, which only its owner rebuilds. Build this one with TAG=cowork-sandbox-opencode:2.4.1-b9 deploy/sandbox/build.sh. */
export const SANDBOX_IMAGE = process.env.COWORK_SANDBOX_IMAGE || 'cowork-sandbox-opencode:2.4.1-b9'
/** The Chromium Playwright drives, for a runner's Preview actions (COWORK_CHROMIUM), where none is on PATH. */
export const chromiumPath = () => process.env.CHROME ?? chromium.executablePath()
export async function launch(extraArgs = []) {
  await ensureDex()
  // HEADED=1: windows a person can use (a check against a real service someone signs in to)
  return chromium.launch({ headless: !process.env.HEADED, executablePath: process.env.CHROME, args: ['--no-sandbox', ...extraArgs] })
}
export async function person(browser, opts = {}) {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 860 }, colorScheme: 'light', ...opts })
  const page = await ctx.newPage()
  page.setDefaultTimeout(TIMEOUT)
  page.on('pageerror', e => console.log('PAGE ERROR', e.message))
  return { ctx, page }
}
let n = 0
export const ok = (msg) => console.log(`✓ ${++n}. ${msg}`)
export function expect(cond, msg) { if (!cond) throw new Error('FAILED: ' + msg); ok(msg) }

/** A scratch home for a real runner and a real harness (OpenCode 2), made fresh for each run and deleted at its end, so nothing carries between
 *  runs: not the runner's saved agents and sessions (a stale agent would reconnect to an old server), nor OpenCode's own data (a remembered
 *  "always allow" would stop the permission ask). The config makes the harness ask before shell commands and edits. Credentials come from the environment. */
/** The harness's sign-in and model. OpenCode's free models each have a usage limit (on 25 Nov 2026 all of them had reached it), so when
 *  the person's own OpenCode sign-in has GitHub Copilot, the checks use it by default (the user agreed, 25 Nov 2026): the sign-in is linked,
 *  never copied, and the model is github-copilot/claude-haiku-4.5. OPENCODE_MODEL picks another model; OPENCODE_SIGN_IN=none uses the free
 *  models with no sign-in; OPENCODE_SIGN_IN=link links the sign-in whatever it holds. */
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const hasCopilot = (() => { try { return 'github-copilot' in JSON.parse(readFileSync(SIGN_IN, 'utf8')) } catch { return false } })()
const LINK_SIGN_IN = process.env.OPENCODE_SIGN_IN === 'link' || (process.env.OPENCODE_SIGN_IN !== 'none' && hasCopilot)
const MODEL_ID = process.env.OPENCODE_MODEL || (process.env.OPENCODE_SIGN_IN !== 'none' && hasCopilot ? 'github-copilot/claude-haiku-4.5' : '')
export const MODEL = MODEL_ID ? { model: MODEL_ID } : {}
export function freshHarnessHome(prefix) {
  const root = `${homedir()}/.cache/cowork-tmp`
  mkdirSync(root, { recursive: true })
  const dir = mkdtempSync(`${root}/${prefix}-`)
  for (const d of ['home', 'config/opencode', 'config/cowork-runner', 'data', 'state', 'cache']) mkdirSync(`${dir}/${d}`, { recursive: true })
  writeFileSync(`${dir}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { bash: 'ask', edit: 'ask' }, ...MODEL }))
  // The person's own OpenCode sign-in is linked (never copied) into the scratch data folder as the runner's own sign-in (see MODEL above).
  // The cleanup removes the link, not what it points to.
  if (LINK_SIGN_IN && existsSync(SIGN_IN)) { mkdirSync(`${dir}/data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${dir}/data/opencode/auth.json`) }
  const env = { ...process.env, HOME: `${dir}/home`, XDG_CONFIG_HOME: `${dir}/config`, XDG_DATA_HOME: `${dir}/data`, XDG_STATE_HOME: `${dir}/state`, XDG_CACHE_HOME: `${dir}/cache` }
  return { dir, env, cleanup: () => rmSync(dir, { recursive: true, force: true }) }
}

/** Sign-in: CoWork has no passwords (brief 11), so the live checks sign people in through a real OpenID Connect provider, Dex, run in podman (or DEX_RUNTIME)
 *  on the host network at 127.0.0.1:5556 and left running between checks (stop it with `podman stop cowork-live-dex`). Its users are the
 *  invented people of the checks (alex, rosa, sam, jo, priya for the showcase, and lee, who is never invited), all with the password "password" (Dex's own
 *  example hash): they are Dex's users, not CoWork's. A server under check is started with SSO_ENV; for phase1, 2 and 4, which use a
 *  server you start yourself, start it with these variables too. */
export const DEX_ISSUER = 'http://127.0.0.1:5556/dex'
export const SSO_ENV = { COWORK_OIDC__AUTHORITY: DEX_ISSUER, COWORK_OIDC__CLIENTID: 'cowork-live', COWORK_OIDC__CLIENTSECRET: 'cowork-live-secret' }
export const DEX_IMAGE = 'ghcr.io/dexidp/dex:v2.44.0'
// podman on the dev machine; CI's runners have docker (DEX_RUNTIME=docker). Same arguments for both.
const DEX_RUNTIME = process.env.DEX_RUNTIME || 'podman'
const DEX_PEOPLE = ['alex', 'rosa', 'sam', 'jo', 'lee', 'priya']
const dexUp = async () => { try { return (await fetch(`${DEX_ISSUER}/.well-known/openid-configuration`)).ok } catch { return false } }
export async function ensureDex() {
  // DEX_EXTERNAL=1: a provider someone else started answers at DEX_ISSUER with Dex's sign-in form (a machine without podman), used as it is
  if (process.env.DEX_EXTERNAL) { if (await dexUp()) return; throw new Error(`DEX_EXTERNAL is set but nothing answers at ${DEX_ISSUER}`) }
  const dir = `${homedir()}/.cache/cowork-tmp/dex`
  mkdirSync(dir, { recursive: true })
  const redirects = []
  for (let port = 5880; port <= 5889; port++) for (const host of ['127.0.0.1', 'localhost']) redirects.push(`http://${host}:${port}/signin-oidc`)
  const config = [
    `issuer: ${DEX_ISSUER}`,
    'storage: { type: memory }',
    'web: { http: 127.0.0.1:5556 }',
    'oauth2: { skipApprovalScreen: true }',
    'enablePasswordDB: true',
    'staticClients:',
    `  - { id: ${SSO_ENV.COWORK_OIDC__CLIENTID}, secret: ${SSO_ENV.COWORK_OIDC__CLIENTSECRET}, name: CoWork, redirectURIs: [${redirects.map(r => `'${r}'`).join(', ')}] }`,
    'staticPasswords:',
    ...DEX_PEOPLE.map((h, i) => `  - { email: '${h}@lumen.example', hash: '$2a$10$2b2cU8CPhOTaGrs1HRQuAueS7JTT5ZHsHSzYiFPm1leZck7Mc8T4W', username: '${h}', userID: '0000000${i}-dex-${h}' }`),
  ].join('\n') + '\n'
  // a Dex already running with this config is used as it is; one started with an older config (fewer people) is restarted
  const running = existsSync(`${dir}/config.yaml`) ? readFileSync(`${dir}/config.yaml`, 'utf8') : null
  if (await dexUp()) {
    if (running === config) return
    try { execFileSync(DEX_RUNTIME, ['stop', '-t', '2', 'cowork-live-dex'], { stdio: 'ignore' }) } catch { /* not ours, or gone */ }
    for (const t0 = Date.now(); await dexUp(); ) { if (Date.now() - t0 > 15000) throw new Error('an older Dex is still answering on 127.0.0.1:5556'); await new Promise(r => setTimeout(r, 250)) }
  }
  writeFileSync(`${dir}/config.yaml`, config)
  execFileSync(DEX_RUNTIME, ['run', '-d', '--rm', '--name', 'cowork-live-dex', '--network', 'host', '-v', `${dir}/config.yaml:/etc/dex/config.yaml:ro,Z`, DEX_IMAGE, 'dex', 'serve', '/etc/dex/config.yaml'], { stdio: 'ignore' })
  for (const t0 = Date.now(); !(await dexUp()); ) { if (Date.now() - t0 > 30000) throw new Error('Dex did not start'); await new Promise(r => setTimeout(r, 250)) }
}
/** At Dex's sign-in page: sign in as one of its users. */
export async function atDex(page, handle) {
  await page.waitForURL(u => u.toString().startsWith(DEX_ISSUER))
  await page.fill('input[name=login]', `${handle}@lumen.example`); await page.fill('input[name=password]', 'password')
  await page.click('#submit-login')
}
/** The first person sets the server up: names it, signs in with single sign-on, chooses a handle. */
export async function setUp(page, handle = 'alex', name = 'Alex', server = 'Lumen Labs') {
  await page.fill('[name=serverName]', server); await page.click('[data-testid=sso-continue]')
  await atDex(page, handle)
  await page.waitForSelector('[data-testid=finish-form]')
  await page.fill('[name=handle]', handle); await page.fill('[name=displayName]', name); await page.click('button[type=submit]')
  await page.waitForSelector('[data-channel=general]')
}
/** On an invite link: sign in with single sign-on and join with a handle and display name. */
export async function ssoJoin(page, handle, name) {
  await page.click('[data-testid=sso-continue]')
  await atDex(page, handle)
  await page.waitForSelector('[data-testid=finish-form]')
  await page.fill('[name=handle]', handle); await page.fill('[name=displayName]', name); await page.click('button[type=submit]')
}
/** What a thread's ⋯ menu says about it ("Started by Rosa Delgado", "Used 8,768 tokens"), read by opening the menu in `scope` and closing it. */
export async function threadMenuText(page, scope) {
  await page.click(`${scope} [data-testid=thread-more]`)
  await page.waitForSelector('[role=menu]')
  const text = (await page.textContent('[role=menu]')).replace(/\s+/g, ' ').trim()
  await page.keyboard.press('Escape'); await page.waitForSelector('[role=menu]', { state: 'detached' })
  return text
}
/** On the sign-in screen: a member signs in with single sign-on. */
export async function ssoSignIn(page, handle) {
  await page.click('[data-testid=sso-continue]')
  await atDex(page, handle)
}

/** Settings › <section> (docs/build/settings.md): through the rail's Settings, then the section in Settings' list; on a phone, through the menu first.
 *  `section` is the list's name for it: profile, agents, where-agents-run, models, new-project, people, services, connections, canvas-packages,
 *  general, updates, audit, or project-<id>. Escape (or "← <server name>") goes back to where the page was. */
export async function openSettings(page, section) {
  // a phone, on a section: back to its list first (from an agent's page that's Agents, then the list)
  while (await page.isVisible('[data-testid=settings-list-back]')) {
    const from = page.url(); await page.click('[data-testid=settings-list-back]'); await page.waitForURL(u => u.href !== from)
  }
  if (!(await page.$('[data-testid=settings-nav]'))) {
    if (!(await page.isVisible('[data-testid=rail-settings]')) && await page.isVisible('[data-testid=phone-menu]')) await page.click('[data-testid=phone-menu]')
    await page.click('[data-testid=rail-settings]')
  }
  await page.click(`[data-testid=settings-nav] [data-section="${section}"]`)
  const path = section.startsWith('project-') ? `/settings/projects/${section.slice(8)}` : `/settings/${section}`
  await page.waitForURL(u => new URL(u).pathname === path)
  await page.waitForSelector('[data-testid=settings-page], [data-testid=project-settings-page]')
}
/** An agent's page in Settings (Agents, then its row), on one of its tabs: access (What it may do, the first), where, profile (Who it is) or activity. */
export async function openAgent(page, handle, tab = 'access') {
  await openSettings(page, 'agents')
  await page.click(`[data-testid=agents-list] [data-agent="${handle}"] [data-testid=open-agent]`)
  await page.waitForURL(u => new URL(u).pathname === `/settings/agents/${handle}`)
  if (tab !== 'access') await page.click(`[role=tablist] [data-tab=${tab}]`)
  await page.waitForSelector(`[role=tab][data-tab=${tab}][aria-selected=true]`)
}
/** Out of Settings, back to where the page was before it. A dialog that is still closing over the page (Add an agent waits for the server
 *  before it goes) closes first. */
export async function leaveSettings(page) {
  await page.waitForSelector('[role=dialog]', { state: 'detached' })
  await page.click('[data-testid=settings-back]')
  await page.waitForURL(u => !new URL(u).pathname.startsWith('/settings'))
  await page.waitForSelector('[data-testid=settings-nav]', { state: 'detached' })
}

/** Settings › Models for a check: the one provider as the screen before there were several set it (PUT /api/settings/models, kept as an
 *  alias), by default your Copilot plan on this machine, which the dev machine is signed in to (copilot-on-this-machine.mjs adds it as a person does). */
export async function setModels(page, body = { kind: 'github-copilot' }) {
  const status = await page.evaluate(async b => (await fetch('/api/settings/models', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(b) })).status, body)
  if (status !== 200) throw new Error(`FAILED: setting the model provider answered ${status}`)
}
/** New agent's "Your own image" harness (a harness command and an image, as before profiles), on its Where it runs step: pass newAgent() { image }.
 *  Kept for checks that click through Where it runs themselves. */
export async function ownImage(page, image) {
  await page.click('[data-testid=harness-own-image]')
  await page.fill('[name=image]', image)
}

/** Settings › Agents › New agent (/settings/agents/new), step by step as a person does it, then out of Settings again (stay: true stays on "is
 *  ready"). Starts from the server menu's New agent, or from Settings › Agents when the page is in Settings.
 *  - kind 'personal': { handle, about, instructions, harness, folder, machine (a host of yours that's connected), takesWorkFrom ('owner' |
 *    'members'), channels (names outside projects), projects (names), connect(command) } — connect starts the runner with the command New
 *    agent shows (its code is the last word); newAgent waits until it's connected. Without connect, it returns on "Connect @<handle>".
 *  - kind 'team': { handle, about, instructions, profile ('opencode-2.4.1' | 'claude-code' | 'own-image'), image (own image), provider (its name),
 *    model, projects (names) } — a pool must be online and a project picked, or New agent won't create it.
 *  - onStep(name): called on each step as it opens ('Kind', 'Who it is', 'Where it runs', 'Models', 'What it may do', 'Review'), for checks and
 *    screenshots along the way.
 *  Returns { handle, command } (command: a personal agent's enrol command). */
export async function newAgent(page, o) {
  if (await page.$('[data-testid=settings-nav]')) { await openSettings(page, 'agents'); await page.click('[data-testid=settings-new-agent]') }
  else { await page.click('[data-testid=server-menu]'); await page.click('[data-testid=menu-invite-agent]') }
  await page.waitForURL(u => new URL(u).pathname === '/settings/agents/new')
  const step = async name => { await page.waitForSelector(`[data-current="${name}"]`); if (o.onStep) await o.onStep(name) }
  const next = () => page.click('[data-testid=new-agent-next]')
  await step('Kind'); await page.click(`[data-testid=new-agent] [data-kind=${o.kind}]`); await next()
  await step('Who it is')
  await page.fill('[name=handle]', o.handle)
  if (o.about) await page.fill('[name=about]', o.about)
  if (o.instructions) await page.fill('[name=instructions]', o.instructions)
  await next()
  await step('Where it runs')
  if (o.kind === 'team') {
    const profile = o.profile ?? (o.image ? 'own-image' : 'opencode-2.4.1')
    await page.click(`[data-testid="harness-${profile}"]`)
    if (profile === 'own-image') { if (o.image) await page.fill('[name=image]', o.image); if (o.harness) await page.fill('[name=harness]', o.harness) }
    await page.waitForSelector('[data-testid=pools-online]')
    await next()
    await step('Models')
    if (o.provider) await page.click(`[role=radio][data-provider="${o.provider}"]`)
    if (o.model) {
      // the provider's list when it has one (the model asked for, when the list has it), else the model typed
      if (await page.$('[data-testid=model]')) {
        await page.click('[data-testid=model]'); await page.waitForSelector('[role=option]')
        const listed = page.locator(`[role=option]:has-text("${o.model}")`)
        if (await listed.count()) await listed.first().click(); else await page.keyboard.press('Escape')
      } else await page.fill('[name=model]', o.model)
    }
    await next()
  } else {
    if (o.machine) await page.click(`[data-machine="${o.machine}"]`)
    if (o.harness) await page.fill('[name=harness]', o.harness)
    await page.fill('[name=agentFolder]', o.folder)
    await next()
  }
  await step('What it may do')
  if (o.takesWorkFrom) await page.click(`[data-from=${o.takesWorkFrom}]`)
  for (const p of o.projects ?? []) {
    const sw = `[data-project="${p}"] [role=switch]`
    await page.waitForSelector(sw)
    if (await page.getAttribute(sw, 'aria-checked') !== 'true') await page.click(sw)
  }
  for (const c of o.channels ?? []) await page.check(`[data-pick="${c}"]`)
  await next()
  await step('Review')
  await page.click('[data-testid=create-agent]')
  let command = null
  if (o.kind !== 'team') {
    await page.waitForSelector('[data-testid=runner-command]')
    command = (await page.textContent('[data-testid=runner-command]')).trim()
    if (!o.connect) return { handle: o.handle, command }         // nothing will connect: "Connect @<handle>" stays on screen
    await o.connect(command)
  }
  await page.waitForSelector(`[data-testid=agent-ready][data-handle="${o.handle}"]`, { timeout: o.kind === 'team' ? TIMEOUT : 60000 })
  if (!o.stay) await leaveSettings(page)
  return { handle: o.handle, command }
}
