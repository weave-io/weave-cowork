import { describe, expect, it } from 'vitest'
import type { Member } from './types'
import { SIGNALS, onlyAgent, toggled, whoReacted } from './reactions'

const rosa = { id: 2, kind: 'person', handle: 'rosa', displayName: 'Rosa Delgado' } as Member
const sam = { id: 3, kind: 'person', handle: 'sam', displayName: 'Sam Okafor' } as Member
const reviewer = { id: 7, kind: 'agent', handle: 'reviewer', displayName: 'reviewer' } as Member
const byId = (id: number) => [rosa, sam, reviewer].find(m => m.id === id)

describe('whoReacted', () => {
  it('names the person who is looking as You, and joins the last name with and', () => {
    expect(whoReacted({ emoji: '👍', memberIds: [2, 3, 7] }, 2, byId)).toBe('You, Sam Okafor and reviewer')
  })
  it('names one person on their own', () => {
    expect(whoReacted({ emoji: '👍', memberIds: [3] }, 2, byId)).toBe('Sam Okafor')
  })
})

describe('toggled', () => {
  it('adds a new emoji after the ones already there', () => {
    expect(toggled([{ emoji: '👍', memberIds: [3] }], '🎉', 2)).toEqual([{ emoji: '👍', memberIds: [3] }, { emoji: '🎉', memberIds: [2] }])
  })
  it('adds this person to an emoji someone else already added', () => {
    expect(toggled([{ emoji: '👍', memberIds: [3] }], '👍', 2)).toEqual([{ emoji: '👍', memberIds: [3, 2] }])
  })
  it('takes the emoji away when this person was the only one', () => {
    expect(toggled([{ emoji: '👍', memberIds: [2] }], '👍', 2)).toEqual([])
  })
})

describe('onlyAgent', () => {
  it("is the agent when an agent's reaction is the only one", () => {
    expect(onlyAgent({ emoji: '👀', memberIds: [7] }, byId)).toBe(reviewer)
  })
  it('is nothing once a person added the same emoji', () => {
    expect(onlyAgent({ emoji: '👀', memberIds: [7, 2] }, byId)).toBeNull()
  })
})

describe('SIGNALS', () => {
  it('are ✅ to resolve and 🛑 to stop, in that order', () => {
    expect(SIGNALS.map(s => `${s.emoji} ${s.name}`)).toEqual(['✅ Resolve', '🛑 Stop'])
  })
})
