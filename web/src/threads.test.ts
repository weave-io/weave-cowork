import { describe, expect, it, beforeEach } from 'vitest'
import { parseChannelPath, threadState, patchSummary, loadFolded, toggleFolded, threadPath, threadsPath } from './threads'
import { applyEvent } from './reducer'
import type { FeedState, Post, ThreadSummary } from './types'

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
