<script setup lang="ts">
import { computed, inject, nextTick, onBeforeUnmount, onMounted, reactive, ref, shallowRef, watch } from 'vue'
import * as Y from 'yjs'
import { MousePointer2, Hand, PenLine, Square, MoveUpRight, Type, Frame, Trash2, Pencil, Undo2, X, Image as ImageIcon, Send, Download, WandSparkles, Workflow, ListChecks } from 'lucide-vue-next'
import { holdDocument, releaseDocument, REMOTE, type SharedDocument } from '@/documents'
import type { CanvasData } from '@/canvases'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { isPhone } from '@/layout'
import { entryOf, followingIn, othersOn, stopFollowing } from '@/presence'
import { Spinner } from '@/components/ui/spinner'
import { CANVAS_PRESENCE } from '../bridge'
import { addPart, OwnParts, PARTS, readBoard, removeParts, SHAPE_KINDS, STICKY_COLORS, updateParts, type Part, type PartFields, type PartKind, type ShapeKind, type StickyColor } from '@/whiteboard/layout'
import {
  arrowEnds, boundsOf, boundsOfAll, centre, fit, gather, hitTest, inside, moveBy, rectFrom, SECTION_LABEL, sectionNameAt, settle, strokeOf, toScreen, toWorld,
  visible, zoomAt, type Point, type Rect, type View,
} from '@/whiteboard/geometry'
import { penPath } from '@/whiteboard/pen'
import { boards, openQuestions, partLabel, selectionWords, stepToShow, type BoardStep } from '@/whiteboard/agents'
import { fileName, pictureName, pictureParts } from '@/whiteboard/picture'
import { download, imageUrl, pictureOf, placedSize, png } from '@/whiteboard/export'
import { TURN_INTO, turnedIntoByPart, turnIntoAgent, turnIntoBody, type TurnIntoKind } from '@/whiteboard/turnInto'
import { openInCanvas } from '@/artifacts'
import { newClientId } from '@/sending'
import { side } from '@/sideConversations'
import { post, upload } from '@/api'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Button } from '@/components/ui/button'
import { loadCanvas } from '@/canvases'
import { toast } from '@/toast'
import MemberAvatar from '@/components/MemberAvatar.vue'

// The Whiteboard kind's body (ideas/whiteboard, slice 1; mockups/cowork/whiteboard.html): the board everyone draws on (its shared state, held
// while this shows it), drawn as SVG over an endless dotted board. Tools down the left (along the bottom on a phone): select, move around, pen,
// sticky, shape, arrow, text, section. Pan with the hand, space, a drag on the empty board on a phone, or the wheel; zoom with ctrl and the wheel,
// a trackpad's pinch or two fingers. Everyone else on the board shows as a cursor in their colour with their name (an agent's label a rounded
// square); where this person looks and points is presence, never stored. Following someone, this view goes where theirs goes (PresenceStage
// stops following on your own scroll, click or Esc). Undo and redo take back this person's own changes. Read only in an archived thread.
// Agents (slice 2): what's selected is what the ask box quotes; an agent's latest step shows in a bar under the board with "Undo …'s change"
// (and Redo), which anyone who sees the thread may click; the parts an agent's open questions in the thread are about are ringed in its colour
// with a question mark until a person replies; a cite's chip in the thread brings this board to its part.
// Pictures and versions (slice 3): an image dropped, pasted or picked with the image tool becomes an artifact of the thread, and the board holds
// its reference; what's selected can be posted to the thread as a picture or exported as PNG or SVG (the whole board from the canvas's menu,
// which also names a version); an earlier version (`earlier`: named, or one its edits were grouped into) shows read only, from its state then.
// Turn into (slice 4): on a selection, "Turn into…" a Diagram or a Plan gives the work to an agent in the thread as this person's mention, quoting
// the parts; what parts turned into shows by them (under a section's name), and takes you to it.
const props = defineProps<{ canvas: CanvasData; tab: string; threadId: number; earlier?: { words: string; named: number | null; state: string | null } | null }>()
const presence = inject(CANVAS_PRESENCE, null)

/** This browser's own changes: what undo takes back. */
const LOCAL = Symbol('whiteboard-local')

// ---- the board's shared state ----
const shared = shallowRef<SharedDocument | null>(null)
const tick = ref(0)
let undo: Y.UndoManager | null = null
let own: OwnParts | null = null
let offs: (() => void)[] = []
function hold(id: number | null) {
  for (const off of offs) off()
  offs = []
  undo?.destroy(); undo = null; own = null
  if (shared.value) { releaseDocument(shared.value.canvasId); shared.value = null }
  if (id == null) return
  const d = holdDocument(id)
  shared.value = d
  const parts = d.doc.getMap(PARTS)
  const changed = () => { tick.value++ }
  parts.observeDeep(changed)
  offs.push(() => parts.unobserveDeep(changed), d.onChange(changed))
  undo = new Y.UndoManager(parts, { trackedOrigins: new Set([LOCAL]), captureTimeout: 600 })
  const mine = own = new OwnParts(d.doc)
  const before = (tr: Y.Transaction) => { if (tr.origin === REMOTE) mine.before() }
  const after = (tr: Y.Transaction) => { if (tr.origin === REMOTE) queueMicrotask(() => { const moved = mine.rescue(LOCAL); renamed(moved) }) }
  d.doc.on('beforeTransaction', before); d.doc.on('afterTransaction', after)
  offs.push(() => { d.doc.off('beforeTransaction', before); d.doc.off('afterTransaction', after) })
}
// an earlier version is shown from its state then, held by nobody; the board as it is now is held while it shows
watch(() => props.earlier ? null : props.canvas.id, hold, { immediate: true })
onBeforeUnmount(() => hold(null))
const earlierDoc = shallowRef<Y.Doc | null>(null)
watch(() => props.earlier?.state ?? null, state => {
  earlierDoc.value?.destroy()
  if (!state) { earlierDoc.value = null; return }
  const d = new Y.Doc()
  Y.applyUpdate(d, Uint8Array.from(atob(state), ch => ch.charCodeAt(0)))
  earlierDoc.value = d
}, { immediate: true })
onBeforeUnmount(() => earlierDoc.value?.destroy())

const opened = computed(() => { void tick.value; return props.earlier ? !!earlierDoc.value : !!shared.value?.opened })
const error = computed(() => { void tick.value; return props.earlier ? null : shared.value?.error ?? null })
const parts = computed<Part[]>(() => {
  void tick.value
  if (props.earlier) return earlierDoc.value ? readBoard(earlierDoc.value) : []
  return shared.value?.opened ? readBoard(shared.value.doc) : []
})
const byId = computed(() => new Map(parts.value.map(p => [p.id, p])))
const editable = computed(() => !props.earlier && props.canvas.can.write && props.canvas.status === 'open')
const archived = computed(() => !!props.canvas.archived)
const doc = () => shared.value!.doc
const me = () => store.meId ?? 0

function add(kind: PartKind, fields: PartFields): string {
  const id = addPart(doc(), kind, { ...fields, by: me() }, LOCAL)
  own?.added(id)
  return id
}
const change = (changes: Record<string, PartFields>) => { if (Object.keys(changes).length) updateParts(doc(), changes, LOCAL) }
/** a part of this browser's came back under another id (someone took its id at the same moment): follow it */
function renamed(moved: Record<string, string>) {
  if (!Object.keys(moved).length) return
  selected.value = new Set([...selected.value].map(id => moved[id] ?? id))
  if (editing.value && moved[editing.value]) editing.value = moved[editing.value]
}

// ---- the view: pan and zoom ----
const root = ref<HTMLElement | null>(null)
const size = reactive({ w: 800, h: 600 })
const view = ref<View>({ x: -60, y: -60, zoom: 1 })
let fitted = false
let ro: ResizeObserver | null = null
onMounted(() => {
  const measure = () => { const r = root.value?.getBoundingClientRect(); if (r && r.width) { size.w = r.width; size.h = r.height } }
  measure()
  if (typeof ResizeObserver !== 'undefined' && root.value) { ro = new ResizeObserver(measure); ro.observe(root.value) }
})
onBeforeUnmount(() => ro?.disconnect())
/** the whole board in view, no closer than 100% */
function fitAll() {
  const r = boundsOfAll(parts.value, byId.value)
  if (!r) { view.value = { x: -size.w / 2 + 200, y: -size.h / 2 + 150, zoom: 1 }; return }
  const v = fit({ x: r.x, y: r.y - SECTION_LABEL, w: r.w, h: r.h + SECTION_LABEL }, size.w, size.h, isPhone.value ? 24 : 60)
  view.value = v.zoom > 1 ? fit({ ...r, x: r.x + r.w / 2 - size.w / 2, y: r.y + r.h / 2 - size.h / 2, w: size.w, h: size.h }, size.w, size.h) : v
}
watch(opened, o => { if (o && !fitted) { fitted = true; void nextTick(fitAll) } }, { immediate: true })
const zoomBy = (factor: number) => { view.value = zoomAt(view.value, size.w / 2, size.h / 2, factor) }
const pct = computed(() => `${Math.round(view.value.zoom * 100)}%`)
const worldTransform = computed(() => `scale(${view.value.zoom}) translate(${-view.value.x} ${-view.value.y})`)
const sx = (x: number) => (x - view.value.x) * view.value.zoom
const sy = (y: number) => (y - view.value.y) * view.value.zoom

