// A stand-in for Linear on this machine, for the live checks of outside tools (access on demand, slice 4). The user decided (13 December
// 2026) to build and live-check against a stand-in first, as for GitHub, and to run a real Linear check later (docs/connections-linear.md).
// It does what CoWork's Linear package (Connections/Packages/linear) calls, the way Linear does it, in the shapes the real Linear answers with
// (checked 14 and 15 December 2026: an issue's identifier is its id, its internal id uuid, its team the team's name in team plus teamId; lists
// come as { issues: [...] }, { teams: [...] }; comments are made with save_comment; every tool says readOnlyHint):
//   - the authorize page /oauth/authorize?client_id&redirect_uri&response_type=code&scope&state&actor=app: a page with an Install button that
//     sends the admin back to redirect_uri with a code and the state (only for actor=app: CoWork's app acts as itself);
//   - POST /oauth/token (form): authorization_code and refresh_token grants, with the application's client id and secret; each answer has a
//     new access token (a day) and a new refresh token, and the refresh token before stops working;
//   - POST /mcp: a hosted MCP server (Streamable HTTP; tools/call answered as an event stream, as a Streamable HTTP server may), only with a
//     live access token, with the Linear tools CoWork's package reads: get_workspace, get_issue, list_issues, list_comments, list_teams,
//     list_projects (what names no team: account-wide), save_comment and save_issue, the issues LUM-142 (Checkout) and PAY-7 (Payments).
// Every MCP request is logged with whether its token was good, so a check can prove the tool gateway added it and the sandbox had none.
//   node tests/live/linear-standin.mjs [port]     (or import { startLinearStandIn } from it)
import http from 'node:http'
import { randomBytes } from 'node:crypto'

export const CLIENT_ID = 'lin-client-lumen', CLIENT_SECRET = 'lin-secret-' + 'standin-0123456789'
export const WORKSPACE = { id: 'org-lumen-labs', name: 'Lumen Labs', urlKey: 'lumen-labs' }
export const TEAMS = [
  { id: 'team-checkout', key: 'LUM', name: 'Checkout' }, { id: 'team-payments', key: 'PAY', name: 'Payments' }, { id: 'team-growth', key: 'GRO', name: 'Growth' },
  { id: 'team-design', key: 'DES', name: 'Design' }, { id: 'team-platform', key: 'PLA', name: 'Platform' }, { id: 'team-support', key: 'SUP', name: 'Support' },
]
const ISSUES = {
  'LUM-142': { team: 'team-checkout', title: 'Refunds round the whole order instead of each line', description: 'A refund of three lines rounds once, so it drifts by a cent from the receipt. Round each line, as receipts do.' },
  'PAY-7': { team: 'team-payments', title: 'Payouts in yen are off by one', description: 'Yen has no minor unit.' },
}

const TOOLS = [
  { name: 'get_workspace', description: 'Retrieve the workspace', annotations: { title: 'Get workspace', readOnlyHint: true },
    inputSchema: { type: 'object', properties: {} } },
  { name: 'get_issue', description: 'Retrieve detailed information about an issue by its ID or identifier (LUM-142)', annotations: { title: 'Get issue', readOnlyHint: true },
    inputSchema: { type: 'object', properties: { id: { type: 'string', description: 'The issue ID or identifier' } }, required: ['id'] } },
  { name: 'list_issues', description: 'List issues in the workspace, by team, state or a query', annotations: { title: 'List issues', readOnlyHint: true },
    inputSchema: { type: 'object', properties: { team: { type: 'string', description: 'Team name, key or ID' }, query: { type: 'string' }, limit: { type: 'number' } } } },
  { name: 'list_comments', description: 'List the comments of an issue', annotations: { title: 'List comments', readOnlyHint: true },
    inputSchema: { type: 'object', properties: { issueId: { type: 'string', description: 'The issue ID or identifier' } }, required: ['issueId'] } },
  { name: 'list_teams', description: 'List the teams in the workspace', annotations: { title: 'List teams', readOnlyHint: true },
    inputSchema: { type: 'object', properties: { limit: { type: 'number' }, cursor: { type: 'string' } } } },
  { name: 'list_projects', description: 'List projects in the workspace', annotations: { title: 'List projects', readOnlyHint: true },
    inputSchema: { type: 'object', properties: { team: { type: 'string', description: 'Team name, key or ID' }, limit: { type: 'number' } } } },
  { name: 'save_comment', description: 'Create a comment on an issue (markdown), or update one when id is given', annotations: { title: 'Save comment', readOnlyHint: false, destructiveHint: true },
    inputSchema: { type: 'object', properties: { id: { type: 'string' }, issueId: { type: 'string', description: 'The issue ID or identifier' }, body: { type: 'string', description: 'The comment, as markdown' } }, required: ['body'] } },
  { name: 'save_issue', description: 'Create an issue, or update one when id is given', annotations: { title: 'Save issue', readOnlyHint: false, destructiveHint: true },
    inputSchema: { type: 'object', properties: { id: { type: 'string' }, title: { type: 'string' }, team: { type: 'string' }, description: { type: 'string' }, state: { type: 'string' } } } },
]

