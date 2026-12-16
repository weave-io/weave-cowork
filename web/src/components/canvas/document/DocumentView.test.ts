// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import * as Y from 'yjs'
import DocumentView from './DocumentView.vue'
import { connectDocuments, documentsReconnected, holdDocument, releaseDocument, SAYS_SAVING_AFTER, toBase64 } from '@/documents'
import type { CanvasData } from '@/canvases'
import { CODE_TEXT } from './code'

// jsdom lays nothing out, and has no text ranges' boxes for CodeMirror to measure
Range.prototype.getClientRects = () => ({ length: 0, item: () => null, [Symbol.iterator]: [][Symbol.iterator] }) as unknown as DOMRectList
Range.prototype.getBoundingClientRect = () => new DOMRect()

// Rosa writes in split.ts (canvas 7) in her thread (40). The hub can go away (the server restarted) and come back while she types: whatever the
// reconnect does, the editor she is typing in stays, so what she types next still goes into it.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; document.body.innerHTML = ''; vi.useRealTimers() })

const splitTs: CanvasData = {
  id: 7, kind: 'document', threadId: 40, channelId: 9, title: 'split.ts', key: null, input: null, state: null, version: 1, latest: 1, status: 'open',
  openedBy: 2, behalf: null, by: 2, at: 0, versions: [], can: { write: true }, shared: true, frame: null, postId: null,
  document: { source: { kind: 'cowork' }, format: 'code', language: 'typescript', versions: [], writers: [] },
}

/** A hub whose server has split.ts's first line; it can go away (every call fails as SignalR's do when it isn't live) and come back, and when
 *  it's back its answer to OpenDocument waits until `answer()` (a server that just restarted, loading a big document). */
function aHub() {
  const server = new Y.Doc()
  server.getText(CODE_TEXT).insert(0, 'export function split(total: number, first: number) {\n')
  let live = true, pending: (() => void) | null = null
  const hub = {
    away() { live = false },
    back() { live = true },
    answer() { pending?.(); pending = null },
    invoke: async (method: string) => {
      if (!live) throw new Error('Cannot send data if the connection is not in the \'Connected\' State.')
      if (method !== 'OpenDocument') return undefined
      const state = { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1 }
      if (hub.opened++ === 0) return state                       // the first open answers at once
      return new Promise(resolve => { pending = () => resolve(state) })
    },
    opened: 0,
  }
  return hub
}

async function rosasCodeDocument(hub: ReturnType<typeof aHub>) {
  connectDocuments(hub.invoke)
  const shared = holdDocument(7)                       // held here too, so the first open has answered before the view mounts
  await vi.waitFor(() => expect(shared.ready).toBe(true))
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(DocumentView, { canvas: splitTs, tab: 'document:7', threadId: 40, earlier: null }); app.mount(host)
  await nextTick()
  releaseDocument(7)
  return shared
}

const editor = () => document.querySelector('[data-testid=document-code]')

describe('a document while the hub reconnects', () => {
  test('keeps the editor someone is typing in while the reconnect waits for the server', async () => {
    const hub = aHub()
    const shared = await rosasCodeDocument(hub)
    const typingIn = editor()
    vi.useFakeTimers()
    hub.away()
    shared.doc.getText(CODE_TEXT).insert(0, '// after')         // Rosa types while the server is away: "Saving…" once it has waited a second
    await vi.advanceTimersByTimeAsync(0)
    hub.back()
    documentsReconnected()                                        // the hub is back; the server hasn't answered OpenDocument yet

    await vi.advanceTimersByTimeAsync(SAYS_SAVING_AFTER)
    await nextTick()

    expect(editor()).toBe(typingIn)
    hub.answer()
  })

  test('says "Saving…" under it while the reconnect waits for the server, for what was typed while it was away', async () => {
    const hub = aHub()
    const shared = await rosasCodeDocument(hub)
    vi.useFakeTimers()
    hub.away()
    shared.doc.getText(CODE_TEXT).insert(0, '// after')
    await vi.advanceTimersByTimeAsync(0)
    hub.back()
    documentsReconnected()

    await vi.advanceTimersByTimeAsync(SAYS_SAVING_AFTER)
    await nextTick()

    expect(document.querySelector('[data-testid=document-saving]')?.textContent).toBe('Saving…')
    hub.answer()
  })
})

describe('a document opening', () => {
  test('shows no editor until the server has answered with what is written', async () => {
    const hub = aHub()
    hub.opened = 1                                                // the server is slow to answer this first open
    connectDocuments(hub.invoke)
    const host = document.createElement('div'); document.body.append(host)
    app = createApp(DocumentView, { canvas: splitTs, tab: 'document:7', threadId: 40, earlier: null }); app.mount(host)
    await nextTick()

    expect(editor()).toBeNull()
    hub.answer()
  })
})
