// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import { createRouter, createMemoryHistory } from 'vue-router'
import ThreadView from './ThreadView.vue'
import { store } from '../../store'
import type { Channel, Member, Post, ThreadAgent } from '../../types'

// A thread's full view names, before its title, the conversation it hangs off (a link back to its post), as the sidebar names it: a channel by
// its name (the # is a mark), a direct message by who it's with, never the name it's stored under. Invented data: Alex, Rosa, Alex's agent researcher.
let app: App | null = null
afterEach(() => {
  app?.unmount(); app = null
  Object.assign(store, { meId: null, members: [], channels: [], feed: { channelId: null, posts: [], thread: null } })
  document.body.innerHTML = ''; vi.unstubAllGlobals()
})

const member = (id: number, kind: Member['kind'], handle: string, displayName: string): Member => ({ id, kind, handle, displayName, removed: false,
  role: null, ownerId: kind === 'agent' ? 1 : null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: true })
const alex = member(1, 'person', 'alex', 'Alex'), rosa = member(2, 'person', 'rosa', 'Rosa'), researcher = member(40, 'agent', 'researcher', 'researcher')
const aChannel = (id: number, kind: Channel['kind'], name: string, memberIds: number[]): Channel =>
  ({ id, name, kind, topic: '', isPrivate: kind === 'direct', creatorId: alex.id, memberIds, canManage: false, projectId: null })
const checkoutApp = aChannel(9, 'text', 'checkout-app', [alex.id, rosa.id])
const directWithResearcher = aChannel(12, 'direct', 'dm-dc8754c5fe', [alex.id, researcher.id])
const directWithRosaAndResearcher = aChannel(13, 'direct', 'dm-7a01b2c3d4', [alex.id, rosa.id, researcher.id])

const aPostIn = (channel: Channel): Post => ({ id: 100, channelId: channel.id, threadId: null, authorId: alex.id, body: 'Find the rounding rule for refunds',
  kind: 'text', meta: null, streaming: false, createdAt: Date.now(), replyCount: 0, hasThread: true })

const inTheThread = (m: Member): ThreadAgent => ({ id: m.id, handle: m.handle, displayName: m.displayName, online: true, busy: false, queued: 0, harnessCommand: ['opencode', 'acp'], runnerHost: 'studio', ownerId: alex.id })

async function aThreadIn(channel: Channel, agents: ThreadAgent[] = []) {
  vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status: 200 })))
  const root = aPostIn(channel)
  Object.assign(store, { meId: alex.id, members: [alex, rosa, researcher], channels: [checkoutApp, directWithResearcher, directWithRosaAndResearcher],
    feed: { channelId: channel.id, posts: [root], thread: { rootId: root.id, root, replies: [], agents, startedBy: alex.id } } })
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] })
  await router.push(`/c/${channel.id}/t/${root.id}`)
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(ThreadView).use(router); app.mount(host)
  await nextTick()
  return document.querySelector('[data-testid=thread-channel-link] [data-channel-name]')?.textContent?.trim()
}

describe('Thread view', () => {
  test('a thread in a channel names the channel before its title', async () => {
    expect(await aThreadIn(checkoutApp)).toBe('checkout-app')
  })

  test('a thread in a direct message names who it is with, not the direct message\'s stored name', async () => {
    expect(await aThreadIn(directWithResearcher)).toBe('researcher')
  })

  test('a thread in a group message names everyone else in it', async () => {
    expect(await aThreadIn(directWithRosaAndResearcher)).toBe('Rosa and researcher')
  })
})

describe('Under a thread\'s reply box', () => {
  const line = () => document.querySelector('[data-testid=who-gets-this]')?.textContent?.replace(/\s+/g, ' ').trim()

  test('it says only people get a reply that mentions no agent, with the agent\'s name to press', async () => {
    await aThreadIn(checkoutApp, [inTheThread(researcher)])

    expect(line()).toBe('Only people get this. Give it to@researcher')
  })

  test('pressing the name puts the mention before what was typed', async () => {
    await aThreadIn(checkoutApp, [inTheThread(researcher)])
    const box = document.querySelector<HTMLTextAreaElement>('[data-testid=composer]')!
    box.value = 'the old way, please'; box.dispatchEvent(new Event('input')); await nextTick()

    document.querySelector<HTMLButtonElement>('[data-give=researcher]')!.click(); await nextTick()

    expect(box.value).toBe('@researcher the old way, please')
  })

  test('it says nothing in a direct message with one agent, where every reply is for it', async () => {
    await aThreadIn(directWithResearcher, [inTheThread(researcher)])

    expect(line()).toBeUndefined()
  })

  test('it says who gets the reply in a group message, where an agent needs a mention', async () => {
    await aThreadIn(directWithRosaAndResearcher, [inTheThread(researcher)])

    expect(line()).toBe('Only people get this. Give it to@researcher')
  })
})
