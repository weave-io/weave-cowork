// What the access-on-demand live checks start from (access-asks.mjs, git-on-demand.mjs): a real server, the GitHub stand-in
// (github-standin.mjs) with lumen-labs' repositories, Dex for sign-in, a real pool (`cowork-runner pool`, rootless podman under gVisor) and the
// sandbox image with real OpenCode 2.4.1 (its model through the gateway: GitHub Copilot signed in on this machine). Alex (admin, lead of
// Checkout app), Rosa and Sam (contributors) in three browsers. Alex connects lumen-labs on GitHub through the stand-in, and makes builder,
// a team agent (or `agent`), in Checkout app, a project with no repository (unless `folder` gives it one): its threads start with an empty workspace. With `linear`, Alex also connects
// the company's Linear through the Linear stand-in (linear-standin.mjs): CoWork's OAuth application installed in the workspace, as itself.
// LINEAR=real connects the real Linear (docs/connections-linear.md): in a window with HEADED=1, otherwise by pasting the callback
// (connect-by-paste.mjs). PASTE=1 takes the paste route with the stand-in too (paste-callback-standin.mjs plays the person).
//
// The image: SANDBOX_IMAGE (lib.mjs) unless COWORK_SANDBOX_IMAGE says otherwise; build one with this checkout's runner:
//   TAG=cowork-sandbox-opencode:aod CTX=$HOME/.cache/cowork-aod-sandbox-build deploy/sandbox/build.sh
import { launch, person, ok, setUp, ssoJoin, SSO_ENV, SANDBOX_IMAGE } from './lib.mjs'
import { startGitHubStandIn, seedRepository } from './github-standin.mjs'
import { connectByPaste } from './connect-by-paste.mjs'
import { startLinearStandIn, CLIENT_ID as LINEAR_CLIENT_ID, CLIENT_SECRET as LINEAR_CLIENT_SECRET } from './linear-standin.mjs'
import { spawn, execFileSync } from 'node:child_process'
import { rmSync, mkdirSync, readFileSync } from 'node:fs'

export const REFUNDS_TS = '// A refund rounds the total once, not each line.\nexport function refundTotal(lines: number[]): number {\n  return Math.round(lines.reduce((a, b) => a + b, 0) * 100) / 100\n}\n'

