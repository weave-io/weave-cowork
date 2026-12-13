import { beforeEach, describe, expect, it } from 'vitest'
import { canvas, canvasLink, closeCanvas, closeTab, formatSize, jsonTable, openInCanvas, parseCsv, shownVersion, threadCanvases, withScheme } from './artifacts'
import type { Post } from './types'

// Artifact 7's card is post 9, in thread 1.
const card = (o: Partial<Post> & { open?: string } = {}): Post => ({
  id: 9, channelId: 2, threadId: 1, authorId: 5, body: 'Tax APIs compared', kind: 'artifact', streaming: false, createdAt: 0, replyCount: 0, hasThread: false,
  meta: { artifactId: 7, version: 1, open: o.open ?? 'canvas', latest: { version: 1 } }, ...o,
} as Post)
const aTextPost = (): Post => ({ ...card(), kind: 'text' })
const aPlansCard = (canvasId: number): Post => ({ ...card(), id: 20 + canvasId, kind: 'canvas', body: 'Q1 launch', meta: { canvasId, kind: 'plan', version: 1 } })

beforeEach(() => { closeCanvas(); canvas.threadId = null; canvas.host = null; canvas.panel = null; canvas.request = null })

describe('canvas tabs', () => {
  const sevenThenEightThenSevenAgain = () => { openInCanvas(1, 7); openInCanvas(1, 8, 2); openInCanvas(1, 7, 1) }

  it('keeps one tab per canvas, at the version picked', () => {
    sevenThenEightThenSevenAgain()

    expect(canvas.tabs).toEqual([{ kind: 'artifact', id: 7, version: 1 }, { kind: 'artifact', id: 8, version: 2 }])
  })

  it('makes a canvas opened again the active tab, by its kind and id', () => {
    sevenThenEightThenSevenAgain()

    expect(canvas.active).toBe('artifact:7')
  })

  it('keeps an artifact and a plan with the same id as two tabs', () => {
    openInCanvas(1, 7); openInCanvas(1, 7, null, 'plan')

    expect([canvas.tabs.map(t => `${t.kind}:${t.id}`), canvas.active]).toEqual([['artifact:7', 'plan:7'], 'plan:7'])
  })

  it('moves to the next tab when the active one closes', () => {
    sevenThenEightThenSevenAgain()

    closeTab('artifact:7')

    expect(canvas.active).toBe('artifact:8')
  })

  it('starts afresh for another thread', () => {
    sevenThenEightThenSevenAgain()

    openInCanvas(4, 9)

    expect(canvas.tabs).toEqual([{ kind: 'artifact', id: 9, version: null }])
  })

  it('has no tab and none active once the last tab closes', () => {
    openInCanvas(4, 9)

    closeTab('artifact:9')

    expect([canvas.tabs.length, canvas.active]).toEqual([0, null])
  })
})

describe('shownVersion', () => {
  const v = (version: number, redacted = false) => ({ version, redacted } as any)
  const anArtifactWhoseLatestIsRedacted = () => ({ versions: [v(3, true), v(2), v(1)] } as any)

  it('follows the latest version that isn\'t redacted', () => {
    expect(shownVersion(anArtifactWhoseLatestIsRedacted(), { kind: 'artifact', id: 1, version: null })?.version).toBe(2)
  })

  it('shows the version picked', () => {
    expect(shownVersion(anArtifactWhoseLatestIsRedacted(), { kind: 'artifact', id: 1, version: 1 })?.version).toBe(1)
  })
})

describe('canvasLink', () => {
  it('opens the thread with the artifact and its version', () => {
    expect(canvasLink('https://cowork.lumen.example', 2, 1, 7, 2)).toBe('https://cowork.lumen.example/c/2/threads/1?a=7&v=2')
  })
})

describe('formatSize', () => {
  it.each([
    [900, '900 B'],
    [41_000, '40 KB'],
    [3_400_000, '3.2 MB'],
  ])('says %i bytes as %s', (bytes, said) => {
    expect(formatSize(bytes)).toBe(said)
  })
})

describe('threadCanvases', () => {
  it('lists each canvas in a thread once, by kind, leaving out other posts', () => {
    const posts = [card(), { ...card(), id: 10 }, aPlansCard(7), { ...card(), id: 11, meta: { artifactId: 8 } }, aTextPost()]

    expect(threadCanvases(posts)).toEqual([{ kind: 'artifact', id: 7 }, { kind: 'plan', id: 7 }, { kind: 'artifact', id: 8 }])
  })
})

describe('parseCsv', () => {
  it('reads quoted cells with commas, escaped quotes and either line ending', () => {
    const csv = 'Provider,Note\r\nTallyrate,"per line, half-even"\nLevy.io,"says ""hi"""\n'

    expect(parseCsv(csv).rows).toEqual([['Provider', 'Note'], ['Tallyrate', 'per line, half-even'], ['Levy.io', 'says "hi"']])
  })

  it('stops at the row limit and says there is more', () => {
    expect(parseCsv('a\n1\n2\n3\n', 2)).toEqual({ rows: [['a'], ['1']], more: true })
  })
})

describe('jsonTable', () => {
  it('makes a list of objects a table with every key as a column', () => {
    expect(jsonTable([{ a: 1 }, { a: 2, b: 'x' }])).toEqual({ columns: ['a', 'b'], rows: [[1, undefined], [2, 'x']] })
  })

  it('makes the list inside an object a table', () => {
    expect(jsonTable({ providers: [{ name: 'Tallyrate' }] })).toEqual({ columns: ['name'], rows: [['Tallyrate']] })
  })

  it('makes no table of an object without a list', () => {
    expect(jsonTable({ a: 1 })).toBeNull()
  })
})

// a page in the canvas is told the app's light or dark in its fragment (brief 13)
describe('withScheme', () => {
  it('tells a page the app\'s scheme in its fragment', () => {
    expect(withScheme('/a/tok123/index.html', 'dark')).toBe('/a/tok123/index.html#scheme=dark')
  })

  it('replaces the scheme a page already had', () => {
    expect(withScheme('https://artifacts.example/a/tok/index.html#scheme=dark', 'light')).toBe('https://artifacts.example/a/tok/index.html#scheme=light')
  })
})
