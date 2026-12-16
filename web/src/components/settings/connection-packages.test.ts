import { describe, expect, it } from 'vitest'
import { packageRows, toolLine, type PackageDeclares } from './connection-packages'

const tracker = (over: Partial<PackageDeclares> = {}): PackageDeclares => ({
  id: 'tracker', version: '1.0.0', title: 'Tracker', publisher: 'Lumen Labs IT', summary: null, icon: null, shipsWithCoWork: false, service: null, tools: [],
  reaches: ['tracker.lumenlabs.example'], connects: { authorize: 'tracker.lumenlabs.example', scopes: 'read,write', extras: ['actor=app'] },
  resource: { one: 'board', many: 'boards', listedBy: 'list_boards', matchedBy: ['id', 'key', 'name'], namedBy: ['board', 'issueId'], patterns: true },
  account: 'get_workspace', unknownWrites: true, whoAsked: [{ tool: 'save_comment', into: 'body' }], words: 3, ...over,
})
const row = (p: PackageDeclares, k: string) => packageRows(p).find(r => r.k === k)?.v

describe("a connection package's install sheet", () => {
  it('says how a call names a resource, by the arguments the package lists', () => {
    expect(row(tracker(), 'How a call names one')).toBe('By board and issueId, including identifiers that carry it, matched by id, key and name.')
  })
  it('says a package that names no arguments has its writes refused', () => {
    expect(row(tracker({ resource: { ...tracker().resource, namedBy: [] } }), 'How a call names one')).toContain('writes are refused')
  })
  it("says where who asked goes, by each tool's argument", () => {
    expect(row(tracker(), 'Who asked goes in')).toBe("save_comment's body.")
  })
  it("says CoWork's own record holds who asked when the package names nowhere for it", () => {
    expect(row(tracker({ whoAsked: [] }), 'Who asked goes in')).toBe("Nowhere in the service: CoWork's own record says who asked.")
  })
})

const ledger = (): PackageDeclares => ({
  id: 'ledger', version: '1.2.0', title: 'Ledger', publisher: 'Lumen Labs Finance', summary: null, icon: null, shipsWithCoWork: false, service: 'ledger-service',
  reaches: [], connects: null, account: null, unknownWrites: true, words: 2,
  resource: { one: 'book', many: 'books', listedBy: null, matchedBy: ['id', 'key', 'name'], namedBy: [], patterns: false },
  tools: [{ name: 'find_invoices', description: '', writes: false, asks: false, resource: 'book', placedByService: false },
    { name: 'issue_credit_note', description: '', writes: true, asks: true, resource: null, placedByService: true }],
  whoAsked: [{ tool: 'issue_credit_note', into: 'reason' }],
})

describe("a package with its own connection service, on the install sheet", () => {
  it('says its service carries out its tools, with no MCP server', () => {
    expect(row(ledger(), 'Reaches')).toBe("No hosted MCP server. ledger-service, the package's own process, carries out its tools. It connects out to this server, like a pool.")
  })
  it("says its service keeps its own credential", () => {
    expect(row(ledger(), 'Connects as')).toContain("ledger-service's own credential")
  })
  it('says a tool that always asks does', () => {
    expect(toolLine(ledger().tools[1], 'book')).toBe('writes · its service says which book · always asks')
  })
  it('says which argument names a reading tool\'s resource', () => {
    expect(toolLine(ledger().tools[0], 'book')).toBe('reads · names its book (book)')
  })
})

describe('a package over several MCP servers with a lookup, on the install sheet', () => {
  const google = (): PackageDeclares => ({
    ...tracker(), id: 'google-docs', title: 'Google Docs', reaches: ['docsmcp.googleapis.com', 'drivemcp.googleapis.com'], account: null, accountFromSignIn: true,
    resource: { one: 'shared drive', many: 'shared drives', listedBy: 'drive/list_shared_drives', matchedBy: ['id', 'name'], namedBy: ['sharedDriveId', 'documentId', 'fileId'], patterns: false,
      accountWide: 'files outside every shared drive', lookups: [{ arguments: ['documentId', 'fileId'], tool: 'drive/get_file_metadata', read: 'sharedDriveId' }] },
  })
  it('says it reaches both servers', () => {
    expect(row(google(), 'Reaches')).toBe('Its hosted MCP servers at docsmcp.googleapis.com and drivemcp.googleapis.com. Nothing of the package runs on this server.')
  })
  it('says a call that names a file is placed by asking first', () => {
    expect(row(google(), 'How a call names one')).toContain('A call that names documentId and fileId is placed by asking drive/get_file_metadata first (its sharedDriveId), as the company, once per task; none there is account-wide.')
  })
  it('says its account is the one that signs in', () => {
    expect(row(google(), 'Its account')).toContain('The account that signs in')
  })
})
