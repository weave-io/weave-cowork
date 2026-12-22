// The built-in Changes kind (the server's ChangesCanvas): an agent's workspace in a thread against its branch base, live from its runner. It
// has no versions to pick, so the canvas host shows "live" in their place, and "from researcher's workspace" for who made it. Its body is
// ChangesView, from what the server last heard from the runner (@/workspace-canvases).
import { canvasData, canvasThreadLink, loadCanvas } from '@/canvases'
import { loadChanges } from '@/workspace-canvases'
import { memberById } from '@/store'
import ChangesView from '@/components/canvas/ChangesView.vue'
import type { CanvasKindDeclaration } from './registry'

const handleOf = (id: number | null | undefined) => (id != null ? memberById(id)?.handle : null) ?? 'the agent'

export const changesKind: CanvasKindDeclaration = {
  id: 'changes',
  label: 'Changes',
  drawn: 'built-in',
  live: true,

  tab(tab) {
    return { title: canvasData(tab.id)?.title ?? '…', chip: 'changes' }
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
      body: ChangesView,
      props: { canvasId: c.id, agent },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id),
      page: null,
      actions: [],
      quote: { canvasId: c.id, version: c.version },
    }
  },

  load(tab) { void loadCanvas(tab.id); void loadChanges(tab.id) },
  pickVersion() { /* live: no versions to pick */ },
}
