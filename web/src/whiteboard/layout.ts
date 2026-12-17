// A whiteboard's Yjs layout (./layout.md says it in words; the server reads the same with WhiteboardLayout.cs): the root types, the parts'
// kinds and fields, and their ids. Reading a board gives plain parts; writing one changes only the fields given. Pure of the browser: testable.
import * as Y from 'yjs'

export const LAYOUT_VERSION = 1
/** The root map of parts, by id. */
export const PARTS = 'parts'
/** The root map of the board's own fields: its layout version, and the highest number given for each id letter. */
export const BOARD = 'board'

export type PartKind = 'section' | 'sticky' | 'shape' | 'arrow' | 'text' | 'stroke' | 'image'
export type StickyColor = 'yellow' | 'pink' | 'green' | 'lilac'
export type ShapeKind = 'box' | 'pill' | 'diamond' | 'ellipse'

export const STICKY_COLORS: StickyColor[] = ['yellow', 'pink', 'green', 'lilac']
export const SHAPE_KINDS: ShapeKind[] = ['box', 'pill', 'diamond', 'ellipse']

/** Each kind's id letter: s1, n3, b2. */
export const LETTER: Record<PartKind, string> = { section: 's', sticky: 'n', shape: 'b', arrow: 'a', text: 't', stroke: 'k', image: 'i' }
const KIND_OF_LETTER: Record<string, PartKind> = Object.fromEntries(Object.entries(LETTER).map(([k, l]) => [l, k as PartKind]))
/** Drawing order: sections at the bottom, then images (so a pen can circle what's in a photo), text on top; within a kind, by number. */
export const LAYER: PartKind[] = ['section', 'image', 'stroke', 'arrow', 'shape', 'sticky', 'text']

/** One part as read from the board. Fields a kind doesn't have are absent. */
export interface Part {
  id: string
  kind: PartKind
  by: number
  x: number; y: number; w: number; h: number
  text?: string
  color?: StickyColor
  shape?: ShapeKind
  section?: string
  from?: string; to?: string
  fromX?: number; fromY?: number; toX?: number; toY?: number
  /** a stroke's points, relative to its x, y */
  points?: [number, number][]
  /** an image's artifact (of the board's thread) and its version: the board holds the reference, never the picture */
  artifact?: number; version?: number
}

/** The fields a part is written with (its id and kind aside). */
export type PartFields = Partial<Omit<Part, 'id' | 'kind'>>

const KINDS = new Set<string>(LAYER)
const num = (v: unknown): number | undefined => typeof v === 'number' && Number.isFinite(v) ? v : undefined
const str = (v: unknown): string | undefined => typeof v === 'string' ? v : undefined

/** "x,y x,y …" back into points; anything that isn't a pair of numbers is skipped. */
export function parsePoints(s: string | undefined): [number, number][] {
  if (!s) return []
  const out: [number, number][] = []
  for (const pair of s.trim().split(/\s+/)) {
    const [a, b] = pair.split(',').map(Number)
    if (Number.isFinite(a) && Number.isFinite(b)) out.push([a, b])
  }
  return out
}

/** Points as the layout keeps them: one decimal, "x,y x,y …". */
export const formatPoints = (pts: [number, number][]) => pts.map(([x, y]) => `${round1(x)},${round1(y)}`).join(' ')
const round1 = (n: number) => Math.round(n * 10) / 10

/** The number in an id (n3 → 3), or 0 for one that isn't a board id. */
export function idNumber(id: string): number {
  const m = /^[a-z]([1-9][0-9]*)$/.exec(id)
  return m ? Number(m[1]) : 0
}

/** One part's map as a Part, or null for one a reader can't use (an unknown kind, a missing place). */
export function readPart(id: string, m: Y.Map<unknown>): Part | null {
  const kind = str(m.get('kind'))
  if (!kind || !KINDS.has(kind)) return null
  const p: Part = { id, kind: kind as PartKind, by: num(m.get('by')) ?? 0, x: num(m.get('x')) ?? 0, y: num(m.get('y')) ?? 0, w: num(m.get('w')) ?? 0, h: num(m.get('h')) ?? 0 }
  const text = str(m.get('text')); if (text != null) p.text = text
  if (p.kind === 'sticky') p.color = (STICKY_COLORS as string[]).includes(str(m.get('color')) ?? '') ? m.get('color') as StickyColor : 'yellow'
  if (p.kind === 'shape') p.shape = (SHAPE_KINDS as string[]).includes(str(m.get('shape')) ?? '') ? m.get('shape') as ShapeKind : 'box'
  const section = str(m.get('section')); if (section && p.kind !== 'section' && p.kind !== 'arrow') p.section = section
  if (p.kind === 'arrow') {
    const from = str(m.get('from')), to = str(m.get('to'))
    if (from) p.from = from; else { p.fromX = num(m.get('fromX')) ?? 0; p.fromY = num(m.get('fromY')) ?? 0 }
    if (to) p.to = to; else { p.toX = num(m.get('toX')) ?? 0; p.toY = num(m.get('toY')) ?? 0 }
  }
  if (p.kind === 'stroke') p.points = parsePoints(str(m.get('points')))
  if (p.kind === 'image') { p.artifact = num(m.get('artifact')) ?? 0; p.version = num(m.get('version')) ?? 1 }
  return p
}

/** Drawing order: by layer, then by number. */
export const byLayer = (a: Part, b: Part) => LAYER.indexOf(a.kind) - LAYER.indexOf(b.kind) || idNumber(a.id) - idNumber(b.id) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0)

