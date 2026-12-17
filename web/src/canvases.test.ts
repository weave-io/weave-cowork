import { beforeEach, describe, expect, it, vi } from 'vitest'
import { canvas, closeCanvas } from './artifacts'
import { canvasArrived, canvasData, canvasThreadLink, loadCanvas, type CanvasData, type CanvasUpdate } from './canvases'

// the server's answers to GET /api/canvases/{id}, in the order the test gives them
const server = vi.hoisted(() => ({ asked: [] as { path: string; answer: (c: unknown) => void }[] }))
vi.mock('./api', () => ({
  get: (path: string) => new Promise(answer => { server.asked.push({ path, answer }) }),
}))

// Rosa (member 3) started thread 1; Alex is member 4. researcher opened the plan "Q1 launch", canvas 12, in it. Who a new canvas opens for is
// the Canvases in a thread view's to say (opensFor, fresh), not the web app's.
const ROSA = 3, ALEX = 4, THREAD = 1
const thePlan = (o: Partial<CanvasUpdate> = {}): CanvasUpdate => ({
  kind: 'plan', id: 12, threadId: THREAD, channelId: 2, title: 'Q1 launch', version: 1, status: 'open', by: 5, opensFor: ROSA, fresh: true, at: 40, ...o,
})
const lookingAtTheFullView = () => { canvas.host = THREAD }
const lookingAtTheQuickLook = () => { canvas.panel = THREAD }

beforeEach(() => { closeCanvas(); canvas.threadId = null; canvas.host = null; canvas.panel = null; canvas.request = null })

describe('canvasArrived, in the full view', () => {
  beforeEach(lookingAtTheFullView)

  it('opens a canvas new for whoever started the thread, for them', () => {
    expect(canvasArrived(thePlan(), ROSA)).toBe(true)
  })

  it('opens its tab, by kind and id, at the latest version', () => {
    canvasArrived(thePlan(), ROSA)

    expect([canvas.threadId, canvas.tabs, canvas.active]).toEqual([THREAD, [{ kind: 'plan', id: 12, version: null }], 'plan:12'])
  })

  it('opens nothing for someone it isn\'t new for', () => {
    expect([canvasArrived(thePlan(), ALEX), canvas.tabs]).toEqual([false, []])
  })

  it('opens nothing for a change to a canvas that isn\'t new', () => {
    expect([canvasArrived(thePlan({ fresh: false, version: 2 }), ROSA), canvas.tabs]).toEqual([false, []])
  })

  it('opens an artifact shown on the canvas the same way', () => {
    canvasArrived(thePlan({ kind: 'artifact', id: 7 }), ROSA)

    expect(canvas.active).toBe('artifact:7')
  })
})

describe('canvasArrived, in the quick look', () => {
  beforeEach(lookingAtTheQuickLook)

  it('takes whoever started the thread to the full view with the canvas', () => {
    canvasArrived(thePlan(), ROSA)

    expect(canvas.request).toEqual({ threadId: THREAD, kind: 'plan', id: 12 })
  })

  it('opens no tab in the quick look itself', () => {
    canvasArrived(thePlan(), ROSA)

    expect(canvas.tabs).toEqual([])
  })

  it('takes nobody else anywhere', () => {
    canvasArrived(thePlan(), ALEX)

    expect(canvas.request).toBeNull()
  })
})

describe('canvasArrived, looking at another thread', () => {
  it('opens nothing', () => {
    canvas.host = 8

    expect([canvasArrived(thePlan(), ROSA), canvas.tabs]).toEqual([false, []])
  })
})

// forge-service's pull request, canvas 30 onwards (each test its own, as the browser remembers what it has read): v1 as researcher opened it,
// v2 once forge-service answered Open
const thePullRequest = (id: number, version: number) => ({ id, kind: 'forge', threadId: THREAD, channelId: 2, title: 'PR 42', version, latest: version } as CanvasData)
const itChanged = (id: number, version: number) => thePlan({ kind: 'forge', id, version, fresh: false, opensFor: null })
const answer = (n: number, c: CanvasData) => server.asked[n]!.answer(c)

describe('reading a canvas while it changes', () => {
  beforeEach(() => { server.asked.length = 0 })

  it('reads it again when it changes while the first read is under way', () => {
    loadCanvas(30)
    canvasArrived(itChanged(30, 2), ROSA)

    expect(server.asked.map(x => x.path)).toEqual(['/canvases/30', '/canvases/30'])
  })

  it('keeps the newer read when an older one answers last', async () => {
    const older = loadCanvas(31)
    const newer = loadCanvas(31, null, true)
    answer(1, thePullRequest(31, 2)); await newer
    answer(0, thePullRequest(31, 1)); await older

    expect(canvasData(31)?.version).toBe(2)
  })

  it('gives whoever waits on the older read the newer canvas', async () => {
    const older = loadCanvas(32)
    loadCanvas(32, null, true)
    answer(1, thePullRequest(32, 2))
    answer(0, thePullRequest(32, 1))

    expect((await older)?.version).toBe(2)
  })
})

describe('canvasThreadLink', () => {
  it('opens the thread with the canvas and its version', () => {
    expect(canvasThreadLink('https://cowork.lumen.example', 2, 1, 12, 3)).toBe('https://cowork.lumen.example/c/2/threads/1?canvas=12&v=3')
  })
})

describe('a canvas made from a whiteboard', () => {
  beforeEach(() => { server.asked.length = 0 })
  const retryFlow = (id: number, threadId = THREAD) => ({ id, kind: 'whiteboard', threadId, channelId: 2, title: 'Retry flow', version: 9, latest: 9 } as CanvasData)

  it('reads the thread\'s whiteboard again when a new canvas opens in the thread, for what its parts turned into', async () => {
    const read = loadCanvas(51); answer(0, retryFlow(51)); await read

    canvasArrived(thePlan({ kind: 'diagram', id: 60, opensFor: null }), ROSA)

    expect(server.asked.map(x => x.path)).toEqual(['/canvases/51', '/canvases/51'])
  })

  it('leaves another thread\'s whiteboard alone', async () => {
    const read = loadCanvas(52); answer(0, retryFlow(52, 9)); await read

    canvasArrived(thePlan({ kind: 'diagram', id: 61, opensFor: null }), ROSA)

    expect(server.asked.filter(x => x.path === '/canvases/52')).toHaveLength(1)
  })
})