export async function startLinearStandIn({ port = 0 } = {}) {
  const access = new Set(); let refresh = null
  const log = []                // { method, tool, args, token: 'good' | 'none' | 'bad' }
  const comments = {}           // identifier → [{ body, by }]
  const updated = Object.fromEntries(Object.keys(ISSUES).map(k => [k, '2026-12-14T10:42:00.000Z']))
  // someone edits an issue's description in Linear itself (writing together: a change outside, which the document notes)
  const editInLinear = (id, description) => { ISSUES[id].description = description; updated[id] = new Date().toISOString() }
  const me = { url: '', log, comments, access, close: null, issues: ISSUES, editInLinear }
  const token = (p) => p + randomBytes(12).toString('hex')
  const json = (res, status, body, headers = {}) => { res.writeHead(status, { 'Content-Type': 'application/json', ...headers }); res.end(JSON.stringify(body)) }
  const body = req => new Promise(r => { const chunks = []; req.on('data', d => chunks.push(d)); req.on('end', () => r(Buffer.concat(chunks).toString())) })
  const verdict = req => { const b = (req.headers.authorization ?? '').replace(/^Bearer /, ''); return !b ? 'none' : access.has(b) ? 'good' : 'bad' }
  const issue = id => { const i = ISSUES[id.toUpperCase()]; if (!i) return null; const t = TEAMS.find(t => t.id === i.team); return { id: id.toUpperCase(), uuid: 'uuid-' + id.toLowerCase(), title: i.title, description: i.description, updatedAt: updated[id.toUpperCase()], url: `https://linear.app/${WORKSPACE.urlKey}/issue/${id.toUpperCase()}`, priority: { value: 2, name: 'High' }, assignee: 'Rosa', status: 'Todo', team: t.name, teamId: t.id } }
  const text = (v, isError = false) => ({ content: [{ type: 'text', text: JSON.stringify(v) }], isError })
  const call = (name, a) => {
    switch (name) {
      case 'get_issue': return issue(a.id ?? '') ? text(issue(a.id)) : text({ error: `Issue ${a.id} not found` }, true)
      case 'get_workspace': return text({ id: WORKSPACE.id, name: WORKSPACE.name, url: `https://linear.app/${WORKSPACE.urlKey}` })
      case 'list_issues': { const t = TEAMS.find(t => [t.id, t.key, t.name].includes(a.team)); return text({ issues: Object.keys(ISSUES).filter(k => !t || ISSUES[k].team === t.id).map(issue), hasNextPage: false }) }
      case 'list_comments': return text({ comments: (comments[(a.issueId ?? '').toUpperCase()] ?? []).map((c, i) => ({ id: `comment-${i + 1}`, body: c.body, author: c.by })), hasNextPage: false })
      case 'list_projects': return text({ projects: [{ id: 'project-refunds', name: 'Refunds per line', status: 'In progress' }, { id: 'project-payouts', name: 'Payouts in every currency', status: 'Planned' }], hasNextPage: false })
      case 'list_teams': return text({ teams: TEAMS.map(t => ({ ...t, visibility: 'public' })), hasNextPage: false })
      case 'save_comment': {
        const id = (a.issueId ?? '').toUpperCase(); if (!ISSUES[id]) return text({ error: `Issue ${a.issueId} not found` }, true)
        ;(comments[id] ??= []).push({ body: a.body ?? '', by: 'CoWork' })
        return text({ id: `comment-${comments[id].length}`, body: a.body, author: 'CoWork' })
      }
      case 'save_issue': {
        const id = (a.id ?? '').toUpperCase()
        if (id && ISSUES[id]) { if (typeof a.description === 'string') { ISSUES[id].description = a.description; updated[id] = new Date().toISOString() } return text(issue(id)) }
        return text({ id: 'LUM-143', uuid: 'uuid-lum-143', title: a.title ?? '', team: 'Checkout', teamId: 'team-checkout' })
      }
      default: return text({ error: `Unknown tool ${name}` }, true)
    }
  }

  const server = http.createServer(async (req, res) => {
    const u = new URL(req.url, 'http://standin')
    try {
      if (u.pathname === '/oauth/authorize' && req.method === 'GET') {
        if (u.searchParams.get('client_id') !== CLIENT_ID) { res.writeHead(400, { 'Content-Type': 'text/plain' }); return res.end('Unknown OAuth application') }
        if (u.searchParams.get('actor') !== 'app') { res.writeHead(400, { 'Content-Type': 'text/plain' }); return res.end('This stand-in only installs apps that act as themselves (actor=app)') }
        const back = `${u.searchParams.get('redirect_uri')}?code=lin-code-${randomBytes(6).toString('hex')}&state=${encodeURIComponent(u.searchParams.get('state') ?? '')}`
        me.codes = [...(me.codes ?? []), new URL(back).searchParams.get('code')]
        res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
        return res.end(`<!doctype html><title>Authorize CoWork</title><body style="font:15px system-ui;padding:40px;background:#111;color:#eee"><h1>CoWork wants to be installed in ${WORKSPACE.name}</h1>
          <p>It will act as itself (an app), with ${u.searchParams.get('scope')}.</p><a id="install" href="${back.replace(/"/g, '&quot;')}" style="color:#8af">Install</a></body>`)
      }
      if (u.pathname === '/oauth/token' && req.method === 'POST') {
        const f = new URLSearchParams(await body(req))
        if (f.get('client_id') !== CLIENT_ID || f.get('client_secret') !== CLIENT_SECRET) return json(res, 401, { error: 'invalid_client' })
        const grant = f.get('grant_type')
        if (grant === 'authorization_code' && !(me.codes ?? []).includes(f.get('code'))) return json(res, 400, { error: 'invalid_grant', error_description: 'The code is not valid.' })
        if (grant === 'refresh_token' && (!refresh || f.get('refresh_token') !== refresh)) return json(res, 400, { error: 'invalid_grant', error_description: 'The refresh token is not valid.' })
        if (grant !== 'authorization_code' && grant !== 'refresh_token') return json(res, 400, { error: 'unsupported_grant_type' })
        if (grant === 'authorization_code') me.codes = me.codes.filter(c => c !== f.get('code'))
        const a = token('lin_oauth_'); access.add(a); refresh = token('lin_refresh_')
        return json(res, 200, { access_token: a, token_type: 'Bearer', expires_in: 86399, scope: 'read,write', refresh_token: refresh })
      }
      if (u.pathname === '/mcp') {
        if (req.method !== 'POST') { res.writeHead(405); return res.end() }
        const v = verdict(req); const msg = JSON.parse(await body(req))
        log.push({ method: msg.method, tool: msg.params?.name ?? null, args: msg.params?.arguments ?? null, token: v })
        if (v !== 'good') return json(res, 401, { error: 'invalid_token' }, { 'WWW-Authenticate': 'Bearer error="invalid_token"' })
        if (msg.id === undefined) { res.writeHead(202); return res.end() }
        let result
        if (msg.method === 'initialize') result = { protocolVersion: msg.params?.protocolVersion ?? '2025-06-18', capabilities: { tools: { listChanged: false } }, serverInfo: { name: 'linear-standin', version: '1.0.0' } }
        else if (msg.method === 'tools/list') result = { tools: TOOLS }
        else if (msg.method === 'tools/call') {
          result = call(msg.params?.name ?? '', msg.params?.arguments ?? {})
          // answered as an event stream, as a Streamable HTTP server may answer any request
          res.writeHead(200, { 'Content-Type': 'text/event-stream', 'Mcp-Session-Id': 'standin-session' })
          return res.end(`event: message\ndata: ${JSON.stringify({ jsonrpc: '2.0', id: msg.id, result })}\n\n`)
        } else if (msg.method === 'ping') result = {}
        else return json(res, 200, { jsonrpc: '2.0', id: msg.id, error: { code: -32601, message: 'Method not found' } })
        return json(res, 200, { jsonrpc: '2.0', id: msg.id, result }, { 'Mcp-Session-Id': 'standin-session' })
      }
      res.writeHead(404); res.end()
    } catch (e) { res.writeHead(500, { 'Content-Type': 'text/plain' }); res.end(String(e?.stack ?? e)) }
  })
  await new Promise(r => server.listen(port, '127.0.0.1', r))
  me.url = `http://127.0.0.1:${server.address().port}`
  me.close = () => new Promise(r => server.close(() => r()))
  return me
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const s = await startLinearStandIn({ port: Number(process.argv[2] ?? 0) })
  console.log(`Linear stand-in at ${s.url} (client ${CLIENT_ID})`)
}
