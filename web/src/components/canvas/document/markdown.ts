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
  table,
  table_row: () => { /* written by its table */ },
  table_header: () => { /* written by its table */ },
  table_cell: () => { /* written by its table */ },
}, defaultMarkdownSerializer.marks)

export const toMarkdown = (doc: Node) => markdownSerializer.serialize(doc)
export const fromMarkdown = (text: string) => markdownParser.parse(text)
