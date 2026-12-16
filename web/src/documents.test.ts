import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import * as Y from 'yjs'
import { SharedDocument, fromBase64, toBase64 } from './documents'
import { localAwareness, mirrorCarets, caretKey } from './components/canvas/document/awareness'
import { doingAt, fromMarkdown, toMarkdown } from './components/canvas/document/rich'
import { languageOfFile, lineLabel } from './components/canvas/document/code'
import { sourceWords } from './canvas/document-source'

/** A hub that keeps one merged document, as the server does, and relays each browser's change to the others at once. */
function aHub() {
  const server = new Y.Doc()
  const browsers: SharedDocument[] = []
  const invoke = (from: () => SharedDocument) => async (method: string, _canvas: unknown, update?: unknown) => {
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1 }
    if (method === 'Edit') {
      Y.applyUpdate(server, fromBase64(update as string))
      for (const b of browsers) if (b !== from()) b.remote(update as string)
    }
    return undefined
  }
  return {
    server,
    async browser() { let me: SharedDocument; const d = new SharedDocument(7, invoke(() => me)); me = d; browsers.push(d); await d.open(); return d },
  }
}

describe('shared state', () => {
  it('a change in one browser reaches another at once', async () => {
    const hub = aHub()
    const rosa = await hub.browser(), sam = await hub.browser()
    rosa.doc.getText('code').insert(0, 'export const split = 2')
    await Promise.resolve()
    expect(sam.doc.getText('code').toString()).toBe('export const split = 2')
  })

  it('a browser that opens later gets everything written so far', async () => {
    const hub = aHub()
    const rosa = await hub.browser()
    rosa.doc.getText('code').insert(0, 'const a = 1')
    await Promise.resolve()
    const sam = await hub.browser()
    expect(sam.doc.getText('code').toString()).toBe('const a = 1')
  })

  it('two people typing at the same moment both keep what they typed', async () => {
    const hub = aHub()
    const rosa = await hub.browser(), sam = await hub.browser()
    rosa.doc.getText('code').insert(0, 'Rosa ')
    sam.doc.getText('code').insert(0, 'Sam ')
    await Promise.resolve(); await Promise.resolve()
    expect([rosa.doc.getText('code').toString(), sam.doc.getText('code').toString()].every(t => t.includes('Rosa') && t.includes('Sam'))).toBe(true)
  })

  it('what is typed before the server answers goes out once it has', async () => {
    const hub = aHub()
    const sam = await hub.browser()
    const sent: string[] = []
    const rosa = new SharedDocument(7, async (method, _c, update) => {
      if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(hub.server)), version: 1 }
      sent.push(update as string); sam.remote(update as string); return undefined
    })
    rosa.doc.getText('code').insert(0, 'early')
    await rosa.open()
    expect([sent.length, sam.doc.getText('code').toString()]).toEqual([1, 'early'])
  })
})

/** A browser's document on a server that takes each change `after` ms after it's sent, or never. */
async function aDocumentOnAServerThatAnswersIn(after: number | 'never') {
  const d = new SharedDocument(7, async (method) => {
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(new Y.Doc())), version: 1 }
    await new Promise(done => { if (after !== 'never') setTimeout(done, after) })
    return undefined
  })
  await d.open()
  return d
}
/** Someone typing `keys` keys into it, one every `every` ms. */
async function typing(d: SharedDocument, keys: number, every: number) {
  for (let i = 0; i < keys; i++) { d.doc.getText('code').insert(i, 'x'); await vi.advanceTimersByTimeAsync(every) }
}
/** Someone else's keys arriving from the server, one every `every` ms. */
async function someoneElseTyping(d: SharedDocument, keys: number, every: number) {
  const theirs = new Y.Doc()
  theirs.on('update', (u: Uint8Array) => d.remote(toBase64(u), 3, [theirs.clientID]))
  for (let i = 0; i < keys; i++) { theirs.getText('code').insert(i, 'y'); await vi.advanceTimersByTimeAsync(every) }
}
/** Every save status the document shows from now on, in order, each change once ("Saved" is false, "Saving…" true). */
function statusesShown(d: SharedDocument) {
  const shown = [d.saving]
  d.onChange(() => { if (shown.at(-1) !== d.saving) shown.push(d.saving) })
  return shown
}

/** A browser's document whose app hub can be cut and brought back: while it's cut, Edit fails in the browser at once, as SignalR's does while it
 *  reconnects; every change the server took is in `taken`, and once it `refuses`, it refuses every change. */
