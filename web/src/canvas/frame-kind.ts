// A frame kind (the server's FrameCanvas): a canvas package's own page draws it, in the artifact sandbox, from its state, through the canvas
// SDK (FrameView). The web app knows a frame kind only from its declaration (GET /api/canvas-kinds): one generic declaration here draws them
// all, so a package's kind needs nothing in the web app. Its tab is the canvas's title and the kind's id as its chip; the ask box quotes the
// canvas and the version shown. A service kind (the server's ServiceCanvas) is drawn the same way: its canvas service gives the state, so
// its versions are "by forge-service", and while the service is away the tab has a ring and the canvas says it waits for it.
import { canvasVersions, entryFor } from './history'
import { canvasData, canvasThreadLink, loadCanvas, waitingForService, type CanvasData } from '@/canvases'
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
  /** a service kind's canvas service (forge-service) */
  service?: string | null
  actions?: { name: string; description: string; asks: boolean }[]
  /** its state is shared (canvas.json's "state": { "shared": true }): a Yjs document people write at once, live, with no versions to pick */
  shared?: boolean
}

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}

/** A frame or service kind's canvas's versions for the picker: the canvas now, then its changes grouped by quiet gaps (Canvas history). */
const versionsOf = (c: CanvasData) => canvasVersions({ history: c.history ?? [], latest: c.latest, nowVersion: c.latest, now: Date.now(), nameOf: firstName,
  current: { version: c.latest, label: 'Now', sub: c.status === 'closed' ? 'closed' : c.archived ? 'as it ended' : 'as it is now' } })

export function frameKind(k: ServerCanvasKind): CanvasKindDeclaration {
  return {
    id: k.id,
    label: k.label,
    drawn: k.drawn === 'service' ? 'service' : 'frame',
    // a shared state is written live by everyone at once: its edits aren't versions, so it says "live" where others have a version picker
    live: k.shared === true,

    tab(tab) {
      const c = canvasData(tab.id, tab.version) ?? canvasData(tab.id)
      const waiting = k.drawn === 'service' ? waitingForService(k.id) : null
      return { title: c?.title ?? '…', chip: k.id, waiting: waiting ? `waiting for ${waiting.name}` : undefined }
    },

    view(tab, place) {
      const c = canvasData(tab.id, tab.version)
      if (!c) return null
      const opener = memberById(c.openedBy)
      const service = k.drawn === 'service' ? k.service ?? null : null
      const waiting = service ? waitingForService(k.id) : null
      return {
        title: c.title,
        by: c.byService ?? firstName(c.by),
        // in an archived thread it's read only, whatever its kind
        byline: [service && !waiting ? `from ${service}` : null, c.archived ? 'read only: the thread is archived' : null].filter(Boolean).join(' · ') || undefined,
        offline: waiting ? `${waiting.name} ${waiting.status === 'offline' ? 'offline' : 'not connected yet'}` : undefined,
        agent: opener?.kind === 'agent' ? opener.handle : 'the agent',
        madeBy: c.openedBy,
        version: c.version,
        live: k.shared === true || undefined,
        // its changes grouped into versions by quiet gaps (Canvas history); the newest is the canvas now. A shared state is live: no versions
        versions: k.shared ? [] : versionsOf(c),
        body: FrameView,
        props: { canvas: c, label: k.label, waiting, words: c.version < c.latest ? entryFor(versionsOf(c), c.version)?.words ?? `v${c.version}` : null },
        link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, tab.version),
        page: null,
        actions: [],
        // a shared state's canvas version moves with every recorded batch of edits: it's quoted as it is now (0), never as a version
        quote: { canvasId: c.id, version: k.shared ? 0 : c.version },
      }
    },

    load(tab) { void loadCanvas(tab.id, tab.version) },
    refresh(tab) { void loadCanvas(tab.id, null, true); if (tab.version != null) void loadCanvas(tab.id, tab.version, true) },

    /** the latest version means "follow the latest" */
    pickVersion(tab, version) {
      pickVersion(tab.id, version === canvasData(tab.id)?.latest ? null : version, k.id)
    },
  }
}
