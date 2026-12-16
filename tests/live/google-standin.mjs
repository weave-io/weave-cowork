// A stand-in for Google on this machine, for the live checks of a connection package over several MCP servers with a lookup
// (examples/connection-packages/google-docs). It does what CoWork does with Google, the way Google does it, in the shapes Google's MCP servers
// publish (their tools/list, read without signing in on 16 December 2026; get_file_metadata's sharedDriveId is "only populated for items in
// shared drives", and whether a real call fills it is one of the facts the real check settles):
//   - the authorize page /o/oauth2/v2/auth?client_id&redirect_uri&response_type=code&scope&state&access_type=offline&prompt=consent: an Allow link
//     that sends the admin back to redirect_uri with a code and the state;
//   - POST /token (form): authorization_code gives an access token, a refresh token and an OpenID Connect ID token naming CoWork's account
//     (cowork@lumenlabs.example); refresh_token gives a new access token and keeps the refresh token, as Google does;
//   - Drive's MCP server at /drive/mcp/v1 (list_shared_drives, get_file_metadata, search_files, read_file_content) and Docs' at /docs/mcp/v1
//     (read_doc, update_doc), only with a live access token. Lumen Labs has shared drives Checkout and Finance; Refund rules is in Checkout,
//     Payroll in Finance, My notes in no shared drive.
// Every MCP request is logged with its server, tool, arguments and whether its token was good.
//   node tests/live/google-standin.mjs [port]     (or import { startGoogleStandIn } from it)
import http from 'node:http'
import { randomBytes } from 'node:crypto'

export const CLIENT_ID = 'g-client-lumen.apps.example', CLIENT_SECRET = 'g-secret-' + 'standin-0123456789'
export const ACCOUNT = { email: 'cowork@lumenlabs.example', sub: '104-cowork' }
export const DRIVES = [{ id: 'drive-checkout', name: 'Checkout' }, { id: 'drive-finance', name: 'Finance' }]
const FILES = [
  { id: 'doc-refund-rules', title: 'Refund rules', drive: 'drive-checkout', text: 'Section 3, Rounding: refunds are rounded once, on the order total.' },
  { id: 'doc-payroll', title: 'Payroll', drive: 'drive-finance', text: 'Payroll runs on the 25th.' },
  { id: 'doc-my-notes', title: 'My notes', drive: null, text: 'Ideas for the refund page.' },
]
const tool = (name, readOnly, props) => ({ name, description: name.replace(/_/g, ' '), annotations: { readOnlyHint: readOnly }, inputSchema: { type: 'object', properties: Object.fromEntries(props.map(p => [p, { type: 'string' }])) } })
const DRIVE_TOOLS = [tool('list_shared_drives', true, ['pageSize', 'pageToken']), tool('get_file_metadata', true, ['fileId']), tool('search_files', true, ['query']), tool('read_file_content', true, ['fileId'])]
const DOCS_TOOLS = [
  { name: 'read_doc', description: 'Reads a document. documentId is the same as file_id from Drive tools.', annotations: { readOnlyHint: true }, inputSchema: { type: 'object', properties: { documentId: { type: 'string' } }, required: ['documentId'] } },
  { name: 'update_doc', description: 'Update document content with documents.batchUpdate requests, like [{ "insertText": { "location": { "index": 1 }, "text": "…" } }].', annotations: { readOnlyHint: false },
    inputSchema: { type: 'object', properties: { documentId: { type: 'string' }, requests: { type: 'array', items: { type: 'object' } } }, required: ['documentId', 'requests'] } },
]