async function aDocumentWhoseHubCanBeCut() {
  const hub = { live: true, refuses: false, taken: [] as string[] }
  const server = new Y.Doc()
  const d = new SharedDocument(7, async (method, _canvas, update) => {
    if (!hub.live) throw new Error('Cannot send data if the connection is not in the \'Connected\' State.')
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1 }
    if (hub.refuses) throw new Error('An unexpected error occurred invoking \'Edit\' on the server. HubException: "Split payments" is closed, so it can\'t change.')
    Y.applyUpdate(server, fromBase64(update as string))
    hub.taken.push(update as string)
    return undefined
  })
  await d.open()
  return { d, hub }
}
/** A browser's document whose Edit fails `after` ms after it's sent, with `error`. */
async function aDocumentWhoseEditsFailIn(after: number, error: string) {
  const d = new SharedDocument(7, async (method) => {
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(new Y.Doc())), version: 1 }
    await new Promise(done => setTimeout(done, after))
    throw new Error(error)
  })
  await d.open()
  return d
}

describe('the save status under a document', () => {
  beforeEach(() => { vi.useFakeTimers() })
  afterEach(() => { vi.useRealTimers() })

  it('stays "Saved" while someone types and the server takes each key at once', async () => {
    const d = await aDocumentOnAServerThatAnswersIn(15)
    const shown = statusesShown(d)
    await typing(d, 40, 60)
    expect(shown).toEqual([false])
  })

  it('stays "Saved" while someone types faster than the server answers, as long as each key is taken within a second', async () => {
    const d = await aDocumentOnAServerThatAnswersIn(300)
    const shown = statusesShown(d)
    await typing(d, 60, 40)
    await vi.advanceTimersByTimeAsync(1000)
    expect(shown).toEqual([false])
  })

  it('stays "Saved" while someone else types', async () => {
    const d = await aDocumentOnAServerThatAnswersIn(15)
    const shown = statusesShown(d)
    await someoneElseTyping(d, 40, 60)
    expect(shown).toEqual([false])
  })

  it('says "Saving…" once a change has waited a second for the server', async () => {
    const d = await aDocumentOnAServerThatAnswersIn('never')
    await typing(d, 1, 1000)
    expect(d.saving).toBe(true)
  })

  it('doesn\'t say "Saving…" before a change has waited a second', async () => {
    const d = await aDocumentOnAServerThatAnswersIn('never')
    await typing(d, 1, 999)
    expect(d.saving).toBe(false)
  })

  it('goes back to "Saved" once the server has taken everything', async () => {
    const d = await aDocumentOnAServerThatAnswersIn(2500)
    const shown = statusesShown(d)
    await typing(d, 1, 3000)
    expect(shown).toEqual([false, true, false])
  })

  it('says "Saving…" when a change couldn\'t go because the hub is away', async () => {
    const { d, hub } = await aDocumentWhoseHubCanBeCut()
    hub.live = false
    await typing(d, 1, 1000)
    expect(d.saving).toBe(true)
  })

  it('says "Saving…" when the connection drops while a change is on its way', async () => {
    const d = await aDocumentWhoseEditsFailIn(200, 'Invocation canceled due to the underlying connection being closed.')
    await typing(d, 1, 1000)
    expect(d.saving).toBe(true)
  })

  it('says nothing about the connection under a document when it drops while a change is on its way', async () => {
    const d = await aDocumentWhoseEditsFailIn(200, 'WebSocket closed with status code: 1006 ().')
    await typing(d, 1, 1000)
    expect(d.error).toBeNull()
  })

  it('goes back to "Saved" once the reconnect has sent the server everything typed while the hub was away', async () => {
    const { d, hub } = await aDocumentWhoseHubCanBeCut()
    hub.live = false
    await typing(d, 3, 1000)
    hub.live = true
    await d.reconnected()
    await vi.advanceTimersByTimeAsync(0)
    expect(d.saving).toBe(false)
  })

  it('stays "Saving…" when the hub comes back but the reconnect hasn\'t sent everything yet', async () => {
    const { d, hub } = await aDocumentWhoseHubCanBeCut()
    hub.live = false
    await typing(d, 3, 1000)
    hub.live = true
    await typing(d, 1, 1000)
    expect(d.saving).toBe(true)
  })

  it('says why, not "Saving…", when the server refuses a change', async () => {
    const d = await aDocumentWhoseEditsFailIn(15, 'An unexpected error occurred invoking \'Edit\' on the server. HubException: "Split payments" is closed, so it can\'t change.')
    await typing(d, 1, 1000)
    expect([d.saving, d.error]).toEqual([false, '"Split payments" is closed, so it can\'t change.'])
  })

  it('says why when the server refuses a change for being too big', async () => {
    const d = await aDocumentWhoseEditsFailIn(15, 'An unexpected error occurred invoking \'Edit\' on the server. HubException: One edit is at most 256 KB; that one is 300 KB.')
    await typing(d, 1, 1000)
    expect(d.error).toBe('One edit is at most 256 KB; that one is 300 KB.')
  })

  it('says why when the server refuses a change because the document is full', async () => {
    const d = await aDocumentWhoseEditsFailIn(15, 'An unexpected error occurred invoking \'Edit\' on the server. HubException: A document holds at most 4 MB.')
    await typing(d, 1, 1000)
    expect(d.error).toBe('A document holds at most 4 MB.')
  })

  it('says the server couldn\'t save a change when the server fails without saying why', async () => {
    const d = await aDocumentWhoseEditsFailIn(15, 'An unexpected error occurred invoking \'Edit\' on the server.')
    await typing(d, 1, 1000)
    expect(d.error).toBe('The server couldn\'t save that change.')
  })
})

