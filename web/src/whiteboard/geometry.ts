// The whiteboard's geometry, pure of the browser: where things are and what a point or a box touches, the view (pan and zoom), arrows that
// follow their ends, and sections that hold what's in them (moving one moves its contents; putting a part down in one puts it in it).
import type { Part, PartFields } from './layout'

export type Point = [number, number]
export interface Rect { x: number; y: number; w: number; h: number }
/** What a person sees: the board point at the screen's top left, and how many screen pixels a board pixel is. */
export interface View { x: number; y: number; zoom: number }

export const MIN_ZOOM = 0.1
export const MAX_ZOOM = 4
export const clampZoom = (z: number) => Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, z))

export const toWorld = (v: View, sx: number, sy: number): Point => [v.x + sx / v.zoom, v.y + sy / v.zoom]
export const toScreen = (v: View, wx: number, wy: number): Point => [(wx - v.x) * v.zoom, (wy - v.y) * v.zoom]
/** The board rectangle a view shows on a screen this size. */
export const visible = (v: View, width: number, height: number): Rect => ({ x: v.x, y: v.y, w: width / v.zoom, h: height / v.zoom })

/** Zooms by `factor` keeping the board point under the screen point where it is. */
export function zoomAt(v: View, sx: number, sy: number, factor: number): View {
  const zoom = clampZoom(v.zoom * factor)
  const [wx, wy] = toWorld(v, sx, sy)
  return { x: wx - sx / zoom, y: wy - sy / zoom, zoom }
}

/** The view that shows `r` whole, centred, on a screen this size, with a margin (in screen pixels) around it. */
export function fit(r: Rect, width: number, height: number, margin = 0): View {
  const zoom = clampZoom(Math.min((width - margin * 2) / Math.max(r.w, 1), (height - margin * 2) / Math.max(r.h, 1)))
  return { x: r.x + r.w / 2 - width / 2 / zoom, y: r.y + r.h / 2 - height / 2 / zoom, zoom }
}

export const centre = (r: Rect): Point => [r.x + r.w / 2, r.y + r.h / 2]
export const contains = (r: Rect, [x, y]: Point) => x >= r.x && x <= r.x + r.w && y >= r.y && y <= r.y + r.h
const overlaps = (a: Rect, b: Rect) => a.x <= b.x + b.w && b.x <= a.x + a.w && a.y <= b.y + b.h && b.y <= a.y + a.h
/** A rectangle from two corners, whichever way it was dragged. */
export const rectFrom = ([x1, y1]: Point, [x2, y2]: Point): Rect => ({ x: Math.min(x1, x2), y: Math.min(y1, y2), w: Math.abs(x2 - x1), h: Math.abs(y2 - y1) })

/** Where the line from a part's middle towards `toward` leaves its outline (a diamond's and an ellipse's own, else its box). */
export function edgePoint(p: Part, toward: Point): Point {
  const [cx, cy] = centre(p), dx = toward[0] - cx, dy = toward[1] - cy
  if (!dx && !dy) return [cx, cy]
  const a = p.w / 2, b = p.h / 2
  let t: number
  if (p.kind === 'shape' && p.shape === 'diamond') t = 1 / (Math.abs(dx) / a + Math.abs(dy) / b)
  else if (p.kind === 'shape' && p.shape === 'ellipse') t = 1 / Math.sqrt((dx * dx) / (a * a) + (dy * dy) / (b * b))
  else t = Math.min(dx ? a / Math.abs(dx) : Infinity, dy ? b / Math.abs(dy) : Infinity)
  return [cx + dx * t, cy + dy * t]
}

/** An arrow's two ends as drawn now: each from the edge of the part it follows, towards the other end; or where a free end is. Null when a
 *  part it follows is gone. */
