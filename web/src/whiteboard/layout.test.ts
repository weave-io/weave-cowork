import { describe, expect, it } from 'vitest'
import * as Y from 'yjs'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { addPart, nextId, OwnParts, readBoard, removeParts, updateParts, WATCH_OWN_MS } from './layout'
import { retryFlow, ROSA, SAM } from './retry-flow'

const fixtures = join(__dirname, '../../../tests/CoWork.Server.Tests/Fixtures/whiteboards')
const aBoard = () => { const d = new Y.Doc(); return d }
const sync = (a: Y.Doc, b: Y.Doc) => {
  const ua = Y.encodeStateAsUpdate(a, Y.encodeStateVector(b)), ub = Y.encodeStateAsUpdate(b, Y.encodeStateVector(a))
  Y.applyUpdate(b, ua, 'remote'); Y.applyUpdate(a, ub, 'remote')
}

describe('the layout the server reads', () => {
  it('writes Retry flow exactly as the fixture the server is tested on holds it', () => {
    const written = Y.encodeStateAsUpdate(retryFlow())

    expect(Buffer.from(written).equals(readFileSync(join(fixtures, 'retry-flow.yjs')))).toBe(true)
  })

  it('reads the fixture as the parts the server is expected to read', () => {
    const doc = new Y.Doc()
    Y.applyUpdate(doc, readFileSync(join(fixtures, 'retry-flow.yjs')))

    expect(readBoard(doc)).toEqual(JSON.parse(readFileSync(join(fixtures, 'retry-flow.json'), 'utf8')))
  })
})

describe('readBoard', () => {
  it('reads parts in drawing order: sections first, then images, strokes, arrows, shapes, stickies and text, each by number', () => {
    const order = readBoard(retryFlow()).map(p => p.id)

    expect(order).toEqual(['s1', 'i1', 'k1', 'a1', 'a2', 'a3', 'a4', 'a5', 'b1', 'b2', 'b3', 'b4', 'b5', 'b6', 'n1', 'n2', 'n3', 'n4', 'n6', 't1'])
  })

  it('reads an image as the artifact and version it names, never the picture itself', () => {
    const image = readBoard(retryFlow()).find(p => p.id === 'i1')

    expect(image).toEqual({ id: 'i1', kind: 'image', by: ROSA, x: 900, y: 660, w: 320, h: 240, text: 'office-whiteboard.jpg', artifact: 7, version: 1 })
  })

  it('reads a sticky with no colour as yellow and a shape with no shape as a box', () => {
    const doc = aBoard()
    addPart(doc, 'sticky', { x: 0, y: 0, w: 170, h: 130, by: SAM })
    addPart(doc, 'shape', { x: 0, y: 0, w: 150, h: 60, by: ROSA })

    expect(readBoard(doc).map(p => p.color ?? p.shape)).toEqual(['box', 'yellow'])
  })

  it('leaves out an arrow whose part is gone', () => {
    const doc = retryFlow()
    doc.getMap('parts').delete('b5')

    expect(readBoard(doc).some(p => p.id === 'a4')).toBe(false)
  })

  it('reads a part that names a section that is gone as in no section', () => {
    const doc = retryFlow()
    doc.getMap('parts').delete('s1')

    expect(readBoard(doc).find(p => p.id === 'b1')?.section).toBeUndefined()
  })
})

describe('ids', () => {
  it('gives the next number for the kind: s, n, b, a, t, k', () => {
    const doc = retryFlow()

    expect(['section', 'sticky', 'shape', 'arrow', 'text', 'stroke'].map(k => nextId(doc, k as never))).toEqual(['s2', 'n7', 'b7', 'a6', 't2', 'k2'])
  })

  it('never gives a deleted part\'s id again', () => {
    const doc = aBoard()
    addPart(doc, 'sticky', { by: SAM }); addPart(doc, 'sticky', { by: SAM })
    removeParts(doc, ['n2'])

    expect(addPart(doc, 'sticky', { by: SAM })).toBe('n3')
  })
})

