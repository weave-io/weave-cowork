import { beforeEach, describe, expect, it, vi } from 'vitest'
import { bringEveryone, connectPresence, edgeOf, faces, follow, followMeArrived, followersOf, followingIn, names, parseTab, presence, presenceArrived, presenceReconnected, reportWhere, scrollToShow, WHERE_EVERY_MS } from './presence'

// Alex (1) looks at Rosa's thread (40): Rosa (2) is in the spec (document:7), Sam (3) and researcher (9) in the plan (plan:4).
const ALEX = 1, ROSA = 2, SAM = 3, RESEARCHER = 9, THREAD = 40
const at = (memberId: number, tab: string, scroll?: number, following: number | null = null) =>
  ({ memberId, tab, position: scroll == null ? null : { scroll, view: 0.2 }, following, at: memberId })

function rosasThread() {
  presenceArrived({ threadId: THREAD, members: [at(ALEX, 'document:7', 0), at(ROSA, 'document:7', 0.5), at(SAM, 'plan:4'), at(RESEARCHER, 'plan:4', 0.1)] })
}

beforeEach(() => { presence.byThread = {}; presence.heard = {}; presence.following = null; presence.bringing = null })

describe('faces in the canvas header', () => {
  it('shows everyone else, whoever is on the tab shown first and the others away', () => {
    rosasThread()
    expect(faces(THREAD, 'plan:4', ALEX).map(f => [f.entry.memberId, f.away])).toEqual([[SAM, false], [RESEARCHER, false], [ROSA, true]])
  })
})

describe('who is out of sight', () => {
  it('is above when their window is above mine', () => expect(edgeOf({ scroll: 0, view: 0.2 }, { scroll: 0.5, view: 0.2 })).toBe('above'))
  it('is below when their window is below mine', () => expect(edgeOf({ scroll: 0.8, view: 0.1 }, { scroll: 0, view: 0.3 })).toBe('below'))
  it('is in view when the middle of their window is in mine', () => expect(edgeOf({ scroll: 0.3, view: 0.2 }, { scroll: 0.25, view: 0.3 })).toBe('in'))
  it('is unknown for a kind that says no position', () => expect(edgeOf(null, { scroll: 0, view: 1 })).toBeNull())
})

describe('going where someone is', () => {
  it('puts the middle of their window in the middle of mine', () => expect(scrollToShow({ scroll: 0.5, view: 0.2 }, 0.2)).toBeCloseTo(0.5))
  it('never scrolls past the end', () => expect(scrollToShow({ scroll: 0.95, view: 0.05 }, 0.4)).toBeCloseTo(0.6))
})

describe('following', () => {
  it('follows whoever was clicked, in that thread', () => {
    follow(THREAD, ROSA)
    expect(followingIn(THREAD)).toBe(ROSA)
  })

  it('knows who follows this person', () => {
    presenceArrived({ threadId: THREAD, members: [at(ROSA, 'plan:4', 0, ALEX), at(SAM, 'plan:4', 0, ALEX), at(RESEARCHER, 'plan:4')] })
    expect(followersOf(THREAD, ALEX).map(e => e.memberId)).toEqual([ROSA, SAM])
  })

  it('"bring everyone here" makes a canvas host showing that thread follow whoever asked', () => {
    expect(followMeArrived({ threadId: THREAD, memberId: ROSA, on: true }, THREAD)).toBe('following')
    expect(presence.following).toEqual({ threadId: THREAD, memberId: ROSA, brought: true })
  })

  it('"bring everyone here" asks nothing of a browser not showing that thread\'s canvas', () => {
    expect(followMeArrived({ threadId: THREAD, memberId: ROSA, on: true }, null)).toBeNull()
    expect(presence.following).toBeNull()
  })

  it('stopping "bring everyone here" lets go only of those it brought', () => {
    follow(THREAD, ROSA)
    expect(followMeArrived({ threadId: THREAD, memberId: ROSA, on: false }, THREAD)).toBeNull()
    expect(followingIn(THREAD)).toBe(ROSA)
  })

  it('bringing everyone here stops following anyone', async () => {
    connectPresence(async () => undefined)
    follow(THREAD, ROSA)
    await bringEveryone(THREAD, true)
    expect([followingIn(THREAD), presence.bringing]).toEqual([null, THREAD])
  })
})

describe('presence as the hub tells it', () => {
  // the hub numbers each presence it sends (sequence): two people moving at once can have the later one reach this browser first
  const rosaAndSamFollowAlex = { threadId: THREAD, sequence: 5, members: [at(ROSA, 'plan:4', 0, ALEX), at(SAM, 'plan:4', 0, ALEX)] }
  const onlySamFollowsAlex = { threadId: THREAD, sequence: 4, members: [at(ROSA, 'plan:4', 0), at(SAM, 'plan:4', 0, ALEX)] }

  it('a presence older than one already heard doesn\'t replace it', () => {
    presenceArrived(rosaAndSamFollowAlex)
    presenceArrived(onlySamFollowsAlex)
    expect(followersOf(THREAD, ALEX).map(e => e.memberId)).toEqual([ROSA, SAM])
  })

  it('a newer presence replaces the one before', () => {
    presenceArrived(onlySamFollowsAlex)
    presenceArrived(rosaAndSamFollowAlex)
    expect(followersOf(THREAD, ALEX).map(e => e.memberId)).toEqual([ROSA, SAM])
  })

  it('after a reconnect, what the server says is taken even though it counts from the start again (it may have restarted)', async () => {
    presenceArrived({ ...rosaAndSamFollowAlex, sequence: 50 })
    connectPresence(async () => onlySamFollowsAlex)
    reportWhere(THREAD, 'plan:4', { scroll: 0 }, null)
    await presenceReconnected()
    expect(followersOf(THREAD, ALEX).map(e => e.memberId)).toEqual([SAM])
  })
})

describe('telling the hub where this person is', () => {
  it('says only the latest of quick moves', () => {
    vi.useFakeTimers()
    const calls: unknown[][] = []
    connectPresence(async (...args) => { calls.push(args) })
    reportWhere(THREAD, 'plan:4', { scroll: 0.1 }, null)
    reportWhere(THREAD, 'plan:4', { scroll: 0.2 }, null)
    vi.advanceTimersByTime(WHERE_EVERY_MS)
    vi.useRealTimers()
    expect(calls).toEqual([['Where', THREAD, 'plan:4', { scroll: 0.2 }, null]])
  })
})

describe('words', () => {
  it('lists names as a sentence', () => expect(names(['Rosa', 'Sam', 'Alex'])).toBe('Rosa, Sam and Alex'))
  it('reads a tab key back', () => expect(parseTab('plan:4')).toEqual({ kind: 'plan', id: 4 }))
})
