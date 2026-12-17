// A picture of a whiteboard, or of some of it (whiteboard slice 3, decision 8): a standalone SVG made in the browser from the parts, which an
// export downloads as it is or as a PNG, and which Post to thread sends to the thread as a PNG. It looks like the board: its colours (the board
// tokens, resolved by the page for the theme it's in), sticky colours, pen strokes in each person's colour, arrows from edge to edge, and
// images as the artifacts they show (inlined, so the file stands alone). No foreignObject, no CSS variables and nothing fetched: any SVG
// viewer shows it, and a canvas draws it without being tainted. Pure: the page passes the colours, the images and how wide text is.
import type { Part } from './layout'
import { arrowEnds, boundsOfAll, centre, SECTION_LABEL, type Point, type Rect } from './geometry'
import { penPath } from './pen'

/** The board tokens, resolved to plain colours for the theme the picture is made in. */
export interface BoardColors {
  board: string; ink: string; muted: string; shapeFill: string; shapeLine: string; sectionFill: string; sectionLine: string; stickyInk: string; frame: string
  sticky: Record<string, string>
}

/** The light theme's board, for a picture made without a page to read the tokens from (and tests). */
export const LIGHT: BoardColors = {
  board: '#f6f5f3', ink: '#1a1918', muted: '#6b6966', shapeFill: '#ffffff', shapeLine: 'rgba(26,25,24,0.42)', sectionFill: 'rgba(26,25,24,0.035)',
  sectionLine: 'rgba(26,25,24,0.16)', stickyInk: '#1a1918', frame: 'rgba(26,25,24,0.2)',
  sticky: { yellow: '#fde68a', pink: '#fbcfe8', green: '#bbf7d0', lilac: '#ddd6fe' },
}

export interface PictureOptions {
  colors?: BoardColors
  /** a member's first name (a person's) or handle (an agent's), for a sticky's maker */
  nameOf?: (id: number) => string
  /** a member's colour, for their pen strokes */
  personColor?: (id: number) => string
  /** each image part's picture, as a data URL; an image without one draws as a frame with its name */
  images?: Map<string, string>
  /** how wide a line of text is in board pixels, at this size and weight (the page measures with the board's font) */
  measure?: (text: string, size: number, weight: number) => number
  /** an @font-face rule to put in the picture, so it shows the board's font wherever it's opened */
  fontFace?: string
  /** the space around what's drawn, in board pixels */
  margin?: number
}

export interface Picture { svg: string; width: number; height: number }

const FONT = "'Inter Variable', Inter, system-ui, sans-serif"

/** The parts a picture of a selection holds: what's selected, what a selected section holds, and the arrows whose ends are both in it (or
 *  that are selected and whose ends are there). Without a selection, the whole board. In drawing order. */
export function pictureParts(parts: Part[], selected?: Iterable<string> | null): Part[] {
  const ids = selected ? new Set(selected) : null
  if (!ids || ids.size === 0) return parts
  const sections = new Set(parts.filter(p => p.kind === 'section' && ids.has(p.id)).map(p => p.id))
  const held = new Set(parts.filter(p => p.kind !== 'arrow' && (ids.has(p.id) || p.section != null && sections.has(p.section))).map(p => p.id))
  const endIn = (end: string | undefined) => end == null || held.has(end)
  // an arrow goes with the parts it follows: both of them (or a free end) in the picture
  return parts.filter(p => p.kind !== 'arrow' ? held.has(p.id)
    : (p.from == null || held.has(p.from)) && (p.to == null || held.has(p.to)) && (ids.has(p.id) || p.from != null || p.to != null))
}

/** The selection's name in words, as a post and a file are called: a lone section's name, else what's selected ("3 parts"). */
export function pictureName(parts: Part[], selected?: Iterable<string> | null): string | null {
  const ids = selected ? [...selected] : []
  if (ids.length === 0) return null
  const only = ids.length === 1 ? parts.find(p => p.id === ids[0]) : null
  if (only?.kind === 'section') return (only.text ?? '').trim() || 'Section'
  const shown = pictureParts(parts, ids).filter(p => p.kind !== 'arrow').length
  return shown === 1 ? 'one part' : `${shown} parts`
}

/** A file name from words: "Happy path · Retry flow" → "happy-path-retry-flow". */
export const fileName = (words: string) => words.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu, '-').replace(/^-+|-+$/g, '').slice(0, 80) || 'whiteboard'

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
const n = (v: number) => String(Math.round(v * 10) / 10)
/** A rough width for text when the page can't measure (tests): Inter averages a little over half its size per character. */
const roughly = (text: string, size: number, weight: number) => text.length * size * (weight >= 600 ? 0.58 : 0.54)

