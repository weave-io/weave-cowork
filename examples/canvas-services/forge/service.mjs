// forge-service: the Forge package's canvas service. It shows pull requests from a forge in CoWork canvases and carries out the package's
// actions, merge and comment, with its own token for the forge, which never reaches CoWork, the canvas's frame or the agent. It speaks the
// canvas protocol (CoWork.Contracts/CanvasProtocol.cs) over SignalR, connecting out to CoWork like a pool: no open port.
//
//   node service.mjs --server http://localhost:5880 --code ABCD-1234     the first time: trades the one-time code for a token, kept in --home
//   node service.mjs --server http://localhost:5880                      after that
//
// The forge it reads: FORGE_URL (default http://127.0.0.1:5890, the stub forge) and FORGE_TOKEN; FORGE_SERVICE_HOST names where it runs for
// the admin's list (default: this machine's name). README.md says how it works.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs'
import { hostname } from 'node:os'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'

const here = dirname(fileURLToPath(import.meta.url))
const arg = name => { const i = process.argv.indexOf(`--${name}`); return i > 0 ? process.argv[i + 1] : undefined }
const server = (arg('server') ?? process.env.COWORK_URL ?? 'http://localhost:5880').replace(/\/$/, '')
const home = arg('home') ?? process.env.FORGE_SERVICE_HOME ?? join(here, '.forge-service')
const forgeUrl = (process.env.FORGE_URL ?? 'http://127.0.0.1:5890').replace(/\/$/, '')
const forgeToken = process.env.FORGE_TOKEN ?? 'forge-token'
const pollMs = Number(process.env.FORGE_POLL_MS ?? 5000)
const manifest = JSON.parse(readFileSync(join(here, 'package', 'canvas.json'), 'utf8'))
const PROTOCOL = 1

// ---- enrolling: a one-time code for a token, once ----
async function token() {
  const file = join(home, 'token')
  if (existsSync(file)) return readFileSync(file, 'utf8').trim()
  const code = arg('code') ?? process.env.COWORK_CODE
  if (!code) throw new Error('forge-service has no token yet: start it with --code and the one-time code an admin got when they installed Forge.')
  const res = await fetch(`${server}/api/canvas-services/enrol`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ code, host: process.env.FORGE_SERVICE_HOST ?? hostname() }) })
  const body = await res.json()
  if (!res.ok) throw new Error(`CoWork refused the code: ${body.error}`)
  mkdirSync(home, { recursive: true, mode: 0o700 })
  writeFileSync(file, body.token, { mode: 0o600 })
  console.log(`enrolled as ${body.name}`)
  return body.token
}

// ---- the forge, with forge-service's own token ----
async function forge(path, body) {
  const res = await fetch(`${forgeUrl}${path}`, {
    method: body ? 'POST' : 'GET', headers: { authorization: `Bearer ${forgeToken}`, 'content-type': 'application/json' }, body: body ? JSON.stringify(body) : undefined,
  })
  const json = await res.json().catch(() => ({}))
  if (!res.ok) throw new Error(json.error ?? `the forge answered ${res.status}`)
  return json
}
const pullPath = (repo, number) => `/repos/${repo}/pulls/${number}`

/** A pull request as the canvas's state (package/state.schema.json): only what the view draws, and who merged it for whom. */
function toState(pr, extra = {}) {
  const s = {
    repo: pr.repo, number: pr.number, title: pr.title, status: pr.status, head: pr.head, base: pr.base, author: pr.author, body: pr.body,
    checks: pr.checks, files: pr.files, added: pr.added, removed: pr.removed, comments: pr.comments,
  }
  if (pr.merged) s.merged = { at: pr.merged.at, commit: pr.merged.commit, ...extra.merged }
  return s
}

// ---- the canvases it serves: what each shows, and the version CoWork has ----
const canvases = new Map()          // canvasId → { repo, number, state, version, merged }

