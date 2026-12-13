// A stand-in for GitHub on this machine, for the live checks of connections and access on demand (access on demand, slice 3). The user decided
// (13 December 2026) to build and live-check against a stand-in first, and to run a real GitHub check later (docs/connections-github.md).
// It does what CoWork's GitHub connection kind calls, the way GitHub does it:
//   - the app: CoWork's app, id 4242, named cowork-lumen, its private key made here (written to <dir>/app.pem for the admin to paste);
//   - the install page /apps/cowork-lumen/installations/new?state=…: a page with an Install button that sends the admin to the app's Setup
//     URL (CoWork's connect callback) with installation_id=77 and the state;
//   - GET /app/installations/:id and POST /app/installations/:id/access_tokens: only with a JSON Web Token signed by the app's key (RS256,
//     issued by the app's id, not expired); a token is narrowed to the repositories and permissions asked for, and valid for an hour;
//   - GET /installation/repositories with an installation token: lumen-labs' repositories;
//   - git smart HTTP for each bare repository under <dir>/repos/lumen-labs/*.git (git http-backend behind it), only with an installation token
//     as the basic-auth password (x-access-token:<token>) that reaches that repository: fetch needs contents read, push contents write.
// Every git request is logged with whether its token was good, so a check can prove that the git proxy added one and the sandbox had none.
//   node tests/live/github-standin.mjs <dir> [port] [setup-url]     (or import { startGitHubStandIn } from it)
import http from 'node:http'
import { spawn, execFileSync } from 'node:child_process'
import { generateKeyPairSync, createVerify, randomBytes } from 'node:crypto'
import { mkdirSync, writeFileSync, existsSync, readdirSync } from 'node:fs'

export const APP_ID = '4242', APP_NAME = 'cowork-lumen', ORG = 'lumen-labs', INSTALLATION = 77

/** Makes a bare repository lumen-labs/<name>.git under <dir>/repos with the given files on main (a commit by Alex). */
export function seedRepository(dir, name, files) {
  const env = { ...process.env, GIT_AUTHOR_NAME: 'Alex', GIT_AUTHOR_EMAIL: 'alex@lumen.example', GIT_COMMITTER_NAME: 'Alex', GIT_COMMITTER_EMAIL: 'alex@lumen.example' }
  const work = `${dir}/seed/${name}`; mkdirSync(work, { recursive: true })
  execFileSync('git', ['init', '-q', '-b', 'main'], { cwd: work, env })
  for (const [path, text] of Object.entries(files)) { mkdirSync(`${work}/${path}`.replace(/\/[^/]+$/, ''), { recursive: true }); writeFileSync(`${work}/${path}`, text) }
  execFileSync('git', ['add', '.'], { cwd: work, env }); execFileSync('git', ['commit', '-q', '-m', 'First version'], { cwd: work, env })
  const bare = `${dir}/repos/${ORG}/${name}.git`; mkdirSync(`${dir}/repos/${ORG}`, { recursive: true })
  execFileSync('git', ['clone', '-q', '--bare', work, bare], { env })
  return bare
}

