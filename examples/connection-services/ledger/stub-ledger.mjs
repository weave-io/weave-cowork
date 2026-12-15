// A stub of Ledger, Lumen Labs' in-house invoicing system (invented), to try ledger-service against. It has no MCP server: an HTTP API that
// takes only its own token (LEDGER_TOKEN), which ledger-service holds and CoWork never sees. Two books, EU (Lumen Labs B.V.) and US (Lumen Labs
// Inc.), and a few invoices; two in EU were refunded with the total rounded once instead of each line.
//   node stub-ledger.mjs [port]          (default 5891; or import { startStubLedger } from it)
import http from 'node:http'

export const LEDGER_TOKEN = process.env.LEDGER_TOKEN ?? 'ledger-token'

export async function startStubLedger({ port = 0, token = LEDGER_TOKEN } = {}) {
  const books = [{ id: 'eu', name: 'EU book', key: 'EU', entity: 'Lumen Labs B.V.' }, { id: 'us', name: 'US book', key: 'US', entity: 'Lumen Labs Inc.' }]
  const invoices = [
    { number: 'INV-2041', book: 'eu', customer: 'Kestrel Coffee', total: 48.30, currency: 'EUR', roundingDifference: 1.84, notes: [], creditNotes: [] },
    { number: 'INV-2057', book: 'eu', customer: 'Fernhill Books', total: 112.00, currency: 'EUR', roundingDifference: 0.92, notes: [], creditNotes: [] },
    { number: 'INV-2063', book: 'eu', customer: 'Harbour Bakery', total: 21.50, currency: 'EUR', roundingDifference: 0, notes: [], creditNotes: [] },
    { number: 'INV-3102', book: 'us', customer: 'Pinecrest Tools', total: 230.00, currency: 'USD', roundingDifference: 0.41, notes: [], creditNotes: [] },
  ]
  let nextCredit = 311
  const log = []                // every request, and whether its token was good
  const me = { url: '', log, invoices, close: null }
  const json = (res, status, body) => { res.writeHead(status, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(body)) }
  const body = req => new Promise(r => { const chunks = []; req.on('data', d => chunks.push(d)); req.on('end', () => { try { r(JSON.parse(Buffer.concat(chunks).toString() || '{}')) } catch { r({}) } }) })
  const server = http.createServer(async (req, res) => {
    const u = new URL(req.url, 'http://ledger')
    const good = req.headers.authorization === `Bearer ${token}`
    log.push({ method: req.method, path: u.pathname, token: good ? 'good' : 'bad' })
    if (!good) return json(res, 401, { error: 'Ledger needs its token.' })
    const parts = u.pathname.split('/').filter(Boolean)
    if (u.pathname === '/me') return json(res, 200, { id: 'svc-cowork', company: 'Lumen Labs' })
    if (u.pathname === '/books') return json(res, 200, books)
    if (parts[0] === 'books' && parts[2] === 'invoices' && req.method === 'GET') {
      const customer = (u.searchParams.get('customer') ?? '').toLowerCase()
      return json(res, 200, invoices.filter(i => i.book === parts[1] && i.customer.toLowerCase().includes(customer) && (u.searchParams.get('rounding') !== '1' || i.roundingDifference > 0)))
    }
    const inv = parts[0] === 'invoices' ? invoices.find(i => i.number === (parts[1] ?? '').toUpperCase()) : null
    if (parts[0] === 'invoices' && !inv) return json(res, 404, { error: `There's no invoice ${parts[1]}.` })
    if (inv && parts.length === 2 && req.method === 'GET') return json(res, 200, inv)
    if (inv && parts[2] === 'credit-notes' && req.method === 'POST') {
      const b = await body(req)
      if (!(b.amount > 0) || b.amount > inv.total) return json(res, 400, { error: `A credit note on ${inv.number} is more than 0 and at most ${inv.total}.` })
      const note = { number: `CN-${nextCredit++}`, amount: b.amount, reason: b.reason ?? '' }
      inv.creditNotes.push(note)
      return json(res, 201, { ...note, invoice: inv.number, customer: inv.customer, currency: inv.currency })
    }
    if (inv && parts[2] === 'notes' && req.method === 'POST') {
      const b = await body(req); inv.notes.push(b.text ?? '')
      return json(res, 201, { invoice: inv.number, notes: inv.notes.length })
    }
    json(res, 404, { error: 'Not found' })
  })
  await new Promise(r => server.listen(port, '127.0.0.1', r))
  me.url = `http://127.0.0.1:${server.address().port}`
  me.close = () => new Promise(r => server.close(() => r()))
  return me
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const s = await startStubLedger({ port: Number(process.argv[2] ?? 5891) })
  console.log(`stub Ledger at ${s.url} (token ${LEDGER_TOKEN})`)
}
