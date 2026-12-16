<script setup lang="ts">
import { computed, inject, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import * as Y from 'yjs'
import { EditorState, Compartment } from '@codemirror/state'
import { Decoration, ViewPlugin, type DecorationSet, EditorView, keymap, lineNumbers, highlightActiveLine, highlightActiveLineGutter, drawSelection, highlightSpecialChars } from '@codemirror/view'
import { defaultKeymap, indentWithTab } from '@codemirror/commands'
import { bracketMatching, indentOnInput, syntaxHighlighting, HighlightStyle } from '@codemirror/language'
import { tags as t } from '@lezer/highlight'
import { yCollab, yUndoManagerKeymap } from 'y-codemirror.next'
import { documentView, type SharedDocument } from '@/documents'
import { othersOn } from '@/presence'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { CANVAS_PRESENCE } from '../bridge'
import { light, localAwareness, mirrorCarets, type CaretUser } from './awareness'
import { CODE_TEXT, caretBackInView, languageOf, lineLabel } from './code'
import { runsOf } from './authors'
import { placeOf } from './suggestions'
import type { DocumentSuggestion } from '@/canvas/document-kind'

// A code document: CodeMirror 6 on the shared Yjs text (y-codemirror.next), highlighted by its language, with others' carets and selections in
// their colours; this person's caret ("in split.ts, line 14") goes out as presence, and following someone goes to their line.
const props = defineProps<{ shared: SharedDocument; threadId: number; tab: string; title: string; language: string | null; editable: boolean; suggestions?: DocumentSuggestion[] }>()
const host = ref<HTMLElement | null>(null)
const presence = inject(CANVAS_PRESENCE, null)
const awareness = localAwareness(props.shared.doc)
const ytext = props.shared.doc.getText(CODE_TEXT)
let view: EditorView | null = null
const editable = new Compartment()

const user = (id: number): CaretUser | null => {
  const m = memberById(id)
  if (!m) return null
  const c = avatarColor(id)
  return { name: m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0], color: c, colorLight: light(c), agent: m.kind === 'agent' }
}

// CoWork's code colours (app.css, the same as highlighted code in posts), in every theme: CSS variables, so a theme switch needs nothing here
const highlight = HighlightStyle.define([
  { tag: [t.keyword, t.modifier, t.operatorKeyword, t.controlKeyword], color: 'var(--code-key)' },
  { tag: [t.string, t.special(t.string), t.regexp], color: 'var(--code-str)' },
  { tag: [t.comment, t.lineComment, t.blockComment], color: 'var(--code-com)', fontStyle: 'italic' },
  { tag: [t.typeName, t.className, t.definition(t.typeName)], color: 'var(--code-type)' },
  { tag: [t.function(t.variableName), t.function(t.propertyName)], color: 'var(--code-fn)' },
  { tag: [t.number, t.bool, t.null], color: 'var(--code-num)' },
  { tag: [t.tagName, t.attributeName], color: 'var(--code-tag)' },
])
const theme = EditorView.theme({
  '&': { background: 'transparent', color: 'var(--text)', fontSize: '12.5px' },
  '.cm-content': { fontFamily: 'var(--font-mono-stack)', lineHeight: '1.75', caretColor: 'var(--text)' },
  '.cm-gutters': { background: 'transparent', border: 'none', color: 'var(--muted)', fontFamily: 'var(--font-mono-stack)' },
  '.cm-activeLine': { background: 'color-mix(in srgb, var(--text) 4%, transparent)' },
  '.cm-activeLineGutter': { background: 'transparent', color: 'var(--text)' },
  '&.cm-focused': { outline: 'none' },
  '.cm-selectionBackground, &.cm-focused .cm-selectionBackground': { background: 'var(--accent-dim) !important' },
})

// ---- who wrote what: text tinted in its writer's colour, while "Show who wrote what" is on ----
const writerOf = (client: number) => client === props.shared.doc.clientID ? store.meId : props.shared.authors.get(client) ?? null
const tints = (): DecorationSet => !documentView.authors ? Decoration.none : Decoration.set(runsOf(ytext).flatMap(r => {
  const m = writerOf(r.client)
  return m == null || r.length === 0 ? [] : [Decoration.mark({ attributes: { class: 'doc-author', style: `--c: ${avatarColor(m)}`, 'data-author': String(m) } }).range(r.index, r.index + r.length)]
}))
const authors = ViewPlugin.fromClass(class { decorations = tints(); update() { this.decorations = tints() } }, { decorations: v => v.decorations })
watch(() => documentView.authors, () => view?.dispatch({}))
// agents' suggestions: the code each changes, underlined in the agent's colour where it's found once
const marks = (): DecorationSet => Decoration.set((props.suggestions ?? []).flatMap(s => {
  const at = placeOf(ytext.toString(), s.find, false)
  return at && at.to > at.from ? [Decoration.mark({ attributes: { class: 'doc-suggested', style: `--c: ${avatarColor(s.by)}`, 'data-suggestion': String(s.number) } }).range(at.from, at.to)] : []
}), true)
const suggested = ViewPlugin.fromClass(class { decorations = marks(); update() { this.decorations = marks() } }, { decorations: v => v.decorations })
watch(() => JSON.stringify(props.suggestions ?? []), () => view?.dispatch({}))

