// The canvas registries (docs/architecture/model/cowork.c4, web.canvas): which canvas kind draws a tab, and which viewer shows which file type
// in an artifact canvas. Both are declarations, so a kind or a viewer is added by declaring it, never by another branch in a switch. Built-in
// ones are declared in ./builtins.ts; frame kinds from the server's declarations (GET /api/canvas-kinds) by ./frame-kind.ts. Pure of the
// browser, so testable.
import type { VersionEntry } from './history'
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
  /** who made the version shown, and who "Ask … to change this…" names: whoever made the canvas (`madeBy`, a member's id) when it's an agent */
  by: string
  agent: string
  madeBy: number
  version: number
  /** the version picker's entries (./history): the canvas now, its named versions and the versions its changes were grouped into */
  versions: VersionEntry[]
  body: Component
  props: Record<string, unknown>
  /** "Copy link", and "Open full view" (null: the kind has no page of its own) */
  link: string
  page: RouteLocationRaw | null
  actions: CanvasAction[]
  /** what a reply from the ask box quotes */
  quote: Record<string, unknown>
  /** a live kind (Changes, Preview): no versions to pick, "live" in their place */
  live?: boolean
  /** who made it, in place of "by …" ("from researcher's workspace", "from forge-service") */
  byline?: string
  /** what it waits for, in place of the byline, with a ring ("forge-service offline") */
  offline?: string
  /** the ask box's words, for a kind that says more than "Ask … to change this…": its placeholder, a line over it that says what the reply
   *  quotes ("Quoting Retry flow as it is now · **3 selected:** 2 stickies and Retry in 1 h"), and what goes with the reply, for the words under
   *  it ("with the parts you selected"; '' for nothing to say) */
  ask?: { placeholder: string; line?: { lead: string; strong: string; rest: string } | null; goesWith: string }
  /** more in the canvas's ⋯ menu, for this kind ("Show who wrote what") */
  menu?: { testid: string; label: string; run: () => unknown }[]
}

/** A canvas kind as the web app draws it: built-in kinds (native views, declared in ./builtins.ts), and frame kinds (a package's page in the
 *  artifact sandbox, declared from the server's declarations by ./frame-kind.ts), and service kinds (drawn like a frame kind, from the state
 *  their canvas service gives). */
export interface CanvasKindDeclaration {
  id: string
  label: string
  drawn: 'built-in' | 'frame' | 'service'
  /** its body is live (Changes): no versions, "live" on its card and in the canvas */
  live?: boolean
  /** a tab's title and chip, and what it waits for (a ring on the tab) */
  tab(tab: CanvasTab): { title: string; chip: string; waiting?: string }
  /** the toolbar and body for a tab; null while it loads */
  view(tab: CanvasTab, place: CanvasPlace): CanvasView | null
  /** fetch (or fetch again) what the tab shows */
  load(tab: CanvasTab): void
  pickVersion(tab: CanvasTab, version: number): void
  /** fetch what the tab shows again, now (the version picker opened: versions made since it loaded) */
  refresh?(tab: CanvasTab): void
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

/** A canvas package's viewer is declared under this id (from its kind's declaration), and an artifact names the package that draws it. */
export const packageViewerId = (kind: string) => `package:${kind}`
/** The viewer an artifact is drawn by: the canvas package the server names for its file type, else the one for its stored kind. */
export const viewerOf = (kind: string | null | undefined, packageViewer?: { kind: string } | null): ViewerDeclaration =>
  packageViewer && viewers.has(packageViewerId(packageViewer.kind)) ? viewers.get(packageViewerId(packageViewer.kind))! : viewerFor(kind)

/** The kind, or undefined while its declaration hasn't arrived from the server. */
export const findCanvasKind = (id: string): CanvasKindDeclaration | undefined => kinds.get(id)

export function canvasKind(id: string): CanvasKindDeclaration {
  const k = kinds.get(id)
  if (!k) throw new Error(`No canvas kind "${id}" is declared`)
  return k
}

export const declaredViewers = () => [...viewers.values()]
export const declaredCanvasKinds = () => [...kinds.values()]
