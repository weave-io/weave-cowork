// A scratch CoWork for the end-to-end checks: its own server (on PORT, with its own folder and database), a real runner, and waits on
// signals (a row, a process exit, an answer), never on the clock. Shared by every check in tests/e2e/.
import { spawn, execFileSync } from 'node:child_process'
import { homedir } from 'node:os'
import { rmSync, mkdirSync, writeFileSync, createWriteStream } from 'node:fs'
import { SSO_ENV } from '../live/lib.mjs'
// Settings › <section>, and back out: the live checks' helpers, for the end-to-end checks too
export { openSettings, leaveSettings, openAgent, newAgent } from '../live/lib.mjs'

export const REPO = new URL('../../', import.meta.url).pathname.replace(/\/$/, '')
/** Which build to run: COWORK_CONFIGURATION=Release in CI, Debug (`dotnet build`'s default) on the dev machine. */
const CONFIGURATION = process.env.COWORK_CONFIGURATION ?? 'Debug'
const SERVER = `${REPO}/src/CoWork.Server/bin/${CONFIGURATION}/net10.0/CoWork.Server.dll`
const RUNNER = `${REPO}/src/CoWork.Runner/bin/${CONFIGURATION}/net10.0/cowork-runner.dll`

export const until = async (what, probe, ms = 60000) => {
  const end = Date.now() + ms
  for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(r => setTimeout(r, 100)) }
}
/** Someone who just started a thread goes from its quick look to its full view. A canvas that opens by itself for them can take them there
 *  first (it moves them from the quick look), hiding the quick look's button: so whichever comes first, the full view or a click on the button,
 *  and then the full view. A click that's left waiting on the hidden button gives up by itself. */
export async function toFullView(page) {
  const threadView = '[data-testid=thread-view]'
  await page.waitForSelector(`[data-testid=thread-panel], ${threadView}`)
  await Promise.race([page.waitForSelector(threadView), page.click('[data-testid=thread-panel] [data-testid=open-full-view]', { timeout: 10000 }).catch(() => {})])
  await page.waitForSelector(threadView)
}
const stopGroup = (p, signal = 'SIGTERM') => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, signal) } catch { return res() } setTimeout(res, 8000) })

/** A scratch CoWork named `name`, on PORT (default `port`): its folder is ~/.cache/cowork-e2e-<name>-<port>, made fresh, so two checks on two
 *  ports don't share anything. The server's and the runner's output go to log files there (never to a pipe that could close early). */
export function scratch(name, port) {
  const PORT = process.env.PORT ?? String(port)
  const BASE = `http://127.0.0.1:${PORT}`
  const DIR = `${homedir()}/.cache/cowork-e2e-${name}-${PORT}`
  const DB = `${DIR}/data/cowork.db`
  rmSync(DIR, { recursive: true, force: true })
  for (const d of ['data', 'home', 'config', 'xdg-data', 'state', 'cache']) mkdirSync(`${DIR}/${d}`, { recursive: true })
  const procs = []

  function start(label, args, env) {
    const log = createWriteStream(`${DIR}/${label}.log`)
    const p = spawn('dotnet', args, { env, stdio: ['ignore', 'pipe', 'pipe'], detached: true, cwd: label === 'server' ? `${REPO}/src/CoWork.Server` : DIR })
    p.log = ''
    for (const s of [p.stdout, p.stderr]) s.on('data', d => { p.log += d; log.write(d) })
    procs.push(p)
    return p
  }

  return {
    BASE, DIR, DB,
    /** The server, signed in through the live checks' Dex (SSO_ENV), with `env` added to its environment; resolves once it answers. Its
     *  embedding model (the library's vectors) comes from one folder every scratch server shares, so it's fetched once per machine. */
    async startServer(env = {}) {
      if (execFileSync('ss', ['-ltnH', `sport = :${PORT}`]).toString().trim()) throw new Error(`FAILED: something already listens on port ${PORT}; pass PORT=<a free one in 5880–5889>`)
      const models = process.env.COWORK_LIBRARY__MODELS ?? `${homedir()}/.cache/cowork-models`
      this.server = start('server', [SERVER], { ...process.env, ...SSO_ENV, COWORK_DB: DB, ASPNETCORE_URLS: BASE, COWORK_LIBRARY__MODELS: models, ...env })
      await until('the server to listen', async () => { try { return (await fetch(BASE + '/api/setup/status')).ok } catch { return false } }, 60000)
    },
    /** A real runner for a personal agent, enrolled with the one-time code, in a scratch HOME and XDG folders under DIR. `harness: [name, script]`
     *  puts a scripted harness (a python3 script in this repository) on its PATH as `name`; `host` names its machine. */
    startRunner(code, { harness, host } = {}) {
      const env = { ...process.env, HOME: `${DIR}/home`, XDG_CONFIG_HOME: `${DIR}/config`, XDG_DATA_HOME: `${DIR}/xdg-data`, XDG_STATE_HOME: `${DIR}/state`, XDG_CACHE_HOME: `${DIR}/cache` }
      if (harness) {
        mkdirSync(`${DIR}/bin`, { recursive: true })
        writeFileSync(`${DIR}/bin/${harness[0]}`, `#!/bin/sh\nexec python3 '${REPO}/${harness[1]}' "$@"\n`, { mode: 0o755 })
        env.PATH = `${DIR}/bin:${process.env.PATH}`
      }
      this.runner = start('runner', [RUNNER, 'connect', BASE, '--code', code, ...(host ? ['--host', host] : [])], env)
    },
    /** A real pool (`cowork-runner pool …`, rootless podman under gVisor), with its own config and a short data folder: the sandboxes' sockets live
     *  under it, and a unix socket's path can't pass 108 characters. `args` are what follows cowork-runner, e.g. Add a pool's command. */
    startPool(args) {
      const data = `${homedir()}/.cache/cw-${name}-${PORT}`
      rmSync(data, { recursive: true, force: true })
      this.pool = start('pool', [RUNNER, ...args], { ...process.env, COWORK_RUNNER_CONFIG: `${DIR}/pool-config`, COWORK_RUNNER_DATA: data })
      return this.pool
    },
    /** Stops the runner (SIGTERM to its group, as a person's Ctrl+C), so the server sees it leave. */
    async stopRunner() { await stopGroup(this.runner) },
    /** Stops the server: SIGTERM lets it finish what it was doing (as a deploy does); SIGKILL is a crash. startServer starts it again. */
    async stopServer(signal = 'SIGTERM') { await stopGroup(this.server, signal) },
    /** A query against the scratch server's database (python3's sqlite3; no sqlite3 CLI needed). */
    sql(q) { return JSON.parse(execFileSync('python3', ['-I', '-c', 'import sqlite3,sys,json;c=sqlite3.connect(sys.argv[1]);print(json.dumps(c.execute(sys.argv[2]).fetchall()))', DB, q]).toString()) },
    tail(p, n = 20) { return (p?.log ?? '').split('\n').slice(-n).join('\n') },
    async stop() { for (const p of procs.reverse()) await stopGroup(p) },
  }
}
