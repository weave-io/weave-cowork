import { beforeEach, describe, expect, it } from 'vitest'
import { artifacts } from '@/artifacts'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { canvasKind, declaredCanvasKinds, declaredViewers, viewerFor, type CanvasTab } from '@/canvas'
import { frameKind, type ServerCanvasKind } from '@/canvas/frame-kind'
import { documentKind } from '@/canvas/document-kind'
import { canvases, canvasServices, type CanvasData } from '@/canvases'
import { store } from '@/store'
import type { Member } from '@/types'

describe('a package kind whose state is shared', () => {
  // Notes: canvas 32, "Launch retro", its state a Yjs document people write at once; DocumentEdited moved it to version 5
  const NOTES: ServerCanvasKind = { id: 'notes', label: 'Notes', description: 'Sticky notes', drawn: 'frame', inputSchema: {}, stateSchema: null, key: '/name', maxStateBytes: null,
    package: { id: 'notes', version: '0.1.0', shipsWithCoWork: false }, shared: true }
  const tab: CanvasTab = { kind: 'notes', id: 32, version: null }
  beforeEach(() => {
    canvases.byKey['32@latest'] = { data: { id: 32, kind: 'notes', threadId: 1, channelId: 2, title: 'Launch retro', key: 'Launch retro', input: { name: 'Launch retro' }, state: null,
      version: 5, latest: 5, status: 'open', openedBy: 5, behalf: null, by: 3, at: 0, can: { write: true }, frame: '/a/canvas/notes~0.1.0~9~sig/index.html', postId: 41, shared: true,
      versions: [{ version: 1, change: 'opened', by: 5, behalf: null, at: 0 }] }, at: Date.now() }
  })

  it('quotes it as it is now, never its canvas\'s version', () => {
    expect(frameKind(NOTES).view(tab, IN_THE_THREAD)!.quote).toEqual({ canvasId: 32, version: 0 })
  })

  it('is live: no versions to pick, since everyone writes it at once', () => {
    expect([frameKind(NOTES).live, frameKind(NOTES).view(tab, IN_THE_THREAD)!.live, frameKind(NOTES).view(tab, IN_THE_THREAD)!.versions]).toEqual([true, true, []])
  })
})

describe('a frame kind\'s canvas in an archived thread', () => {
  // Plan: canvas 12, "Q1 launch", opened by researcher (member 5) in Rosa's thread, which has since been archived
  const PLAN: ServerCanvasKind = { id: 'plan', label: 'Plan', description: 'A checklist', drawn: 'frame', inputSchema: {}, stateSchema: {}, key: '/name', maxStateBytes: 65536,
    package: { id: 'plan', version: '0.1.0', shipsWithCoWork: true } }
  const aPlan = (archived: boolean): CanvasData => ({
    id: 12, kind: 'plan', threadId: 1, channelId: 2, title: 'Q1 launch', key: 'Q1 launch', input: { name: 'Q1 launch' }, state: { steps: [] }, version: 3, latest: 3,
    status: 'open', openedBy: 5, behalf: 3, by: 3, at: 0, can: { write: !archived }, frame: '/a/canvas/plan~0.1.0~9~sig/index.html', postId: 40, archived,
    versions: [{ version: 1, change: 'opened', by: 5, behalf: 3, at: 0 }],
  })
  const planTab: CanvasTab = { kind: 'plan', id: 12, version: null }
  beforeEach(() => {
    for (const k of Object.keys(canvases.byKey)) delete canvases.byKey[k]
    store.members = [{ id: 5, kind: 'agent', handle: 'researcher', displayName: 'researcher' }] as Member[]
  })

  it('says it\'s read only because its thread is archived', () => {
    canvases.byKey['12@latest'] = { data: aPlan(true), at: Date.now() }
    expect(frameKind(PLAN).view(planTab, IN_THE_THREAD)!.byline).toBe('read only: the thread is archived')
  })

  it('shows its latest version as it ended', () => {
    canvases.byKey['12@latest'] = { data: aPlan(true), at: Date.now() }
    expect(frameKind(PLAN).view(planTab, IN_THE_THREAD)!.versions[0].sub).toBe('as it ended')
  })

  it('says nothing of it in a thread that isn\'t archived', () => {
    canvases.byKey['12@latest'] = { data: aPlan(false), at: Date.now() }
    expect(frameKind(PLAN).view(planTab, IN_THE_THREAD)!.byline).toBeUndefined()
  })
})