export async function startGoogleStandIn({ port = 0 } = {}) {
  const access = new Set(); let refresh = null; const codes = new Set()
  const log = []
  const me = { url: '', log, files: FILES, close: null }
  const token = p => p + randomBytes(12).toString('hex')
  const b64 = o => Buffer.from(JSON.stringify(o)).toString('base64url')
  const json = (res, status, body) => { res.writeHead(status, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(body)) }
  const body = req => new Promise(r => { const c = []; req.on('data', d => c.push(d)); req.on('end', () => r(Buffer.concat(c).toString())) })
  const fileJson = f => ({ id: f.id, title: f.title, mimeType: 'application/vnd.google-apps.document', ...(f.drive ? { sharedDriveId: f.drive } : {}) })
  const text = (v, isError = false) => ({ content: [{ type: 'text', text: JSON.stringify(v) }], isError })
  const call = (server, name, a) => {
    const f = FILES.find(x => x.id === (a.fileId ?? a.documentId))
    if (['get_file_metadata', 'read_file_content', 'read_doc', 'update_doc'].includes(name) && !f) return text({ error: `File not found: ${a.fileId ?? a.documentId}` }, true)
    switch (name) {
      case 'list_shared_drives': return text({ sharedDrives: DRIVES })
      case 'get_file_metadata': return text(fileJson(f))
      case 'search_files': return text({ files: FILES.filter(x => !a.query || x.title.toLowerCase().includes(String(a.query).toLowerCase()) || x.text.toLowerCase().includes(String(a.query).toLowerCase())).map(fileJson) })
      case 'read_file_content': return text({ title: f.title, fileContent: f.text, ...(f.drive ? { sharedDriveId: f.drive } : {}) })
      case 'read_doc': return text({ content: { title: f.title, text: f.text } })
      case 'update_doc': {
        for (const r of a.requests ?? []) if (r?.insertText?.text) f.text = f.text + ' ' + r.insertText.text
        return text({ replies: (a.requests ?? []).map(() => ({})) })
      }
      default: return text({ error: `Unknown tool ${name}` }, true)
    }
  }
  const server = http.createServer(async (req, res) => {
    const u = new URL(req.url, 'http://google')
    try {
      if (u.pathname === '/o/oauth2/v2/auth' && req.method === 'GET') {
        if (u.searchParams.get('client_id') !== CLIENT_ID) { res.writeHead(400, { 'Content-Type': 'text/plain' }); return res.end('Unknown OAuth client') }
        if (!(u.searchParams.get('scope') ?? '').split(' ').includes('openid')) { res.writeHead(400, { 'Content-Type': 'text/plain' }); return res.end('This stand-in names the account only with openid') }
        const code = 'g-code-' + randomBytes(6).toString('hex'); codes.add(code)
        const back = `${u.searchParams.get('redirect_uri')}?code=${code}&state=${encodeURIComponent(u.searchParams.get('state') ?? '')}`
        res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
        return res.end(`<!doctype html><title>Sign in</title><body style="font:15px system-ui;padding:40px"><h1>CoWork wants to access your Google Account</h1>
          <p>${ACCOUNT.email} · ${u.searchParams.get('scope')}</p><a id="allow" href="${back.replace(/"/g, '&quot;')}">Allow</a></body>`)
      }
      if (u.pathname === '/token' && req.method === 'POST') {
        const f = new URLSearchParams(await body(req))
        if (f.get('client_id') !== CLIENT_ID || f.get('client_secret') !== CLIENT_SECRET) return json(res, 401, { error: 'invalid_client' })
        const grant = f.get('grant_type')
        if (grant === 'authorization_code') {
          if (!codes.delete(f.get('code'))) return json(res, 400, { error: 'invalid_grant', error_description: 'Bad Request' })
          const a = token('ya29.standin-'); access.add(a); refresh = token('1//standin-')
          return json(res, 200, { access_token: a, expires_in: 3599, token_type: 'Bearer', refresh_token: refresh, scope: f.get('scope') ?? '',
            id_token: `${b64({ alg: 'RS256', typ: 'JWT' })}.${b64({ iss: 'https://accounts.google.com', aud: CLIENT_ID, ...ACCOUNT })}.standin` })
        }
        if (grant === 'refresh_token' && f.get('refresh_token') === refresh) { const a = token('ya29.standin-'); access.add(a); return json(res, 200, { access_token: a, expires_in: 3599, token_type: 'Bearer' }) }
        return json(res, 400, { error: 'invalid_grant' })
      }
      const mcp = u.pathname === '/drive/mcp/v1' ? 'drive' : u.pathname === '/docs/mcp/v1' ? 'docs' : null
      if (mcp && req.method === 'POST') {
        const bearer = (req.headers.authorization ?? '').replace(/^Bearer /, '')
        const good = access.has(bearer)
        const msg = JSON.parse(await body(req))
        log.push({ server: mcp, method: msg.method, tool: msg.params?.name ?? null, args: msg.params?.arguments ?? null, token: !bearer ? 'none' : good ? 'good' : 'bad' })
        if (!good) return json(res, 401, { error: { code: 401, message: 'Request had invalid authentication credentials.' } })
        if (msg.id === undefined) { res.writeHead(202); return res.end() }
        let result
        if (msg.method === 'initialize') result = { protocolVersion: msg.params?.protocolVersion ?? '2025-06-18', capabilities: { tools: { listChanged: false } }, serverInfo: { name: `${mcp}-standin` } }
        else if (msg.method === 'tools/list') result = { tools: mcp === 'drive' ? DRIVE_TOOLS : DOCS_TOOLS }
        else if (msg.method === 'tools/call') result = call(mcp, msg.params?.name ?? '', msg.params?.arguments ?? {})
        else return json(res, 200, { jsonrpc: '2.0', id: msg.id, error: { code: -32601, message: 'Method not found' } })
        return json(res, 200, { jsonrpc: '2.0', id: msg.id, result })
      }
      res.writeHead(404); res.end()
    } catch (e) { res.writeHead(500, { 'Content-Type': 'text/plain' }); res.end(String(e?.stack ?? e)) }
  })
  await new Promise(r => server.listen(port, '127.0.0.1', r))
  me.url = `http://127.0.0.1:${server.address().port}`
  /** The settings that move the Google Docs package to this stand-in: every address to its origin, and each MCP server to its own path. */
  me.env = { COWORK_CONNECTIONPACKAGES__GOOGLE_DOCS__ORIGIN: me.url, COWORK_CONNECTIONPACKAGES__GOOGLE_DOCS__MCP__DOCS: `${me.url}/docs/mcp/v1`, COWORK_CONNECTIONPACKAGES__GOOGLE_DOCS__MCP__DRIVE: `${me.url}/drive/mcp/v1` }
  me.close = () => new Promise(r => server.close(() => r()))
  return me
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const s = await startGoogleStandIn({ port: Number(process.argv[2] ?? 0) })
  console.log(`Google stand-in at ${s.url} (client ${CLIENT_ID})`)
}