// ---- tools ----
type Tool = 'select' | 'hand' | 'pen' | 'sticky' | 'shape' | 'arrow' | 'text' | 'section' | 'image'
const tool = ref<Tool>('select')
const TOOLS: { id: Tool; label: string; key: string; wide?: boolean }[] = [
  { id: 'select', label: 'Select', key: 'V' }, { id: 'hand', label: 'Move around', key: 'H', wide: true },
  { id: 'pen', label: 'Pen', key: 'P' }, { id: 'sticky', label: 'Sticky', key: 'S' },
  { id: 'shape', label: 'Shape', key: 'R', wide: true }, { id: 'arrow', label: 'Arrow', key: 'A', wide: true },
  { id: 'text', label: 'Text', key: 'T' }, { id: 'section', label: 'Section', key: 'F', wide: true },
  // not a mode: it picks image files, put in the middle of the view
  { id: 'image', label: 'Image', key: 'I', wide: true },
]
const toolIcons = { select: MousePointer2, hand: Hand, pen: PenLine, shape: Square, arrow: MoveUpRight, text: Type, section: Frame, image: ImageIcon } as const
function pickTool(t: Tool) { if (t === 'image') imageInput.value?.click(); else tool.value = t }
const shownTools = computed(() => TOOLS.filter(t => !(isPhone.value && t.wide)))
const stickyColor = ref<StickyColor>('yellow')
watch(isPhone, p => { if (p && TOOLS.find(t => t.id === tool.value)?.wide) tool.value = 'select' })

// ---- selection and editing ----
const selected = ref(new Set<string>())
const editing = ref<string | null>(null)
const selection = computed(() => parts.value.filter(p => selected.value.has(p.id)))
// on a phone: stickies, text, shapes and drawings; sections and arrows wait for a wider screen
const selectable = (p: Part) => !isPhone.value || p.kind !== 'section' && p.kind !== 'arrow'
watch(parts, ps => {
  const ids = new Set(ps.map(p => p.id))
  if ([...selected.value].some(id => !ids.has(id))) selected.value = new Set([...selected.value].filter(id => ids.has(id)))
  if (editing.value && !ids.has(editing.value)) editing.value = null
})
function select(ids: string[], add = false) { selected.value = new Set(add ? [...selected.value, ...ids] : ids) }
// what the ask box quotes (decision 12): this board's selection
watch(selected, s => { boards.selection[props.canvas.id] = [...s] }, { immediate: true })
// its parts' words, live, for the ask box and cites' chips
watch(parts, ps => { if (opened.value) boards.parts[props.canvas.id] = Object.fromEntries(ps.map(p => [p.id, { kind: p.kind, label: partLabel(p.kind, p.text) }])) }, { immediate: true })
onBeforeUnmount(() => { delete boards.selection[props.canvas.id]; delete boards.parts[props.canvas.id] })

// ---- gestures ----
type Gesture =
  | { kind: 'pan'; start: Point; from: View }
  | { kind: 'move'; start: Point; ids: string[]; base: Part[]; moved: boolean }
  | { kind: 'resize'; id: string; corner: 'nw' | 'ne' | 'sw' | 'se'; base: Part }
  | { kind: 'marquee'; start: Point; now: Point }
  | { kind: 'pen'; points: Point[] }
  | { kind: 'draw'; tool: 'shape' | 'section'; start: Point; now: Point }
  | { kind: 'arrow'; from: string | null; start: Point; now: Point }
  | { kind: 'place'; tool: 'sticky' | 'text'; at: Point; screen: Point }
  | { kind: 'tap'; part: string; screen: Point }
const gesture = shallowRef<Gesture | null>(null)
const pointers = new Map<number, Point>()
let pinch: { dist: number; mid: Point; from: View } | null = null
let spaceDown = false
const pointer = ref<Point | null>(null)

const local = (e: PointerEvent | WheelEvent | MouseEvent): Point => { const r = root.value!.getBoundingClientRect(); return [e.clientX - r.left, e.clientY - r.top] }
const world = (s: Point): Point => toWorld(view.value, s[0], s[1])
const slop = () => 6 / view.value.zoom
const hit = (w: Point) => { const p = hitTest(parts.value, w, slop()); return p && selectable(p) ? p : null }

function startPinch() {
  const [a, b] = [...pointers.values()]
  pinch = { dist: Math.hypot(a[0] - b[0], a[1] - b[1]), mid: [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], from: { ...view.value } }
  gesture.value = null
}

function onDown(e: PointerEvent) {
  if (!opened.value || (e.target as Element).closest('[data-board-chrome]')) return
  if (editing.value) finishEditing()
  root.value?.focus({ preventScroll: true })
  const s = local(e)
  pointers.set(e.pointerId, s)
  root.value?.setPointerCapture?.(e.pointerId)
  if (pointers.size === 2) { startPinch(); return }
  if (pointers.size > 2) return
  const w = world(s)
  const touch = e.pointerType === 'touch'
  if (e.button === 1 || e.button === 2 || spaceDown || tool.value === 'hand' || !editable.value && tool.value !== 'select') {
    gesture.value = { kind: 'pan', start: s, from: { ...view.value } }; return
  }
  undo?.stopCapturing()
  switch (tool.value) {
    case 'pen': gesture.value = { kind: 'pen', points: [w] }; return
    case 'sticky': case 'text': gesture.value = { kind: 'place', tool: tool.value, at: w, screen: s }; return
    case 'shape': case 'section': gesture.value = { kind: 'draw', tool: tool.value, start: w, now: w }; return
    case 'arrow': {
      const from = hitTest(parts.value, w, slop())
      gesture.value = { kind: 'arrow', from: from && from.kind !== 'arrow' ? from.id : null, start: w, now: w }; return
    }
  }
  // select
  const handle = (e.target as Element).closest('[data-handle]')?.getAttribute('data-handle') as 'nw' | 'ne' | 'sw' | 'se' | null
  if (handle && selection.value.length === 1 && editable.value) { gesture.value = { kind: 'resize', id: selection.value[0].id, corner: handle, base: { ...selection.value[0] } }; return }
  const p = hit(w)
  if (!p) {
    if (!e.shiftKey) select([])
    gesture.value = touch || isPhone.value ? { kind: 'pan', start: s, from: { ...view.value } } : { kind: 'marquee', start: w, now: w }
    return
  }
  if (e.shiftKey && !isPhone.value) { const now = new Set(selected.value); if (now.has(p.id)) now.delete(p.id); else now.add(p.id); selected.value = now; return }
  // on a touch screen a drag on something not selected moves the board, so looking around never moves a sticky by mistake
  if (touch && !selected.value.has(p.id)) { select([p.id]); gesture.value = { kind: 'pan', start: s, from: { ...view.value } }; return }
  // a touch on the one thing already selected, without moving, edits its text
  const onlyThis = selected.value.has(p.id) && selected.value.size === 1
  if (!selected.value.has(p.id)) select([p.id])
  if (!editable.value) return
  gesture.value = touch && onlyThis ? { kind: 'tap', part: p.id, screen: s } : { kind: 'move', start: w, ids: [...selected.value], base: parts.value, moved: false }
}

function onMove(e: PointerEvent) {
  const s = local(e)
  if (e.pointerType === 'mouse' || pointers.has(e.pointerId)) { pointer.value = world(s); sayWhere() }
  if (!pointers.has(e.pointerId)) return
  pointers.set(e.pointerId, s)
  if (pinch && pointers.size >= 2) {
    const [a, b] = [...pointers.values()]
    const dist = Math.hypot(a[0] - b[0], a[1] - b[1]), mid: Point = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]
    const zoomed = zoomAt(pinch.from, pinch.mid[0], pinch.mid[1], dist / Math.max(pinch.dist, 1))
    view.value = { ...zoomed, x: zoomed.x - (mid[0] - pinch.mid[0]) / zoomed.zoom, y: zoomed.y - (mid[1] - pinch.mid[1]) / zoomed.zoom }
    return
  }
  const g = gesture.value
  if (!g) return
  const w = world(s)
  switch (g.kind) {
    case 'pan': view.value = { ...g.from, x: g.from.x - (s[0] - g.start[0]) / g.from.zoom, y: g.from.y - (s[1] - g.start[1]) / g.from.zoom }; break
    case 'pen': { const last = g.points[g.points.length - 1]; if (Math.hypot(w[0] - last[0], w[1] - last[1]) * view.value.zoom >= 1.5) gesture.value = { ...g, points: [...g.points, w] }; break }
    case 'marquee': case 'draw': case 'arrow': gesture.value = { ...g, now: w }; break
    case 'tap': if (Math.hypot(s[0] - g.screen[0], s[1] - g.screen[1]) > 6) gesture.value = { kind: 'move', start: world(g.screen), ids: [g.part], base: parts.value, moved: false }; break
    case 'move': {
      const dx = w[0] - g.start[0], dy = w[1] - g.start[1]
      if (!g.moved && Math.hypot(dx, dy) * view.value.zoom < 3) break
      g.moved = true
      change(moveBy(g.base, g.ids, dx, dy))
      break
    }
    case 'resize': {
      const b = g.base, min = b.kind === 'section' ? 80 : 40
      let { x, y, w: width, h } = b
      if (g.corner.includes('e')) width = Math.max(min, w[0] - b.x)
      if (g.corner.includes('s')) h = Math.max(min, w[1] - b.y)
      if (g.corner.includes('w')) { width = Math.max(min, b.x + b.w - w[0]); x = b.x + b.w - width }
      if (g.corner.includes('n')) { h = Math.max(min, b.y + b.h - w[1]); y = b.y + b.h - h }
      change({ [b.id]: { x, y, w: width, h } })
      break
    }
  }
}

