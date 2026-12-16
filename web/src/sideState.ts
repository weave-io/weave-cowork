import { reactive } from 'vue'
import { get } from './api'
import type { FeedState, ThreadState } from './types'

/** One side conversation beside a thread, as GET /threads/{id}/side-conversations says it (side conversations, slice 3): its own thread in the
 * person's direct message with the agent, the post it was started from (none: the whole thread), when it last moved, and what its banner says. */
export interface SideConversation {
  threadId: number; channelId: number; agentId: number; postId: number | null; lastAt: number; agentInChannel: boolean; personal: boolean
  /** slice 4: how many replies of the thread the agent hasn't read; null until it first reads it */
  newReplies: number | null
  /** slice 4: each time the agent read the thread, for the lines in the side conversation */
  reads: SideRead[]
}

/** One time a side conversation's agent read the thread it's about: when, how many posts it hadn't read before, and whether it was its first. */
export interface SideRead { at: number; agentId: number; posts: number; first: boolean }

/** A side conversation picked in Talk privately and not sent yet: its tab is open, and its first message is typed there. */
export interface PendingSide { agentId: number; postId: number | null; projectId: number | null; label: string }

/**
 * The tabs beside a thread (side conversations, slice 3): "Thread", and one per side conversation this person has about it ("researcher · only
 * you"). Only that person has them. The side conversation showing is kept live like the open thread: store.ts applies every live message to
 * `feed` as well. Kept apart from sideConversations.ts so the store can reach it without importing what imports the store.
 */
export const side = reactive({
  /** the thread the tabs are beside; null when none is open */
  threadId: null as number | null,
  list: [] as SideConversation[],
  /** picked in Talk privately, nothing sent yet */
  pending: null as PendingSide | null,
  /** which tab shows: the thread, a side conversation (its thread's id) or the one not sent yet */
  tab: 'thread' as 'thread' | 'new' | number,
  /** the side conversation showing: its direct message and its thread, live */
  feed: null as FeedState | null,
  /** under Direct messages: what the latest side conversation in each direct message is about, by the direct message's id */
  latest: {} as Record<number, { threadId: number; aboutThreadId: number; aboutTitle: string }>,
})

/** The side conversation's own thread, from the server, to show live in its tab. A stale answer (another tab picked meanwhile) is dropped. */
export async function loadSideFeed(threadId: number, channelId: number) {
  const t = await get<any>(`/threads/${threadId}`)
  if (side.tab !== threadId) return
  side.feed = { channelId, posts: [], thread: { rootId: threadId, root: t.root, replies: t.replies, agents: t.agents, startedBy: t.startedBy, summary: t.thread ?? null } as ThreadState }
}

// Draft replies (side conversations, slice 5): kept here, beside the tabs, for the same reason (the store reloads them on draft-reply).
/** One draft reply, as GET /threads/{id}/drafts says it: where it would go (none when they can't see that thread any more), and the agent's
 *  reply in the side conversation its card sits under (none yet: after everything). */
export interface ReplyDraft {
  id: string; agentId: number; threadId: number; sideThreadId: number; text: string; at: number; postId: number | null
  channelId: number | null; channel: string | null; threadTitle: string | null; canReply: boolean
}

/** A draft on its way to a thread's reply box: the reply box of that thread takes it when it's there (it may open after). */
export interface DraftToPlace { draftId: string; agentId: number; channelId: number; threadId: number; text: string }

export const drafts = reactive({
  /** each side conversation's drafts, by its thread */
  bySide: {} as Record<number, ReplyDraft[]>,
  /** what became of each draft put in a reply box in this page: in it, or sent from it */
  placed: {} as Record<string, 'placed' | 'sent'>,
  toPlace: null as DraftToPlace | null,
})

export async function loadDrafts(sideThreadId: number) {
  try { drafts.bySide[sideThreadId] = (await get<ReplyDraft[]>(`/threads/${sideThreadId}/drafts`)).filter(d => d.sideThreadId === sideThreadId) }
  catch { /* signed out, or it isn't theirs */ }
}