/** A hub like {@link aHub} whose server refuses an edit over `limit` bytes, as the server does over 256 KB, with its words. */
function aHubThatRefusesEditsOver(limit: number) {
  const server = new Y.Doc()
  const browsers: SharedDocument[] = []
  const refused: string[] = []
  const invoke = (from: () => SharedDocument) => async (method: string, _canvas: unknown, update?: unknown) => {
    if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1 }
    const bytes = fromBase64(update as string)
    if (bytes.length > limit) {
      refused.push(update as string)
      throw new Error(`An unexpected error occurred invoking 'Edit' on the server. HubException: One edit is at most ${limit} bytes; that one is ${bytes.length}.`)
    }
    Y.applyUpdate(server, bytes)
    for (const b of browsers) if (b !== from()) b.remote(update as string)
    return undefined
  }
  return {
    server, refused,
    async browser() { let me: SharedDocument; const d = new SharedDocument(7, invoke(() => me)); me = d; browsers.push(d); await d.open(); return d },
  }
}
const aBigPaste = '// a pasted log line\n'.repeat(100)
/** Lets every answer from the hub arrive. */
const answered = () => new Promise(done => setTimeout(done, 0))

describe('a change the server refuses', () => {
  it('is taken back out of the document in the browser that made it', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    rosa.doc.getText('code').insert(0, 'export const split = 2\n')
    await answered()
    rosa.doc.getText('code').insert(23, aBigPaste)
    await answered()
    expect(rosa.doc.getText('code').toString()).toBe('export const split = 2\n')
  })

  it('gives back the text it replaced', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    const code = rosa.doc.getText('code')
    code.insert(0, 'export const split = 2\n')
    await answered()
    rosa.doc.transact(() => { code.delete(0, 23); code.insert(0, aBigPaste) })
    await answered()
    expect(code.toString()).toBe('export const split = 2\n')
  })

  it('leaves the browser with what the server has', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    const code = rosa.doc.getText('code')
    code.insert(0, 'export const split = 2\n')
    await answered()
    rosa.doc.transact(() => { code.delete(13, 5); code.insert(13, aBigPaste) })
    await answered()
    expect(code.toString()).toBe(hub.server.getText('code').toString())
  })

  it('leaves everyone who sees the document with the same text', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser(), sam = await hub.browser()
    const code = rosa.doc.getText('code')
    code.insert(0, 'export const split = 2\n')
    await answered()
    rosa.doc.transact(() => { code.delete(13, 5); code.insert(13, aBigPaste) })
    await answered()
    expect(sam.doc.getText('code').toString()).toBe(code.toString())
  })

  it('is taken back when the server refuses every change, as for a closed document', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    const code = rosa.doc.getText('code')
    code.insert(0, 'export const split = 2\n')
    await answered()
    const closed = new SharedDocument(7, async (method) => {
      if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(hub.server)), version: 1 }
      throw new Error('An unexpected error occurred invoking \'Edit\' on the server. HubException: "Split payments" is closed, so it can\'t change.')
    })
    await closed.open()
    closed.doc.getText('code').delete(0, 7)
    await answered()
    expect(closed.doc.getText('code').toString()).toBe('export const split = 2\n')
  })

  it('typed while the hub was away is taken back when the server refuses it once the hub is back', async () => {
    const { d, hub } = await aDocumentWhoseHubCanBeCut()
    d.doc.getText('code').insert(0, 'kept')
    await answered()
    hub.live = false
    d.doc.getText('code').insert(4, ' and refused')
    await answered()
    hub.refuses = true
    hub.live = true
    await d.reconnected()
    await answered()
    expect(d.doc.getText('code').toString()).toBe('kept')
  })

  it('doesn\'t hold up what the same person types after it', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser(), sam = await hub.browser()
    rosa.doc.getText('code').insert(0, aBigPaste)
    await answered()
    rosa.doc.getText('code').insert(0, 'ok')
    await answered()
    expect(sam.doc.getText('code').toString()).toBe('ok')
  })

  it('isn\'t sent again by a reconnect', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    rosa.doc.getText('code').insert(0, aBigPaste)
    await answered()
    await rosa.reconnected()
    await answered()
    expect(hub.refused.length).toBe(1)
  })

  it('a reconnect sends only what the server doesn\'t have, so a document bigger than one edit still reconnects', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    for (let i = 0; i < 20; i++) { rosa.doc.getText('code').insert(0, 'const a = 1\n'.repeat(8)); await answered() }
    await rosa.reconnected()
    await answered()
    expect(hub.refused.length).toBe(0)
  })

  it('keeps saying why while what the browser sends to put it right is taken', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    rosa.doc.getText('code').insert(0, aBigPaste)
    await answered()
    expect(rosa.error).toMatch(/^One edit is at most 1000 bytes; that one is \d+\.$/)
  })

  it('stops saying why once the person\'s next change is taken', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser()
    rosa.doc.getText('code').insert(0, aBigPaste)
    await answered()
    rosa.doc.getText('code').insert(0, 'ok')
    await answered()
    expect(rosa.error).toBeNull()
  })

  it('keeps saying why when someone else\'s change arrives', async () => {
    const hub = aHubThatRefusesEditsOver(1000)
    const rosa = await hub.browser(), sam = await hub.browser()
    rosa.doc.getText('code').insert(0, aBigPaste)
    await answered()
    sam.doc.getText('code').insert(0, 'ok')
    await answered()
    expect(rosa.error).not.toBeNull()
  })
})

