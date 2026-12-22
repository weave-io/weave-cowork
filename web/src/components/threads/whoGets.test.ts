import { describe, expect, it } from 'vitest'
import { canvasAgent, canvasReply, mentionsIn, newTo, personWithAgent, whoGets } from './whoGets'
import type { ThreadAgent } from '../../types'

// Who gets a reply in a thread (agents answer only when mentioned): Rosa and Sam's thread in #checkout-app with fixer, and reviewer in the channel.
const anAgent = (id: number, handle: string, o: Partial<ThreadAgent> = {}): ThreadAgent =>
  ({ id, handle, displayName: handle, online: true, busy: false, queued: 0, harnessCommand: ['opencode', 'acp'], runnerHost: 'studio', ownerId: 1, ...o })
const rosa = 1, sam = 2
const fixer = (o: Partial<ThreadAgent> = {}) => anAgent(20, 'fixer', o), reviewer = (o: Partial<ThreadAgent> = {}) => anAgent(21, 'reviewer', o)
const inTheChannel = [{ id: 20, handle: 'fixer' }, { id: 21, handle: 'reviewer' }]
const aReply = (id: number, authorId: number, kind: 'text' | 'tool' = 'text') => ({ id, authorId, kind })
/** fixer answered in post 101; Sam, Rosa and Sam talked after it */
const theirTalk = [aReply(101, 20), aReply(102, sam), aReply(103, rosa), aReply(104, sam)]

describe('mentionsIn', () => {
  it('finds each mention once, in lower case', () => { expect([...mentionsIn('@Fixer and @reviewer, or @fixer')]).toEqual(['fixer', 'reviewer']) })
  it('leaves an address in an email alone', () => { expect(mentionsIn('write to rosa@fixer.example').size).toBe(0) })
})

describe('whoGets', () => {
  it('gives a reply that mentions nobody to no agent', () => {
    expect(whoGets('1:30 works', [fixer()], inTheChannel, theirTalk).agents).toEqual([])
  })
  it('says how many replies the mentioned agent is told are new', () => {
    expect(whoGets('@fixer can you add that?', [fixer({ knowsUpTo: 100 })], inTheChannel, theirTalk)).toEqual({ agents: ['fixer'], says: 'gets this, and is told 3 replies are new in the thread.' })
  })
  it('says one new reply in the singular', () => {
    expect(whoGets('@fixer ok?', [fixer({ knowsUpTo: 103 })], inTheChannel, theirTalk).says).toBe('gets this, and is told 1 reply is new in the thread.')
  })
  it('says only that it gets it when nothing is new', () => {
    expect(whoGets('@fixer ok?', [fixer({ knowsUpTo: 104 })], inTheChannel, theirTalk).says).toBe('gets this.')
  })
  it('says a working agent gets it when it finishes', () => {
    expect(whoGets('@fixer ok?', [fixer({ busy: true })], inTheChannel, theirTalk).says).toBe('gets this when it finishes.')
  })
  it('says which of two gets it later when only one is working', () => {
    expect(whoGets('@fixer @reviewer ok?', [fixer({ busy: true }), reviewer()], inTheChannel, theirTalk).says).toBe('get this, fixer when it finishes.')
  })
  it('gives it to an agent of the channel that isn\'t in the thread yet, which every reply is new to', () => {
    expect(whoGets('@reviewer please look', [fixer()], inTheChannel, theirTalk)).toEqual({ agents: ['reviewer'], says: 'gets this, and is told 4 replies are new in the thread.' })
  })
  it('says no number for two agents that missed different replies', () => {
    expect(whoGets('@fixer @reviewer ok?', [fixer({ knowsUpTo: 103 }), reviewer()], inTheChannel, theirTalk).says).toBe('get this, and are told how many replies are new in the thread.')
  })
})

describe('newTo', () => {
  it('leaves out the agent\'s own replies and tool rows', () => { expect(newTo(20, 100, [aReply(101, 20), aReply(102, 20, 'tool'), aReply(103, sam)])).toBe(1) })
})

describe('personWithAgent', () => {
  it('is a direct message with one agent', () => { expect(personWithAgent([{ kind: 'person' }, { kind: 'agent' }])).toBe(true) })
  it('is not a group message', () => { expect(personWithAgent([{ kind: 'person' }, { kind: 'person' }, { kind: 'agent' }])).toBe(false) })
})

describe('the box under a canvas', () => {
  it('is for the agent that made it', () => { expect(canvasAgent(21, [fixer(), reviewer()], theirTalk)?.handle).toBe('reviewer') })
  it('is for the thread\'s agent that last posted when a person made it', () => { expect(canvasAgent(rosa, [reviewer(), fixer()], theirTalk)?.handle).toBe('fixer') })
  it('posts the words with the agent\'s mention', () => { expect(canvasReply('Add when each one was refunded', fixer(), inTheChannel)).toBe('@fixer Add when each one was refunded') })
  it('posts words that mention an agent as typed', () => { expect(canvasReply('@reviewer is this right?', fixer(), inTheChannel)).toBe('@reviewer is this right?') })
  it('posts words that mention a person with the agent\'s mention too', () => { expect(canvasReply('use the colours @rosa picked', fixer(), inTheChannel)).toBe('@fixer use the colours @rosa picked') })
  it('posts the words alone in a thread with no agent', () => { expect(canvasReply('looks right', null, inTheChannel)).toBe('looks right') })
})
