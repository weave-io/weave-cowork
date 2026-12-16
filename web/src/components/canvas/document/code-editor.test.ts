// @vitest-environment jsdom
import { describe, expect, it } from 'vitest'
import * as Y from 'yjs'
import { EditorState, EditorSelection } from '@codemirror/state'
import { EditorView } from '@codemirror/view'
import { yCollab } from 'y-codemirror.next'
import { Awareness } from 'y-protocols/awareness'
import { SharedDocument, fromBase64, toBase64 } from '@/documents'
import { CODE_TEXT, caretBackInView } from './code'

// jsdom lays nothing out, and has no text ranges' boxes for CodeMirror to measure
Range.prototype.getClientRects = () => ({ length: 0, item: () => null, [Symbol.iterator]: [][Symbol.iterator] }) as unknown as DOMRectList
Range.prototype.getBoundingClientRect = () => new DOMRect()

/** A browser's code document whose server refuses any edit over `limit` bytes, in its words. */
async function aCodeDocumentWhoseServerRefusesEditsOver(limit: number) {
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

/** CodeMirror on the document's shared text, as CodeEditor shows it; `scrolled` gathers every transaction of the editor's that asked to scroll
 *  its selection into view. */
function aCodeEditorOn(d: SharedDocument) {
  const text = d.doc.getText(CODE_TEXT)
  const scrolled: number[] = []
  const view = new EditorView({
    parent: document.body,
    state: EditorState.create({
      doc: text.toString(),
      extensions: [
        yCollab(text, new Awareness(d.doc)), caretBackInView(d),
        EditorView.updateListener.of(u => { for (const tr of u.transactions) if (tr.scrollIntoView) scrolled.push(u.state.selection.main.head) }),
      ],
    }),
  })
  return { view, scrolled }
}
/** Pastes `text` at the caret, as the editor takes a paste: one change, the caret after it, scrolled to. */
const paste = (view: EditorView, text: string) => {
  const at = view.state.selection.main.head
  view.dispatch({ changes: { from: at, insert: text }, selection: EditorSelection.cursor(at + text.length), scrollIntoView: true, userEvent: 'input.paste' })
}
/** Lets every answer from the server arrive. */
const answered = () => new Promise(done => setTimeout(done, 0))

describe('a code document whose paste the server refuses', () => {
  it('brings the caret back into view where the paste was taken back, as an undo does', async () => {
    const d = await aCodeDocumentWhoseServerRefusesEditsOver(1000)
    d.doc.getText(CODE_TEXT).insert(0, 'export function split(total: number) {\n  return [total]\n}\n')
    await answered()
    const { view, scrolled } = aCodeEditorOn(d)
    view.dispatch({ selection: EditorSelection.cursor(view.state.doc.line(2).to) })
    paste(view, '\n// a pasted log line'.repeat(100))
    scrolled.length = 0
    await answered()
    expect(scrolled).toEqual([view.state.doc.line(2).to])
    view.destroy()
  })

  it('leaves the view where the paste ended when the server takes it', async () => {
    const d = await aCodeDocumentWhoseServerRefusesEditsOver(100_000)
    d.doc.getText(CODE_TEXT).insert(0, 'export function split(total: number) {\n  return [total]\n}\n')
    await answered()
    const { view, scrolled } = aCodeEditorOn(d)
    view.dispatch({ selection: EditorSelection.cursor(view.state.doc.line(2).to) })
    paste(view, '\n// a pasted log line'.repeat(100))
    scrolled.length = 0
    await answered()
    expect(scrolled).toEqual([])
    view.destroy()
  })
})
