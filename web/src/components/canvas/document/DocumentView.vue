<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue'
import { Check } from 'lucide-vue-next'
import { post } from '@/api'
import { holdDocument, releaseDocument, type SharedDocument } from '@/documents'
import { loadCanvas, type CanvasData } from '@/canvases'
import { pickVersion } from '@/artifacts'
import { renderDocument } from '@/render'
import { handles } from '@/store'
import { toast } from '@/toast'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import RichEditor from './RichEditor.vue'
import CodeEditor from './CodeEditor.vue'
import Suggestions from './Suggestions.vue'
import SourceBar from './SourceBar.vue'

// The Document kind's body: the document everyone is writing (its shared state, held while this shows it), in the rich text or the code
// editor, with agents' open suggestions over it; or an earlier version (named, or one its edits were grouped into), read-only. Under it: whether this person's changes have reached the server, and "Name a version"
// (for an artifact's document, saving it as the artifact's next version).
// `earlier`: an earlier version shown read-only, what it's called ("v2, “Ready for review”", "today 14:02–14:31, by Rosa and Sam") and its
// number if someone named it; its text is the canvas's document.text
const props = defineProps<{ canvas: CanvasData; tab: string; threadId: number; earlier: { words: string; named: number | null } | null }>()
const doc = computed(() => props.canvas.document)
const shared = shallowRef<SharedDocument | null>(null)
const tick = ref(0)
let off: (() => void) | null = null
let held: number | null = null

function hold(id: number | null) {
  if (held != null) { off?.(); releaseDocument(held); held = null; shared.value = null }
  if (id == null) return
  held = id
  const d = holdDocument(id)
  off = d.onChange(() => { tick.value++ })
  shared.value = d
}
watch(() => props.earlier ? null : props.canvas.id, hold, { immediate: true })
onBeforeUnmount(() => hold(null))

// once open, the editor stays through a reconnect (the person may be typing in it)
const opened = computed(() => { void tick.value; return !!shared.value?.opened })
const saving = computed(() => { void tick.value; return !!shared.value?.saving })
const error = computed(() => { void tick.value; return shared.value?.error ?? null })
const editable = computed(() => props.canvas.can.write && props.canvas.status === 'open')
// an archived thread is read only: its documents stay as they ended
const archived = computed(() => !!props.canvas.archived)
const html = computed(() => props.earlier && doc.value?.format !== 'code' ? renderDocument(doc.value?.text ?? '', null, handles.value) : '')

