// Live check: automations, Pause (mockups/cowork/automations.html, the list's "Paused: reviewer isn't enabled in Checkout app any more" and
// its "Needs someone"). The demo: "Alex takes fixer out of Checkout app; Triage failed deploys is paused, saying why, in the list, the builder
// and Rosa's Activity; a failed deploy starts nothing; turning it on is refused until fixer is back; then Rosa turns it on and the next failed
// deploy gives fixer the work."
// The world of automations.mjs (real pool, real OpenCode, a CI issuer of its own). Starts its own server (default port 5885).
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-pause.mjs
import { createServer } from 'node:http'
import { createSign, generateKeyPairSync, randomUUID } from 'node:crypto'
import { homedir } from 'node:os'
import { ok, expect } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'

const PORT = Number(process.env.PORT ?? 5885)
const ISSUER = process.env.CI_ISSUER ?? 'http://127.0.0.1:5887'
const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/automations/', import.meta.url).pathname
const DIR = `${homedir()}/.cache/cw-auto-${PORT}`          // short: the pool's sockets live under it

// ---- the CI system's issuer: discovery, keys, and a token per job (as in services.mjs) ----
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

const instructions = 'You are fixer, a team agent at Lumen Labs. You look into failed deploys of checkout-app. Keep answers to one sentence. Never change anything.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Looks into bugs' })
const { BASE, sql, until, a, r, s, api, snap } = w
const ciPost = async (body, run) => {
  const res = await fetch(`${BASE}/api/services/posts`, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${tokenFor(job(run), BASE)}` }, body: JSON.stringify({ channel: 'deploys', body }) })
  if (!res.ok) throw new Error(`the deploy job's post: ${res.status} ${await res.text()}`)
  return (await res.json()).postId
}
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
  const deploys = (await api(a, 'POST', '/channels', { name: 'deploys', topic: 'Every deploy of every app' })).id
  await api(a, 'PUT', `/channels/${deploys}/project`, { projectId: project })
  const rosa = sql("select id from members where handle='rosa'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })
  await api(a, 'POST', '/services', { name: 'checkout-app CI', preset: 'any', issuer: ISSUER, audience: BASE,
    claims: { repository: 'lumen/checkout-app', ref: 'refs/heads/main', workflow: 'deploy.yml' }, channelIds: [deploys] })
  const ci = sql("select member_id from services")[0][0]
  const triage = (await api(r, 'POST', `/projects/${project}/automations`, {
    name: 'Triage failed deploys',
    trigger: { kind: 'post', channelId: deploys, author: { kind: 'service', id: ci }, contains: 'failed', notAReply: true },
    steps: [{ kind: 'giveWork', agentId: w.agentId, instruction: 'A deploy failed: {post.link}. Read it and say in one sentence what failed. Do nothing else.' }],
    whoAnswers: { kind: 'person', personId: rosa },
  })).id
  await api(r, 'POST', `/projects/${project}/automations/${triage}/on`)
  ok('Rosa has Triage failed deploys on: failed deploys in #deploys go to fixer')

  // Alex takes fixer out of Checkout app
  await api(a, 'DELETE', `/projects/${project}/agents/${w.agentId}`)
  const paused = await until('the automation to be paused', () => sql(`select state, paused_why from automations where member_id=${triage}`)[0][0] === 'paused' && sql(`select paused_why from automations where member_id=${triage}`)[0][0])
  expect(paused === "fixer isn't enabled in Checkout app any more", `it is paused: "${paused}" (AutomationPaused)`)
  await r.goto(`${BASE}/p/${project}/automations`)
  await r.waitForSelector('[data-testid=automation-paused]')
  expect((await r.textContent('[data-testid=automation-paused]')).includes("Paused: fixer isn't enabled in Checkout app any more"), 'the list says so')
  await r.click('[data-filter=needs]')
  expect(await r.locator('[data-automation="Triage failed deploys"]').count() === 1, 'and it is under "Needs someone"')
  await snap(r, 'paused-list')
  await phone(r, 'paused-list')
  await r.goto(`${BASE}/activity`)
  await r.waitForSelector('[data-testid=paused-automation]')
  expect((await r.textContent('[data-testid=paused-automation]')).replace(/\s+/g, ' ').includes("Triage failed deploys is paused · fixer isn't enabled in Checkout app any more"), "Rosa's Activity has one line: it is paused, and why")
  await snap(r, 'paused-activity')

  // a failed deploy starts nothing
  await ciPost('Deploy of **checkout-app** `7b41e0d` to production failed at `migrate` (exit 1)', '8813')
  await new Promise(res => setTimeout(res, 3000))
  expect(sql(`select count(*) from automation_runs where automation_id=${triage}`)[0][0] === 0, 'a failed deploy starts no run')

  // turning it on is refused while fixer is out
  await r.goto(`${BASE}/p/${project}/automations/${triage}`)
  await r.waitForSelector('[data-testid=builder-paused]')
  await r.click('[data-testid=builder-on]')
  await r.waitForSelector('[data-testid=builder-error]')
  expect((await r.textContent('[data-testid=builder-error]')).includes("fixer isn't enabled in this project"), 'Rosa turns it on: refused, "fixer isn\'t enabled in this project …"')
  await snap(r, 'paused-builder')

  // Alex brings fixer back; Rosa turns it on; the next failed deploy goes to fixer
  await api(a, 'PUT', `/projects/${project}/agents/${w.agentId}`, { takesWorkFrom: 'members' })
  await r.reload(); await r.waitForSelector('[data-testid=builder-paused]')
  await r.click('[data-testid=builder-on]')
  await until('it to be on', () => sql(`select state from automations where member_id=${triage}`)[0][0] === 'on')
  ok('fixer is back in Checkout app, and Rosa turns it on')
  await ciPost('Deploy of **checkout-app** `2e8d4b7` to production failed at `smoke-test`', '8820')
  await until('fixer to take it', () => sql("select count(*) from events where type='TaskAccepted'")[0][0] === 1, 60000)
  ok('the next failed deploy starts a run and fixer takes it')
  console.log('\nAutomations, Pause: all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup(); issuer.close()
}