describe('removeParts', () => {
  it('deletes the arrows that follow a deleted part', () => {
    const doc = retryFlow()

    removeParts(doc, ['b2'])

    expect(readBoard(doc).filter(p => p.kind === 'arrow').map(p => p.id)).toEqual(['a4', 'a5'])
  })

  it('lets go of what a deleted section held, keeping it on the board', () => {
    const doc = retryFlow()

    removeParts(doc, ['s1'])

    const b1 = readBoard(doc).find(p => p.id === 'b1')
    expect([b1?.x, b1?.y, b1?.section]).toEqual([90, 190, undefined])
  })
})

describe('updateParts', () => {
  it('changes only the fields given, so a move and a typed text both stay', () => {
    const rosa = retryFlow(), sam = new Y.Doc()
    Y.applyUpdate(sam, Y.encodeStateAsUpdate(rosa))

    updateParts(rosa, { n1: { x: 920, y: 100 } })
    updateParts(sam, { n1: { text: 'Customers get 3 emails' } })
    sync(rosa, sam)

    expect(readBoard(sam).find(p => p.id === 'n1')).toMatchObject({ x: 920, y: 100, text: 'Customers get 3 emails' })
  })
})

describe('OwnParts: two stickies given the same id at once', () => {
  function twoBrowsers() {
    const rosa = new Y.Doc(), sam = new Y.Doc()
    rosa.clientID = 10; sam.clientID = 20
    let now = 0
    const own = { rosa: new OwnParts(rosa, () => now), sam: new OwnParts(sam, () => now) }
    // as the canvas does: look before someone else's change is merged, and put back what lost its id after
    for (const [doc, mine] of [[rosa, own.rosa], [sam, own.sam]] as const) {
      doc.on('beforeTransaction', (tr: Y.Transaction) => { if (tr.origin === 'remote') mine.before() })
      doc.on('afterTransaction', (tr: Y.Transaction) => { if (tr.origin === 'remote') queueMicrotask(() => mine.rescue()) })
    }
    return { rosa, sam, own, later: (ms: number) => { now += ms } }
  }

  it('keeps both: the one that lost its id comes back under the next', async () => {
    const { rosa, sam, own } = twoBrowsers()
    own.rosa.added(addPart(rosa, 'sticky', { text: 'Rosa\'s', by: ROSA }))
    own.sam.added(addPart(sam, 'sticky', { text: 'Sam\'s', by: SAM }))

    sync(rosa, sam)
    await Promise.resolve()
    sync(rosa, sam)

    expect(readBoard(rosa).map(p => `${p.id} ${p.text}`).sort()).toEqual(readBoard(sam).map(p => `${p.id} ${p.text}`).sort())
    expect(readBoard(rosa).map(p => p.text).sort()).toEqual(['Rosa\'s', 'Sam\'s'])
  })

  it('brings back what was typed in it up to the moment it lost its id', async () => {
    const { rosa, sam, own } = twoBrowsers()
    own.rosa.added(addPart(rosa, 'sticky', { by: ROSA }))
    own.sam.added(addPart(sam, 'sticky', { by: SAM }))
    updateParts(rosa, { n1: { text: 'typed by Rosa' } }); updateParts(sam, { n1: { text: 'typed by Sam' } })

    sync(rosa, sam)
    await Promise.resolve()
    sync(rosa, sam)

    expect(readBoard(rosa).map(p => p.text).sort()).toEqual(['typed by Rosa', 'typed by Sam'])
  })

  it('doesn\'t bring back a part someone deleted', async () => {
    const { rosa, sam, own } = twoBrowsers()
    own.rosa.added(addPart(rosa, 'sticky', { by: ROSA }))
    sync(rosa, sam)

    removeParts(sam, ['n1'])
    sync(rosa, sam)
    await Promise.resolve()

    expect(readBoard(rosa)).toEqual([])
  })

  it('stops watching a part once everyone has had time to see it', async () => {
    const { rosa, own, later } = twoBrowsers()
    own.rosa.added(addPart(rosa, 'sticky', { by: ROSA }))
    later(WATCH_OWN_MS + 1)
    own.rosa.before()
    rosa.getMap('parts').set('n1', new Y.Map())

    expect(own.rosa.rescue()).toEqual({})
  })
})
