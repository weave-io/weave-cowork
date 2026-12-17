import { describe, expect, it } from 'vitest'
import { arrowEnds, edgePoint, fit, gather, hitTest, inside, moveBy, sectionNameAt, settle, strokeOf, toScreen, toWorld, visible, zoomAt } from './geometry'
import type { Part } from './layout'
import { readBoard } from './layout'
import { retryFlow } from './retry-flow'

const board = () => readBoard(retryFlow())
const byId = (parts: Part[]) => new Map(parts.map(p => [p.id, p]))
const part = (parts: Part[], id: string) => parts.find(p => p.id === id)!
const moved = (parts: Part[], changes: Record<string, Partial<Part>>) => parts.map(p => changes[p.id] ? { ...p, ...changes[p.id] } as Part : p)

describe('arrows follow their ends', () => {
  it('starts at the edge of the part it comes from, towards the part it goes to', () => {
    const parts = board()

    const [from] = arrowEnds(part(parts, 'a1'), byId(parts))!

    expect(from).toEqual([240, 221])           // Charge card's right edge, level with Declined?'s middle
  })

  it('moves with its part when the part moves', () => {
    const parts = moved(board(), { b1: { x: 90, y: 400 } })

    const [from] = arrowEnds(part(parts, 'a1'), byId(parts))!

    expect(from).toEqual([196, 400])           // the top edge now, towards Declined? above and to the right
  })

  it('meets a diamond at its own outline, not its box', () => {
    const diamond = part(board(), 'b2')                  // 300,166 150×110: middle 375,221
    const [x, y] = edgePoint(diamond, [375 + 100, 221 + 100])

    expect(Math.abs(x - 375) / 75 + Math.abs(y - 221) / 55).toBeCloseTo(1)
  })

  it('keeps a free end where it was put', () => {
    const parts = board()

    expect(arrowEnds(part(parts, 'a5'), byId(parts))![1]).toEqual([1400, 600])
  })

  it('is drawn nowhere once a part it follows is gone', () => {
    const parts = board().filter(p => p.id !== 'b5')

    expect(arrowEnds(part(parts, 'a4'), byId(parts))).toBeNull()
  })
})

describe('hitTest', () => {
  it('finds a shape inside a section rather than the section', () => {
    expect(hitTest(board(), [160, 220])?.id).toBe('b1')
  })

  it('finds the section on an empty part of it', () => {
    expect(hitTest(board(), [100, 420])?.id).toBe('s1')
  })

  it('finds a section by its name above it', () => {
    expect(hitTest(board(), [70, 45])?.id).toBe('s1')
  })

  it('misses a diamond outside its outline, inside its box', () => {
    expect(hitTest(board(), [305, 170])?.id).toBe('s1')
  })

  it('finds an arrow near its line', () => {
    expect(hitTest(board(), [270, 224])?.id).toBe('a1')
  })

  it('finds a pen stroke near its line, and not in the middle of the loop it drew', () => {
    const parts = board().filter(p => p.id !== 'b3')

    expect([hitTest(parts, [485, 222])?.id, hitTest(parts, [595, 221])?.id]).toEqual(['k1', 's1'])
  })

  it('finds nothing on the empty board', () => {
    expect(hitTest(board(), [2000, 2000])).toBeNull()
  })
})

describe('selecting with a box', () => {
  it('takes in what is wholly inside it', () => {
    expect(inside(board(), { x: 880, y: 80, w: 420, h: 400 }).map(p => p.id).sort()).toEqual(['n1', 'n2', 'n3'])
  })
})

describe('sections hold what is in them', () => {
  it('moving a section moves everything it holds', () => {
    const changes = moveBy(board(), ['s1'], 100, 50)

    expect([changes.s1, changes.b1, changes.t1, changes.k1]).toEqual([{ x: 150, y: 110 }, { x: 190, y: 240 }, { x: 660, y: 160 }, { x: 580, y: 212 }])
  })

  it('moving a section leaves what it doesn\'t hold where it is', () => {
    expect(moveBy(board(), ['s1'], 100, 50).n1).toBeUndefined()
  })

  it('moving a section leaves arrows to its shapes alone: they follow them', () => {
    expect(moveBy(board(), ['s1'], 100, 50).a1).toBeUndefined()
  })

  it('moving an arrow moves only its free end', () => {
    expect(moveBy(board(), ['a5'], 10, 20).a5).toEqual({ toX: 1410, toY: 620 })
  })

  it('a sticky put down in a section is held by it', () => {
    const parts = moved(board(), { n1: { x: 100, y: 280 } })

    expect(settle(parts, ['n1'])).toEqual({ n1: { section: 's1' } })
  })

  it('a shape dragged out of its section is let go', () => {
    const parts = moved(board(), { b1: { x: 100, y: 600 } })

    expect(settle(parts, ['b1'])).toEqual({ b1: { section: null } })
  })

  it('a part moved with its section stays in it', () => {
    const changes = moveBy(board(), ['s1'], 2000, 0)
    const parts = moved(board(), changes)

    expect(settle(parts, Object.keys(changes))).toEqual({})
  })

  it('a section drawn around stickies takes them in', () => {
    expect(gather(board(), 's9', { x: 880, y: 60, w: 520, h: 420 })).toEqual({ n1: { section: 's9' }, n2: { section: 's9' }, n3: { section: 's9' }, n4: { section: 's9' } })
  })

  it('a section made smaller lets go of what is no longer in it', () => {
    const parts = board()

    expect(gather(parts, 's1', { x: 50, y: 60, w: 300, h: 400 })).toMatchObject({ b3: { section: null }, b5: { section: null }, t1: { section: null } })
  })

  it('says which section a point is in, by its name', () => {
    expect([sectionNameAt(board(), [400, 300]), sectionNameAt(board(), [1000, 200])]).toEqual(['Happy path', null])
  })
})

describe('the view', () => {
  it('turns screen points into board points and back', () => {
    const v = { x: 100, y: 50, zoom: 2 }

    expect(toScreen(v, ...toWorld(v, 30, 40))).toEqual([30, 40])
  })

  it('zooming keeps the board point under the pointer where it is', () => {
    const v = { x: 100, y: 50, zoom: 1 }

    const after = zoomAt(v, 200, 100, 2)

    expect(toWorld(after, 200, 100)).toEqual(toWorld(v, 200, 100))
  })

  it('zooms no further in than 400% and no further out than 10%', () => {
    expect([zoomAt({ x: 0, y: 0, zoom: 3 }, 0, 0, 10).zoom, zoomAt({ x: 0, y: 0, zoom: 0.2 }, 0, 0, 0.1).zoom]).toEqual([4, 0.1])
  })

  it('fits what someone else sees into a screen of another size, centred', () => {
    const theirs = { x: 40, y: 40, w: 840, h: 460 }

    const mine = visible(fit(theirs, 420, 800), 420, 800)

    expect([mine.x + mine.w / 2, mine.y + mine.h / 2, mine.w]).toEqual([460, 270, 840])
  })
})

describe('a pen stroke', () => {
  it('is kept as its box and its points from the box\'s corner', () => {
    expect(strokeOf([[100, 100], [150, 120], [130, 160]], 2)).toEqual({ x: 98, y: 98, w: 54, h: 64, points: [[2, 2], [52, 22], [32, 62]] })
  })
})
