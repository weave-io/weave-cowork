import { describe, expect, it } from 'vitest'
import { answersName, instructionParts, runLine, sentence, whose } from './automations'

const triage = {
  trigger: { kind: 'post' as const, channelId: 3, channel: 'deploys', author: { kind: 'service' as const, id: 20, name: 'checkout-app CI' }, contains: 'failed', notAReply: true },
  steps: [{ kind: 'giveWork' as const, agentId: 7, agent: 'fixer', instruction: 'A deploy failed: {post.link}.' }],
}

describe('an automation in one sentence', () => {
  it('says who posts where, the words it watches for and whom it gives the work to', () => {
    expect(sentence(triage)).toBe('When checkout-app CI posts in #deploys and it says “failed”, then give the work to fixer.')
  })
  it('says anyone, and replies too, when it watches every post', () => {
    expect(sentence({ ...triage, trigger: { ...triage.trigger, author: { kind: 'anyone', id: null, name: null }, contains: null, notAReply: false } }))
      .toBe('When someone posts or replies in #deploys, then give the work to fixer.')
  })
  it('names every agent its steps give work to', () => {
    expect(sentence({ ...triage, steps: [...triage.steps, { kind: 'giveWork', agentId: 8, agent: 'researcher', instruction: 'x' }] }))
      .toBe('When checkout-app CI posts in #deploys and it says “failed”, then give the work to fixer and researcher.')
  })
})

describe('who answers for a run', () => {
  it('is the named person', () => {
    expect(answersName({ forName: 'Rosa', answers: 'person' })).toBe('Rosa')
  })
  it('is the leads, naming the one asks go to first, when it names the leads', () => {
    expect(answersName({ forName: 'Rosa', answers: 'leads' })).toBe('the leads (Rosa)')
  })
  it("is a person's automation, with an apostrophe after a name ending in s", () => {
    expect([whose('Rosa'), whose('Les')]).toEqual(['Rosa’s automation', 'Les’ automation'])
  })
})

describe("a thread's run line", () => {
  it('says whose automation, its run and where the agent’s asks go', () => {
    expect(runLine({ name: 'Triage failed deploys', n: 41, forName: 'Rosa', answers: 'person' }, 'fixer')).toBe('Rosa’s automation · run 41 · fixer’s asks go to Rosa')
  })
})

describe("an instruction's variables", () => {
  it('are marked apart from the words around them', () => {
    expect(instructionParts('A deploy failed: {post.link}. Ask first.')).toEqual([['A deploy failed: ', false], ['post.link', true], ['. Ask first.', false]])
  })
})
