// Runners and pools say their version, and older ones are flagged (ideas/version-and-updates, decision 7), end to end on a scratch server.
// The demo: Alex sets the server up (an admin); Rosa and Sam join → pool-01 connects from lumen-host (a real `cowork-runner pool connect`
// from this build, under gVisor) → Alex's @reviewer connects from alex-mini (a real `cowork-runner connect` from this build) → Rosa's @notes
// connects from rosa-laptop saying an older build (2 Dec 2026, a workspace view without Preview's actions) → Sam's @helper connects from
// sam-desktop saying nothing, as a runner from before versions → Alex opens Where agents run: pool-01 and alex-mini are the same as the
// server, rosa-laptop is older (Preview's actions need a newer runner; Rosa updates cowork-runner on rosa-laptop), sam-desktop doesn't say
// its version → Rosa opens People → @notes → Activity and sees the same line about her own agent's runner → screenshots, dark and light,
// desktop and phone.
// With COWORK_SANDBOX_IMAGE (a sandbox image built from this code, deploy/sandbox/build.sh), sandboxes' runners too: Alex makes the team agent
// @researcher on that image, Rosa asks it in #checkout-app, pool-01 starts a real sandbox and its runner says its version as it connects
// (SandboxConnected) → Where agents run shows it on the sandbox's line, the same as the server. With COWORK_STALE_SANDBOX_IMAGE too (an image
// that says an older build, e.g. this code built with CoWorkCommit and CoWorkCommitDate of an older commit), @scout on it: its sandbox's line is
// older than the server, and the pool says once to update that image on lumen-host → screenshots of those lines.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/runner-versions.mjs
//   PORT (default 5884), SHOTS_DIR (default docs/screens/version-and-updates/), COWORK_CONFIGURATION (default Debug); build web/, the server
//   and the runner first. The pool's data is under ~/.cache/cw-rv-<port> (a sandbox socket's path has a length limit). The sandboxes' harness
//   uses the server's models: GitHub Copilot signed in on this machine (Server settings → Models).
import { launch, person, expect, setUp, ssoJoin, setModels } from '../live/lib.mjs'
import { scratch, REPO, until } from './scratch.mjs'
import { mkdirSync, rmSync, createWriteStream } from 'node:fs'
import { spawn, execFileSync } from 'node:child_process'
import { createRequire } from 'node:module'
import { homedir } from 'node:os'

const signalR = createRequire(import.meta.url)(`${REPO}/web/node_modules/@microsoft/signalr/dist/cjs/index.js`)
const cw = scratch('runner-versions', 5884)
const { BASE } = cw
const PORT = new URL(BASE).port
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/version-and-updates/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const RUNNER = `${REPO}/src/CoWork.Runner/bin/${process.env.COWORK_CONFIGURATION ?? 'Debug'}/net10.0/cowork-runner.dll`
const POOL_DATA = `${homedir()}/.cache/cw-rv-${PORT}`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const OLDER = 'commit=1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13; date=2026-12-02T10:00:00Z; workspace-view=2'
const IMAGE = process.env.COWORK_SANDBOX_IMAGE, STALE_IMAGE = process.env.COWORK_STALE_SANDBOX_IMAGE

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page
const PHONE = { width: 390, height: 844 }, DESKTOP = { width: 1440, height: 860 }
const shot = async (p, name) => {
  await p.waitForFunction(() => document.getAnimations().every(x => x.playState !== 'running' || x.effect?.getTiming().iterations === Infinity))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
const api = (p, method, path, body) => p.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])

/** A personal agent of whoever's on page `p`, and the one-time code its runner enrols with. */
async function anAgent(p, handle) {
  const res = await api(p, 'POST', '/agents', { handle, instructions: 'Be brief.', harnessCommand: 'opencode acp', agentFolder: '/tmp' })
  if (res.status !== 200) throw new Error(`FAILED: couldn't make @${handle}: ${JSON.stringify(res.body)}`)
  return res.body.code
}
/** A stand-in runner on `host`: enrols with the code and connects to the runner hub over a WebSocket, sending `version` as X-Cowork-Version, or
 *  no such header at all (as a runner from before versions). */
