// Live check: the gateway speaks Anthropic's messages API (docs/build/model-providers.md, PR 2), with Claude Code's real ACP adapter and a real
// Anthropic-compatible provider. Starts its own server (default port 5886) with Dex. Alex adds the provider, makes reviewer a team agent on it
// and mentions it in #checkout-app, which starts a thread whose sandbox waits for a pool. Standing in for the
// pool's start (PR 3 checks a real one), the check mints that sandbox's thread token in the database, then runs the real adapter
// (@agentclientprotocol/claude-agent-acp 0.117.1) with ANTHROPIC_BASE_URL at the gateway and the thread token as ANTHROPIC_AUTH_TOKEN, and
// prompts it once. The answer comes from the real provider, through the gateway, and the call is counted against the thread.
//   ANTHROPIC_COMPATIBLE_KEY=… PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/gateway-messages.mjs
// CLAUDE_AGENT_ACP: the adapter's dist/index.js (default ~/.cache/cw-acp-try/node_modules/@agentclientprotocol/claude-agent-acp/dist/index.js);
// ANTHROPIC_COMPATIBLE_URL (default http://127.0.0.1:8317) and ANTHROPIC_COMPATIBLE_KEY (never printed); MODEL (default claude-haiku-4-5-20251001).
import { spawn } from 'node:child_process'
import { createHash, randomBytes } from 'node:crypto'
import { mkdirSync, rmSync } from 'node:fs'
import { homedir } from 'node:os'
import { fileURLToPath } from 'node:url'
import { DatabaseSync } from 'node:sqlite'
import { launch, person, ok, expect, SSO_ENV, setUp } from './lib.mjs'

const BASE = process.env.BASE ?? 'http://127.0.0.1:5886'
const REPO = fileURLToPath(new URL('../..', import.meta.url)).replace(/[\\/]$/, '')
const DIR = `${homedir()}/.cache/cowork-tmp/gateway-messages-live`
const DB = `${DIR}/data/cowork.db`
const SERVER = `${REPO}/src/CoWork.Server/bin/Debug/net10.0/CoWork.Server.dll`
const ADAPTER = process.env.CLAUDE_AGENT_ACP ?? `${homedir()}/.cache/cw-acp-try/node_modules/@agentclientprotocol/claude-agent-acp/dist/index.js`
const WINDOWS = process.platform === 'win32'
const PROVIDER = process.env.ANTHROPIC_COMPATIBLE_URL ?? 'http://127.0.0.1:8317'
const KEY = process.env.ANTHROPIC_COMPATIBLE_KEY
const MODEL = process.env.MODEL ?? 'claude-haiku-4-5-20251001'
if (!KEY) { console.error('Set ANTHROPIC_COMPATIBLE_KEY to the provider\'s key.'); process.exit(2) }
rmSync(DIR, { recursive: true, force: true }); mkdirSync(`${DIR}/data`, { recursive: true }); mkdirSync(`${DIR}/home`, { recursive: true })
const sql = (q, ...args) => { const d = new DatabaseSync(DB, { timeout: 10000 }); try { return d.prepare(q).all(...args) } finally { d.close() } }
const until = async (what, probe, ms = 40000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 150)) } }

let server = null, adapter = null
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

/** The real adapter over ACP (JSON-RPC on stdio): initialize, session/new, one prompt; the text it streamed back. */
async function promptTheAdapter(token, text) {
  const env = { PATH: process.env.PATH, HOME: `${DIR}/home`, ANTHROPIC_BASE_URL: `${BASE}/gateway`, ANTHROPIC_AUTH_TOKEN: token, ANTHROPIC_MODEL: MODEL,
    ANTHROPIC_SMALL_FAST_MODEL: MODEL, ANTHROPIC_DEFAULT_HAIKU_MODEL: MODEL, DISABLE_AUTOUPDATER: '1', CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC: '1', DISABLE_TELEMETRY: '1' }
  adapter = spawn(process.execPath, [ADAPTER], { env, stdio: ['pipe', 'pipe', 'pipe'], detached: !WINDOWS })
  let buf = '', id = 0, said = '', err = ''
  const waiting = new Map()
  adapter.stderr.on('data', d => err += d)
  adapter.stdout.on('data', d => {
    buf += d; let i
    while ((i = buf.indexOf('\n')) >= 0) {
      const line = buf.slice(0, i); buf = buf.slice(i + 1)
      if (!line.trim()) continue
      const m = JSON.parse(line)
      if (m.id != null && waiting.has(m.id)) { waiting.get(m.id)(m); waiting.delete(m.id) }
      else if (m.method === 'session/update' && m.params?.update?.sessionUpdate === 'agent_message_chunk') said += m.params.update.content?.text ?? ''
      else if (m.id != null) adapter.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: m.id, result: { outcome: { outcome: 'cancelled' } } }) + '\n')
    }
  })
  const call = (method, params) => new Promise((resolve, reject) => {
    const i = ++id; waiting.set(i, resolve); adapter.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: i, method, params }) + '\n')
    setTimeout(() => reject(new Error(`FAILED: ${method} got no answer; adapter said: ${err.slice(-800)}`)), 120000)
  })
  const init = await call('initialize', { protocolVersion: 1, clientCapabilities: { fs: { readTextFile: false, writeTextFile: false }, terminal: false } })
  const session = await call('session/new', { cwd: `${DIR}/home`, mcpServers: [] })
  const answer = await call('session/prompt', { sessionId: session.result.sessionId, prompt: [{ type: 'text', text }] })
  return { authMethods: init.result?.authMethods, stopReason: answer.result?.stopReason ?? JSON.stringify(answer.error), said }
}

