import { describe, expect, it } from 'vitest'
import { applyEvent } from './reducer'
import type { FeedState, Post } from './types'

const post = (id: number, over: Partial<Post> = {}): Post => ({
  id, channelId: 1, threadId: null, authorId: 1, body: 'hi', kind: 'text', meta: null, streaming: false, createdAt: 0, replyCount: 0, hasThread: false, ...over,
})
const feed = (over: Partial<FeedState> = {}): FeedState => ({ channelId: 1, posts: [], thread: null, ...over })
/** Channel 1's feed with posts 1 and 5, and thread 1 open with replies 2 and 3. */
const aFeedWithThread1Open = () => feed({ posts: [post(1), post(5)], thread: { rootId: 1, root: post(1), replies: [post(2, { threadId: 1 }), post(3, { threadId: 1 })], agents: [], startedBy: 1 } })
const aFeedWithAnEmptyThread1Open = () => feed({ thread: { rootId: 1, root: post(1), replies: [], agents: [], startedBy: 1 } })

describe('applyEvent', () => {
  describe('post-created', () => {
    it('appends a new top-level post once', () => {
      const s = feed()

      applyEvent(s, 'post-created', post(1)); applyEvent(s, 'post-created', post(1))

      expect(s.posts.map(p => p.id)).toEqual([1])
    })

    it('ignores a post for another channel', () => {
      const s = feed()

      applyEvent(s, 'post-created', post(1, { channelId: 2 }))

      expect(s.posts).toEqual([])
    })

    it('adds a reply to the open thread', () => {
      const s = aFeedWithAnEmptyThread1Open()

      applyEvent(s, 'post-created', post(2, { threadId: 1 }))

      expect(s.thread!.replies.map(p => p.id)).toEqual([2])
    })

    it('leaves a reply to another thread out of the open thread', () => {
      const s = aFeedWithAnEmptyThread1Open()

      applyEvent(s, 'post-created', post(3, { threadId: 99 }))

      expect(s.thread!.replies).toEqual([])
    })

    it('never puts a reply in the feed', () => {
      const s = aFeedWithAnEmptyThread1Open()

      applyEvent(s, 'post-created', post(2, { threadId: 1 })); applyEvent(s, 'post-created', post(3, { threadId: 99 }))

      expect(s.posts).toEqual([])
    })
  })

  describe('post-deleted', () => {
    it('takes a deleted reply out of the thread', () => {
      const s = aFeedWithThread1Open()

      applyEvent(s, 'post-deleted', { id: 2, channelId: 1 })

      expect(s.thread!.replies.map(p => p.id)).toEqual([3])
    })

    it('ignores a deletion in another channel', () => {
      const s = aFeedWithThread1Open()

      applyEvent(s, 'post-deleted', { id: 5, channelId: 2 })

      expect(s.posts.map(p => p.id)).toEqual([1, 5])
    })

    it('takes a deleted post out of the feed', () => {
      const s = aFeedWithThread1Open()

      applyEvent(s, 'post-deleted', { id: 1, channelId: 1 })

      expect(s.posts.map(p => p.id)).toEqual([5])
    })

    it('closes the thread whose root was deleted', () => {
      const s = aFeedWithThread1Open()

      applyEvent(s, 'post-deleted', { id: 1, channelId: 1 })

      expect(s.thread).toBeNull()
    })
  })

  describe('post-delta', () => {
    it('appends streamed text to a reply in the thread', () => {
      const s = feed({ thread: { rootId: 1, root: post(1), replies: [post(2, { threadId: 1, body: 'He', streaming: true })], agents: [], startedBy: 1 } })

      applyEvent(s, 'post-delta', { id: 2, text: 'llo' })

      expect(s.thread!.replies[0].body).toBe('Hello')
    })

    it('appends a delta that starts where the text ends', () => {
      const s = feed({ posts: [post(1, { body: 'Hello', streaming: true })] })

      applyEvent(s, 'post-delta', { id: 1, text: ' wor', offset: 5 })

      expect(s.posts[0].body).toBe('Hello wor')
    })

    it('skips text already shown and appends what is new after it', () => {
      const s = feed({ posts: [post(1, { body: 'Hello wor', streaming: true })] })

      applyEvent(s, 'post-delta', { id: 1, text: 'lo wor', offset: 3 })      // already shown, nothing new
      applyEvent(s, 'post-delta', { id: 1, text: 'ld', offset: 9 })

      expect(s.posts[0].body).toBe('Hello world')
    })

    it('waits for the stored text after a gap instead of garbling the answer', () => {
      const s = feed({ posts: [post(1, { body: 'Hel', streaming: true })] })

      applyEvent(s, 'post-delta', { id: 1, text: 'orld', offset: 7 })

      expect(s.posts[0].body).toBe('Hel')
    })
  })

  describe('post-updated', () => {
    it('replaces the fields (streaming ends, a tool finishes)', () => {
      const s = feed({ posts: [post(1, { streaming: true })] })

      applyEvent(s, 'post-updated', post(1, { streaming: false, body: 'done' }))

      expect(s.posts[0]).toMatchObject({ streaming: false, body: 'done' })
    })

    it('never replaces a newer copy with an older one', () => {
      const s = feed({ posts: [post(1, { body: 'newer', position: 9 })] })

      applyEvent(s, 'post-updated', post(1, { body: 'older', position: 4 }))

      expect(s.posts[0].body).toBe('newer')
    })

    it('never makes a streaming answer shorter when a stored segment arrives', () => {
      const s = feed({ posts: [post(1, { body: 'Hello world', streaming: true, position: 4 })] })

      applyEvent(s, 'post-updated', post(1, { body: 'Hello', streaming: true, position: 5 }))

      expect(s.posts[0].body).toBe('Hello world')
    })

    it('takes the finished answer once it has stopped streaming', () => {
      const s = feed({ posts: [post(1, { body: 'Hello world', streaming: true, position: 4 })] })
      applyEvent(s, 'post-updated', post(1, { body: 'Hello', streaming: true, position: 5 }))

      applyEvent(s, 'post-updated', post(1, { body: 'Hello world!', streaming: false, position: 6 }))

      expect(s.posts[0]).toMatchObject({ body: 'Hello world!', streaming: false })
    })
  })

  describe('post-upsert (catching up)', () => {
    it('replaces a post we have', () => {
      const s = feed({ posts: [post(1, { body: 'old', position: 3 })] })

      applyEvent(s, 'post-upsert', post(1, { body: 'new', position: 5 }))

      expect(s.posts.map(p => [p.id, p.body])).toEqual([[1, 'new']])
    })

    it('adds a post we never saw', () => {
      const s = feed({ posts: [post(1, { body: 'new', position: 5 })] })

      applyEvent(s, 'post-upsert', post(2, { position: 6 }))

      expect(s.posts.map(p => [p.id, p.body])).toEqual([[1, 'new'], [2, 'hi']])
    })

    it('shows posts that arrive out of order in the order they were made', () => {
      const s = aFeedWithAnEmptyThread1Open()

      applyEvent(s, 'post-upsert', post(4, { threadId: 1 }))
      applyEvent(s, 'post-upsert', post(2, { threadId: 1 }))
      applyEvent(s, 'post-upsert', post(3, { threadId: 1 }))

      expect(s.thread!.replies.map(p => p.id)).toEqual([2, 3, 4])
    })
  })

  describe('thread-updated', () => {
    const aThreadOfTwoReplies = () => ({ rootId: 1, channelId: 1, post: post(1, { replyCount: 2, hasThread: true }), agents: [{ id: 7, handle: 'reviewer' }] })

    it('refreshes the reply count in the feed', () => {
      const s = feed({ posts: [post(1)], thread: { rootId: 1, root: post(1), replies: [], agents: [], startedBy: 1 } })

      applyEvent(s, 'thread-updated', aThreadOfTwoReplies())

      expect(s.posts[0].replyCount).toBe(2)
    })

    it('refreshes the open thread\'s agents', () => {
      const s = feed({ posts: [post(1)], thread: { rootId: 1, root: post(1), replies: [], agents: [], startedBy: 1 } })

      applyEvent(s, 'thread-updated', aThreadOfTwoReplies())

      expect(s.thread!.agents).toHaveLength(1)
    })
  })
})
