import { describe, expect, test } from 'vitest'
import { poolWaits, threadState } from './threads'
import type { ThreadAgent } from './types'

// Brief 1.1 (mockups/cowork/pool-offline.html): what a thread says while a team agent's sandbox waits for an offline pool, or can't come back.
const researcher = (sandbox: ThreadAgent['sandbox'], queuedPosts: number[] = []): ThreadAgent => ({
  id: 9, handle: 'researcher', displayName: 'researcher', online: false, busy: false, queued: queuedPosts.length, harnessCommand: ['opencode', 'acp'],
  runnerHost: null, ownerId: 1, placement: 'pool', sandbox, queuedPosts,
})

describe('a pool that goes offline', () => {
  test('a reply waiting for a sandbox whose pool is offline is marked as waiting for that pool', () => {
    const { marks } = poolWaits([researcher({ state: 'waiting', pool: 'pool-01', starts: 1, poolOfflineSince: 1 }, [41, 42])])
    expect(marks.get(42)).toBe('Waits for pool-01')
  })
  test('above the composer, the thread says what happens to the next message while the pool is offline', () => {
    const { hint } = poolWaits([researcher({ state: 'waiting', pool: 'pool-01', starts: 1, poolOfflineSince: 1 })])
    expect(hint).toBe('pool-01 is offline. What you send waits and goes to researcher, in order, when it’s back.')
  })
  test('a sandbox waiting for room on a pool that is online marks nothing', () => {
    const { marks, hint } = poolWaits([researcher({ state: 'waiting', pool: 'pool-01', starts: 1, poolOfflineSince: null }, [42])])
    expect([marks.size, hint]).toEqual([0, null])
  })
  test('a reply waiting for a sandbox that can’t come back is marked as waiting for a new sandbox', () => {
    const { marks } = poolWaits([researcher({ state: 'lost', pool: 'pool-01', starts: 1 }, [42])])
    expect(marks.get(42)).toBe('Waits for a new sandbox')
  })
  test('a thread whose sandbox can’t come back says "sandbox lost"', () => {
    expect(threadState({ state: 'lost', waitingForId: null, waitingFor: null, outcome: null, outcomePostId: null }, 1)).toEqual({ dot: 'lost', label: 'sandbox lost' })
  })
  test('a thread waiting for an offline pool says which pool, never "for you"', () => {
    expect(threadState({ state: 'waiting', waitingForId: null, waitingFor: 'pool-01', outcome: null, outcomePostId: null }, 1).label).toBe('waiting for pool-01')
  })
})