function onUp(e: PointerEvent) {
  if (!pointers.delete(e.pointerId)) return
  if (pinch) { if (pointers.size < 2) pinch = null; gesture.value = null; return }
  const g = gesture.value
  gesture.value = null
  if (!g) return
  undo?.stopCapturing()
  switch (g.kind) {
    case 'pen': {
      if (g.points.length < 2) { const [x, y] = g.points[0]; g.points.push([x + 0.5, y + 0.5]) }
      const st = strokeOf(g.points, 3)
      const id = add('stroke', st)
      change(settle(withPart(id), [id]))
      break
    }
    case 'place': {
      const [x, y] = g.at
      if (g.tool === 'sticky') {
        const id = add('sticky', { x: x - 85, y: y - 65, w: 170, h: 130, color: stickyColor.value, text: '' })
        change(settle(withPart(id), [id])); select([id]); startEditing(id)
      } else {
        const id = add('text', { x, y: y - 14, w: 120, h: 28, text: '' })
        change(settle(withPart(id), [id])); select([id]); startEditing(id)
      }
      tool.value = 'select'
      break
    }
    case 'draw': {
      let r = rectFrom(g.start, g.now)
      const small = r.w * view.value.zoom < 12 && r.h * view.value.zoom < 12
      if (g.tool === 'shape') {
        if (small) r = { x: g.start[0] - 80, y: g.start[1] - 36, w: 160, h: 72 }
        const id = add('shape', { ...r, w: Math.max(r.w, 40), h: Math.max(r.h, 30), shape: 'box', text: '' })
        change(settle(withPart(id), [id])); select([id]); startEditing(id)
      } else {
        if (small) r = { x: g.start[0], y: g.start[1], w: 480, h: 320 }
        const id = add('section', { ...r, w: Math.max(r.w, 120), h: Math.max(r.h, 80), text: 'Section' })
        change(gather(withPart(id), id, byId.value.get(id) ?? r)); select([id]); startEditing(id)
      }
      tool.value = 'select'
      break
    }
    case 'arrow': {
      const target = hitTest(parts.value, g.now, slop())
      const to = target && target.kind !== 'arrow' && target.id !== g.from ? target.id : null
      if (!to && Math.hypot(g.now[0] - g.start[0], g.now[1] - g.start[1]) * view.value.zoom < 12) break
      const id = add('arrow', { ...(g.from ? { from: g.from } : { fromX: g.start[0], fromY: g.start[1] }), ...(to ? { to } : { toX: g.now[0], toY: g.now[1] }) })
      select([id])
      tool.value = 'select'
      break
    }
    case 'marquee': {
      const box = rectFrom(g.start, g.now)
      if (box.w * view.value.zoom > 3 || box.h * view.value.zoom > 3) select(inside(parts.value, box).filter(selectable).map(p => p.id), e.shiftKey)
      break
    }
    case 'move': if (g.moved) change(settle(parts.value, new Set([...g.ids, ...Object.keys(moveBy(g.base, g.ids, 0, 0))]))); break
    case 'resize': { const p = byId.value.get(g.id); if (p?.kind === 'section') change(gather(parts.value, p.id, p)); else if (p) change(settle(parts.value, [p.id])); break }
    case 'tap': if (canEditText(byId.value.get(g.part))) startEditing(g.part); break
  }
}
/** the board as it is now, with what was just added (the parts computed catches up only after the observer has run) */
const withPart = (_id: string) => readBoard(doc())

function onWheel(e: WheelEvent) {
  if (!opened.value) return
  const s = local(e)
  if (e.ctrlKey || e.metaKey) view.value = zoomAt(view.value, s[0], s[1], Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0025)))
  else { const k = e.deltaMode === 1 ? 16 : 1; view.value = { ...view.value, x: view.value.x + (e.shiftKey && !e.deltaX ? e.deltaY : e.deltaX) * k / view.value.zoom, y: view.value.y + (e.shiftKey && !e.deltaX ? 0 : e.deltaY) * k / view.value.zoom } }
}
function onLeave() { pointer.value = null; sayWhere() }

// ---- text ----
const canEditText = (p: Part | undefined) => !!p && editable.value && ['sticky', 'shape', 'text', 'section', 'arrow'].includes(p.kind) && selectable(p)
const draft = ref('')
const textarea = ref<HTMLTextAreaElement | null>(null)
function startEditing(id: string) {
  const p = byId.value.get(id) ?? readBoard(doc()).find(x => x.id === id)
  if (!p || !canEditText(p)) return
  editing.value = id
  draft.value = p.text ?? ''
  void nextTick(() => { textarea.value?.focus(); textarea.value?.select() })
}
function onDraft() {
  if (!editing.value) return
  const p = byId.value.get(editing.value)
  change({ [editing.value]: p?.kind === 'text' ? { text: draft.value, ...measure(draft.value) } : { text: draft.value } })
}
function finishEditing() {
  const id = editing.value
  editing.value = null
  if (!id) return
  const p = byId.value.get(id)
  if (p?.kind === 'text' && !draft.value.trim()) removeParts(doc(), [id], LOCAL)
  undo?.stopCapturing()
}
const TEXT_FONT = 18, TEXT_LINE = 24
let measurer: CanvasRenderingContext2D | null = null
function measure(text: string): { w: number; h: number } {
  measurer ??= document.createElement('canvas').getContext('2d')
  const lines = (text || ' ').split('\n')
  if (measurer) measurer.font = `500 ${TEXT_FONT}px Inter Variable, Inter, system-ui, sans-serif`
  const w = Math.max(...lines.map(l => measurer?.measureText(l).width ?? l.length * 9.5))
  return { w: Math.ceil(w) + 8, h: lines.length * TEXT_LINE + 4 }
}
const editingPart = computed(() => editing.value ? byId.value.get(editing.value) ?? null : null)
/** where the text box sits, on screen: over the part's text */
const editorBox = computed(() => {
  const p = editingPart.value
  if (!p) return null
  const z = view.value.zoom
  if (p.kind === 'section') return { left: sx(p.x), top: sy(p.y - SECTION_LABEL), width: Math.max(160, p.w * z * 0.6), height: 24 * z, font: 15 * z, align: 'left' as const, pad: 0 }
  if (p.kind === 'arrow') {
    const e = arrowEnds(p, byId.value); if (!e) return null
    const [mx, my] = [(e[0][0] + e[1][0]) / 2, (e[0][1] + e[1][1]) / 2]
    return { left: sx(mx) - 70 * z, top: sy(my) - 12 * z, width: 140 * z, height: 24 * z, font: 12.5 * z, align: 'center' as const, pad: 2 * z }
  }
  if (p.kind === 'text') return { left: sx(p.x), top: sy(p.y), width: Math.max(p.w, 160) * z, height: Math.max(p.h, TEXT_LINE) * z + 8, font: TEXT_FONT * z, align: 'left' as const, pad: 2 * z }
  return { left: sx(p.x), top: sy(p.y), width: p.w * z, height: p.h * z, font: (p.kind === 'sticky' ? 13.5 : 14) * z, align: p.kind === 'shape' ? 'center' as const : 'left' as const, pad: (p.kind === 'sticky' ? 10 : 6) * z }
})
function onEditorKey(e: KeyboardEvent) {
  if (e.key === 'Escape' || e.key === 'Enter' && (e.metaKey || e.ctrlKey || editingPart.value?.kind === 'section' || editingPart.value?.kind === 'arrow')) { e.preventDefault(); e.stopPropagation(); finishEditing(); root.value?.focus() }
}

// ---- keys ----
function onKey(e: KeyboardEvent) {
  if (!root.value?.isConnected) return
  const t = e.target as HTMLElement | null
  if (t && (t.closest('input, textarea, select, [contenteditable="true"]') || t !== document.body && !root.value.contains(t))) return
  if (e.key === ' ') { spaceDown = e.type === 'keydown'; if (e.type === 'keydown') e.preventDefault(); return }
  if (e.type !== 'keydown') return
  if (e.key === 'Escape' && turnMenu.value) { turnMenu.value = false; return }
  const mod = e.metaKey || e.ctrlKey
  if (mod && e.key.toLowerCase() === 'z' && editable.value) { e.preventDefault(); if (e.shiftKey) undo?.redo(); else undo?.undo(); return }
  if (mod && e.key.toLowerCase() === 'y' && editable.value) { e.preventDefault(); undo?.redo(); return }
  if (mod && e.key.toLowerCase() === 'a' && !isPhone.value) { e.preventDefault(); select(parts.value.filter(selectable).map(p => p.id)); return }
  if ((e.key === 'Delete' || e.key === 'Backspace') && selected.value.size && editable.value) { e.preventDefault(); removeSelected(); return }
  if (e.key === 'Enter' && selection.value.length === 1 && canEditText(selection.value[0])) { e.preventDefault(); startEditing(selection.value[0].id); return }
  if (e.key === 'Escape') { if (gesture.value) gesture.value = null; else if (tool.value !== 'select') tool.value = 'select'; else select([]); return }
  if (mod || e.altKey) return
  const picked = shownTools.value.find(x => x.key.toLowerCase() === e.key.toLowerCase())
  if (picked && (editable.value || picked.id === 'select' || picked.id === 'hand')) pickTool(picked.id)
}
onMounted(() => { window.addEventListener('keydown', onKey); window.addEventListener('keyup', onKey) })
onBeforeUnmount(() => { window.removeEventListener('keydown', onKey); window.removeEventListener('keyup', onKey) })
function removeSelected() { removeParts(doc(), [...selected.value], LOCAL); select([]) }

