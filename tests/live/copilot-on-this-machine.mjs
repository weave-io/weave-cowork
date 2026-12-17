// Live check: your Copilot plan, on this machine (decided 17 December 2026, 1A 2A; mockups/cowork/copilot-on-this-machine.html). Starts its own
// server (default port 5886) with Dex for sign-in, a REAL pool on this machine (rootless podman, gVisor) and REAL OpenCode 2.4.1 in its sandbox.
// Alex (admin) and Rosa are on the server, so it has two people. In New agent › Models, with no provider yet, Alex picks "Your Copilot plan,
// on this machine": the server's machine isn't signed in yet, and it says how; once it is, Check again says whose plan it is, and Check and add
// adds it with no key. Settings › Models checks it like any provider, with a "<login>'s own plan" pill; People tells Alex whose plan the team
// agents use. Rosa asks the team agent in #checkout-app, and it answers through the gateway on that plan.
//   node tests/live/copilot-on-this-machine.mjs                  the REAL sign-in: this machine's OpenCode Copilot sign-in, linked (never copied)
//   COPILOT=standin node tests/live/copilot-on-this-machine.mjs  a stand-in for GitHub and Copilot (alex-lumen, Copilot Business): screenshots
// Screenshots go to docs/screens/model-providers/ with the stand-in, and to ~/.cache/cw-cop/shots/ with the real sign-in (they show a real
// login, so they stay on this machine). COWORK_SANDBOX_IMAGE names the sandbox image (build it with deploy/sandbox/build.sh).
import { launch, person, expect, ok, SANDBOX_IMAGE, setUp, ssoJoin, SSO_ENV, openSettings, leaveSettings, newAgent } from './lib.mjs'
import { startCopilotStandIn } from './copilot-standin.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync, readFileSync, symlinkSync, existsSync } from 'node:fs'

const HOME = homedir()
const STANDIN = process.env.COPILOT === 'standin'
const PORT = process.env.PORT ?? '5886'
const BASE = `http://127.0.0.1:${PORT}`
const REPO = new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
const DIR = `${HOME}/.cache/cw-cop`                    // short: the pool's sandbox sockets live under it
const DB = `${DIR}/data/cowork.db`
const SHOTS = process.env.SHOTS_DIR ?? (STANDIN ? `${REPO}/docs/screens/model-providers/` : `${DIR}-shots/`)
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/Debug/net10.0/cowork-runner.dll`
const IMAGE = SANDBOX_IMAGE
const LONG = 240000
const REAL_SIGN_IN = `${HOME}/.local/share/opencode/auth.json`
const AUTH = `${DIR}/machine/opencode-auth.json`      // where the server's machine keeps OpenCode's sign-in (COWORK_COPILOT_AUTH): nothing yet
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(`${DIR}/machine`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 200)) } }
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
const git = (cwd, ...args) => execFileSync('git', args, { cwd, env: { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' } }).toString().trim()

if (!podman('images', '-q', IMAGE)) { console.log(`FAILED: the image ${IMAGE} isn't built here. Run TAG=${IMAGE} deploy/sandbox/build.sh first.`); process.exit(1) }
if (!STANDIN && !(() => { try { return JSON.parse(readFileSync(REAL_SIGN_IN, 'utf8'))['github-copilot'] } catch { return null } })()) {
  console.log('FAILED: this machine has no GitHub Copilot sign-in in OpenCode (opencode auth login); use COPILOT=standin.'); process.exit(1)
}
const standIn = STANDIN ? await startCopilotStandIn(AUTH) : null
/** The server's machine signs in to GitHub Copilot: the stand-in's sign-in, or a link to this machine's real one (never a copy). */
const signInTheMachine = () => standIn ? standIn.signIn() : symlinkSync(REAL_SIGN_IN, AUTH)

// the invented repository: a bare checkout-app with src/tax.ts on main
const seed = `${DIR}/seed`; mkdirSync(`${seed}/src`, { recursive: true })
git(seed, 'init', '-q', '-b', 'main')
writeFileSync(`${seed}/src/tax.ts`, '// Tax for one order line, in euros.\nexport function roundTax(amount: number): number {\n  return Math.round(amount * 100) / 100\n}\n')
git(seed, 'add', '.'); git(seed, 'commit', '-q', '-m', 'Tax')
const BARE = `${DIR}/git/checkout-app.git`
git(DIR, 'clone', '-q', '--bare', seed, BARE)

