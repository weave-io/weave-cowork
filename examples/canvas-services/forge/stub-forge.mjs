// A stub forge: just enough of a forge for forge-service to show and change pull requests, for trying the Forge and for CoWork's end-to-end
// checks. It keeps its pull requests in memory, starts with Lumen Labs' pull request 42 on lumen/checkout-app, and asks for its token on every
// call, as a real forge would. Not for real use.
//
//   STUB_FORGE_PORT=5890 STUB_FORGE_TOKEN=forge-token node stub-forge.mjs
//
//   GET  /repos/{owner}/{repo}/pulls/{n}             the pull request
//   POST /repos/{owner}/{repo}/pulls/{n}/merge       { method?, by? } merges it (409 if it isn't open)
//   POST /repos/{owner}/{repo}/pulls/{n}/comments    { text, by } comments on it
import { createServer } from 'node:http'

const port = Number(process.env.STUB_FORGE_PORT ?? 5890)
const token = process.env.STUB_FORGE_TOKEN ?? 'forge-token'

const pulls = new Map([['lumen/checkout-app#42', {
  repo: 'lumen/checkout-app', number: 42, title: 'Add Levy tax adapter', status: 'open', head: 'cowork/tax-apis', base: 'main', author: 'researcher',
  body: 'Adds a Levy adapter behind the levyTax flag and uses it in taxFor. Rounds per line, the same as refunds.',
  checks: [{ name: 'build', status: 'passed', took: '1 min 12 s' }, { name: 'test · 214 passed', status: 'passed', took: '2 min 40 s' }],
  files: 3, added: 84, removed: 12, comments: [],
}]])

const send = (res, status, body) => { res.writeHead(status, { 'content-type': 'application/json' }); res.end(JSON.stringify(body)) }
const read = req => new Promise(resolve => { let s = ''; req.on('data', c => { s += c }); req.on('end', () => { try { resolve(s ? JSON.parse(s) : {}) } catch { resolve({}) } }) })

createServer(async (req, res) => {
  if (req.headers.authorization !== `Bearer ${token}`) return send(res, 401, { error: 'Bad credentials' })
  const m = /^\/repos\/([^/]+\/[^/]+)\/pulls\/(\d+)(\/merge|\/comments)?$/.exec(new URL(req.url, 'http://forge').pathname)
  const pr = m && pulls.get(`${m[1]}#${m[2]}`)
  if (!pr) return send(res, 404, { error: 'Not found' })
  if (req.method === 'GET' && !m[3]) return send(res, 200, pr)
  if (req.method === 'POST' && m[3] === '/merge') {
    if (pr.status !== 'open') return send(res, 409, { error: `Pull request ${pr.number} is ${pr.status}, so it can't be merged.` })
    const b = await read(req)
    pr.status = 'merged'
    pr.merged = { at: new Date().toISOString(), commit: Math.random().toString(16).slice(2, 9), method: b.method ?? 'merge' }
    return send(res, 200, pr)
  }
  if (req.method === 'POST' && m[3] === '/comments') {
    const b = await read(req)
    if (!b.text) return send(res, 422, { error: 'A comment has text.' })
    pr.comments.push({ by: String(b.by ?? 'someone'), text: String(b.text), at: new Date().toISOString() })
    return send(res, 201, pr)
  }
  send(res, 405, { error: 'Not allowed' })
}).listen(port, '127.0.0.1', () => console.log(`stub forge on http://127.0.0.1:${port}`))
