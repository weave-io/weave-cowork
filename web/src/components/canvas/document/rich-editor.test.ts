// @vitest-environment jsdom
import { describe, expect, it } from 'vitest'
import * as Y from 'yjs'
import { EditorState, TextSelection } from 'prosemirror-state'
import { EditorView } from 'prosemirror-view'
import { ySyncPlugin } from 'y-prosemirror'
import { SharedDocument, fromBase64, toBase64 } from '@/documents'
import { FRAGMENT, caretBackInView, editorPlugins, fromMarkdown, schema } from './rich'

// jsdom lays nothing out: no boxes for ProseMirror to measure
Range.prototype.getClientRects = () => ({ length: 0, item: () => null, [Symbol.iterator]: [][Symbol.iterator] }) as unknown as DOMRectList
Range.prototype.getBoundingClientRect = () => new DOMRect()

/** A browser's document whose server refuses any edit over `limit` bytes, in its words. */
async function aDocumentWhoseServerRefusesEditsOver(limit: number) {
  const server = new Y.Doc()
  const d = new SharedDocument(7, async (method, _canvas, update) => {
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1 }
    const bytes = fromBase64(update as string)
    if (bytes.length > limit) throw new Error(`An unexpected error occurred invoking 'Edit' on the server. HubException: One edit is at most ${limit} bytes; that one is ${bytes.length}.`)
    Y.applyUpdate(server, bytes)
    return undefined
  })
  await d.open()
  return d
}

/** ProseMirror on the document's shared rich text, as RichEditor shows it (without focus: jsdom gives it none); `scrolled` gathers every
 *  transaction of the editor's that asked to scroll its selection into view. */
function aRichEditorOn(d: SharedDocument) {
  const scrolled: number[] = []
  const view: EditorView = new EditorView(document.body, {
    state: EditorState.create({ schema, plugins: [ySyncPlugin(d.doc.getXmlFragment(FRAGMENT)), caretBackInView(d), ...editorPlugins()] }),
    dispatchTransaction(this: EditorView, tr) {
      this.updateState(this.state.apply(tr))
      if (tr.scrolledIntoView) scrolled.push(this.state.selection.from)
    },
  })
  return { view, scrolled }
}
/** Pastes `text` as paragraphs at the caret: one change, the caret after it, scrolled to. */
const paste = (view: EditorView, text: string) => view.dispatch(view.state.tr.replaceSelection(fromMarkdown(text).slice(0)).scrollIntoView())
/** Lets every answer from the server arrive. */
const answered = () => new Promise(done => setTimeout(done, 0))

describe('a rich document whose paste the server refuses', () => {
  it('brings the caret back into view where the paste was taken back, even once the editor has lost focus', async () => {
    const d = await aDocumentWhoseServerRefusesEditsOver(1000)
    const { view, scrolled } = aRichEditorOn(d)
    view.dispatch(view.state.tr.replaceWith(0, view.state.doc.content.size, fromMarkdown('# Split payments\n\nThe cent goes first.').content))
    await answered()
    view.dispatch(view.state.tr.setSelection(TextSelection.create(view.state.doc, view.state.doc.child(0).nodeSize - 1)))
    paste(view, Array.from({ length: 60 }, (_, i) => `A pasted paragraph of the log, ${i}.`).join('\n\n'))
    scrolled.length = 0
    await answered()
    expect(scrolled).toEqual([view.state.selection.from])
    view.destroy()
  })

  it('leaves the view where the paste ended when the server takes it', async () => {
    const d = await aDocumentWhoseServerRefusesEditsOver(100_000)
    const { view, scrolled } = aRichEditorOn(d)
    view.dispatch(view.state.tr.replaceWith(0, view.state.doc.content.size, fromMarkdown('# Split payments\n\nThe cent goes first.').content))
    await answered()
    view.dispatch(view.state.tr.setSelection(TextSelection.create(view.state.doc, view.state.doc.child(0).nodeSize - 1)))
    paste(view, Array.from({ length: 60 }, (_, i) => `A pasted paragraph of the log, ${i}.`).join('\n\n'))
    scrolled.length = 0
    await answered()
    expect(scrolled).toEqual([])
    view.destroy()
  })
})
