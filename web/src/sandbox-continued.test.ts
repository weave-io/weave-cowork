import { describe, expect, test } from 'vitest'
import { keptWorkLost, keptWorkWaits } from './sandbox-continued'

// A continuing thread's sandbox when the pool with the archived thread's kept workspace was removed (thread archive, Continue in a new thread).
describe('a continuing thread’s sandbox whose kept workspace went with a removed pool', () => {
  test('while it waits for another pool, it says the work never pushed went with the removed pool', () => {
    expect(keptWorkLost('pool-01', 'fixer', 'waiting')).toBe('pool-01 was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer starts on another pool, from the branch as the repository has it. Replies sent now wait in order.')
  })
  test('once it runs, it still says the work never pushed went with the removed pool', () => {
    expect(keptWorkLost('pool-01', 'fixer', 'running')).toBe('pool-01 was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer started from the branch as the repository has it.')
  })
})

// A continuing thread's sandbox waiting for the pool with the archived thread's kept workspace, which is offline: the agent gets a new sandbox and a
// new harness session from that workspace's commits, so it doesn't pick up where it was.
describe('a continuing thread’s sandbox waiting for the offline pool with the archived thread’s workspace', () => {
  test('it says the agent starts a new sandbox from that work once the pool is back', () => {
    expect(keptWorkWaits('pool-01', 'fixer')).toBe('The archived thread’s work is on pool-01. When pool-01 is back, fixer starts a new sandbox from it. Replies sent now wait in order.')
  })
})
