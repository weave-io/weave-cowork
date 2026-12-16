import { ref } from 'vue'
import { threadPath } from './threads'

// Search helpers: the server marks matching words in a snippet with \u0002 … \u0003 (never HTML), and filters are words in the box.

export interface Segment { text: string; hit: boolean }

/** "a \u0002refund\u0003 drifts" → [{a }, {refund, hit}, { drifts}]. Rendered as text and <mark>, so nothing in a message is HTML. */
export function highlight(snippet: string): Segment[] {
  const out: Segment[] = []
  for (const [i, part] of plain(snippet).split(/[\u0002\u0003]/).entries()) if (part) out.push({ text: part, hit: i % 2 === 1 })
  return out
}

/** A snippet is cut from a message's markdown, so it reads as text without the markers: **bold**, *it*, __bold__, `code`, a heading's #s and a
 *  quote's >. A lone * or _ between words (2 * 3, snake_case) stays. */
export function plain(snippet: string): string {
  return snippet
    .replace(/\*\*|__|`/g, '')
    .replace(/(^|[\s(\u0002\u0003])\*(?=[^\s*])/g, '$1')
    .replace(/([^\s*])\*(?=$|[\s).,;:!?\u0002\u0003])/g, '$1')
    .replace(/(^|\n)\s*(#{1,6}|>)\s+/g, '$1')
}

const words = (q: string) => q.split(/\s+/).filter(Boolean)
const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()

/** Whether the box holds this filter (`in:#checkout-app`, `from:@reviewer`, `is:thread`), in any case. */
export const hasFilter = (q: string, filter: string) => words(q).some(w => same(w, filter))

/** A chip under the box: adds its filter to what's typed, or takes it out again. */
export function toggleFilter(q: string, filter: string): string {
  if (hasFilter(q, filter)) return words(q).filter(w => !same(w, filter)).join(' ')
  const t = q.trimEnd()
  return (t ? `${t} ${filter}` : filter) + ' '
}

/** Where a result opens: the channel at the post, or the thread with the reply in view. */
export function resultPath(r: { channelId: number; threadId?: number | null; postId: number }): string {
  return r.threadId ? `/c/${r.channelId}/t/${r.threadId}?post=${r.postId}` : `/c/${r.channelId}?post=${r.postId}`
}

/** What search finds that isn't a post: a document (by its latest named version) or an artifact (by its latest version that isn't redacted). */
export interface DocumentHit {
  kind: 'document' | 'artifact'; canvasId: number | null; artifactId: number | null; threadId: number; channelId: number; channelName: string
  authorId: number | null; at: number; title: string; snippet: string; version: { number: number; name: string | null } | null
}

/** Where a document or artifact opens: its thread's full view with it open beside the thread, as a copied link does (?canvas=, or ?a=). */
export function documentPath(d: Pick<DocumentHit, 'kind' | 'channelId' | 'threadId' | 'canvasId' | 'artifactId'>): string {
  return d.kind === 'artifact' ? `${threadPath(d.channelId, d.threadId)}?a=${d.artifactId}` : `${threadPath(d.channelId, d.threadId)}?canvas=${d.canvasId}`
}

/** Ctrl+K / ⌘K counts this up: an open Search view takes the focus. */
export const searchFocus = ref(0)
/** "⌘K" on a Mac, "Ctrl K" elsewhere. */
export const searchShortcut = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform) ? '⌘K' : 'Ctrl K'