describe('the document kind', () => {
  // "Split payments spec", canvas 21, opened by Rosa (member 3) and written in since: its canvas is at version 37, one per recorded batch of
  // edits, and Rosa named one version, v1 "Ready for review"
  const aDocument = (): CanvasData => ({
    id: 21, kind: 'document', threadId: 1, channelId: 2, title: 'Split payments spec', key: null, input: { format: 'markdown' }, state: null, version: 37, latest: 37,
    status: 'open', openedBy: 3, behalf: null, by: 3, at: 0, can: { write: true }, frame: null, postId: 50, versions: [],
    document: { source: { kind: 'cowork' }, format: 'markdown', language: null, versions: [{ number: 1, name: 'Ready for review', by: 3, at: 0 }], writers: [] },
  } as unknown as CanvasData)
  const docTab = (version: number | null = null): CanvasTab => ({ kind: 'document', id: 21, version })
  beforeEach(() => {
    for (const k of Object.keys(canvases.byKey)) delete canvases.byKey[k]
    canvases.byKey['21@latest'] = { data: aDocument(), at: Date.now() }
    canvases.byKey['21@1'] = { data: aDocument(), at: Date.now() }
    store.members = [{ id: 3, kind: 'person', handle: 'rosa', displayName: 'Rosa Delgado' }] as Member[]
  })

  it('quotes the document as it is now with no version, not its canvas\'s version', () => {
    expect(documentKind.view(docTab(), IN_THE_THREAD)!.quote).toEqual({ canvasId: 21, version: 0 })
  })

  it('quotes a named version by its number', () => {
    expect(documentKind.view(docTab(1), IN_THE_THREAD)!.quote).toEqual({ canvasId: 21, version: 1 })
  })
})

describe('a service kind', () => {
  // the Forge, whose state forge-service gives; canvas 31, "PR 42", opened by researcher (member 5), its state from forge-service since version 2
  const FORGE: ServerCanvasKind = { id: 'forge', label: 'Forge', description: 'A pull request', drawn: 'service', inputSchema: {}, stateSchema: {}, key: '/number', maxStateBytes: 65536,
    package: { id: 'forge', version: '0.2.0', shipsWithCoWork: false }, service: 'forge-service' }
  const aPullRequest = (): CanvasData => ({
    id: 31, kind: 'forge', threadId: 1, channelId: 2, title: 'PR 42', key: '42', input: { repo: 'lumen/checkout-app', number: 42 }, state: { status: 'open' }, version: 2, latest: 2,
    status: 'open', openedBy: 5, behalf: 3, by: 0, byService: 'forge-service', at: 0, can: { write: false }, frame: '/a/canvas/forge~0.2.0~9~sig/index.html', postId: 40,
    versions: [{ version: 2, change: 'changed', by: 0, behalf: null, at: 0, byService: 'forge-service' }, { version: 1, change: 'opened', by: 5, behalf: 3, at: 0 }],
  })
  const prTab: CanvasTab = { kind: 'forge', id: 31, version: null }
  beforeEach(() => {
    for (const k of Object.keys(canvases.byKey)) delete canvases.byKey[k]
    canvases.byKey['31@latest'] = { data: aPullRequest(), at: Date.now() }
    store.members = [{ id: 5, kind: 'agent', handle: 'researcher', displayName: 'researcher' }] as Member[]
    canvasServices.byKind.forge = { name: 'forge-service', status: 'online', since: 0 }
  })

  it('says its versions were made by its service', () => {
    const opened = new Date(2026, 11, 15, 9, 0).getTime(), served = new Date(2026, 11, 15, 9, 20).getTime()
    canvases.byKey['31@latest'] = { data: { ...aPullRequest(), version: 3, latest: 3, history: [
      { from: 3, to: 3, start: served + 600_000, end: served + 600_000, by: [5] },
      { from: 2, to: 2, start: served, end: served, by: [], services: ['forge-service'] },
      { from: 1, to: 1, start: opened, end: opened, by: [5] },
    ] }, at: Date.now() }
    expect(frameKind(FORGE).view(prTab, IN_THE_THREAD)!.versions[1].sub).toMatch(/ · forge-service$/)
  })

  it('says it comes from its service while the service is online', () => {
    expect(frameKind(FORGE).view(prTab, IN_THE_THREAD)).toMatchObject({ byline: 'from forge-service', offline: undefined })
  })

  it('rings its tab and says its service is offline while it is', () => {
    canvasServices.byKind.forge = { name: 'forge-service', status: 'offline', since: 1 }
    expect([frameKind(FORGE).tab(prTab).waiting, frameKind(FORGE).view(prTab, IN_THE_THREAD)!.offline]).toEqual(['waiting for forge-service', 'forge-service offline'])
  })
})