/** Every part of a board, in drawing order. An arrow whose part is gone, and a part that names a section that isn't there, are read without it. */
export function readBoard(doc: Y.Doc): Part[] {
  const parts: Part[] = []
  doc.getMap<Y.Map<unknown>>(PARTS).forEach((m, id) => { if (m instanceof Y.Map) { const p = readPart(id, m); if (p) parts.push(p) } })
  const ids = new Map(parts.map(p => [p.id, p]))
  const kept = parts.filter(p => p.kind !== 'arrow' || (!p.from || ids.has(p.from)) && (!p.to || ids.has(p.to)))
  for (const p of kept) if (p.section && ids.get(p.section)?.kind !== 'section') delete p.section
  return kept.sort(byLayer)
}

// ---- writing ----

/** The next id for a kind: one more than the highest given (the board's counter) or on the board now. */
export function nextId(doc: Y.Doc, kind: PartKind): string {
  const letter = LETTER[kind]
  let high = num(doc.getMap(BOARD).get(letter)) ?? 0
  doc.getMap(PARTS).forEach((_, id) => { if (id[0] === letter) high = Math.max(high, idNumber(id)) })
  return `${letter}${high + 1}`
}

function setFields(m: Y.Map<unknown>, fields: PartFields) {
  for (const [k, v] of Object.entries(fields)) {
    if (v === undefined || v === null) { if (m.has(k)) m.delete(k); continue }
    const value = k === 'points' ? formatPoints(v as [number, number][]) : typeof v === 'number' ? round1(v) : v
    if (m.get(k) !== value) m.set(k, value)
  }
}

/** Adds a part (in the caller's transaction, or one of its own with `origin`) and returns its id. */
export function addPart(doc: Y.Doc, kind: PartKind, fields: PartFields, origin?: unknown): string {
  let id = ''
  doc.transact(() => {
    id = nextId(doc, kind)
    const m = new Y.Map<unknown>()
    doc.getMap(PARTS).set(id, m)
    m.set('kind', kind)
    setFields(m, fields)
    const board = doc.getMap(BOARD)
    if (board.get('layout') !== LAYOUT_VERSION) board.set('layout', LAYOUT_VERSION)
    board.set(LETTER[kind], idNumber(id))
  }, origin)
  return id
}

/** Changes the given fields of parts; a field given as null or undefined is taken away. A part that's gone is skipped. */
export function updateParts(doc: Y.Doc, changes: Record<string, PartFields>, origin?: unknown) {
  const parts = doc.getMap<Y.Map<unknown>>(PARTS)
  doc.transact(() => { for (const [id, f] of Object.entries(changes)) { const m = parts.get(id); if (m instanceof Y.Map) setFields(m, f) } }, origin)
}

/** Deletes parts, the arrows that follow them, and lets go of what a deleted section held. */
export function removeParts(doc: Y.Doc, ids: string[], origin?: unknown) {
  const parts = doc.getMap<Y.Map<unknown>>(PARTS)
  const gone = new Set(ids)
  doc.transact(() => {
    parts.forEach((m, id) => {
      if (!(m instanceof Y.Map)) return
      if (m.get('kind') === 'arrow' && (gone.has(m.get('from') as string) || gone.has(m.get('to') as string))) gone.add(id)
    })
    parts.forEach((m, id) => { if (m instanceof Y.Map && !gone.has(id) && gone.has(m.get('section') as string)) m.delete('section') })
    for (const id of gone) parts.delete(id)
  }, origin)
}

/** How long a part this browser added is watched for losing its id: longer than an edit takes to reach everyone. */
export const WATCH_OWN_MS = 15_000

/** Parts this browser added lately, watched for losing their id to someone else's added at the same moment (Yjs keeps one part under an id):
 *  each one lost is put back under the next free id, with its fields as they were just before, and this browser's arrows and parts that named
 *  it follow. `before` is called before someone else's change is merged (the fields as they are then), `rescue` after it. */
export class OwnParts {
  private watched = new Map<string, { map: Y.Map<unknown>; fields: Record<string, unknown>; at: number }>()
  constructor(private doc: Y.Doc, private now: () => number = Date.now) {}

  added(id: string) {
    const map = this.doc.getMap<Y.Map<unknown>>(PARTS).get(id)
    if (map instanceof Y.Map) this.watched.set(id, { map, fields: Object.fromEntries(map.entries()), at: this.now() })
  }

  before() {
    const parts = this.doc.getMap<Y.Map<unknown>>(PARTS), now = this.now()
    for (const [id, w] of this.watched) {
      if (now - w.at > WATCH_OWN_MS || parts.get(id) !== w.map) { if (now - w.at > WATCH_OWN_MS) this.watched.delete(id); continue }
      w.fields = Object.fromEntries(w.map.entries())
    }
  }

  /** Puts back what lost its id; returns the old ids and their new ones. */
  rescue(origin?: unknown): Record<string, string> {
    const parts = this.doc.getMap<Y.Map<unknown>>(PARTS)
    const moved: Record<string, string> = {}
    for (const [id, w] of [...this.watched]) {
      if (parts.get(id) === w.map) continue
      this.watched.delete(id)
      // deleted rather than replaced: nothing to put back
      if (!parts.has(id)) continue
      const { kind, ...fields } = w.fields
      if (!KINDS.has(kind as string)) continue
      if (typeof fields.points === 'string') fields.points = parsePoints(fields.points)
      moved[id] = addPart(this.doc, kind as PartKind, fields as PartFields, origin)
      this.added(moved[id])
    }
    if (Object.keys(moved).length) this.doc.transact(() => {
      for (const [, w] of this.watched) {
        for (const end of ['from', 'to', 'section']) { const was = w.map.get(end) as string | undefined; if (was && moved[was]) w.map.set(end, moved[was]) }
      }
    }, origin)
    return moved
  }
}
