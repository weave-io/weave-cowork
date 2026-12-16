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
  // words replaced are whole words: what's kept stops at a space, so "newest" → "oldest" reads as that, not "new" → "old"
  if (p + q < find.length && p + q < replace.length) {
    while (p > 0 && /\S/.test(find[p - 1])) p--
    while (q > 0 && /\S/.test(find[find.length - q])) q--
  }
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

/** Where a quote is across a rich document's textblocks (their texts in order): within one block, or across consecutive ones (it ends the first,
 *  fills those between, starts the last), the one place it occurs; one range per block it covers, or null when it isn't there once. */
export function placesIn(blocks: string[], find: string): { block: number; from: number; to: number }[] | null {
  const lines = find.split(/\n+/).map(l => plainOf(l).trim()).filter(Boolean)
  if (lines.length === 0) return null
  if (lines.length === 1) {
    const found = blocks.flatMap((text, block) => { const at = placeOf(text, lines[0]); return at ? [{ block, ...at }] : [] })
    const anywhere = blocks.reduce((n, text) => n + (text.includes(lines[0]) ? text.split(lines[0]).length - 1 : 0), 0)
    return found.length === 1 && anywhere === 1 ? found : null
  }
  const matches: { block: number; from: number; to: number }[][] = []
  for (let i = 0; i + lines.length <= blocks.length; i++) {
    const first = blocks[i], last = blocks[i + lines.length - 1]
    if (!first.trimEnd().endsWith(lines[0]) || !last.trimStart().startsWith(lines[lines.length - 1])) continue
    if (lines.slice(1, -1).some((l, k) => blocks[i + 1 + k].trim() !== l)) continue
    const start = first.trimEnd().length - lines[0].length, end = last.length - last.trimStart().length + lines[lines.length - 1].length
    matches.push(lines.map((l, k) => k === 0 ? { block: i, from: start, to: first.trimEnd().length }
      : k === lines.length - 1 ? { block: i + k, from: 0, to: end } : { block: i + k, from: 0, to: blocks[i + k].length }))
  }
  return matches.length === 1 ? matches[0] : null
}
