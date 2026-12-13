import { beforeEach, describe, expect, it } from 'vitest'
import { artifacts } from '@/artifacts'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { canvasKind, declaredCanvasKinds, declaredViewers, viewerFor, type CanvasTab } from '@/canvas'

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
  it('has the artifact kind, built in', () => {
    expect(declaredCanvasKinds().map(k => [k.id, k.label, k.drawn])).toEqual([['artifact', 'Artifact', 'built-in']])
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