// ---- the bar over a selection ----
const selectionBox = computed<Rect | null>(() => boundsOfAll(selection.value, byId.value))
const single = computed(() => selection.value.length === 1 ? selection.value[0] : null)
/** the bar's own width, so it stays clear of the board's edges and, on a desktop, of the tools */
const barEl = ref<HTMLElement | null>(null)
const barWidth = ref(0)
let barRo: ResizeObserver | null = null
watch(barEl, el => {
  barRo?.disconnect(); barRo = null
  if (!el || typeof ResizeObserver === 'undefined') return
  barRo = new ResizeObserver(() => { barWidth.value = el.offsetWidth }); barRo.observe(el)
})
onBeforeUnmount(() => barRo?.disconnect())
const TOOLS_EDGE = 62
const barAt = computed(() => {
  const r = selectionBox.value
  if (!r || editing.value || gesture.value) return null
  const top = sy(r.y - (single.value?.kind === 'section' ? SECTION_LABEL : 0)) - 46
  const half = barWidth.value / 2, from = (isPhone.value ? 8 : TOOLS_EDGE) + half, to = size.w - 8 - half
  return { left: to < from ? size.w / 2 : Math.min(Math.max(from, sx(r.x + r.w / 2)), to), top: top < 8 ? sy(r.y + r.h) + 12 : top }
})
const setColor = (c: StickyColor) => { stickyColor.value = c; change(Object.fromEntries(selection.value.filter(p => p.kind === 'sticky').map(p => [p.id, { color: c }]))) }
const setShape = (s: ShapeKind) => change(Object.fromEntries(selection.value.filter(p => p.kind === 'shape').map(p => [p.id, { shape: s }])))
const allOf = (k: PartKind) => selection.value.length > 0 && selection.value.every(p => p.kind === k)
const SHAPE_WORDS: Record<ShapeKind, string> = { box: 'Box', pill: 'Pill', diamond: 'Diamond', ellipse: 'Ellipse' }

// ---- presence: where this person looks and points; everyone else's cursors; following ----
const sectionHere = computed(() => { const r = visible(view.value, size.w, size.h); return sectionNameAt(parts.value, centre(r)) })
function sayWhere() {
  const r = visible(view.value, size.w, size.h)
  const round = (n: number) => Math.round(n)
  presence?.report({
    board: { x: round(r.x), y: round(r.y), w: round(r.w), h: round(r.h) },
    pointer: pointer.value ? [round(pointer.value[0]), round(pointer.value[1])] : null,
    selected: [...selected.value].slice(0, 50),
    ...(editing.value ? { editing: editing.value } : {}),
    ...(sectionHere.value ? { label: `in ${sectionHere.value}` } : {}),
  })
}
watch([view, () => size.w, () => size.h, selected, sectionHere, editing], sayWhere, { deep: true })
const following = computed(() => followingIn(props.threadId))
const followedBoard = computed(() => {
  if (following.value == null) return null
  const f = entryOf(props.threadId, following.value)
  const b = f?.tab === props.tab ? (f.position as { board?: Rect } | null)?.board : null
  return b && [b.x, b.y, b.w, b.h].every(Number.isFinite) ? b : null
})
const goToBoard = (b: Rect) => { view.value = fit(b, size.w, size.h) }
watch(followedBoard, b => { if (b) goToBoard(b) })
onMounted(() => {
  presence?.goTo(p => { const b = (p as { board?: Rect }).board; if (!b) return false; goToBoard(b); return true })
  presence?.locate(() => ({ edge: 'in', at: 0 }))
  sayWhere()
})
onBeforeUnmount(() => { presence?.goTo(null); presence?.locate(null); presence?.report(null) })
const cursors = computed(() => othersOn(props.threadId, props.tab, store.meId).flatMap(e => {
  const pt = (e.position as { pointer?: Point } | null)?.pointer
  const m = memberById(e.memberId)
  if (!m || !Array.isArray(pt)) return []
  const [x, y] = toScreen(view.value, pt[0], pt[1])
  if (x < -40 || y < -40 || x > size.w + 40 || y > size.h + 40) return []
  return [{ id: m.id, x, y, name: m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0], agent: m.kind === 'agent', color: avatarColor(m.id) }]
}))

// ---- agents: their latest step (Undo, Redo), their open questions (rings), a cite's chip (go to the part) ----
const now = ref(Date.now())
const clock = setInterval(() => { now.value = Date.now() }, 60_000)
onBeforeUnmount(() => clearInterval(clock))
const closedSteps = ref(new Set<string>())
const step = computed<BoardStep | null>(() => stepToShow(props.canvas.whiteboard?.steps, now.value, closedSteps.value))
const stepAgent = computed(() => step.value ? memberById(step.value.agentId) ?? null : null)
const stepName = computed(() => stepAgent.value?.handle ?? 'the agent')
const stepBusy = ref(false)
/** a board too narrow for the bar's words and "Undo researcher's change" side by side (a phone, or the canvas beside a thread) */
const narrowBar = computed(() => isPhone.value || size.w < 900)
async function undoStep(verb: 'undo' | 'redo') {
  const s = step.value
  if (!s || stepBusy.value) return
  stepBusy.value = true
  try { await post(`/canvases/${props.canvas.id}/whiteboard/steps/${encodeURIComponent(s.step)}/${verb}`); await loadCanvas(props.canvas.id, null, true) }
  catch (e) { toast(e instanceof Error && e.message ? e.message : `Couldn't ${verb} ${stepName.value}'s change. Try again.`) }
  finally { stepBusy.value = false }
}
const thread = computed(() => [store.feed.thread, side.feed?.thread].find(t => t?.rootId === props.threadId) ?? null)
const questions = computed(() => {
  const t = thread.value
  if (!t) return []
  const isAgent = (id: number) => memberById(id)?.kind === 'agent'
  return openQuestions([t.root, ...t.replies], isAgent).flatMap(q => {
    const p = byId.value.get(q.part)
    return p ? [{ ...q, box: boundsOf(p, byId.value), top: p.kind === 'section' ? SECTION_LABEL : 0, color: avatarColor(q.agentId) }] : []
  })
})
const flash = ref<string | null>(null)
let flashTimer: ReturnType<typeof setTimeout> | undefined
function focusPart(id: string) {
  const p = byId.value.get(id)
  if (!p) return false
  const r = boundsOf(p, byId.value)
  if (!r) return false
  if (following.value != null) stopFollowing()
  goToBoard({ x: r.x - 180, y: r.y - 140 - (p.kind === 'section' ? SECTION_LABEL : 0), w: r.w + 360, h: r.h + 280 })
  if (selectable(p)) select([id])
  flash.value = id
  clearTimeout(flashTimer); flashTimer = setTimeout(() => { flash.value = null }, 1600)
  return true
}
onBeforeUnmount(() => clearTimeout(flashTimer))
// a chip asked for a part: once the board is open and has it
watch([() => boards.focus, opened, parts], ([f]) => {
  if (!f || f.canvasId !== props.canvas.id || !opened.value) return
  if (focusPart(f.part) || parts.value.length) boards.focus = null
}, { immediate: true })

// ---- images: dropped, pasted or picked, each an artifact of the thread the board holds a reference to ----
const imageInput = ref<HTMLInputElement | null>(null)
const IMAGE_TYPES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp']
const MAX_IMAGE = 10 * 1024 * 1024
const putting = ref(0)
/** where a new image goes: the pointer when it's on the board, else the middle of the view */
const dropPoint = (): Point => pointer.value ?? centre(visible(view.value, size.w, size.h))
async function putImages(files: File[], at: Point) {
  const images = files.filter(f => IMAGE_TYPES.includes(f.type))
  if (!images.length) { if (files.length) toast('A board takes PNG, JPEG, GIF or WebP images.'); return }
  if (!editable.value) return
  let [x, y] = at
  const added: string[] = []
  for (const file of images) {
    if (file.size > MAX_IMAGE) { toast(`${file.name || 'That image'} is over 10 MB.`); continue }
    putting.value++
    try {
      const [{ w, h }, shown] = await Promise.all([placedSize(file), upload<{ artifactId: number; version: number; entry: string }>(`/canvases/${props.canvas.id}/whiteboard/images`, file, file.name || 'image.png')])
      if (!editable.value || !shared.value?.opened) continue
      const id = add('image', { x: x - w / 2, y: y - h / 2, w, h, text: shown.entry, artifact: shown.artifactId, version: shown.version })
      change(settle(withPart(id), [id]))
      added.push(id)
      x += 32; y += 32
    } catch (e) { toast(e instanceof Error && e.message ? e.message : 'Couldn\'t put that image on the board. Try again.') }
    finally { putting.value-- }
  }
  if (added.length) { tool.value = 'select'; select(added) }
}
function onPicked(e: Event) {
  const input = e.target as HTMLInputElement
  const files = [...(input.files ?? [])]
  input.value = ''
  void putImages(files, centre(visible(view.value, size.w, size.h)))
}
function onPaste(e: ClipboardEvent) {
  if (!root.value?.isConnected || !editable.value) return
  const t = e.target as HTMLElement | null
  if (t && (t.closest('input, textarea, select, [contenteditable="true"]') || t !== document.body && !root.value.contains(t))) return
  const files = [...(e.clipboardData?.items ?? [])].filter(i => i.kind === 'file').map(i => i.getAsFile()).filter((f): f is File => !!f)
  if (!files.some(f => IMAGE_TYPES.includes(f.type))) return
  e.preventDefault()
  void putImages(files, dropPoint())
}
onMounted(() => window.addEventListener('paste', onPaste))
onBeforeUnmount(() => window.removeEventListener('paste', onPaste))
const dragging = ref(false)
function onDragOver(e: DragEvent) { if (editable.value && e.dataTransfer?.types.includes('Files')) { e.preventDefault(); dragging.value = true } }
function onDrop(e: DragEvent) {
  dragging.value = false
  if (!editable.value || !e.dataTransfer?.files.length) return
  e.preventDefault()
  void putImages([...e.dataTransfer.files], world(local(e)))
}

