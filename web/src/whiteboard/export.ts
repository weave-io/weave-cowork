// A whiteboard's picture in the page (whiteboard slice 3, decision 8): export as PNG or SVG, made here in the browser, and Post to thread, which
// sends the same PNG to the thread as an artifact (POST /api/canvases/{id}/whiteboard/pictures). The picture itself is ./picture (pure); this
// gives it what only a page has: text measured in the board's font, the images' pictures and the font itself inlined so the file stands alone.
// A picture is always in the light theme, as the server draws one for agents: it's read the same by everyone it's posted to, in either theme,
// and in whatever document it's exported into.
import interUrl from '@fontsource-variable/inter/files/inter-latin-wght-normal.woff2?url'
import { avatarColor } from '@/avatarColors'
import { memberById } from '@/store'
import type { Part } from './layout'
import { boardPicture, LIGHT, type Picture } from './picture'

/** An image part's picture, as the board shows it: the artifact's image, for whoever sees the thread. */
export const imageUrl = (p: Pick<Part, 'artifact' | 'version'>) => `/api/artifacts/${p.artifact}/versions/${p.version ?? 1}/image`

let measurer: CanvasRenderingContext2D | null = null
/** How wide text is in the board's font. */
export function measure(text: string, size: number, weight: number): number {
  measurer ??= document.createElement('canvas').getContext('2d')
  if (!measurer) return text.length * size * 0.55
  measurer.font = `${weight} ${size}px "Inter Variable", Inter, system-ui, sans-serif`
  return measurer.measureText(text).width
}

const dataUrl = (blob: Blob) => new Promise<string>((ok, fail) => { const r = new FileReader(); r.onload = () => ok(String(r.result)); r.onerror = () => fail(r.error); r.readAsDataURL(blob) })
const cache = new Map<string, Promise<string | null>>()
const fetched = (url: string, type?: string) => {
  let p = cache.get(url)
  if (!p) {
    p = fetch(url, { credentials: 'same-origin' }).then(async r => r.ok ? dataUrl(type ? new Blob([await r.arrayBuffer()], { type }) : await r.blob()) : null).catch(() => null)
    cache.set(url, p)
  }
  return p
}

/** The pictures of the images among `parts`, inlined. One this person can't open (a thread they don't see: never on their board) is left out. */
export async function imagesOf(parts: Part[]): Promise<Map<string, string>> {
  const out = new Map<string, string>()
  await Promise.all(parts.filter(p => p.kind === 'image' && p.artifact).map(async p => { const d = await fetched(imageUrl(p)); if (d) out.set(p.id, d) }))
  return out
}

const nameOf = (id: number) => { const m = memberById(id); return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : '' }

/** The picture of `parts`, in the light theme, with its font and images inlined. */
export async function pictureOf(parts: Part[]): Promise<Picture> {
  const [images, font] = await Promise.all([imagesOf(parts), fetched(interUrl, 'font/woff2')])
  return boardPicture(parts, {
    colors: LIGHT, measure, images, nameOf, personColor: avatarColor,
    fontFace: font ? `@font-face{font-family:'Inter Variable';font-weight:100 900;src:url(${font}) format('woff2')}` : undefined,
  })
}

/** The most pixels a PNG's longer side has. */
export const MAX_PNG_SIDE = 8000

/** The picture as a PNG, at twice its size (or less, to stay under MAX_PNG_SIDE). */
export async function png(picture: Picture, scale = 2): Promise<Blob> {
  const k = Math.min(scale, MAX_PNG_SIDE / Math.max(picture.width, picture.height))
  const img = new Image()
  img.src = URL.createObjectURL(new Blob([picture.svg], { type: 'image/svg+xml' }))
  try {
    await img.decode()
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(picture.width * k); canvas.height = Math.round(picture.height * k)
    const ctx = canvas.getContext('2d')!
    ctx.drawImage(img, 0, 0, canvas.width, canvas.height)
    return await new Promise<Blob>((ok, fail) => canvas.toBlob(b => b ? ok(b) : fail(new Error('Couldn\'t make the PNG.')), 'image/png'))
  } finally { URL.revokeObjectURL(img.src) }
}

/** Saves a file to this person's computer. */
export function download(blob: Blob, name: string) {
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = name
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(a.href), 10_000)
}

/** An image's size on the board when it's put down: as it is, but no wider than 640 or taller than 480 board pixels. */
export async function placedSize(file: Blob): Promise<{ w: number; h: number }> {
  try {
    const bmp = await createImageBitmap(file)
    const k = Math.min(1, 640 / bmp.width, 480 / bmp.height)
    const size = { w: Math.max(40, Math.round(bmp.width * k)), h: Math.max(30, Math.round(bmp.height * k)) }
    bmp.close()
    return size
  } catch { return { w: 320, h: 240 } }
}