let server = null, pool = null, poolKey = null
function startServer() {
  const env = { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE, COWORK_LIBRARY__VECTORS: 'off', COWORK_COPILOT_AUTH: AUTH, ...(standIn ? { COWORK_COPILOT_GITHUB_API: standIn.url } : {}) }
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
}
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
function startPool(args) {
  const env = { ...process.env, COWORK_RUNNER_CONFIG: `${DIR}/pool/config`, COWORK_RUNNER_DATA: `${DIR}/pool/data` }
  const p = spawn('dotnet', [RUNNER, ...args], { env, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  p.log = ''; p.stdout.on('data', d => p.log += d); p.stderr.on('data', d => p.log += d)
  return p
}
function cleanupPodman(key) {
  if (!key) return
  for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
  for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
}

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const shot = async (p, name) => { await p.waitForTimeout(400); await p.screenshot({ path: SHOTS + name + '.png' }) }
const setTheme = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
const shots = async (p, name) => { for (const t of ['dark', 'light']) { await setTheme(p, t); await shot(p, `${name}-${t}`) } await setTheme(p, 'dark') }
async function join(p, handle, name) {
  const code = await a.evaluate(async () => (await (await fetch('/api/invites', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' })).json()).code)
  await p.goto(`${BASE}/invite/${code}`)
  await ssoJoin(p, handle, name)
  await p.waitForSelector('[data-channel=general]')
}

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan'); await a.waitForSelector('[data-channel=general]')
  await join(r, 'rosa', 'Rosa Delgado')
  ok('Alex (admin) set up Lumen Labs and Rosa joined: the server has two people')

  // a pool, so New agent can make a team agent; and Checkout app from the repository, with Rosa
  await openSettings(a, 'where-agents-run')
  await a.click('[data-testid=add-pool]')
  const command = clean(await a.textContent('[data-testid=pool-command]'))
  pool = startPool(command.split(' ').slice(1))
  await a.waitForSelector('[data-testid=pool-connected]', { timeout: 30000 })
  poolKey = await until('the pool to say its label', () => /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1], 10000)
  ok('pool-01 is online')
  await a.keyboard.press('Escape')
  await a.waitForSelector('[role=dialog]', { state: 'detached' })
  if (await a.$('[data-testid=settings-nav]')) await leaveSettings(a)
  await a.click('[data-testid=new-project]')
  await a.fill('[name=projectName]', 'Checkout app'); await a.fill('[name=about]', 'Cart, payment and refunds for the web shop')
  await a.click('[data-testid=start-repository]'); await a.fill('[name=repoUrl]', BARE); await a.fill('[name=branch]', 'main')
  await a.click('[data-testid=add-person]'); await a.click('[role=option]:has-text("Rosa")')
  await a.click('[data-testid=create-project]')
  await a.waitForSelector('[data-testid=project-settings-page] [data-testid=project-title]:has-text("Checkout app")')

  // New agent › Models with no provider yet: the fifth kind; the machine isn't signed in, then is; Check and add, no key (1A: two people here)
  let login = null
  await newAgent(a, {
    kind: 'team', handle: 'fixer', about: 'Fixes bugs in the checkout app', image: IMAGE, model: 'claude-haiku-4.5', projects: ['Checkout app'], provider: "Alex's Copilot",
    instructions: 'You are fixer, on the Lumen Labs checkout app. Answer in one short sentence. Read files with your read tool; never run shell commands.',
    async onStep(step) {
      if (step !== 'Models') return
      await a.click('[data-testid=add-provider]')
      await a.waitForSelector('[data-testid=inline-provider] [data-kind=github-copilot]')
      expect(clean(await a.textContent('[data-testid=inline-provider] [data-kind=github-copilot]')).startsWith('Your Copilot plan, on this machine'),
        'New agent › Models offers "Your Copilot plan, on this machine" to an admin on a server with two people (1A)')
      await a.click('[data-testid=inline-provider] [data-kind=github-copilot]')
      await a.waitForSelector('[data-testid=machine-not-signed-in]')
      expect(clean(await a.textContent('[data-testid=machine-not-signed-in]')).includes('run opencode auth login and pick GitHub Copilot, then Check again') && !(await a.$('[name=providerKey]')),
        "with the server's machine not signed in, it says to run opencode auth login there, and asks for no key")
      await shots(a, 'copilot-2-not-signed-in')
      signInTheMachine()
      await a.click('[data-testid=check-sign-in-again]')
      await a.waitForSelector('[data-testid=machine-signed-in]')
      const said = clean(await a.textContent('[data-testid=machine-signed-in]'))
      login = /as (\S+?)(?: \(|\.)/.exec(said)?.[1] ?? null
      expect(!!login && clean(await a.textContent('[data-testid=whose-plan]')).startsWith(`This is ${login}'s own plan`),
        `Check again finds the sign-in and says whose plan it is: "${STANDIN ? said : said.replace(login, '<login>')}"`)
      await a.fill('[data-testid=inline-provider] [name=providerName]', "Alex's Copilot")
      await shots(a, 'copilot-1-adding-it')
      await a.click('[data-testid=check-and-add-provider]')
      await a.waitForSelector('[role=radio][data-provider="Alex\'s Copilot"]', { timeout: 40000 })
      ok('Check and add checked it (its models, one tiny message) and added it')
      await a.click('[role=radio][data-provider="Alex\'s Copilot"]')
      await shots(a, 'copilot-3-new-agent-models')
    },
  })
  const row = sql("select kind, account, works from model_providers where name='Alex''s Copilot'")[0]
  expect(row[0] === 'github-copilot' && row[1] === login && row[2] === 1, 'stored as the kind github-copilot, checked, with whose account it is')
  expect(!sql("select group_concat(data) from events")[0][0].includes(JSON.parse(readFileSync(AUTH, 'utf8'))['github-copilot'].refresh), 'no event holds the sign-in\'s token')

  // Settings › Models: checked like any provider, "<login>'s own plan"
  await openSettings(a, 'models')
  const copilotRow = '[data-testid=model-provider][data-provider="Alex\'s Copilot"]'
  await a.waitForSelector(copilotRow)
  await a.click(`${copilotRow} [data-testid=check-provider]`)
  await until('Check again', async () => clean(await a.textContent(`${copilotRow} [data-testid=provider-meta]`)).includes('checked just now'))
  expect(clean(await a.textContent(`${copilotRow} [data-testid=provider-own-plan]`)) === `${login}'s own plan` && !!(await a.$(`${copilotRow} [data-testid=provider-works]`))
    && !clean(await a.textContent(copilotRow)).includes('only person here'), `Settings › Models: it works after Check again, with an "<login>'s own plan" pill and no "only person here"`)
  await shots(a, 'copilot-4-models')

  // People: the banner with the invite button, while a team agent uses it
  await openSettings(a, 'people')
  await a.waitForSelector('[data-testid=own-plan-banner]')
  expect(clean(await a.textContent('[data-testid=own-plan-banner]')).startsWith(`Team agents here use ${login}'s own Copilot plan (Alex's Copilot)`), 'People tells Alex whose plan the team agents use')
  await shots(a, 'copilot-5-people')
  await leaveSettings(a)

  // 2A: Rosa, who isn't whose plan it is, asks fixer, and it answers through the gateway on that plan
  await r.click('[data-channel=checkout-app]'); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', '@fixer How does roundTax in src/tax.ts round? Read the file first.')
  await r.keyboard.press('Enter')
  await r.waitForSelector('[data-testid=thread-panel]')
  const thread = await until("Rosa's thread", () => sql("select t.root_id from threads t join members m on m.id=t.started_by where m.handle='rosa'")[0]?.[0])
  await until("fixer's turn to end", () => sql(`select count(*) from events where type='TurnEnded' and stream_id='thread-${thread}'`)[0][0] >= 1, LONG)
  const answer = sql(`select group_concat(body, ' ') from posts where thread_id=${thread} and kind='text' and author_id=(select id from members where handle='fixer')`)[0][0] ?? ''
  expect(/round/i.test(answer), 'fixer answers Rosa: ' + answer.slice(0, 160))
  const usage = sql(`select json_extract(data,'$.providerId'), json_extract(data,'$.totalTokens') from events where type='ModelUsageRecorded' and stream_id='thread-${thread}'`)
  const providerId = sql("select id from model_providers where name='Alex''s Copilot'")[0][0]
  expect(usage.length > 0 && usage.every(u => u[0] === providerId), `the gateway answered every call through Alex's Copilot (${usage.length} calls)`)
  if (standIn) expect(standIn.seen.some(s => s.path === '/chat/completions'), 'and the calls reached Copilot (the stand-in)')
  await r.waitForTimeout(800)
  await shots(r, 'copilot-6-rosa-asks')
  console.log('\nAll checks of your Copilot plan, on this machine, passed.')
} catch (e) {
  console.error(e.message)
  try { await a.screenshot({ path: `${DIR}-failed-alex.png` }); await r.screenshot({ path: `${DIR}-failed-rosa.png` }) } catch { }
  if (server?.log) console.error('--- server log (tail) ---\n' + server.log.split('\n').slice(-40).join('\n'))
  if (pool?.log) console.error('--- pool log (tail) ---\n' + pool.log.split('\n').slice(-20).join('\n'))
  process.exitCode = 1
} finally {
  await browser.close()
  await stopGroup(pool); await stopGroup(server)
  try { cleanupPodman(poolKey) } catch { }
  await standIn?.close()
  if (existsSync(AUTH)) rmSync(AUTH)                    // the link (or the stand-in's file) only; the real sign-in stays where it is
}
