import { describe, expect, it, beforeEach } from 'vitest'
import { parseChannelPath, threadState, patchSummary, loadFolded, toggleFolded, threadPath, threadsPath, doneBanner, archivedLine, whatArchivingFrees, span } from './threads'
import { applyEvent } from './reducer'
import type { FeedState, Post, ThreadAgent, ThreadSummary } from './types'

const summary = (rootId: number, over: Partial<ThreadSummary> = {}): ThreadSummary => ({
  rootId, channelId: 1, title: 'Why is the total a cent out?', titleFrom: 'words', startedBy: 2, agents: [{ id: 9, handle: 'researcher', displayName: 'researcher' }],
  status: null, lastAt: 0, createdAt: 0, replies: 0, resolvedAt: null, unread: 0, ...over,
})
const ALEX = 1, ROSA = 2
const waitingForAlex = { state: 'waiting' as const, waitingForId: ALEX, waitingFor: 'Alex', outcome: null, outcomePostId: null }

// the URL says what is open: the feed, a quick look, All threads or a full view
describe('parseChannelPath', () => {
  it.each([
    ['/c/4', { channel: 4, thread: null, view: 'feed' }],
    ['/c/4/t/12', { channel: 4, thread: 12, view: 'panel' }],
    ['/c/4/threads', { channel: 4, thread: null, view: 'threads' }],
    [threadPath(4, 12), { channel: 4, thread: 12, view: 'full' }],
    [threadsPath(4) + '/', { channel: 4, thread: null, view: 'threads' }],
    ['/search', { channel: null, thread: null, view: 'feed' }],
    ['/p/3', { channel: null, thread: null, view: 'feed' }],
  ])('reads %s', (path, open) => {
    expect(parseChannelPath(path)).toEqual(open)
  })
})

// a status as a dot and in words: waiting is "for you" only for whoever answers
describe('threadState', () => {
  it('says idle for a thread with no status', () => {
    expect(threadState(null, ALEX)).toEqual({ dot: 'idle', label: 'idle' })
  })

  it('says working for a working thread', () => {
    expect(threadState({ state: 'working', waitingForId: null, waitingFor: null, outcome: null, outcomePostId: null }, ALEX).label).toBe('working')
  })

  it('says waiting for you to whoever answers', () => {
    expect(threadState(waitingForAlex, ALEX)).toEqual({ dot: 'waiting-you', label: 'waiting for you' })
  })

  it('says who it waits for to everyone else', () => {
    expect(threadState(waitingForAlex, ROSA)).toEqual({ dot: 'waiting', label: 'waiting for Alex' })
  })

  it('shows a done thread as done', () => {
    expect(threadState({ state: 'done', waitingForId: null, waitingFor: null, outcome: 'x', outcomePostId: 3 }, ALEX).dot).toBe('done')
  })
})

describe('patchSummary', () => {
  const aListWithThread1Unread = () => [summary(1, { unread: 2 }), summary(2)]
  const thread1Renamed = () => summary(1, { title: 'Refund rounding', titleFrom: 'renamed', unread: 0 })

  it('says it changed a listed thread', () => {
    expect(patchSummary(aListWithThread1Unread(), thread1Renamed())).toBe(true)
  })

  it('changes a listed thread but keeps the person\'s own unread count', () => {
    const list = aListWithThread1Unread()

    patchSummary(list, thread1Renamed())

    expect(list[0]).toMatchObject({ title: 'Refund rounding', unread: 2 })
  })

  it('says it changed nothing for a thread not in the list', () => {
    expect(patchSummary(aListWithThread1Unread(), summary(3))).toBe(false)
  })

  it('doesn\'t add a thread not in the list', () => {
    const list = aListWithThread1Unread()

    patchSummary(list, summary(3))

    expect(list.length).toBe(2)
  })
})

// a channel's threads fold away and it is remembered per channel
describe('folding', () => {
  beforeEach(() => { const m = new Map<string, string>(); (globalThis as any).localStorage = { getItem: (k: string) => m.get(k) ?? null, setItem: (k: string, v: string) => m.set(k, v) } })

  it('has nothing folded at first', () => {
    expect(loadFolded()).toEqual([])
  })

  it('remembers each channel folded', () => {
    toggleFolded(toggleFolded([], 4), 7)

    expect(loadFolded()).toEqual([4, 7])
  })

  it('unfolds a folded channel', () => {
    const folded = toggleFolded(toggleFolded([], 4), 7)

    expect(toggleFolded(folded, 4)).toEqual([7])
  })

  it('remembers a channel unfolded', () => {
    toggleFolded(toggleFolded(toggleFolded([], 4), 7), 4)

    expect(loadFolded()).toEqual([7])
  })
})