let typedAt = 0
// this person's caret, from the editor's own selection while it has focus (y-codemirror's needs the window's focus too, which a browser
// window in the background doesn't have while someone types in it)
function caret() {
  if (!view?.hasFocus) return null
  const sel = view.state.selection.main
  const at = (i: number) => Y.relativePositionToJSON(Y.createRelativePositionFromTypeIndex(ytext, i))
  return { anchor: at(sel.anchor), head: at(sel.head) }
}
function sayWhere() {
  if (!view || !presence) return
  const cursor = caret()
  const line = view.state.doc.lineAt(view.state.selection.main.head).number
  presence.report(cursor ? { cursor, label: lineLabel(props.title, line, Date.now() - typedAt < 4000) } : null)
}

const others = computed(() => othersOn(props.threadId, props.tab, store.meId))
watch(others, entries => mirrorCarets(awareness, entries, user), { deep: true })

function indexOf(position: Record<string, unknown>) {
  const cursor = position.cursor as { head?: unknown } | undefined
  if (!view || !cursor?.head) return null
  const abs = Y.createAbsolutePositionFromRelativePosition(Y.createRelativePositionFromJSON(cursor.head), props.shared.doc)
  return abs && abs.type === ytext ? Math.min(abs.index, view.state.doc.length) : null
}
function goTo(position: Record<string, unknown>): boolean {
  const i = indexOf(position)
  if (i == null || !view) return false
  view.dispatch({ effects: EditorView.scrollIntoView(i, { y: 'center' }) })
  return true
}
function locate(position: Record<string, unknown>) {
  const i = indexOf(position)
  const scroller = host.value?.closest('[data-doc-scroller]') as HTMLElement | null
  if (i == null || !view || !scroller) return null
  const block = view.lineBlockAt(i), top = view.documentTop + block.top, box = scroller.getBoundingClientRect()
  const edge = top + block.height < box.top + 4 ? 'above' as const : top > box.bottom - 4 ? 'below' as const : 'in' as const
  return { edge, at: (top - box.top + scroller.scrollTop) / scroller.scrollHeight }
}

onMounted(() => {
  const undoManager = new Y.UndoManager(ytext)
  view = new EditorView({
    parent: host.value!,
    state: EditorState.create({
      doc: ytext.toString(),
      extensions: [
        lineNumbers(), highlightActiveLineGutter(), highlightSpecialChars(), drawSelection(), highlightActiveLine(), indentOnInput(), bracketMatching(),
        syntaxHighlighting(highlight), theme, ...languageOf(props.language),
        keymap.of([...yUndoManagerKeymap, ...defaultKeymap, indentWithTab]),
        yCollab(ytext, awareness, { undoManager }), caretBackInView(props.shared), authors, suggested,
        editable.of(EditorView.editable.of(props.editable)),
        EditorView.updateListener.of(u => { if (u.docChanged && u.transactions.some(tr => tr.isUserEvent('input') || tr.isUserEvent('delete'))) typedAt = Date.now(); if (u.selectionSet || u.docChanged || u.focusChanged) sayWhere() }),
        EditorView.contentAttributes.of({ 'data-testid': 'document-code' }),
      ],
    }),
  })
  presence?.goTo(goTo)
  presence?.locate(locate)
  mirrorCarets(awareness, others.value, user)
})
onBeforeUnmount(() => { presence?.goTo(null); presence?.locate(null); presence?.report(null); view?.destroy(); view = null; awareness.destroy() })
watch(() => props.editable, on => view?.dispatch({ effects: editable.reconfigure(EditorView.editable.of(on)) }))
</script>
<template>
  <div class="thin-scrollbar h-full min-h-0 overflow-auto" data-doc-scroller>
    <div ref="host" class="doc-sheet mx-auto max-w-[860px] overflow-x-auto rounded-card border border-border py-3" />
  </div>
</template>
