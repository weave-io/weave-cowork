// The built-in Document kind (the server's DocumentCanvas, writing together, slice 1): a canvas people and agents write in at the same time,
// its state shared (a Yjs document, @/documents). Rich text that reads and writes Markdown, or code in its language. Its source says where it
// lives: in CoWork, or an artifact's version, where naming a version makes the artifact's next one. The version picker lists its named
// versions and the versions its edits were grouped into (Canvas history, ./history); picking one shows it read-only, and "Now" is the document
// being written. The byline is its source ("In CoWork", "from
// report.md v3").
import { canvasData, canvasThreadLink, type CanvasData } from '@/canvases'
import { canvasVersions, entryFor } from './history'
import { pickVersion } from '@/artifacts'
import { memberById } from '@/store'
import { documentView } from '@/documents'
import { put } from '@/api'
import { loadCanvas } from '@/canvases'
import DocumentView from '@/components/canvas/document/DocumentView.vue'
import type { CanvasKindDeclaration } from './registry'
import { sourceWords, type DocumentSource, type NamedVersion } from './document-source'

export type { DocumentSource, NamedVersion }

/** An agent's open suggestion: its text, named by a quote (Markdown for rich text), and what it becomes. */
export interface DocumentSuggestion { number: number; by: number; find: string; replace: string; before?: string | null; after?: string | null; at: number }
export interface DocumentInfo {
  source: DocumentSource; format: 'markdown' | 'code'; language: string | null
  versions: NamedVersion[]
  /** the agents a person let write directly in this document */
  writers: number[]
  /** agents' open suggestions */
  suggestions?: DocumentSuggestion[]
  /** an earlier version's text, when one was asked for (named or not) */
  text?: string | null
}

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}

/** A document's versions for the picker: "Now", then its named versions and the versions its edits were grouped into (Canvas history), newest
 *  first. Each is a stream version of the canvas; "Now" is 0, the document being written. */
const versionsOf = (c: CanvasData) => canvasVersions({
  history: c.history ?? [], named: c.document?.versions ?? [], latest: c.latest, nowVersion: 0, now: Date.now(), nameOf: firstName,
  current: { version: 0, label: 'Now', sub: c.archived ? 'as it ended' : 'everyone writing' },
})

export const documentKind: CanvasKindDeclaration = {
  id: 'document',
  label: 'Document',
  drawn: 'built-in',

  tab(tab) {
    const c = canvasData(tab.id) ?? canvasData(tab.id, tab.version)
    return { title: c?.title ?? '…', chip: 'doc' }
  },

  view(tab, place) {
    const c = canvasData(tab.id, tab.version)
    if (!c) return null
    const d = c.document
    const opener = memberById(c.openedBy)
    const versions = versionsOf(c)
    // an earlier version (tab.version, a stream version): a named one, or one of the versions its edits were grouped into
    const earlier = tab.version != null ? entryFor(versions, tab.version) : null
    const named = tab.version != null ? d?.versions.find(v => v.version === tab.version) ?? null : null
    return {
      title: c.title,
      by: firstName(named?.by ?? earlier?.by?.[0] ?? c.openedBy),
      byline: c.archived ? `${sourceWords(d?.source, d?.versions)} · read only: the thread is archived` : sourceWords(d?.source, d?.versions),
      agent: opener?.kind === 'agent' ? opener.handle : 'an agent',
      madeBy: c.openedBy,
      version: tab.version ?? 0,
      versions,
      body: DocumentView,
      props: { canvas: c, tab: `document:${c.id}`, threadId: place.threadId, earlier: tab.version != null ? { words: earlier?.words ?? `version ${tab.version}`, named: named?.number ?? null } : null },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, tab.version),
      page: null,
      actions: [],
      menu: tab.version == null ? [
        { testid: 'document-authors', label: documentView.authors ? 'Hide who wrote what' : 'Show who wrote what', run: () => { documentView.authors = !documentView.authors } },
        // an agent a person let write directly here: taking it back makes it suggest again
        ...(d?.writers ?? []).map(a => ({ testid: 'document-stop-writer', label: `Stop ${memberById(a)?.handle ?? 'the agent'} writing directly`,
          run: async () => { await put(`/canvases/${c.id}/writers/${a}`, { allowed: false }); void loadCanvas(c.id, null, true) } })),
      ] : [],
      // a named version's number, or 0 for the document as it is now: its canvas's version moves with every recorded batch of edits
      quote: { canvasId: c.id, version: tab.version ?? 0 },
    }
  },

  load(tab) { void loadCanvas(tab.id, tab.version) },
  refresh(tab) { void loadCanvas(tab.id, null, true); if (tab.version != null) void loadCanvas(tab.id, tab.version, true) },

  /** 0 is "Now": the document being written */
  pickVersion(tab, version) { pickVersion(tab.id, version === 0 ? null : version, 'document') },
}
