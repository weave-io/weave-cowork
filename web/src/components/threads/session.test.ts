import { describe, expect, it } from 'vitest'
import { replyPlaceholder, shortCommand, tokensShort, turnUsageLine, usage, where, whereWarns } from './session'
import type { ThreadAgent } from '../../types'

const anAgent = (over: Partial<ThreadAgent> = {}): ThreadAgent => ({
  id: 9, handle: 'researcher', displayName: 'researcher', online: true, busy: false, queued: 0,
  harnessCommand: ['/home/alex/.bin/opencode', 'acp'], runnerHost: null, ownerId: 1, ...over,
})
const aTeamAgentOn = (pool: string, sandbox: Partial<NonNullable<ThreadAgent['sandbox']>> = {}) =>
  anAgent({ placement: 'pool', sandbox: { state: 'running', pool, starts: 1, ...sandbox } })
const aPersonalAgentOn = (host: string, sandboxed: boolean) =>
  anAgent({ placement: 'runner', workspace: { place: 'worktree', branch: 'cowork/refunds-1', host, sandboxed } })
const withUsage = (tokens: number, cost: number | null) => anAgent({ usage: { calls: 1, tokens, cost } })

describe('shortCommand', () => {
  it('names the harness by its executable and arguments, without its folder', () => {
    expect(shortCommand(['/home/alex/.bin/opencode', 'acp'])).toBe('opencode acp')
  })
})

describe('where', () => {
  it('says a team agent works in a sandbox on its pool', () => {
    expect(where(aTeamAgentOn('pool-01'))).toBe('sandbox on pool-01')
  })
  it('says when the sandbox\'s pool is offline', () => {
    expect(where(aTeamAgentOn('pool-01', { poolOfflineSince: 1 }))).toBe('sandbox on pool-01 (offline)')
  })
  it('says where a lost sandbox was', () => {
    expect(where(aTeamAgentOn('pool-01', { state: 'lost' }))).toBe('sandbox was on pool-01')
  })
  it('says a personal agent\'s workspace is unsandboxed on its machine', () => {
    expect(where(aPersonalAgentOn('build-01', false))).toBe('unsandboxed on build-01')
  })
  it('says nothing for a team agent with no sandbox yet', () => {
    expect(where(anAgent({ placement: 'pool', sandbox: null }))).toBe('')
  })
})

describe('whereWarns', () => {
  it('warns about an unsandboxed workspace', () => {
    expect(whereWarns(aPersonalAgentOn('build-01', false))).toBe(true)
  })
  it('stays quiet for a sandbox on an online pool', () => {
    expect(whereWarns(aTeamAgentOn('pool-01'))).toBe(false)
  })
})

describe('usage', () => {
  it('adds up what every agent in the thread used', () => {
    expect(usage([withUsage(8000, null), withUsage(768, null)])).toBe('8,768 tokens')
  })
  it('adds the cost when the gateway knows it', () => {
    expect(usage([withUsage(8768, 0.04)])).toBe('8,768 tokens · $0.04')
  })
  it('says nothing when nothing was used', () => {
    expect(usage([anAgent()])).toBe('')
  })
})

describe('replyPlaceholder', () => {
  it('invites a reply while no agent is working', () => {
    expect(replyPlaceholder([anAgent()])).toBe('Reply in thread…')
  })
  it('says the reply waits for the working agent\'s turn to end', () => {
    expect(replyPlaceholder([anAgent({ busy: true })])).toBe('Queue a reply for when researcher finishes…')
  })
  it('says the reply waits for every working agent', () => {
    expect(replyPlaceholder([anAgent({ busy: true }), anAgent({ id: 10, handle: 'reviewer', busy: true })])).toBe('Queue a reply for when they finish…')
  })
})

describe('turnUsageLine', () => {
  it('says the harness, the model and the turn\'s tokens in thousands', () => {
    expect(turnUsageLine({ harness: 'Claude Code', model: 'claude-sonnet-5-5', tokens: 41_234 })).toBe('Claude Code · claude-sonnet-5-5 · 41k tokens')
  })
  it('leaves the harness out for an agent on its own image', () => {
    expect(turnUsageLine({ harness: null, model: 'gpt-5-mini', tokens: 820 })).toBe('gpt-5-mini · 820 tokens')
  })
})

describe('tokensShort', () => {
  it('keeps one decimal under ten thousand', () => { expect(tokensShort(1_520)).toBe('1.5k tokens') })
})
