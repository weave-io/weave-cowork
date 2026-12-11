// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, type App } from 'vue'
import ThreadDot from './ThreadDot.vue'
import { store } from '../../store'
import type { ThreadStatus } from '../../types'

// Session list B: a thread's row marks only what needs you, in one fixed slot; a done or idle thread is empty unless it has unread replies.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; document.body.innerHTML = '' })

const ROSA = 2
const aStatus = (over: Partial<ThreadStatus>): ThreadStatus => ({ state: 'done', waitingForId: null, waitingFor: null, outcome: null, outcomePostId: null, ...over } as ThreadStatus)
function theSlotFor(status: ThreadStatus | null, unread = 0) {
  store.meId = ROSA
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(ThreadDot, { status, unread }); app.mount(host)
  return host.querySelector<HTMLElement>('[data-testid=thread-dot]')!
}

describe('ThreadDot', () => {
  test('a thread waiting for you shows an amber question mark', () => {
    const slot = theSlotFor(aStatus({ state: 'waiting', waitingForId: ROSA, waitingFor: 'Rosa' }))

    expect(slot.querySelector('.mark.waiting')?.textContent).toBe('?')
  })
  test('a working thread shows the live line\'s glyph', () => {
    const slot = theSlotFor(aStatus({ state: 'working' }))

    expect(slot.querySelector('.live-glyph')).not.toBeNull()
  })
  test('a done thread with unread replies shows a blue dot, and says how many', () => {
    const slot = theSlotFor(aStatus({ state: 'done' }), 3)

    expect([slot.querySelector('.unread-dot') !== null, slot.getAttribute('aria-label')]).toEqual([true, 'done, 3 unread'])
  })
  test('a done thread you have read leaves the slot empty', () => {
    const slot = theSlotFor(aStatus({ state: 'done' }))

    expect(slot.children.length).toBe(0)
  })
})
