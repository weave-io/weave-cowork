// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import Composer from './Composer.vue'
import { sending, clearOutgoing } from '../sending'
import { drafts } from '../sideConversations'
import { store } from '../store'

// The composer writes to one conversation (a channel, or a thread in it). A message the server refused comes back to that conversation's
// composer when the person chooses "Edit" (sending.ts); every other composer leaves it alone.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; clearOutgoing(); drafts.toPlace = null; document.body.innerHTML = '' })

function aComposerFor(channelId: number, threadId: number | null) {
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(Composer, { placeholder: 'Message #checkout-app', channelId, threadId }); app.mount(host)
  return host.querySelector<HTMLTextAreaElement>('[data-testid=composer]')!
}
const anEditOf = (channelId: number, threadId: number | null, body: string) => { sending.edit = { channelId, threadId, body, n: 1 } }

describe('Composer', () => {
  test('a refused message put back to edit fills its conversation\'s composer', async () => {
    const box = aComposerFor(5, 12)

    anEditOf(5, 12, 'Rounding happens per line'); await nextTick()

    expect(box.value).toBe('Rounding happens per line')
  })

  test('a refused message put back to edit leaves another conversation\'s composer alone', async () => {
    const box = aComposerFor(5, null)

    anEditOf(5, 12, 'Rounding happens per line'); await nextTick()

    expect(box.value).toBe('')
  })

  test('sending empties the composer at once, before the server answers', async () => {
    const box = aComposerFor(5, null)
    box.value = 'Rounding happens per line'; box.dispatchEvent(new Event('input')); await nextTick()

    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' })); await nextTick()

    expect(box.value).toBe('')
  })

  // a draft reply (side conversations, slice 5): researcher's draft put in Alex's reply box in Rosa's thread 12 in channel 5
  const aDraftFor = (channelId: number, threadId: number) => { drafts.toPlace = { draftId: 'draft-1', agentId: 10, channelId, threadId, text: 'Cut-over by order date?' } }
  const researcher = () => { store.members = [{ id: 10, kind: 'agent', handle: 'researcher', displayName: 'researcher', removed: false, role: null, ownerId: 1, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false }] }

  test('a draft put in the reply box says who it was drafted with and that it posts as you', async () => {
    researcher(); aComposerFor(5, 12)

    aDraftFor(5, 12); await nextTick()

    expect(document.querySelector('[data-testid=drafted-with]')?.textContent).toBe('Drafted with researcher. It posts as you.')
  })

  test('a draft for another thread leaves this reply box alone', async () => {
    researcher(); const box = aComposerFor(5, 12)

    aDraftFor(5, 13); await nextTick()

    expect(box.value).toBe('')
  })

  test('once sent, the reply box no longer says it was drafted', async () => {
    researcher(); const box = aComposerFor(5, 12); aDraftFor(5, 12); await nextTick()

    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' })); await nextTick()

    expect(document.querySelector('[data-testid=drafted-with]')).toBeNull()
  })
})
