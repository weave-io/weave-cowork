import { beforeEach, describe, expect, it } from 'vitest'
import { canvas, closeCanvas } from './artifacts'
import { canvasArrived, canvasThreadLink, type CanvasUpdate } from './canvases'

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

describe('canvasThreadLink', () => {
  it('opens the thread with the canvas and its version', () => {
    expect(canvasThreadLink('https://cowork.lumen.example', 2, 1, 12, 3)).toBe('https://cowork.lumen.example/c/2/threads/1?canvas=12&v=3')
  })
})