describe('applyEvent thread-updated, on the open thread', () => {
  const root: Post = { id: 1, channelId: 1, threadId: null, authorId: 2, body: '@researcher why', kind: 'text', meta: null, streaming: false, createdAt: 0, replyCount: 0, hasThread: true }
  const aFeedWithTheThreadOpenAndThreeUnread = (): FeedState => ({ channelId: 1, posts: [{ ...root }], thread: { rootId: 1, root: { ...root }, replies: [], agents: [], startedBy: 2, summary: summary(1, { unread: 3 }) } })
  const theThreadRetitledWithAReply = () => ({ rootId: 1, channelId: 1, post: { ...root, replyCount: 1 }, agents: [], thread: summary(1, { title: 'Tax rounds per line', titleFrom: 'outcome' }) })

  it('gives the open thread its new title and status, keeping its unread count', () => {
    const s = aFeedWithTheThreadOpenAndThreeUnread()

    applyEvent(s, 'thread-updated', theThreadRetitledWithAReply())

    expect(s.thread!.summary).toMatchObject({ title: 'Tax rounds per line', titleFrom: 'outcome', unread: 3 })
  })

  it('gives the root in the feed its new reply count', () => {
    const s = aFeedWithTheThreadOpenAndThreeUnread()

    applyEvent(s, 'thread-updated', theThreadRetitledWithAReply())

    expect(s.posts[0].replyCount).toBe(1)
  })
})

// a thread's end (thread archive): the done banner, who archived it, and what archiving frees
describe('doneBanner', () => {
  const done = { state: 'done' as const, waitingForId: null, waitingFor: null, outcome: 'Rounding fixed', outcomePostId: 7 }
  it('says the day a done thread is archived unless someone replies', () => {
    expect(doneBanner(summary(1, { status: done, archivesAt: Date.UTC(2026, 11, 23, 12) }))).toBe('Archived on Dec 23 unless someone replies.')
  })
  it('says nothing for a thread that is not done', () => {
    expect(doneBanner(summary(1, { status: null, archivesAt: null }))).toBeNull()
  })
  it('says nothing for an archived thread', () => {
    expect(doneBanner(summary(1, { status: done, archivesAt: Date.UTC(2026, 11, 23, 12), archived: { at: 1, by: ROSA, why: 'person' } }))).toBeNull()
  })
})

describe('archivedLine', () => {
  const nameOf = (id: number) => id === ROSA ? 'Rosa' : 'Someone'
  it('names the person who archived it', () => {
    expect(archivedLine({ at: 1, by: ROSA, why: 'person' }, nameOf)).toBe('Rosa archived this thread.')
  })
  it("says a thread CoWork archived because it was quiet was archived after the rule's time without a post", () => {
    expect(archivedLine({ at: 1, by: null, why: 'quiet', after: 30 * 86400 }, nameOf)).toBe('Archived after 30 days without a post.')
  })
  it("says a thread CoWork archived because it was done was archived the setting's time after it was done", () => {
    expect(archivedLine({ at: 1, by: null, why: 'done', after: 7 * 86400 }, nameOf)).toBe('Archived 7 days after it was done.')
  })
  it("says the setting's time as it was when the thread was archived", () => {
    expect(archivedLine({ at: 1, by: null, why: 'done', after: 20 }, nameOf)).toBe('Archived 20 seconds after it was done.')
  })
})

describe('span', () => {
  it('says whole days in days', () => { expect(span(86400)).toBe('1 day') })
  it('says whole hours in hours', () => { expect(span(2 * 3600)).toBe('2 hours') })
  it('says whole minutes in minutes', () => { expect(span(15 * 60)).toBe('15 minutes') })
  it('says anything else in seconds', () => { expect(span(90 * 60 + 5)).toBe('5405 seconds') })
})

describe('whatArchivingFrees', () => {
  const agent = (over: Partial<ThreadAgent>): ThreadAgent => ({ id: 9, handle: 'fixer', displayName: 'fixer', online: true, busy: false, queued: 0, harnessCommand: [], runnerHost: null, ownerId: 1, ...over })
  it('says a team agent leaves and its workspace on its pool goes, the branch kept if it has changes', () => {
    expect(whatArchivingFrees([agent({ placement: 'pool', sandbox: { state: 'suspended', pool: 'pool-01', starts: 1 } })]))
      .toEqual(['@fixer leaves the thread. Its workspace on pool-01 is deleted; its branch is kept if it has changes.'])
  })
  it('says a personal agent leaves the thread', () => {
    expect(whatArchivingFrees([agent({ handle: 'reviewer', placement: 'runner' })])).toEqual(['@reviewer leaves the thread.'])
  })
})

describe('threadState of an archived thread', () => {
  it('says archived', () => {
    expect(threadState({ state: 'archived', waitingForId: null, waitingFor: null, outcome: null, outcomePostId: null }, ALEX)).toEqual({ dot: 'archived', label: 'archived' })
  })
})
