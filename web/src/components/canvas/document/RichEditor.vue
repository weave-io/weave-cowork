<script setup lang="ts">
import { computed, inject, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import 'prosemirror-view/style/prosemirror.css'
import { EditorState, Plugin } from 'prosemirror-state'
import { Decoration, DecorationSet, EditorView } from 'prosemirror-view'
import * as Y from 'yjs'
import { absolutePositionToRelativePosition, relativePositionToAbsolutePosition, ySyncPlugin, ySyncPluginKey, yCursorPlugin, yUndoPlugin } from 'y-prosemirror'
import { BetweenHorizontalEnd, BetweenVerticalEnd, Bold, Heading, Italic, Link2, List, ListOrdered, PenLine, Table2, TableColumnsSplit, TableRowsSplit } from 'lucide-vue-next'
import 'prosemirror-tables/style/tables.css'
import type { Node as PMNode } from 'prosemirror-model'
import { post } from '@/api'
import { loadCanvas } from '@/canvases'
import { Button } from '@/components/ui/button'
import { documentView, type SharedDocument } from '@/documents'
import { othersOn } from '@/presence'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { CANVAS_PRESENCE } from '../bridge'
import { light, localAwareness, mirrorCarets, ownCaret, type CaretUser } from './awareness'
import { caretBackInView, commands, doingAt, editorPlugins, FRAGMENT, inTable, schema } from './rich'
import { changeBetween } from './markdown'
import { richRuns } from './authors'
import { placesIn } from './suggestions'
import type { DocumentSuggestion } from '@/canvas/document-kind'

// A document's rich text: ProseMirror on the shared Yjs document (y-prosemirror), in the prosemirror-markdown schema, so it reads and writes
// Markdown. Others' carets and selections in their colours, with a flag naming them (an agent's says so); this person's caret, and what
// they're doing ("typing in “Who pays what”"), go out as presence. Following someone goes to their caret. Tables are edited as tables (Tab
// between cells). In suggesting mode, what this person types changes a draft of their own, not the document: "Send suggestion" makes the
// blocks they changed one suggestion (POST /api/canvases/{id}/suggestions), which someone else accepts or rejects.
const props = defineProps<{ shared: SharedDocument; threadId: number; tab: string; title: string; editable: boolean; suggestions?: DocumentSuggestion[]; canvasId: number }>()
const host = ref<HTMLElement | null>(null)
const presence = inject(CANVAS_PRESENCE, null)
const awareness = localAwareness(props.shared.doc)
const type = props.shared.doc.getXmlFragment(FRAGMENT)
let view: EditorView | null = null
const active = ref({ bold: false, italic: false, heading: false, bullet: false, ordered: false, link: false, table: false })

const user = (id: number): CaretUser | null => {
  const m = memberById(id)
  if (!m) return null
  const c = avatarColor(id)
  return { name: m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0], color: c, colorLight: light(c), agent: m.kind === 'agent' }
}
function caretFlag(u: CaretUser) {
  const caret = document.createElement('span')
  caret.className = 'doc-caret'
  caret.style.setProperty('--c', u.color)
  const flag = document.createElement('span')
  flag.className = 'doc-caret-flag'
  flag.textContent = u.name
  if (u.agent) { const tag = document.createElement('span'); tag.className = 'doc-caret-agent'; tag.textContent = 'AGENT'; flag.append(tag) }
  caret.append(flag)
  return caret
}

// ---- who wrote what: text tinted in its writer's colour, while "Show who wrote what" is on ----
const writerOf = (client: number) => client === props.shared.doc.clientID ? store.meId : props.shared.authors.get(client) ?? null
const authors = new Plugin({ props: { decorations(state) {
  if (!documentView.authors) return null
  const ystate = ySyncPluginKey.getState(state)
  if (!ystate?.binding) return null
  return DecorationSet.create(state.doc, richRuns(state.doc, ystate.binding.mapping).flatMap(r => {
    const m = writerOf(r.client)
    return m == null ? [] : [Decoration.inline(r.from, r.to, { class: 'doc-author', style: `--c: ${avatarColor(m)}`, 'data-author': String(m) })]
  }))
} } })
watch(() => documentView.authors, () => { if (view && !view.isDestroyed) view.dispatch(view.state.tr.setMeta('authors', documentView.authors)) })

