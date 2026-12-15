// Live check: automations, slice 1 (channel triggers and Give work; mockups/cowork/automations.html, steps 3 to 7). The demo: "a failed deploy
// posted in #deploys by checkout-app CI starts fixer's thread, which says 'Triage failed deploys gave this to fixer · Rosa's automation · asks go
// to Rosa', and fixer's asks go to Rosa."
// The world of connections-world.mjs (a real server, Dex, a real pool under gVisor, the sandbox image with real OpenCode 2.4.1, the GitHub
// stand-in) with fixer as the team agent, plus a CI issuer of its own (default port 5887) standing in for the CI system's. Alex (admin, lead)
// adds checkout-app CI, posting in #deploys; Rosa (lead) makes Triage failed deploys in the builder; the deploy job posts a failure; Sam (a
// contributor) sees fixer start in its thread by itself, and fixer's ask for write access waits for Rosa. Sam's Automations are read only.
// Starts its own server (default port 5885) in ~/.cache/cw-auto-<port>.
//   COWORK_SANDBOX_IMAGE=<an image of this checkout's runner> CONFIGURATION=Release node tests/live/automations.mjs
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

const instructions = 'You are fixer, a team agent at Lumen Labs. You look into failed deploys of checkout-app (lumen-labs/checkout-app). Keep answers short.'
const w = await lumenLabsWorld({ dir: DIR, port: PORT, shots: SHOTS, instructions, agent: 'fixer', about: 'Looks into failed deploys' })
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
  // #deploys in Checkout app, Rosa a lead, and checkout-app CI posting there
  const project = w.projectId
  const deploys = (await api(a, 'POST', '/channels', { name: 'deploys', topic: 'Every deploy of every app' })).id
  await api(a, 'PUT', `/channels/${deploys}/project`, { projectId: project })
  const rosa = sql("select id from members where handle='rosa'")[0][0]
  await api(a, 'PUT', `/projects/${project}/members/${rosa}`, { role: 'lead' })
  await api(a, 'POST', '/services', {
    name: 'checkout-app CI', preset: 'any', issuer: ISSUER, audience: BASE,
    claims: { repository: 'lumen/checkout-app', ref: 'refs/heads/main', workflow: 'deploy.yml' }, channelIds: [deploys],
  })
  await ciPost('Deployed **checkout-app** `51c0aa9` to staging · 2 min 06 s', '8801')
  await api(s, 'POST', `/channels/${deploys}/posts`, { body: 'Staging looks fine. Promoting `7b41e0d` to production after lunch.' })
  ok('#deploys is in Checkout app, Rosa leads it with Alex, and checkout-app CI posts there with its own token')

  // Rosa makes Triage failed deploys in the builder
  for (const p of [r, s]) { await p.reload(); await p.waitForSelector('[data-testid=project-automations]') }
  await r.click('[data-project="Checkout app"] [data-testid=project-automations]')
  await r.waitForSelector('[data-testid=automations-empty]')
  await r.click('[data-testid=new-automation]')
  await r.waitForSelector('[data-testid=automation-builder]')
  await r.fill('[data-testid=builder-name]', 'Triage failed deploys')
  await r.click('[data-testid=builder-channel]'); await r.click('[role=option]:has-text("#deploys")')
  await r.click('[data-testid=builder-author]'); await r.click('[role=option]:has-text("checkout-app CI")')
  await r.fill('[data-testid=builder-contains]', 'failed')
  await r.click('[data-testid=builder-agent]'); await r.click('[role=option]:has-text("fixer")')
  await r.fill('[data-testid=builder-instruction]', 'A deploy failed: {post.link}. Read it, then ask for write access to lumen-labs/checkout-app with cowork_request_access (level write, why: "to push the fix for the failed deploy"), and wait. Do nothing else.')
  expect(await r.isChecked('[data-testid=builder-not-a-reply]') && (await r.textContent('[data-testid=who-answers]')).includes('Rosa'), 'the builder: "It isn\'t a reply in a thread" is ticked, and who answers is Rosa (you) by default')
  await snap(r, 'builder-new')
  await r.click('[data-testid=builder-save]')
  await r.waitForURL(/\/automations\/\d+$/)
  const triage = sql("select member_id from automations where name='Triage failed deploys'")[0][0]
  expect(sql(`select state, version from automations where member_id=${triage}`)[0].join() === 'on,1', 'Rosa saves it, on: AutomationSaved (version 1) and AutomationTurnedOn')
  await snap(r, 'builder')
  await phone(r, 'builder')
  await r.click('button:has-text("Automations")'); await r.waitForSelector('[data-automation="Triage failed deploys"]')
  expect((await r.textContent('[data-testid=automation-sentence]')) === 'When checkout-app CI posts in #deploys and it says “failed”, then give the work to fixer.', 'the list says it in one sentence')
  await snap(r, 'list')

  // Sam: read only, and #deploys says what watches it
  await s.click('[data-project="Checkout app"] [data-testid=project-automations]')
  await s.waitForSelector('[data-testid=automations-read-only]')
  expect((await s.textContent('[data-testid=automations-read-only]')).includes('Only leads of Checkout app (Alex, Rosa) can add, change or turn on automations.') && await s.locator('[data-testid=automation-toggle], [data-testid=new-automation]').count() === 0,
    'Sam (a contributor) sees it, with "Only leads of Checkout app (Alex, Rosa) can add, change or turn on automations." and nothing to change')
  await snap(s, 'list-contributor')
  await s.click('[data-channel=deploys]')
  await s.waitForSelector('[data-testid=composer-automation]')
  expect((await s.textContent('[data-testid=composer-automation]')).trim() === 'Triage failed deploys watches this channel', 'under the composer: "⚡ Triage failed deploys watches this channel"')
  expect((await s.textContent('[data-testid=member-list-automations]')).includes('Automations here — 1') && (await s.textContent('[data-automation="Triage failed deploys"]')).includes('gives work to fixer'), 'the member list: "Automations here — 1", Triage failed deploys gives work to fixer')

  // the deploy fails: nobody mentions anyone, and fixer starts
  const posted = Date.now()
  const failure = await ciPost('Deploy of **checkout-app** `7b41e0d` to production failed at `migrate` (exit 1)', '8813')
  await s.waitForSelector(`[data-post="${failure}"] [data-testid=thread-card-automation]`)
  const shown = Date.now() - posted
  const run = await until('the run to give fixer the work', () => sql(`select state from automation_run_steps where automation_id=${triage} and n=1 and k=1`)[0]?.[0] === 'done' && sql(`select type from events where stream_id='run-${triage}-1' order by position`).map(x => x[0]))
  expect(run.join() === 'RunStarted,StepSent,StepDone,RunFinished', `run 1's stream: ${run.join(', ')}`)
  ok(`Sam sees the thread line with its bolt ${shown} ms after the post`)
  const accepted = sql(`select actor_id, on_behalf_of, json_extract(data,'$.run') from events where type='TaskAccepted'`)[0]
  expect(accepted[0] === w.agentId && accepted[1] === rosa && accepted[2] === `run-${triage}-1`, 'TaskAccepted: fixer, for Rosa, caused by the run')
  await s.waitForSelector(`[data-post="${failure}"] [data-testid=thread-card]:has-text("working"), [data-post="${failure}"] [data-testid=thread-card]:has-text("waiting")`, { timeout: 120000 })
  ok('the thread line says fixer is at work')
  await snap(s, 'deploys')

  // the thread: who started it and whom fixer's asks go to
  await s.click(`[data-post="${failure}"] [data-testid=thread-card]`)
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=automation-line]')
  const line = (await s.textContent('[data-testid=thread-panel] [data-testid=automation-line] .automation-line')).replace(/\s+/g, ' ').trim()
  expect(line === 'Triage failed deploys gave this to fixer · Rosa’s automation · run 1 · fixer’s asks go to Rosa', `the thread says: "${line}"`)
  expect((await s.textContent('[data-testid=thread-panel] [data-testid=session-automation]')).replace(/\s+/g, ' ').trim() === '· asks go to Rosa (Triage failed deploys)', 'the composer says: "asks go to Rosa (Triage failed deploys)"')
  const prompt = sql(`select json_extract(data,'$.prompt') from events where type='TurnStarted' order by position limit 1`)[0][0]
  expect(prompt.startsWith('<cowork-message from="automation" name="Triage failed deploys" run="1" for="@rosa" channel="#deploys"') && !prompt.includes('migrate'), "fixer's first prompt is the instruction, from the automation, for @rosa, and doesn't paste the post")

  // fixer reads the post itself and asks; the ask goes to Rosa
  await s.waitForSelector('[data-testid=thread-panel] [data-testid=access-ask]', { timeout: 240000 })
  await until('the ask to wait', async () => (await s.textContent('[data-testid=thread-panel] [data-testid=access-ask]')).includes('waiting for Rosa'), 30000)
  ok('fixer asks for write access, and Sam sees "fixer is waiting for Rosa"')
  await snap(s, 'thread')
  await phone(s, 'thread')
  await r.goto(`${BASE}/c/${deploys}/t/${failure}`)
  await r.waitForSelector('[data-testid=thread-panel] [data-testid=access-ask] [data-answer]')
  expect(await r.locator('[data-testid=thread-panel] [data-testid=access-ask] [data-answer]').count() > 0, "Rosa gets the ask's buttons: fixer's asks go to her")
  await snap(r, 'thread-rosa')
  await r.goto(`${BASE}/c/${deploys}`); await r.waitForSelector(`[data-post="${failure}"]`)
  await phone(r, 'deploys')

  // a post that doesn't match starts nothing
  const staging = await ciPost('Deployed **checkout-app** `2e8d4b7` to staging · 2 min 02 s', '8820')
  await s.waitForSelector(`[data-post="${staging}"]`)
  await new Promise(res => setTimeout(res, 2000))
  expect(sql(`select count(*) from automation_runs where automation_id=${triage}`)[0][0] === 1, 'a deploy that didn\'t fail starts no run')
  console.log('\nAutomations, slice 1: all checks passed')
} catch (e) {
  console.error(e); console.error(w.server.log.slice(-4000)); process.exitCode = 1
} finally {
  await w.cleanup(); issuer.close()
}
