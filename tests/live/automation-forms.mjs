// Live check: automations, slice 6 (Try it on past events, and forms; mockups/cowork/automations.html, steps 7 and 13). The demo: "'Try it on
// past events' shows the runs it would have made in 14 days; Sam's form posts as Sam and fixer takes it, asking Sam."
// The world of automations.mjs: connections-world.mjs with fixer (a team agent: real pool, real OpenCode), and a CI issuer of its own. CI posts
// a few deploys; Rosa tries Triage failed deploys on them in the builder before saving anything. Then she puts the form Report a checkout bug
// in #checkout-app (Bug reports: fixer takes it; whoever filled it in answers); Sam fills it in from the composer's +, it posts as Sam, fixer
// takes it and its ask for write access waits for Sam.
// Starts its own server (default port 5885) in ~/.cache/cw-auto-<port>.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automation-forms.mjs
// Build the server and runner (dotnet build -c Release) and the web app (bun run build in web/) first. SHOTS_DIR (ending in /) moves the
// screenshots from docs/screens/automations/.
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

const instructions = 'You are fixer, a team agent at Lumen Labs. You look into bugs and failed deploys of checkout-app (lumen-labs/checkout-app). Keep answers short.'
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
  const rosa = sql("select id from members where handle='rosa'")[0][0], sam = sql("select id from members where handle='sam'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })
  await api(a, 'POST', '/services', { name: 'checkout-app CI', preset: 'any', issuer: ISSUER, audience: BASE,
    claims: { repository: 'lumen/checkout-app', ref: 'refs/heads/main', workflow: 'deploy.yml' }, channelIds: [deploys] })
  await ciPost('Deploy of **checkout-app** `51c0aa9` to production failed at `smoke-test`', '8790')
  await ciPost('Deployed **checkout-app** `51c0aa9` to staging · 2 min 06 s', '8791')
  await ciPost('Deploy of **checkout-app** `2e8d4b7` to production failed at `smoke-test`', '8795')
  await ciPost('Deploy of **checkout-app** `2e8d4b7` to production failed at `smoke-test`, retry 2', '8796')
  for (const p of [r, s]) await p.reload()
  ok('#deploys has four posts by checkout-app CI: three failures (two of them the same commit) and a deploy that went fine')

  // Rosa tries Triage failed deploys on them before saving anything
  await r.goto(`${BASE}/p/${project}/automations/new`)
  await r.waitForSelector('[data-testid=automation-builder]')
  await r.fill('[data-testid=builder-name]', 'Triage failed deploys')
  await r.click('[data-testid=builder-channel]'); await r.click('[role=option]:has-text("#deploys")')
  await r.click('[data-testid=builder-author]'); await r.click('[role=option]:has-text("checkout-app CI")')
  await r.fill('[data-testid=builder-contains]', 'failed')
  await r.click('[data-testid=builder-group]'); await r.click('[role=option]:has-text("commit")')
  await r.click('[data-testid=builder-agent]'); await r.click('[role=option]:has-text("fixer")')
  await r.fill('[data-testid=builder-instruction]', 'A deploy failed: {post.link}. Find the cause from its job log.')
  const before = sql('select max(position) from events')[0][0]
  await r.click('[data-testid=replay-run]')
  await r.waitForSelector('[data-testid=replay-summary]')
  const summary = (await r.textContent('[data-testid=replay-summary]')).trim()
  expect(summary === 'The last 14 days of #deploys: 2 runs, 1 joined. Nothing was sent.', `Try it on past events: "${summary}"`)
  expect(await r.locator('[data-replay=start]').count() === 2 && await r.locator('[data-replay=join]').count() === 1, 'it lists the 2 runs it would have made and the retry that would have joined one')
  expect(sql('select max(position) from events')[0][0] === before && sql('select count(*) from automations')[0][0] === 0, 'and nothing was sent or saved')
  await snap(r, 'replay')
  await phone(r, 'replay')

  // Rosa puts the form Report a checkout bug in #checkout-app
  await r.goto(`${BASE}/p/${project}/automations/new`)
  await r.waitForSelector('[data-testid=automation-builder]')
  await r.fill('[data-testid=builder-name]', 'Bug reports')
  await r.click('[data-testid=builder-kind-form]')
  await r.fill('[data-testid=builder-form-title]', 'Report a checkout bug')
  await r.click('[data-testid=builder-channel]'); await r.click('[role=option]:has-text("#checkout-app")')
  await r.click('[data-testid=builder-add-question]'); await r.click('[data-testid=builder-add-question]')
  const qs = r.locator('[data-testid=builder-form-question]')
  await qs.nth(1).fill('Where'); await qs.nth(2).fill('How bad')
  await r.locator('[data-testid=builder-question-row]').nth(1).locator('text=required').click()
  await r.click('[data-testid=builder-agent]'); await r.click('[role=option]:has-text("fixer")')
  await r.fill('[data-testid=builder-instruction]', 'A bug report came in through the form: {post.link}. Read it, then ask for write access to lumen-labs/checkout-app with cowork_request_access (level write, why: "to fix the reported bug"), and wait. Do nothing else.')
  await r.click('[data-testid=who-caused]')
  await snap(r, 'builder-form')
  await r.click('[data-testid=builder-save]')
  await r.waitForURL(/\/automations\/\d+$/)
  const bugs = sql("select member_id from automations where name='Bug reports'")[0][0]
  const def = JSON.parse(sql(`select definition from automations where member_id=${bugs}`)[0][0])
  expect(def.trigger.kind === 'form' && def.trigger.form.questions.map(q => `${q.label}:${q.required}`).join() === 'What happened:true,Where:false,How bad:true' && def.whoAnswers.kind === 'caused',
    'Rosa saves Bug reports, on: the form Report a checkout bug (What happened, Where (optional), How bad); whoever filled it in answers')

  // Sam fills it in from the composer's +
  await s.goto(`${BASE}/c/${w.channelId}`)
  await s.waitForSelector('[data-testid=composer-plus]')
  await s.click('[data-testid=composer-plus]')
  await s.click('[data-form="Report a checkout bug"]')
  await s.waitForSelector('[data-testid=form-dialog]')
  await s.fill('[data-question="0"]', 'The Apple Pay button does nothing on Safari 19')
  await s.fill('[data-question="1"]', '/checkout/pay')
  await s.fill('[data-question="2"]', "Customers can't pay with it")
  await snap(s, 'form-dialog')
  await s.click('[data-testid=form-send]')
  const filled = await until('the form post', () => sql(`select id, author_id from posts where channel_id=${w.channelId} and json_extract(meta,'$.form.title')='Report a checkout bug'`)[0])
  expect(filled[1] === sam, "Sam's answers post in #checkout-app as Sam")
  await until('fixer to take it', () => sql("select count(*) from events where type='TaskAccepted'")[0][0] === 1, 60000)
  const accepted = sql("select actor_id, on_behalf_of from events where type='TaskAccepted'")[0]
  expect(accepted[0] === w.agentId && accepted[1] === sam, 'Bug reports gives it to fixer, for Sam (whoever filled it in)')
  await s.waitForSelector(`[data-post="${filled[0]}"] [data-testid=form-post]`)
  await snap(s, 'form-post')
  await phone(s, 'form-post')

  // fixer asks; the ask goes to Sam
  await s.goto(`${BASE}/c/${w.channelId}/t/${filled[0]}`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=access-ask] [data-answer]', { timeout: 240000 })
  ok("fixer asks for write access, and Sam gets the ask's buttons: Sam answers fixer's asks")
  await snap(s, 'form-thread')
  await r.goto(`${BASE}/c/${w.channelId}/t/${filled[0]}`)
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=access-ask]')
  expect((await r.textContent('[data-testid=thread-panel] [data-testid=access-ask]')).includes('waiting for Sam'), 'Rosa sees "fixer is waiting for Sam"')
  console.log('\nAutomations, slice 6 (Try it on past events, forms): all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup(); issuer.close()
}
