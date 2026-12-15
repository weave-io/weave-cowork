// A rich document's schema and its Markdown, apart from the editor so the fixtures script (web/scripts/document-fixtures.mjs) and the tests use
// exactly what the editor does: prosemirror-markdown's schema, parser and serializer, with tables added (prosemirror-tables' node names: table,
// table_row, table_header, table_cell, each cell holding inline text and its column's alignment). A GFM pipe table reads into those nodes and
// writes back as a pipe table. The server reads and writes the same (src/CoWork.Server/Canvas/DocumentText.cs).
import MarkdownIt from 'markdown-it'
import { schema as base, defaultMarkdownParser, defaultMarkdownSerializer, MarkdownParser, MarkdownSerializer, type MarkdownSerializerState } from 'prosemirror-markdown'
import { Schema, type Node } from 'prosemirror-model'
import { tableNodes } from 'prosemirror-tables'

type Align = 'left' | 'center' | 'right' | null

export const schema = new Schema({
  nodes: base.spec.nodes.append(tableNodes({
    tableGroup: 'block',
    cellContent: 'inline*',
    cellAttributes: {
      align: {
        default: null,
        getFromDOM: dom => (dom.style.textAlign || null) as Align,
        setDOMAttr: (value, attrs) => { if (value) attrs.style = `${attrs.style ?? ''}text-align: ${value};` },
      },
    },
  })),
  marks: base.spec.marks,
})

const alignOf = (style: string | null): Align => (/text-align:\s*(left|center|right)/.exec(style ?? '')?.[1] as Align) ?? null

/** CommonMark, as prosemirror-markdown reads it, with GFM's pipe tables. */
export const markdownParser = new MarkdownParser(schema, MarkdownIt('commonmark', { html: false }).enable('table'), {
  ...defaultMarkdownParser.tokens,
  table: { block: 'table' },
  thead: { ignore: true },
  tbody: { ignore: true },
  tr: { block: 'table_row' },
  th: { block: 'table_header', getAttrs: tok => ({ align: alignOf(tok.attrGet('style')) }) },
  td: { block: 'table_cell', getAttrs: tok => ({ align: alignOf(tok.attrGet('style')) }) },
})

/** One cell's text as a pipe table's cell: its inline Markdown on one line, its pipes escaped. */
function cellMarkdown(cell: Node): string {
  const text = markdownSerializer.serialize(schema.node('doc', null, [schema.node('paragraph', null, cell.content)]))
  return text.replace(/\n+/g, ' ').replace(/\|/g, '\\|').trim()
}
const rule = (a: Align) => a === 'center' ? ':---:' : a === 'right' ? '---:' : a === 'left' ? ':---' : '---'

function table(state: MarkdownSerializerState, node: Node) {
  const rows: string[][] = []
  node.forEach(row => { const cells: string[] = []; row.forEach(cell => cells.push(cellMarkdown(cell))); rows.push(cells) })
  const width = Math.max(1, ...rows.map(r => r.length))
  const aligns: Align[] = []
  node.firstChild?.forEach(cell => aligns.push(cell.attrs.align as Align))
  const line = (cells: string[]) => `| ${Array.from({ length: width }, (_, i) => cells[i] ?? '').join(' | ')} |`
  // the first row is the header, whatever its cells are (a pipe table always has one)
  const lines = [line(rows[0] ?? []), `| ${Array.from({ length: width }, (_, i) => rule(aligns[i] ?? null)).join(' | ')} |`, ...rows.slice(1).map(line)]
  lines.forEach((l, i) => { state.write(l); if (i < lines.length - 1) state.ensureNewLine() })
  state.closeBlock(node)
}

export const markdownSerializer: MarkdownSerializer = new MarkdownSerializer({
  ...defaultMarkdownSerializer.nodes,
  // bullets as "-", as the server writes them (DocumentText.ToMarkdown), so a quote from either is found in the other
  bullet_list: (state, node) => state.renderList(node, '  ', () => '- '),
  table,
  table_row: () => { /* written by its table */ },
  table_header: () => { /* written by its table */ },
  table_cell: () => { /* written by its table */ },
}, defaultMarkdownSerializer.marks)

export const toMarkdown = (doc: Node) => markdownSerializer.serialize(doc)
export const fromMarkdown = (text: string) => markdownParser.parse(text)

/** A rich document's top-level blocks, each as Markdown. */
export const blocksOf = (doc: Node): string[] => {
  const out: string[] = []
  doc.forEach(block => out.push(toMarkdown(schema.node('doc', null, [block])).trim()))
  return out
}

/** What a person changed while suggesting, as a quoted change: from the first block that differs to the last, as Markdown before and after.
 *  A block only added is quoted with the block before it (or after it, at the start); when the quote is in the document more than once, the
 *  block before it says which. Null when nothing changed. */
export function changeBetween(before: Node, after: Node): { find: string; replace: string; before?: string } | null {
  const a = blocksOf(before), b = blocksOf(after)
  let p = 0
  while (p < a.length && p < b.length && a[p] === b[p]) p++
  let q = 0
  while (q < a.length - p && q < b.length - p && a[a.length - 1 - q] === b[b.length - 1 - q]) q++
  if (p === a.length && p === b.length) return null
  let find = a.slice(p, a.length - q).join('\n\n'), replace = b.slice(p, b.length - q).join('\n\n')
  let start = p
  if (!find) {
    if (p > 0) { find = a[p - 1]; replace = [a[p - 1], replace].filter(Boolean).join('\n\n'); start = p - 1 }
    else if (a.length > 0) { find = a[0]; replace = [replace, a[0]].filter(Boolean).join('\n\n') }
    else return null
  }
  const whole = a.join('\n\n')
  const twice = whole.indexOf(find) !== whole.lastIndexOf(find)
  return twice && start > 0 ? { find, replace, before: a[start - 1] } : { find, replace }
}