async function aStandInRunner(code, host, version) {
  const e = await fetch(`${BASE}/api/runner/enrol`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code, host }) })
  const { token } = await e.json()
  const headers = { Authorization: `Bearer ${token}`, 'X-Cowork-Host': host, ...(version ? { 'X-Cowork-Version': version } : {}) }
  const conn = new signalR.HubConnectionBuilder().withUrl(`${BASE}/hubs/runner`, { headers, transport: signalR.HttpTransportType.WebSockets, skipNegotiation: true })
    .configureLogging(signalR.LogLevel.None).build()
  await conn.start()
  return conn
}
/** A real pool from this build: `cowork-runner pool connect`, its output in a log file, stopped by its process group. */
function aRealPool(code) {
  rmSync(POOL_DATA, { recursive: true, force: true }); mkdirSync(POOL_DATA, { recursive: true })
  const log = createWriteStream(`${cw.DIR}/pool.log`)
  // its config in this run's folder, and this user's podman (its images and settings stay where they are), so it finds a sandbox image built here
  const env = { ...process.env, COWORK_RUNNER_CONFIG: `${cw.DIR}/pool-config`, COWORK_RUNNER_DATA: POOL_DATA }
  const p = spawn('dotnet', [RUNNER, 'pool', 'connect', BASE, '--code', code, '--slots', '2', '--memory', '1500M', '--host', 'lumen-host'], { env, stdio: ['ignore', 'pipe', 'pipe'], detached: true, cwd: cw.DIR })
  p.log = ''
  for (const st of [p.stdout, p.stderr]) st.on('data', d => { p.log += d; log.write(d) })
  return p
}
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })

const whereRow = (sel) => `[role=dialog] ${sel}`
/** The server menu: in the sidebar, or on a phone in the drawer its menu button opens. */
async function serverMenu(p) {
  if (await p.isVisible('[data-testid=phone-menu]')) await p.click('[data-testid=phone-menu]')
  await p.click('[data-testid=server-menu]')
}
async function openWhere(p) {
  await serverMenu(p); await p.click('[data-testid=menu-where]')
  await p.waitForSelector(whereRow('[data-runner=helper] [data-testid=runner-version]'))
}
async function openNotesActivity(p) {
  await serverMenu(p); await p.click('[data-testid=menu-people]')
  await p.click('[data-testid=agents-list] [data-agent=notes] [data-testid=agent-activity]')
  await p.waitForSelector('[role=dialog] [data-testid=runner-version]')
}
async function openWhereWithSandboxes(p) {
  await openWhere(p)
  await p.waitForSelector(whereRow('[data-pool=pool-01] [data-testid=sandbox-runner-version]'))
}
/** A team agent on pool-01 that starts its sandboxes from `image`, enabled in project `projectId`. */
async function aTeamAgent(handle, image, projectId) {
  const res = await api(a, 'POST', '/agents', { handle, about: 'Reads the code', instructions: 'Answer in one short sentence. Never run shell commands.', harnessCommand: 'opencode acp',
    placement: 'pool', image, model: 'claude-haiku-4.5' })
  if (res.status !== 200) throw new Error(`FAILED: couldn't make @${handle}: ${JSON.stringify(res.body)}`)
  const put = await api(a, 'PUT', `/projects/${projectId}/agents/${res.body.agentId}`, { takesWorkFrom: 'members' })
  if (put.status !== 200) throw new Error(`FAILED: couldn't enable @${handle}: ${JSON.stringify(put.body)}`)
}
const sandboxSaid = (handle) => {
  const rows = cw.sql(`select e.data from events e join members m on m.id=json_extract(e.data,'$.agentId') where e.type='SandboxConnected' and m.handle='${handle}' order by e.position desc limit 1`)
  return rows.length ? JSON.parse(rows[0][0]) : null
}
async function inTheme(p, theme, open) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), theme)
  await p.reload(); await p.waitForSelector('[data-testid=composer]')
  await open(p)
}

