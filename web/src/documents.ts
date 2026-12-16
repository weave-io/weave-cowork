// Shared state (writing together, slice 1): a canvas kind whose state is shared is a Yjs document, the same in every browser that shows it. This
// browser's changes go to the app hub at once (Edit), which relays them to everyone else who sees the thread (canvas-update) and records them
// (DocumentEdited, a batch per author every couple of seconds); the server's merged state comes with OpenDocument. After a reconnect the whole
// state the server doesn't have goes again: merging is idempotent, so nothing typed while away is lost. A change the server refuses (too big, the
// document closed or full) is taken back out of this browser's document, so it never shows what nobody else has. One Y.Doc per canvas, kept while
// an editor shows it.
import { reactive } from 'vue'
import * as Y from 'yjs'

/** Changes that came from the server: not sent back. */
export const REMOTE = Symbol('remote')

export const toBase64 = (b: Uint8Array) => { let s = ''; for (let i = 0; i < b.length; i += 0x8000) s += String.fromCharCode(...b.subarray(i, i + 0x8000)); return btoa(s) }
export const fromBase64 = (s: string) => Uint8Array.from(atob(s), c => c.charCodeAt(0))

type Invoke = (method: string, ...args: unknown[]) => Promise<unknown>

/** What OpenDocument answers: the merged state, and which member each Yjs client that wrote in it was ("Show who wrote what": the server learns
 *  a client's member from the first edit that carried its writing). */
export interface OpenAnswer { state: string; version: number; authors?: Record<string, number>; maxEditBytes?: number }

/** One change of this browser's (a Yjs transaction): what it wrote and what it deleted, so it can be taken back if the server refuses it. */
type DeleteSet = ReturnType<typeof Y.createDeleteSet>
interface Change { insertions: DeleteSet; deletions: DeleteSet }
const CHANGE = Symbol('change')

/** How long a change may wait for the server before the document says "Saving…" (ms). */
export const SAYS_SAVING_AFTER = 1000

/** One canvas's shared state in this browser. */
export class SharedDocument {
  readonly doc = new Y.Doc()
  /** the server has the state and this browser's changes go out as they're made */
  ready = false
  /** the server's state has been merged in at least once, so an editor can show it. A reconnect doesn't take it away: whoever is typing keeps
   *  their editor while the server's state comes again, and what they type meanwhile waits to go with it. */
  opened = false
  /** changes made before the server answered, or while it was away: sent together once it's back */
  private waiting: { update: Uint8Array; change: Change }[] = []
  /** takes back a change the server refused; it records nothing itself */
  private readonly takingBack = new Y.UndoManager(this.doc, { captureTransaction: () => false })
  private listeners = new Set<() => void>()
  error: string | null = null
  /** which member each Yjs client was: who wrote what */
  readonly authors = new Map<number, number>()
  /** The most one edit may be (the server's, from OpenDocument). A bigger one isn't sent: the app hub would close the connection over a message
   *  that size before the server could refuse it in words, and the reconnect would send it again. */
  private maxEditBytes = Infinity

  constructor(readonly canvasId: number, private invoke: Invoke) {
    this.doc.on('afterTransaction', (tr: Y.Transaction) => {
      if (tr.origin === REMOTE || tr.origin === this.takingBack) return
      // what this browser deletes keeps its content (as Yjs's undo and the editors' undo keep it), so a refused change can give it back
      Y.iterateDeletedStructs(tr, tr.deleteSet, item => { if (item instanceof Y.Item) item.keep = true })
      const insertions = Y.createDeleteSet()
      tr.afterState.forEach((end, client) => {
        const start = tr.beforeState.get(client) ?? 0
        if (end > start) insertions.clients.set(client, [{ clock: start, len: end - start }] as never)
      })
      tr.meta.set(CHANGE, { insertions, deletions: tr.deleteSet } satisfies Change)
    })
    this.doc.on('update', (update: Uint8Array, origin: unknown, _doc: Y.Doc, tr: Y.Transaction) => {
      // taking a refused change back goes to the server with what puts it right (takeBack)
      if (origin === REMOTE || origin === this.takingBack) return
      const change = tr.meta.get(CHANGE) as Change
      if (!this.ready) { this.waiting.push({ update, change }); return }
      this.send(update, [change])
    })
  }

  /** "Saving…" under the document: a change of this browser's has waited longer than {@link SAYS_SAVING_AFTER} for the server to take it.
   *  The server takes every key at once (it relays it to everyone and records it with the author's next batch), so a person typing sees
   *  "Saved" throughout, and "Saving…" only when the server is slow or away; someone else's typing never touches it. A change that never
   *  reached the server (the hub was reconnecting, or the connection went while it was on its way) stays untaken until a reconnect has sent
   *  everything the server lacks, so the document says "Saving…" while the server is away and "Saved" once it has everything again. */
  saving = false
  /** each send the server hasn't taken yet: when it went, oldest first, and the changes it carried */
  private unanswered = new Map<number, { at: number; changes: Change[] }>()
  private sent = 0
  private overdue: ReturnType<typeof setTimeout> | null = null

