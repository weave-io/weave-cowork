import { beforeEach, describe, expect, it } from 'vitest'
import { artifactPostArrived, canvas, canvasLink, closeCanvas, closeTab, formatSize, jsonTable, openInCanvas, parseCsv, shouldAutoOpen, shownVersion, threadArtifacts, withScheme } from './artifacts'
import type { Post } from './types'

// Rosa (member 3) started thread 1; Alex is member 4. Artifact 7's card is post 9.
const ROSA = 3, ALEX = 4, THREAD = 1
const card = (o: Partial<Post> & { open?: string } = {}): Post => ({
  id: 9, channelId: 2, threadId: 1, authorId: 5, body: 'Tax APIs compared', kind: 'artifact', streaming: false, createdAt: 0, replyCount: 0, hasThread: false,
  meta: { artifactId: 7, version: 1, open: o.open ?? 'canvas', latest: { version: 1 } }, ...o,
} as Post)
const aTextPost = (): Post => ({ ...card(), kind: 'text' })
const lookingAtTheFullView = () => { canvas.host = THREAD }
const lookingAtTheQuickLook = () => { canvas.panel = THREAD }

beforeEach(() => { closeCanvas(); canvas.threadId = null; canvas.host = null; canvas.panel = null; canvas.request = null })

describe('shouldAutoOpen', () => {
  it('opens a canvas card for whoever started the thread while they look at its full view', () => {
    expect(shouldAutoOpen(card(), ROSA, THREAD, ROSA)).toBe(true)
  })

  it.each([
    ['someone who didn\'t start the thread: they see the card', card(), ALEX, THREAD],
    ['the starter when they aren\'t looking at the full view', card(), ROSA, null],
    ['the starter when they look at another thread', card(), ROSA, 2],
    ['a card that opens as a card', card({ open: 'card' }), ROSA, THREAD],
    ['a post that isn\'t an artifact', aTextPost(), ROSA, THREAD],
  ])('does not open for %s', (_who, post, me, looking) => {
    expect(shouldAutoOpen(post, me, looking, ROSA)).toBe(false)
  })
})

describe('artifactPostArrived, in the full view', () => {
  beforeEach(lookingAtTheFullView)

  it('opens nothing for a card that isn\'t new', () => {
    expect(artifactPostArrived(card(), false, ROSA, ROSA)).toBe(false)
  })

  it('opens nothing for someone who didn\'t start the thread', () => {
    expect(artifactPostArrived(card(), true, ALEX, ROSA)).toBe(false)
  })

  it('opens no tab for a card that isn\'t new or isn\'t the person\'s', () => {
    artifactPostArrived(card(), false, ROSA, ROSA); artifactPostArrived(card(), true, ALEX, ROSA)

    expect(canvas.tabs).toEqual([])
  })

  it('opens a new card for the starter', () => {
    expect(artifactPostArrived(card(), true, ROSA, ROSA)).toBe(true)
  })

  it('opens a tab for the new card at the latest version', () => {
    artifactPostArrived(card(), true, ROSA, ROSA)

    expect(canvas.tabs).toEqual([{ kind: 'artifact', id: 7, version: null }])
  })

  it('makes the new card\'s tab the active one in its thread', () => {
    artifactPostArrived(card(), true, ROSA, ROSA)

    expect([canvas.threadId, canvas.active]).toEqual([1, 7])
  })
})

describe('artifactPostArrived, in the quick look', () => {
  beforeEach(lookingAtTheQuickLook)

  it('takes nobody but the starter anywhere', () => {
    expect(artifactPostArrived(card(), true, ALEX, ROSA)).toBe(false)
    expect(canvas.request).toBeNull()
  })

  it('opens a new card for the starter', () => {
    expect(artifactPostArrived(card(), true, ROSA, ROSA)).toBe(true)
  })

  it('takes the starter to the full view with the canvas', () => {
    artifactPostArrived(card(), true, ROSA, ROSA)

    expect(canvas.request).toEqual({ threadId: 1, id: 7 })
  })

  it('opens no tab in the quick look itself', () => {
    artifactPostArrived(card(), true, ROSA, ROSA)

    expect(canvas.tabs).toEqual([])
  })
})

describe('canvas tabs', () => {
  const sevenThenEightThenSevenAgain = () => { openInCanvas(1, 7); openInCanvas(1, 8, 2); openInCanvas(1, 7, 1) }

  it('keeps one tab per artifact, at the version picked', () => {
    sevenThenEightThenSevenAgain()

    expect(canvas.tabs).toEqual([{ kind: 'artifact', id: 7, version: 1 }, { kind: 'artifact', id: 8, version: 2 }])
  })

  it('makes an artifact opened again the active tab', () => {
    sevenThenEightThenSevenAgain()

    expect(canvas.active).toBe(7)
  })

  it('moves to the next tab when the active one closes', () => {
    sevenThenEightThenSevenAgain()

    closeTab(7)

    expect(canvas.active).toBe(8)
  })

  it('starts afresh for another thread', () => {
    sevenThenEightThenSevenAgain()

    openInCanvas(4, 9)

    expect(canvas.tabs).toEqual([{ kind: 'artifact', id: 9, version: null }])
  })

  it('has no tab and none active once the last tab closes', () => {
    openInCanvas(4, 9)

    closeTab(9)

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

describe('threadArtifacts', () => {
  it('lists each artifact in a thread once, leaving out other posts', () => {
    const posts = [card(), { ...card(), id: 10 }, { ...card(), id: 11, meta: { artifactId: 8 } }, aTextPost()]

    expect(threadArtifacts(posts)).toEqual([7, 8])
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