// ---- pictures: export (PNG, SVG) and Post to thread; naming a version ----
const busyPicture = ref(false)
/** the board's latest named version, when nothing has changed since it was named: a picture of it says so */
const namedNow = computed(() => {
  const n = props.canvas.whiteboard?.versions?.slice(-1)[0]
  return !props.earlier && n && n.version === props.canvas.latest ? n : null
})
async function exportPicture(format: 'png' | 'svg', ids: string[] | null) {
  if (!root.value || busyPicture.value) return
  busyPicture.value = true
  try {
    const shown = pictureParts(parts.value, ids)
    if (!shown.length) { toast('There\'s nothing on the board to export yet.'); return }
    const picture = await pictureOf(shown)
    const name = fileName([pictureName(parts.value, ids), props.canvas.title].filter(Boolean).join(' '))
    download(format === 'svg' ? new Blob([picture.svg], { type: 'image/svg+xml' }) : await png(picture), `${name}.${format}`)
  } catch (e) { toast(e instanceof Error && e.message ? e.message : 'Couldn\'t export it. Try again.') }
  finally { busyPicture.value = false }
}
async function postToThread(ids: string[]) {
  if (!root.value || busyPicture.value || !editable.value) return
  busyPicture.value = true
  try {
    const what = pictureName(parts.value, ids) ?? 'The board'
    const title = `${what} · ${props.canvas.title}${namedNow.value ? `, version “${namedNow.value.name}”` : ''}`
    const picture = await pictureOf(pictureParts(parts.value, ids))
    await upload(`/canvases/${props.canvas.id}/whiteboard/pictures`, await png(picture), `${fileName(title)}.png`, { title })
    toast(`Posted ${what} to the thread.`)
  } catch (e) { toast(e instanceof Error && e.message ? e.message : 'Couldn\'t post it. Try again.') }
  finally { busyPicture.value = false }
}
const naming = ref(false), versionName = ref(''), namingBusy = ref(false)
async function nameVersion() {
  const n = versionName.value.trim()
  if (!n || namingBusy.value) return
  namingBusy.value = true
  try {
    const r = await post<{ number: number }>(`/canvases/${props.canvas.id}/versions`, { name: n })
    naming.value = false; versionName.value = ''
    toast(`Named version ${r.number}, “${n}”`)
    void loadCanvas(props.canvas.id, null, true)
  } catch (e) { toast(e instanceof Error && e.message ? e.message : 'Couldn\'t name it. Try again.') }
  finally { namingBusy.value = false }
}
// the canvas's menu asks: name a version (only of the board as it is now), or export the whole board
watch(() => boards.asked, a => {
  if (!a || a.canvasId !== props.canvas.id) return
  boards.asked = null
  if (a.what === 'name') { if (editable.value) { naming.value = true; versionName.value = '' } }
  else void exportPicture(a.what, null)
})

// ---- Turn into a Diagram or a Plan (decision 6): a mention from this person, quoting the parts; and what parts turned into ----
const turnMenu = ref(false)
watch(selected, () => { turnMenu.value = false })
const threadAgents = computed(() => thread.value?.agents ?? [])
const pickedAgent = ref<number | null>(null)
const turnAgent = computed(() => threadAgents.value.find(a => a.id === pickedAgent.value) ?? turnIntoAgent(threadAgents.value, thread.value?.replies ?? []))
// the menu opens on the agent that makes it by default, which the person may change when the thread has more than one
watch(turnMenu, open => { if (open) pickedAgent.value = turnIntoAgent(threadAgents.value, thread.value?.replies ?? [])?.id ?? null })
const selectionName = computed(() => selectionWords([...selected.value], boards.parts[props.canvas.id]))
const turning = ref(false)
async function turnInto(kind: TurnIntoKind) {
  const agent = turnAgent.value
  if (!agent || turning.value || !selected.value.size) return
  turning.value = true
  try {
    await post(`/channels/${props.canvas.channelId}/posts`, {
      body: turnIntoBody(agent.handle, selectionName.value, kind), threadId: props.threadId, clientId: newClientId(),
      quote: { canvasId: props.canvas.id, version: 0, parts: [...selected.value].slice(0, 50), turnInto: kind },
    })
    turnMenu.value = false
    toast(`Gave ${agent.handle} the work in the thread. The sketch stays as it is.`)
  } catch (e) { toast(e instanceof Error && e.message ? e.message : `Couldn't give ${agent.handle} the work. Try again.`) }
  finally { turning.value = false }
}
/** where the menu opens: beside the selection, so what it turns into stays in sight; where the bar was when there's no room beside it */
const turnMenuAt = computed(() => {
  const r = selectionBox.value, bar = barAt.value
  const top = (y: number) => Math.max(8, Math.min(y, size.h - 236))
  if (r && sx(r.x + r.w) + 320 < size.w) return { left: Math.max(8, sx(r.x + r.w) + 12), top: top(sy(r.y - (single.value?.kind === 'section' ? SECTION_LABEL : 0))) }
  if (r && sx(r.x) - 320 > 0) return { left: sx(r.x) - 312, top: top(sy(r.y - (single.value?.kind === 'section' ? SECTION_LABEL : 0))) }
  return { left: Math.min(Math.max(8, (bar?.left ?? 0) - 150), size.w - 308), top: top(bar?.top ?? 8) }
})
/** what parts turned into, by the part it shows under: a section's name line, else above the first part */
const turnedInto = computed(() => [...turnedIntoByPart(props.canvas.whiteboard?.turnedInto)].flatMap(([id, list]) => {
  const p = byId.value.get(id)
  const r = p ? boundsOf(p, byId.value) : null
  if (!p || !r) return []
  const top = sy(r.y - (p.kind === 'section' ? SECTION_LABEL : 0))
  return [{ id, list, left: sx(r.x + r.w), top: p.kind === 'section' ? top + 4 : top - 30 }]
}))
const openMade = (t: { canvasId: number; kind: string }) => openInCanvas(props.threadId, t.canvasId, null, t.kind)

// ---- drawing ----
const personColor = (id: number) => avatarColor(id)
const nameOf = (id: number) => { const m = memberById(id); return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : '' }
const tilt = (id: string) => (((id.charCodeAt(id.length - 1) * 37) % 7) - 3) * 0.6
const strokeD = (p: Part) => penPath((p.points ?? []).map(([x, y]): Point => [p.x + x, p.y + y]))
const previewStroke = computed(() => gesture.value?.kind === 'pen' ? penPath(gesture.value.points) : '')
const arrowPath = (p: Part) => { const e = arrowEnds(p, byId.value); return e ? { d: `M${e[0][0]} ${e[0][1]}L${e[1][0]} ${e[1][1]}`, mid: [(e[0][0] + e[1][0]) / 2, (e[0][1] + e[1][1]) / 2] as Point } : null }
const diamondD = (p: Part) => { const [cx, cy] = centre(p); return `M${cx} ${p.y}L${p.x + p.w} ${cy}L${cx} ${p.y + p.h}L${p.x} ${cy}Z` }
const preview = computed(() => {
  const g = gesture.value
  if (g?.kind === 'marquee' || g?.kind === 'draw') return { kind: g.kind, r: rectFrom(g.start, g.now) }
  if (g?.kind === 'arrow') {
    const from = g.from ? byId.value.get(g.from) : null
    const start = from ? centre(from) : g.start
    return { kind: 'arrow' as const, d: `M${start[0]} ${start[1]}L${g.now[0]} ${g.now[1]}` }
  }
  return null
})
const handleSize = computed(() => 9 / view.value.zoom)
const resizable = computed(() => editable.value && single.value && ['sticky', 'shape', 'section', 'image'].includes(single.value.kind) && !(isPhone.value && single.value.kind !== 'sticky') ? single.value : null)
const corners = computed(() => { const p = resizable.value; return p ? [['nw', p.x, p.y], ['ne', p.x + p.w, p.y], ['sw', p.x, p.y + p.h], ['se', p.x + p.w, p.y + p.h]] as const : [] })
const dotPattern = computed(() => { const g = 28 * view.value.zoom; return { size: g, x: -view.value.x * view.value.zoom % g, y: -view.value.y * view.value.zoom % g } })
const cursorClass = computed(() => tool.value === 'hand' || gesture.value?.kind === 'pan' ? (gesture.value?.kind === 'pan' ? 'cursor-grabbing' : 'cursor-grab') : tool.value === 'select' ? 'cursor-default' : 'cursor-crosshair')
</script>

