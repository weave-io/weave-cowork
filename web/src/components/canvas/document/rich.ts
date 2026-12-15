// The rich text editor's parts, kept out of the component so they're testable: the schema (prosemirror-markdown's, so a document reads and
// writes Markdown and the server's Markdown and Yjs conversions use the same node names), its keys and Markdown shortcuts, and what a caret is
// doing in words ("in “Who pays what”").
import { schema, defaultMarkdownParser, defaultMarkdownSerializer } from 'prosemirror-markdown'
import type { Node } from 'prosemirror-model'
import { keymap } from 'prosemirror-keymap'
import { baseKeymap, chainCommands, exitCode, setBlockType, toggleMark } from 'prosemirror-commands'
import { liftListItem, sinkListItem, splitListItem, wrapInList } from 'prosemirror-schema-list'
import { inputRules, textblockTypeInputRule, wrappingInputRule } from 'prosemirror-inputrules'
import type { Command, Plugin } from 'prosemirror-state'
import { redo, undo } from 'y-prosemirror'

export { schema }
export const FRAGMENT = 'prosemirror'
export const toMarkdown = (doc: Node) => defaultMarkdownSerializer.serialize(doc)
export const fromMarkdown = (text: string) => defaultMarkdownParser.parse(text)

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
  link: (href: string | null): Command => (state, dispatch) => {
    const { from, to, empty } = state.selection
    if (empty) return false
    if (!dispatch) return true
    dispatch(href ? state.tr.addMark(from, to, m.link.create({ href })) : state.tr.removeMark(from, to, m.link))
    return true
  },
}

export function editorPlugins(): Plugin[] {
  return [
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
      Enter: splitListItem(n.list_item), 'Mod-[': liftListItem(n.list_item), 'Mod-]': sinkListItem(n.list_item),
      Tab: sinkListItem(n.list_item), 'Shift-Tab': liftListItem(n.list_item),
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
