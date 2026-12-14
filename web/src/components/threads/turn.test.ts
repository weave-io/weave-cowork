import { describe, expect, it } from 'vitest'
import { segments, summary, ticker, took, toolLine } from './turn'
import type { Post } from '../../types'

const RESEARCHER = 9, REVIEWER = 10, ROSA = 2
let nextId = 100
const aPost = (over: Partial<Post>): Post => ({ id: nextId++, channelId: 1, authorId: RESEARCHER, body: '', kind: 'text', meta: null, streaming: false, createdAt: 0, ...over } as Post)
const aToolCall = (toolKind: string, title: string, status = 'completed', over: Partial<Post> = {}) =>
  aPost({ kind: 'tool', body: title, meta: { toolKind, title, status }, ...over })
const aReply = (authorId: number, body = 'Done.') => aPost({ authorId, body })

describe('segments', () => {
  it('makes one run of an agent\'s tool calls in a row', () => {
    const replies = [aReply(ROSA), aToolCall('read', 'README.md'), aToolCall('read', 'src/tax.ts'), aReply(RESEARCHER)]

    expect(segments(replies).map(s => s.kind === 'tools' ? s.posts.length : 'post')).toEqual(['post', 2, 'post'])
  })
  it('starts a new run when another agent calls a tool', () => {
    const replies = [aToolCall('read', 'README.md'), aToolCall('read', 'src/cart.ts', 'completed', { authorId: REVIEWER })]

    expect(segments(replies).map(s => s.kind === 'tools' ? s.agentId : 'post')).toEqual([RESEARCHER, REVIEWER])
  })
  it('leaves a sandbox\'s setup command as a post of its own', () => {
    const setup = aPost({ kind: 'tool', body: 'setup: sh scripts/agent-setup.sh', meta: { status: 'completed', output: 'ok' } })

    expect(segments([setup])[0].kind).toBe('post')
  })
  it('leaves what an agent did in an outside tool as a post of its own, in sight', () => {
    const commented = aPost({ kind: 'tool', body: 'Commented on LUM-142 in Linear', meta: { status: 'completed', outside: true, via: 'as CoWork · asked by Rosa' } })

    expect(segments([aToolCall('other', 'create_comment LUM-142'), commented]).map(s => s.kind)).toEqual(['tools', 'post'])
  })
})

describe('summary', () => {
  it('says what a finished run did, in the order it first did each thing', () => {
    const run = [aToolCall('read', 'README.md'), aToolCall('execute', 'bun test'), aToolCall('read', 'src/tax.ts')]

    expect(summary(run)).toBe('Read 2 files · ran 1 command')
  })
  it('counts the calls that failed', () => {
    expect(summary([aToolCall('fetch', 'https://example.com', 'failed')])).toBe('Fetched 1 page · 1 failed')
  })
  it('counts tools it has no word for as tools used', () => {
    expect(summary([aToolCall('other', 'cowork_read_channel'), aToolCall('other', 'cowork_search')])).toBe('Used 2 tools')
  })
})

describe('ticker', () => {
  it('names the newest call still running', () => {
    expect(ticker([aToolCall('read', 'README.md'), aToolCall('read', 'src/refunds.ts', 'running')])).toBe('Reading src/refunds.ts')
  })
  it('does not say the verb twice when the harness titles the call with its own verb (Claude Code)', () => {
    expect(ticker([aToolCall('read', 'Read src/refunds.ts', 'running')])).toBe('Reading src/refunds.ts')
  })
  it('says what the harness\'s own verb says, when it differs from the kind\'s', () => {
    expect(ticker([aToolCall('edit', 'Write src/refunds.test.ts', 'running')])).toBe('Writing src/refunds.test.ts')
  })
  it('leaves a command that starts with a lowercase word as the command it runs', () => {
    expect(ticker([aToolCall('search', 'grep -n "refund" src', 'running')])).toBe('Searching grep -n "refund" src')
  })
  it('says the agent is thinking when nothing is running', () => {
    expect(ticker([aToolCall('read', 'README.md')])).toBe('Thinking')
  })
})

describe('toolLine', () => {
  it('names a call titled by what it acts on with its kind (OpenCode)', () => {
    expect(toolLine(aToolCall('read', 'src/refunds.ts'))).toEqual({ label: 'read', what: 'src/refunds.ts' })
  })
  it('names a call titled with its own verb by that verb, once (Claude Code)', () => {
    expect(toolLine(aToolCall('read', 'Read src/refunds.ts'))).toEqual({ label: 'read', what: 'src/refunds.ts' })
  })
  it('keeps the harness\'s verb when it differs from the kind\'s', () => {
    expect(toolLine(aToolCall('fetch', 'Search "refund policy"'))).toEqual({ label: 'search', what: '"refund policy"' })
  })
  it('shows no label for a call whose title is only its kind', () => {
    expect(toolLine(aToolCall('think', 'think'))).toEqual({ label: null, what: 'think' })
  })
  it('names a call of no known kind as a tool', () => {
    expect(toolLine(aToolCall('other', 'cowork_read_channel'))).toEqual({ label: 'tool', what: 'cowork_read_channel' })
  })
})

describe('took', () => {
  it('counts the seconds from the run\'s first call', () => {
    expect(took([aToolCall('read', 'README.md', 'completed', { createdAt: 10_000 })], 24_000)).toBe('14 s')
  })
  it('counts minutes once a run takes longer than one', () => {
    expect(took([aToolCall('read', 'README.md', 'completed', { createdAt: 0 })], 150_000)).toBe('3 min')
  })
})