// ---- suggestions: the words each changes, underlined in its author's colour where they're found once (across paragraphs too) ----
const suggested = new Plugin({ props: { decorations(state) {
  const list = props.suggestions ?? []
  if (!list.length) return null
  const blocks: { text: string; pos: number }[] = []
  state.doc.descendants((node, pos) => { if (!node.isTextblock) return true; blocks.push({ text: node.textContent, pos: pos + 1 }); return false })
  const marks: Decoration[] = []
  for (const s of list)
    for (const at of placesIn(blocks.map(b => b.text), s.find) ?? [])
      if (at.to > at.from) marks.push(Decoration.inline(blocks[at.block].pos + at.from, blocks[at.block].pos + at.to,
        { class: 'doc-suggested', style: `--c: ${avatarColor(s.by)}`, 'data-suggestion': String(s.number) }))
  return DecorationSet.create(state.doc, marks)
} } })
watch(() => JSON.stringify(props.suggestions ?? []), () => { if (view && !view.isDestroyed) view.dispatch(view.state.tr.setMeta('suggestions', true)) })

// ---- what this person is doing, out as presence ----
let typedAt = 0
function sayWhere() {
  if (!view || !presence) return
  const cursor = ownCaret(awareness)
  const typing = Date.now() - typedAt < 4000
  presence.report(cursor ? { cursor, label: doingAt(view.state.doc, view.state.selection.head, typing, false, props.title) } : null)
}
awareness.on('update', (_: unknown, origin: unknown) => { if (origin === 'local') sayWhere() })
const quiet = setInterval(() => { if (typedAt && Date.now() - typedAt > 4000 && Date.now() - typedAt < 6000) sayWhere() }, 1000)

// ---- others' carets, in from presence ----
const others = computed(() => othersOn(props.threadId, props.tab, store.meId))
watch(others, entries => mirrorCarets(awareness, entries, user), { deep: true })

// ---- following someone: to their caret ----
/** Where someone's caret is on screen, and the scroller it's in. */
function caretBox(position: Record<string, unknown>) {
  const cursor = position.cursor as { head?: unknown } | undefined
  if (!view || view.isDestroyed || !cursor?.head) return null
  const ystate = ySyncPluginKey.getState(view.state)
  if (!ystate?.binding) return null
  const pos = relativePositionToAbsolutePosition(props.shared.doc, type, Y.createRelativePositionFromJSON(cursor.head), ystate.binding.mapping)
  const scroller = view.dom.closest('[data-doc-scroller]') as HTMLElement | null
  if (pos == null || !scroller) return null
  return { at: view.coordsAtPos(Math.min(pos, view.state.doc.content.size)), scroller, box: scroller.getBoundingClientRect() }
}
function goTo(position: Record<string, unknown>): boolean {
  const c = caretBox(position)
  if (!c) return false
  if (c.at.top < c.box.top + 70 || c.at.bottom > c.box.bottom - 60) c.scroller.scrollTo({ top: c.scroller.scrollTop + (c.at.top - c.box.top) - c.box.height * 0.38, behavior: 'smooth' })
  return true
}
function locate(position: Record<string, unknown>) {
  const c = caretBox(position)
  if (!c) return null
  const edge = c.at.bottom < c.box.top + 4 ? 'above' as const : c.at.top > c.box.bottom - 4 ? 'below' as const : 'in' as const
  return { edge, at: (c.at.top - c.box.top + c.scroller.scrollTop) / c.scroller.scrollHeight }
}

function refreshActive() {
  if (!view) return
  const s = view.state, { from, $from, to, empty } = s.selection
  const has = (mark: typeof schema.marks.strong) => empty ? !!mark.isInSet(s.storedMarks ?? $from.marks()) : s.doc.rangeHasMark(from, to, mark)
  const inList = (t: typeof schema.nodes.bullet_list) => { for (let d = $from.depth; d > 0; d--) if ($from.node(d).type === t) return true; return false }
  active.value = { bold: has(schema.marks.strong), italic: has(schema.marks.em), heading: $from.parent.type === schema.nodes.heading,
    bullet: inList(schema.nodes.bullet_list), ordered: inList(schema.nodes.ordered_list), link: has(schema.marks.link), table: inTable(s) }
}

// ---- suggesting mode: a draft of this person's own, from the document as it was when they started ----
// the document as it was when they started: a plain variable, never reactive (a Vue proxy around a ProseMirror node isn't that node to its schema)
let draftFrom: PMNode | null = null
const suggesting = ref(false), changed = ref(false), sending = ref(false), suggestError = ref('')