// ---- naming a version ----
const naming = ref(false), name = ref(''), busy = ref(false)
const artifact = computed(() => doc.value?.source.kind === 'artifact' ? doc.value.source : null)
const nameLabel = computed(() => artifact.value ? `Save as v${(artifact.value.latest ?? artifact.value.version ?? 0) + 1}` : 'Name a version')
async function nameIt() {
  const n = name.value.trim()
  if (!n || busy.value) return
  busy.value = true
  try {
    const r = await post<{ number: number; artifactVersion: number | null }>(`/canvases/${props.canvas.id}/versions`, { name: n })
    naming.value = false; name.value = ''
    toast(r.artifactVersion != null ? `Saved v${r.artifactVersion} of ${artifact.value?.path?.split('/').pop() ?? 'the artifact'}, “${n}”` : `Named version ${r.number}, “${n}”`)
    void loadCanvas(props.canvas.id, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t name it. Try again.') }
  finally { busy.value = false }
}
</script>
<template>
  <div class="flex h-full min-h-0 flex-col" data-testid="document" :data-format="doc?.format" :data-named="earlier?.named ?? undefined" :data-earlier="earlier ? '' : undefined">
    <template v-if="earlier">
      <div class="mb-2 flex flex-wrap items-center gap-2 rounded-[8px] bg-accent-dim px-2.5 py-1.5 text-[12.5px]" data-testid="document-named">
        You're looking at {{ earlier.words }}, read-only.
        <Button variant="outline" size="sm" class="ml-auto h-7 px-2.5 text-[12.5px]" @click="pickVersion(canvas.id, null, 'document')">Back to now</Button>
      </div>
      <div class="thin-scrollbar min-h-0 flex-1 overflow-auto" data-doc-scroller>
        <pre v-if="doc?.format === 'code'" class="doc-sheet mx-auto max-w-[860px] rounded-card border border-border px-4 py-3" data-testid="document-text">{{ doc?.text }}</pre>
        <article v-else class="doc doc-sheet mx-auto max-w-[720px] rounded-card border border-border px-9 pt-7 pb-14" data-testid="document-text" v-html="html" />
      </div>
    </template>
    <template v-else>
      <SourceBar v-if="doc && doc.source.kind !== 'cowork' && doc.source.kind !== 'artifact'" :canvas-id="canvas.id" :source="doc.source" :editable="editable" where="top" />
      <Suggestions :canvas-id="canvas.id" :suggestions="doc?.suggestions ?? []" :writers="doc?.writers ?? []" :editable="editable" :markdown="doc?.format !== 'code'" />
      <div v-if="!opened || !shared" class="grid flex-1 place-items-center"><Spinner /></div>
      <CodeEditor v-else-if="doc?.format === 'code'" :shared="shared" :thread-id="threadId" :tab="tab" :title="canvas.title" :language="doc?.language ?? null" :editable="editable" :suggestions="doc?.suggestions ?? []" class="min-h-0 flex-1" />
      <RichEditor v-else :shared="shared" :thread-id="threadId" :tab="tab" :title="canvas.title" :editable="editable" :suggestions="doc?.suggestions ?? []" :canvas-id="canvas.id" class="min-h-0 flex-1" />
      <div class="mt-2 flex shrink-0 flex-wrap items-center gap-x-3 gap-y-1.5 text-[12px] text-muted" data-testid="document-foot">
        <span v-if="error" class="text-error-text" data-testid="document-error">{{ error }}</span>
        <span v-else-if="archived" data-testid="document-read-only">Read only: this thread is archived.</span>
        <template v-else-if="opened">
          <span v-if="saving" data-testid="document-saving">Saving…</span>
          <span v-else class="inline-flex items-center gap-1 text-running-text" data-testid="document-saved"><Check :size="12" />Saved</span>
          <span class="max-sm:hidden">Every change shows for everyone as it's typed.</span>
        </template>
        <span v-if="doc && doc.source.kind !== 'cowork' && doc.source.kind !== 'artifact'" class="ml-auto flex flex-wrap items-center gap-x-3 gap-y-1.5"><SourceBar :canvas-id="canvas.id" :source="doc.source" :editable="editable" where="foot" /></span>
        <form v-if="naming" class="ml-auto flex items-center gap-1.5" @submit.prevent="nameIt">
          <input v-model="name" class="h-7 w-48 rounded-[7px] border border-border bg-main-bg px-2 text-[12.5px] text-text outline-none focus:border-accent/60" placeholder="Ready for review" aria-label="The version's name" data-testid="document-version-name" autofocus @keydown.esc.prevent="naming = false" />
          <Button type="submit" size="sm" class="h-7 px-2.5 text-[12.5px]" :disabled="!name.trim() || busy" data-testid="document-version-save">{{ artifact ? 'Save' : 'Name it' }}</Button>
          <Button type="button" variant="ghost" size="sm" class="h-7 px-2.5 text-[12.5px]" @click="naming = false">Cancel</Button>
        </form>
        <Button v-else-if="editable" variant="outline" size="sm" class="h-7 px-2.5 text-[12.5px]" :class="(doc?.source.kind === 'cowork' || doc?.source.kind === 'artifact') && 'ml-auto'" data-testid="document-name-version" @click="naming = true">{{ nameLabel }}</Button>
      </div>
    </template>
  </div>
</template>
