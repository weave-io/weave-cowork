// The built-in Document kind (the server's DocumentCanvas, writing together, slice 1): a canvas people and agents write in at the same time,
// its state shared (a Yjs document, @/documents). Rich text that reads and writes Markdown, or code in its language. Its source says where it
// lives: in CoWork, or an artifact's version, where naming a version makes the artifact's next one. The version picker lists its named
// versions; picking one shows it read-only, and "Now" is the document being written. The byline is its source ("In CoWork", "from
// report.md v3").
import { canvasData, canvasThreadLink } from '@/canvases'
import { pickVersion } from '@/artifacts'
import { memberById } from '@/store'
import { documentView } from '@/documents'
import { put } from '@/api'
import { loadCanvas } from '@/canvases'
import DocumentView from '@/components/canvas/document/DocumentView.vue'
import type { CanvasKindDeclaration } from './registry'

export interface DocumentSource {
  kind: 'cowork' | 'artifact' | 'repository'; artifactId?: number; version?: number; latest?: number; path?: string; title?: string
  /** a repository's file: where it is, and what changed outside since it was read */
  repository?: string; branch?: string; revision?: string
  outside?: { revision: string; at: number; changes: { was: string[]; now: string[] }[] } | null
  editors?: number[]
  written?: { branch: string; commit: string | null; at: number; pullRequest: string | null } | null
  requestedBy?: number | null; standing?: boolean; lead?: boolean
}
export interface NamedVersion { number: number; name: string; by: number; at: number; artifactVersion?: number | null }
/** An agent's open suggestion: its text, named by a quote (Markdown for rich text), and what it becomes. */
export interface DocumentSuggestion { number: number; by: number; find: string; replace: string; before?: string | null; after?: string | null; at: number }
export interface DocumentInfo {
  source: DocumentSource; format: 'markdown' | 'code'; language: string | null
  versions: NamedVersion[]
  /** the agents a person let write directly in this document */
  writers: number[]
  /** agents' open suggestions */
  suggestions?: DocumentSuggestion[]
  /** a named version's text, when one was asked for */
  text?: string | null
}

const firstName = (id: number | null | undefined) => {
  const m = id != null ? memberById(id) : null
  return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : 'someone'
}
/** Where a document lives, for its byline: "In CoWork", "from report.md v3", "report.md · saved as v4" once it was saved as a version. */
export function sourceWords(s: DocumentSource | undefined, versions: NamedVersion[] = []): string {
  if (s?.kind === 'repository') return `${s.repository?.split('/').pop() ?? 'a repository'} · ${s.branch}`
  if (s?.kind !== 'artifact') return 'In CoWork'
  const file = s.path?.split('/').pop() ?? s.title ?? 'an artifact'
  const saved = [...versions].reverse().find(v => v.artifactVersion != null)
  return saved ? `${file} · saved as v${saved.artifactVersion}` : `from ${file} v${s.version}`
}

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
    const named = tab.version != null ? d?.versions.find(v => v.number === tab.version) : null
    return {
      title: c.title,
      by: firstName(named?.by ?? c.openedBy),
      byline: sourceWords(d?.source, d?.versions),
      agent: opener?.kind === 'agent' ? opener.handle : 'an agent',
      version: tab.version ?? 0,
      versions: [{ version: 0, label: 'Now · everyone writing' }, ...(d?.versions ?? []).slice().reverse()
        .map(v => ({ version: v.number, label: `v${v.number} · ${v.name} · by ${firstName(v.by)}` }))],
      body: DocumentView,
      props: { canvas: c, tab: `document:${c.id}`, threadId: place.threadId, named },
      link: canvasThreadLink(place.origin, place.channelId, place.threadId, c.id, tab.version),
      page: null,
      actions: [],
      menu: tab.version == null ? [
        { testid: 'document-authors', label: documentView.authors ? 'Hide who wrote what' : 'Show who wrote what', run: () => { documentView.authors = !documentView.authors } },
        // an agent a person let write directly here: taking it back makes it suggest again
        ...(d?.writers ?? []).map(a => ({ testid: 'document-stop-writer', label: `Stop ${memberById(a)?.handle ?? 'the agent'} writing directly`,
          run: async () => { await put(`/canvases/${c.id}/writers/${a}`, { allowed: false }); void loadCanvas(c.id, null, true) } })),
      ] : [],
      quote: { canvasId: c.id, version: tab.version ?? c.version },
    }
  },

  load(tab) { void loadCanvas(tab.id, tab.version) },

  /** 0 is "Now": the document being written */
  pickVersion(tab, version) { pickVersion(tab.id, version === 0 ? null : version, 'document') },
}
