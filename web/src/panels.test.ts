// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { createApp, defineComponent, h, nextTick, ref } from 'vue'
import { CANVAS, MEMBERS, THREAD_PANEL, clampWidth, dragWidth, keyStep, limitsFor, loadWidth, saveWidth, usePanelWidth, type PanelWidth } from './panels'
import ResizeHandle from './components/ui/resize-handle/ResizeHandle.vue'

// Panels you can size: the canvas, the members list and the thread panel.
const CANVAS_LIMITS = { min: 320, max: 840 }

beforeEach(() => localStorage.clear())

describe('limitsFor', () => {
  it('keeps the canvas at 320 or more and the thread beside it at 360 or more', () => {
    expect(limitsFor(CANVAS, 1200)).toEqual(CANVAS_LIMITS)
  })

  it('keeps the canvas at its minimum when there is no room for both', () => {
    expect(limitsFor(CANVAS, 500)).toEqual({ min: 320, max: 320 })
  })

  it('has no upper bound but the panel\'s own before the room is measured', () => {
    expect(limitsFor(CANVAS, 0).max).toBe(Infinity)
  })

  it.each([0, 2000])('keeps the members list at 420 or less in a room of %i', room => {
    expect(limitsFor(MEMBERS, room).max).toBe(420)
  })

  it('keeps the thread panel between 320 and 540 in a room of 900', () => {
    expect(limitsFor(THREAD_PANEL, 900)).toEqual({ min: 320, max: 540 })
  })
})

describe('clampWidth', () => {
  it.each([
    ['too narrow', 100, 320],
    ['too wide', 2000, 840],
    ['a fraction', 500.4, 500],
  ])('makes a width that is %s a whole width within the limits', (_what, width, clamped) => {
    expect(clampWidth(width, CANVAS_LIMITS)).toBe(clamped)
  })
})

// left widens, as the handle is on the panel's left edge
describe('keyStep', () => {
  it.each([
    ['ArrowLeft', false, 500, 516],
    ['ArrowRight', false, 500, 484],
    ['ArrowLeft', true, 500, 564],
    ['ArrowRight', true, 500, 436],
    ['ArrowRight', true, 350, 320],
    ['ArrowLeft', true, 830, 840],
    ['Home', false, 500, 320],
    ['End', false, 500, 840],
  ])('moves %s (Shift: %s) from %i to %i: 16 px a key, 64 with Shift, Home and End to the limits', (key, shift, from, to) => {
    expect(keyStep(key, shift, from, CANVAS_LIMITS)).toBe(to)
  })

  it('does nothing for End when there is no upper limit', () => {
    expect(keyStep('End', false, 500, { min: 320, max: Infinity })).toBeNull()
  })

  it('does nothing for any other key', () => {
    expect(keyStep('a', false, 500, CANVAS_LIMITS)).toBeNull()
  })
})

describe('dragWidth', () => {
  it.each([
    ['by how far the pointer moved left', 600, 600],
    ['no narrower than the minimum', 900, 320],
    ['no wider than the maximum', 0, 840],
  ])('widens %s', (_what, pointerAt, width) => {
    expect(dragWidth(500, 700, pointerAt, CANVAS_LIMITS)).toBe(width)
  })
})

describe('saveWidth and loadWidth', () => {
  it('remember a width per panel', () => {
    saveWidth('canvas', 700)

    expect(loadWidth('canvas')).toBe(700)
  })

  it('have nothing for a panel never sized', () => {
    saveWidth('canvas', 700)

    expect(loadWidth('members')).toBeNull()
  })

  it('ignore a stored width that isn\'t a number', () => {
    localStorage.setItem('cowork:panel:members', 'nonsense')

    expect(loadWidth('members')).toBeNull()
  })
})