async function push(id, c, next) {
  // the whole state, replaced, against the version CoWork has; a stale version is answered with the one it has now, and tried again
  for (let attempt = 0; attempt < 3; attempt++) {
    const r = await hub.invoke('PushState', { canvasId: id, patch: [{ op: 'replace', path: '', value: next }], ifVersion: c.version })
    if (r.ok) { c.version = r.version; c.state = next; return }
    if (!r.stale) { console.warn(`canvas ${id}: ${r.problem}`); return }
    c.version = r.version
  }
}

const hub = new HubConnectionBuilder()
  .withUrl(`${server}/hubs/canvas`, { accessTokenFactory: () => token() })
  .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ctx => Math.min(1000 * 2 ** ctx.previousRetryCount, 15000) })
  .configureLogging(LogLevel.Warning)
  .build()

// Open: a canvas of the Forge's kind is open; answer with the state it should show now (CoWork records it as a version by forge-service)
hub.on('Open', async o => {
  const { repo, number } = o.input
  try {
    const pr = await forge(pullPath(repo, number))
    const c = canvases.get(o.canvasId) ?? { repo, number }
    c.state = toState(pr, { merged: c.merged })
    c.version = o.version + 1           // CoWork's version once it records this state (if it differs, it's one more; a stale push corrects it)
    canvases.set(o.canvasId, c)
    return { state: c.state }
  } catch (e) {
    return { state: { problem: `forge-service couldn't read pull request ${number} on ${repo}: ${e.message}` } }
  }
})

// Act: carry out an allowed action once, then say what it came to
hub.on('Act', async a => {
  const c = canvases.get(a.canvasId) ?? { repo: a.canvas.input.repo, number: a.canvas.input.number, version: a.canvas.version }
  canvases.set(a.canvasId, c)
  c.version = Math.max(c.version ?? 0, a.canvas.version)
  const outcome = (ok, text) => hub.invoke('Outcome', { canvasId: a.canvasId, requestId: a.requestId, ok, text })
  try {
    if (a.action === 'merge') {
      const pr = await forge(`${pullPath(c.repo, c.number)}/merge`, { method: a.input?.method ?? 'merge', by: a.by?.handle })
      c.merged = { by: a.by?.handle, for: a.onBehalfOf?.name, allowedBy: a.allowedBy?.name }
      await push(a.canvasId, c, toState(pr, { merged: c.merged }))
      return outcome(true, `Merged pull request ${pr.number} into ${pr.base}.`)
    }
    if (a.action === 'comment') {
      const pr = await forge(`${pullPath(c.repo, c.number)}/comments`, { text: a.input.text, by: a.by?.handle })
      await push(a.canvasId, c, toState(pr, { merged: c.merged }))
      return outcome(true, `Commented on pull request ${pr.number}.`)
    }
    return outcome(false, `The Forge has no action called ${a.action}.`)
  } catch (e) { return outcome(false, e.message) }
})

hub.on('Close', c => { canvases.delete(c.canvasId) })
hub.on('Revoked', () => { console.error('CoWork revoked forge-service\'s token: its package was removed.'); process.exit(1) })

async function declare() {
  const r = await hub.invoke('Declare', { protocol: PROTOCOL, manifest })
  if (!r.ok) { console.error(`CoWork won't take forge-service: ${r.problem}`); process.exit(1) }
  console.log(`forge-service is connected to ${server} (canvas protocol ${r.protocol})`)
}
hub.onreconnected(() => declare().catch(e => console.error(e.message)))

// what changes on the forge itself (a comment someone made there) reaches the canvases: each open one is read again every few seconds
setInterval(async () => {
  for (const [id, c] of canvases) {
    try {
      const next = toState(await forge(pullPath(c.repo, c.number)), { merged: c.merged })
      if (JSON.stringify(next) !== JSON.stringify(c.state)) await push(id, c, next)
    } catch { /* the forge is away: try again next time */ }
  }
}, pollMs).unref()

try { await hub.start(); await declare() }
catch (e) { console.error(e.message); process.exit(1) }
