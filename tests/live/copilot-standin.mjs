// A stand-in for GitHub and GitHub Copilot, for live checks and screenshots of "your Copilot plan, on this machine" without anyone's real
// account: GitHub's copilot_internal/user says the sign-in is alex-lumen's, on Copilot Business, and that Copilot's API is here; that API lists
// two models and streams a short answer to every chat call. It accepts only the stand-in's own token, which signIn() writes to the OpenCode
// sign-in file the server reads (COWORK_COPILOT_AUTH). Invented data only.
import { createServer } from 'node:http'
import { writeFileSync, rmSync } from 'node:fs'

export const STANDIN_TOKEN = 'gho_standin_alex_lumen_7Qx2'

/** Starts it on a free port; authPath is where the server's machine keeps OpenCode's sign-in (nothing there until signIn()). */
export async function startCopilotStandIn(authPath, { login = 'alex-lumen', plan = 'business', sku = 'copilot_for_business_seat_quota' } = {}) {
  const seen = []
  const server = createServer((req, res) => {
    let body = ''
    req.on('data', d => body += d)
    req.on('end', () => {
      const path = new URL(req.url, 'http://x').pathname
      seen.push({ method: req.method, path })
      const json = (status, value) => { res.writeHead(status, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(value)) }
      if (req.headers.authorization !== `Bearer ${STANDIN_TOKEN}`) return json(401, { message: 'Bad credentials' })
      if (req.method === 'GET' && path === '/copilot_internal/user') return json(200, { login, copilot_plan: plan, access_type_sku: sku, chat_enabled: true, endpoints: { api: url } })
      if (req.method === 'GET' && path === '/user') return json(200, { login, id: 4711 })
      if (req.method === 'GET' && path === '/models') return json(200, { data: [{ id: 'claude-haiku-4.5' }, { id: 'gpt-5-mini' }] })
      if (req.method === 'POST' && path === '/chat/completions') {
        const call = JSON.parse(body || '{}')
        const text = 'roundTax rounds each line to the cent with Math.round, so halves go up.'
        if (!call.stream) return json(200, { id: 'c1', object: 'chat.completion', model: call.model, choices: [{ index: 0, finish_reason: 'stop', message: { role: 'assistant', content: text } }], usage: { prompt_tokens: 12, completion_tokens: 14, total_tokens: 26 } })
        res.writeHead(200, { 'Content-Type': 'text/event-stream' })
        res.write(`data: ${JSON.stringify({ id: 'c1', object: 'chat.completion.chunk', model: call.model, choices: [{ index: 0, delta: { role: 'assistant', content: text } }] })}\n\n`)
        res.write(`data: ${JSON.stringify({ id: 'c1', object: 'chat.completion.chunk', model: call.model, choices: [{ index: 0, finish_reason: 'stop', delta: {} }], usage: { prompt_tokens: 12, completion_tokens: 14, total_tokens: 26 } })}\n\n`)
        return res.end('data: [DONE]\n\n')
      }
      json(404, { message: 'Not Found' })
    })
  })
  await new Promise(r => server.listen(0, '127.0.0.1', r))
  const url = `http://127.0.0.1:${server.address().port}`
  return {
    url, seen,
    signIn: () => writeFileSync(authPath, JSON.stringify({ 'github-copilot': { type: 'oauth', access: STANDIN_TOKEN, refresh: STANDIN_TOKEN, expires: 0 } })),
    signOut: () => rmSync(authPath, { force: true }),
    close: () => new Promise(r => server.close(r)),
  }
}