let pool = null, notes = null, helper = null, passed = false
try {
  await cw.startServer()

  // --- Alex sets the server up; Rosa and Sam join ---
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const { body: { code } } = await api(a, 'POST', '/invites', {})
    await p.goto(`${BASE}/invite/${code}`); await ssoJoin(p, handle, name); await p.waitForSelector('[data-channel=general]')
  }
  const server = (await api(a, 'GET', '/version')).body
  expect(server.commit?.length === 40, `the server says which version it is: ${server.shortCommit}`)

  // --- pool-01, a real pool from this build ---
  const { body: { code: poolCode } } = await api(a, 'POST', '/pools', {})
  pool = aRealPool(poolCode)
  await until('pool-01 to connect', () => cw.sql("select count(*) from pools where last_seen is not null")[0][0] === 1, 90000)
  const poolSaid = JSON.parse(cw.sql("select data from events where type='PoolConnected' order by position desc limit 1")[0][0]).version
  expect(poolSaid?.commit === server.commit, `pool-01 said its version in its hello: the server's own build, ${poolSaid?.commit?.slice(0, 7)}`)

  // --- Alex's @reviewer on a real runner from this build; Rosa's @notes saying an older build; Sam's @helper saying nothing ---
  cw.startRunner(await anAgent(a, 'reviewer'), { host: 'alex-mini' })
  await until("Alex's runner to connect", () => cw.sql("select count(*) from events where type='RunnerConnected'")[0][0] === 1, 60000)
  const runnerSaid = JSON.parse(cw.sql("select data from events where type='RunnerConnected' order by position desc limit 1")[0][0]).version
  expect(runnerSaid?.commit === server.commit && runnerSaid?.workspaceView === 3, `the real runner said its version as it connected: ${runnerSaid?.commit?.slice(0, 7)}, workspace view ${runnerSaid?.workspaceView}`)
  notes = await aStandInRunner(await anAgent(r, 'notes'), 'rosa-laptop', OLDER)
  helper = await aStandInRunner(await anAgent(s, 'helper'), 'sam-desktop', null)
  await until('all three runners to connect', () => cw.sql("select count(*) from events where type='RunnerConnected'")[0][0] === 3)
  const helperEvent = JSON.parse(cw.sql("select data from events where type='RunnerConnected' order by position desc limit 1")[0][0])
  expect(!('version' in helperEvent), "the runner that sent no version header connected, and its RunnerConnected keeps the old shape (no version)")

  // --- Alex opens Where agents run ---
  await a.reload(); await a.waitForSelector('[data-channel=general]')
  await openWhere(a)
  const line = async (sel) => ({ compared: await a.getAttribute(whereRow(`${sel} [data-testid=runner-version]`), 'data-compared'), text: clean(await a.textContent(whereRow(`${sel} [data-testid=runner-version]`))) })
  const poolLine = await line('[data-pool=pool-01]')
  expect(poolLine.compared === 'same' && poolLine.text.includes(`${server.shortCommit} · same as the server`), `pool-01: "${poolLine.text}"`)
  const alexLine = await line('[data-runner=reviewer]')
  expect(alexLine.compared === 'same' && alexLine.text.includes('same as the server'), `alex-mini: "${alexLine.text}"`)
  const rosaLine = await line('[data-runner=notes]')
  expect(rosaLine.compared === 'older' && rosaLine.text.startsWith('Runner 2 Dec 2026 · 1b7d3e0 · older than the server')
    && rosaLine.text.includes('Preview’s actions need a newer runner. Rosa updates cowork-runner on rosa-laptop.'), `rosa-laptop: "${rosaLine.text}"`)
  const samLine = await line('[data-runner=helper]')
  expect(samLine.compared === 'unsaid' && samLine.text.includes('it doesn’t say its version') && samLine.text.includes('Sam updates cowork-runner on sam-desktop.'), `sam-desktop: "${samLine.text}"`)

  // --- sandboxes' runners: @researcher on an image from this build, @scout on a stale one; Rosa asks both in #checkout-app ---
  if (IMAGE) {
    await setModels(a)
    const rosaId = cw.sql("select id from members where handle='rosa'")[0][0]
    const project = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart and payment', memberIds: [rosaId], channels: [{ name: 'checkout-app', kind: 'text' }] })
    if (project.status !== 200) throw new Error(`FAILED: couldn't make the project: ${JSON.stringify(project.body)}`)
    const teamAgents = [['researcher', IMAGE], ...(STALE_IMAGE ? [['scout', STALE_IMAGE]] : [])]
    for (const [handle, image] of teamAgents) await aTeamAgent(handle, image, project.body.id)
    const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
    for (const [handle] of teamAgents) {
      const posted = await api(r, 'POST', `/channels/${channel}/posts`, { body: `@${handle} In one sentence: what is a checkout app?` })
      if (posted.status !== 200) throw new Error(`FAILED: Rosa couldn't ask @${handle}: ${JSON.stringify(posted.body)}`)
    }
    await until("the sandboxes' runners to connect", () => teamAgents.every(([h]) => sandboxSaid(h)), 180000)
    const researcherSaid = sandboxSaid('researcher').version
    expect(researcherSaid?.commit === server.commit && researcherSaid?.workspaceView === 3,
      `@researcher's sandbox runner (${IMAGE}) said its version as it connected: ${researcherSaid?.commit?.slice(0, 7)}, workspace view ${researcherSaid?.workspaceView}`)
    if (STALE_IMAGE) {
      const scoutSaid = sandboxSaid('scout').version
      expect(scoutSaid && scoutSaid.commit !== server.commit && scoutSaid.date < server.date,
        scoutSaid ? `@scout's sandbox runner (${STALE_IMAGE}) said an older build: ${scoutSaid.commit.slice(0, 7)} of ${new Date(scoutSaid.date).toISOString().slice(0, 10)}` : `@scout's sandbox runner (${STALE_IMAGE}) said no version`)
    }
    await a.keyboard.press('Escape')
    await openWhereWithSandboxes(a)
    const sandboxLine = async (handle) => {
      const id = cw.sql(`select s.id from sandboxes s join members m on m.id=s.agent_id where m.handle='${handle}'`)[0][0]
      const sel = whereRow(`[data-sandbox="${id}"] [data-testid=sandbox-runner-version]`)
      await a.waitForSelector(sel)
      return { compared: await a.getAttribute(sel, 'data-compared'), text: clean(await a.textContent(sel)) }
    }
    const researcherLine = await sandboxLine('researcher')
    expect(researcherLine.compared === 'same' && researcherLine.text.startsWith('Runner ') && researcherLine.text.includes(`${server.shortCommit} · same as the server`),
      `@researcher's sandbox line: "${researcherLine.text}"`)
    const advice = () => a.$$eval(whereRow('[data-pool=pool-01] [data-testid=sandbox-image-advice]'), els => els.map(e => e.textContent.replace(/\s+/g, ' ').trim()))
    if (STALE_IMAGE) {
      const scoutLine = await sandboxLine('scout')
      expect(['older', 'unsaid'].includes(scoutLine.compared) && /older than the server|doesn’t say its version/.test(scoutLine.text), `@scout's sandbox line, flagged: "${scoutLine.text}"`)
      const said = await advice()
      expect(said.length === 1 && said[0] === `Update ${STALE_IMAGE} on lumen-host: sandboxes pick it up as they start or resume.`, `pool-01 says once what to do: "${said.join(' | ')}"`)
    } else expect((await advice()).length === 0, 'no sandbox on pool-01 is flagged, so it says nothing to do')
    for (const [size, viewport] of [['desktop', DESKTOP], ['phone', PHONE]]) {
      await a.setViewportSize(viewport)
      for (const theme of ['dark', 'light']) { await inTheme(a, theme, openWhereWithSandboxes); await shot(a, `where-agents-run-sandboxes-${theme}-${size}`) }
    }
    await a.setViewportSize(DESKTOP); await a.reload(); await a.waitForSelector('[data-channel=general]')
  } else console.log('(no COWORK_SANDBOX_IMAGE: sandboxes\' runners not checked)')

  // --- Rosa sees the same about her own agent's runner; Sam, who isn't its owner or an admin, doesn't ---
  await openNotesActivity(r)
  const own = clean(await r.textContent('[role=dialog] [data-testid=runner-version]'))
  expect(own.startsWith('Runner 2 Dec 2026 · 1b7d3e0 · older than the server') && own.includes('Preview’s actions need a newer runner. Update cowork-runner on rosa-laptop.'), `Rosa, in @notes's activity: "${own}"`)
  const notesId = cw.sql("select id from members where handle='notes'")[0][0]
  expect((await api(s, 'GET', `/agents/${notesId}/activity`)).body.runnerVersion === null, "Sam, who doesn't answer for @notes, isn't shown its runner's version")

  // --- screenshots: Where agents run (Alex) and @notes's activity (Rosa), dark and light, desktop and phone ---
  for (const [size, viewport] of [['desktop', DESKTOP], ['phone', PHONE]]) {
    await a.setViewportSize(viewport); await r.setViewportSize(viewport)
    for (const theme of ['dark', 'light']) {
      await inTheme(a, theme, openWhere); await shot(a, `where-agents-run-${theme}-${size}`)
      await inTheme(r, theme, openNotesActivity); await shot(r, `agent-runner-rosa-${theme}-${size}`)
    }
  }
  expect(true, `screenshots in ${SHOTS.replace(REPO + '/', '')}`)
  passed = true
} finally {
  if (!passed) {
    console.log('--- server ---\n' + cw.tail(cw.server, 30)); console.log('--- runner ---\n' + cw.tail(cw.runner, 20)); console.log('--- pool ---\n' + (pool?.log ?? '').split('\n').slice(-20).join('\n'))
    try { await a.screenshot({ path: `${cw.DIR}/failed-alex.png` }); await r.screenshot({ path: `${cw.DIR}/failed-rosa.png` }) } catch { }
  }
  for (const c of [notes, helper]) try { await c?.stop() } catch { }
  await stopGroup(pool)
  // the sandboxes it started outlive it (a pool leaves them to come back to): remove them and their volumes by the pool's label
  const key = /labels cowork\.pool=([\w-]+)/.exec(pool?.log ?? '')?.[1]
  const podman = (...args) => execFileSync('podman', args).toString().trim()
  if (key) {
    for (const c of podman('ps', '-aq', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('rm', '-f', c)
    for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${key}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
  }
  await browser.close()
  await cw.stop()
  rmSync(POOL_DATA, { recursive: true, force: true })
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
