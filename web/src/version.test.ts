import { describe, expect, it } from 'vitest'
import { versionForReport, versionLabel } from './version'

const commit = '4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e'
const built = { commit, shortCommit: '4f2c9e1', date: Date.UTC(2026, 11, 14, 18, 41, 5) }

describe('a server version', () => {
  it('reads as the commit’s date and its short id', () => {
    expect(versionLabel(built)).toBe('14 Dec 2026 · 4f2c9e1')
  })
  it('takes the date in UTC, so a commit late in the evening reads the same everywhere', () => {
    expect(versionLabel({ ...built, date: Date.UTC(2026, 11, 14, 23, 30) })).toBe('14 Dec 2026 · 4f2c9e1')
  })
  it('without a date, reads as the short id alone', () => {
    expect(versionLabel({ ...built, date: null })).toBe('4f2c9e1')
  })
  it('from a build that knew no version, has no label', () => {
    expect(versionLabel({ commit: null, shortCommit: null, date: null })).toBeNull()
  })
  it('copied for a bug report, names the whole commit', () => {
    expect(versionForReport(built)).toBe(`CoWork 14 Dec 2026 (${commit})`)
  })
})
