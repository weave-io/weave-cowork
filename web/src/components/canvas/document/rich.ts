// The rich text editor's parts, kept out of the component so they're testable: the schema (prosemirror-markdown's, so a document reads and
// writes Markdown and the server's Markdown and Yjs conversions use the same node names), its keys and Markdown shortcuts, what a caret is
// doing in words ("in “Who pays what”"), and the caret back in view after a refused change is taken back.
import { schema, toMarkdown, fromMarkdown } from './markdown'
import type { Node } from 'prosemirror-model'
import { keymap } from 'prosemirror-keymap'
import { baseKeymap, chainCommands, exitCode, setBlockType, toggleMark } from 'prosemirror-commands'
import { liftListItem, sinkListItem, splitListItem, wrapInList } from 'prosemirror-schema-list'
import { inputRules, textblockTypeInputRule, wrappingInputRule } from 'prosemirror-inputrules'
import { TextSelection, Plugin as PMPlugin, type Command, type Plugin } from 'prosemirror-state'
import { addColumnAfter, addRowAfter, deleteColumn, deleteRow, deleteTable, goToNextCell, isInTable, tableEditing } from 'prosemirror-tables'
import { redo, undo } from 'y-prosemirror'
import { history, redo as draftRedo, undo as draftUndo } from 'prosemirror-history'
import type { SharedDocument } from '@/documents'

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
  /** a row below this one, the caret in its first cell */
  addRow: ((state, dispatch) => isInTable(state) && addRowAfter(state, tr => {
    const $at = tr.doc.resolve(tr.mapping.map(state.selection.from))
    let d = $at.depth
    while (d > 0 && $at.node(d).type !== n.table_row) d--
    if (d > 0) {
      // the new row's cells take their column's alignment (the header's), as a pipe table has it
      const rowStart = $at.after(d), header = $at.node(d - 1).firstChild
      let pos = rowStart + 1, i = 0
      tr.doc.nodeAt(rowStart)?.forEach(cell => {
        const align = header?.maybeChild(i)?.attrs.align ?? null
        if (align !== cell.attrs.align) tr.setNodeMarkup(pos, undefined, { ...cell.attrs, align })
        pos += cell.nodeSize; i++
      })
      tr.setSelection(TextSelection.create(tr.doc, rowStart + 2))
    }
    dispatch?.(tr.scrollIntoView())
  })) as Command,
  addColumn: addColumnAfter, deleteRow, deleteColumn, deleteTable,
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

/** The editor's keys and rules. A draft (suggesting mode: not the shared document) keeps its own undo history; the shared document's is Yjs's. */
export function editorPlugins(draft = false): Plugin[] {
  return [
    ...(draft ? [history()] : []),
    tableEditing(),
    inputRules({ rules: [
      textblockTypeInputRule(/^(#{1,3})\s$/, n.heading, match => ({ level: match[1].length })),
      wrappingInputRule(/^\s*([-+*])\s$/, n.bullet_list),
      wrappingInputRule(/^(\d+)\.\s$/, n.ordered_list, match => ({ order: +match[1] }), (match, node) => node.childCount + node.attrs.order === +match[1]),
      wrappingInputRule(/^\s*>\s$/, n.blockquote),
      textblockTypeInputRule(/^```$/, n.code_block),
    ] }),
    keymap({
      'Mod-z': draft ? draftUndo : undo, 'Mod-y': draft ? draftRedo : redo, 'Mod-Shift-z': draft ? draftRedo : redo,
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

/** When the document takes a refused change of this person's back out (a paste too big for one edit), the editor brings its caret back into
 *  view, as an undo does. y-prosemirror does it only while the editor has focus; this does it whether or not the person has moved on. */
export const caretBackInView = (shared: Pick<SharedDocument, 'onTakenBack'>): Plugin => new PMPlugin({
  view: view => ({ destroy: shared.onTakenBack(() => { if (!view.isDestroyed) view.dispatch(view.state.tr.scrollIntoView()) }) }),
})