export function arrowEnds(a: Part, byId: Map<string, Part>): [Point, Point] | null {
  const from = a.from ? byId.get(a.from) : null, to = a.to ? byId.get(a.to) : null
  if (a.from && !from || a.to && !to) return null
  const fromMid: Point = from ? centre(from) : [a.fromX ?? 0, a.fromY ?? 0]
  const toMid: Point = to ? centre(to) : [a.toX ?? 0, a.toY ?? 0]
  return [from ? edgePoint(from, toMid) : fromMid, to ? edgePoint(to, fromMid) : toMid]
}

/** The rectangle a part covers (an arrow's, from its ends). */
export function boundsOf(p: Part, byId: Map<string, Part>): Rect {
  if (p.kind !== 'arrow') return { x: p.x, y: p.y, w: p.w, h: p.h }
  const ends = arrowEnds(p, byId)
  return ends ? rectFrom(ends[0], ends[1]) : { x: 0, y: 0, w: 0, h: 0 }
}

/** The rectangle around several parts, or null for none. */
export function boundsOfAll(parts: Part[], byId: Map<string, Part>): Rect | null {
  if (!parts.length) return null
  const rs = parts.map(p => boundsOf(p, byId))
  const x = Math.min(...rs.map(r => r.x)), y = Math.min(...rs.map(r => r.y))
  return { x, y, w: Math.max(...rs.map(r => r.x + r.w)) - x, h: Math.max(...rs.map(r => r.y + r.h)) - y }
}

export function distanceToSegment([px, py]: Point, [ax, ay]: Point, [bx, by]: Point): number {
  const dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy
  const t = len ? Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / len)) : 0
  return Math.hypot(px - (ax + t * dx), py - (ay + t * dy))
}

/** How far a section's name sits above its area, in board pixels: the name is part of the section. */
export const SECTION_LABEL = 28

/** Whether a board point touches a part, within `slop` board pixels for thin ones (arrows, strokes). */
export function touches(p: Part, pt: Point, byId: Map<string, Part>, slop: number): boolean {
  switch (p.kind) {
    case 'arrow': { const e = arrowEnds(p, byId); return !!e && distanceToSegment(pt, e[0], e[1]) <= slop }
    case 'stroke': {
      const pts = (p.points ?? []).map(([x, y]): Point => [p.x + x, p.y + y])
      if (pts.length === 1) return Math.hypot(pt[0] - pts[0][0], pt[1] - pts[0][1]) <= slop
      for (let i = 1; i < pts.length; i++) if (distanceToSegment(pt, pts[i - 1], pts[i]) <= slop) return true
      return false
    }
    case 'section': return contains({ x: p.x, y: p.y - SECTION_LABEL, w: p.w, h: p.h + SECTION_LABEL }, pt)
    case 'shape': {
      const [cx, cy] = centre(p), dx = Math.abs(pt[0] - cx), dy = Math.abs(pt[1] - cy), a = p.w / 2, b = p.h / 2
      if (p.shape === 'diamond') return dx / a + dy / b <= 1
      if (p.shape === 'ellipse') return (dx * dx) / (a * a) + (dy * dy) / (b * b) <= 1
      return contains(p, pt)
    }
    default: return contains(p, pt)
  }
}

/** The part on top at a board point (parts in drawing order), or null. */
export function hitTest(parts: Part[], pt: Point, slop = 6): Part | null {
  const byId = new Map(parts.map(p => [p.id, p]))
  for (let i = parts.length - 1; i >= 0; i--) if (touches(parts[i], pt, byId, slop)) return parts[i]
  return null
}

/** The parts a box drawn on the board takes in: wholly inside it (a section, by its area). */
export function inside(parts: Part[], box: Rect): Part[] {
  const byId = new Map(parts.map(p => [p.id, p]))
  return parts.filter(p => { const r = boundsOf(p, byId); return overlaps(box, r) && r.x >= box.x && r.y >= box.y && r.x + r.w <= box.x + box.w && r.y + r.h <= box.y + box.h })
}

