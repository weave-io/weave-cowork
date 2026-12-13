// What a canvas's view may ask of the canvas host around it (provided by CanvasHost, used by FrameView for the canvas SDK): put words in
// the ask box for the person to send, and mark the tab as needing attention.
import type { InjectionKey } from 'vue'
import { scheme } from '@/theme'

export interface CanvasHostBridge {
  /** the SDK's reply(text): into the ask box under the canvas; the person sends it */
  reply(text: string): void
  /** the SDK's attention(label): a dot on this canvas's tab, with the label as its title; null clears it */
  attention(label: string | null): void
}
export const CANVAS_HOST: InjectionKey<CanvasHostBridge> = Symbol('canvas-host')

// what CoWork's theme is, as CSS variables for a package's frame: the surfaces, words, lines, the accent and the status colours, and the type
const THEME_VARS = ['--main-bg', '--panel-bg', '--card-bg', '--border', '--border-strong', '--text', '--muted', '--accent', '--accent-text', '--accent-dim',
  '--running', '--running-text', '--idle', '--idle-text', '--error', '--error-text', '--radius-card', '--radius-btn', '--font-sans-stack']
export function frameTheme() {
  const css = getComputedStyle(document.documentElement)
  return { scheme: scheme.value, vars: Object.fromEntries(THEME_VARS.map(v => [v, css.getPropertyValue(v).trim()]).filter(([, x]) => x)) }
}
/** The theme for a frame's address fragment (#theme=…), read by the canvas SDK before the first paint. */
export const encodeTheme = (o: unknown) => btoa(String.fromCharCode(...new TextEncoder().encode(JSON.stringify(o)))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
