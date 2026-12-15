import { describe, expect, it } from 'vitest'
import { dueLabel, presets } from './later'

// Wednesday 17 December 2026, 10:20 local time
const wednesday = new Date(2026, 11, 17, 10, 20)

describe('presets', () => {
  it('offers in an hour, tomorrow at 9:00 and next Monday at 9:00', () => {
    expect(presets(wednesday).map(p => [p.label, new Date(p.at).toString()])).toEqual([
      ['In an hour', new Date(2026, 11, 17, 11, 20).toString()],
      ['Tomorrow', new Date(2026, 11, 18, 9, 0).toString()],
      ['Monday', new Date(2026, 11, 21, 9, 0).toString()],
    ])
  })
  it('on a Monday, offers the Monday after', () => {
    expect(new Date(presets(new Date(2026, 11, 21, 8, 0))[2].at).getDate()).toBe(28)
  })
})

describe('dueLabel', () => {
  it('says only the time for today', () => {
    expect(dueLabel(new Date(2026, 11, 17, 11, 0).getTime(), wednesday)).not.toMatch(/Tomorrow|Dec/)
  })
  it('says Tomorrow for tomorrow', () => {
    expect(dueLabel(new Date(2026, 11, 18, 9, 0).getTime(), wednesday)).toMatch(/^Tomorrow, /)
  })
})
