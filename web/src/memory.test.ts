import { describe, expect, it } from 'vitest'
import { budgetPercent, byLayer, cardLine, channelCardNote, countLine, goneForGood, lastUsedLine, layerTitle, forgetsWhat, layerAbout, lifeBars, lifeLine, memoryTabs, runnerToUpdateLine, movedLine, moveLabel, offTheRecordLine, tokensLine, yourCardLine, type LayerSummary } from './memory'

describe('memory', () => {
  it("says a project's agents' memories wait for a lead when its leads chose suggestions", () => {
    expect(layerAbout('project', 'Payments API', 'suggest')).toContain("Agents' memories wait for a lead to keep them.")
  })

  it('asks before turning memory off, since it forgets everything', () => {
    expect(forgetsWhat({ mode: 'on', layersOff: [] }, { mode: 'off', layersOff: [] }, 'Lumen Labs')).toContain('Every memory in every layer is forgotten')
  })

  it("says turning People off deletes people's texts", () => {
    expect(forgetsWhat({ mode: 'on', layersOff: [] }, { mode: 'on', layersOff: ['person'] }, 'Lumen Labs')).toBe("People: every memory there is forgotten, and its text deleted. It can't be undone.")
  })

  it('asks nothing when no layer is turned off', () => {
    expect(forgetsWhat({ mode: 'on', layersOff: ['person'] }, { mode: 'paused', layersOff: ['person'] }, 'Lumen Labs')).toBeNull()
  })

  it("says where a runner from before memory runs", () => {
    expect(runnerToUpdateLine({ agentId: 9, handle: 'fixer', where: 'rosas-laptop', sandbox: false, shortCommit: null }))
      .toBe("fixer's runner on rosas-laptop is from before memory, so its harness sessions start without what agents remember. Update cowork-runner there.")
  })

  it("names Lumen Labs' memory with a plain apostrophe", () => {
    expect(layerTitle('server', 'Lumen Labs')).toBe("Lumen Labs' memory")
  })

  it("puts Lumen Labs' tab last, after the agents", () => {
    const l = (layer: LayerSummary['layer'], ownerId: number, name: string): LayerSummary => ({ layer, ownerId, name, count: 1, cap: 20, tokens: 10, canAdd: false, canChange: false })
    expect(memoryTabs([l('person', 7, 'Yours'), l('project', 3, 'Checkout app'), l('agent', 9, 'fixer'), l('server', 0, 'Lumen Labs')]).map(t => t.key))
      .toEqual(['yours', 'project-3', 'agents', 'server'])
  })

  it("offers Lumen Labs to someone who isn't an admin as a suggestion an admin agrees to", () => {
    expect(moveLabel({ layer: 'server', name: 'Lumen Labs', suggest: true })).toBe('Lumen Labs · an admin agrees')
  })

  it('says a memory suggested for Lumen Labs waits for an admin', () => {
    expect(movedLine({ layer: 'server', name: 'Lumen Labs', suggest: true })).toBe("Suggested for Lumen Labs' memory: it waits for an admin to keep it.")
  })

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

  it("gives each private channel or group message you're in a tab after the projects", () => {
    const layers: LayerSummary[] = [
      { layer: 'project', ownerId: 3, name: 'Checkout app', count: 5, cap: 40, tokens: 300, canAdd: false, canChange: true },
      { layer: 'channel', ownerId: 9, name: '#payments-incident', count: 1, cap: 15, tokens: 30, canAdd: false, canChange: true },
      { layer: 'channel', ownerId: 12, name: 'Rosa, Sam', group: true, count: 2, cap: 15, tokens: 50, canAdd: false, canChange: true },
    ]
    expect(memoryTabs(layers).map(t => t.key)).toEqual(['project-3', 'channel-9', 'channel-12'])
  })

  it("names a private channel's memory by the channel", () => {
    expect(layerTitle('channel', '#payments-incident')).toBe("#payments-incident's memory")
  })

  it("names a group message's memory without listing its people", () => {
    expect(layerTitle('channel', 'Rosa, Sam')).toBe('Group message’s memory')
  })

  it("says a lesson from a group message was remembered for this group message", () => {
    expect(cardLine('fixer', { kind: 'learned', ownerName: 'Rosa, Sam', layer: 'channel' }, null)).toBe('fixer remembered for this group message')
  })

  it("says a private channel's lesson is kept for that channel only", () => {
    expect(channelCardNote('#payments-incident')).toContain('Kept for #payments-incident only')
  })

  it("treats a channel's forgotten memory as gone for good, like yours", () => {
    expect([goneForGood('channel'), goneForGood('person'), goneForGood('project')]).toEqual([true, true, false])
  })

  it('says who took a thread off the record', () => {
    expect(offTheRecordLine('Sam', false)).toBe('Sam turned memory off for this thread: agents start with what they know, and nothing new is saved from here.')
  })
})