export async function lumenLabsWorld({ dir, port, shots, instructions, linear: withLinear = false, agent = 'builder', about = 'Fixes things in the code', env = {}, folder = { kind: 'none' }, repo = process.env.REPO ?? new URL('../../', import.meta.url).pathname.replace(/\/$/, '') }) {
  const BASE = `http://127.0.0.1:${port}`
  const DB = `${dir}/data/cowork.db`
  const config = process.env.CONFIGURATION ?? 'Release'
  rmSync(dir, { recursive: true, force: true }); mkdirSync(`${dir}/data`, { recursive: true }); mkdirSync(shots, { recursive: true })
  const sql = (q) => JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString())
  const until = async (what, probe, ms = 60000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 250)) } }
  const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
  const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
  const image = process.env.COWORK_SANDBOX_IMAGE || SANDBOX_IMAGE

  // the stand-in GitHub: lumen-labs with checkout-app (the refunds bug), payments-api and design-notes. GITHUB=real: the real GitHub, with the
  // test organisation and app the user made (docs/connections-github.md), and no stand-in
  const real = process.env.GITHUB === 'real'
  const github = real
    ? { url: 'https://github.com', log: null, close: async () => {} }
    : await startGitHubStandIn({ dir: `${dir}/github`, setupUrl: `${BASE}/api/connections/callback` })
  if (!real) {
    seedRepository(`${dir}/github`, 'checkout-app', { 'README.md': '# checkout-app\n\nCart, payment and refunds for the Lumen Labs web shop.\n', 'src/refunds.ts': REFUNDS_TS })
    seedRepository(`${dir}/github`, 'payments-api', { 'README.md': '# payments-api\n' })
    seedRepository(`${dir}/github`, 'design-notes', { 'README.md': '# design-notes\n' })
  }
  const org = real ? process.env.GITHUB_ORG : 'lumen-labs'
  // the stand-in Linear (LINEAR=real: the real Linear, with the workspace and application the user made, docs/connections-linear.md)
  const realLinear = process.env.LINEAR === 'real'
  const linear = !withLinear ? null : realLinear ? { url: 'https://linear.app', log: null, comments: null, close: async () => {} } : await startLinearStandIn()
  const linearEnv = !linear || realLinear ? {} : { COWORK_CONNECTIONPACKAGES__LINEAR__ORIGIN: linear.url }

  const server = spawn('dotnet', [`${repo}/src/CoWork.Server/bin/${config}/net10.0/CoWork.Server.dll`], {
    cwd: `${repo}/src/CoWork.Server`, detached: true, stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE, ...(real ? {} : { COWORK_GITHUB__APIURL: github.url, COWORK_GITHUB__WEBURL: github.url }), ...linearEnv, ...env },
  })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  let pool = null
  const startPool = (args) => {
    const p = spawn('dotnet', [`${repo}/src/CoWork.Runner/bin/${config}/net10.0/cowork-runner.dll`, ...args], { env: { ...process.env, COWORK_RUNNER_CONFIG: `${dir}/pool/config`, COWORK_RUNNER_DATA: `${dir}/pool/data` }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
    p.log = ''; p.stdout.on('data', d => { p.log += d; process.stdout.write('  [pool] ' + d) }); p.stderr.on('data', d => { p.log += d; process.stdout.write('  [pool!] ' + d) })
    return p
  }

  const browser = await launch()
  const A = await person(browser), R = await person(browser), S = await person(browser)
  const a = A.page, r = R.page, s = S.page
  const api = (page, method, path, body) => page.evaluate(async ([m, p, b]) => {
    const res = await fetch('/api' + p, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) })
    const text = await res.text(); if (!res.ok) throw new Error(`${m} ${p}: ${res.status} ${text}`); return text ? JSON.parse(text) : null
  }, [method, path, body])
  const snap = async (p, name) => {
    for (const theme of ['dark', 'light']) { await p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme); await p.waitForTimeout(400); await p.screenshot({ path: `${shots}${name}-${theme}.png` }) }
  }
  // Alex adds a pool and starts it on this machine (the world's pool from now on: cleanup stops it and removes what it labelled)
  const enrolPool = async () => {
    const { command } = await api(a, 'POST', '/pools', {})
    pool = startPool([...command.split(' ').slice(1), '--host', 'build-02'])
    await until('the pool to connect', () => /labels cowork\.pool=(\S+);/.test(pool.log), 60000)
  }
  const cleanup = async () => {
    await stopGroup(pool); await stopGroup(server); await browser.close(); await github.close(); await linear?.close()
    const key = pool && /labels cowork\.pool=(\S+);/.exec(pool.log)?.[1]
    if (key) {
      await new Promise(r => setTimeout(r, 3000))
      for (const id of podman('ps', '-aq', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('rm', '-f', id)
      for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
      console.log(`removed every container and volume labelled cowork.pool=${key}`)
    }
  }

  try {
    await until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 30000)
    await a.goto(BASE); await setUp(a)
    for (const [pg, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
      const { code } = await api(a, 'POST', '/invites', {})
      await pg.goto(`${BASE}/invite/${code}`); await ssoJoin(pg, handle, name); await pg.waitForSelector('[data-channel=general]')
    }
    // the company's GitHub: CoWork's app set up and installed on lumen-labs through the stand-in's install page. On the real GitHub the app is
    // already installed (GITHUB_INSTALLATION_ID): CoWork's connect callback is given that installation, and checks it with GitHub.
    if (real) {
      await api(a, 'PUT', '/connections/kinds/github', { settings: { appId: process.env.GITHUB_APP_ID, appName: process.env.GITHUB_APP_NAME }, secret: readFileSync(process.env.GITHUB_APP_KEY, 'utf8') })
      const to = await a.request.get(`${BASE}/api/connections/github/authorize`, { maxRedirects: 0 })
      const state = new URL(to.headers().location).searchParams.get('state')
      await a.goto(`${BASE}/api/connections/callback?installation_id=${process.env.GITHUB_INSTALLATION_ID}&setup_action=install&state=${encodeURIComponent(state)}`)
    } else {
      await api(a, 'PUT', '/connections/kinds/github', { settings: { appId: '4242', appName: 'cowork-lumen' }, secret: readFileSync(`${dir}/github/app.pem`, 'utf8') })
      await a.goto(`${BASE}/api/connections/github/authorize`); await a.click('#install')
    }
    await a.waitForSelector('[data-testid=connection-added]'); await a.keyboard.press('Escape')
    if (linear) {
      // the company's Linear: CoWork's OAuth application, installed in the workspace on Linear's authorize page, acting as itself
      await api(a, 'PUT', '/connections/kinds/linear', { settings: { clientId: realLinear ? process.env.LINEAR_CLIENT_ID : LINEAR_CLIENT_ID }, secret: realLinear ? process.env.LINEAR_CLIENT_SECRET : LINEAR_CLIENT_SECRET })
      // with no window a person can use (the real Linear without HEADED=1, or PASTE=1 with the stand-in), the paste route: connect-by-paste.mjs
      if ((realLinear && !process.env.HEADED) || process.env.PASTE) await connectByPaste(a, BASE, 'linear')
      else {
        await a.goto(`${BASE}/api/connections/linear/authorize`)
        if (realLinear) { console.log(`  Authorize CoWork in the Linear window (${a.url()}) …`); await a.waitForURL(u => u.toString().startsWith(BASE), { timeout: 300000 }) }
        else await a.click('#install')
      }
      await a.waitForSelector('[data-testid=connection-added]:has-text("Linear is connected")')
      await snap(a, 'connections-linear')                  // the Connections dialog: Linear's package kind, its account and teams read through its MCP server
      await a.keyboard.press('Escape')
    }
    // a pool under gVisor, Copilot through the gateway, builder the team agent
    await enrolPool()
    await api(a, 'PUT', '/settings/models', { kind: 'github-copilot' })
    const { agentId } = await api(a, 'POST', '/agents', { handle: agent, about, instructions, harnessCommand: 'opencode acp', placement: 'pool', image, model: 'claude-haiku-4.5' })
    const rosaId = sql("select id from members where handle='rosa'")[0][0], samId = sql("select id from members where handle='sam'")[0][0]
    const project = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and refunds', memberIds: [rosaId, samId], folder, channels: [{ name: 'checkout-app', kind: 'text' }] })
    await api(a, 'PUT', `/projects/${project.id}/agents/${agentId}`, { takesWorkFrom: 'members' })
    const channelId = sql("select id from channels where name='checkout-app'")[0][0]
    ok(`Alex connected lumen-labs on GitHub${linear ? ' and the Lumen Labs workspace on Linear' : ''} (the stand-ins); a pool under gVisor; builder (a team agent) in Checkout app, which has ${folder.kind === 'repository' ? `the repository ${folder.name}` : 'no repository'}`)
    return { BASE, sql, until, a, r, s, A, R, S, browser, api, snap, github, real, org, linear, realLinear, podman, server, pool: () => pool, enrolPool, stopGroup, channelId, projectId: project.id, agentId, cleanup }
  } catch (e) { console.error(server.log.slice(-3000)); await cleanup(); throw e }
}
