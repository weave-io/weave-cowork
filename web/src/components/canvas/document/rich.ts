// The rich text editor's parts, kept out of the component so they're testable: the schema (prosemirror-markdown's, so a document reads and
// writes Markdown and the server's Markdown and Yjs conversions use the same node names), its keys and Markdown shortcuts, and what a caret is
// doing in words ("in “Who pays what”").
import { schema, toMarkdown, fromMarkdown } from './markdown'
import type { Node } from 'prosemirror-model'
import { keymap } from 'prosemirror-keymap'
import { baseKeymap, chainCommands, exitCode, setBlockType, toggleMark } from 'prosemirror-commands'
import { liftListItem, sinkListItem, splitListItem, wrapInList } from 'prosemirror-schema-list'
import { inputRules, textblockTypeInputRule, wrappingInputRule } from 'prosemirror-inputrules'
import { TextSelection, type Command, type Plugin } from 'prosemirror-state'
import { addColumnAfter, addRowAfter, deleteColumn, deleteRow, deleteTable, goToNextCell, isInTable, tableEditing } from 'prosemirror-tables'
import { redo, undo } from 'y-prosemirror'

export { schema, toMarkdown, fromMarkdown }
export const FRAGMENT = 'prosemirror'

const n = schema.nodes, m = schema.marks
const hardBreak: Command = chainCommands(exitCode, (state, dispatch) => { dispatch?.(state.tr.replaceSelectionWith(n.hard_break.create()).scrollIntoView()); return true })

export const commands = {
  bold: toggleMark(m.strong),
  italic: toggleMark(m.em),
  code: toggleMark(m.code),
  heading: (level: number): Command => setBlockType(n.heading, { level }),
  paragraph: setBlockType(n.paragraph) as Command,
  bulletList: wrapInList(n.bullet_list),
  orderedList: wrapInList(n.ordered_list),
  /** a table of two columns, a header row and one row, the caret in its first header cell */
  insertTable: ((state, dispatch) => {
    const cell = (type: typeof n.table_cell) => type.create()
    const table = n.table.create(null, [
      n.table_row.create(null, [cell(n.table_header), cell(n.table_header)]),
      n.table_row.create(null, [cell(n.table_cell), cell(n.table_cell)]),
    ])
    if (!dispatch) return true
    const tr = state.tr.replaceSelectionWith(table)
    const at = tr.mapping.map(state.selection.from, -1)
    let first = -1
    tr.doc.nodesBetween(Math.max(0, at - 1), Math.min(tr.doc.content.size, at + table.nodeSize + 1), (node, pos) => { if (first < 0 && node.type === n.table_header) first = pos + 1 })
    if (first >= 0) tr.setSelection(TextSelection.create(tr.doc, first))
    dispatch(tr.scrollIntoView())
    return true
  }) as Command,
  addRow: addRowAfter, addColumn: addColumnAfter, deleteRow, deleteColumn, deleteTable,
  link: (href: string | null): Command => (state, dispatch) => {
    const { from, to, empty } = state.selection
    if (empty) return false
    if (!dispatch) return true
    dispatch(href ? state.tr.addMark(from, to, m.link.create({ href })) : state.tr.removeMark(from, to, m.link))
    return true
  },
}

/** Whether the caret is in a table (its row and column buttons show). */
export const inTable = isInTable

// in a table a cell is one line: Enter goes to the next cell, as Tab does (after the last one, a new row)
const enterInTable: Command = (state, dispatch) => isInTable(state) ? goToNextCell(1)(state, dispatch) || true : false

export function editorPlugins(): Plugin[] {
  return [
    tableEditing(),
    inputRules({ rules: [
      textblockTypeInputRule(/^(#{1,3})\s$/, n.heading, match => ({ level: match[1].length })),
      wrappingInputRule(/^\s*([-+*])\s$/, n.bullet_list),
      wrappingInputRule(/^(\d+)\.\s$/, n.ordered_list, match => ({ order: +match[1] }), (match, node) => node.childCount + node.attrs.order === +match[1]),
      wrappingInputRule(/^\s*>\s$/, n.blockquote),
      textblockTypeInputRule(/^```$/, n.code_block),
    ] }),
    keymap({
      'Mod-z': undo, 'Mod-y': redo, 'Mod-Shift-z': redo,
      'Mod-b': commands.bold, 'Mod-i': commands.italic, 'Mod-`': commands.code,
      'Shift-Enter': hardBreak,
      Enter: chainCommands(enterInTable, splitListItem(n.list_item)), 'Mod-[': liftListItem(n.list_item), 'Mod-]': sinkListItem(n.list_item),
      Tab: chainCommands(goToNextCell(1), sinkListItem(n.list_item)), 'Shift-Tab': chainCommands(goToNextCell(-1), liftListItem(n.list_item)),
    }),
    keymap(baseKeymap),
  ]
}

/** The heading a position is under (the nearest one before it at the top level), if any. */
export function headingAt(doc: Node, pos: number): string | null {
  let found: string | null = null
  doc.forEach((child, offset) => { if (offset <= pos && child.type === n.heading) found = child.textContent.trim() || found })
  return found
}

/** What someone at `pos` is doing, in words for a face's tooltip and the follow bar. */
export function doingAt(doc: Node, pos: number, typing: boolean, agent = false, title?: string): string {
  const h = headingAt(doc, pos)
  const verb = typing ? (agent ? 'writing in' : 'typing in') : 'in'
  return h ? `${verb} “${h}”` : title ? `${verb} ${title}` : typing ? (agent ? 'writing' : 'typing') : 'reading'
}