describe('usePanelWidth', () => {
  // the canvas's default: 48% of the room, 420 to 860
  const theCanvasIn = (room: { value: number }) => usePanelWidth(CANVAS, () => room.value, r => Math.min(860, Math.max(420, r * 0.48)))
  const aCanvasSizedTo700 = () => { saveWidth('canvas', 700); const room = ref(1400); return { room, panel: theCanvasIn(room) } }

  it('shows the remembered width', () => {
    const { panel } = aCanvasSizedTo700()

    expect(panel.width.value).toBe(700)
  })

  it('shows the width clamped in a narrower window', () => {
    const { room, panel } = aCanvasSizedTo700()

    room.value = 900

    expect(panel.width.value).toBe(540)
  })

  it('still remembers the width in a narrower window', () => {
    const { room, panel } = aCanvasSizedTo700()

    room.value = 900; void panel.width.value

    expect(loadWidth('canvas')).toBe(700)
  })

  it('shows the remembered width again when the window widens', () => {
    const { room, panel } = aCanvasSizedTo700()
    room.value = 900; void panel.width.value

    room.value = 1400

    expect(panel.width.value).toBe(700)
  })

  it('shows a width being dragged at once', () => {
    const { panel } = aCanvasSizedTo700()

    panel.set(760)

    expect(panel.width.value).toBe(760)
  })

  it('doesn\'t remember a width being dragged until the drag ends', () => {
    const { panel } = aCanvasSizedTo700()

    panel.set(760)

    expect(loadWidth('canvas')).toBe(700)
  })

  it('remembers the width when the drag ends', () => {
    const { panel } = aCanvasSizedTo700()
    panel.set(760)

    panel.commit()

    expect(loadWidth('canvas')).toBe(760)
  })

  it('goes back to the default on reset', () => {
    const { panel } = aCanvasSizedTo700()

    panel.reset()

    expect(panel.width.value).toBe(672)
  })

  it('forgets the width on reset', () => {
    const { panel } = aCanvasSizedTo700()

    panel.reset()

    expect(loadWidth('canvas')).toBeNull()
  })

  it('keeps each panel\'s width apart', () => {
    aCanvasSizedTo700()

    const members = usePanelWidth(MEMBERS, () => 1400, () => 244)

    expect(members.width.value).toBe(244)
  })
})

