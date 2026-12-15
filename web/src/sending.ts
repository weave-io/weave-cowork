import { reactive } from 'vue'
import { post, ApiError } from './api'
import type { Post } from './types'

/**
 * Messages on their way. A message someone sends is kept here until the server says it has it: the composer is free for the next one, and
 * the message shows at the end of its conversation, dimmed, then "Sending…" after a second. A send that fails stays, saying so, with
 * "Try again" (a refusal with the server's reason and "Edit" instead). Each message has a client id, sent with every try, so the server
 * treats a repeated send as the same post: one post, one prompt to an agent, however often it is sent (decided 3 December 2026).
 * Kept in memory only: leaving the page with one asks first; keeping them across reloads comes with the send queue.
 */
export interface Outgoing {
  clientId: string
  channelId: number
  threadId: number | null
  body: string
  /** files sent with it (slice 10), uploaded already: their ids */
  fileIds?: string[]
  state: 'sending' | 'failed' | 'refused'
  /** why it didn't send: "Check your connection." or the server's words */
  reason: string | null
  /** still sending after a second: it says so */
  slow: boolean
  createdAt: number
}

export const sending = reactive({
  messages: [] as Outgoing[],
  /** a message that didn't send, put back into its conversation's composer to edit; `n` tells two edits of the same text apart */
  edit: null as null | { channelId: number; threadId: number | null; body: string; n: number },
})

export interface SendOptions {
  /** what sends it: the API, or a stand-in in tests */
  poster?: (path: string, body: unknown) => Promise<Post>
  /** where the server's post goes once it has it: the conversation (store.ts sets the default) */
  arrived?: (p: Post) => void
}
let arrivedDefault: (p: Post) => void = () => {}
export const whenSent = (f: (p: Post) => void) => { arrivedDefault = f }

/** 32 hex characters. crypto.getRandomValues works on a plain-http address too, where randomUUID doesn't. */
export function newClientId(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('')
}

const find = (clientId: string) => sending.messages.find(m => m.clientId === clientId)

/** Sends a message to a channel (threadId null) or a thread. Resolves with the server's post, or null when it didn't send (it stays outgoing). */
export function send(channelId: number, threadId: number | null, body: string, opts: SendOptions & { fileIds?: string[] } = {}): Promise<Post | null> {
  sending.messages.push({ clientId: newClientId(), channelId, threadId, body, fileIds: opts.fileIds?.length ? opts.fileIds : undefined, state: 'sending', reason: null, slow: false, createdAt: Date.now() })
  return deliver(sending.messages[sending.messages.length - 1], opts)
}

/** Sends a message that didn't send again, with the same client id. */
export function retry(clientId: string, opts: SendOptions = {}): Promise<Post | null> {
  const m = find(clientId)
  return m ? deliver(m, opts) : Promise.resolve(null)
}

async function deliver(m: Outgoing, opts: SendOptions): Promise<Post | null> {
  m.state = 'sending'; m.reason = null; m.slow = false
  const timer = setTimeout(() => { if (m.state === 'sending') m.slow = true }, 1000)
  try {
    const p = await (opts.poster ?? post)(`/channels/${m.channelId}/posts`, { body: m.body, threadId: m.threadId, clientId: m.clientId, ...(m.fileIds ? { fileIds: m.fileIds } : {}) })
    settle(p);
    (opts.arrived ?? arrivedDefault)(p)
    return p
  } catch (e) {
    // a reason the server gives that trying again won't change (too long, not in the channel any more): say it, offer Edit
    const refused = e instanceof ApiError && e.status >= 400 && e.status < 500 && e.status !== 401 && e.status !== 408 && e.status !== 429
    const still = find(m.clientId)      // the server's post may have arrived live while the answer was lost
    if (still) {
      still.state = refused ? 'refused' : 'failed'
      // the server's own words when it answered (a 500, a 503), "Check your connection." when nothing came back
      still.reason = !(e instanceof ApiError) ? 'Check your connection.' : e.status === 401 ? "You've been signed out." : e.message
    }
    return null
  } finally { clearTimeout(timer) }
}

/** The server's post with an outgoing message's client id: the message is sent (even one that showed as not sent: its answer was lost). */
export function settle(p: Pick<Post, 'clientId'> | null | undefined) {
  if (!p?.clientId) return
  const i = sending.messages.findIndex(m => m.clientId === p.clientId)
  if (i !== -1) sending.messages.splice(i, 1)
}

export function discard(clientId: string) {
  const i = sending.messages.findIndex(m => m.clientId === clientId)
  if (i !== -1) sending.messages.splice(i, 1)
}

/** A refused message goes back into its conversation's composer, to change and send as a new message. */
export function editAgain(clientId: string) {
  const m = find(clientId)
  if (!m) return
  discard(clientId)
  sending.edit = { channelId: m.channelId, threadId: m.threadId, body: m.body, n: (sending.edit?.n ?? 0) + 1 }
}

/** A conversation's outgoing messages: a channel's own (threadId null) or a thread's replies. */
export const outgoingIn = (channelId: number | null, threadId: number | null) =>
  sending.messages.filter(m => m.channelId === channelId && m.threadId === threadId)

/** Signing out forgets them. */
export function clearOutgoing() { sending.messages.splice(0); sending.edit = null }

/** Leaving or reloading the page with a message that hasn't been sent asks first. */
export function guardUnload(w: Pick<Window, 'addEventListener'> = window) {
  w.addEventListener('beforeunload', (e: BeforeUnloadEvent) => {
    if (!sending.messages.length) return
    e.preventDefault(); e.returnValue = ''
  })
}