function plugins() {
  return suggesting.value ? [suggested, ...editorPlugins(true)] : [
    ySyncPlugin(type), yCursorPlugin(awareness, { cursorBuilder: caretFlag, selectionBuilder: (u: CaretUser) => ({ style: `background-color: ${u.colorLight}`, class: 'doc-selection' }) }),
    yUndoPlugin(), caretBackInView(props.shared), authors, suggested, ...editorPlugins(),
  ]
}

function mount() {
  if (view) { view.destroy(); view = null }
  const state = EditorState.create({ schema, doc: suggesting.value ? draftFrom ?? undefined : undefined, plugins: plugins() })
  view = new EditorView(host.value!, {
    state,
    editable: () => props.editable,
    attributes: { class: `doc doc-prose${suggesting.value ? ' suggesting' : ''}`, 'data-testid': 'document-rich', spellcheck: 'true' },
    // `this`, not `view`: y-prosemirror draws the document from inside the constructor, before `view` is set
    dispatchTransaction(this: EditorView, tr) {
      if (this.isDestroyed) return            // y-prosemirror may still answer a Yjs change while the editor goes
      if (tr.docChanged && !tr.getMeta(ySyncPluginKey)) typedAt = Date.now()
      this.updateState(this.state.apply(tr))
      if (!view) return
      refreshActive()
      if (suggesting.value && tr.docChanged) changed.value = !!draftFrom && !this.state.doc.eq(draftFrom)
      if (!suggesting.value && (tr.docChanged || tr.selectionSet)) sayWhere()
    },
  })
}

function startSuggesting() {
  if (!view) return
  draftFrom = view.state.doc
  suggesting.value = true; changed.value = false; suggestError.value = ''
  presence?.report(null)
  mount(); view?.focus()
}
function stopSuggesting() { suggesting.value = false; draftFrom = null; changed.value = false; suggestError.value = ''; mount() }
async function sendSuggestion() {
  if (!view || !draftFrom || sending.value) return
  sending.value = true; suggestError.value = ''
  try {
    const change = changeBetween(draftFrom, view.state.doc)
    if (!change) { stopSuggesting(); return }
    await post(`/canvases/${props.canvasId}/suggestions`, change)
    void loadCanvas(props.canvasId, null, true)
    stopSuggesting()
  } catch (e) { suggestError.value = e instanceof Error ? e.message : 'Couldn\'t send it. Try again.' }
  finally { sending.value = false }
}

onMounted(() => {
  mount()
  presence?.goTo(goTo)
  presence?.locate(locate)
  mirrorCarets(awareness, others.value, user)
})
onBeforeUnmount(() => { clearInterval(quiet); presence?.goTo(null); presence?.locate(null); presence?.report(null); view?.destroy(); view = null; awareness.destroy() })
watch(() => props.editable, () => view?.setProps({ editable: () => props.editable }))

