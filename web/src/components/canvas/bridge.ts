// What a canvas's view may ask of the canvas host around it (provided by CanvasHost, used by FrameView for the canvas SDK): put words in
// the ask box for the person to send, and mark the tab as needing attention.
import type { InjectionKey } from 'vue'

export interface CanvasHostBridge {
  /** the SDK's reply(text): into the ask box under the canvas; the person sends it */
  reply(text: string): void
  /** the SDK's attention(label): a dot on this canvas's tab, with the label as its title; null clears it */
  attention(label: string | null): void
}
export const CANVAS_HOST: InjectionKey<CanvasHostBridge> = Symbol('canvas-host')
