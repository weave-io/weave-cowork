// Canvases other than artifacts (pluggable canvas, slice 2): a canvas of a kind beside a thread, with state and versions, shared by everyone
// who sees the thread (GET /api/canvases/{id}); the kinds this server has (GET /api/canvas-kinds), declared in the kind registry; and what the
// live line says when a canvas in a thread changes (canvas-updated), including when one is new for whoever started the thread, whose canvas
// opens it by itself. Pure of the browser except fetch (through api.ts), so the rules are testable.
import { reactive } from 'vue'
import { get } from './api'
import { canvas, openInCanvas, tabKey } from './artifacts'
import { declareCanvasKind, declareViewer, packageViewerId } from './canvas/registry'
import { frameKind, type ServerCanvasKind } from './canvas/frame-kind'
import { Shapes } from 'lucide-vue-next'
import PackageViewer from './components/canvas/viewers/PackageViewer.vue'
import { loadArtifact } from './artifacts'

export interface CanvasVersion { version: number; change: 'opened' | 'changed' | 'closed'; by: number; behalf: number | null; at: number; byService?: string | null }
export interface CanvasData {
  id: number; kind: string; threadId: number; channelId: number; title: string; key: string | null
  input: unknown; state: unknown; version: number; latest: number; status: 'open' | 'closed'
  openedBy: number; behalf: number | null; by: number; at: number; versions: CanvasVersion[]
  /** its versions as people pick them: its changes grouped by quiet gaps, newest first (Canvas history, ./canvas/history) */
  history?: import('./canvas/history').CanvasHistoryEntry[]
  /** the version shown was made by a canvas service (forge-service), not a member */
  byService?: string | null
  can: { write: boolean }
  /** its kind's state is shared: a Yjs document written through the app hub (the Document kind, a package that declares state shared) */
  shared?: boolean
  /** a frame kind's page, at a signed address on the artifact origin (30 minutes) */
  frame: string | null
  postId: number | null
  /** a Document's source, format, named versions and who may write directly (the Document kind, ./canvas/document-kind) */
  document?: import('./canvas/document-kind').DocumentInfo | null
  /** its thread is archived, so it's read only, whatever its kind (a plan, a package's kind, a document, a whiteboard) */
  archived?: boolean
  /** a whiteboard's: its agents' latest steps, newest first, each part's words (for cites and the ask box), its named versions, (asked for an
   *  earlier version) the board as it was then, its shared state in base64, and what its parts turned into (Turn into a Diagram or a Plan) */
  whiteboard?: {
    steps?: import('./whiteboard/agents').BoardStep[]; parts?: Record<string, import('./whiteboard/agents').PartInfo> | null
    versions?: import('./canvas/history').NamedAt[]; state?: string | null
    turnedInto?: import('./whiteboard/turnInto').TurnedInto[]
  } | null
  /** made from parts of a whiteboard in the thread (Turn into a Diagram or a Plan): the board, the parts and their section, to go back to */
  from?: { canvasId: number; title: string; parts: string[]; section: string | null } | null
}
/** One canvas in a thread, as the live line tells it (Canvases in a thread). `fresh` with `opensFor`: this change made it new for whoever started the thread. */
export interface CanvasUpdate {
  kind: string; id: number; threadId: number; channelId: number; title: string; version: number; status: string; by: number | null
  opensFor: number | null; fresh: boolean; at: number
}

// ---- what the browser knows: each canvas's latest version, and older versions asked for (a frame's address lasts 30 minutes: asked for again after 20) ----
const REFRESH_MS = 20 * 60 * 1000
export const canvases = reactive({ byKey: {} as Record<string, { data: CanvasData | null; at: number }> })
const inflight = new Map<string, Promise<CanvasData | null>>()
const keyOf = (id: number, version: number | null) => `${id}@${version ?? 'latest'}`

// A read asked for later sees the canvas at least as new as one asked for earlier, so only the latest read of a key is kept: an older one that
// answers last (a forced read overtook it) gives its waiters the newer canvas instead of putting back what it read.
let reads = 0
const latestRead = new Map<string, number>()

export function loadCanvas(id: number, version: number | null = null, force = false): Promise<CanvasData | null> {
  const key = keyOf(id, version), have = canvases.byKey[key]
  if (!force && have && Date.now() - have.at < REFRESH_MS) return Promise.resolve(have.data)
  const running = inflight.get(key)
  if (running && !force) return running
  const read = ++reads
  latestRead.set(key, read)
  const settle = (c: CanvasData | null): CanvasData | null | Promise<CanvasData | null> => {
    if (latestRead.get(key) !== read) return inflight.get(key) ?? canvases.byKey[key]?.data ?? c
    canvases.byKey[key] = { data: c, at: Date.now() }
    return c
  }
  const p: Promise<CanvasData | null> = get<CanvasData>(`/canvases/${id}${version != null ? `?version=${version}` : ''}`)
    .then(settle, () => settle(null))
    .finally(() => { if (inflight.get(key) === p) inflight.delete(key) })
  inflight.set(key, p)
  return p
}
/** The canvas at the version a tab shows: the one picked, or the latest. */
export const canvasData = (id: number, version: number | null = null) => canvases.byKey[keyOf(id, version)]?.data ?? null