export async function startGitHubStandIn({ dir, port = 0, setupUrl = '' }) {
  mkdirSync(`${dir}/repos/${ORG}`, { recursive: true })
  const { publicKey, privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048, publicKeyEncoding: { type: 'spki', format: 'pem' }, privateKeyEncoding: { type: 'pkcs1', format: 'pem' } })
  writeFileSync(`${dir}/app.pem`, privateKey, { mode: 0o600 })
  const tokens = new Map()            // token → { repositories: string[] | null, permissions, expires }
  const log = []                      // { method, path, service, token: 'good' | 'none' | 'bad' | 'narrow', repo }
  const me = { url: '', privateKey, log, tokens, setupUrl, close: null }

  const b64 = s => Buffer.from(s.replace(/-/g, '+').replace(/_/g, '/'), 'base64')
  const fromTheApp = req => {
    const [h, c, sig] = (req.headers.authorization ?? '').replace(/^Bearer /, '').split('.')
    if (!sig) return false
    const v = createVerify('RSA-SHA256'); v.update(`${h}.${c}`)
    if (!v.verify(publicKey, b64(sig))) return false
    const claims = JSON.parse(b64(c).toString())
    return claims.iss === APP_ID && claims.exp > Date.now() / 1000
  }
  const json = (res, status, body) => { res.writeHead(status, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(body)) }
  const body = req => new Promise(r => { const chunks = []; req.on('data', d => chunks.push(d)); req.on('end', () => r(Buffer.concat(chunks))) })
  const repos = () => existsSync(`${dir}/repos/${ORG}`) ? readdirSync(`${dir}/repos/${ORG}`).filter(n => n.endsWith('.git')).map(n => n.slice(0, -4)).sort() : []

  const server = http.createServer(async (req, res) => {
    const u = new URL(req.url, 'http://standin')
    try {
      // the app's install page: what GitHub shows an organisation owner, reduced to the one button
      let m = /^\/apps\/([^/]+)\/installations\/new$/.exec(u.pathname)
      if (m && req.method === 'GET') {
        const back = `${me.setupUrl}?installation_id=${INSTALLATION}&setup_action=install&state=${encodeURIComponent(u.searchParams.get('state') ?? '')}`
        res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
        res.end(`<!doctype html><meta charset="utf-8"><title>Install ${m[1]}</title><body style="font:15px system-ui;margin:48px">
          <p style="color:#666">A stand-in for GitHub, on this machine</p><h1>Install ${m[1]}</h1><p>on <b>${ORG}</b>, for all repositories: ${repos().join(', ') || 'none yet'}.</p>
          <p>It asks for: Contents (read and write) and Metadata (read).</p><a id="install" href="${back}" style="display:inline-block;padding:8px 16px;background:#1f883d;color:#fff;border-radius:6px;text-decoration:none">Install</a></body>`)
        return
      }
      m = /^\/app\/installations\/(\d+)$/.exec(u.pathname)
      if (m && req.method === 'GET') {
        if (!fromTheApp(req)) return json(res, 401, { message: 'Bad credentials' })
        if (Number(m[1]) !== INSTALLATION) return json(res, 404, { message: 'Not Found' })
        return json(res, 200, { id: INSTALLATION, account: { login: ORG, type: 'Organization' } })
      }
      m = /^\/app\/installations\/(\d+)\/access_tokens$/.exec(u.pathname)
      if (m && req.method === 'POST') {
        if (!fromTheApp(req)) return json(res, 401, { message: 'Bad credentials' })
        if (Number(m[1]) !== INSTALLATION) return json(res, 404, { message: 'Not Found' })
        const asked = JSON.parse((await body(req)).toString() || '{}')
        if ((asked.repositories ?? []).some(r => !repos().includes(r))) return json(res, 422, { message: 'There is at least one repository that does not exist or is not accessible to the parent installation.' })
        const token = 'ghs_' + randomBytes(18).toString('hex'), expires = Date.now() + 3600_000
        tokens.set(token, { repositories: asked.repositories ?? null, permissions: asked.permissions ?? {}, expires })
        return json(res, 201, { token, expires_at: new Date(expires).toISOString().replace(/\.\d+Z$/, 'Z'), permissions: asked.permissions, repositories: (asked.repositories ?? []).map(name => ({ name, full_name: `${ORG}/${name}` })) })
      }
      if (u.pathname === '/installation/repositories' && req.method === 'GET') {
        const t = tokens.get((req.headers.authorization ?? '').replace(/^(Bearer|token) /, ''))
        if (!t || t.expires < Date.now()) return json(res, 401, { message: 'Bad credentials' })
        const list = repos().map(name => ({ name, full_name: `${ORG}/${name}`, private: true, default_branch: 'main', owner: { login: ORG } }))
        return json(res, 200, { total_count: list.length, repositories: list })
      }
      // git smart HTTP: /lumen-labs/<repo>.git/info/refs?service=…, /git-upload-pack, /git-receive-pack
      m = /^\/([^/]+)\/([^/]+?)(?:\.git)?\/(info\/refs|git-upload-pack|git-receive-pack)$/.exec(u.pathname)
      if (m) {
        const [, owner, repo, what] = m
        const service = what === 'info/refs' ? u.searchParams.get('service') : what
        const auth = req.headers.authorization ?? ''
        const password = auth.startsWith('Basic ') ? Buffer.from(auth.slice(6), 'base64').toString().split(':').slice(1).join(':') : null
        const t = password ? tokens.get(password) : null
        const write = service === 'git-receive-pack'
        const verdict = !password ? 'none' : !t || t.expires < Date.now() ? 'bad'
          : (t.repositories && !t.repositories.includes(repo)) || owner !== ORG || (write && t.permissions.contents !== 'write') ? 'narrow' : 'good'
        log.push({ method: req.method, path: u.pathname, service, token: verdict, repo: `${owner}/${repo}`, at: Date.now() })
        if (verdict !== 'good') {
          res.writeHead(verdict === 'narrow' ? 403 : 401, { 'Content-Type': 'text/plain', ...(verdict === 'narrow' ? {} : { 'WWW-Authenticate': 'Basic realm="GitHub"' }) })
          res.end(verdict === 'narrow' ? `Permission to ${owner}/${repo}.git denied to ${APP_NAME}[bot].\n` : 'Invalid username or token.\n')
          return
        }
        const cgi = spawn('git', ['http-backend'], {
          env: {
            ...process.env, GIT_PROJECT_ROOT: `${dir}/repos`, GIT_HTTP_EXPORT_ALL: '1', PATH_INFO: `/${owner}/${repo}.git/${what}`, QUERY_STRING: u.search.slice(1),
            REQUEST_METHOD: req.method, CONTENT_TYPE: req.headers['content-type'] ?? '', REMOTE_USER: `${APP_NAME}[bot]`, REMOTE_ADDR: '127.0.0.1',
            HTTP_GIT_PROTOCOL: req.headers['git-protocol'] ?? '', HTTP_CONTENT_ENCODING: req.headers['content-encoding'] ?? '',
            ...(req.headers['content-length'] ? { CONTENT_LENGTH: req.headers['content-length'] } : {}),
            GIT_CONFIG_COUNT: '1', GIT_CONFIG_KEY_0: 'http.receivepack', GIT_CONFIG_VALUE_0: 'true',
          },
        })
        req.pipe(cgi.stdin)
        let head = Buffer.alloc(0), started = false
        cgi.stdout.on('data', d => {
          if (started) { res.write(d); return }
          head = Buffer.concat([head, d])
          const end = head.indexOf('\r\n\r\n') >= 0 ? head.indexOf('\r\n\r\n') : head.indexOf('\n\n')
          if (end < 0) return
          const sep = head[end] === 13 ? 4 : 2
          const headers = {}; let status = 200
          for (const line of head.subarray(0, end).toString().split(/\r?\n/)) {
            const i = line.indexOf(':'); if (i < 0) continue
            const k = line.slice(0, i).trim(), v = line.slice(i + 1).trim()
            if (k.toLowerCase() === 'status') status = parseInt(v, 10); else headers[k] = v
          }
          res.writeHead(status, headers); started = true
          res.write(head.subarray(end + sep))
        })
        cgi.stderr.on('data', d => process.stderr.write(`[github stand-in] ${d}`))
        cgi.on('close', () => res.end())
        return
      }
      json(res, 404, { message: 'Not Found' })
    } catch (e) { json(res, 500, { message: String(e) }) }
  })
  await new Promise(r => server.listen(port, '127.0.0.1', r))
  me.url = `http://127.0.0.1:${server.address().port}`
  me.close = () => new Promise(r => server.close(r))
  return me
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const [dir, port, setupUrl] = process.argv.slice(2)
  if (!dir) { console.error('node tests/live/github-standin.mjs <dir> [port] [setup-url]'); process.exit(2) }
  const s = await startGitHubStandIn({ dir, port: Number(port ?? 0), setupUrl: setupUrl ?? '' })
  if (!existsSync(`${dir}/repos/${ORG}/checkout-app.git`)) seedRepository(dir, 'checkout-app', { 'README.md': '# checkout-app\n' })
  console.log(`GitHub stand-in at ${s.url}; the app's private key is ${dir}/app.pem`)
}
