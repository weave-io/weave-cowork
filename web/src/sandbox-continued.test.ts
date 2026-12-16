import { describe, expect, test } from 'vitest'
import { keptWorkLost } from './sandbox-continued'

// A continuing thread's sandbox when the pool with the archived thread's kept workspace was removed (thread archive, Continue in a new thread).
describe('a continuing thread’s sandbox whose kept workspace went with a removed pool', () => {
  test('while it waits for another pool, it says the work never pushed went with the removed pool', () => {
    expect(keptWorkLost('pool-01', 'fixer', 'waiting')).toBe('pool-01 was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer starts on another pool, from the branch as the repository has it. Replies sent now wait in order.')
  })
  test('once it runs, it still says the work never pushed went with the removed pool', () => {
    expect(keptWorkLost('pool-01', 'fixer', 'running')).toBe('pool-01 was removed with the archived thread’s workspace, so anything it never pushed went with it. fixer started from the branch as the repository has it.')
  })
})