// The canvas registries with the built-in declarations: which viewer shows an artifact's kind, and the artifact canvas kind the host asks.
// Artifact 7 is "Tax APIs compared", shown in thread 1 of channel 2.
const aVersion = (version: number, o: Partial<ArtifactVersion> = {}): ArtifactVersion => ({
  version, title: 'Tax APIs compared', kind: 'html', entry: 'index.html', size: 2048, files: 3, at: Date.UTC(2026, 11, 13, 15, 8),
  publishedBy: 5, behalf: 3, postId: 9, redacted: false, url: `/a/7-${version}-x-sig/index.html`, base: `/a/7-${version}-x-sig/`, fileList: [], ...o,
})
const anArtifact = (o: Partial<Artifact> = {}): Artifact => ({
  id: 7, threadId: 1, channelId: 2, agentId: 5, path: 'reports/tax-apis/index.html', title: 'Tax APIs compared', kind: 'html', version: 2, createdAt: 0,
  canRedact: false, versions: [aVersion(2), aVersion(1)], ...o,
})
const shown = (a: Artifact) => { artifacts.byId[a.id] = { data: a, at: Date.now() } }
const tabOf = (id: number, version: number | null = null): CanvasTab => ({ kind: 'artifact', id, version })
const IN_THE_THREAD = { channelId: 2, threadId: 1, origin: 'https://cowork.lumen.example' }

beforeEach(() => { for (const k of Object.keys(artifacts.byId)) delete artifacts.byId[Number(k)] })

describe('viewerFor', () => {
  it.each([
    ['html', 'html', 'page', 'page'],
    ['markdown', 'md', 'document', 'icon'],
    ['image', 'image', 'image', 'image'],
    ['svg', 'svg', 'image', 'image'],
    ['csv', 'csv', 'table', 'icon'],
    ['json', 'json', 'data', 'icon'],
    ['pdf', 'pdf', 'PDF', 'icon'],
  ])('shows a %s artifact with its chip, its words and its thumbnail', (kind, chip, words, thumbnail) => {
    expect(viewerFor(kind)).toMatchObject({ id: kind, chip, words, thumbnail })
  })

  it('shows a kind nobody declared as a file to download', () => {
    expect(viewerFor('zip')).toMatchObject({ id: 'file', chip: 'file', words: 'file', source: 'none' })
  })

  it('reads the text of the kinds it draws from text', () => {
    expect(declaredViewers().filter(v => v.source === 'text').map(v => v.id)).toEqual(['markdown', 'csv', 'json'])
  })
})

describe('the canvas kinds', () => {
  it('has the built-in kinds: Artifact, Changes, Preview, Document and Whiteboard', () => {
    expect(declaredCanvasKinds().map(k => [k.id, k.label, k.drawn])).toEqual([['artifact', 'Artifact', 'built-in'], ['changes', 'Changes', 'built-in'], ['preview', 'Preview', 'built-in'], ['document', 'Document', 'built-in'], ['whiteboard', 'Whiteboard', 'built-in']])
  })

  it('refuses a kind nobody declared', () => {
    expect(() => canvasKind('plan')).toThrow('No canvas kind "plan" is declared')
  })
})

describe('the artifact kind', () => {
  const kind = () => canvasKind('artifact')

  it('names a tab by the artifact\'s title and its viewer\'s chip', () => {
    shown(anArtifact({ kind: 'csv', title: 'Refunds this week' }))
    expect(kind().tab(tabOf(7))).toEqual({ title: 'Refunds this week', chip: 'csv' })
  })

  it('names a tab it hasn\'t loaded yet "…"', () => {
    expect(kind().tab(tabOf(7))).toEqual({ title: '…', chip: 'file' })
  })

  it('has no view while the artifact loads', () => {
    expect(kind().view(tabOf(7), IN_THE_THREAD)).toBeNull()
  })

  it('shows the latest version, and quotes it in a reply', () => {
    shown(anArtifact())
    expect(kind().view(tabOf(7), IN_THE_THREAD)).toMatchObject({ title: 'Tax APIs compared', version: 2, quote: { artifactId: 7, version: 2 } })
  })

  it('lists every version for the picker, saying which were redacted', () => {
    shown(anArtifact({ versions: [aVersion(2, { redacted: true }), aVersion(1)] }))
    const [v2, v1] = kind().view(tabOf(7), IN_THE_THREAD)!.versions
    expect(v2.label).toMatch(/^v2 · .+ · redacted$/)
    expect(v1.label).toMatch(/^v1 · [^·]+$/)
  })

  it('links to the version picked', () => {
    shown(anArtifact())
    expect(kind().view(tabOf(7, 1), IN_THE_THREAD)).toMatchObject({ link: 'https://cowork.lumen.example/c/2/threads/1?a=7&v=1', page: { path: '/artifacts/7', query: { v: '1' } } })
  })

  it('offers the download, and only to whoever may redact it, Redact', () => {
    shown(anArtifact({ canRedact: true }))
    expect(kind().view(tabOf(7), IN_THE_THREAD)!.actions.map(a => [a.testid, a.href])).toEqual([['canvas-download', '/api/artifacts/7/versions/2/download'], ['canvas-redact', undefined]])
  })

  it('offers nothing to download or redact for a redacted version', () => {
    shown(anArtifact({ canRedact: true, versions: [aVersion(2, { redacted: true, url: null }), aVersion(1)] }))
    expect(kind().view(tabOf(7, 2), IN_THE_THREAD)!.actions).toEqual([])
  })
})

