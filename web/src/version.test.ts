import { describe, expect, it } from 'vitest'
import { RUNNERS_SAY_THEIR_VERSION_SINCE, runnerVersionAdvice, runnerVersionLine, sandboxImageAdvice, versionForReport, versionLabel, type RunnerVersion } from './version'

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

const older: RunnerVersion = { commit: '1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13', shortCommit: '1b7d3e0', date: Date.UTC(2026, 11, 2, 10), compared: 'older', stops: 'Preview’s actions need a newer runner.' }
const unsaid: RunnerVersion = { commit: null, shortCommit: null, date: null, compared: 'unsaid', stops: null }

describe('a runner’s version', () => {
  it('reads as its version and how it stands beside the server’s', () => {
    expect(runnerVersionLine(older)).toBe('Runner 2 Dec 2026 · 1b7d3e0 · older than the server')
  })
  it('of the server’s own build, reads as the same as the server', () => {
    expect(runnerVersionLine({ ...built, compared: 'same', stops: null })).toBe('Runner 14 Dec 2026 · 4f2c9e1 · same as the server')
  })
  it('from before runners said it, reads as not saying its version', () => {
    expect(runnerVersionLine(unsaid)).toBe(`Runner from before ${RUNNERS_SAY_THEIR_VERSION_SINCE} · it doesn’t say its version`)
  })
  it('beside a server that knows no version of its own, reads as its version alone', () => {
    expect(runnerVersionLine({ ...older, compared: null })).toBe('Runner 2 Dec 2026 · 1b7d3e0')
  })
  it('older than the server, says what it stops and who updates it where', () => {
    expect(runnerVersionAdvice(older, { host: 'rosa-laptop', owner: 'Rosa' })).toBe('Preview’s actions need a newer runner. Rosa updates cowork-runner on rosa-laptop.')
  })
  it('older than the server, tells its owner to update it', () => {
    expect(runnerVersionAdvice(older, { host: 'rosa-laptop', owner: 'Rosa', isYou: true })).toBe('Preview’s actions need a newer runner. Update cowork-runner on rosa-laptop.')
  })
  it('that doesn’t say its version, says only who updates it', () => {
    expect(runnerVersionAdvice(unsaid, { host: 'sam-desktop', owner: 'Sam' })).toBe('Sam updates cowork-runner on sam-desktop.')
  })
  it('the same as the server, has nothing to do', () => {
    expect(runnerVersionAdvice({ ...older, compared: 'same', stops: null }, { host: 'rosa-laptop', owner: 'Rosa' })).toBeNull()
  })
})

const same: RunnerVersion = { ...built, compared: 'same', stops: null }
const image = { image: 'cowork-sandbox-opencode:2.4.1', host: 'build-box' }

describe('a sandbox’s runner’s version', () => {
  it('older than the server, says what it stops and to update the image on the pool’s machine', () => {
    expect(sandboxImageAdvice([older], image)).toBe('Preview’s actions need a newer runner. Update cowork-sandbox-opencode:2.4.1 on build-box: sandboxes pick it up as they start or resume.')
  })
  it('that doesn’t say its version, says only to update the image', () => {
    expect(sandboxImageAdvice([unsaid], image)).toBe('Update cowork-sandbox-opencode:2.4.1 on build-box: sandboxes pick it up as they start or resume.')
  })
  it('the same as the server in every sandbox from the image, has nothing to do', () => {
    expect(sandboxImageAdvice([same, same], image)).toBeNull()
  })
  it('older in one of the image’s sandboxes, says it once for the image', () => {
    expect(sandboxImageAdvice([same, older], image)).toBe('Preview’s actions need a newer runner. Update cowork-sandbox-opencode:2.4.1 on build-box: sandboxes pick it up as they start or resume.')
  })
})
