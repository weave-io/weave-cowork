// A frame kind (the server's FrameCanvas): a canvas package's own page draws it, in the artifact sandbox, from its state, through the canvas
// SDK (FrameView). The web app knows a frame kind only from its declaration (GET /api/canvas-kinds): one generic declaration here draws them
// all, so a package's kind needs nothing in the web app. Its tab is the canvas's title and the kind's id as its chip; the ask box quotes the
// canvas and the version shown.
import { canvasData, canvasThreadLink, loadCanvas } from '@/canvases'
import { pickVersion } from '@/artifacts'
import { memberById } from '@/store'
import FrameView from '@/components/canvas/FrameView.vue'
import type { CanvasKindDeclaration } from './registry'

/** A kind as the server declares it (CanvasApi.Declaration). */
export interface ServerCanvasKind {
  id: string; label: string; description: string; drawn: 'built-in' | 'frame' | 'service'
  inputSchema: unknown; stateSchema: unknown; key: string | null; maxStateBytes: number | null
  package: { id: string; version: string; shipsWithCoWork: boolean; reads?: string[]; removed?: boolean } | null
  /** the file types it's the viewer for (canvas.json's fileTypes) */
  viewers?: { id: string; words: string; extensions: string[] }[]
}

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}

export function frameKind(k: ServerCanvasKind): CanvasKindDeclaration {
  return {
    id: k.id,
    label: k.label,
    drawn: 'frame',

    tab(tab) {
      const c = canvasData(tab.id, tab.version) ?? canvasData(tab.id)
      return { title: c?.title ?? '…', chip: k.id }
    },

    view(tab, place) {
      const c = canvasData(tab.id, tab.version)
      if (!c) return null
      const opener = memberById(c.openedBy)
      return {
        title: c.title,
        by: firstName(c.by),
        agent: opener?.kind === 'agent' ? opener.handle : 'the agent',
        version: c.version,
        versions: c.versions.map(v => ({ version: v.version, label: `v${v.version} · by ${firstName(v.by)}${v.change === 'closed' ? ' · closed' : ''}` })),
        body: FrameView,
        props: { canvas: c, label: k.label },
        link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, tab.version),
        page: null,
        actions: [],
        quote: { canvasId: c.id, version: c.version },
      }
    },

    load(tab) { void loadCanvas(tab.id, tab.version) },

    /** the latest version means "follow the latest" */
    pickVersion(tab, version) {
      pickVersion(tab.id, version === canvasData(tab.id)?.latest ? null : version, k.id)
    },
  }
}
