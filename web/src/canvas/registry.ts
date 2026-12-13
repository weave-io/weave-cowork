// The canvas registries (docs/architecture/model/proposals/pluggable-canvas.c4, slice 1): which canvas kind draws a tab, and which viewer
// shows which file type in an artifact canvas. Both are declarations, so a kind or a viewer is added by declaring it, never by another
// branch in a switch. Built-in ones are declared in ./builtins.ts; canvas packages' kinds come in slice 3. Pure of the browser, so testable.
import type { Component } from 'vue'
import type { RouteLocationRaw } from 'vue-router'

/** One tab in the canvas: a canvas of a kind, and the version picked (null: follow the latest). */
export interface CanvasTab { kind: string; id: number; version: number | null }

/** How one file type shows in an artifact canvas. Its id is the artifact's stored kind (html, markdown, …: see ArtifactCanvas.Viewers on the
 *  server). `source` is what it draws from: the file's signed address, its text (the host fetches it), or nothing. */
export interface ViewerDeclaration {
  id: string
  /** the chip on a card and a tab (html, md, csv …) */
  chip: string
  /** what it is, in words, on a card ("page · v2 · 41 KB") */
  words: string
  /** a card's picture when it has no thumbnail */
  icon: Component
  /** a card's thumbnail: the page itself, the image itself, or the icon */
  thumbnail: 'page' | 'image' | 'icon'
  source: 'url' | 'text' | 'none'
  /** draws one version; props { artifact, version, text } */
  component: Component
}

/** Where a canvas is shown: the thread's channel and root, and the app's origin (for links). */
export interface CanvasPlace { channelId: number; threadId: number; origin: string }
/** A button in the canvas's toolbar that only some kinds have (an artifact's Download and Redact). */
export interface CanvasAction { testid: string; label: string; icon: Component; href?: string; run?: () => unknown }
/** What the canvas host shows for one tab, from its kind: the toolbar, the body and what the ask box quotes. */
export interface CanvasView {
  title: string
  /** who made the version shown, and the agent "Ask … to change this…" asks */
  by: string
  agent: string
  version: number
  versions: { version: number; label: string }[]
  body: Component
  props: Record<string, unknown>
  /** "Copy link" and "Open full view" */
  link: string
  page: RouteLocationRaw
  actions: CanvasAction[]
  /** what a reply from the ask box quotes */
  quote: Record<string, unknown>
}

/** A canvas kind as the web app draws it. Slice 1: built-in kinds (native views); frame and service kinds come in slices 3 and 5. */
export interface CanvasKindDeclaration {
  id: string
  label: string
  drawn: 'built-in' | 'frame' | 'service'
  /** a tab's title and chip */
  tab(tab: CanvasTab): { title: string; chip: string }
  /** the toolbar and body for a tab; null while it loads */
  view(tab: CanvasTab, place: CanvasPlace): CanvasView | null
  /** fetch (or fetch again) what the tab shows */
  load(tab: CanvasTab): void
  pickVersion(tab: CanvasTab, version: number): void
}

const viewers = new Map<string, ViewerDeclaration>()
const kinds = new Map<string, CanvasKindDeclaration>()
/** The viewer for anything no other viewer takes: it offers the download. */
export const FALLBACK_VIEWER = 'file'

export function declareViewer(v: ViewerDeclaration) { viewers.set(v.id, v) }
export function declareCanvasKind(k: CanvasKindDeclaration) { kinds.set(k.id, k) }

/** The viewer for an artifact's kind; the fallback for a kind nobody declared. */
export function viewerFor(id: string | null | undefined): ViewerDeclaration {
  const v = (id != null ? viewers.get(id) : undefined) ?? viewers.get(FALLBACK_VIEWER)
  if (!v) throw new Error(`No viewer for ${id}, and no "${FALLBACK_VIEWER}" viewer declared`)
  return v
}

export function canvasKind(id: string): CanvasKindDeclaration {
  const k = kinds.get(id)
  if (!k) throw new Error(`No canvas kind "${id}" is declared`)
  return k
}

export const declaredViewers = () => [...viewers.values()]
export const declaredCanvasKinds = () => [...kinds.values()]
