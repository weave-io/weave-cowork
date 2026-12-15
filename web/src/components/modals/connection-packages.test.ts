import { describe, expect, it } from 'vitest'
import { packageRows, type PackageDeclares } from './connection-packages'

const tracker = (over: Partial<PackageDeclares> = {}): PackageDeclares => ({
  id: 'tracker', version: '1.0.0', title: 'Tracker', publisher: 'Lumen Labs IT', summary: null, icon: null, shipsWithCoWork: false,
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