// ---- sections ----

/** The section that would hold something whose middle is here: the smallest that holds the point, or null. */
export function sectionAt(parts: Part[], pt: Point, except: Set<string> = new Set()): Part | null {
  let best: Part | null = null
  for (const s of parts) if (s.kind === 'section' && !except.has(s.id) && contains(s, pt) && (!best || s.w * s.h < best.w * best.h)) best = s
  return best
}

/** Whether a kind is held by sections (arrows go where their ends go; sections aren't in sections). */
export const heldBySections = (p: Part) => p.kind !== 'section' && p.kind !== 'arrow'

/** What moving parts by dx, dy changes: each moved part's place, everything a moved section holds, and the free ends of moved arrows. */
export function moveBy(parts: Part[], ids: Iterable<string>, dx: number, dy: number): Record<string, PartFields> {
  const moving = new Set(ids)
  for (const p of parts) if (p.section && moving.has(p.section)) moving.add(p.id)
  const out: Record<string, PartFields> = {}
  for (const p of parts) {
    if (!moving.has(p.id)) continue
    if (p.kind !== 'arrow') { out[p.id] = { x: p.x + dx, y: p.y + dy }; continue }
    const f: PartFields = {}
    if (!p.from) { f.fromX = (p.fromX ?? 0) + dx; f.fromY = (p.fromY ?? 0) + dy }
    if (!p.to) { f.toX = (p.toX ?? 0) + dx; f.toY = (p.toY ?? 0) + dy }
    if (Object.keys(f).length) out[p.id] = f
  }
  return out
}

/** Which section holds each of these parts now they're put down where they are (their middles), as changes to their `section` (null: none). */
export function settle(parts: Part[], ids: Iterable<string>): Record<string, PartFields> {
  const byId = new Map(parts.map(p => [p.id, p]))
  const out: Record<string, PartFields> = {}
  const put = new Set(ids)
  for (const id of put) {
    const p = byId.get(id)
    if (!p || !heldBySections(p)) continue
    // a part moved with its section stays in it
    if (p.section && put.has(p.section)) continue
    const s = sectionAt(parts, centre(p))?.id
    if ((s ?? undefined) !== p.section) out[id] = { section: s ?? null } as PartFields
  }
  return out
}

/** A section drawn or resized to `area` takes in what has its middle in it (and isn't in a smaller section there), and lets go of what no
 *  longer does: changes to their `section`. */
export function gather(parts: Part[], sectionId: string, area: Rect): Record<string, PartFields> {
  const out: Record<string, PartFields> = {}
  const others = parts.filter(s => s.kind === 'section' && s.id !== sectionId)
  for (const p of parts) {
    if (!heldBySections(p)) continue
    const mid = centre(p)
    const inArea = contains(area, mid)
    const smaller = others.find(s => contains(s, mid) && s.w * s.h < area.w * area.h)
    if (inArea && !smaller && p.section !== sectionId) out[p.id] = { section: sectionId }
    else if (!inArea && p.section === sectionId) out[p.id] = { section: sectionAt(others, mid)?.id ?? null } as PartFields
  }
  return out
}

// ---- strokes ----

/** A pen stroke's points (on the board) as the layout keeps them: its box, and its points relative to the box's corner. */
export function strokeOf(points: Point[], pad = 2): { x: number; y: number; w: number; h: number; points: Point[] } {
  const xs = points.map(p => p[0]), ys = points.map(p => p[1])
  const x = Math.min(...xs) - pad, y = Math.min(...ys) - pad
  return { x, y, w: Math.max(...xs) + pad - x, h: Math.max(...ys) + pad - y, points: points.map(([px, py]): Point => [px - x, py - y]) }
}

/** The name of the section a board point is in, for where someone is ("in Happy path"). */
export function sectionNameAt(parts: Part[], pt: Point): string | null {
  return sectionAt(parts, pt)?.text?.trim() || null
}
