// Live check: services (Identity, ideas/automations slice 5). Starts its own server (default port 5886) with Dex for sign-in, and a CI issuer of
// its own (default port 5887): a small OIDC issuer that publishes discovery and keys and signs RS256 tokens, standing in for a CI system's.
// Alex adds checkout-app CI under Server settings › Services (any OIDC issuer: lumen/checkout-app's deploy.yml on refs/heads/main, may post
// in #deploys). deploy/cowork-post.sh, as a deploy job runs it, posts with a token from main, and Rosa sees the post in #deploys as the
// service, live; a pull request's run is refused and the admin reads why under Recent sign-ins.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/services.mjs
// Build the server (dotnet build) and the web app (bun run build in web/) first. SHOTS_DIR (ending in /) moves the screenshots.
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { createSign, generateKeyPairSync, randomUUID } from 'node:crypto'
import { mkdirSync, rmSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { launch, person, ok, expect, SSO_ENV, setUp, ssoJoin } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const ISSUER = process.env.CI_ISSUER ?? 'http://127.0.0.1:5887'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const SHOTS = process.env.SHOTS_DIR ?? `${REPO}/docs/screens/services/`
const DIR = `${homedir()}/.cache/cowork-tmp/services-live`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(SHOTS, { recursive: true })
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }

// ---- the CI system's issuer: discovery, keys, and a token per job ----
const { publicKey, privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 })
const jwk = { ...publicKey.export({ format: 'jwk' }), kid: 'live-ci-1', use: 'sig', alg: 'RS256' }
const b64 = o => Buffer.from(typeof o === 'string' ? o : JSON.stringify(o)).toString('base64url')
function tokenFor(claims, audience = BASE) {
  const now = Math.floor(Date.now() / 1000)
  const head = b64({ alg: 'RS256', typ: 'JWT', kid: jwk.kid })
  const body = b64({ iss: ISSUER, aud: audience, iat: now, nbf: now - 5, exp: now + 300, jti: randomUUID(), ...claims })
  const sig = createSign('RSA-SHA256').update(`${head}.${body}`).sign(privateKey).toString('base64url')
  return `${head}.${body}.${sig}`
}
let keyReads = 0
const issuer = createServer((req, res) => {
  const send = o => { res.writeHead(200, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)) }
  if (req.url === '/.well-known/openid-configuration') return send({ issuer: ISSUER, jwks_uri: `${ISSUER}/keys`, id_token_signing_alg_values_supported: ['RS256'] })
  if (req.url === '/keys') { keyReads++; return send({ keys: [jwk] }) }
  res.writeHead(404); res.end()
})
await new Promise(r => issuer.listen(Number(new URL(ISSUER).port), '127.0.0.1', r))
const job = (ref, run) => ({ sub: `repo:lumen/checkout-app:ref:${ref}`, repository: 'lumen/checkout-app', ref, workflow: 'deploy.yml', run_id: run })

// ---- the job's side: deploy/cowork-post.sh, as a deploy step runs it ----
// (not spawnSync: the issuer above answers in this process, so the event loop has to keep running while the job waits)
const cowork_post = (token, text, channel = 'deploys', env = {}) => new Promise(res => {
  const p = spawn('bash', [`${REPO}/deploy/cowork-post.sh`, '--server', BASE, '--channel', channel, '--token', token, text], { env: { ...process.env, ...env } })
  let stdout = '', stderr = ''
  p.stdout.on('data', d => stdout += d); p.stderr.on('data', d => stderr += d)
  p.on('close', status => res({ status, stdout, stderr }))
})

let server = null
const stop = p => new Promise(res => {
  if (!p || p.exitCode !== null) return res()
  p.once('exit', res)
  try { process.kill(-p.pid, 'SIGTERM') } catch { return res() }
  setTimeout(res, 8000)
})
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DATA: `${DIR}/data`, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 60000)
}
const setTheme = (p, t) => p.evaluate(t => { localStorage.setItem('weave:theme', t); document.documentElement.dataset.theme = t; document.documentElement.style.colorScheme = t }, t)
const shot = async (p, name) => { await p.waitForTimeout(300); await p.screenshot({ path: `${SHOTS}${name}.png` }); ok(`screenshot ${name}`) }

