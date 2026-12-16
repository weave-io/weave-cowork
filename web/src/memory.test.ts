import { describe, expect, it } from 'vitest'
import { budgetPercent, byLayer, cardLine, countLine, lastUsedLine, layerTitle, lifeBars, lifeLine, memoryTabs, tokensLine, yourCardLine, type LayerSummary } from './memory'

describe('memory', () => {
  it('names a project layer and an agent layer', () => {
    expect([layerTitle('project', 'Checkout app'), layerTitle('agent', 'fixer')]).toEqual(["Checkout app's memory", "fixer's own memory"])
  })

  it('says a told memory lasts until someone forgets it', () => {
    expect(lifeLine({ kind: 'told', lifetime: null, daysLeft: null, relearned: 0 })).toBe('kept until someone forgets it')
  })

  it('says how many days of use a learned memory has left', () => {
    expect(lifeLine({ kind: 'learned', lifetime: 7, daysLeft: 4, relearned: 0 })).toBe('4 of 7 days of use left')
  })

  it('says a lesson learned again is kept longer', () => {
    expect(lifeLine({ kind: 'learned', lifetime: 14, daysLeft: 11, relearned: 1 })).toBe('11 of 14 days of use left · learned again, kept longer')
  })

  it("calls a learned memory's last day its last day of use", () => {
    expect(lifeLine({ kind: 'learned', lifetime: 7, daysLeft: 0, relearned: 0 })).toBe('last day of use')
  })

  it('fills the days-of-use bar in fifths, at least one while any day is left', () => {
    expect([lifeBars({ kind: 'learned', lifetime: 7, daysLeft: 7 }), lifeBars({ kind: 'learned', lifetime: 56, daysLeft: 1 }), lifeBars({ kind: 'told', lifetime: null, daysLeft: null })])
      .toEqual([5, 1, null])
  })

  it('counts a layer against its cap with its tokens', () => {
    expect(countLine({ count: 3, cap: 40, tokens: 1210 })).toBe('3 of 40 · about 1,210 tokens')
  })

  it('says what a harness session started with against the budget', () => {
    expect([tokensLine(1, 70, 2000), tokensLine(4, 310, 2000)]).toEqual(['1 memory · about 70 of 2,000 tokens', '4 memories · about 310 of 2,000 tokens'])
  })

  it('fills the budget meter no further than full', () => {
    expect([budgetPercent(500, 2000), budgetPercent(2500, 2000)]).toEqual([25, 100])
  })

  it('groups what an agent started with by layer, in the order loaded', () => {
    const groups = byLayer([{ layerName: "Checkout app's memory", id: 1 }, { layerName: "fixer's own memory", id: 2 }, { layerName: "Checkout app's memory", id: 3 }])
    expect(groups.map(g => [g.name, g.memories.map(m => m.id)])).toEqual([["Checkout app's memory", [1, 3]], ["fixer's own memory", [2]]])
  })

  it("says on a card whose words a told memory was", () => {
    expect([cardLine('fixer', { kind: 'learned', ownerName: 'Checkout app' }, null), cardLine('fixer', { kind: 'told', ownerName: 'Checkout app' }, 'Sam')])
      .toEqual(['fixer remembered for Checkout app', 'fixer remembered what Sam said for Checkout app'])
  })

  it('makes a tab per project, then one for agents', () => {
    const layers: LayerSummary[] = [
      { layer: 'project', ownerId: 3, name: 'Checkout app', count: 5, cap: 40, tokens: 400, canAdd: true, canChange: true },
      { layer: 'agent', ownerId: 7, name: 'fixer', count: 2, cap: 15, tokens: 80, canAdd: false, canChange: false },
      { layer: 'agent', ownerId: 8, name: 'reviewer', count: 1, cap: 15, tokens: 40, canAdd: false, canChange: false },
    ]
    expect(memoryTabs(layers)).toEqual([{ key: 'project-3', label: 'Checkout app', count: 5 }, { key: 'agents', label: 'Agents', count: 3 }])
  })

  it('puts your own memory first, as Yours', () => {
    const layers: LayerSummary[] = [
      { layer: 'person', ownerId: 7, name: 'Yours', count: 2, cap: 30, tokens: 40, canAdd: true, canChange: true },
      { layer: 'project', ownerId: 3, name: 'Checkout app', count: 5, cap: 40, tokens: 300, canAdd: false, canChange: true },
    ]
    expect(memoryTabs(layers).map(t => t.key)).toEqual(['yours', 'project-3'])
  })

  it('says a told memory of yours lasts until you forget it', () => {
    expect(lifeLine({ kind: 'told', lifetime: null, daysLeft: null, relearned: 0, layer: 'person' })).toBe('kept until you forget it')
  })

  it("says where one of yours was last used, and whether you were alone there", () => {
    expect(lastUsedLine({ threadId: 4, channelId: 2, threadTitle: 'Review the refunds PR', at: 0, alone: false })).toBe('Last used in “Review the refunds PR” (a shared thread you started)')
  })

  it('says a lesson waiting for you would like to be remembered', () => {
    expect(yourCardLine('fixer', { kind: 'learned', state: 'suggested' })).toBe('fixer would like to remember this, for you')
  })

  it('says what you told an agent was remembered for you', () => {
    expect(yourCardLine('reviewer', { kind: 'told', state: 'kept' })).toBe('reviewer remembered what you said, for you')
  })
})