// ---- the toolbar ----
function run(cmd: (s: EditorState, d?: EditorView['dispatch']) => boolean) { if (view) { cmd(view.state, view.dispatch); view.focus() } }
const linking = ref(false), href = ref('')
function link() {
  if (active.value.link) return run(commands.link(null))
  if (!view || view.state.selection.empty) return
  linking.value = true; href.value = ''
}
function addLink() { const h = href.value.trim(); linking.value = false; if (h) run(commands.link(/^[a-z]+:/i.test(h) ? h : `https://${h}`)) }
defineExpose({ relativeHere: () => view ? absolutePositionToRelativePosition(view.state.selection.head, type, ySyncPluginKey.getState(view.state).binding.mapping) : null })
</script>
<template>
  <div class="flex h-full min-h-0 flex-col">
    <div v-if="editable" class="mb-2 flex shrink-0 items-center gap-0.5 overflow-x-auto rounded-[8px] border border-border bg-panel-bg px-2 py-1" role="toolbar" aria-label="Formatting" data-testid="document-toolbar">
      <button type="button" class="dtool" :class="active.heading && 'on'" aria-label="Heading" title="Heading" @mousedown.prevent @click="run(active.heading ? commands.paragraph : commands.heading(2))"><Heading :size="14" /></button>
      <button type="button" class="dtool" :class="active.bold && 'on'" aria-label="Bold" title="Bold (Ctrl B)" @mousedown.prevent @click="run(commands.bold)"><Bold :size="14" /></button>
      <button type="button" class="dtool" :class="active.italic && 'on'" aria-label="Italic" title="Italic (Ctrl I)" @mousedown.prevent @click="run(commands.italic)"><Italic :size="14" /></button>
      <button type="button" class="dtool" :class="active.bullet && 'on'" aria-label="List" title="List" @mousedown.prevent @click="run(commands.bulletList)"><List :size="14" /></button>
      <button type="button" class="dtool" :class="active.ordered && 'on'" aria-label="Numbered list" title="Numbered list" @mousedown.prevent @click="run(commands.orderedList)"><ListOrdered :size="14" /></button>
      <button type="button" class="dtool" :class="active.link && 'on'" aria-label="Link" title="Link" @mousedown.prevent @click="link"><Link2 :size="14" /></button>
      <span class="mx-1 h-[18px] w-px shrink-0 bg-border" aria-hidden="true" />
      <button type="button" class="dtool" aria-label="Table" title="Table" data-testid="document-table" @mousedown.prevent @click="run(commands.insertTable)"><Table2 :size="14" /></button>
      <template v-if="active.table">
        <button type="button" class="dtool" aria-label="Add a row below" title="Add a row below" data-testid="document-table-row" @mousedown.prevent @click="run(commands.addRow)"><BetweenHorizontalEnd :size="14" /></button>
        <button type="button" class="dtool" aria-label="Add a column to the right" title="Add a column to the right" data-testid="document-table-column" @mousedown.prevent @click="run(commands.addColumn)"><BetweenVerticalEnd :size="14" /></button>
        <button type="button" class="dtool" aria-label="Delete this row" title="Delete this row" @mousedown.prevent @click="run(commands.deleteRow)"><TableRowsSplit :size="14" /></button>
        <button type="button" class="dtool" aria-label="Delete this column" title="Delete this column" @mousedown.prevent @click="run(commands.deleteColumn)"><TableColumnsSplit :size="14" /></button>
      </template>
      <button type="button" class="dtool ml-auto items-center gap-1" style="display: inline-flex" :class="suggesting && 'on'" :aria-pressed="suggesting" title="Suggesting: what you type becomes a suggestion others accept or reject"
        data-testid="document-suggesting" @mousedown.prevent @click="suggesting ? stopSuggesting() : startSuggesting()"><PenLine :size="14" /><span class="max-sm:hidden">Suggesting</span></button>
      <form v-if="linking" class="ml-1 flex items-center gap-1" @submit.prevent="addLink">
        <input v-model="href" class="h-6 w-56 rounded-[6px] border border-border bg-main-bg px-2 text-[12px] text-text outline-none focus:border-accent/60" placeholder="Address, e.g. lumen.example/spec" aria-label="Link address" autofocus @keydown.esc.prevent="linking = false" />
        <button type="submit" class="dtool">Add</button>
      </form>
    </div>
    <div v-if="suggesting" class="mb-2 flex shrink-0 flex-wrap items-center gap-x-2 gap-y-1 rounded-[8px] border border-accent/45 bg-accent-dim px-2.5 py-1.5 text-[12.5px]" role="status" data-testid="document-draft">
      <PenLine :size="14" class="text-accent-text" />
      <span class="min-w-0 flex-1">{{ suggestError || (changed ? 'Your changes are a draft: send them as a suggestion, or discard them.' : 'Suggesting: what you type stays yours until you send it. Others\' changes show when you leave.') }}</span>
      <Button size="sm" class="h-6 px-2 text-[12px]" :disabled="!changed || sending" data-testid="document-draft-send" @click="sendSuggestion">Send suggestion</Button>
      <Button variant="ghost" size="sm" class="h-6 px-2 text-[12px]" data-testid="document-draft-discard" @click="stopSuggesting">Discard</Button>
    </div>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto" data-doc-scroller>
      <div class="doc-sheet mx-auto my-4 max-w-[720px] rounded-card border border-border px-9 pt-7 pb-14" :class="!editable && 'read-only'"><div ref="host" /></div>
    </div>
  </div>
</template>
<style scoped>
.dtool { display: inline-grid; place-items: center; min-width: 26px; white-space: nowrap; flex: none; height: 26px; padding: 0 6px; border: 0; border-radius: 6px; background: transparent; color: var(--muted); font-size: 12.5px; cursor: pointer; }
.dtool:hover { background: color-mix(in srgb, var(--text) 6%, transparent); color: var(--text); }
.dtool.on { background: var(--accent-dim); color: var(--accent-text); }
</style>