const browser = await launch()
const A = await person(browser), R = await person(browser)
const a = A.page, r = R.page
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: await x.json().catch(() => null) } }, [method, path, body])

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  expect((await api(a, 'POST', '/channels', { name: 'deploys', topic: 'Every deploy of every app' })).status === 200, 'Alex makes #deploys')
  const code = (await api(a, 'POST', '/invites', {})).body.code
  await r.goto(`${BASE}/invite/${code}`); await ssoJoin(r, 'rosa', 'Rosa Delgado'); await r.waitForSelector('[data-channel=general]')
  ok('Rosa joins')

  // Server settings › Services: Alex trusts the deploy job, not a secret
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-services]')
  await a.waitForSelector('text=No services yet')
  await a.click('[data-testid=add-service]')
  await a.fill('[name=name]', 'checkout-app CI')
  await a.click('[data-testid=service-preset]'); await a.click('[role=option]:has-text("Any OIDC issuer")')
  await a.fill('[name=issuer]', ISSUER)
  expect(await a.inputValue('[name=audience]') === BASE, `the audience is this server's own address (${BASE})`)
  await a.fill('[name=claim-repository]', 'lumen/checkout-app'); await a.fill('[name=claim-ref]', 'refs/heads/main'); await a.fill('[name=claim-workflow]', 'deploy.yml')
  await a.check('[data-pick-channel=deploys]')
  await setTheme(a, 'dark'); await shot(a, 'services-add-dark')
  await a.click('[data-testid=save-service]')
  await a.waitForSelector('[data-service="checkout-app CI"]')
  ok('Alex adds checkout-app CI: tokens from the CI issuer for lumen/checkout-app\'s deploy.yml on main, posting in #deploys')
  await a.keyboard.press('Escape')

  // Rosa is in #deploys when the deploy job posts
  await r.click('[data-channel=deploys]'); await r.waitForSelector('[data-testid=member-list-services]')
  expect((await r.textContent('[data-testid=member-list-services]')).includes('Services — 1'), 'the member list says "Services — 1" (not among people or agents)')

  const staging = await cowork_post(tokenFor(job('refs/heads/main', '8807')), 'Deployed **checkout-app** `7b41e0d` to staging · 2 min 14 s')
  expect(staging.status === 0 && staging.stdout.includes('Posted in #deploys.'), `cowork-post with a token from main: "${staging.stdout.trim() || staging.stderr.trim()}"`)
  await r.waitForSelector('text=to staging · 2 min 14 s')
  const post = r.locator('[data-post]', { hasText: 'to staging' })
  expect((await post.textContent()).includes('checkout-app CI') && (await post.textContent()).includes('Service'), "Rosa sees it live, by checkout-app CI with its SERVICE chip")
  expect((await post.locator('[data-testid=service-from]').textContent()) === 'from deploy.yml on main', 'it says "from deploy.yml on main"')
  expect(await post.locator('[data-kind=service]').count() === 1, 'its avatar is the service\'s hexagon')

  const deploys = (await api(r, 'GET', '/bootstrap')).body.channels.find(c => c.name === 'deploys').id
  await api(r, 'POST', `/channels/${deploys}/posts`, { body: 'Staging looks fine. Promoting `7b41e0d` to production after lunch.' })
  const failed = await cowork_post(tokenFor(job('refs/heads/main', '8813')), 'Deploy of **checkout-app** `7b41e0d` to production failed at `migrate` (exit 1) @alex')
  expect(failed.status === 0, 'the production deploy posts that it failed (mentioning @alex)')
  await r.waitForSelector('text=failed at')
  expect(await r.locator('[data-testid=thread-card]').count() === 0, 'its mention starts no thread')

  // a pull request's run: refused, and nothing posted
  const pr = await cowork_post(tokenFor(job('refs/pull/88/merge', '8815')), 'Deployed checkout-app 51c0aa9 to staging')
  expect(pr.status === 1 && pr.stderr.includes("ref refs/pull/88/merge doesn't match refs/heads/main"), `a pull request's run is refused: "${pr.stderr.trim()}"`)
  const general = await cowork_post(tokenFor(job('refs/heads/main', '8816')), 'Deployed checkout-app 7b41e0d', 'general')
  expect(general.status === 1 && general.stderr.includes('it may not post in #general'), `#general isn't a channel it may post in: "${general.stderr.trim()}"`)
  const forged = await cowork_post(tokenFor(job('refs/heads/main', '8817'), 'https://elsewhere.lumen.test'), 'Deployed')
  expect(forged.status === 1 && forged.stderr.includes('its audience https://elsewhere.lumen.test'), "a token for another server's audience is refused")
  expect((await r.locator('[data-post]').count()) === 3, 'none of the refused ones posted')
  expect(keyReads === 1, `the issuer's keys were read once and cached (${keyReads})`)

  // a job that sends the same post twice (a retried step): cowork-post gives it a client id from the run, the attempt and the text, so it posts once
  const run = { COWORK_RUN_ID: '8820', COWORK_RUN_ATTEMPT: '1' }
  const once = await cowork_post(tokenFor(job('refs/heads/main', '8820')), 'Deployed **checkout-app** `2e8d4b7` to staging · 2 min 02 s', 'deploys', run)
  const twice = await cowork_post(tokenFor(job('refs/heads/main', '8820')), 'Deployed **checkout-app** `2e8d4b7` to staging · 2 min 02 s', 'deploys', run)
  expect(once.status === 0 && twice.status === 0, 'the same step sent twice: both answered "Posted in #deploys."')
  await r.waitForSelector('text=2 min 02 s')
  await r.waitForTimeout(800)
  expect((await r.locator('[data-post]').count()) === 4 && (await r.locator('[data-post]', { hasText: '2 min 02 s' }).count()) === 1, 'and it is one post')

  // Rosa's screens: dark, light, and a phone
  for (const t of ['dark', 'light']) { await setTheme(r, t); await shot(r, `deploys-${t}`) }
  // Rosa isn't an admin: Services, read only, with no Recent sign-ins
  await r.click('[data-testid=server-menu]'); await r.click('[data-testid=menu-services]')
  await r.waitForSelector('[data-testid=services-read-only]')
  expect((await r.textContent('[data-testid=services-read-only]')).includes('Only admins (Alex Morgan) manage services.'), 'Rosa reads Services: "Only admins (Alex Morgan) manage services."')
  expect(await r.locator('[role=dialog] [data-service="checkout-app CI"]').count() === 1 && await r.locator('[data-testid=add-service], [data-testid=service-menu], [data-testid=service-sign-in]').count() === 0,
    'she sees checkout-app CI, with nothing to change and no Recent sign-ins')
  for (const t of ['dark', 'light']) { await setTheme(r, t); await shot(r, `services-read-only-${t}`) }
  await r.keyboard.press('Escape'); await setTheme(r, 'dark')
  // Alex reads Recent sign-ins
  await setTheme(a, 'dark')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-services]')
  await a.waitForSelector('[data-testid=service-sign-in]')
  const signIns = await a.locator('[data-testid=service-sign-in]').allTextContents()
  expect(signIns.length === 6 && signIns.filter(s => s.includes('Posted in #deploys')).length === 3, `Recent sign-ins: 3 posts and 3 refusals (${signIns.length})`)
  expect(signIns.some(s => s.includes("Refused: ref refs/pull/88/merge doesn't match refs/heads/main") && s.includes('run 8815')), "the pull request's refusal says why, with its run")
  for (const t of ['dark', 'light']) { await setTheme(a, t); await shot(a, `services-${t}`) }
  await a.keyboard.press('Escape')

  const deploysId = (await api(r, 'GET', '/bootstrap')).body.channels.find(c => c.name === 'deploys').id
  const phone = await browser.newContext({ storageState: await R.ctx.storageState(), viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true })
  const p = await phone.newPage(); p.setDefaultTimeout(20000)
  await p.goto(`${BASE}/c/${deploysId}`); await p.waitForSelector('text=failed at')
  for (const t of ['dark', 'light']) { await setTheme(p, t); await shot(p, `deploys-phone-${t}`) }
  await phone.close()

  console.log('\nAll services checks passed.')
} catch (e) {
  console.error(e)
  await new Promise(r => setTimeout(r, 1500))
  console.error('--- server log (tail) ---\n' + (server?.log ?? '').split('\n').slice(-40).join('\n'))
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await stop(server)
  issuer.close()
}
