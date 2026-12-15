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

/** What a kind's view may tell presence (PresenceStage): more about where this person is than the host can see (a caret and selection, what
 *  they're doing: "typing in Who pays what"), and how to go where someone else is (to their caret) when this person follows them: `goTo`
 *  returns false when it can't, and the host scrolls to their window instead. */
export interface CanvasPresenceBridge {
  report(more: Record<string, unknown> | null): void
  goTo(f: ((position: Record<string, unknown>) => boolean) | null): void
  /** where someone's caret is against this person's view (above, below, in it) and how far down the whole it is (0–1), for the pills and
   *  ticks; null when the kind can't tell (the host uses their window instead) */
  locate(f: ((position: Record<string, unknown>) => { edge: 'above' | 'below' | 'in'; at: number } | null) | null): void
}
export const CANVAS_PRESENCE: InjectionKey<CanvasPresenceBridge> = Symbol('canvas-presence')
