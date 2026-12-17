// The built-in Whiteboard kind (the server's WhiteboardCanvas, ideas/whiteboard slice 1): an endless board people and agents draw on together,
// its state shared (a Yjs document laid out as src/whiteboard/layout.md says, @/documents). It has no versions to pick yet (named versions come
// with slice 3): the picker shows the board as it is now. Its ask box quotes the parts selected on it, which agents read by id (slice 2).
import { canvasData, canvasThreadLink, loadCanvas } from '@/canvases'
import { memberById } from '@/store'
import { boards, partsOf, selectionWords } from '@/whiteboard/agents'
import WhiteboardView from '@/components/canvas/whiteboard/WhiteboardView.vue'
import type { CanvasKindDeclaration } from './registry'

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}

export const whiteboardKind: CanvasKindDeclaration = {
  id: 'whiteboard',
  label: 'Whiteboard',
  drawn: 'built-in',

  tab(tab) {
    const c = canvasData(tab.id)
    return { title: c?.title ?? '…', chip: 'whiteboard' }
  },

  view(tab, place) {
    const c = canvasData(tab.id)
    if (!c) return null
    const opener = memberById(c.openedBy)
    // what the ask box quotes: the board as it is now, with the parts selected on it (decision 12)
    const selected = boards.selection[c.id] ?? []
    return {
      title: c.title,
      by: firstName(c.openedBy),
      byline: c.archived ? 'read only: the thread is archived' : 'drawn together',
      agent: opener?.kind === 'agent' ? opener.handle : 'an agent',
      version: 0,
      versions: [{ version: 0, label: 'Now', sub: c.archived ? 'as it ended' : 'everyone drawing', mark: 'now' }],
      body: WhiteboardView,
      props: { canvas: c, tab: `whiteboard:${c.id}`, threadId: place.threadId },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, null),
      page: null,
      actions: [],
      quote: { canvasId: c.id, version: 0, ...(selected.length ? { parts: selected } : {}) },
      ask: {
        placeholder: 'Ask about this whiteboard…',
        line: selected.length ? { lead: `Quoting ${c.title} as it is now ·`, strong: `${selected.length} selected:`, rest: selectionWords(selected, partsOf(c.id, c.whiteboard?.parts)) } : null,
        under: selected.length ? 'Goes into the thread as your reply, with the parts you selected.' : 'Goes into the thread as your reply.',
      },
    }
  },

  load(tab) { void loadCanvas(tab.id, null) },
  refresh(tab) { void loadCanvas(tab.id, null, true) },
  pickVersion() { /* the board as it is now is its only version, for now */ },
}