// ---- the canvas services: whether each service kind's service is online (GET /api/canvas-services, again on canvas-kinds-changed) ----
/** A service kind's canvas service, as people see it: it hasn't connected yet, it's online, or it's offline (since when). */
export interface CanvasService { name: string; status: 'waiting' | 'online' | 'offline'; since: number | null }
export const canvasServices = reactive({ byKind: {} as Record<string, CanvasService> })
export async function loadCanvasServices() {
  try { for (const s of await get<{ kind: string; service: CanvasService }[]>('/canvas-services')) canvasServices.byKind[s.kind] = s.service } catch { /* kept as it was */ }
}
/** The service a kind waits for, while it isn't online; null for any other kind or an online service. */
export const waitingForService = (kind: string): CanvasService | null => {
  const s = canvasServices.byKind[kind]
  return s && s.status !== 'online' ? s : null
}

// ---- the kinds: the server's declarations, each frame and service kind declared in the kind registry ----
export async function loadCanvasKinds(): Promise<ServerCanvasKind[]> {
  try {
    const kinds = await get<ServerCanvasKind[]>('/canvas-kinds')
    for (const k of kinds) if (k.drawn === 'frame' || k.drawn === 'service') declareCanvasKind(frameKind(k))
    if (kinds.some(k => k.drawn === 'service')) void loadCanvasServices()
    // a package's fileTypes: it's the viewer for those files, drawn in its own frame, handed the file's text (where it's on, the artifact says)
    for (const k of kinds) for (const v of k.viewers ?? []) if (k.drawn === 'frame' && k.package?.reads?.includes('artifacts'))
      declareViewer({ id: packageViewerId(k.id), chip: v.extensions[0]?.replace(/^\./, '') ?? k.id, words: v.words, icon: Shapes, thumbnail: 'icon', source: 'text', component: PackageViewer })
    return kinds
  } catch { return [] }
}

/** A canvas in a thread changed (the live line's canvas-updated). Whoever shows it gets it again, and one that's new for whoever started the
 *  thread opens by itself for them: in the full view, if they're looking at it; from the quick look, by moving them to the full view. Returns
 *  whether it opened (or asked to). */
export function canvasArrived(u: CanvasUpdate, meId: number | null): boolean {
  if (u.kind === 'artifact') { if (canvas.tabs.some(t => t.kind === 'artifact' && t.id === u.id)) void loadArtifact(u.id, true) }
  // known, being read (an answer under way may be from before this change) or in a tab: read again
  else if (canvases.byKey[keyOf(u.id, null)] || inflight.has(keyOf(u.id, null)) || canvas.tabs.some(t => tabKey(t) === tabKey(u))) void loadCanvas(u.id, null, true)
  // a new canvas may be made from a whiteboard's parts (Turn into a Diagram or a Plan): the thread's boards known here say what they turned into
  for (const id of boardsToReadAgain(u)) void loadCanvas(id, null, true)
  if (!u.fresh || u.opensFor == null || u.opensFor !== meId) return false
  if (canvas.host === u.threadId) { openInCanvas(u.threadId, u.id, null, u.kind); return true }
  if (canvas.host == null && canvas.panel === u.threadId) { canvas.request = { threadId: u.threadId, kind: u.kind, id: u.id }; return true }
  return false
}

/** The whiteboards this browser knows in a thread where a canvas has just opened, which it may have been made from. */
export function boardsToReadAgain(u: CanvasUpdate): number[] {
  if (u.kind === 'artifact' || u.kind === 'whiteboard' || u.version > 1) return []
  return Object.values(canvases.byKey).flatMap(e => e.data?.kind === 'whiteboard' && e.data.threadId === u.threadId && e.data.version === e.data.latest ? [e.data.id] : [])
    .filter((id, i, all) => all.indexOf(id) === i)
}

/** A link to a canvas in its thread (it opens the canvas there), for "Copy link". An artifact's is ?a= (canvasLink in artifacts.ts). */
export const canvasThreadLink = (origin: string, channelId: number, rootId: number, id: number, version?: number | null) =>
  `${origin}/c/${channelId}/threads/${rootId}?canvas=${id}${version != null ? `&v=${version}` : ''}`
