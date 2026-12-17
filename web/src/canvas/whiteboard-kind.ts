// The built-in Whiteboard kind (the server's WhiteboardCanvas, ideas/whiteboard slice 1): an endless board people and agents draw on together,
// its state shared (a Yjs document laid out as src/whiteboard/layout.md says, @/documents). Its ask box quotes the parts selected on it, which
// agents read by id (slice 2). The version picker (slice 3) lists its named versions and the versions its edits were grouped into (Canvas
// history), as a document's does; picking one shows the board as it was then, read only, and "Now" is the board being drawn. Its menu names a
// version and exports the board as PNG or SVG, which the board's page does (boards.asked).
import { canvasData, canvasThreadLink, loadCanvas, type CanvasData } from '@/canvases'
import { pickVersion } from '@/artifacts'
import { memberById } from '@/store'
import { boards, partsOf, selectionWords } from '@/whiteboard/agents'
import { canvasVersions, entryFor } from './history'
import WhiteboardView from '@/components/canvas/whiteboard/WhiteboardView.vue'
import type { CanvasKindDeclaration } from './registry'

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}

/** A board's versions for the picker: "Now", then its named versions and the versions its edits were grouped into, newest first. */
const versionsOf = (c: CanvasData) => canvasVersions({
  history: c.history ?? [], named: c.whiteboard?.versions ?? [], latest: c.latest, nowVersion: 0, now: Date.now(), nameOf: firstName,
  current: { version: 0, label: 'Now', sub: c.archived ? 'as it ended' : 'everyone drawing' },
})

const ask = (canvasId: number, what: 'name' | 'png' | 'svg') => { boards.asked = { canvasId, what, at: Date.now() } }

export const whiteboardKind: CanvasKindDeclaration = {
  id: 'whiteboard',
  label: 'Whiteboard',
  drawn: 'built-in',

  tab(tab) {
    const c = canvasData(tab.id) ?? canvasData(tab.id, tab.version)
    return { title: c?.title ?? '…', chip: 'whiteboard' }
  },

  view(tab, place) {
    const c = canvasData(tab.id, tab.version)
    if (!c) return null
    const versions = versionsOf(c)
    // an earlier version (tab.version, a stream version): a named one, or one of the versions its edits were grouped into
    const earlier = tab.version != null ? entryFor(versions, tab.version) : null
    const named = tab.version != null ? c.whiteboard?.versions?.find(v => v.version === tab.version) ?? null : null
    const drawing = tab.version == null && !c.archived && c.status === 'open' && c.can.write
    const opener = memberById(c.openedBy)
    // what the ask box quotes: the board as it is now, with the parts selected on it (decision 12)
    const selected = tab.version == null ? boards.selection[c.id] ?? [] : []
    return {
      title: c.title,
      by: firstName(named?.by ?? earlier?.by?.[0] ?? c.openedBy),
      byline: c.archived ? 'read only: the thread is archived' : 'drawn together',
      agent: opener?.kind === 'agent' ? opener.handle : 'an agent',
      version: tab.version ?? 0,
      versions,
      body: WhiteboardView,
      props: {
        canvas: c, tab: `whiteboard:${c.id}`, threadId: place.threadId,
        earlier: tab.version != null ? { words: earlier?.words ?? `version ${tab.version}`, named: named?.number ?? null, state: c.whiteboard?.state ?? null } : null,
      },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, tab.version),
      page: null,
      actions: [],
      menu: [
        ...(drawing ? [{ testid: 'whiteboard-name-version', label: 'Name this version…', run: () => ask(c.id, 'name') }] : []),
        { testid: 'whiteboard-export-png', label: 'Export as PNG', run: () => ask(c.id, 'png') },
        { testid: 'whiteboard-export-svg', label: 'Export as SVG', run: () => ask(c.id, 'svg') },
      ],
      quote: { canvasId: c.id, version: tab.version ?? 0, ...(selected.length ? { parts: selected } : {}) },
      ask: {
        placeholder: 'Ask about this whiteboard…',
        line: selected.length ? { lead: `Quoting ${c.title} as it is now ·`, strong: `${selected.length} selected:`, rest: selectionWords(selected, partsOf(c.id, c.whiteboard?.parts)) } : null,
        under: selected.length ? 'Goes into the thread as your reply, with the parts you selected.' : 'Goes into the thread as your reply.',
      },
    }
  },

  load(tab) { void loadCanvas(tab.id, tab.version) },
  refresh(tab) { void loadCanvas(tab.id, null, true); if (tab.version != null) void loadCanvas(tab.id, tab.version, true) },

  /** 0 is "Now": the board being drawn */
  pickVersion(tab, version) { pickVersion(tab.id, version === 0 ? null : version, 'whiteboard') },
}
