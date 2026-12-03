import { beforeEach, describe, expect, test } from 'vitest'
import { ApiError } from './api'
import { clearOutgoing, discard, editAgain, outgoingIn, retry, send, sending, settle } from './sending'
import type { Post } from './types'

// A message someone sends is kept, as an outgoing message, until the server says it has it: a failed send says so and keeps the text,
// and sending it again carries the same client id, so the server treats it as the same post (decided 3 December 2026).

const aPost = (over: Partial<Post> = {}): Post => ({
  id: 41, channelId: 5, threadId: null, authorId: 1, body: 'Rounding happens per line', kind: 'text', meta: null, streaming: false, createdAt: 0,
  replyCount: 0, hasThread: false, ...over,
})
const theServerStores = async (_path: string, body: any): Promise<Post> => aPost({ body: body.body, clientId: body.clientId, threadId: body.threadId ?? null })
const theServerRefuses = (reason: string) => async (): Promise<Post> => { throw new ApiError(400, reason) }
const theServerFails = async (): Promise<Post> => { throw new ApiError(500, 'Something went wrong (500).') }
const theNetworkDrops = async (): Promise<Post> => { throw new TypeError('Failed to fetch') }
function aRecorder() {
  const sent: any[] = []
  return { sent, poster: async (_path: string, body: any) => { sent.push(body); throw new TypeError('Failed to fetch') } }
}

beforeEach(() => clearOutgoing())

describe('sending a message', () => {
  test('a send the network drops keeps the message, marked as not sent', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    expect(sending.messages.map(m => [m.body, m.state])).toEqual([['Rounding happens per line', 'failed']])
  })

  test('a send that can\'t reach the server says to check the connection', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    expect(sending.messages[0].reason).toBe('Check your connection.')
  })

  test('a send the server fails keeps the message, marked as not sent', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theServerFails })

    expect(sending.messages[0].state).toBe('failed')
  })

  test('a send the server fails says what the server said, not to check the connection', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theServerFails })

    expect(sending.messages[0].reason).toBe('Something went wrong (500).')
  })

  test('a send the server refuses keeps the message with the server\'s reason', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theServerRefuses('That\'s too long (8,000 characters at most).') })

    expect([sending.messages[0].state, sending.messages[0].reason]).toEqual(['refused', 'That\'s too long (8,000 characters at most).'])
  })

  test('a message is outgoing while it is on its way', () => {
    void send(5, null, 'Rounding happens per line', { poster: () => new Promise<Post>(() => {}) })

    expect(sending.messages.map(m => m.state)).toEqual(['sending'])
  })

  test('a message the server has is no longer outgoing', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theServerStores })

    expect(sending.messages).toEqual([])
  })

  test('a message the server has is handed to the conversation', async () => {
    const arrived: Post[] = []

    await send(5, null, 'Rounding happens per line', { poster: theServerStores, arrived: p => arrived.push(p) })

    expect(arrived.map(p => p.body)).toEqual(['Rounding happens per line'])
  })

  test('a message carries a client id', async () => {
    const r = aRecorder()

    await send(5, null, 'Rounding happens per line', { poster: r.poster })

    expect(r.sent[0].clientId).toMatch(/^[0-9a-f]{32}$/)
  })

  test('two messages carry different client ids', async () => {
    const r = aRecorder()

    await send(5, null, 'one', { poster: r.poster }); await send(5, null, 'two', { poster: r.poster })

    expect(r.sent[0].clientId).not.toBe(r.sent[1].clientId)
  })
})

describe('trying again', () => {
  test('sends the same client id again', async () => {
    const r = aRecorder()
    await send(5, null, 'Rounding happens per line', { poster: r.poster })

    await retry(sending.messages[0].clientId, { poster: r.poster })

    expect(r.sent[1].clientId).toBe(r.sent[0].clientId)
  })

  test('that works leaves no outgoing message', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    await retry(sending.messages[0].clientId, { poster: theServerStores })

    expect(sending.messages).toEqual([])
  })
})

describe('the server\'s post', () => {
  test('with a message\'s client id settles it, even one that showed as not sent (the answer was lost)', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    settle(aPost({ clientId: sending.messages[0].clientId }))

    expect(sending.messages).toEqual([])
  })

  test('without a client id leaves outgoing messages alone', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    settle(aPost())

    expect(sending.messages).toHaveLength(1)
  })
})

describe('a message that didn\'t send', () => {
  test('can be deleted', async () => {
    await send(5, null, 'Rounding happens per line', { poster: theNetworkDrops })

    discard(sending.messages[0].clientId)

    expect(sending.messages).toEqual([])
  })

  test('can be put back in its composer to edit', async () => {
    await send(5, 12, 'Rounding happens per line', { poster: theServerRefuses('That\'s too long (8,000 characters at most).') })

    editAgain(sending.messages[0].clientId)

    expect([sending.edit?.channelId, sending.edit?.threadId, sending.edit?.body]).toEqual([5, 12, 'Rounding happens per line'])
  })

  test('put back to edit is no longer outgoing', async () => {
    await send(5, 12, 'Rounding happens per line', { poster: theServerRefuses('That\'s too long (8,000 characters at most).') })

    editAgain(sending.messages[0].clientId)

    expect(sending.messages).toEqual([])
  })
})

describe('outgoing messages in a conversation', () => {
  test('a channel shows its own messages, not its threads\'', async () => {
    await send(5, null, 'in the channel', { poster: theNetworkDrops }); await send(5, 12, 'in a thread', { poster: theNetworkDrops })

    expect(outgoingIn(5, null).map(m => m.body)).toEqual(['in the channel'])
  })

  test('a thread shows its own replies', async () => {
    await send(5, null, 'in the channel', { poster: theNetworkDrops }); await send(5, 12, 'in a thread', { poster: theNetworkDrops })

    expect(outgoingIn(5, 12).map(m => m.body)).toEqual(['in a thread'])
  })
})
