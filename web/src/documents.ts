// Shared state (writing together, slice 1): a canvas kind whose state is shared is a Yjs document, the same in every browser that shows it. This
// browser's changes go to the app hub at once (Edit), which relays them to everyone else who sees the thread (canvas-update) and records them
// (DocumentEdited, a batch per author every couple of seconds); the server's merged state comes with OpenDocument. After a reconnect the whole
// state goes again: merging is idempotent, so nothing typed while away is lost. One Y.Doc per canvas, kept while an editor shows it.
import { reactive } from 'vue'
import * as Y from 'yjs'

/** Changes that came from the server: not sent back. */
export const REMOTE = Symbol('remote')

export const toBase64 = (b: Uint8Array) => { let s = ''; for (let i = 0; i < b.length; i += 0x8000) s += String.fromCharCode(...b.subarray(i, i + 0x8000)); return btoa(s) }
export const fromBase64 = (s: string) => Uint8Array.from(atob(s), c => c.charCodeAt(0))

type Invoke = (method: string, ...args: unknown[]) => Promise<unknown>

/** What OpenDocument answers: the merged state, and which member each Yjs client that wrote in it was ("Show who wrote what": the server learns
 *  a client's member from the first edit that carried its writing). */
export interface OpenAnswer { state: string; version: number; authors?: Record<string, number> }

/** How long a change may wait for the server before the document says "Saving…" (ms). */
export const SAYS_SAVING_AFTER = 1000

/** One canvas's shared state in this browser. */
export class SharedDocument {
  readonly doc = new Y.Doc()
  /** the server has the state and this browser's changes go out as they're made */
  ready = false
  /** changes made before the server answered, or while it was away: sent together once it's back */
  private waiting: Uint8Array[] = []
  private listeners = new Set<() => void>()
  error: string | null = null
  /** which member each Yjs client was: who wrote what */
  readonly authors = new Map<number, number>()

  constructor(readonly canvasId: number, private invoke: Invoke) {
    this.doc.on('update', (update: Uint8Array, origin: unknown) => {
      if (origin === REMOTE) return
      if (!this.ready) { this.waiting.push(update); return }
      this.send(update)
    })
  }

  /** "Saving…" under the document: a change of this browser's has waited longer than {@link SAYS_SAVING_AFTER} for the server to take it.
   *  The server takes every key at once (it relays it to everyone and records it with the author's next batch), so a person typing sees
   *  "Saved" throughout, and "Saving…" only when the server is slow or away; someone else's typing never touches it. A change that never
   *  reached the server (the hub was reconnecting, or the connection went while it was on its way) stays untaken until a reconnect has sent
   *  the whole state, so the document says "Saving…" while the server is away and "Saved" once it has everything again. */
  saving = false
  /** when each change the server hasn't taken yet was sent, oldest first */
  private unanswered = new Map<number, number>()
  private sent = 0
  private overdue: ReturnType<typeof setTimeout> | null = null

  /** Sends a change; `everything` is the whole state, which covers every change sent before it. */
  private send(update: Uint8Array, everything = false) {
    const n = this.sent++
    this.unanswered.set(n, Date.now())
    this.checkOverdue()
    this.invoke('Edit', this.canvasId, toBase64(update))
      .then(() => {
        this.error = null
        for (const k of this.unanswered.keys()) if (k === n || everything && k < n) this.unanswered.delete(k)
      })
      .catch((e: unknown) => {
        const message = e instanceof Error ? e.message : ''
        // never reached the server (SignalR's own errors: not live, or the connection went): the reconnect sends it with the whole state
        if (!/on the server/.test(message)) return
        this.unanswered.delete(n)
        // the server answered and didn't take it: say why, in the server's words (written for people), whatever the reason
        this.error = /HubException: /.test(message) ? message.replace(/^.*?HubException: /, '') : 'The server couldn\'t save that change.'
      })
      .finally(() => { this.checkOverdue(); this.changed() })
  }

  /** Whether the oldest change still unanswered has waited too long; if not yet, looks again when it would have. */
  private checkOverdue() {
    if (this.overdue) { clearTimeout(this.overdue); this.overdue = null }
    const oldest: number | undefined = this.unanswered.values().next().value
    const waited = oldest === undefined ? 0 : Date.now() - oldest
    const saving = oldest !== undefined && waited >= SAYS_SAVING_AFTER
    if (saving !== this.saving) { this.saving = saving; this.changed() }
    if (oldest !== undefined && !saving) this.overdue = setTimeout(() => this.checkOverdue(), SAYS_SAVING_AFTER - waited)
  }

  /** Asks the server for the state and merges it in; anything made meanwhile goes out after. */
  async open() {
    const r = await this.invoke('OpenDocument', this.canvasId) as OpenAnswer
    for (const [client, member] of Object.entries(r.authors ?? {})) this.authors.set(Number(client), member)
    Y.applyUpdate(this.doc, fromBase64(r.state), REMOTE)
    this.ready = true
    if (this.waiting.length) { this.send(Y.mergeUpdates(this.waiting)); this.waiting = [] }
    this.changed()
  }

  /** The hub's canvas-update for this canvas: someone else's change, and who they are. */
  remote(update: string, by?: number | null, clients?: number[] | null) {
    const fresh = by != null ? (clients ?? []).filter(c => !this.authors.has(c)) : []
    for (const c of fresh) this.authors.set(c, by!)
    if (fresh.length) this.changed()
    Y.applyUpdate(this.doc, fromBase64(update), REMOTE)
  }

  /** After a reconnect: the server's state again, and the whole of this browser's (the server merges what it already had). */
  async reconnected() {
    this.ready = false
    try { await this.open(); this.send(Y.encodeStateAsUpdate(this.doc), true) } catch { /* the next reconnect tries again */ }
  }

  onChange(f: () => void) { this.listeners.add(f); return () => this.listeners.delete(f) }
  private changed() { for (const f of this.listeners) f() }

  destroy() { if (this.overdue) clearTimeout(this.overdue); this.doc.destroy(); this.listeners.clear() }
}

// ---- the documents this browser shows, by canvas: kept while an editor holds one ----
let invoke: Invoke | null = null
const open = new Map<number, { d: SharedDocument; holders: number }>()

export function connectDocuments(f: Invoke) { invoke = f }

/** The shared state of a canvas, opened on the server the first time it's held. */
export function holdDocument(canvasId: number): SharedDocument {
  const have = open.get(canvasId)
  if (have) { have.holders++; return have.d }
  if (!invoke) throw new Error('not connected')
  const d = new SharedDocument(canvasId, invoke)
  open.set(canvasId, { d, holders: 1 })
  d.open().catch((e: unknown) => { d.error = e instanceof Error ? e.message : 'Couldn\'t open it. Try again.' })
  return d
}

export function releaseDocument(canvasId: number) {
  const have = open.get(canvasId)
  if (!have || --have.holders > 0) return
  open.delete(canvasId)
  have.d.destroy()
}

/** The hub's canvas-update: someone else's change to a document this browser shows. */
export function documentUpdateArrived(p: { canvasId: number; update: string; by?: number | null; clients?: number[] | null }) { open.get(p.canvasId)?.d.remote(p.update, p.by, p.clients) }

/** "Show who wrote what", per browser, for every document. */
export const documentView = reactive({ authors: false })

export function documentsReconnected() { for (const { d } of open.values()) void d.reconnected() }

/** "Open a document in this thread": the thread whose dialog is open (the thread's ⋯ menu and the canvas's + open it; ThreadView shows it). */
export const documentDialog = reactive({ threadId: null as number | null })
