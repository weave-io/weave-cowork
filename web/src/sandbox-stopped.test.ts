import { describe, expect, test } from 'vitest'
import { stoppedLineDetail, stoppedFooter } from './sandbox-stopped'

// Resolving frees the slot (ideas/thread-lifecycle, step 2 of mockups/cowork/thread-lifecycle.html): a done thread's sandbox stops at once,
// and the thread says so under its outcome.
describe('a done thread’s sandbox', () => {
  test('the line under the outcome says the pool has the slot back and the workspace stays', () => {
    expect(stoppedLineDetail('pool-01')).toBe('Its slot on pool-01 is free; its workspace stays, so a follow-up picks up where it left off.')
  })
  test('the line names no pool when it isn’t known', () => {
    expect(stoppedLineDetail(null)).toBe('Its slot on its pool is free; its workspace stays, so a follow-up picks up where it left off.')
  })
  test('the sandbox’s card says it is stopping because the thread is done', () => {
    expect(stoppedFooter('suspending')).toBe('Stopping: the thread is done.')
  })
  test('the sandbox’s card says it stopped because the thread is done, and that a follow-up resumes it', () => {
    expect(stoppedFooter('suspended')).toBe('Stopped: the thread is done. Its workspace is kept, so a follow-up picks up where it left off.')
  })
})
