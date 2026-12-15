// Carets and selections in a document, in members' colours. The Yjs editors (y-prosemirror, y-codemirror.next) draw others' carets from an
// Awareness and put this person's own in it; CoWork carries carets as presence (never stored, sent only to those who see the thread), so here
// the Awareness is only a local mirror: others' carets come in from presence, and this person's goes out to it. Pure of the DOM: testable.
import * as Y from 'yjs'
import { Awareness } from 'y-protocols/awareness'
import type { PresenceEntry } from '@/presence'

export interface Caret { anchor: unknown; head: unknown }
export interface CaretUser { name: string; color: string; colorLight: string; agent: boolean }

/** An Awareness that only this browser fills: no timer removing quiet carets (presence says when someone leaves). */
export function localAwareness(doc: Y.Doc): Awareness {
  const a = new Awareness(doc)
  clearInterval((a as unknown as { _checkInterval: ReturnType<typeof setInterval> })._checkInterval)
  return a
}

/** A member's caret is keyed by minus their id: never a Yjs client id. */
export const caretKey = (memberId: number) => -memberId

/** Puts the carets of those in `entries` (others on this document) into the Awareness, and takes out anyone gone; tells the editors. */
export function mirrorCarets(a: Awareness, entries: PresenceEntry[], user: (memberId: number) => CaretUser | null) {
  const want = new Map<number, Record<string, unknown>>()
  for (const e of entries) {
    const cursor = (e.position as { cursor?: Caret } | null)?.cursor
    const u = user(e.memberId)
    if (cursor?.anchor && cursor.head && u) want.set(caretKey(e.memberId), { user: u, cursor })
  }
  const added: number[] = [], updated: number[] = [], removed: number[] = []
  for (const [k] of a.states) if (k !== a.clientID && !want.has(k)) { a.states.delete(k); a.meta.delete(k); removed.push(k) }
  for (const [k, state] of want) {
    const had = a.states.get(k)
    if (had && JSON.stringify(had) === JSON.stringify(state)) continue
    ;(had ? updated : added).push(k)
    a.states.set(k, state)
    a.meta.set(k, { clock: (a.meta.get(k)?.clock ?? 0) + 1, lastUpdated: Date.now() })
  }
  if (added.length || updated.length || removed.length) a.emit('change', [{ added, updated, removed }, 'presence'])
}

/** This person's caret as presence carries it (JSON), or null when they're not in the editor. */
export function ownCaret(a: Awareness): Caret | null {
  const c = a.getLocalState()?.cursor as { anchor: Y.RelativePosition; head: Y.RelativePosition } | null | undefined
  if (!c?.anchor || !c.head) return null
  return { anchor: Y.relativePositionToJSON(c.anchor), head: Y.relativePositionToJSON(c.head) }
}

/** A light version of a colour, for a selection (#C2410C → #C2410C33). */
export const light = (hex: string) => `${hex}33`