const browser = await launch()
const a = (await person(browser)).page
const api = (method, path, body) => a.evaluate(async ([m, u, b]) => { const x = await fetch('/api' + u, { method: m, headers: { 'Content-Type': 'application/json' }, body: b === undefined ? undefined : JSON.stringify(b) }); return { status: x.status, body: await x.json().catch(() => null) } }, [method, path, body])

try {
  await startServer()
  await a.goto(BASE); await setUp(a, 'alex', 'Alex Morgan')
  const provider = (await api('POST', '/settings/models/providers', { kind: 'anthropic-compatible', name: 'Own proxy', baseUrl: PROVIDER, apiKey: KEY })).body.provider
  expect(provider?.works, 'Alex adds the real Anthropic-compatible provider, and it works')
  const agent = (await api('POST', '/agents', { handle: 'reviewer', about: 'Reviews the checkout app', instructions: 'Answer in one short sentence.', harnessCommand: 'claude-agent-acp',
    placement: 'pool', image: 'cowork-sandbox-claude-code', model: MODEL, modelProviderId: provider.id })).body
  const project = (await api('POST', '/projects', { name: 'Checkout app', about: 'Cart and payment', memberIds: [],
    folder: { kind: 'repository', name: 'app', url: '/srv/git/checkout-app.git', branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })).body
  expect((await api('PUT', `/projects/${project.id}/agents/${agent.agentId}`, { takesWorkFrom: 'members' })).status === 200, 'reviewer is a team agent on it, enabled in Checkout app')
  const channel = sql("SELECT id FROM channels WHERE name='checkout-app'")[0].id
  const thread = (await api('POST', `/channels/${channel}/posts`, { body: '@reviewer what does roundTax do?' })).body.id
  const sandbox = await until('the sandbox to be asked for', () => sql('SELECT id FROM sandboxes WHERE thread_id=?', thread)[0]?.id)
  // what a pool's start does: a token for this thread only, stored as a hash
  const token = randomBytes(32).toString('hex')
  sql('INSERT INTO thread_tokens(token_hash, sandbox_id, agent_id, project_id, thread_id, minted_at) VALUES (?,?,?,?,?,?)',
    createHash('sha256').update(token).digest('hex'), sandbox, agent.agentId, project.id, thread, Date.now())
  ok('the thread has its sandbox and a thread token (minted here in the pool\'s place)')

  const run = await promptTheAdapter(token, 'Reply with the single word: pong')
  expect(Array.isArray(run.authMethods) && run.authMethods.length === 0, 'the real adapter, pointed at the gateway with a thread token, asks for no sign-in')
  expect(run.stopReason === 'end_turn' && /pong/i.test(run.said), `the real provider answered through the gateway: "${run.said.trim()}"`)
  const used = await until('the call to be counted', () => sql("SELECT data FROM events WHERE type='ModelUsageRecorded'").map(r => JSON.parse(r.data)).filter(d => d.promptTokens > 0)[0])
  expect(used.providerId === provider.id && used.completionTokens > 0, `the call was counted against the thread: ${used.promptTokens} in, ${used.completionTokens} out, provider ${used.providerId}`)
  expect(!sql('SELECT data FROM events').some(r => r.data.includes(KEY)), 'the provider\'s key is nowhere in the event log')
  console.log('\nAll gateway checks passed.')
} catch (e) {
  console.error(e.message)
  if (server?.log) console.error('--- server log (tail) ---\n' + server.log.split('\n').slice(-40).join('\n'))
  process.exitCode = 1
} finally {
  await stop(adapter)
  await browser.close()
  await stop(server)
}