  /** Sends an update carrying `changes`. `everything` is all the server didn't have after a reconnect, which covers every send before it;
   *  `restores` puts right a change the server refused (it carries none of the person's). */
  private send(update: Uint8Array, changes: Change[], { everything = false, restores = false } = {}) {
    const n = this.sent++
    this.unanswered.set(n, { at: Date.now(), changes })
    this.checkOverdue()
    const answered = () => {
      const covered = [...this.unanswered].filter(([k]) => k === n || everything && k < n).map(([k, u]) => { this.unanswered.delete(k); return u.changes })
      return covered.flat()
    }
    /** the server didn't take it, or wouldn't: say why, and take it back */
    const refused = (why: string) => {
      this.error = why
      const changes = answered()
      if (!restores) this.takeBack(changes, update)
    }
    if (update.length > this.maxEditBytes) {
      // refused here, in the server's words (SharedDocuments.Edit's): over the app hub's message limit it couldn't refuse it itself. In the
      // browser's next task, as when the server answers: taking it back is a change of its own, after the editor has finished with this one
      // (within the same task, CodeMirror is left scrolled sideways under its line numbers)
      const why = `One edit is at most ${Math.floor(this.maxEditBytes / 1024)} KB; that one is ${Math.floor(update.length / 1024)} KB.`
      setTimeout(() => { refused(why); this.checkOverdue(); this.changed() })
      return
    }
    this.invoke('Edit', this.canvasId, toBase64(update))
      .then(() => {
        // the reason a change was refused stays until the person's next change is taken
        if (answered().length) this.error = null
      })
      .catch((e: unknown) => {
        const message = e instanceof Error ? e.message : ''
        // never reached the server (SignalR's own errors: not live, or the connection went): the reconnect sends it with the rest
        if (!/on the server/.test(message)) return
        // the server answered and didn't take it: say why, in the server's words (written for people), whatever the reason
        refused(/HubException: /.test(message) ? message.replace(/^.*?HubException: /, '') : 'The server couldn\'t save that change.')
      })
      .finally(() => { this.checkOverdue(); this.changed() })
  }

  /** Takes refused changes back out of this browser's document: what they wrote goes, what they deleted comes back. The server still needs
   *  the Yjs items the refused update made (everything this browser writes after them builds on them, and would wait on the server for them),
   *  so they go again, now deleted and without their content, with the text given back. */
  private takeBack(changes: Change[], refused: Uint8Array) {
    if (!changes.length) return
    const merged = { insertions: Y.mergeDeleteSets(changes.map(c => c.insertions)), deletions: Y.mergeDeleteSets(changes.map(c => c.deletions)), meta: new Map() }
    this.takingBack.undoStack = [merged as never]
    this.takingBack.undo()
    for (const f of this.takenBackListeners) f()
    const from = Y.decodeStateVector(Y.encodeStateVector(this.doc))
    for (const [client, clock] of Y.parseUpdateMeta(refused).from) from.set(client, Math.min(clock, from.get(client) ?? clock))
    this.send(Y.encodeStateAsUpdate(this.doc, Y.encodeStateVector(from)), [], { restores: true })
  }

  /** Whether the oldest change still unanswered has waited too long; if not yet, looks again when it would have. */
  private checkOverdue() {
    if (this.overdue) { clearTimeout(this.overdue); this.overdue = null }
    const oldest: number | undefined = this.unanswered.values().next().value?.at
    const waited = oldest === undefined ? 0 : Date.now() - oldest
    const saving = oldest !== undefined && waited >= SAYS_SAVING_AFTER
    if (saving !== this.saving) { this.saving = saving; this.changed() }
    if (oldest !== undefined && !saving) this.overdue = setTimeout(() => this.checkOverdue(), SAYS_SAVING_AFTER - waited)
  }

  /** Asks the server for the state and merges it in; anything made meanwhile goes out after. Returns the server's state. */
  async open() {
    const r = await this.invoke('OpenDocument', this.canvasId) as OpenAnswer
    for (const [client, member] of Object.entries(r.authors ?? {})) this.authors.set(Number(client), member)
    if (r.maxEditBytes) this.maxEditBytes = r.maxEditBytes
    const state = fromBase64(r.state)
    Y.applyUpdate(this.doc, state, REMOTE)
    this.ready = true
    this.opened = true
    if (this.waiting.length) { this.send(Y.mergeUpdates(this.waiting.map(w => w.update)), this.waiting.map(w => w.change)); this.waiting = [] }
    this.changed()
    return state
  }

  /** The hub's canvas-update for this canvas: someone else's change, and who they are. */
  remote(update: string, by?: number | null, clients?: number[] | null) {
    const fresh = by != null ? (clients ?? []).filter(c => !this.authors.has(c)) : []
    for (const c of fresh) this.authors.set(c, by!)
    if (fresh.length) this.changed()
    Y.applyUpdate(this.doc, fromBase64(update), REMOTE)
  }

  /** After a reconnect: the server's state again, and everything of this browser's that the server doesn't have (only that: a document
   *  bigger than one edit still reconnects). */
  async reconnected() {
    this.ready = false
    try {
      const server = await this.open()
      this.send(Y.encodeStateAsUpdate(this.doc, Y.encodeStateVectorFromUpdate(server)), [], { everything: true })
    } catch { /* the next reconnect tries again */ }
  }

  onChange(f: () => void) { this.listeners.add(f); return () => this.listeners.delete(f) }
  /** Once a refused change has been taken back out of the document (its editors have already shown that): an editor brings its caret back
   *  into view, as an undo does, since the person was looking where the change ended. */
  onTakenBack(f: () => void) { this.takenBackListeners.add(f); return () => this.takenBackListeners.delete(f) }
  private takenBackListeners = new Set<() => void>()
  private changed() { for (const f of this.listeners) f() }

  destroy() { if (this.overdue) clearTimeout(this.overdue); this.doc.destroy(); this.listeners.clear(); this.takenBackListeners.clear() }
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
