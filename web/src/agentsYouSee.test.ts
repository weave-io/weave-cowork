import { describe, expect, it } from 'vitest'
import { agentsYouSee, filterAgents } from './agentsYouSee'
import type { Member } from './types'

// Lumen Labs: Alex (admin) made the team agents reviewer (in checkout-app, Sam's project) and researcher (in docs-site, not Sam's); Alex's
// personal agent fixer, Sam's personal agent scribe.
const person = (id: number, handle: string, role: Member['role'] = null): Member => ({ id, kind: 'person', handle, displayName: handle, removed: false, role, ownerId: null,
  about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const alex = person(1, 'alex', 'admin'), sam = person(3, 'sam')
const agent = (id: number, handle: string, ownerId: number, placement: 'pool' | 'runner'): Member => ({ ...person(id, handle), kind: 'agent', ownerId, placement, role: null })
const reviewer = agent(10, 'reviewer', alex.id, 'pool'), researcher = agent(11, 'researcher', alex.id, 'pool')
const fixer = agent(12, 'fixer', alex.id, 'runner'), scribe = agent(13, 'scribe', sam.id, 'runner')
const everyone = [alex, sam, reviewer, researcher, fixer, scribe]
const handles = (ms: Member[]) => ms.map(m => m.handle)
const asSam = { meId: sam.id, isAdmin: false, inYourProjects: new Set([reviewer.id, fixer.id]) }

describe('the agents someone sees in Settings', () => {
  it('are every agent, for an admin', () => {
    expect(handles(agentsYouSee(everyone, { meId: alex.id, isAdmin: true, inYourProjects: null }))).toEqual(['reviewer', 'researcher', 'fixer', 'scribe'])
  })

  it('are the team agents in their projects and their own agents, for anyone else', () => {
    expect(handles(agentsYouSee(everyone, asSam))).toEqual(['reviewer', 'scribe'])
  })

  it('are only their own agents while their projects’ agents aren’t known yet', () => {
    expect(handles(agentsYouSee(everyone, { ...asSam, inYourProjects: null }))).toEqual(['scribe'])
  })
})

describe('the Agents filters', () => {
  const all = [reviewer, researcher, fixer, scribe]

  it('Team shows team agents', () => {
    expect(handles(filterAgents(all, 'team', alex.id))).toEqual(['reviewer', 'researcher'])
  })

  it('Personal shows personal agents, whoever owns them', () => {
    expect(handles(filterAgents(all, 'personal', alex.id))).toEqual(['fixer', 'scribe'])
  })

  it('Yours shows your personal agents, not the team agents you made', () => {
    expect(handles(filterAgents(all, 'yours', alex.id))).toEqual(['fixer'])
  })
})
