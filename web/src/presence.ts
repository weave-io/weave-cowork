// Presence and follow (writing together, slice 1): who has which of a thread's canvases open and where they are in it, as the app hub tells it
// (canvas-presence), never stored; whom this browser follows; and "bring everyone here" (follow-me). A position is what the canvas host or a
// kind reports: for any kind, where its scroller is (scroll: the top of the window, view: its height, both as fractions of the whole); a kind
// may add more (a caret) and a label ("typing in Who pays what"). Pure of the browser except the hub call it's given, so the rules are testable.
import { reactive } from 'vue'

export interface PresencePosition { scroll?: number; view?: number; label?: string; [more: string]: unknown }
export interface PresenceEntry { memberId: number; tab: string; position: PresencePosition | null; following: number | null; at: number }

export const presence = reactive({
  byThread: {} as Record<number, PresenceEntry[]>,
  /** whom this browser follows, in which thread, and whether they brought everyone here (rather than this person clicking their face) */
  following: null as null | { threadId: number; memberId: number; brought: boolean },
  /** the thread in whose canvases this person brought everyone here */
  bringing: null as number | null,
  /** the highest sequence heard for each thread's presence since this connection started */
  heard: {} as Record<number, number>,
})

/** What the hub says of a thread's presence: everyone in it, numbered (sequence) by how many times presence had changed on the server. */
export interface ThreadPresence { threadId: number; sequence?: number; members: PresenceEntry[] }

/** The hub's canvas-presence (and its answer to Presence): the whole thread's presence each time. Two people moving at once can have the
 *  later presence reach this browser first, so one numbered before what's already here is dropped: it would undo a move that already showed. */
export function presenceArrived(p: ThreadPresence) {
  if (p.sequence != null) {
    if (p.sequence < (presence.heard[p.threadId] ?? -1)) return
    presence.heard[p.threadId] = p.sequence
  }
  presence.byThread[p.threadId] = p.members
}

export const othersIn = (threadId: number, meId: number | null) => (presence.byThread[threadId] ?? []).filter(e => e.memberId !== meId)
/** Who else is on a tab (kind:id). */
export const othersOn = (threadId: number, tab: string | null, meId: number | null) => othersIn(threadId, meId).filter(e => e.tab === tab)
/** Who follows this person in a thread's canvases. */
export const followersOf = (threadId: number, meId: number | null) => othersIn(threadId, meId).filter(e => e.following === meId)
export const entryOf = (threadId: number, memberId: number) => presence.byThread[threadId]?.find(e => e.memberId === memberId) ?? null

/** Faces in the canvas header: whoever is on the tab shown first, then the others (dimmed), each group in the order they arrived. */
export function faces(threadId: number, tab: string | null, meId: number | null): { entry: PresenceEntry; away: boolean }[] {
  const others = othersIn(threadId, meId)
  return [...others.filter(e => e.tab === tab), ...others.filter(e => e.tab !== tab)].map(entry => ({ entry, away: entry.tab !== tab }))
}

/** Where someone's window is against mine on the same canvas: above it, below it, in view, or unknown (a kind that reports no position). Their
 *  window's middle is what counts. */
export function edgeOf(theirs: PresencePosition | null | undefined, mine: PresencePosition | null | undefined): 'above' | 'below' | 'in' | null {
  if (theirs?.scroll == null || mine?.scroll == null) return null
  const middle = theirs.scroll + (theirs.view ?? 0) / 2
  if (middle < mine.scroll) return 'above'
  if (middle > mine.scroll + (mine.view ?? 1)) return 'below'
  return 'in'
}

/** Where to scroll to show someone: their window's top, kept so their window's middle sits in the middle of mine. As a fraction of the whole. */
export function scrollToShow(theirs: PresencePosition, myView: number): number {
  const middle = (theirs.scroll ?? 0) + (theirs.view ?? 0) / 2
  return Math.max(0, Math.min(1 - myView, middle - myView / 2))
}

/** "Rosa", "Rosa and Sam", "Rosa, Sam and Alex". */
export function names(list: string[]): string {
  if (list.length <= 1) return list[0] ?? ''
  return `${list.slice(0, -1).join(', ')} and ${list[list.length - 1]}`
}

// ---- telling the hub where this person is: at most every 150 ms, the latest only, never the same twice in a row ----
type Invoke = (method: string, ...args: unknown[]) => Promise<unknown>
let invoke: Invoke | null = null
let said: string | null = null
let want: { threadId: number; tab: string | null; position: PresencePosition | null; following: number | null } | null = null
let timer: ReturnType<typeof setTimeout> | null = null
export const WHERE_EVERY_MS = 150

/** The hub to report to (store.ts, once it starts). */
export function connectPresence(f: Invoke) { invoke = f }

function flush() {
  timer = null
  if (!want || !invoke) return
  const now = JSON.stringify(want)
  if (now === said) return
  said = now
  const w = want
  invoke('Where', w.threadId, w.tab, w.position, w.following).catch(() => { said = null })
}

/** Where this person is now in a thread's canvases (tab null: they closed the canvas). */
export function reportWhere(threadId: number, tab: string | null, position: PresencePosition | null, following: number | null) {
  want = { threadId, tab, position, following }
  if (!timer) timer = setTimeout(flush, tab == null ? 0 : WHERE_EVERY_MS)
}

/** After a reconnect the server has forgotten this connection, and may have restarted and be counting presence from the start: forget the
 *  sequences heard, say where this person is again, and ask who is there. */
export async function presenceReconnected() {
  said = null
  presence.heard = {}
  if (want) { flush(); if (invoke && want.tab != null) presenceArrived(await invoke('Presence', want.threadId) as ThreadPresence) }
}

/** Who is in a thread's canvases now, for a canvas host that opens. */
export async function loadPresence(threadId: number) {
  if (!invoke) return
  try { presenceArrived(await invoke('Presence', threadId) as ThreadPresence) } catch { /* not live: it comes with the next change */ }
}

// ---- follow ----
export function follow(threadId: number, memberId: number, brought = false) { presence.following = { threadId, memberId, brought } }
export function stopFollowing() { presence.following = null }
export const followingIn = (threadId: number) => presence.following?.threadId === threadId ? presence.following.memberId : null

/** "Bring everyone here", or stop. */
export async function bringEveryone(threadId: number, on: boolean) {
  if (!invoke) return
  presence.bringing = on ? threadId : null
  if (on && followingIn(threadId) != null) stopFollowing()
  await invoke('FollowMe', threadId, on)
}

/** The hub's follow-me: someone in a canvas this person has open asks them to follow (on), or lets them go. Only for a canvas host showing that
 *  thread. Returns what changed, for the host to say. */
export function followMeArrived(p: { threadId: number; memberId: number; on: boolean }, showing: number | null): 'following' | 'released' | null {
  if (p.threadId !== showing) return null
  if (p.on) { follow(p.threadId, p.memberId, true); return 'following' }
  if (presence.following?.threadId === p.threadId && presence.following.memberId === p.memberId && presence.following.brought) { stopFollowing(); return 'released' }
  return null
}

/** A tab's key (kind:id, as artifacts.ts's tabKey makes it) back into its kind and id. */
export function parseTab(key: string): { kind: string; id: number } | null {
  const i = key.lastIndexOf(':')
  const id = Number(key.slice(i + 1))
  return i > 0 && Number.isInteger(id) ? { kind: key.slice(0, i), id } : null
}
