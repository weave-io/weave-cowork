// "Show who wrote what" (writing together, slice 1): every character in a Yjs document carries the client that wrote it, and the server says
// which member each client was (a client id is handed out each time someone opens the document, and recorded with their edits). Here: the
// runs of text by client, in a code document's text, and as ProseMirror positions in a rich one. Uses Yjs's item list (its _start/right
// links), the same walk Yjs's own toDelta makes.
import * as Y from 'yjs'
import type { Node as PMNode } from 'prosemirror-model'

export interface Run { index: number; length: number; client: number }

interface Item { right: Item | null; deleted: boolean; countable: boolean; length: number; id: { client: number } }

/** The runs of visible text in a Y.Text (or one of a rich document's Y.XmlTexts), each by the client that wrote it. */
export function runsOf(t: Y.Text | Y.XmlText): Run[] {
  const out: Run[] = []
  let index = 0
  for (let item = (t as unknown as { _start: Item | null })._start; item; item = item.right) {
    if (item.deleted || !item.countable) continue
    const last = out[out.length - 1]
    if (last && last.client === item.id.client && last.index + last.length === index) last.length += item.length
    else out.push({ index, length: item.length, client: item.id.client })
    index += item.length
  }
  return out
}

/** The runs of a rich document as ProseMirror positions: each textblock found through y-prosemirror's mapping (Y type → ProseMirror node),
 *  its Y.XmlTexts' runs offset by where they start in it (an inline node, a hard break or an image, is one position). */
export function richRuns(doc: PMNode, mapping: Map<unknown, PMNode | PMNode[]>): { from: number; to: number; client: number }[] {
  const yOf = new Map<PMNode, Y.XmlElement>()
  mapping.forEach((node, type) => { if (type instanceof Y.XmlElement && !Array.isArray(node)) yOf.set(node, type) })
  const out: { from: number; to: number; client: number }[] = []
  doc.descendants((node, pos) => {
    if (!node.isTextblock) return true
    const el = yOf.get(node)
    if (!el) return false
    let offset = pos + 1
    for (const child of el.toArray()) {
      if (child instanceof Y.XmlText) {
        for (const r of runsOf(child)) out.push({ from: offset + r.index, to: offset + r.index + r.length, client: r.client })
        offset += child.length
      } else offset += 1
    }
    return false
  })
  return out
}
