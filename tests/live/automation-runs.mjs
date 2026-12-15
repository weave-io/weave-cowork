// Live check: automations, slice 2 (runs, grouping and limits; mockups/cowork/automations.html, steps 5, 8 and 9). The demo: "a retry of the
// same commit joins the open thread; a burst of 23 posts starts 10 runs and says the rest were skipped; run 1's page lists its steps and
// events." Also: a failed run is one line in the Activity of who answers for it.
// The world of automations.mjs (connections-world.mjs with fixer, a real pool and OpenCode, and a CI issuer of its own). For the burst, Rosa's
// personal agent watcher has a runner enrolled but not running, so its ten tasks wait for it instead of starting ten sandboxes.
// Starts its own server (default port 5885) in ~/.cache/cw-auto-<port>.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-runs.mjs
import { createServer } from 'node:http'
import { createSign, generateKeyPairSync, randomUUID } from 'node:crypto'
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5885)
const ISSUER = process.env.CI_ISSUER ?? 'http://127.0.0.1:5887'
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/automations/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cw-auto-${PORT}`

const { publicKey, privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 })
const jwk = { ...publicKey.export({ format: 'jwk' }), kid: 'live-ci-1', use: 'sig', alg: 'RS256' }
const b64 = o => Buffer.from(typeof o === 'string' ? o : JSON.stringify(o)).toString('base64url')
function tokenFor(claims, audience) {
  const now = Math.floor(Date.now() / 1000)
  const head = b64({ alg: 'RS256', typ: 'JWT', kid: jwk.kid })
  const body = b64({ iss: ISSUER, aud: audience, iat: now, nbf: now - 5, exp: now + 300, jti: randomUUID(), ...claims })
  return `${head}.${body}.${createSign('RSA-SHA256').update(`${head}.${body}`).sign(privateKey).toString('base64url')}`
}
const issuer = createServer((req, res) => {
  const send = o => { res.writeHead(200, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)) }
  if (req.url === '/.well-known/openid-configuration') return send({ issuer: ISSUER, jwks_uri: `${ISSUER}/keys`, id_token_signing_alg_values_supported: ['RS256'] })
  if (req.url === '/keys') return send({ keys: [jwk] })
  res.writeHead(404); res.end()
})
await new Promise(r => issuer.listen(Number(new URL(ISSUER).port), '127.0.0.1', r))
const job = run => ({ sub: 'repo:lumen/checkout-app:ref:refs/heads/main', repository: 'lumen/checkout-app', ref: 'refs/heads/main', workflow: 'deploy.yml', run_id: run })

const instructions = 'You are fixer, a team agent at Lumen Labs. You look into failed deploys of checkout-app. Keep answers to one or two sentences.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Looks into failed deploys' })
const { BASE, sql, until, a, r, s, api, snap } = w
const ciPost = async (channel, body, run) => {
  const res = await fetch(`${BASE}/api/services/posts`, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${tokenFor(job(run), BASE)}` }, body: JSON.stringify({ channel, body }) })
  if (!res.ok) throw new Error(`the job's post: ${res.status} ${await res.text()}`)
  return (await res.json()).postId
}
const states = id => Object.fromEntries(sql(`select state, count(*) from automation_runs where automation_id=${id} group by state`))
const phone = async (p, name) => {
  const ctx = await w.browser.newContext({ viewport: { width: 390, height: 844 }, storageState: await p.context().storageState() })
  const ph = await ctx.newPage()
  for (const theme of ['dark', 'light']) {
    await ph.goto(p.url()); await ph.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, theme)
    await ph.reload(); await ph.waitForTimeout(1200); await ph.screenshot({ path: `${SHOTS}${name}-phone-${theme}.png` })
  }
  await ctx.close(); ok(`phone screenshots of ${name}`)
}