describe('a frame kind', () => {
  // Plan, as the server declares it; canvas 12, "Q1 launch", opened by researcher (member 5) and ticked by Rosa (member 3) in version 2
  const PLAN: ServerCanvasKind = { id: 'plan', label: 'Plan', description: 'A checklist', drawn: 'frame', inputSchema: {}, stateSchema: {}, key: '/name', maxStateBytes: 65536,
    package: { id: 'plan', version: '1.0.0', shipsWithCoWork: true } }
  const aPlan = (o: Partial<CanvasData> = {}): CanvasData => ({
    id: 12, kind: 'plan', threadId: 1, channelId: 2, title: 'Q1 launch', key: 'Q1 launch', input: { name: 'Q1 launch' }, state: { steps: [] }, version: 2, latest: 2,
    status: 'open', openedBy: 5, behalf: 3, by: 3, at: 0, can: { write: true }, frame: '/a/canvas/plan~1.0.0~9~sig/index.html', postId: 30,
    versions: [{ version: 2, change: 'changed', by: 3, behalf: null, at: 0 }, { version: 1, change: 'opened', by: 5, behalf: 3, at: 0 }], ...o,
  })
  const loaded = (c: CanvasData, version: number | null = null) => { canvases.byKey[`${c.id}@${version ?? 'latest'}`] = { data: c, at: Date.now() } }
  const planTab = (version: number | null = null): CanvasTab => ({ kind: 'plan', id: 12, version })
  beforeEach(() => {
    for (const k of Object.keys(canvases.byKey)) delete canvases.byKey[k]
    store.members = [
      { id: 3, kind: 'person', handle: 'rosa', displayName: 'Rosa Delgado' }, { id: 5, kind: 'agent', handle: 'researcher', displayName: 'researcher' },
    ] as Member[]
  })
  const kind = () => frameKind(PLAN)

  it('names a tab by the canvas\'s title and its kind', () => {
    loaded(aPlan())
    expect(kind().tab(planTab())).toEqual({ title: 'Q1 launch', chip: 'plan' })
  })

  it('asks the agent that opened it to change it, and quotes the canvas and the version shown', () => {
    loaded(aPlan())
    expect(kind().view(planTab(), IN_THE_THREAD)).toMatchObject({ agent: 'researcher', by: 'Rosa', version: 2, quote: { canvasId: 12, version: 2 } })
  })

  it('lists the plan now, then its changes grouped into versions, newest first', () => {
    const opened = new Date(2026, 11, 15, 9, 0).getTime(), ticked = new Date(2026, 11, 15, 9, 20).getTime()
    loaded(aPlan({ history: [{ from: 2, to: 2, start: ticked, end: ticked, by: [3] }, { from: 1, to: 1, start: opened, end: opened, by: [5] }] }))
    expect(kind().view(planTab(), IN_THE_THREAD)!.versions.map(v => [v.version, v.mark])).toEqual([[2, 'now'], [1, 'auto']])
  })

  it('says who changed each version', () => {
    const opened = new Date(2026, 11, 15, 9, 0).getTime(), ticked = new Date(2026, 11, 15, 9, 20).getTime()
    loaded(aPlan({ version: 3, latest: 3, history: [{ from: 3, to: 3, start: ticked + 900_000, end: ticked + 900_000, by: [5] }, { from: 2, to: 2, start: ticked, end: ticked, by: [3] }, { from: 1, to: 1, start: opened, end: opened, by: [5] }] }))
    expect(kind().view(planTab(), IN_THE_THREAD)!.versions[1].sub).toMatch(/ · Rosa$/)
  })

  it('links to the canvas in its thread, with no page of its own', () => {
    loaded(aPlan({ version: 1 }), 1)
    expect(kind().view(planTab(1), IN_THE_THREAD)).toMatchObject({ link: 'https://cowork.lumen.example/c/2/threads/1?canvas=12&v=1', page: null })
  })

  it('has no view while the canvas loads', () => {
    expect(kind().view(planTab(), IN_THE_THREAD)).toBeNull()
  })
})

describe('a Word file (writing together, decision 7)', () => {
  it('is drawn by the Word viewer, read only, from its address', () => {
    expect([viewerFor('word').chip, viewerFor('word').source]).toEqual(['docx', 'url'])
  })
})
