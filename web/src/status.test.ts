import { describe, expect, it } from 'vitest'
import { statusLine, statusPresets } from './status'

describe('statusLine', () => {
  it('is the emoji and the words', () => {
    expect(statusLine({ personStatus: { emoji: '🌴', text: 'On leave until Mon 22 Dec', until: null } })).toBe('🌴 On leave until Mon 22 Dec')
  })
  it('is nothing without a status', () => {
    expect(statusLine({ personStatus: null })).toBe('')
  })
})

describe('statusPresets', () => {
  it('clears In meetings at midnight', () => {
    expect(statusPresets(new Date(2026, 11, 16, 10, 0))[0].until).toBe(new Date(2026, 11, 17).getTime())
  })
})
