// An agent's suggestion in words, and where its quote is in the text people see. A suggestion names its text by a quote (Markdown, for rich
// text), never an offset: the words it changes are found again in what's on screen now. Pure, so testable.
import type { DocumentSuggestion } from '@/canvas/document-kind'

export interface ChangePart { kind: 'old' | 'new' | 'same'; text: string }

const short = (s: string, n = 140) => s.length > n ? `${s.slice(0, n)}…` : s

/** What a suggestion changes, as parts to show: the words that go (struck), the words that come, and the words they keep around them
 *  ("after “two cards.” adds “ Each card shows its share.”"). */
export function changeWords(s: Pick<DocumentSuggestion, 'find' | 'replace'>, markdown = false): ChangePart[] {
  const parts = words(s)
  // rich text: the words as they read, without Markdown's marks (a new list item's "- ", a heading's "## ")
  return markdown ? parts.map(p => ({ ...p, text: p.kind === 'same' && p.text === ' → ' ? p.text : plainOf(p.text).replace(/\s+/g, ' ').trim() })).filter(p => p.text) : parts
}

function words(s: Pick<DocumentSuggestion, 'find' | 'replace'>): ChangePart[] {
  const { find, replace } = s
  let p = 0
  while (p < find.length && p < replace.length && find[p] === replace[p]) p++
  let q = 0
  while (q < find.length - p && q < replace.length - p && find[find.length - 1 - q] === replace[replace.length - 1 - q]) q++
  const gone = find.slice(p, find.length - q), come = replace.slice(p, replace.length - q)
  const kept = (text: string): ChangePart[] => text.trim() ? [{ kind: 'same', text: short(text.trim(), 40) }] : []
  if (!gone && come) return [...kept(find.slice(0, p)), { kind: 'new', text: short(come) }, ...kept(find.slice(find.length - q))]
  if (gone && !come) return [{ kind: 'old', text: short(gone) }]
  return [{ kind: 'old', text: short(gone) }, { kind: 'same', text: ' → ' }, { kind: 'new', text: short(come) }]
}

/** The words a quote names, as they read on screen: Markdown's marks taken out (headings' #, list bullets, emphasis, code ticks, escapes). */
export function plainOf(markdown: string): string {
  return markdown
    .replace(/^\s{0,3}#{1,6}\s+/gm, '').replace(/^\s*(?:[-*+]|\d+\.)\s+/gm, '').replace(/^\s*>\s?/gm, '')
    .replace(/\*\*|__|(?<![\w*])[*_](?=\S)|(?<=\S)[*_](?![\w*])|`/g, '').replace(/\\([\\`*_{}[\]()#+\-.!>])/g, '$1')
}

/** Where a suggestion's quote is in `text` (a block's text, or the code: `markdown` false, quoted as it is), the one place it occurs; null when
 *  it isn't there once. */
export function placeOf(text: string, find: string, markdown = true): { from: number; to: number } | null {
  const words = markdown ? plainOf(find) : find
  if (!words.trim() || markdown && words.includes('\n')) return null
  const at = text.indexOf(words)
  if (at < 0 || text.indexOf(words, at + 1) >= 0) return null
  return { from: at, to: at + words.length }
}
