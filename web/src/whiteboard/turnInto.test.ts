import { describe, expect, it } from 'vitest'
import { madeFromPart, madeFromWords, turnedIntoByPart, turnIntoAgent, turnIntoBody, type TurnedInto } from './turnInto'
import type { PartInfo } from './agents'

const RETRY_FLOW: Record<string, PartInfo> = {
  s1: { kind: 'section', label: 'Happy path' },
  n1: { kind: 'sticky', label: '3 emails for one decline' },
  n2: { kind: 'sticky', label: 'do not honour' },
}
const researcher = { id: 7, handle: 'researcher' }, fixer = { id: 8, handle: 'fixer' }
const aDiagramFrom = (parts: string[], section: string | null, canvasId = 60): TurnedInto => ({ canvasId, kind: 'diagram', title: 'Retry flow', by: 7, behalf: 2, parts, section })

describe('turnIntoAgent', () => {
  it('is the thread agent that last posted in it', () => {
    expect(turnIntoAgent([researcher, fixer], [{ authorId: 8 }, { authorId: 7 }, { authorId: 2 }])).toBe(researcher)
  })
  it('is the first agent to join the thread when no agent has posted', () => {
    expect(turnIntoAgent([fixer, researcher], [{ authorId: 2 }])).toBe(fixer)
  })
  it('is nobody when no agent is in the thread', () => {
    expect(turnIntoAgent([], [{ authorId: 2 }])).toBeNull()
  })
})

describe('turnIntoBody', () => {
  it('is the person\'s mention of the agent, saying what to make of what', () => {
    expect(turnIntoBody('researcher', 'Happy path', 'diagram')).toBe('@researcher turn Happy path into a Diagram')
  })
})

describe('madeFromWords', () => {
  it('names the section it came from', () => {
    expect(madeFromWords({ parts: ['s1'], section: 's1' }, RETRY_FLOW)).toBe('Happy path')
  })
  it('says loose parts as a selection says them', () => {
    expect(madeFromWords({ parts: ['n1', 'n2'], section: null }, RETRY_FLOW)).toBe('2 stickies')
  })
})

describe('madeFromPart', () => {
  it('goes to the section when there is one', () => {
    expect(madeFromPart({ parts: ['b1', 'b3'], section: 's1' })).toBe('s1')
  })
  it('goes to the first part when there is no section', () => {
    expect(madeFromPart({ parts: ['n1', 'n2'], section: null })).toBe('n1')
  })
})

describe('turnedIntoByPart', () => {
  it('puts every canvas made from a section under that section', () => {
    const byPart = turnedIntoByPart([aDiagramFrom(['s1'], 's1', 60), aDiagramFrom(['b1', 'b3'], 's1', 61)])
    expect(byPart.get('s1')?.map(t => t.canvasId)).toEqual([60, 61])
  })
})
