// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import ChannelName from './ChannelName.vue'
import { store } from '../store'
import type { Channel, Member } from '../types'

// Where a post or thread says which conversation it's in (search hits, a channel's threads, a thread's header), it names it as the sidebar
// does. Invented data: Alex, Alex's agent researcher.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; Object.assign(store, { meId: null, members: [], channels: [] }); document.body.innerHTML = '' })

const member = (id: number, kind: Member['kind'], handle: string): Member => ({ id, kind, handle, displayName: handle, removed: false,
  role: null, ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: true })
const alex = member(1, 'person', 'alex'), researcher = member(40, 'agent', 'researcher')
const directWithResearcher: Channel = { id: 12, name: 'dm-dc8754c5fe', kind: 'direct', topic: '', isPrivate: true, creatorId: alex.id,
  memberIds: [alex.id, researcher.id], canManage: false, projectId: null }

async function theNameOf(channelId: number, name: string | null) {
  Object.assign(store, { meId: alex.id, members: [alex, researcher], channels: [directWithResearcher] })
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(ChannelName, { channelId, name }); app.mount(host); await nextTick()
  return host.querySelector('[data-channel-name]')?.textContent
}

describe('Channel name', () => {
  test('a direct message is named by who it is with, even when the server sent its stored name', async () => {
    expect(await theNameOf(directWithResearcher.id, 'dm-dc8754c5fe')).toBe('researcher')
  })

  test('a channel this browser does not have is named as the server named it', async () => {
    expect(await theNameOf(77, 'checkout-app')).toBe('checkout-app')
  })
})