<template>
  <div ref="root" class="wb relative -m-3 h-[calc(100%+1.5rem)] touch-none overflow-hidden outline-none select-none focus-visible:outline-none" tabindex="0" data-testid="whiteboard"
    :data-parts="parts.length" :data-tool="tool" :data-zoom="view.zoom.toFixed(3)" :data-view="`${Math.round(view.x)},${Math.round(view.y)}`" :data-readonly="editable ? undefined : ''" :class="cursorClass"
    :data-earlier="earlier ? '' : undefined" :data-named="earlier?.named ?? undefined"
    @pointerdown="onDown" @pointermove="onMove" @pointerup="onUp" @pointercancel="onUp" @pointerleave="onLeave" @wheel.prevent="onWheel" @contextmenu.prevent
    @dragover="onDragOver" @dragleave="dragging = false" @drop="onDrop"
    @dblclick="e => { const p = hit(world(local(e))); if (p && editable) { select([p.id]); startEditing(p.id) } }">
    <svg class="absolute inset-0 size-full touch-none" role="img" :aria-label="`The whiteboard ${canvas.title}`">
      <defs>
        <pattern :id="`wb-dots-${canvas.id}`" :width="dotPattern.size" :height="dotPattern.size" patternUnits="userSpaceOnUse" :x="dotPattern.x" :y="dotPattern.y">
          <circle :cx="1.5" :cy="1.5" :r="Math.max(0.8, 1.3 * Math.min(view.zoom, 1.4))" fill="var(--board-dot)" />
        </pattern>
        <marker :id="`wb-head-${canvas.id}`" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" fill="var(--shape-line)" /></marker>
      </defs>
      <rect width="100%" height="100%" :fill="`url(#wb-dots-${canvas.id})`" />
      <g v-if="opened" :transform="worldTransform">
        <template v-for="p in parts" :key="p.id">
          <g v-if="p.kind === 'section'" data-testid="wb-part" :data-id="p.id" data-kind="section">
            <rect :x="p.x" :y="p.y" :width="p.w" :height="p.h" rx="14" fill="var(--section-fill)" stroke="var(--section-line)" stroke-width="1.5" vector-effect="non-scaling-stroke" />
            <text v-if="editing !== p.id" class="wb-text" :x="p.x + 14" :y="p.y - 10" font-size="15" font-weight="600">{{ p.text || 'Section' }}</text>
          </g>
          <g v-else-if="p.kind === 'image'" data-testid="wb-part" :data-id="p.id" data-kind="image" :data-artifact="p.artifact">
            <rect :x="p.x" :y="p.y" :width="p.w" :height="p.h" rx="6" fill="var(--card-bg)" stroke="var(--border-strong)" vector-effect="non-scaling-stroke" />
            <image :x="p.x" :y="p.y" :width="p.w" :height="p.h" :href="imageUrl(p)" preserveAspectRatio="xMidYMid meet" :aria-label="p.text" />
          </g>
          <path v-else-if="p.kind === 'stroke'" :d="strokeD(p)" :fill="personColor(p.by)" opacity=".92" data-testid="wb-part" :data-id="p.id" data-kind="stroke" />
          <g v-else-if="p.kind === 'arrow' && arrowPath(p)" data-testid="wb-part" :data-id="p.id" data-kind="arrow">
            <path :d="arrowPath(p)!.d" fill="none" stroke="var(--shape-line)" stroke-width="1.8" :marker-end="`url(#wb-head-${canvas.id})`" />
            <path :d="arrowPath(p)!.d" fill="none" stroke="transparent" stroke-width="12" />
            <template v-if="p.text && editing !== p.id">
              <rect :x="arrowPath(p)!.mid[0] - p.text.length * 3.6 - 6" :y="arrowPath(p)!.mid[1] - 11" :width="p.text.length * 7.2 + 12" height="20" rx="6" fill="var(--board)" />
              <text class="wb-text" :x="arrowPath(p)!.mid[0]" :y="arrowPath(p)!.mid[1] + 4" font-size="12.5" text-anchor="middle" style="fill: var(--muted)">{{ p.text }}</text>
            </template>
          </g>
          <g v-else-if="p.kind === 'shape'" data-testid="wb-part" :data-id="p.id" data-kind="shape" :data-shape="p.shape">
            <path v-if="p.shape === 'diamond'" :d="diamondD(p)" fill="var(--shape-fill)" stroke="var(--shape-line)" stroke-width="1.6" stroke-linejoin="round" />
            <ellipse v-else-if="p.shape === 'ellipse'" :cx="p.x + p.w / 2" :cy="p.y + p.h / 2" :rx="p.w / 2" :ry="p.h / 2" fill="var(--shape-fill)" stroke="var(--shape-line)" stroke-width="1.6" />
            <rect v-else :x="p.x" :y="p.y" :width="p.w" :height="p.h" :rx="p.shape === 'pill' ? p.h / 2 : 10" fill="var(--shape-fill)" stroke="var(--shape-line)" stroke-width="1.6" />
            <foreignObject v-if="editing !== p.id" :x="p.x" :y="p.y" :width="p.w" :height="p.h"><div xmlns="http://www.w3.org/1999/xhtml" class="wb-shape-text">{{ p.text }}</div></foreignObject>
          </g>
          <g v-else-if="p.kind === 'sticky'" data-testid="wb-part" :data-id="p.id" data-kind="sticky" :data-color="p.color" :transform="`rotate(${selected.has(p.id) ? 0 : tilt(p.id)} ${p.x + p.w / 2} ${p.y + p.h / 2})`">
            <rect :x="p.x + 2" :y="p.y + 4" :width="p.w" :height="p.h" rx="3" fill="rgba(0,0,0,.18)" />
            <rect :x="p.x" :y="p.y" :width="p.w" :height="p.h" rx="3" :fill="`var(--sticky-${p.color})`" />
            <foreignObject :x="p.x" :y="p.y" :width="p.w" :height="p.h"><div xmlns="http://www.w3.org/1999/xhtml" class="wb-sticky-text"><span v-if="editing !== p.id">{{ p.text }}</span><span class="by">{{ nameOf(p.by) }}</span></div></foreignObject>
          </g>
          <foreignObject v-else-if="p.kind === 'text' && editing !== p.id" :x="p.x" :y="p.y" :width="Math.max(p.w, 20)" :height="Math.max(p.h, 24)" data-testid="wb-part" :data-id="p.id" data-kind="text">
            <div xmlns="http://www.w3.org/1999/xhtml" class="wb-free-text">{{ p.text }}</div>
          </foreignObject>
        </template>
        <!-- an agent's open questions: the parts they're about, ringed in its colour with a question mark until a person replies in the thread -->
        <g v-for="q in questions" :key="`q-${q.part}`" class="pointer-events-none" data-testid="wb-question" :data-id="q.part" :data-agent="q.agentId">
          <rect :x="q.box.x - 7" :y="q.box.y - 7 - q.top" :width="q.box.w + 14" :height="q.box.h + 14 + q.top" rx="10" fill="none" :stroke="q.color" stroke-width="2.5" vector-effect="non-scaling-stroke" />
          <g :transform="`translate(${q.box.x + q.box.w + 7} ${q.box.y - 7 - q.top}) scale(${1 / Math.max(view.zoom, 0.4)})`">
            <circle r="12" :fill="q.color" /><text y="5" text-anchor="middle" font-size="15" font-weight="700" fill="#fff" class="wb-q">?</text>
          </g>
        </g>
        <rect v-if="flash && byId.get(flash)" :key="`f-${flash}`" class="wb-flash pointer-events-none" data-testid="wb-flash" :data-id="flash"
          :x="boundsOf(byId.get(flash)!, byId).x - 12" :y="boundsOf(byId.get(flash)!, byId).y - 12 - (byId.get(flash)!.kind === 'section' ? SECTION_LABEL : 0)"
          :width="boundsOf(byId.get(flash)!, byId).w + 24" :height="boundsOf(byId.get(flash)!, byId).h + 24 + (byId.get(flash)!.kind === 'section' ? SECTION_LABEL : 0)"
          rx="12" fill="none" stroke="var(--accent)" stroke-width="4" vector-effect="non-scaling-stroke" />
        <path v-if="previewStroke" :d="previewStroke" :fill="personColor(me())" opacity=".92" />
        <rect v-if="preview && preview.kind !== 'arrow'" :x="preview.r.x" :y="preview.r.y" :width="preview.r.w" :height="preview.r.h" :rx="preview.kind === 'draw' ? 10 : 2"
          fill="color-mix(in srgb, var(--accent) 8%, transparent)" stroke="var(--accent)" stroke-width="1.2" stroke-dasharray="6 4" vector-effect="non-scaling-stroke" />
        <path v-if="preview?.kind === 'arrow'" :d="preview.d" fill="none" stroke="var(--accent)" stroke-width="1.8" :marker-end="`url(#wb-head-${canvas.id})`" />
        <template v-if="selectionBox && !editing">
          <rect :x="selectionBox.x - 6" :y="selectionBox.y - 6 - (single?.kind === 'section' ? SECTION_LABEL : 0)" :width="selectionBox.w + 12" :height="selectionBox.h + 12 + (single?.kind === 'section' ? SECTION_LABEL : 0)" rx="8"
            fill="none" stroke="var(--accent)" stroke-width="1.5" stroke-dasharray="6 4" vector-effect="non-scaling-stroke" data-testid="wb-selection" />
          <rect v-for="[c, x, y] in corners" :key="c" :x="x - handleSize / 2" :y="y - handleSize / 2" :width="handleSize" :height="handleSize" :rx="2 / view.zoom"
            fill="var(--card-bg)" stroke="var(--accent)" stroke-width="1.5" vector-effect="non-scaling-stroke" :data-handle="c" :class="c === 'nw' || c === 'se' ? 'cursor-nwse-resize' : 'cursor-nesw-resize'" />
        </template>
      </g>
    </svg>

    <!-- everyone else's cursor, in their colour with their name; an agent's label is a rounded square -->
    <div v-for="c in cursors" :key="c.id" class="wb-cursor pointer-events-none absolute top-0 left-0 z-[3]" :style="{ transform: `translate(${c.x}px, ${c.y}px)` }" data-testid="wb-cursor" :data-member="c.id">
      <svg width="16" height="22" viewBox="0 0 16 22" aria-hidden="true"><path d="M1 1L1 18L5.6 14L8.6 20.5L11.6 19.2L8.7 12.9L14.5 12.6Z" :fill="c.color" stroke="#fff" stroke-width="1.3" stroke-linejoin="round" /></svg>
      <span class="absolute top-[18px] left-3 px-[7px] text-[12px] leading-5 font-semibold whitespace-nowrap text-white" :class="c.agent ? 'rounded-[5px]' : 'rounded-[10px]'" :style="{ background: c.color }">{{ c.name }}</span>
    </div>

    <textarea v-if="editingPart && editorBox" ref="textarea" v-model="draft" data-board-chrome data-testid="wb-editor" class="wb-editor absolute z-[6] resize-none overflow-hidden border-0 outline-none"
      :class="[`k-${editingPart.kind}`]"
      :style="{ left: `${editorBox.left}px`, top: `${editorBox.top}px`, width: `${editorBox.width}px`, height: `${editorBox.height}px`, fontSize: `${editorBox.font}px`, padding: `${editorBox.pad}px`, textAlign: editorBox.align }"
      :placeholder="editingPart.kind === 'section' ? 'Section name' : editingPart.kind === 'arrow' ? 'Label' : 'Type…'" :aria-label="`Text of ${editingPart.id}`"
      @input="onDraft" @blur="finishEditing" @keydown="onEditorKey" @pointerdown.stop />

    <!-- the bar over what's selected -->
    <div v-if="barAt && editable && selection.length && !turnMenu" ref="barEl" data-board-chrome class="absolute z-[7] flex -translate-x-1/2 items-center gap-0.5 rounded-[10px] border border-border-strong bg-card-bg p-[3px] shadow-(--menu-shadow)"
      :style="{ left: `${barAt.left}px`, top: `${barAt.top}px` }" data-testid="wb-bar" @pointerdown.stop>
      <template v-if="!isPhone">
        <button type="button" class="wb-bar-btn wide" :class="turnMenu && 'on'" aria-haspopup="menu" :aria-expanded="turnMenu" data-testid="wb-turn-into" @click="turnMenu = !turnMenu"><WandSparkles :size="14" />Turn into…</button>
        <span class="mx-0.5 h-5 w-px bg-border" />
      </template>
      <template v-if="allOf('sticky')">
        <button v-for="c in STICKY_COLORS" :key="c" type="button" class="wb-swatch" :class="selection.every(p => p.color === c) && 'on'" :style="{ background: `var(--sticky-${c})` }" :aria-label="`${c[0].toUpperCase()}${c.slice(1)}`" :title="`${c[0].toUpperCase()}${c.slice(1)}`" data-testid="wb-color" :data-color="c" @click="setColor(c)" />
        <span class="mx-0.5 h-5 w-px bg-border" />
      </template>
      <template v-if="allOf('shape')">
        <button v-for="s in SHAPE_KINDS" :key="s" type="button" class="wb-bar-btn" :class="selection.every(p => p.shape === s) && 'on'" :aria-label="SHAPE_WORDS[s]" :title="SHAPE_WORDS[s]" data-testid="wb-shape" :data-shape="s" @click="setShape(s)">
          <svg width="16" height="14" viewBox="0 0 16 14" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.6">
            <rect v-if="s === 'box'" x="1.5" y="2" width="13" height="10" rx="2" /><rect v-else-if="s === 'pill'" x="1" y="3" width="14" height="8" rx="4" />
            <path v-else-if="s === 'diamond'" d="M8 1L15 7L8 13L1 7Z" /><ellipse v-else cx="8" cy="7" rx="7" ry="5" /></svg>
        </button>
        <span class="mx-0.5 h-5 w-px bg-border" />
      </template>
      <button v-if="single && canEditText(single)" type="button" class="wb-bar-btn" aria-label="Edit text" title="Edit text (Enter)" data-testid="wb-edit" @click="startEditing(single.id)"><Pencil :size="14" /></button>
      <span class="mx-0.5 h-5 w-px bg-border" />
      <!-- what's selected as a picture: posted to the thread, or exported (a wider screen's) -->
      <button type="button" class="wb-bar-btn wide" :disabled="busyPicture" title="Post to thread" data-testid="wb-post" @click="postToThread([...selected])"><Send :size="14" /><span v-if="!isPhone">Post to thread</span></button>
      <DropdownMenu v-if="!isPhone">
        <DropdownMenuTrigger as-child>
          <button type="button" class="wb-bar-btn wide" :disabled="busyPicture" title="Export" data-testid="wb-export"><Download :size="14" />Export</button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" data-testid="wb-export-menu" @pointerdown.stop>
          <DropdownMenuItem data-testid="wb-export-png" @select="exportPicture('png', [...selected])">As PNG</DropdownMenuItem>
          <DropdownMenuItem data-testid="wb-export-svg" @select="exportPicture('svg', [...selected])">As SVG</DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
      <span class="mx-0.5 h-5 w-px bg-border" />
      <button type="button" class="wb-bar-btn" aria-label="Delete" title="Delete" data-testid="wb-delete" @click="removeSelected"><Trash2 :size="14" /></button>
    </div>

    <!-- Turn into: a Diagram or a Plan, made by an agent in the thread from what's selected -->
    <div v-if="turnMenu && barAt && editable && selection.length && !isPhone" data-board-chrome role="menu" :aria-label="`Turn ${selectionName} into`"
      class="absolute z-[8] w-[300px] rounded-[12px] border border-border-strong bg-card-bg p-1.5 shadow-(--menu-shadow)"
      :style="{ left: `${turnMenuAt.left}px`, top: `${turnMenuAt.top}px` }" data-testid="wb-turn-menu" @pointerdown.stop>
      <div class="truncate px-2 pt-1 pb-1.5 text-[11.5px] font-semibold text-muted">Turn {{ selectionName }} into</div>
      <button v-for="t in TURN_INTO" :key="t.kind" type="button" role="menuitem" class="wb-menu-item" :disabled="!turnAgent || turning" :data-kind="t.kind" data-testid="wb-turn-kind" @click="turnInto(t.kind)">
        <component :is="t.kind === 'diagram' ? Workflow : ListChecks" :size="16" class="mt-px shrink-0" />
        <span class="grid min-w-0 gap-px">{{ t.label }}<small>{{ t.what }}</small></span>
      </button>
      <hr class="mx-1 my-1.5 border-0 border-t border-border">
      <div v-if="turnAgent" class="px-2 pb-1 text-[12px] leading-[1.45] text-muted" data-testid="wb-turn-note">
        Gives the work to
        <select v-if="threadAgents.length > 1" v-model="pickedAgent" class="wb-agent-pick" aria-label="The agent that makes it" data-testid="wb-turn-agent">
          <option v-for="a in threadAgents" :key="a.id" :value="a.id">{{ a.handle }}</option>
        </select>
        <b v-else class="font-semibold text-text">{{ turnAgent.handle }}</b>
        in this thread, as your mention. The sketch stays as it is.
      </div>
      <div v-else class="px-2 pb-1 text-[12px] leading-[1.45] text-muted" data-testid="wb-turn-note">No agent is in this thread yet: mention one in the thread first.</div>
    </div>

    <!-- what parts turned into: by a section's name, or above the parts; each opens it -->
    <div v-for="t in turnedInto" :key="`ti-${t.id}`" data-board-chrome class="absolute z-[4] flex -translate-x-full gap-1" :style="{ left: `${t.left}px`, top: `${t.top}px` }" data-testid="wb-turned-into" :data-id="t.id" @pointerdown.stop>
      <button v-for="c in t.list" :key="c.canvasId" type="button" class="wb-made" :data-canvas="c.canvasId" :title="`Open the ${c.kind === 'plan' ? 'Plan' : c.kind === 'diagram' ? 'Diagram' : 'canvas'} made from this`" @click="openMade(c)">
        <component :is="c.kind === 'plan' ? ListChecks : Workflow" :size="13" class="shrink-0" /><span class="truncate">{{ c.title }}</span>
      </button>
    </div>

    <div v-if="!opened" class="absolute inset-0 grid place-items-center"><Spinner /></div>
    <input ref="imageInput" type="file" class="hidden" accept="image/png,image/jpeg,image/gif,image/webp" multiple data-testid="wb-image-input" @change="onPicked" />
    <div v-if="dragging" class="pointer-events-none absolute inset-2 z-[4] grid place-items-center rounded-[14px] border-2 border-dashed border-accent bg-[color-mix(in_srgb,var(--accent)_6%,transparent)] text-[13px] font-medium text-accent-text">Drop an image on the board</div>

    <!-- naming this version: a name anyone who sees the thread can go back to -->
    <form v-if="naming && editable" data-board-chrome class="absolute top-2.5 left-1/2 z-[8] flex -translate-x-1/2 items-center gap-1.5 rounded-[10px] border border-border-strong bg-card-bg p-1.5 shadow-(--menu-shadow)"
      data-testid="wb-name-version" @submit.prevent="nameVersion" @pointerdown.stop>
      <input v-model="versionName" class="h-7 w-52 max-w-[50vw] rounded-[7px] border border-border bg-main-bg px-2 text-[12.5px] text-text outline-none focus:border-accent/60" placeholder="Agreed with support"
        aria-label="The version's name" data-testid="wb-version-name" maxlength="80" autofocus @keydown.esc.prevent="naming = false" />
      <Button type="submit" size="sm" class="h-7 px-2.5 text-[12.5px]" :disabled="!versionName.trim() || namingBusy" data-testid="wb-version-save">Name</Button>
      <Button type="button" variant="ghost" size="sm" class="h-7 px-2.5 text-[12.5px]" @click="naming = false">Cancel</Button>
    </form>

    <!-- the tools: down the left edge; along the bottom on a phone -->
    <div v-if="editable && opened" data-board-chrome class="wb-tools absolute z-[5] flex gap-0.5 rounded-[12px] border border-border-strong bg-card-bg p-1 shadow-(--menu-shadow)" :class="isPhone ? 'bottom-3 left-1/2 -translate-x-1/2 flex-row' : 'top-1/2 left-2.5 -translate-y-1/2 flex-col'" role="toolbar" aria-label="Tools" data-testid="wb-tools">
      <template v-for="(t, i) in shownTools" :key="t.id">
        <span v-if="!isPhone && (i === 2 || i === 4)" class="mx-1 my-[3px] h-px bg-border" />
        <button type="button" class="wb-tool" :aria-pressed="tool === t.id" :aria-label="t.label" :title="`${t.label} (${t.key})`" :data-tool="t.id" data-testid="wb-tool" @click="pickTool(t.id)">
          <span v-if="t.id === 'sticky'" class="block size-4 -rotate-[4deg] rounded-[3px]" :style="{ background: `var(--sticky-${stickyColor})` }" />
          <component :is="toolIcons[t.id as keyof typeof toolIcons]" v-else :size="16" />
        </button>
      </template>
    </div>

    <div v-if="opened" data-board-chrome class="absolute z-[5] flex items-center gap-0.5 rounded-[10px] border border-border-strong bg-card-bg p-[3px] text-[12px] text-muted shadow-(--menu-shadow)" :class="isPhone ? 'top-2.5 right-2.5' : 'right-2.5 bottom-2.5'" data-testid="wb-zoom">
      <button type="button" class="wb-zoom-btn" aria-label="Zoom out" data-testid="wb-zoom-out" @click="zoomBy(0.8)">−</button>
      <span class="min-w-10 text-center tabular-nums" data-testid="wb-zoom-pct">{{ pct }}</span>
      <button type="button" class="wb-zoom-btn" aria-label="Zoom in" data-testid="wb-zoom-in" @click="zoomBy(1.25)">+</button>
      <button v-if="!isPhone" type="button" class="wb-zoom-btn px-1.5" data-testid="wb-fit" @click="fitAll">Fit</button>
    </div>

    <!-- an agent's latest step: one change, taken back (and put back) by anyone who sees the thread -->
    <!-- (between the tools and the zoom on a desktop; over the tools on a phone, whose zoom is at the top) -->
    <div v-if="opened && step && editable && !error" class="pointer-events-none absolute z-[5] flex justify-center" :class="isPhone ? 'right-3 bottom-16 left-3' : 'right-[150px] bottom-2.5 left-14'">
    <div data-board-chrome class="wb-step pointer-events-auto flex max-w-full min-w-0 items-center gap-2 rounded-full border border-border-strong bg-card-bg py-[5px] pr-1.5 pl-2.5 text-[12.5px] whitespace-nowrap shadow-(--menu-shadow)"
      data-testid="wb-step" :data-step="step.step" :data-undone="step.undoneAt ? '' : undefined" @pointerdown.stop>
      <template v-if="step.undoneAt">
        <Undo2 :size="14" class="shrink-0 text-muted" />
        <span class="min-w-0 truncate">Undid <b class="font-semibold">{{ stepName }}'s</b> change. It's still in the board's history.</span>
        <button type="button" class="wb-step-btn" :disabled="stepBusy" data-testid="wb-step-redo" @click="undoStep('redo')">Redo</button>
      </template>
      <template v-else>
        <MemberAvatar :member="stepAgent" size="xs" class="shrink-0" />
        <span class="min-w-0 truncate"><b class="font-semibold">{{ stepName }}</b> {{ step.summary }}</span>
        <button type="button" class="wb-step-btn" :disabled="stepBusy" data-testid="wb-step-undo" :aria-label="`Undo ${stepName}'s change`" :title="`Undo ${stepName}'s change`" @click="undoStep('undo')"><Undo2 :size="13" />{{ narrowBar ? 'Undo' : `Undo ${stepName}'s change` }}</button>
      </template>
      <button type="button" class="wb-zoom-btn shrink-0" aria-label="Close" title="Close" data-testid="wb-step-close" @click="closedSteps = new Set([...closedSteps, step.step])"><X :size="13" /></button>
    </div>
    </div>

    <div v-if="putting" data-board-chrome class="absolute top-2.5 left-1/2 z-[5] flex -translate-x-1/2 items-center gap-2 rounded-full border border-border-strong bg-card-bg px-3 py-[5px] text-[12.5px] shadow-(--menu-shadow)" data-testid="wb-putting">
      <Spinner class="size-3.5" />Putting {{ putting === 1 ? 'the image' : `${putting} images` }} on the board…
    </div>

    <div v-if="opened && (!editable || error)" data-board-chrome class="absolute bottom-3 left-1/2 z-[5] flex max-w-[calc(100%-24px)] -translate-x-1/2 items-center gap-2 rounded-full border border-border-strong bg-card-bg px-3 py-[5px] text-[12.5px] whitespace-nowrap shadow-(--menu-shadow)" :class="isPhone && editable && 'bottom-16'" data-testid="wb-status">
      <span class="min-w-0 truncate" :class="error && 'text-error-text'">{{ error ?? (earlier ? `You're looking at ${earlier.words}, read only.` : archived ? 'Read only: this thread is archived.' : 'Read only.') }}</span>
    </div>
  </div>
