// Threads you can find (docs/build/brief-8.md): what the channel list, All threads and the full view share. Pure of the browser's APIs
// except localStorage (guarded), so it's testable.
import type { ThreadAgent, ThreadArchived, ThreadStatus, ThreadSummary } from './types'

/** Where the URL says we are in a channel: its feed, a thread's quick look beside it, All threads, or a thread's full view. */
export type ChannelView = 'feed' | 'panel' | 'threads' | 'full'
export function parseChannelPath(path: string): { channel: number | null; thread: number | null; view: ChannelView } {
  const m = /^\/c\/(\d+)(?:\/(t|threads)(?:\/(\d+))?)?\/?$/.exec(path)
  if (!m) return { channel: null, thread: null, view: 'feed' }
  const channel = Number(m[1]), thread = m[3] ? Number(m[3]) : null
  if (m[2] === 't') return thread != null ? { channel, thread, view: 'panel' } : { channel, thread: null, view: 'feed' }
  if (m[2] === 'threads') return { channel, thread, view: thread != null ? 'full' : 'threads' }
  return { channel, thread: null, view: 'feed' }
}
export const threadPath = (channelId: number, rootId: number) => `/c/${channelId}/threads/${rootId}`
export const threadsPath = (channelId: number) => `/c/${channelId}/threads`

/** A thread's status as a dot and words: starting, working, waiting for you, waiting for someone or a pool (by name), done, sandbox lost (its pool was
 * removed), or idle when nothing's going on. */
export type ThreadDotState = 'starting' | 'working' | 'waiting-you' | 'waiting' | 'done' | 'lost' | 'archived' | 'idle'
export function threadState(s: ThreadStatus | null | undefined, meId: number): { dot: ThreadDotState; label: string } {
  if (!s) return { dot: 'idle', label: 'idle' }
  if (s.state === 'waiting') return s.waitingForId === meId ? { dot: 'waiting-you', label: 'waiting for you' } : { dot: 'waiting', label: `waiting for ${s.waitingFor ?? 'someone'}` }
  if (s.state === 'lost') return { dot: 'lost', label: 'sandbox lost' }
  return { dot: s.state, label: s.state }
}

/** Threads in "All threads", by the filter's own words; Archived shows only the channel's archived threads (thread archive). */
export const filters = [
  { id: 'all', label: 'All' }, { id: 'open', label: 'Open' }, { id: 'waiting', label: 'Waiting for me' }, { id: 'done', label: 'Done' }, { id: 'archived', label: 'Archived' },
] as const
export type ThreadFilter = typeof filters[number]['id']

/** A summary the list already shows, changed by a live update (title, status, agents, last activity), keeping the person's own unread count. */
export function patchSummary(list: ThreadSummary[], next: ThreadSummary): boolean {
  const i = list.findIndex(t => t.rootId === next.rootId)
  if (i === -1) return false
  list[i] = { ...next, unread: list[i].unread }
  return true
}

// A channel's threads fold away with its chevron, remembered per channel in this browser.
const FOLD_KEY = 'cowork:folded-threads'
function storage(): Storage | null { try { return typeof localStorage === 'undefined' ? null : localStorage } catch { return null } }
export function loadFolded(): number[] {
  try { const v = JSON.parse(storage()?.getItem(FOLD_KEY) ?? '[]'); return Array.isArray(v) ? v.filter(x => typeof x === 'number') : [] } catch { return [] }
}
export function saveFolded(ids: number[]) { try { storage()?.setItem(FOLD_KEY, JSON.stringify([...new Set(ids)])) } catch { /* private mode: not remembered */ } }
export function toggleFolded(ids: number[], channelId: number): number[] {
  const next = ids.includes(channelId) ? ids.filter(x => x !== channelId) : [...ids, channelId]
  saveFolded(next)
  return next
}

/**
 * What a thread says while a team agent's sandbox waits for a pool that's offline, or can't come back (brief 1.1, mockups/cowork/pool-offline.html):
 * a mark under each reply still waiting for the agent ("Waits for pool-01", "Waits for a new sandbox"), and a line above the composer.
 */
export function poolWaits(agents: ThreadAgent[]): { marks: Map<number, string>; hint: string | null } {
  const marks = new Map<number, string>()
  let hint: string | null = null
  for (const a of agents) {
    if (a.placement !== 'pool' || !a.sandbox) continue
    const s = a.sandbox
    const waitsForPool = s.state === 'waiting' && s.poolOfflineSince != null
    const mark = waitsForPool ? `Waits for ${s.pool}` : s.state === 'lost' ? 'Waits for a new sandbox' : null
    if (!mark) continue
    for (const id of a.queuedPosts ?? []) marks.set(id, mark)
    hint ??= waitsForPool ? `${s.pool} is offline. What you send waits and goes to ${a.handle}, in order, when it’s back.`
      : `${a.handle}’s sandbox can’t come back. What you send waits until someone starts afresh.`
  }
  return { marks, hint }
}

// ---- A thread's end (thread archive, mockups/cowork/thread-lifecycle.html, proposal B) ----

/** "Dec 23": the day a done thread is archived unless someone replies, or the day it was archived. */
export const shortDay = (at: number) => new Date(at).toLocaleDateString('en-US', { month: 'short', day: 'numeric' })

/** The line above a done thread's composer: "Done. Archived on Dec 23 unless someone replies." Null for a thread that isn't done, or is archived. */
export function doneBanner(s: ThreadSummary | null | undefined): string | null {
  if (!s || s.archived || s.status?.state !== 'done' || s.archivesAt == null) return null
  return `Archived on ${shortDay(s.archivesAt)} unless someone replies.`
}

/** How long, in words: "7 days", "1 hour", "20 seconds" (whole days, hours or minutes when it is one, else seconds). */
export function span(seconds: number): string {
  const n = Math.round(seconds), unit = (k: number, word: string) => `${n / k} ${word}${n === k ? '' : 's'}`
  if (n >= 86400 && n % 86400 === 0) return unit(86400, 'day')
  if (n >= 3600 && n % 3600 === 0) return unit(3600, 'hour')
  if (n >= 60 && n % 60 === 0) return unit(60, 'minute')
  return `${n} second${n === 1 ? '' : 's'}`
}

/** Who archived the thread, for the line at its end: "Rosa archived this thread."; CoWork's timers say which rule did it, with its time then:
 * "Archived 7 days after it was done.", "Archived after 30 days without a post." */
export function archivedLine(a: ThreadArchived, nameOf: (id: number) => string): string {
  if (a.why === 'done') return `Archived ${span(a.after ?? 7 * 86400)} after it was done.`
  if (a.why === 'quiet') return `Archived after ${span(a.after ?? 30 * 86400)} without a post.`
  return `${a.by != null ? nameOf(a.by) : 'CoWork'} archived this thread.`
}

/** What archiving takes away, one line per agent, for the dialog: an agent leaves; a team agent's workspace on its pool is deleted, the branch
 * kept when it has changes. */
export function whatArchivingFrees(agents: ThreadAgent[]): string[] {
  return agents.map(a => a.placement === 'pool'
    ? `@${a.handle} leaves the thread. Its workspace${a.sandbox?.pool ? ` on ${a.sandbox.pool}` : ''} is deleted; its branch is kept if it has changes.`
    : `@${a.handle} leaves the thread.`)
}