/** A server that keeps one merged document and refuses an edit bigger than one may be, in its words, as SharedDocuments does, and tells the
 *  browser that most when it opens the document. `sent` is the size of every edit that reached it. */
function aServerThatTakesEditsUpTo(maxEditBytes: number) {
  const server = new Y.Doc()
  const hub = { sent: [] as number[] }
  const browser = async () => {
    const d = new SharedDocument(7, async (method, _canvas, update) => {
      if (method === 'OpenDocument') return { state: toBase64(Y.encodeStateAsUpdate(server)), version: 1, maxEditBytes }
      const bytes = fromBase64(update as string)
      hub.sent.push(bytes.length)
      if (bytes.length > maxEditBytes) throw new Error(`An unexpected error occurred invoking 'Edit' on the server. HubException: One edit is at most ${Math.floor(maxEditBytes / 1024)} KB; that one is ${Math.floor(bytes.length / 1024)} KB.`)
      Y.applyUpdate(server, bytes)
      return undefined
    })
    await d.open()
    return d
  }
  return { server, hub, browser }
}
const aPasteOf400KB = 'x'.repeat(400 * 1024)

describe('an edit too big for one message to the hub', () => {
  it('isn\'t sent: the hub would close the connection over it before the server could refuse it', async () => {
    const { hub, browser } = aServerThatTakesEditsUpTo(256 * 1024)
    const d = await browser()
    d.doc.getText('code').insert(0, aPasteOf400KB)
    await answered()
    expect(hub.sent.filter(bytes => bytes > 256 * 1024)).toEqual([])
  })

  it('says why in the server\'s words', async () => {
    const { browser } = aServerThatTakesEditsUpTo(256 * 1024)
    const d = await browser()
    d.doc.getText('code').insert(0, aPasteOf400KB)
    await answered()
    expect(d.error).toBe('One edit is at most 256 KB; that one is 400 KB.')
  })

  it('is taken back out of the document, as one the server refuses', async () => {
    const { server, browser } = aServerThatTakesEditsUpTo(256 * 1024)
    const d = await browser()
    d.doc.getText('code').insert(0, 'export const split = 2\n')
    await answered()
    d.doc.getText('code').insert(23, aPasteOf400KB)
    await answered()
    expect(d.doc.getText('code').toString()).toBe(server.getText('code').toString())
  })

  it('doesn\'t hold up what the same person types after it', async () => {
    const { server, browser } = aServerThatTakesEditsUpTo(256 * 1024)
    const d = await browser()
    d.doc.getText('code').insert(0, aPasteOf400KB)
    await answered()
    d.doc.getText('code').insert(0, 'ok')
    await answered()
    expect(server.getText('code').toString()).toBe('ok')
  })
})

