import { describe, expect, it } from 'vitest'
import { answersName, instructionParts, runLine, runOutcome, runRows, scheduleLine, sentence, whose, type RunView } from './automations'

const triage = {
  trigger: { kind: 'post' as const, channelId: 3, channel: 'deploys', author: { kind: 'service' as const, id: 20, name: 'checkout-app CI' }, contains: 'failed', notAReply: true, groupBy: null, windowMinutes: 30 },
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

const run = (n: number, state: RunView['state'], extra: Partial<RunView> = {}): RunView => ({
  n, version: 1, state, postId: n, threadId: n, forId: 2, forName: 'Rosa', answers: 'person', startedAt: n, endedAt: n, why: null, key: null, joined: null,
  trigger: { authorId: 20, author: 'checkout-app CI', channelId: 3, channel: 'deploys', excerpt: 'failed', threadTitle: null }, steps: [], ...extra,
})

describe("what came of a run", () => {
  it('says which run a grouped one joined, and why', () => {
    expect(runOutcome(run(42, 'grouped', { joined: 41, key: '7b41e0d' }))).toBe('Grouped into run 41: same commit 7b41e0d')
  })
  it('says a run skipped for a loop was posted in one of its own runs', () => {
    expect(runOutcome(run(38, 'skipped', { why: 'posted in one of its own runs' }))).toBe('Skipped: posted in one of its own runs (no loops)')
  })
  it('says which step failed and why, in words', () => {
    expect(runOutcome(run(39, 'failed', { why: 'owner', steps: [{ k: 1, kind: 'giveWork', state: 'failed', agentId: 7, agent: 'fixer', why: 'owner', at: 1 }] })))
      .toBe('Step 1 failed: fixer takes work only from its owner here')
  })
})

describe('the Runs screen', () => {
  it('folds runs skipped for the hourly limit, one after another, into one row', () => {
    const rows = runRows([run(37, 'skipped', { why: 'the hourly limit' }), run(36, 'skipped', { why: 'the hourly limit' }), run(35, 'finished')])
    expect(rows.map(r => r.kind === 'skipped' ? `skipped ${r.runs.length}` : `run ${r.run.n}`)).toEqual(['skipped 2', 'run 35'])
  })
  it("keeps a run skipped for a loop on its own row", () => {
    const rows = runRows([run(38, 'skipped', { why: 'posted in one of its own runs' }), run(37, 'skipped', { why: 'the hourly limit' })])
    expect(rows.map(r => r.kind)).toEqual(['run', 'run'])
  })
})

describe('a schedule in words', () => {
  it('says the one day it runs on', () => { expect(scheduleLine([5], '16:00')).toBe('every Friday at 16:00') })
  it('says every day and every weekday', () => { expect([scheduleLine([0, 1, 2, 3, 4, 5, 6], '09:00'), scheduleLine([5, 4, 3, 2, 1], '09:00')]).toEqual(['every day at 09:00', 'every weekday at 09:00']) })
})

describe('an automation with an approval in one sentence', () => {
  it('says who approves and where it posts whose answer', () => {
    expect(sentence({
      trigger: { kind: 'schedule', channelId: 3, channel: 'checkout-app', author: { kind: 'anyone', id: null, name: null }, contains: null, notAReply: false, groupBy: null, windowMinutes: 30, days: [5], at: '16:00' },
      steps: [{ kind: 'giveWork', agentId: 7, agent: 'scribe', instruction: 'Write up the week.' }, { kind: 'approval', question: 'Post it?' }, { kind: 'post', channelId: 1, channel: 'general', answerOf: 1 }],
      whoAnswers: { name: 'Rosa' },
    })).toBe("Every Friday at 16:00, then give the work to scribe, Rosa approves and post scribe's answer in #general.")
  })
})

describe("a form's automation in one sentence", () => {
  it('names the form and its channel', () => {
    expect(sentence({
      trigger: { kind: 'form', channelId: 3, channel: 'checkout-app', author: { kind: 'anyone', id: null, name: null }, contains: null, notAReply: false, groupBy: null, windowMinutes: 30,
        form: { title: 'Report a checkout bug', questions: [{ label: 'What happened', long: true, required: true }] } },
      steps: [{ kind: 'giveWork', agentId: 7, agent: 'fixer', instruction: 'Reproduce it.' }],
    })).toBe('When someone fills in the form “Report a checkout bug” in #checkout-app, then give the work to fixer.')
  })
})

describe("CoWork's other triggers in one sentence", () => {
  const on = (kind: 'reaction' | 'resolved' | 'waiting' | 'joined', more: { channelId?: number; channel?: string | null; emoji?: string; waitMinutes?: number } = {}) => sentence({
    trigger: { ...triage.trigger, author: { kind: 'anyone', id: null, name: null }, contains: null, kind, channelId: 0, channel: null, ...more }, steps: triage.steps,
  })
  it('names the emoji of a reaction, anywhere in the project', () => {
    expect(on('reaction', { emoji: '🐛' })).toBe('When someone reacts 🐛 to a post anywhere in the project, then give the work to fixer.')
  })
  it('names the channel a resolved thread is in when it watches one', () => {
    expect(on('resolved', { channelId: 3, channel: 'checkout-app' })).toBe('When a thread is resolved in #checkout-app, then give the work to fixer.')
  })
  it('says how long an ask waits, in the largest whole unit', () => {
    expect([on('waiting', { waitMinutes: 120 }), on('waiting', { waitMinutes: 90 }), on('waiting', { waitMinutes: 1440 })]).toEqual([
      'When an ask waits longer than 2 hours anywhere in the project, then give the work to fixer.',
      'When an ask waits longer than 90 minutes anywhere in the project, then give the work to fixer.',
      'When an ask waits longer than 1 day anywhere in the project, then give the work to fixer.'])
  })
  it('says someone joins the project', () => {
    expect(on('joined', { channelId: 3, channel: 'general' })).toBe('When someone joins the project, then give the work to fixer.')
  })
})

describe('a resolved thread, by one agent, in one sentence', () => {
  it('names the agent that resolves it', () => {
    expect(sentence({
      trigger: { ...triage.trigger, kind: 'resolved', channelId: 3, channel: 'checkout-app', author: { kind: 'anyone', id: null, name: null }, contains: null, resolvedBy: 7, resolvedByHandle: 'fixer' },
      steps: [{ kind: 'post', channelId: 1, channel: 'general', text: 'Fixed.' }],
    })).toBe('When fixer resolves a thread in #checkout-app, then post in #general.')
  })
})
