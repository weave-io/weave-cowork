import { describe, expect, it, vi } from 'vitest'
import type { Post } from './types'

// The app hub, faked: it connects when the test says so, and answers CatchUp with what the server committed after a position.
const hub = vi.hoisted(() => {
  const fake = {
    connect: () => {},
    committedAfter: new Map<number, { head: number; messages: Array<{ name: string; payload: unknown }> }>(),
    handlers: new Map<string, (p: unknown) => void>(),
    on(evt: string, f: (p: unknown) => void) { fake.handlers.set(evt, f) },
    onreconnected() {}, onreconnecting() {}, onclose() {},
    start: () => new Promise<void>(resolve => { fake.connect = resolve }),
    async invoke(method: string, after?: number) {
      if (method !== 'CatchUp') return undefined
      return { truncated: false, ...(fake.committedAfter.get(after!) ?? { head: after, messages: [] }) }
    },
  }
  return fake
})
vi.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: class { withUrl() { return this } withAutomaticReconnect() { return this } build() { return hub } },
}))

// The server's reads, as they are when the page loads: the bootstrap at position 7, #general with Rosa's first post, and her thread 20.
const post = (id: number, body: string, over: Partial<Post> = {}): Post => ({
  id, channelId: 3, threadId: null, authorId: 2, body, kind: 'text', meta: null, streaming: false, createdAt: 0, replyCount: 0, hasThread: false, ...over,
})
const reads: Record<string, unknown> = {
  '/setup/status': { needsSetup: false, serverName: 'Lumen Labs', sso: true },
  '/bootstrap': { server: { name: 'Lumen Labs' }, meId: 1, isAdmin: true, members: [], channels: [{ id: 3, name: 'general' }], projects: [], position: 7 },
  '/channels/3/posts': [post(10, 'first, before Sam looks'), post(20, 'Tax APIs: wire Levy in behind a flag', { hasThread: true })],
  '/threads/20': { root: post(20, 'Tax APIs: wire Levy in behind a flag', { hasThread: true }), replies: [], agents: [], startedBy: 2, thread: null, canRename: false },
  '/channels/3/private-lines': [], '/thread-list': [], '/unread': { channels: {}, mentions: 0, mentionsIn: {}, requests: 0 }, '/canvas-kinds': [],
}
vi.mock('./api', () => ({
  ApiError: class extends Error {},
  get: async (path: string) => reads[path],
  post: async () => ({}),
}))

/** A page loading afresh (its own store and hub), whose server committed `messages` after the bootstrap's position. */
async function aPageWhoseServerCommittedMeanwhile(...messages: Array<{ name: string; payload: unknown }>) {
  vi.resetModules()
  hub.committedAfter.clear()
  hub.committedAfter.set(7, { head: 7 + messages.length, messages })
  return await import('./store')
}
/** Lets the page's pending promises (the hub's start, its catch-up) settle. */
const settled = () => new Promise(resolve => setTimeout(resolve, 0))

describe('the app hub, once it connects', () => {
  it('gives a page that read a channel first what was said there in between, without a reload', async () => {
    const { init, openChannel, store } = await aPageWhoseServerCommittedMeanwhile({ name: 'post-upsert', payload: { ...post(11, 'second, while Sam connects'), at: 8 } })
    await init(); await openChannel(3)

    hub.connect(); await settled()

    expect(store.feed.posts.map(p => p.body)).toContain('second, while Sam connects')
  })

  it("gives a page that read a thread first the canvas card an agent posted in it meanwhile", async () => {
    const { init, openChannel, openThread, store } = await aPageWhoseServerCommittedMeanwhile(
      { name: 'post-upsert', payload: { ...post(21, 'cowork/tax-apis-wire-levy-in-20', { threadId: 20, kind: 'canvas', authorId: 4 }), at: 8 } })
    await init(); await openChannel(3); await openThread(20)

    hub.connect(); await settled()

    expect(store.feed.thread!.replies.map(p => [p.id, p.kind])).toEqual([[21, 'canvas']])
  })

  it('moves the page on to the position its catch-up reached, so a reconnect asks only for what came after', async () => {
    const { init, store } = await aPageWhoseServerCommittedMeanwhile({ name: 'post-upsert', payload: { ...post(11, 'second, while Sam connects'), at: 8 } })
    await init()

    hub.connect(); await settled()

    expect(store.position).toBe(8)
  })
})