describe('carets from presence', () => {
  const user = (id: number) => ({ name: id === 2 ? 'Rosa' : 'Sam', color: '#C2410C', colorLight: '#C2410C33', agent: false })
  const caret = { anchor: { type: null, tname: null, item: { client: 1, clock: 3 }, assoc: 0 }, head: { type: null, tname: null, item: { client: 1, clock: 3 }, assoc: 0 } }

  it('puts the caret of someone on the document in the editors\' awareness', () => {
    const a = localAwareness(new Y.Doc())
    mirrorCarets(a, [{ memberId: 2, tab: 'document:7', position: { cursor: caret }, following: null, at: 1 }], user)
    expect(a.getStates().get(caretKey(2))).toEqual({ user: user(2), cursor: caret })
  })

  it('takes out the caret of someone who left', () => {
    const a = localAwareness(new Y.Doc())
    mirrorCarets(a, [{ memberId: 2, tab: 'document:7', position: { cursor: caret }, following: null, at: 1 }], user)
    mirrorCarets(a, [], user)
    expect(a.getStates().has(caretKey(2))).toBe(false)
  })

  it('shows no caret for someone who isn\'t in the editor', () => {
    const a = localAwareness(new Y.Doc())
    mirrorCarets(a, [{ memberId: 3, tab: 'document:7', position: { scroll: 0.2 }, following: null, at: 1 }], user)
    expect(a.getStates().has(caretKey(3))).toBe(false)
  })
})

describe('rich text', () => {
  const spec = fromMarkdown('# Split payments\n\n## Who pays what\n\nOn the payment step, two cards.\n\n## Rounding\n\nShares are in the order\'s currency.\n')

  it('reads and writes Markdown', () => expect(toMarkdown(spec)).toBe('# Split payments\n\n## Who pays what\n\nOn the payment step, two cards.\n\n## Rounding\n\nShares are in the order\'s currency.'))

  it('says what someone typing under a heading is doing', () => expect(doingAt(spec, positionOf(spec, 'two cards'), true)).toBe('typing in “Who pays what”'))

  it('says an agent writes', () => expect(doingAt(spec, positionOf(spec, 'currency'), true, true)).toBe('writing in “Rounding”'))
  it('says someone only reading is in the section', () => expect(doingAt(spec, positionOf(spec, 'currency'), false)).toBe('in “Rounding”'))
})

function positionOf(doc: ReturnType<typeof fromMarkdown>, words: string) {
  let at = -1
  doc.descendants((n, pos) => { if (at < 0 && n.isText && n.text!.includes(words)) at = pos + n.text!.indexOf(words) })
  return at
}

describe('code', () => {
  it('knows a file\'s language by its name', () => expect(languageOfFile('src/checkout/split.ts')).toBe('typescript'))
  it('highlights nothing it doesn\'t know', () => expect(languageOfFile('Makefile')).toBeNull())
  it('says which line someone types on', () => expect(lineLabel('split.ts', 14, true)).toBe('typing in split.ts, line 14'))
})

describe('who wrote what', () => {
  it('splits a code document\'s text into runs by who wrote them', async () => {
    const { runsOf } = await import('./components/canvas/document/authors')
    const rosa = new Y.Doc(); rosa.clientID = 11
    const sam = new Y.Doc(); sam.clientID = 22
    rosa.getText('code').insert(0, 'const a = 1')
    Y.applyUpdate(sam, Y.encodeStateAsUpdate(rosa))
    sam.getText('code').insert(5, 'ant')
    expect(runsOf(sam.getText('code'))).toEqual([{ index: 0, length: 5, client: 11 }, { index: 5, length: 3, client: 22 }, { index: 8, length: 6, client: 11 }])
  })

  it('places a rich document\'s runs at their ProseMirror positions', async () => {
    const { richRuns } = await import('./components/canvas/document/authors')
    const { prosemirrorToYXmlFragment, initProseMirrorDoc } = await import('y-prosemirror')
    const { schema } = await import('./components/canvas/document/rich')
    const rosa = new Y.Doc(); rosa.clientID = 11
    prosemirrorToYXmlFragment(fromMarkdown('# Spec\n\nTwo cards.'), rosa.getXmlFragment('prosemirror'))
    const sam = new Y.Doc(); sam.clientID = 22
    Y.applyUpdate(sam, Y.encodeStateAsUpdate(rosa))
    ;((sam.getXmlFragment('prosemirror').get(1) as Y.XmlElement).get(0) as Y.XmlText).insert(3, ' bank')
    const { doc, mapping } = initProseMirrorDoc(sam.getXmlFragment('prosemirror'), schema)
    const runs = richRuns(doc, mapping as Map<unknown, never>).map(r => [doc.textBetween(r.from, r.to), r.client])
    expect(runs).toEqual([['Spec', 11], ['Two', 11], [' bank', 22], [' cards.', 11]])
  })
})