try {
  const project = w.projectId
  const rosa = sql("select id from members where handle='rosa'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })
  const deploys = (await api(a, 'POST', '/channels', { name: 'deploys', topic: 'Every deploy of every app' })).id
  const builds = (await api(a, 'POST', '/channels', { name: 'builds', topic: 'Every build' })).id
  for (const ch of [deploys, builds]) await api(a, 'PUT', `/channels/${ch}/project`, { projectId: project })
  await api(a, 'POST', '/services', { name: 'checkout-app CI', preset: 'any', issuer: ISSUER, audience: BASE,
    claims: { repository: 'lumen/checkout-app', ref: 'refs/heads/main', workflow: 'deploy.yml' }, channelIds: [deploys, builds] })
  const ci = sql("select member_id from services")[0][0]
  // watcher: Rosa's personal agent, its runner enrolled on build-07 and not running; scribe-bot: hers too, with no runner at all
  const watcher = await api(r, 'POST', '/agents', { handle: 'watcher', about: 'Watches builds', instructions: 'Say which build failed.', harnessCommand: 'opencode acp', agentFolder: '/home/rosa/agents/watcher' })
  const enrolled = await fetch(`${BASE}/api/runner/enrol`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: watcher.code, host: 'build-07' }) })
  expect(enrolled.ok, "watcher's runner enrolls (and isn't started)")
  const scribe = await api(r, 'POST', '/agents', { handle: 'scribe-bot', about: 'Writes release notes', instructions: 'Write release notes.', harnessCommand: 'opencode acp', agentFolder: '/home/rosa/agents/scribe-bot' })
  for (const ag of [watcher.agentId ?? watcher.id, scribe.agentId ?? scribe.id]) await api(r, 'PUT', `/projects/${project}/agents/${ag}`, { takesWorkFrom: 'members' })
  for (const p of [r, s]) await p.reload()

  // Rosa makes Triage failed deploys, then groups it by commit in the builder
  const triage = (await api(r, 'POST', `/projects/${project}/automations`, {
    name: 'Triage failed deploys',
    trigger: { kind: 'post', channelId: deploys, author: { kind: 'service', id: ci }, contains: 'failed', notAReply: true },
    steps: [{ kind: 'giveWork', agentId: w.agentId, instruction: 'A deploy failed: {post.link}. Read it and say in one sentence what failed. Do nothing else.' }],
    whoAnswers: { kind: 'person', personId: rosa },
  })).id
  await api(r, 'POST', `/projects/${project}/automations/${triage}/on`)
  await r.goto(`${BASE}/p/${project}/automations/${triage}`)
  await r.waitForSelector('[data-testid=builder-group]')
  await r.click('[data-testid=builder-group]'); await r.click('[role=option]:has-text("commit")')
  expect(await r.inputValue('[data-testid=builder-window]') === '30' && await r.inputValue('[data-testid=builder-runs-an-hour]') === '10', 'the builder: posts about the same commit within 30 min go to the same thread; at most 10 runs an hour')
  await r.click('[data-testid=builder-save]')
  await until('version 2', () => sql(`select version from automations where member_id=${triage}`)[0][0] === 2)
  expect(JSON.parse(sql(`select definition from automations where member_id=${triage}`)[0][0]).trigger.groupBy === 'commit', 'Rosa saves it: version 2 groups by commit')
  await snap(r, 'builder-grouping')

  // the deploy fails, and CI retries the same commit three minutes later
  const first = await ciPost('deploys', 'Deploy of **checkout-app** `7b41e0d` to production failed at `migrate` (exit 1)', '8813')
  await until('run 1 to give fixer the work', () => sql(`select state from automation_run_steps where automation_id=${triage} and n=1`)[0]?.[0] === 'done')
  ok('run 1 gave fixer the work')
  const retry = await ciPost('deploys', 'Deploy of **checkout-app** `7b41e0d` to production failed at `migrate` (exit 1), retry 2', '8814')
  const grouped = await until('run 2 to be grouped', () => sql(`select state, joined, key from automation_runs where automation_id=${triage} and n=2`)[0])
  expect(grouped.join() === 'grouped,1,7b41e0d', `run 2: ${grouped.join(', ')} (grouped into run 1, same commit)`)
  expect(sql("select count(*) from events where type='TaskAccepted'")[0][0] === 1, 'no second task: fixer is the only agent at work')
  await until('fixer to take the line in its thread', () => sql(`select count(*) from events where type='TaskTookReply'`)[0][0] >= 2)
  ok("fixer takes the line in run 1's thread as a reply")
  await s.goto(`${BASE}/c/${deploys}/t/${first}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=automation-grouped]')
  const line = (await s.textContent('[data-testid=thread-panel] [data-testid=automation-grouped]')).replace(/\s+/g, ' ').trim()
  expect(/^checkout-app CI posted again at .+, and it was added to this thread: the same commit 7b41e0d within 30 min · run 2, grouped$/.test(line), `the thread says: "${line}"`)
  await s.waitForTimeout(4000)
  await snap(s, 'thread-grouped')
  await phone(s, 'thread-grouped')

  // a burst: 23 failed builds in a minute
  const flaky = (await api(r, 'POST', `/projects/${project}/automations`, {
    name: 'Flaky builds',
    trigger: { kind: 'post', channelId: builds, author: { kind: 'service', id: ci }, contains: 'failed', notAReply: true },
    steps: [{ kind: 'giveWork', agentId: watcher.agentId ?? watcher.id, instruction: 'A build failed: {post.link}. Say which test.' }],
    whoAnswers: { kind: 'person', personId: rosa },
  })).id
  await api(r, 'POST', `/projects/${project}/automations/${flaky}/on`)
  for (let i = 0; i < 23; i++) await ciPost('builds', `Build of **checkout-app** \`${(0x1a2b3c4 + i).toString(16)}\` failed at \`unit-tests\` (exit 1)`, `${9000 + i}`)
  const burst = await until('23 runs', () => { const st = states(flaky); return (st.finished ?? 0) + (st.skipped ?? 0) === 23 && st })
  expect(burst.finished === 10 && burst.skipped === 13, `a burst of 23 posts: ${burst.finished} runs started, ${burst.skipped} skipped for the hourly limit`)
  await r.goto(`${BASE}/p/${project}/automations/${flaky}/runs`)
  await r.waitForSelector('[data-testid=runs-skipped]')
  expect((await r.textContent('[data-testid=runs-skipped]')).includes('13 skipped: the hourly limit'), 'Runs folds them into one row: "13 skipped: the hourly limit"')
  expect(await r.locator('[data-testid=run-list] [data-state=finished]').count() === 10, 'and lists the 10 runs that started')
  await snap(r, 'runs-burst')

  // run 1's page: its steps and its stream's events
  await r.goto(`${BASE}/p/${project}/automations/${triage}/runs`)
  await r.waitForSelector('[data-run="2"][data-state=grouped]')
  expect((await r.textContent('[data-run="2"] [data-testid=run-outcome]')).trim() === 'Grouped into run 1: same commit 7b41e0d', 'Runs of Triage failed deploys: #2 "Grouped into run 1: same commit 7b41e0d"')
  await snap(r, 'runs')
  await phone(r, 'runs')
  await r.click('[data-run="1"]')
  await r.waitForSelector('[data-testid=run-events] .ev')
  const evs = (await r.locator('[data-testid=run-events] .ev .chip').allTextContents()).map(x => x.trim())
  expect(evs.join() === 'RunStarted,Give work,StepDone,RunFinished', `run 1's page lists its stream: ${evs.join(', ')}`)
  expect((await r.textContent('[data-testid=run-trigger]')).includes('checkout-app CI') && await r.locator('[data-testid=run-thread]').count() === 1, 'and what started it, and the thread fixer took it in')
  await snap(r, 'run')
  await phone(r, 'run')

  // a failed run is one line in Activity, for who answers (Rosa) and the leads (Alex), not for Sam
  const notes = (await api(r, 'POST', `/projects/${project}/automations`, {
    name: 'Release notes',
    trigger: { kind: 'post', channelId: deploys, author: { kind: 'anyone' }, contains: 'release', notAReply: true },
    steps: [{ kind: 'giveWork', agentId: scribe.agentId ?? scribe.id, instruction: 'Write release notes for {post.link}.' }],
    whoAnswers: { kind: 'person', personId: rosa },
  })).id
  await api(r, 'POST', `/projects/${project}/automations/${notes}/on`)
  await api(s, 'POST', `/channels/${deploys}/posts`, { body: 'Cutting release 2.14 today.' })
  await until('the release notes run to fail', () => sql(`select state from automation_runs where automation_id=${notes} and n=1`)[0]?.[0] === 'failed')
  await r.goto(`${BASE}/activity`)
  await r.waitForSelector('[data-testid=failed-run]')
  const failed = (await r.textContent('[data-testid=failed-run]')).replace(/\s+/g, ' ').trim()
  expect(failed.startsWith('Release notes run 1 failed · step 1: scribe-bot has no runner'), `Rosa's Activity: "${failed}"`)
  await snap(r, 'activity-failed-run')
  const alexLines = (await api(a, 'GET', '/activity')).failedRuns.length, samLines = (await api(s, 'GET', '/activity')).failedRuns.length
  expect(alexLines === 1 && samLines === 0, `Alex (a lead) is told too (${alexLines}); Sam isn't (${samLines})`)
  console.log('\nAutomations, slice 2: all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup(); issuer.close()
}
