// Live check: model providers (docs/build/model-providers.md). Starts its own server (default port 5885) with Dex for sign-in. Alex sets a
// provider as the screen before there were several did (PUT /api/settings/models, kept as an alias), and it's the first model provider, shown
// in Server settings → Models as the one from before; then Alex adds a
// real Anthropic-compatible provider, which CoWork checks by listing its models and sending one tiny message, and a wrong key is refused with
// what the provider said.
//   ANTHROPIC_COMPATIBLE_KEY=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/model-providers.mjs
// ANTHROPIC_COMPATIBLE_URL is the provider's address (default http://127.0.0.1:8317, the dev machine's own proxy); its key is read from
// ANTHROPIC_COMPATIBLE_KEY and never printed.
import { spawn } from 'node:child_process'
import { mkdirSync, rmSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { launch, person, ok, expect, SSO_ENV, setUp, setModels } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5885'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/model-providers-live`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const WINDOWS = process.platform === 'win32'
const PROVIDER = process.env.ANTHROPIC_COMPATIBLE_URL ?? 'http://127.0.0.1:8317'
const KEY = process.env.ANTHROPIC_COMPATIBLE_KEY
if (!KEY) { console.error('Set ANTHROPIC_COMPATIBLE_KEY to the provider\'s key.'); process.exit(2) }
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true })
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }

let server = null
const stop = (p) => new Promise(res => {
  if (!p || p.exitCode !== null) return res()
  p.once('exit', res)
  try { process.kill(WINDOWS ? p.pid : -p.pid, 'SIGTERM') } catch { return res() }
  setTimeout(res, 8000)
})
function startServer() {
  server = spawn('dotnet', [SERVER], { cwd: `${REPO}/src/CoWork.Server`, env: { ...process.env, ...SSO_ENV, COWORK_DATA: `${DIR}/data`, ASPNETCORE_URLS: BASE }, stdio: ['ignore', 'pipe', 'pipe'], detached: !WINDOWS })
  server.log = ''; server.stdout.on('data', d => server.log += d); server.stderr.on('data', d => server.log += d)
  return until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 60000)
}

const browser = await launch()
const A = await person(browser)
const a = A.page
const api = (method, path, body) => a.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: await x.json().catch(() => null) } }, [method, path, body])

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')

  // the one provider as the screen before there were several set it: the first model provider, shown as the one from before
  await setModels(a, { kind: 'openai-compatible', baseUrl: 'https://openrouter.ai/api/v1', apiKey: 'sk-or-live-check-a21c' })
  let list = (await api('GET', '/settings/models/providers')).body.providers
  expect(list.length === 1 && list[0].id === 1 && list[0].kind === 'openai-compatible' && list[0].name === 'openrouter.ai' && list[0].keyEnding === 'a21c',
    'the provider set through the old route is the first model provider, named from its address')
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-server-settings]')
  await a.waitForSelector('[data-provider="openrouter.ai"]'); await a.waitForSelector('[data-testid=provider-from-before]')
  ok('Server settings → Models lists it, and says it is the setting from before')
  await a.keyboard.press('Escape')

  // a wrong key: refused with what the provider said, and nothing saved
  const wrong = await api('POST', '/settings/models/providers', { kind: 'anthropic-compatible', name: 'Own proxy', baseUrl: PROVIDER, apiKey: 'sk-not-the-key' })
  expect(wrong.status === 422 && /said 401/.test(wrong.body.error), `a wrong key is refused: "${wrong.body.error}"`)
  expect((await api('GET', '/settings/models/providers')).body.providers.length === 1, 'and nothing is saved')

  // the real provider: checked (its models listed, one tiny message), then saved
  const added = await api('POST', '/settings/models/providers', { kind: 'anthropic-compatible', name: 'Own proxy', baseUrl: PROVIDER, apiKey: KEY })
  expect(added.status === 200 && added.body.check.works, `the real provider works: ${added.body?.check?.models?.length} models, a tiny message to ${added.body?.check?.model}`)
  list = (await api('GET', '/settings/models/providers')).body.providers
  const proxy = list.find(p => p.name === 'Own proxy')
  expect(proxy.works && proxy.apis.includes('anthropic-messages') && proxy.models.length > 0, 'Server settings → Models lists it as working, speaking Anthropic\'s messages API')
  expect(!JSON.stringify(list).includes(KEY), 'and never shows its key')
  const again = await api('POST', `/settings/models/providers/${proxy.id}/check`)
  expect(again.status === 200 && again.body.check.works, 'Check again works')
  console.log('\nAll model provider checks passed.')
} catch (e) {
  console.error(e.message)
  if (server?.log) console.error('--- server log (tail) ---\n' + server.log.split('\n').slice(-40).join('\n'))
  process.exitCode = 1
} finally {
  await browser.close()
  await stop(server)
}
