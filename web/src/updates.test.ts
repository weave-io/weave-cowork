import { describe, expect, it } from 'vitest'
import { historyText, stateText, troubleLine, type UpdateEntry, type UpdatesView } from './updates'

// Invented data: Lumen Labs' server on 61e3f08, main at 4f2c9e1 and 7aa31c4.
const NOW = Date.UTC(2026, 11, 14, 19, 45)
const UK = { locale: 'en-GB', timeZone: 'UTC' }
const running = { commit: '61e3f08a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e', shortCommit: '61e3f08', date: Date.UTC(2026, 11, 13, 8, 55) }
const updater = { name: 'The single-host script', machine: 'lumen-host', follows: 'main', everyMinutes: 5, automatic: true,
  turnOnCommand: 'deploy/single-host/cowork-host.sh auto-update on', logsCommand: 'deploy/single-host/cowork-host.sh logs update' }
const view = (state: UpdatesView['state'], more: Partial<UpdatesView> = {}): UpdatesView =>
  ({ version: running, runningSince: null, updater, lastReport: NOW - 3 * 60_000, state, recent: [], earlier: 0, ...more })
const failed = (more: Partial<UpdateEntry> = {}): UpdateEntry => ({ from: running.commit, to: '4f2c9e1a7b', outcome: 'failed', step: 'Building the sandbox image',
  output: 'tar (child): bzip2: Cannot exec', wentBack: false, healthy: true, startedAt: NOW - 600_000, endedAt: NOW - 240_000, took: null, ...more })

describe('Updates', () => {
  it('says a server whose updater found nothing newer is up to date, and when it last checked', () => {
    expect(stateText(view({ kind: 'up-to-date' }), NOW, UK)).toEqual({ title: 'Up to date', detail: 'Nothing newer on main · checked 3 minutes ago' })
  })

  it('says how far behind main a server is and which version it updates to next', () => {
    expect(stateText(view({ kind: 'behind', behind: 3, passed: 2, newest: '7aa31c4b2b' }), NOW, UK)).toEqual({
      title: '3 commits behind main', detail: '2 passed their checks. Updating to 7aa31c4 within 5 minutes · checked 3 minutes ago' })
  })

  it('says nothing will update a server none of whose newer commits passed their checks', () => {
    expect(stateText(view({ kind: 'behind', behind: 1, passed: 0, newest: null }), NOW, UK).detail).toBe('None has passed its checks yet · checked 3 minutes ago')
  })

  it('says automatic updates are off and how far behind the server is', () => {
    expect(stateText(view({ kind: 'off', behind: 12, passed: 11 }), NOW, UK).title).toBe('Automatic updates are off · 12 commits behind main')
  })

  it('says which step a running update is on, its number out of how many, and since when', () => {
    expect(stateText(view({ kind: 'updating', to: '4f2c9e1a7b', step: 'Building the server and the runner', number: 2, of: 5, stepAt: NOW - 60_000, startedAt: NOW - 60_000 }), NOW, UK).detail)
      .toBe('Building the server and the runner (step 2 of 5) · started 1 minute ago. The server restarts at the end; the app reconnects by itself.')
  })

  it('says how long a running update has taken once it is past its first step', () => {
    expect(stateText(view({ kind: 'updating', to: '4f2c9e1a7b', step: 'Building the sandbox image', number: 3, of: 5, stepAt: NOW - 120_000, startedAt: NOW - 420_000 }), NOW, UK).detail)
      .toBe('Building the sandbox image (step 3 of 5) · started 2 minutes ago · updating for 7 min. The server restarts at the end; the app reconnects by itself.')
  })

  it('says the step of an update whose updater doesn’t number its steps without a number', () => {
    expect(stateText(view({ kind: 'updating', to: '4f2c9e1a7b', step: 'Building the new version', startedAt: NOW - 60_000 }), NOW, UK).detail)
      .toBe('Building the new version · started 1 minute ago. The server restarts at the end; the app reconnects by itself.')
  })

  it('says which step a failed update stopped at and that the server is still on its version', () => {
    expect(stateText(view({ kind: 'failing', since: NOW - 60_000, tries: 14, last: failed() }), NOW, UK).detail)
      .toBe('Still on 61e3f08, which is healthy. The last try, to 4f2c9e1 at 14 Dec, 19:41, failed while building the sandbox image:')
  })

  it('tells admins across the app since when updates have failed, which version still runs, and how many tries', () => {
    expect(troubleLine({ since: Date.UTC(2026, 11, 13, 9, 10), tries: 14, stillOn: running }, NOW, UK))
      .toEqual({ title: 'Updates have failed since 13 Dec, 09:10', rest: 'still on 13 Dec 2026 (61e3f08) · 14 tries' })
  })

  it('lists an update that went back as going back to the version it came from', () => {
    expect(historyText(failed({ wentBack: true })).title).toBe('Couldn’t update to 4f2c9e1; went back to 61e3f08')
  })

  it('lists an update that worked with how long it took', () => {
    expect(historyText(failed({ outcome: 'updated', took: 240 }))).toEqual({ icon: 'ok', title: 'Updated from 61e3f08 to 4f2c9e1', why: 'Took 4 min' })
  })
})