/** Text wrapped into lines that fit `width`, at most `max` lines, the last cut with "…" when there's more (and a word wider than the box too). */
export function wrap(text: string, width: number, size: number, weight: number, max: number, measure = roughly): string[] {
  const all: string[] = []
  for (const para of text.replace(/\r/g, '').split('\n')) {
    let line = ''
    for (const word of para.split(/\s+/).filter(Boolean)) {
      const next = line ? `${line} ${word}` : word
      if (!line || measure(next, size, weight) <= width) line = next
      else { all.push(line); line = word }
    }
    all.push(line)
  }
  while (all.length > 1 && !all[all.length - 1]) all.pop()
  const cut = (l: string) => { let s = l; while (s && measure(`${s}…`, size, weight) > width) s = s.slice(0, -1); return `${s.trimEnd()}…` }
  const out = all.slice(0, Math.max(1, max)).map(l => measure(l, size, weight) <= width ? l : cut(l))
  if (all.length > out.length && !out[out.length - 1].endsWith('…')) out[out.length - 1] = cut(out[out.length - 1])
  return out
}

const tilt = (id: string) => (((id.charCodeAt(id.length - 1) * 37) % 7) - 3) * 0.6

/** The picture: what `parts` holds, framed with a margin. */
export function boardPicture(parts: Part[], o: PictureOptions = {}): Picture {
  const c = o.colors ?? LIGHT
  const measure = o.measure ?? roughly
  const byId = new Map(parts.map(p => [p.id, p]))
  const margin = o.margin ?? 32
  const box: Rect = boundsOfAll(parts, byId) ?? { x: 0, y: 0, w: 320, h: 200 }
  const top = parts.some(p => p.kind === 'section' && p.y <= box.y + 1) ? SECTION_LABEL : 0
  const vx = box.x - margin, vy = box.y - top - margin, width = Math.ceil(box.w + margin * 2), height = Math.ceil(box.h + top + margin * 2)
  const out: string[] = []
  const text = (x: number, y: number, s: string, size: number, weight: number, fill: string, anchor = 'start') =>
    `<text x="${n(x)}" y="${n(y)}" font-size="${size}" font-weight="${weight}" fill="${fill}" text-anchor="${anchor}">${esc(s)}</text>`
  const lines = (ls: string[], x: number, y: number, size: number, lineH: number, weight: number, fill: string, anchor = 'start') =>
    ls.map((l, i) => text(x, y + i * lineH, l, size, weight, fill, anchor)).join('')

  for (const p of parts) {
    switch (p.kind) {
      case 'section':
        out.push(`<g data-id="${p.id}"><rect x="${n(p.x)}" y="${n(p.y)}" width="${n(p.w)}" height="${n(p.h)}" rx="14" fill="${c.sectionFill}" stroke="${c.sectionLine}" stroke-width="1.5"/>` +
          text(p.x + 14, p.y - 10, wrap(p.text || 'Section', Math.max(p.w - 28, 40), 15, 600, 1, measure)[0], 15, 600, c.ink) + '</g>')
        break
      case 'image': {
        const src = o.images?.get(p.id)
        out.push(`<g data-id="${p.id}"><rect x="${n(p.x)}" y="${n(p.y)}" width="${n(p.w)}" height="${n(p.h)}" rx="6" fill="${c.shapeFill}" stroke="${c.frame}"/>` +
          (src ? `<image x="${n(p.x)}" y="${n(p.y)}" width="${n(p.w)}" height="${n(p.h)}" preserveAspectRatio="xMidYMid meet" href="${esc(src)}"/>`
            : text(p.x + p.w / 2, p.y + p.h / 2 + 5, wrap(p.text || 'An image', p.w - 16, 13, 500, 1, measure)[0], 13, 500, c.muted, 'middle')) + '</g>')
        break
      }
      case 'stroke': {
        const d = penPath((p.points ?? []).map(([x, y]): Point => [p.x + x, p.y + y]))
        if (d) out.push(`<path data-id="${p.id}" d="${d}" fill="${o.personColor?.(p.by) ?? c.ink}" opacity="0.92"/>`)
        break
      }
      case 'arrow': {
        const e = arrowEnds(p, byId)
        if (!e) break
        const [[x1, y1], [x2, y2]] = e
        const a = Math.atan2(y2 - y1, x2 - x1), h = 9, w = 4.5
        const head = `M${n(x2)} ${n(y2)}L${n(x2 - h * Math.cos(a) + w * Math.sin(a))} ${n(y2 - h * Math.sin(a) - w * Math.cos(a))}L${n(x2 - h * Math.cos(a) - w * Math.sin(a))} ${n(y2 - h * Math.sin(a) + w * Math.cos(a))}Z`
        let label = ''
        if (p.text) {
          const [mx, my] = [(x1 + x2) / 2, (y1 + y2) / 2]
          const lw = measure(p.text, 12.5, 400) + 12
          label = `<rect x="${n(mx - lw / 2)}" y="${n(my - 11)}" width="${n(lw)}" height="20" rx="6" fill="${c.board}"/>` + text(mx, my + 4, p.text, 12.5, 400, c.muted, 'middle')
        }
        out.push(`<g data-id="${p.id}"><path d="M${n(x1)} ${n(y1)}L${n(x2 - 6 * Math.cos(a))} ${n(y2 - 6 * Math.sin(a))}" fill="none" stroke="${c.shapeLine}" stroke-width="1.8"/><path d="${head}" fill="${c.shapeLine}"/>${label}</g>`)
        break
      }
      case 'shape': {
        const [cx, cy] = centre(p)
        const outline = p.shape === 'diamond' ? `<path d="M${n(cx)} ${n(p.y)}L${n(p.x + p.w)} ${n(cy)}L${n(cx)} ${n(p.y + p.h)}L${n(p.x)} ${n(cy)}Z" fill="${c.shapeFill}" stroke="${c.shapeLine}" stroke-width="1.6" stroke-linejoin="round"/>`
          : p.shape === 'ellipse' ? `<ellipse cx="${n(cx)}" cy="${n(cy)}" rx="${n(p.w / 2)}" ry="${n(p.h / 2)}" fill="${c.shapeFill}" stroke="${c.shapeLine}" stroke-width="1.6"/>`
          : `<rect x="${n(p.x)}" y="${n(p.y)}" width="${n(p.w)}" height="${n(p.h)}" rx="${p.shape === 'pill' ? n(p.h / 2) : 10}" fill="${c.shapeFill}" stroke="${c.shapeLine}" stroke-width="1.6"/>`
        // a diamond's and an ellipse's text sits in their middle half
        const inner = p.shape === 'diamond' || p.shape === 'ellipse' ? 0.62 : 1
        const ls = wrap(p.text ?? '', p.w * inner - 16, 14, 500, Math.max(1, Math.floor((p.h * inner - 8) / 18)), measure)
        out.push(`<g data-id="${p.id}">${outline}${lines(ls, cx, cy - (ls.length - 1) * 9 + 5, 14, 18, 500, c.ink, 'middle')}</g>`)
        break
      }
      case 'sticky': {
        const ls = wrap(p.text ?? '', p.w - 22, 13.5, 400, Math.max(1, Math.floor((p.h - 38) / 18)), measure)
        const by = o.nameOf?.(p.by) ?? ''
        const [cx, cy] = centre(p)
        out.push(`<g data-id="${p.id}" transform="rotate(${tilt(p.id)} ${n(cx)} ${n(cy)})"><rect x="${n(p.x + 2)}" y="${n(p.y + 4)}" width="${n(p.w)}" height="${n(p.h)}" rx="3" fill="rgba(0,0,0,0.18)"/>` +
          `<rect x="${n(p.x)}" y="${n(p.y)}" width="${n(p.w)}" height="${n(p.h)}" rx="3" fill="${c.sticky[p.color ?? 'yellow'] ?? c.sticky.yellow}"/>` +
          lines(ls, p.x + 11, p.y + 24, 13.5, 18, 400, c.stickyInk) + (by ? text(p.x + 11, p.y + p.h - 10, by, 10.5, 600, c.stickyInk) : '') + '</g>')
        break
      }
      case 'text': {
        const ls = (p.text ?? '').split('\n')
        out.push(`<g data-id="${p.id}">${lines(ls, p.x + 2, p.y + 20, 18, 24, 500, c.ink)}</g>`)
        break
      }
    }
  }
  const style = `<style>${o.fontFace ?? ''}text{font-family:${FONT};white-space:pre}</style>`
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="${n(vx)} ${n(vy)} ${width} ${height}">${style}` +
    `<rect x="${n(vx)}" y="${n(vy)}" width="${width}" height="${height}" fill="${c.board}"/>${out.join('')}</svg>`
  return { svg, width, height }
}
