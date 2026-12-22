// The built-in Preview kind (the server's PreviewCanvas): a dev server in an agent's workspace, relayed through its runner and the server to a
// host of its own, framed beside the thread. Live like Changes: no versions to pick, "live" in their place, "from researcher's workspace".
import { canvasData, canvasThreadLink, loadCanvas } from '@/canvases'
import { loadPreview } from '@/workspace-canvases'
import { memberById } from '@/store'
import PreviewView from '@/components/canvas/PreviewView.vue'
import type { CanvasKindDeclaration } from './registry'

const handleOf = (id: number | null | undefined) => (id != null ? memberById(id)?.handle : null) ?? 'the agent'

export const previewKind: CanvasKindDeclaration = {
  id: 'preview',
  label: 'Preview',
  drawn: 'built-in',
  live: true,

  tab(tab) {
    return { title: canvasData(tab.id)?.title ?? '…', chip: 'preview' }
  },

  view(tab, place) {
    const c = canvasData(tab.id)
    if (!c) return null
    const agent = handleOf(c.openedBy)
    return {
      title: c.title,
      by: agent,
      agent,
      madeBy: c.openedBy,
      version: c.version,
      versions: [],
      live: true,
      byline: `from ${agent}'s workspace`,
      body: PreviewView,
      props: { canvasId: c.id, agent, closed: c.status === 'closed' },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id),
      page: null,
      actions: [],
      quote: { canvasId: c.id, version: c.version },
    }
  },

  load(tab) { void loadCanvas(tab.id); void loadPreview(tab.id) },
  pickVersion() { /* live: no versions to pick */ },
}