describe('a code document\'s language', () => {
  it('is found by its file extension too', async () => {
    const { languageOf } = await import('./components/canvas/document/code')
    expect([languageOf('ts').length, languageOf('typescript').length, languageOf('cobol').length]).toEqual([1, 1, 0])
  })
})

describe('a document\'s source, in words', () => {
  it('says the artifact and version it was opened from', () => {
    expect(sourceWords({ kind: 'artifact', path: 'specs/split-payments.md', version: 1 })).toBe('from split-payments.md v1')
  })
  it('says the artifact version it was last saved as', () => {
    expect(sourceWords({ kind: 'artifact', path: 'specs/split-payments.md', version: 1 }, [{ number: 1, name: 'Ready for review', by: 2, at: 0, artifactVersion: 2, version: 4 }])).toBe('split-payments.md · saved as v2')
  })
  it('says a new one is in CoWork', () => {
    expect(sourceWords({ kind: 'cowork' })).toBe('In CoWork')
  })
})

describe('an agent\'s suggestion', () => {
  it('that adds words says what it adds, and after what', async () => {
    const { changeWords } = await import('./components/canvas/document/suggestions')
    expect(changeWords({ find: 'two cards.', replace: 'two cards. Each card shows its share.' })).toEqual([{ kind: 'same', text: 'two cards.' }, { kind: 'new', text: ' Each card shows its share.' }])
  })
  it('that changes words says what goes and what comes', async () => {
    const { changeWords } = await import('./components/canvas/document/suggestions')
    expect(changeWords({ find: 'the first card', replace: 'the larger card' }).filter(p => p.kind !== 'same').map(p => [p.kind, p.text])).toEqual([['old', 'first'], ['new', 'larger']])
  })
  it('is found on screen without its Markdown', async () => {
    const { placeOf } = await import('./components/canvas/document/suggestions')
    expect(placeOf('Shares are in the order\'s currency.', 'Shares are in the **order\'s** currency')).toEqual({ from: 0, to: 34 })
  })
  it('isn\'t marked where its words are twice', async () => {
    const { placeOf } = await import('./components/canvas/document/suggestions')
    expect(placeOf('the card, the card', 'the card')).toBeNull()
  })
  it('in code is found as it is quoted', async () => {
    const { placeOf } = await import('./components/canvas/document/suggestions')
    expect(placeOf('const x = a * b * c', 'a * b', false)).toEqual({ from: 10, to: 15 })
  })
})

describe('an agent\'s suggestion in rich text', () => {
  it('reads without Markdown\'s marks', async () => {
    const { changeWords } = await import('./components/canvas/document/suggestions')
    expect(changeWords({ find: '- One card expires.', replace: '- One card expires.\n- A currency differs.' }, true)).toEqual([{ kind: 'same', text: 'One card expires.' }, { kind: 'new', text: 'A currency differs.' }])
  })
})

describe('a document from a repository', () => {
  it('says its repository and branch', () => {
    expect(sourceWords({ kind: 'repository', repository: 'lumen-labs/checkout-app', branch: 'rosa/split-payments', path: 'src/checkout/split.ts' })).toBe('checkout-app · rosa/split-payments')
  })
})

describe('a document from a service', () => {
  it('says the service and the issue', async () => {
    expect(sourceWords({ kind: 'issue', service: 'linear', serviceName: 'Linear', id: 'LUM-142' })).toBe('Linear · LUM-142')
  })
  it('says when a page is read only here', async () => {
    expect(sourceWords({ kind: 'page', service: 'wiki', serviceName: 'Wiki', id: 'refund-policy', readOnly: true })).toBe('Wiki · refund-policy · read only here')
  })
})
