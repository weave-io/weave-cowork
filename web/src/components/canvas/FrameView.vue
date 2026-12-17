<script setup lang="ts">
import { computed, inject, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { patch as patchApi, ApiError } from '@/api'
import { memberById, store } from '@/store'
import { resolved } from '@/theme'
import { loadCanvas, type CanvasData, type CanvasService } from '@/canvases'
import { pickVersion } from '@/artifacts'
import { CANVAS_HOST, CANVAS_PRESENCE, encodeTheme as encode, frameTheme as theme } from './bridge'
import * as Y from 'yjs'
import { fromBase64, holdDocument, releaseDocument, toBase64, type SharedDocument } from '@/documents'
import { othersOn } from '@/presence'
import { avatarColor } from '@/avatarColors'

// A frame kind's view: the package's page in a frame with sandbox="allow-scripts" (no allow-same-origin), from a signed address on the artifact
// origin served with a CSP sandbox and connect-src 'none', so it reaches nothing but this host. This is the host's end of the canvas SDK: it
// answers only messages from its own frame, checks each (its type, the patch's shape and size), and acts with the person's own sign-in:
// connect, write (PATCH /api/canvases/{id}/state against the version the frame read), reply (into the ask box below; the person sends it)
// and attention (a dot on the tab). Theme colours go in the address's fragment before the first paint, and as a message when they change.
// A kind whose state is shared gets it as a Yjs document's updates instead, and every kind gets presence: the frame says where its person is,
// and hears where everyone else on the canvas is (writing together, decision 9).
// A service kind's frame is drawn the same way; while its canvas service is away, a band over it says so, and it shows its last state, dimmed.
// `words`: what an earlier version is called ("today 14:02–14:31, by Rosa and Sam", Canvas history), while one is shown
const props = defineProps<{ canvas: CanvasData; label: string; waiting?: CanvasService | null; words?: string | null }>()
const host = inject(CANVAS_HOST, null)
const frame = ref<HTMLIFrameElement | null>(null)
const MAX_PATCH = 256 * 1024
/** the most one shared update or one position may weigh, as the server takes them */
const MAX_UPDATE = 256 * 1024, MAX_WHERE = 2 * 1024

// the address is fixed for the frame's life: a new signed address (every 20 minutes) or a new state doesn't reload the page
const src = ref(props.canvas.frame ? `${props.canvas.frame}#theme=${encode(theme())}` : null)

const me = computed(() => { const m = store.meId != null ? memberById(store.meId) : null; return m ? { id: m.id, handle: m.handle, name: m.displayName } : null })
const opener = computed(() => { const m = memberById(props.canvas.openedBy); return m ? { id: m.id, handle: m.handle, name: m.displayName, agent: m.kind === 'agent' } : null })
const old = computed(() => props.canvas.version < props.canvas.latest)
const goneAt = computed(() => props.waiting?.since ? new Date(props.waiting.since).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : null)

// what goes to the frame is plain JSON (the canvas's state and input are reactive here, and a proxy can't be cloned into another window)
function post(msg: Record<string, unknown>) { frame.value?.contentWindow?.postMessage(JSON.parse(JSON.stringify({ cowork: 'canvas', v: 1, ...msg })), '*') }
const answer = (id: unknown, ok: boolean, rest: Record<string, unknown>) => post({ type: 'result', id, ok, ...rest })

async function write(id: unknown, patch: unknown, ifVersion: unknown) {
  const c = props.canvas
  if (!c.can.write) return answer(id, false, { error: old.value ? `You're looking at ${props.words ?? `v${c.version}`}, which is read-only.` : `This ${props.label.toLowerCase()} can't be changed.` })
  if (!Array.isArray(patch) || !Number.isInteger(ifVersion) || JSON.stringify(patch).length > MAX_PATCH) return answer(id, false, { error: 'A change is a JSON Patch with the version it\'s against.' })
  try {
    const r = await patchApi<{ version: number }>(`/canvases/${c.id}/state`, { patch, ifVersion })
    answer(id, true, { value: { version: r.version } })
    void loadCanvas(c.id, null, true)
  } catch (e) {
    if (e instanceof ApiError && e.status === 409) {
      const now = await loadCanvas(c.id, null, true)
      // its thread was archived meanwhile: read only now, so trying again against the new version wouldn't help
      return answer(id, false, { stale: !now?.archived, error: e.message, version: now?.version, state: now?.state })
    }
    answer(id, false, { error: e instanceof Error ? e.message : 'Couldn\'t change it. Try again.' })
  }
}

// ---- shared state (decision 9): a kind whose state is shared is a Yjs document. The frame keeps its own copy (it bundles Yjs); this host keeps
// the canvas's shared document (@/documents, as the Document kind does), relays the frame's updates into it, which sends them to the app hub
// (Edit), and relays everyone else's (canvas-update) back into the frame. Updates cross postMessage as base64. ----
const FROM_FRAME = Symbol('frame')
let shared: SharedDocument | null = null, offShared: (() => void) | null = null
function whenReady(d: SharedDocument) {
  return new Promise<void>((resolve, reject) => {
    if (d.ready) return resolve()
    const off = d.onChange(() => { if (d.ready) { off(); resolve() } else if (d.error) { off(); reject(new Error(d.error)) } })
  })
}
async function connect(id: unknown) {
  const c = props.canvas
  const value: Record<string, unknown> = {
    input: c.input, state: c.state, version: c.version, me: me.value, theme: theme(), can: c.can,
    canvas: { id: c.id, kind: c.kind, title: c.title, openedBy: opener.value }, shared: null,
  }
  if (c.shared) {
    try {
      shared ??= holdDocument(c.id)
      await whenReady(shared)
    } catch (e) { return answer(id, false, { error: e instanceof Error ? e.message : 'Couldn\'t open its shared state. Try again.' }) }
    value.shared = toBase64(Y.encodeStateAsUpdate(shared.doc))
    if (!offShared) {
      const relay = (update: Uint8Array, origin: unknown) => { if (origin !== FROM_FRAME) post({ type: 'shared-update', update: toBase64(update) }) }
      shared.doc.on('update', relay)
      offShared = () => shared?.doc.off('update', relay)
    }
  }
  answer(id, true, { value })
  sendPresence()
}
function sharedUpdate(update: unknown) {
  const c = props.canvas
  if (!shared || !c.can.write || typeof update !== 'string' || update.length > MAX_UPDATE * 4 / 3 + 4) return
  try { Y.applyUpdate(shared.doc, fromBase64(update), FROM_FRAME) } catch { /* not a Yjs update: dropped */ }
}
onBeforeUnmount(() => { offShared?.(); if (shared) releaseDocument(props.canvas.id) })

// ---- presence: where this person is in the page (whatever the page reports: a selected note, a pointer), into the host's presence; and where
// everyone else on this canvas is, for the page to draw ----
const presence = inject(CANVAS_PRESENCE, null)
function where(position: unknown) {
  if (position != null && (typeof position !== 'object' || JSON.stringify(position).length > MAX_WHERE)) return
  presence?.report(position == null ? null : { frame: position })
}
const others = computed(() => othersOn(props.canvas.threadId, `${props.canvas.kind}:${props.canvas.id}`, store.meId).flatMap(e => {
  const m = memberById(e.memberId)
  return m ? [{ id: m.id, handle: m.handle, name: m.displayName, agent: m.kind === 'agent', colour: avatarColor(m.id), position: (e.position as { frame?: unknown } | null)?.frame ?? null }] : []
}))
function sendPresence() { post({ type: 'presence', members: others.value }) }
watch(others, sendPresence, { deep: true })
onBeforeUnmount(() => presence?.report(null))

function onMessage(e: MessageEvent) {
  if (!frame.value || e.source !== frame.value.contentWindow) return          // only this frame's own messages
  const m = e.data
  if (!m || typeof m !== 'object' || m.cowork !== 'canvas' || m.v !== 1) return
  const c = props.canvas
  switch (m.type) {
    case 'connect': return void connect(m.id)
    case 'write': return void write(m.id, m.patch, m.ifVersion)
    case 'shared-update': return sharedUpdate(m.update)
    case 'where': return where(m.position)
    case 'reply': if (typeof m.text === 'string' && m.text.trim()) host?.reply(m.text.slice(0, 4000)); return
    case 'attention': host?.attention(m.label == null ? null : String(m.label).slice(0, 80)); return
  }
}
onMounted(() => window.addEventListener('message', onMessage))
onBeforeUnmount(() => window.removeEventListener('message', onMessage))

// a new version (anyone's change, live) or another version picked: the frame draws it
watch(() => [props.canvas.version, props.canvas.state, props.canvas.can.write] as const, () => {
  post({ type: 'state', state: props.canvas.state, version: props.canvas.version, by: props.canvas.by, can: props.canvas.can })
})
watch(resolved, () => post({ type: 'theme', theme: theme() }), { flush: 'post' })
</script>
<template>
  <div class="flex h-full min-h-[440px] flex-col gap-2" data-testid="frame-view" :data-kind="canvas.kind" :data-version="canvas.version">
    <div v-if="old" class="flex flex-wrap items-center gap-2 rounded-[8px] bg-accent-dim px-2.5 py-1.5 text-[12.5px]" data-testid="canvas-old-version">
      You're looking at {{ words ?? `v${canvas.version}` }}, read-only.
      <button type="button" class="cursor-pointer border-0 bg-transparent p-0 font-medium text-accent-text" data-testid="canvas-back-to-latest" @click="pickVersion(canvas.id, null, canvas.kind)">Back to now</button>
    </div>
    <div v-else-if="canvas.archived" class="rounded-[8px] bg-text/6 px-2.5 py-1.5 text-[12.5px] text-muted" data-testid="canvas-archived">Read only: this thread is archived.</div>
    <div v-if="waiting" class="rounded-[8px] border border-idle/45 bg-idle/10 px-3 py-2.5 text-[13px]" role="status" data-testid="service-waiting">
      <b class="flex items-center gap-2 font-semibold text-idle-text"><span class="pulse size-2 shrink-0 rounded-full border-[1.5px] border-idle" aria-hidden="true" />Waiting for {{ waiting.name }}</b>
      <p class="m-0 mt-1 text-muted">{{ waiting.status === 'offline' ? `It's been gone since ${goneAt}.` : 'It hasn\'t connected yet.' }} The canvas shows its last state; its actions wait until it's back.</p>
    </div>
    <iframe v-if="src" ref="frame" :src="src" sandbox="allow-scripts" referrerpolicy="no-referrer" :title="canvas.title"
      class="block min-h-0 w-full flex-1 rounded-card border border-border bg-card-bg transition-opacity" :class="waiting && 'opacity-60'" data-testid="canvas-frame" />
    <div v-else class="grid flex-1 place-items-center text-[13px] text-muted">This {{ label.toLowerCase() }} has no view.</div>
  </div>
</template>
