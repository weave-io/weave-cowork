// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { createApp, type App } from 'vue'
import { createMemoryHistory, createRouter, type Router } from 'vue-router'
import PostItem from './PostItem.vue'
import { side } from '../sideConversations'
import { store } from '../store'
import type { Member, Post } from '../types'

// Lumen Labs: in Rosa's thread 1 in #checkout-app (channel 3), Sam says what finance calls the October cut-over (post 5), and fixer's answer
// (post 9) cites it. #payments is channel 4.
let app: App | null = null, router: Router
const member = (id: number, handle: string, displayName: string, kind: Member['kind']): Member => ({ id, kind, handle, displayName, removed: false, role: null,
  ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const post = (id: number, authorId: number, body: string, threadId: number | null = 1, meta: any = null): Post => ({ id, channelId: 3, threadId, authorId, body, kind: 'text', createdAt: 0, meta, replyCount: 0 } as unknown as Post)
const rosa = 2, sam = 3, fixer = 12
const rosasThread = () => { const root = post(1, rosa, 'What does roundTax do?', null); return { rootId: 1, root, replies: [post(5, sam, 'They call the October cut-over HERON.')], agents: [], startedBy: rosa } }

/** The server's answers to GET /api/posts/{id}: those it's given here, and "No such message." for any other. */
function theServerKnows(posts: Record<number, object>) {
  vi.stubGlobal('fetch', async (url: string) => {
    const p = posts[Number(url.split('/').pop())]
    return new Response(JSON.stringify(p ?? { error: 'No such message.' }), { status: p ? 200 : 404 })
  })
}

beforeEach(() => {
  store.members = [member(rosa, 'rosa', 'Rosa Delgado', 'person'), member(sam, 'sam', 'Sam Okafor', 'person'), member(fixer, 'fixer', 'fixer', 'agent')]
  store.feed = { channelId: 3, posts: [], thread: rosasThread() }
  side.feed = null
  Element.prototype.scrollIntoView = () => {}
})
afterEach(() => { app?.unmount(); app = null; document.body.innerHTML = ''; vi.unstubAllGlobals() })

/** The post's text as it shows in the thread's full view, beside Sam's reply. */
function shown(p: Post) {
  document.body.innerHTML = '<div data-testid="thread-view"><div data-post="5"></div><div id="here"></div></div>'
  router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:all(.*)*', component: { template: '<i/>' } }] })
  app = createApp(PostItem, { post: p, inThread: true })
  app.use(router).mount('#here')
  return document.querySelector<HTMLElement>('#here .body')!
}
const chip = (body: HTMLElement, id: number) => body.querySelector<HTMLElement>(`[data-cite="${id}"]`)

describe('an agent’s answer in an ordinary thread', () => {
  test('shows a cite as a chip that names who wrote the post', () => {
    const body = shown(post(9, fixer, 'Finance calls the October cut-over HERON [post 5].'))

    expect(chip(body, 5)?.textContent).toContain('Sam Okafor')
  })

  test('shows no raw cite', () => {
    const body = shown(post(9, fixer, 'Finance calls the October cut-over HERON [post 5].'))

    expect(body.textContent).not.toContain('[post 5]')
  })

  test('lights the post beside it when its chip is pressed', () => {
    const body = shown(post(9, fixer, 'HERON [post 5].'))

    chip(body, 5)!.click()

    expect(document.querySelector('[data-post="5"]')!.hasAttribute('data-focused')).toBe(true)
  })

  test('opens a cited post of another thread at that post when its chip is pressed', async () => {
    theServerKnows({ 40: { id: 40, channelId: 4, threadId: 38, authorId: sam, createdAt: 0 } })
    const body = shown(post(9, fixer, 'Payments agreed [post 40].'))
    await vi.waitUntil(() => chip(body, 40))

    chip(body, 40)!.click()

    await vi.waitUntil(() => router.currentRoute.value.fullPath === '/c/4/threads/38?post=40')
  })

  test('says only the id of a cited post this person can’t see', async () => {
    theServerKnows({})
    const body = shown(post(9, fixer, 'Leads agreed [post 61].'))
    await vi.waitUntil(() => body.querySelector('.cite')?.hasAttribute('title'))

    expect(body.querySelector('.cite')!.outerHTML).toMatch(/^<span [^>]*>post 61<\/span>$/)
  })
})

test('a person’s "[post 5]" stays as they typed it', () => {
  const body = shown(post(10, rosa, 'What is [post 5]?'))

  expect(body.textContent).toContain('[post 5]')
})

test('an answer in a side conversation shows a cite of the thread it’s about as a chip', () => {
  const opening = { ...post(70, rosa, 'Who said so?', null, { about: { threadId: 1, postId: null } }), channelId: 9 }
  side.feed = { channelId: 9, posts: [], thread: { rootId: 70, root: opening, replies: [], agents: [], startedBy: rosa } }

  const body = shown({ ...post(71, fixer, 'Sam did [post 5].', 70), channelId: 9 })

  expect(chip(body, 5)?.textContent).toContain('Sam Okafor')
})
