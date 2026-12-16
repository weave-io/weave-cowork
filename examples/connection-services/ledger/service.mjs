// ledger-service: the Ledger connection package's service. Ledger, Lumen Labs' invoicing system, has no MCP server, so this process carries out
// the package's tools (find_invoices, get_invoice, issue_credit_note, add_note) with its own token for Ledger, which never reaches CoWork or a
// sandbox. It speaks the connection protocol (CoWork.Contracts/ConnectionProtocol.cs) over SignalR, connecting out to CoWork like a pool: no
// open port. CoWork checks every call against the task's access, asks whoever answers for the agent, and adds who asked before a call gets here.
//
//   node service.mjs --server http://localhost:5880 --code ABCD-1234     the first time: trades the one-time code for a token, kept in --home
//   node service.mjs --server http://localhost:5880                      after that
//
// Ledger: LEDGER_URL (default http://127.0.0.1:5891, the stub) and LEDGER_TOKEN; LEDGER_SERVICE_HOST names where it runs for the admin's list.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs'
import { hostname } from 'node:os'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'

const here = dirname(fileURLToPath(import.meta.url))
const arg = name => { const i = process.argv.indexOf(`--${name}`); return i > 0 ? process.argv[i + 1] : undefined }
const server = (arg('server') ?? process.env.COWORK_URL ?? 'http://localhost:5880').replace(/\/$/, '')
const home = arg('home') ?? process.env.LEDGER_SERVICE_HOME ?? join(here, '.ledger-service')
const ledgerUrl = (process.env.LEDGER_URL ?? 'http://127.0.0.1:5891').replace(/\/$/, '')
const ledgerToken = process.env.LEDGER_TOKEN ?? 'ledger-token'
const manifest = JSON.parse(readFileSync(join(here, 'package', 'connection.json'), 'utf8'))
const PROTOCOL = 1

// ---- enrolling: a one-time code for a token, once ----
async function token() {
  const file = join(home, 'token')
  if (existsSync(file)) return readFileSync(file, 'utf8').trim()
  const code = arg('code') ?? process.env.COWORK_CODE
  if (!code) throw new Error('ledger-service has no token yet: start it with --code and the one-time code an admin got when they installed Ledger.')
  const res = await fetch(`${server}/api/connection-services/enrol`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ code, host: process.env.LEDGER_SERVICE_HOST ?? hostname() }) })
  const body = await res.json()
  if (!res.ok) throw new Error(`CoWork refused the code: ${body.error}`)
  mkdirSync(home, { recursive: true, mode: 0o700 })
  writeFileSync(file, body.token, { mode: 0o600 })
  console.log(`enrolled as ${body.name}`)
  return body.token
}

// ---- Ledger, with ledger-service's own token ----
async function ledger(path, body) {
  const res = await fetch(`${ledgerUrl}${path}`, {
    method: body ? 'POST' : 'GET', headers: { authorization: `Bearer ${ledgerToken}`, 'content-type': 'application/json' }, body: body ? JSON.stringify(body) : undefined,
  })
  const json = await res.json().catch(() => ({}))
  if (!res.ok) throw new Error(json.error ?? `Ledger answered ${res.status}`)
  return json
}
const bookOf = async name => (await ledger('/books')).find(b => [b.id, b.key, b.name].some(x => x.toLowerCase() === String(name ?? '').toLowerCase()))
const invoiceOf = async number => ledger(`/invoices/${encodeURIComponent(number ?? '')}`)
const item = i => ({ resource: i.book, number: i.number, customer: i.customer, total: i.total, currency: i.currency, roundingDifference: i.roundingDifference, creditNotes: i.creditNotes })

// ---- the connection protocol ----
const hub = new HubConnectionBuilder()
  .withUrl(`${server}/hubs/connections`, { accessTokenFactory: () => token() })
  .withAutomaticReconnect({ nextRetryDelayInMilliseconds: ctx => Math.min(1000 * 2 ** ctx.previousRetryCount, 15000) })
  .configureLogging(LogLevel.Warning)
  .build()

// Account: who ledger-service is in Ledger
hub.on('Account', async () => {
  try { const me = await ledger('/me'); return { name: `${me.company}${me.company.endsWith('s') ? "'" : "'s"} Ledger, as ${me.id}`, id: me.id } }
  catch (e) { return { problem: e.message } }
})
// Reach: the books
hub.on('Reach', async () => {
  try { return { resources: (await ledger('/books')).map(b => ({ id: b.id, name: b.name, key: b.key })) } }
  catch (e) { return { problem: e.message } }
})
// Place: which book a call about an invoice is in
hub.on('Place', async p => {
  try { return { resources: [(await invoiceOf(p.arguments?.invoice)).book] } }
  catch (e) { return { resources: [], problem: e.message } }
})
// Call: a call CoWork allowed, with who asked already in its arguments
hub.on('Call', async c => {
  const a = c.arguments ?? {}
  try {
    switch (c.tool) {
      case 'find_invoices': {
        const book = await bookOf(a.book)
        if (!book) return { ok: false, text: `Ledger has no book ${a.book}: EU or US.` }
        const found = await ledger(`/books/${book.id}/invoices?customer=${encodeURIComponent(a.customer ?? '')}${a.roundingDifference ? '&rounding=1' : ''}`)
        return { ok: true, text: `${found.length} invoice${found.length === 1 ? '' : 's'} in the ${book.name} book (${book.entity}).`, items: found.map(item) }
      }
      case 'get_invoice': return { ok: true, text: null, items: [item(await invoiceOf(a.invoice))] }
      case 'issue_credit_note': {
        const note = await ledger(`/invoices/${encodeURIComponent(a.invoice)}/credit-notes`, { amount: a.amount, reason: a.reason })
        console.log(`issued ${note.number} for ${note.invoice}, for ${c.onBehalfOf?.name ?? 'someone'}`)
        return { ok: true, text: `Issued credit note ${note.number}: ${note.amount} ${note.currency} to ${note.customer} for ${note.invoice}.` }
      }
      case 'add_note': {
        await ledger(`/invoices/${encodeURIComponent(a.invoice)}/notes`, { text: a.text })
        return { ok: true, text: `Added a note to ${a.invoice}.` }
      }
      default: return { ok: false, text: `ledger-service has no tool ${c.tool}.` }
    }
  } catch (e) { return { ok: false, text: e.message } }
})
hub.on('Revoked', () => { console.error('CoWork revoked ledger-service\'s token: its package was removed.'); process.exit(1) })

async function declare() {
  const r = await hub.invoke('Declare', { protocol: PROTOCOL, manifest })
  if (!r.ok) { console.error(`CoWork won't take ledger-service: ${r.problem}`); process.exit(1) }
  console.log(`ledger-service is connected to ${server} (connection protocol ${r.protocol})`)
}
hub.onreconnected(() => declare().catch(e => console.error(e.message)))
try { await hub.start(); await declare() }
catch (e) { console.error(e.message); process.exit(1) }
