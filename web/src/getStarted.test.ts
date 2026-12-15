import { describe, expect, it } from 'vitest'
import { startDone, startItems, type StartFacts } from './getStarted'

// Get started on Lumen Labs: Alex set up the server; what else is done comes from what the server knows.
const fresh = (more: Partial<StartFacts> = {}): StartFacts => ({ agents: 0, projects: 0, people: 1, invited: false, gitHost: false, ...more })
const done = (f: StartFacts) => startItems(f).filter(i => i.done).map(i => i.id)

describe('Get started', () => {
  it('on a fresh server, has only the server set up', () => {
    expect(done(fresh())).toEqual(['server'])
  })

  it('counts the first agent', () => {
    expect(done(fresh({ agents: 1 }))).toEqual(['server', 'agent'])
  })

  it('counts a project', () => {
    expect(done(fresh({ projects: 1 }))).toEqual(['server', 'project'])
  })

  it('counts people invited once someone besides you has joined', () => {
    expect(done(fresh({ people: 2 }))).toEqual(['server', 'people'])
  })

  it('counts people invited once an invite link is made, before anyone joins', () => {
    expect(done(fresh({ invited: true }))).toEqual(['server', 'people'])
  })

  it('counts a git host once one is connected', () => {
    expect(done(fresh({ gitHost: true }))).toEqual(['server', 'git-host'])
  })

  it('is done when all five are', () => {
    expect(startDone(fresh({ agents: 2, projects: 1, people: 3, gitHost: true }))).toBe(5)
  })
})