describe('ResizeHandle', () => {
  let unmount: (() => void) | null = null
  afterEach(() => { unmount?.(); unmount = null })

  /** The canvas's handle in a room of 1200, at its default width of 500. */
  async function aCanvasHandle() {
    let panel!: PanelWidth
    const host = document.createElement('div'); document.body.appendChild(host)
    const app = createApp(defineComponent({ setup() { panel = usePanelWidth(CANVAS, () => 1200, () => 500); return () => h(ResizeHandle, { panel }) } }))
    app.mount(host)
    unmount = () => { app.unmount(); host.remove() }
    await nextTick()
    return host.querySelector<HTMLElement>('[role=separator]')!
  }
  const press = async (el: HTMLElement, key: string, shiftKey = false) => { el.dispatchEvent(new KeyboardEvent('keydown', { key, shiftKey, bubbles: true, cancelable: true })); await nextTick() }
  const pointer = (el: HTMLElement, type: string, clientX: number) => el.dispatchEvent(new MouseEvent(type, { clientX, button: 0, bubbles: true, cancelable: true }))
  /** Drags from 700 to 600 and lets go: the canvas is 600 wide and remembered. */
  async function aDragTo600(sep: HTMLElement) {
    pointer(sep, 'pointerdown', 700); await nextTick()
    pointer(sep, 'pointermove', 600); await nextTick()
    pointer(sep, 'pointerup', 600); await nextTick()
  }
  const now = (sep: HTMLElement) => sep.getAttribute('aria-valuenow')
  const cover = () => document.querySelector('[data-testid=resize-cover]')
  const resizing = () => document.documentElement.classList.contains('panel-resizing')

  describe('as a separator', () => {
    it('is focusable and vertical', async () => {
      const sep = await aCanvasHandle()

      expect([sep.getAttribute('tabindex'), sep.getAttribute('aria-orientation')]).toEqual(['0', 'vertical'])
    })

    it('says what it resizes', async () => {
      const sep = await aCanvasHandle()

      expect(sep.getAttribute('aria-label')).toBe('Resize the canvas')
    })

    it('says its width and limits', async () => {
      const sep = await aCanvasHandle()

      expect([now(sep), sep.getAttribute('aria-valuemin'), sep.getAttribute('aria-valuemax')]).toEqual(['500', '320', '840'])
    })
  })

  describe('with the keyboard', () => {
    it('widens 16 px with ArrowLeft', async () => {
      const sep = await aCanvasHandle()

      await press(sep, 'ArrowLeft')

      expect(now(sep)).toBe('516')
    })

    it('narrows 64 px with Shift+ArrowRight', async () => {
      const sep = await aCanvasHandle()
      await press(sep, 'ArrowLeft')

      await press(sep, 'ArrowRight', true)

      expect(now(sep)).toBe('452')
    })

    it('remembers the width a key gave', async () => {
      const sep = await aCanvasHandle()
      await press(sep, 'ArrowLeft')

      await press(sep, 'ArrowRight', true)

      expect(loadWidth('canvas')).toBe(452)
    })

    it.each([['End', '840'], ['Home', '320']])('goes to a limit with %s', async (key, width) => {
      const sep = await aCanvasHandle()

      await press(sep, key)

      expect(now(sep)).toBe(width)
    })

    it('goes back to the default on a double-click', async () => {
      const sep = await aCanvasHandle()
      await press(sep, 'Home')

      sep.dispatchEvent(new MouseEvent('dblclick', { bubbles: true })); await nextTick()

      expect(now(sep)).toBe('500')
    })

    it('forgets the width on a double-click', async () => {
      const sep = await aCanvasHandle()
      await press(sep, 'Home')

      sep.dispatchEvent(new MouseEvent('dblclick', { bubbles: true })); await nextTick()

      expect(loadWidth('canvas')).toBeNull()
    })
  })

  describe('dragging', () => {
    it('covers the window while it drags', async () => {
      const sep = await aCanvasHandle()

      pointer(sep, 'pointerdown', 700); await nextTick()

      expect(cover()).not.toBeNull()
    })

    it('marks the page as resizing while it drags', async () => {
      const sep = await aCanvasHandle()

      pointer(sep, 'pointerdown', 700); await nextTick()

      expect(resizing()).toBe(true)
    })

    it('follows the pointer', async () => {
      const sep = await aCanvasHandle()
      pointer(sep, 'pointerdown', 700); await nextTick()

      pointer(sep, 'pointermove', 600); await nextTick()

      expect(now(sep)).toBe('600')
    })

    it('doesn\'t remember the width before the drag ends', async () => {
      const sep = await aCanvasHandle()
      pointer(sep, 'pointerdown', 700); await nextTick()

      pointer(sep, 'pointermove', 600); await nextTick()

      expect(loadWidth('canvas')).toBeNull()
    })

    it('remembers the width when the drag ends', async () => {
      const sep = await aCanvasHandle()

      await aDragTo600(sep)

      expect(loadWidth('canvas')).toBe(600)
    })

    it('takes the cover away when the drag ends', async () => {
      const sep = await aCanvasHandle()

      await aDragTo600(sep)

      expect(cover()).toBeNull()
    })

    it('stops marking the page as resizing when the drag ends', async () => {
      const sep = await aCanvasHandle()

      await aDragTo600(sep)

      expect(resizing()).toBe(false)
    })

    it('stops at the limit when dragged past it', async () => {
      const sep = await aCanvasHandle()
      await aDragTo600(sep)

      pointer(sep, 'pointerdown', 600); pointer(sep, 'pointermove', 300); await nextTick()

      expect(now(sep)).toBe('840')
    })

    it('puts the width back on Esc', async () => {
      const sep = await aCanvasHandle()
      await aDragTo600(sep)
      pointer(sep, 'pointerdown', 600); pointer(sep, 'pointermove', 300); await nextTick()

      await press(sep, 'Escape')

      expect(now(sep)).toBe('600')
    })

    it('keeps the remembered width on Esc', async () => {
      const sep = await aCanvasHandle()
      await aDragTo600(sep)
      pointer(sep, 'pointerdown', 600); pointer(sep, 'pointermove', 300); await nextTick()

      await press(sep, 'Escape')

      expect(loadWidth('canvas')).toBe(600)
    })
  })
})
