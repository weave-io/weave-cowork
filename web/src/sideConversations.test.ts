import { beforeEach, describe, expect, it } from 'vitest'
import { inPickerOrder, pickerLine, projectFor, type TalkableAgent } from './sideConversations'
import { store } from './store'
import type { Member } from './types'

// Lumen Labs: Alex talks privately about a thread in #checkout-app (project Checkout app, id 1). researcher is Alex's own agent, reviewer a team
// agent in Checkout app and Docs site, fixer is Sam's agent.
const member = (id: number, handle: string, displayName = handle, kind: Member['kind'] = 'agent'): Member => ({ id, kind, handle, displayName, removed: false, role: null,
  ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const checkoutApp = { id: 1, name: 'Checkout app' }, docsSite = { id: 2, name: 'Docs site' }
const researcher: TalkableAgent = { agentId: 10, team: false, ownerId: 1, mayMessage: true, why: null, projects: [] }
const reviewer: TalkableAgent = { agentId: 11, team: true, ownerId: null, mayMessage: true, why: null, projects: [docsSite, checkoutApp] }
const fixer: TalkableAgent = { agentId: 12, team: false, ownerId: 3, mayMessage: false, projects: [],
  why: "Sam's agent: it takes work only from Sam here. Start a conversation with Sam and add it there." }

beforeEach(() => {
  store.meId = 1
  store.members = [member(1, 'alex', 'Alex', 'person'), member(3, 'sam', 'Sam', 'person'), member(10, 'researcher'), member(11, 'reviewer'), member(12, 'fixer')]
})

describe('Talk privately’s agent picker', () => {
  it('says an agent of your own is yours', () => {
    expect(pickerLine(researcher, checkoutApp.id)).toBe('Your agent')
  })

  it('says a team agent works in the thread’s project when it’s in it', () => {
    expect(pickerLine(reviewer, checkoutApp.id)).toBe('Team agent · works in Checkout app')
  })

  it('says why someone else’s agent is greyed out, in its first sentence', () => {
    expect(pickerLine(fixer, checkoutApp.id)).toBe("Sam's agent: it takes work only from Sam here.")
  })

  it('offers the agents you may message first, then the others', () => {
    expect(inPickerOrder([fixer, reviewer, researcher]).map(a => a.agentId)).toEqual([researcher.agentId, reviewer.agentId, fixer.agentId])
  })
})

describe('where a side conversation’s agent works', () => {
  it('is the thread’s project for a team agent in it', () => {
    expect(projectFor(reviewer, checkoutApp.id)).toEqual(checkoutApp)
  })

  it('is the team agent’s first project of yours when the thread is in none of them', () => {
    expect(projectFor(reviewer, null)).toEqual(docsSite)
  })

  it('is no project for a personal agent: its own direct message', () => {
    expect(projectFor(researcher, checkoutApp.id)).toBeNull()
  })
})