</template>

<style scoped>
.wb { background: var(--board); }
.wb-text { font-family: var(--font-sans-stack); fill: var(--board-ink); }
.wb-shape-text { font: 500 14px/1.3 var(--font-sans-stack); color: var(--board-ink); height: 100%; display: grid; place-items: center; text-align: center; padding: 4px 8px; overflow: hidden; overflow-wrap: anywhere; white-space: pre-wrap; }
.wb-sticky-text { font: 13.5px/1.35 var(--font-sans-stack); color: var(--sticky-ink); padding: 10px 11px; height: 100%; overflow: hidden; display: flex; flex-direction: column; gap: 4px; overflow-wrap: anywhere; white-space: pre-wrap; }
.wb-sticky-text .by { margin-top: auto; font-size: 10.5px; opacity: .7; font-weight: 600; }
.wb-free-text { font: 500 18px/24px var(--font-sans-stack); color: var(--board-ink); white-space: pre; padding: 2px; }
.wb-editor { background: transparent; color: var(--board-ink); font-family: var(--font-sans-stack); line-height: 1.35; box-shadow: 0 0 0 2px var(--accent); border-radius: 4px; }
.wb-editor.k-sticky { color: var(--sticky-ink); }
.wb-editor.k-text { font-weight: 500; line-height: 1.33; white-space: pre; }
.wb-editor.k-section { font-weight: 600; background: var(--card-bg); }
.wb-editor.k-arrow { background: var(--card-bg); }
.wb-editor.k-shape { font-weight: 500; display: grid; align-content: center; }
.wb-tool { width: 34px; height: 34px; border: 0; background: none; border-radius: 8px; display: grid; place-items: center; color: var(--muted); cursor: pointer; }
.wb-tool:hover { background: var(--hover); color: var(--text); }
.wb-tool[aria-pressed="true"] { background: var(--accent-dim); color: var(--accent-text); }
.wb-zoom-btn { height: 26px; min-width: 26px; border: 0; background: none; border-radius: 7px; cursor: pointer; color: var(--muted); display: grid; place-items: center; font-size: 12px; }
.wb-zoom-btn:hover { background: var(--hover); color: var(--text); }
.wb-bar-btn { height: 28px; min-width: 28px; border: 0; background: none; border-radius: 7px; padding: 0 7px; display: inline-grid; place-items: center; cursor: pointer; color: var(--muted); }
.wb-bar-btn:hover, .wb-bar-btn.on { background: var(--hover); color: var(--text); }
.wb-bar-btn.wide { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; white-space: nowrap; }
.wb-bar-btn:disabled { opacity: .6; cursor: default; }
.wb-swatch { width: 20px; height: 20px; margin: 0 2px; border-radius: 5px; border: 1px solid color-mix(in srgb, var(--text) 18%, transparent); cursor: pointer; }
.wb-swatch.on { box-shadow: 0 0 0 2px var(--card-bg), 0 0 0 3.5px var(--accent); }
.wb-cursor { transition: transform 140ms linear; }
.wb-q { font-family: var(--font-sans-stack); }
.wb-step-btn { height: 26px; display: inline-flex; align-items: center; gap: 5px; padding: 0 10px; border-radius: 999px; border: 1px solid var(--border-strong); background: var(--card-bg); color: var(--text); font-size: 12px; font-weight: 500; cursor: pointer; flex-shrink: 0; }
.wb-step-btn:hover:not(:disabled) { background: var(--hover); }
.wb-step-btn:disabled { opacity: .6; cursor: default; }
.wb-menu-item { display: flex; width: 100%; align-items: flex-start; gap: 10px; padding: 7px 8px; border: 0; border-radius: 8px; background: none; color: var(--text); font-size: 13px; font-weight: 500; text-align: left; cursor: pointer; }
.wb-menu-item small { font-size: 11.5px; font-weight: 400; color: var(--muted); }
.wb-menu-item:hover:not(:disabled), .wb-menu-item:focus-visible { background: var(--hover); }
.wb-menu-item:disabled { opacity: .55; cursor: default; }
.wb-agent-pick { font: inherit; font-weight: 600; color: var(--text); background: var(--card-bg); border: 1px solid var(--border-strong); border-radius: 6px; padding: 0 4px; height: 22px; }
.wb-made { display: inline-flex; max-width: 220px; align-items: center; gap: 5px; height: 24px; padding: 0 9px; border-radius: 999px; border: 1px solid var(--border-strong); background: var(--card-bg); color: var(--accent-text); font-size: 12px; font-weight: 500; cursor: pointer; box-shadow: var(--menu-shadow); }
.wb-made:hover { background: var(--hover); }
.wb-flash { animation: wb-flash 1.6s ease-out forwards; }
@keyframes wb-flash { 0%, 40% { opacity: 1; } 100% { opacity: 0; } }
@media (prefers-reduced-motion: reduce) { .wb-flash { animation: none; } }
@media (prefers-reduced-motion: reduce) { .wb-cursor { transition: none; } }
</style>
